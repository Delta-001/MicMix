@echo off
cd /d "%~dp0.."
"artifacts\MicMix\MicMix.exe" --diagnose "artifacts\devices.json"
