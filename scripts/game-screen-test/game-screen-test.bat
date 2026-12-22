@echo off
rem Double-click launcher for game-screen-test.ps1 (a .ps1 file does not run on double-click).
rem Run it logged in as the account the players use, NOT "as administrator". See the .ps1 for what it does.

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0game-screen-test.ps1"
pause
