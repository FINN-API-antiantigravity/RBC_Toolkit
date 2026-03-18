@echo off
chcp 65001 >nul
title GIT PUSH - RBC_Toolkit
echo ========================================
echo   GIT PUSH - Day code len GitHub
echo ========================================
echo.

cd /d "%~dp0"

:: Fix safe directory
git config --global --add safe.directory "%cd:\=/%"

echo [1/5] Kiem tra thay doi...
git status --short
echo.

:: Check if there are changes
git diff --quiet --exit-code 2>nul
set DIFF_RESULT=%ERRORLEVEL%
git diff --cached --quiet --exit-code 2>nul
set CACHED_RESULT=%ERRORLEVEL%

:: Check untracked files
for /f %%i in ('git ls-files --others --exclude-standard') do set HAS_UNTRACKED=1

if "%DIFF_RESULT%"=="0" if "%CACHED_RESULT%"=="0" if not defined HAS_UNTRACKED (
    echo Khong co thay doi nao de push.
    echo.
    pause
    exit /b 0
)

echo [2/5] Nhap mo ta thay doi:
set /p COMMIT_MSG=">> "

if "%COMMIT_MSG%"=="" (
    set COMMIT_MSG=Cap nhat code - %date%
)

echo.
echo [3/5] Stage toan bo thay doi...
git add -A

echo [4/5] Commit: %COMMIT_MSG%
git commit -m "%COMMIT_MSG%"
echo.

echo [5/5] Push len GitHub...
git push origin main

if %ERRORLEVEL% EQU 0 (
    echo.
    echo ========================================
    echo   THANH CONG! Code da duoc day len GitHub.
    echo   https://github.com/FINN-API-antiantigravity/RBC_Toolkit
    echo ========================================
) else (
    echo.
    echo ========================================
    echo   LOI! Khong the push.
    echo   Thu: git pull --rebase origin main
    echo ========================================
)

echo.
pause
