# Building and contributing

Use Windows x64, the .NET 10 SDK, PowerShell and .NET Framework 4.8 or later. This is a WPF application. Build and test from the repository root in an interactive Windows session. The SDK compiles the code. End users only need the framework.

## Local checks

```powershell
.\build.cmd
dotnet run --project tests/Checks.csproj -c Release
.\scripts\package.ps1
.\tests\bin\Release\net48\Checks.exe dist/MyCalender-Setup-x64.exe
```

Run `Start.cmd` to open the development build. Close it before replacing its executable. The development build uses the repository's `data/` by default. The build wrapper uses `.tools/dotnet` when available and puts its caches in `.tools/cache`. An SDK on PATH works on a clean checkout.

The desktop checks open temporary windows and use synthetic data under `tests/bin/Release/net48/checks`. The installer check calls the installer built by this checkout and writes to an isolated test directory. Only pass an installer you built and trust. The checks cover calendar layout, edit actions, notes, archive compatibility, recovery and installation. They do not exercise every monitor configuration, network failure or notification delivery path.

Before submitting a change, run the checks, review the diff and explain the user-visible result. Include a regression check for behavioral fixes. For display changes inspect the generated PNGs at different window sizes. Never attach personal calendars, local paths or screenshots of real tasks. Keep Chinese interface text in the views and use English file names.

## Local verification

After building the checks in Release mode, run `tests\bin\Release\net48\Checks.exe --benchmark` several times. This offline probe measures process start through the first WPF render with an empty test calendar, then reports mean layout time over 40 page changes. It includes test initialization and excludes desktop shortcut launch time. Successful runs remove their isolated data directories.

Run `./scripts/package.ps1 -Preview` to create a local installer and checksum in `dist/preview` without replacing the release installer.

## Publishing

Use three numeric components in the project file. Increase the major number for incompatible changes, the minor number for compatible features and the patch number for fixes. For example, `1.1.0`, `1.1.1` and `1.2.0` use tags `v1.1`, `v1.1.1` and `v1.2`. Never reuse a published tag. The optional `Checks.exe --check-updates` probe contacts the live Releases API. The regular tests run offline.

1. Update `Version` in `src/MyCalender.csproj` and the matching plugin version in `plugin/plugin.json`. Review the release on a clean checkout. Preserve the license files.
2. Push the source tree to the intended GitHub repository. Exclude build outputs, local data and SDK caches. Check the Windows workflow result on the commit.
3. Push a matching annotated tag with concise release notes and any known issues in its message. Omit the final zero patch number, so `1.0.0` uses `v1.0` and `1.0.1` uses `v1.0.1`. Keep positive hotfix revisions, e.g. `v1.2.3.1`. Clients through v1.2.3 cannot detect four-part tags. A version-tag push runs the checks and creates a Release with the tag message, installer and SHA-256 file. The release job alone has repository write permission. A manual run only builds the artifact.
4. Download the release and compare its SHA-256 to the checksum. Test with a copy of a previous calendar.

### Download endpoints

Replace OWNER and REPO with the published repository name. The endpoints require a published release. For the API, read `tag_name` and the matching asset's `browser_download_url`. Follow redirects for downloads.

```text
GET https://api.github.com/repos/OWNER/REPO/releases/latest
GET https://github.com/OWNER/REPO/releases/latest/download/MyCalender-Setup-x64.exe
GET https://github.com/OWNER/REPO/releases/latest/download/MyCalender-Setup-x64.exe.sha256
```
