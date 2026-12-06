@echo off
rem Compile + tests uniquement : ne ferme pas MicMix, ne publie rien.
cd /d "%~dp0.."
echo ==== %date% %time% > artifacts\check-log.txt
dotnet build MicMix.sln -c Release --no-restore --nologo >> artifacts\check-log.txt 2>&1
if errorlevel 1 (echo EXITCODE=1 >> artifacts\check-log.txt & echo DONE >> artifacts\check-log.txt & exit /b 1)
dotnet tests\MicMix.Tests\bin\Release\net9.0-windows\MicMix.Tests.dll artifacts\test-results.json >> artifacts\check-log.txt 2>&1
echo EXITCODE=%ERRORLEVEL% >> artifacts\check-log.txt
echo DONE >> artifacts\check-log.txt
