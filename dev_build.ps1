# ============================================================
# RBC TOOLKIT - DEV BUILD
# ============================================================
# 2 targets:
#   output\      = .addin (Revit startup)  - cap nhat khi Revit DONG
#   output\dev\  = Addin Manager           - LUON cap nhat duoc
#
# Cach dung:
#   .\dev_build.ps1         Build + deploy
#   .\dev_build.ps1 -Clean  Xoa output\
# ============================================================

param([switch]$Clean)

$ErrorActionPreference = "Continue"
$Root = $PSScriptRoot
$Csproj = "$Root\src\RBC.Revit\RBC.Revit.csproj"
$OutMain = "$Root\output"
$OutDev = "$Root\output\dev"

$Dlls = @(
    @{ N = "RBC.Revit.dll";                S = "src\RBC.Revit\obj\x64\Release\net48\RBC.Revit.dll" },
    @{ N = "RBC.Core.dll";                 S = "src\RBC.Core\bin\x64\Release\netstandard2.0\RBC.Core.dll" },
    @{ N = "RBC.UI.dll";                   S = "src\RBC.UI\bin\x64\Release\net48\RBC.UI.dll" },
    @{ N = "Nice3point.Revit.Toolkit.dll"; S = "src\RBC.Revit\bin\x64\Release\net48\Nice3point.Revit.Toolkit.dll" },
    @{ N = "ACadSharp.dll";                S = "src\RBC.Revit\bin\x64\Release\net48\ACadSharp.dll" }
)

if ($Clean) {
    if (Test-Path $OutMain) { Remove-Item $OutMain -Recurse -Force -ErrorAction SilentlyContinue }
    Write-Host "Cleaned output\" -ForegroundColor Green
    exit 0
}

# -- Compile --
Write-Host ""
Write-Host "=== RBC BUILD ===" -ForegroundColor Cyan
Write-Host "[1/2] Compiling..." -ForegroundColor Yellow
$log = dotnet build $Csproj -c Release --no-incremental --nologo 2>&1
if (($log | Select-String "error CS" | Measure-Object).Count -gt 0) {
    Write-Host "  FAILED:" -ForegroundColor Red
    $log | Select-String "error CS" | ForEach-Object { Write-Host "  $_" -ForegroundColor Red }
    exit 1
}
Write-Host "  OK" -ForegroundColor Green

# -- Deploy --
Write-Host "[2/2] Deploying..." -ForegroundColor Yellow

foreach ($dir in @($OutMain, $OutDev)) {
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
}

$mainOk = 0; $mainFail = 0; $devOk = 0

foreach ($d in $Dlls) {
    $src = "$Root\$($d.S)"
    if (-not (Test-Path $src)) { continue }

    # output\dev\ - luon copy duoc (Addin Manager)
    try { Copy-Item $src "$OutDev\$($d.N)" -Force; $devOk++ } catch {}

    # output\ - chi copy khi Revit dong
    try { Copy-Item $src "$OutMain\$($d.N)" -Force; $mainOk++ }
    catch { $mainFail++ }
}

# -- Summary --
Write-Host ""
if ($mainFail -eq 0) {
    Write-Host "=== DONE ===" -ForegroundColor Green
    Write-Host "  output\     : $mainOk DLLs (Revit restart)" -ForegroundColor Cyan
    Write-Host "  output\dev\ : $devOk DLLs (Addin Manager)" -ForegroundColor Cyan
}
else {
    Write-Host "=== PARTIAL ===" -ForegroundColor Yellow
    Write-Host "  output\     : LOCKED - restart Revit de cap nhat" -ForegroundColor Red
    Write-Host "  output\dev\ : $devOk DLLs - Load trong Addin Manager" -ForegroundColor Green
}
Write-Host ""
Write-Host "  Addin Manager: $OutDev\RBC.Revit.dll" -ForegroundColor White
Write-Host ""
