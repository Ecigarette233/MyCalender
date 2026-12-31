param([switch]$Preview)
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot)
$stage = Join-Path $PWD ('.tools/stage-' + [guid]::NewGuid().ToString('N'))
$dest = Join-Path $PWD 'dist'
if ($Preview) { $dest = Join-Path $dest 'preview' }
$env:TEMP = Join-Path $PWD '.tools/cache'
$env:TMP = $env:TEMP
New-Item -ItemType Directory -Path $stage,$dest,$env:TEMP -Force | Out-Null
& .\build.cmd -o "$stage" -p:DebugType=None
if ($LASTEXITCODE) { throw 'Publish failed' }
Copy-Item LICENSE $stage
if (!(Test-Path "$stage/THIRD-PARTY-NOTICES.TXT")) { throw 'Missing dependency notices' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$manifest = "$stage.txt"
Get-ChildItem -LiteralPath $stage -File -Recurse | ForEach-Object {
    $_.FullName.Substring($stage.Length+1)
} | Set-Content -LiteralPath $manifest -Encoding UTF8
$common = @('/nologo','/target:winexe','/platform:x64','/codepage:65001','/optimize','/win32icon:src\Assets\MyCalender.ico')
& $compiler @common /resource:installer\Finish.ps1,finish "/resource:$manifest,files" "/out:$stage\Uninstall.exe" installer\Uninstall.cs installer\Shortcut.cs installer\Dialog.cs src\Ai\TunnelFiles.cs
if ($LASTEXITCODE) { throw 'Uninstaller compilation failed' }
Remove-Item -LiteralPath $manifest
$zip = "$stage.zip"
$compression = [IO.Compression.CompressionLevel]::Optimal
if ([Enum]::IsDefined([IO.Compression.CompressionLevel],'SmallestSize')) {
    $compression = [IO.Compression.CompressionLevel]::SmallestSize
}
[IO.Compression.ZipFile]::CreateFromDirectory($stage,$zip,$compression,$false)
$exe = Join-Path $dest 'MyCalender-Setup-x64.exe'
$version = [Reflection.AssemblyName]::GetAssemblyName("$stage\MyCalender.exe").Version
$metadata = Join-Path $stage 'Version.cs'
'[assembly: System.Reflection.AssemblyVersion("{0}")]' -f $version | Set-Content -LiteralPath $metadata -Encoding Ascii
& $compiler @common /r:System.IO.Compression.dll "/resource:$zip,package" "/out:$exe" installer\Setup.cs installer\Shortcut.cs installer\Dialog.cs $metadata
if ($LASTEXITCODE) {throw 'Installer compilation failed'}
$hash = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
"$hash  MyCalender-Setup-x64.exe" | Set-Content "$exe.sha256" -Encoding Ascii
if ((Resolve-Path $stage).Path.StartsWith("$PWD\.tools\stage-")) {
    Remove-Item -LiteralPath $stage -Recurse
    Remove-Item -LiteralPath $zip
}
Get-Item $exe | Select-Object Name,Length
