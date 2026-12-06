@echo off
chcp 65001 > nul
title Local AI Agent - Setup
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\setup.ps1" %*
if errorlevel 1 (
    echo.
    echo [ERROR] Setup failed. Check output above.
    pause
    exit /b 1
)
echo.
pause
