@echo off
cd /d "%~dp0.."
echo ==== %date% %time% > artifacts\build-log.txt
dotnet --list-sdks >> artifacts\build-log.txt 2>&1
tasklist /FI "IMAGENAME eq MicMix.exe" | find /I "MicMix.exe" >nul && (artifacts\MicMix\MicMix.exe --quit & timeout /t 3 /nobreak >nul)
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 -Offline >> artifacts\build-log.txt 2>&1
echo EXITCODE=%ERRORLEVEL% >> artifacts\build-log.txt
if %ERRORLEVEL%==0 start "" "artifacts\MicMix\MicMix.exe"
echo DONE >> artifacts\build-log.txt
