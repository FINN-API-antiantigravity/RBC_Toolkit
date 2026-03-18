# ============================================================
# RBC TOOLKIT — Dong goi de chia se
# Tao file .zip san sang gui cho nguoi khac
# ============================================================
# Cach dung: .\pack.ps1
# Output: RBC_Toolkit_v{date}.zip
# ============================================================

$ErrorActionPreference = "Stop"

$ToolkitFolder = $PSScriptRoot
$CsprojPath = "$ToolkitFolder\src\RBC.Revit\RBC.Revit.csproj"
$BuildOutput = "$ToolkitFolder\src\RBC.Revit\bin\Release\net48"

$RequiredFiles = @(
    "RBC.Revit.dll",
    "RBC.UI.dll", 
    "RBC.Core.dll",
    "Nice3point.Revit.Toolkit.dll"
)

# 1. Build Release
Write-Host "[1/3] Building Release..." -ForegroundColor Yellow
& dotnet build $CsprojPath -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) {
    Write-Host "  X Build failed!" -ForegroundColor Red; exit 1
}
Write-Host "  OK Build thanh cong" -ForegroundColor Green

# 2. Tao thu muc tam
$dateStamp = Get-Date -Format "yyyyMMdd"
$packageName = "RBC_Toolkit_v$dateStamp"
$tempDir = "$env:TEMP\$packageName"

if (Test-Path $tempDir) { Remove-Item $tempDir -Recurse -Force }
New-Item -ItemType Directory -Path $tempDir -Force | Out-Null

# Copy DLLs
$dllDir = "$tempDir\files"
New-Item -ItemType Directory -Path $dllDir -Force | Out-Null
foreach ($file in $RequiredFiles) {
    Copy-Item "$BuildOutput\$file" "$dllDir\$file"
}

# Tao .addin manifest
$addinLines = @(
    '<?xml version="1.0" encoding="utf-8"?>',
    '<RevitAddIns>',
    '  <AddIn Type="Application">',
    '    <Name>RBC Toolkit</Name>',
    '    <Assembly>RBC_Toolkit\RBC.Revit.dll</Assembly>',
    '    <FullClassName>RBC.Revit.App</FullClassName>',
    '    <ClientId>1B478592-2B2E-4976-BB18-24CF1F45A7A1</ClientId>',
    '    <VendorId>RBC</VendorId>',
    '    <VendorDescription>RBC Toolkit by Finn</VendorDescription>',
    '  </AddIn>',
    '</RevitAddIns>'
)
[System.IO.File]::WriteAllLines("$dllDir\RBC_Toolkit.addin", $addinLines, [System.Text.Encoding]::UTF8)

# Tao install.ps1 don gian (chi copy, khong can build)
$installLines = @(
    '$ErrorActionPreference = "Stop"',
    '',
    'Write-Host ""',
    'Write-Host "  RBC TOOLKIT - Cai dat" -ForegroundColor Cyan',
    'Write-Host ""',
    '',
    '$SupportedVersions = @("2022","2023","2024","2025","2026")',
    '$RevitAddinsRoot = "$env:APPDATA\Autodesk\Revit\Addins"',
    '$FilesDir = "$PSScriptRoot\files"',
    '',
    '# Tim Revit',
    '$found = @()',
    'foreach ($v in $SupportedVersions) {',
    '    if (Test-Path "$RevitAddinsRoot\$v") { $found += $v }',
    '}',
    '',
    'if ($found.Count -eq 0) {',
    '    Write-Host "  X Khong tim thay Revit!" -ForegroundColor Red',
    '    Read-Host "Nhan Enter de dong"; exit 1',
    '}',
    '',
    'Write-Host "  Phat hien Revit: $($found -join ", ")" -ForegroundColor Cyan',
    '',
    'foreach ($v in $found) {',
    '    $rbcDir = "$RevitAddinsRoot\$v\RBC_Toolkit"',
    '    if (-Not (Test-Path $rbcDir)) { New-Item -ItemType Directory -Path $rbcDir -Force | Out-Null }',
    '    Copy-Item "$FilesDir\*.dll" $rbcDir -Force',
    '    Copy-Item "$FilesDir\RBC_Toolkit.addin" "$RevitAddinsRoot\$v\RBC_Toolkit.addin" -Force',
    '    Write-Host "  OK Revit $v" -ForegroundColor Green',
    '}',
    '',
    'Write-Host ""',
    'Write-Host "  Hoan thanh! Khoi dong lai Revit de su dung." -ForegroundColor Green',
    'Write-Host "  Tab RBC TOOLKIT se xuat hien tren Ribbon." -ForegroundColor Yellow',
    'Write-Host ""',
    'Read-Host "Nhan Enter de dong"'
)
[System.IO.File]::WriteAllLines("$tempDir\install.ps1", $installLines, [System.Text.Encoding]::UTF8)

# Tao INSTALL.bat
$batLines = @(
    '@echo off',
    'echo.',
    'echo   RBC TOOLKIT - Cai dat nhanh',
    'echo   Double-click file nay de cai dat',
    'echo.',
    'powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1"',
    'if %ERRORLEVEL% neq 0 (',
    '    echo   Loi: Khong chay duoc PowerShell',
    '    pause',
    ')'
)
[System.IO.File]::WriteAllLines("$tempDir\INSTALL.bat", $batLines, [System.Text.Encoding]::ASCII)

# README
$readmeLines = @(
    'RBC TOOLKIT',
    '===========',
    '',
    'CAI DAT:',
    '  1. Giai nen thu muc nay',
    '  2. Double-click vao INSTALL.bat',
    '  3. Khoi dong lai Revit',
    '  4. Tab "RBC TOOLKIT" se xuat hien tren Ribbon',
    '',
    'GO CAI DAT:',
    '  Xoa thu muc va file sau:',
    '  - %APPDATA%\Autodesk\Revit\Addins\{version}\RBC_Toolkit\',
    '  - %APPDATA%\Autodesk\Revit\Addins\{version}\RBC_Toolkit.addin',
    '',
    'HO TRO: Revit 2022, 2023, 2024, 2025, 2026',
    'TAC GIA: Finn (RBC)'
)
[System.IO.File]::WriteAllLines("$tempDir\README.txt", $readmeLines, [System.Text.Encoding]::UTF8)

# 3. Tao ZIP
$zipPath = "$ToolkitFolder\$packageName.zip"
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }

Write-Host "[2/3] Dong goi ZIP..." -ForegroundColor Yellow
Compress-Archive -Path "$tempDir\*" -DestinationPath $zipPath -Force
Write-Host "  OK Tao xong: $zipPath" -ForegroundColor Green

# Cleanup
Remove-Item $tempDir -Recurse -Force

# Summary
$zipSize = [math]::Round((Get-Item $zipPath).Length / 1MB, 1)
Write-Host ""
Write-Host "[3/3] Hoan thanh!" -ForegroundColor Green
Write-Host "  File: $packageName.zip ($zipSize MB)" -ForegroundColor Cyan
Write-Host "  -> Gui file ZIP nay cho nguoi khac" -ForegroundColor Yellow
Write-Host "  -> Ho chi can giai nen -> double-click INSTALL.bat" -ForegroundColor Yellow
Write-Host ""
