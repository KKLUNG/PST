@echo off
rem Double-click to create or update the system database (settings are read from files\appsettings.json)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Setup.ps1" %*
