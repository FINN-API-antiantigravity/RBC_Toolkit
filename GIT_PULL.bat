@echo off
chcp 65001 >nul
title GIT PULL - RBC_Toolkit
echo ========================================
echo   GIT PULL - Cap nhat code moi nhat
echo ========================================
echo.

cd /d "%~dp0"

:: Fix safe directory
git config --global --add safe.directory "%cd:\=/%"

echo [1/3] Kiem tra trang thai...
git status --short
echo.

echo [2/3] Dang pull tu GitHub...
git pull origin main
echo.

if %ERRORLEVEL% EQU 0 (
    echo [3/3] THANH CONG! Code da duoc cap nhat.
) else (
    echo [3/3] LOI! Khong the pull. Kiem tra ket noi mang hoac credentials.
)

echo.
echo ========================================
pause
