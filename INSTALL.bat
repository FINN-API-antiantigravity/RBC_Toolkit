@echo off
:: ============================================================
:: RBC TOOLKIT — Cài đặt nhanh
:: Double-click file này để cài đặt
:: ============================================================
echo.
echo   RBC TOOLKIT — Cai dat nhanh
echo   ============================
echo.

:: Chạy PowerShell script với Execution Policy bypass
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1"

:: Nếu PowerShell không khả dụng
if %ERRORLEVEL% neq 0 (
    echo.
    echo   Loi: Khong the chay PowerShell.
    echo   Hay chay thu cong: Click phai install.ps1 → Run with PowerShell
    echo.
    pause
)
