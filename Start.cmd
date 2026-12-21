@echo off
cd /d "%~dp0"
if not exist "bin\Calendar\MyCalender.exe" (
 call build.cmd
 if errorlevel 1 (
   pause
   exit /b 1
 )
)
start "" "bin\Calendar\MyCalender.exe"

