# RBC_Toolkit - Context Packer Script
# Version: V1.0
# Mục đích: Gom toàn bộ code .cs và cấu trúc thư mục vào 1 file text để gửi cho AI

$outputFile = "RBC_Full_Context.txt"
$excludeDirs = @("bin", "obj", ".git", ".vs", "packages")

# 1. Ghi Cấu trúc thư mục (Tree Structure)
"=== RBC PROJECT STRUCTURE ===" | Out-File -FilePath $outputFile -Encoding UTF8
Get-ChildItem -Recurse -Directory | Where-Object { 
    $dir = $_; ($excludeDirs | ForEach-Object { $dir.FullName -notmatch "\\$_" }) -notcontains $false 
} | Select-Object -ExpandProperty FullName | ForEach-Object { $_.Replace($PWD.Path, "") } | Out-File -FilePath $outputFile -Append -Encoding UTF8

# 2. Ghi Nội dung Code (Source Code)
"`n=== SOURCE CODE CONTENTS ===" | Out-File -FilePath $outputFile -Append -Encoding UTF8

# Lấy tất cả file .cs, .addin, .xml (loại trừ folder rác)
Get-ChildItem -Recurse -Include *.cs, *.addin, *.xml | Where-Object { 
    $file = $_; ($excludeDirs | ForEach-Object { $file.FullName -notmatch "\\$_" }) -notcontains $false 
} | ForEach-Object {
    $relativePath = $_.FullName.Replace($PWD.Path, "")
    "`n--------------------------------------------------" | Out-File -FilePath $outputFile -Append -Encoding UTF8
    "FILE: $relativePath" | Out-File -FilePath $outputFile -Append -Encoding UTF8
    "--------------------------------------------------`n" | Out-File -FilePath $outputFile -Append -Encoding UTF8
    Get-Content $_.FullName | Out-File -FilePath $outputFile -Append -Encoding UTF8
}

Write-Host "XONG! File '$outputFile' đã được tạo. Hãy upload file này cho AI." -ForegroundColor Green