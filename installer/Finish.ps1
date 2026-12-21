& {
    $ErrorActionPreference = 'Stop'
    $owner = Get-Process -Id ([int]$env:MYCALENDER_OWNER) -ErrorAction SilentlyContinue
    if ($owner) { $owner.WaitForExit() }
    $dir = Get-Item -LiteralPath $env:MYCALENDER_DIR -Force
    if (!$dir.PSIsContainer -or !$dir.Parent -or $dir.FullName -ne $env:MYCALENDER_DIR) { exit 2 }
    for ($p=$dir; $p; $p=$p.Parent) {
        if ($p.Attributes -band [IO.FileAttributes]::ReparsePoint) { exit 2 }
    }
    $path = Join-Path $dir.FullName 'Uninstall.exe'
    for ($i=0; $i -lt 40; $i++) {
        if (Test-Path -LiteralPath (Join-Path $dir.FullName 'MyCalender.exe')) { exit 2 }
        if (Test-Path -LiteralPath (Join-Path $dir.FullName 'data.path')) { exit 2 }
        try {
            $file = Get-Item -LiteralPath $path -Force
            if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { exit 2 }
            $sha = [Security.Cryptography.SHA256]::Create()
            try { $hash = $sha.ComputeHash([IO.File]::ReadAllBytes($path)) } finally { $sha.Dispose() }
            if ([BitConverter]::ToString($hash).Replace('-','') -ne $env:MYCALENDER_HASH) { exit 2 }
            $file.Delete()
            if (!$dir.GetFileSystemInfos().Length) { $dir.Delete($false) }
            exit 0
        } catch [IO.IOException], [UnauthorizedAccessException] {
            Start-Sleep -Milliseconds 250
        }
    }
    exit 1
}
