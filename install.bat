@echo off
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" %*
if errorlevel 1 (
    echo.
    echo [LOI] Cai dat that bai. Kiem tra thong bao o tren.
    pause
    exit /b 1
)
echo.
pause
