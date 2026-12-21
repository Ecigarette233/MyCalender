@echo off
setlocal
cd /d "%~dp0"
set "cache=%CD%\.tools\cache"
if not exist "%cache%" mkdir "%cache%"
set "DOTNET_CLI_HOME=%cache%"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
set "DOTNET_GENERATE_ASPNET_CERTIFICATE=false"
set "DOTNET_NOLOGO=1"
set "DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=true"
set "NUGET_PACKAGES=%cache%\packages"
set "NUGET_HTTP_CACHE_PATH=%cache%\http"
set "APPDATA=%cache%"
set "LOCALAPPDATA=%cache%"
set "TEMP=%cache%"
set "TMP=%cache%"
if exist ".tools\dotnet\dotnet.exe" set "PATH=%CD%\.tools\dotnet;%PATH%"
dotnet publish src\MyCalender.csproj -c Release --disable-build-servers -p:NuGetAudit=false %*

