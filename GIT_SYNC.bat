@echo off
chcp 65001 >nul
title GIT SYNC - RBC_Toolkit
echo ========================================
echo   GIT SYNC - Pull truoc, Push sau
echo ========================================
echo.

cd /d "%~dp0"

:: Fix safe directory
git config --global --add safe.directory "%cd:\=/%"

echo [1/6] Kiem tra thay doi local...
git status --short
echo.

echo [2/6] Pull code moi nhat tu GitHub...
git pull --rebase origin main

if %ERRORLEVEL% NEQ 0 (
    echo LOI khi pull! Co the co conflict.
    echo Hay giai quyet conflict roi chay lai.
    pause
    exit /b 1
)

echo.

:: Check if there are local changes to push
git diff --quiet --exit-code 2>nul
set DIFF_RESULT=%ERRORLEVEL%
git diff --cached --quiet --exit-code 2>nul
set CACHED_RESULT=%ERRORLEVEL%
for /f %%i in ('git ls-files --others --exclude-standard') do set HAS_UNTRACKED=1

if "%DIFF_RESULT%"=="0" if "%CACHED_RESULT%"=="0" if not defined HAS_UNTRACKED (
    echo [OK] Code da dong bo. Khong co thay doi local de push.
    echo.
    pause
    exit /b 0
)

echo [3/6] Co thay doi local. Nhap mo ta:
set /p COMMIT_MSG=">> "

if "%COMMIT_MSG%"=="" (
    set COMMIT_MSG=Sync code - %date%
)

echo.
echo [4/6] Stage toan bo thay doi...
git add -A

echo [5/6] Commit: %COMMIT_MSG%
git commit -m "%COMMIT_MSG%"
echo.

echo [6/6] Push len GitHub...
git push origin main

if %ERRORLEVEL% EQU 0 (
    echo.
    echo ========================================
    echo   DONG BO THANH CONG!
    echo   https://github.com/FINN-API-antiantigravity/RBC_Toolkit
    echo ========================================
) else (
    echo.
    echo   LOI khi push! Kiem tra credentials.
)

echo.
pause
