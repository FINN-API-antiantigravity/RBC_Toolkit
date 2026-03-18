# 1. Tên file đầu ra sẽ chứa toàn bộ dự án
$outputFile = "RBC_Full_Context.txt"

# 2. Xóa dữ liệu cũ nếu có
"=== RBC PROJECT STRUCTURE ===" | Out-File $outputFile -Encoding utf8

# 3. Ghi cấu trúc thư mục (Bỏ qua các thư mục rác bin, obj, git)
Get-ChildItem -Recurse -Directory | Where-Object { 
    $_.FullName -notmatch "bin|obj|.git|.vs" 
} | Select-Object -ExpandProperty FullName | Out-File $outputFile -Append -Encoding utf8

# 4. Ghi nội dung code (.cs, .lsp, .addin)
"`n=== SOURCE CODE CONTENTS ===" | Out-File $outputFile -Append -Encoding utf8
$files = Get-ChildItem -Recurse -Include *.cs, *.lsp, *.addin | Where-Object {
    $_.FullName -notmatch "bin|obj|.git|.vs"
}

foreach ($file in $files) {
    "--------------------------------------------------" | Out-File $outputFile -Append -Encoding utf8
    "FILE: $($file.FullName)" | Out-File $outputFile -Append -Encoding utf8
    "--------------------------------------------------" | Out-File $outputFile -Append -Encoding utf8
    Get-Content $file.FullName | Out-File $outputFile -Append -Encoding utf8
    "`n" | Out-File $outputFile -Append -Encoding utf8
}

Write-Host "XONG! Dự án đã được đóng gói vào file: $outputFile" -ForegroundColor Green
Pause