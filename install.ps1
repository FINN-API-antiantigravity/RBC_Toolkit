# ============================================================
# RBC TOOLKIT — INSTALLER
# Cài đặt Add-in cho Revit (hỗ trợ 2022–2026)
# ============================================================
# Cách dùng:
#   Click chuột phải vào file này → "Run with PowerShell"
#   HOẶC mở PowerShell → cd vào thư mục → .\install.ps1
# ============================================================

param(
    [switch]$Uninstall,
    [switch]$Silent
)

$ErrorActionPreference = "Stop"

# ── Cấu hình ──────────────────────────────────────────────────
$AddinName     = "RBC_Toolkit"
$ToolkitFolder = Split-Path -Parent $PSScriptRoot  # Nếu chạy từ scripts\, lùi 1 cấp
# Nếu file install.ps1 nằm ở root project
if (Test-Path "$PSScriptRoot\src\RBC.Revit\RBC.Revit.csproj") {
    $ToolkitFolder = $PSScriptRoot
}

$CsprojPath    = "$ToolkitFolder\src\RBC.Revit\RBC.Revit.csproj"
$AddinFile     = "$ToolkitFolder\src\RBC.Revit\RBC_Toolkit.addin"
$BuildOutput   = "$ToolkitFolder\src\RBC.Revit\bin\x64\Release\net48"

# DLLs cần copy (không copy Revit API DLLs vì Revit đã có sẵn)
$RequiredFiles = @(
    "RBC.Revit.dll",
    "RBC.UI.dll", 
    "RBC.Core.dll",
    "Nice3point.Revit.Toolkit.dll"
)

# Revit versions hỗ trợ
$SupportedVersions = @("2022", "2023", "2024", "2025", "2026")
$RevitAddinsRoot   = "$env:APPDATA\Autodesk\Revit\Addins"

# ── Functions ──────────────────────────────────────────────────

function Write-Header {
    Write-Host ""
    Write-Host "╔══════════════════════════════════════════╗" -ForegroundColor Cyan
    Write-Host "║        RBC TOOLKIT — INSTALLER           ║" -ForegroundColor Cyan  
    Write-Host "║        Revit Add-in by Finn               ║" -ForegroundColor Cyan
    Write-Host "╚══════════════════════════════════════════╝" -ForegroundColor Cyan
    Write-Host ""
}

function Find-RevitVersions {
    $found = @()
    foreach ($ver in $SupportedVersions) {
        $addinPath = "$RevitAddinsRoot\$ver"
        # Kiểm tra thư mục addins tồn tại (= Revit version đã cài)
        if (Test-Path $addinPath) {
            $found += $ver
        }
    }
    return $found
}

function Build-Project {
    Write-Host "[1/3] Building project (Release)..." -ForegroundColor Yellow

    if (-Not (Test-Path $CsprojPath)) {
        Write-Host "  ✗ Không tìm thấy file project: $CsprojPath" -ForegroundColor Red
        Write-Host "  → Hãy chạy script từ thư mục gốc của RBC_Toolkit" -ForegroundColor Red
        return $false
    }

    # Build Release
    $buildResult = & dotnet build $CsprojPath -c Release --nologo 2>&1
    $buildExitCode = $LASTEXITCODE

    if ($buildExitCode -ne 0) {
        Write-Host "  ✗ Build thất bại!" -ForegroundColor Red
        $buildResult | Where-Object { $_ -match "error" } | ForEach-Object {
            Write-Host "    $_" -ForegroundColor Red
        }
        return $false
    }

    # Kiểm tra output
    $missingFiles = @()
    foreach ($file in $RequiredFiles) {
        if (-Not (Test-Path "$BuildOutput\$file")) {
            $missingFiles += $file
        }
    }

    if ($missingFiles.Count -gt 0) {
        Write-Host "  ✗ Build xong nhưng thiếu files:" -ForegroundColor Red
        $missingFiles | ForEach-Object { Write-Host "    - $_" -ForegroundColor Red }
        return $false
    }

    Write-Host "  ✓ Build thành công" -ForegroundColor Green
    return $true
}

function Install-Addin {
    param([string[]]$Versions)

    Write-Host "[2/3] Cài đặt Add-in..." -ForegroundColor Yellow

    $installedCount = 0

    foreach ($ver in $Versions) {
        $targetDir = "$RevitAddinsRoot\$ver"

        # Tạo subfolder riêng cho RBC Toolkit (tránh xung đột)
        $rbcDir = "$targetDir\RBC_Toolkit"
        if (-Not (Test-Path $rbcDir)) {
            New-Item -ItemType Directory -Path $rbcDir -Force | Out-Null
        }

        # Copy DLLs
        foreach ($file in $RequiredFiles) {
            $source = "$BuildOutput\$file"
            Copy-Item -Path $source -Destination "$rbcDir\$file" -Force
        }

        # Tạo .addin manifest trỏ vào subfolder
        $addinContent = @'
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns>
	<AddIn Type="Application">
		<Name>RBC Toolkit</Name>
		<Assembly>RBC_Toolkit\RBC.Revit.dll</Assembly>
		<FullClassName>RBC.Revit.App</FullClassName>
		<ClientId>1B478592-2B2E-4976-BB18-24CF1F45A7A1</ClientId>
		<VendorId>RBC</VendorId>
		<VendorDescription>RBC Toolkit by Finn</VendorDescription>
	</AddIn>
</RevitAddIns>
'@
        $addinDest = "$targetDir\$AddinName.addin"
        Set-Content -Path $addinDest -Value $addinContent -Encoding UTF8

        Write-Host "  ✓ Revit $ver" -ForegroundColor Green
        $installedCount++
    }

    Write-Host "  → Đã cài cho $installedCount phiên bản Revit" -ForegroundColor Cyan
    return $true
}

function Uninstall-Addin {
    Write-Host "[UNINSTALL] Gỡ cài đặt RBC Toolkit..." -ForegroundColor Yellow

    $removedCount = 0
    foreach ($ver in $SupportedVersions) {
        $targetDir = "$RevitAddinsRoot\$ver"
        $rbcDir = "$targetDir\RBC_Toolkit"
        $addinFile = "$targetDir\$AddinName.addin"

        $removed = $false
        if (Test-Path $rbcDir) {
            Remove-Item -Path $rbcDir -Recurse -Force
            $removed = $true
        }
        if (Test-Path $addinFile) {
            Remove-Item -Path $addinFile -Force
            $removed = $true
        }

        if ($removed) {
            Write-Host "  ✓ Đã gỡ khỏi Revit $ver" -ForegroundColor Green
            $removedCount++
        }
    }

    if ($removedCount -eq 0) {
        Write-Host "  ℹ Không tìm thấy cài đặt nào để gỡ" -ForegroundColor Gray
    } else {
        Write-Host "  → Đã gỡ $removedCount phiên bản" -ForegroundColor Cyan
    }
}

function Show-Summary {
    param([string[]]$Versions)
    
    Write-Host ""
    Write-Host "[3/3] Hoàn thành!" -ForegroundColor Green
    Write-Host ""
    Write-Host "  Đã cài đặt cho: Revit $($Versions -join ', ')" -ForegroundColor White
    Write-Host "  Vị trí DLLs:    $RevitAddinsRoot\{version}\RBC_Toolkit\" -ForegroundColor Gray
    Write-Host ""
    Write-Host "  → Khởi động lại Revit để sử dụng." -ForegroundColor Yellow
    Write-Host "  → Tab 'RBC TOOLKIT' sẽ xuất hiện trên Ribbon." -ForegroundColor Yellow
    Write-Host ""
    Write-Host "  Gỡ cài đặt: .\install.ps1 -Uninstall" -ForegroundColor Gray
    Write-Host ""
}

# ── Main ───────────────────────────────────────────────────────

Write-Header

# Uninstall mode
if ($Uninstall) {
    Uninstall-Addin
    if (-Not $Silent) {
        Write-Host ""
        Write-Host "Nhấn Enter để đóng..." -ForegroundColor Gray
        Read-Host
    }
    exit 0
}

# 1. Tìm Revit versions
$revitVersions = Find-RevitVersions

if ($revitVersions.Count -eq 0) {
    Write-Host "  ✗ Không tìm thấy Revit nào được cài đặt (kiểm tra $RevitAddinsRoot)" -ForegroundColor Red
    Write-Host ""
    Write-Host "  Các phiên bản hỗ trợ: $($SupportedVersions -join ', ')" -ForegroundColor Gray
    if (-Not $Silent) { Read-Host "Nhấn Enter để đóng" }
    exit 1
}

Write-Host "  Phát hiện Revit: $($revitVersions -join ', ')" -ForegroundColor Cyan
Write-Host ""

# 2. Build
$buildOk = Build-Project
if (-Not $buildOk) {
    if (-Not $Silent) { Read-Host "Nhấn Enter để đóng" }
    exit 1
}

# 3. Install (idempotent — chạy bao nhiêu lần cũng được)
$installOk = Install-Addin -Versions $revitVersions
if (-Not $installOk) {
    if (-Not $Silent) { Read-Host "Nhấn Enter để đóng" }
    exit 1
}

# 4. Summary
Show-Summary -Versions $revitVersions

if (-Not $Silent) {
    Write-Host "Nhấn Enter để đóng..." -ForegroundColor Gray
    Read-Host
}
