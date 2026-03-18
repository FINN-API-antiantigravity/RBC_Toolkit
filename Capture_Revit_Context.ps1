# ============================================================
# CAPTURE REVIT CONTEXT — Cho AI đọc dữ liệu Revit
# Tự động tìm journal mới nhất, lấy 50 dòng cuối FULL
# ============================================================

$outputFile = Join-Path $PSScriptRoot "Revit_Context.txt"

# Xóa file cũ
"=== REVIT CONTEXT CAPTURE ===" | Out-File $outputFile -Encoding utf8
"Captured at: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')" | Out-File $outputFile -Append -Encoding utf8
"" | Out-File $outputFile -Append -Encoding utf8

# ── 1. Tìm tất cả Revit versions đã cài ──
$revitLocalBase = "$env:LOCALAPPDATA\Autodesk\Revit"
$allJournalDirs = Get-ChildItem "$revitLocalBase\Autodesk Revit *\Journals" -Directory -ErrorAction SilentlyContinue

if ($allJournalDirs.Count -eq 0) {
    "!! Không tìm thấy thư mục Journals của Revit" | Out-File $outputFile -Append -Encoding utf8
    Write-Host "Không tìm thấy Revit Journals" -ForegroundColor Red
    exit
}

# ── 2. Tìm journal file mới nhất (across all Revit versions) ──
$latestJournal = $null
foreach ($dir in $allJournalDirs) {
    $journal = Get-ChildItem $dir.FullName -Filter "journal.*.txt" -File -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1
    
    if ($journal -and (!$latestJournal -or $journal.LastWriteTime -gt $latestJournal.LastWriteTime)) {
        $latestJournal = $journal
    }
}

if (!$latestJournal) {
    "!! Không tìm thấy file journal nào" | Out-File $outputFile -Append -Encoding utf8
    Write-Host "Không tìm thấy journal file" -ForegroundColor Red
    exit
}

# ── 3. Ghi thông tin journal ──
"=== REVIT JOURNAL (LATEST) ===" | Out-File $outputFile -Append -Encoding utf8
"File: $($latestJournal.FullName)" | Out-File $outputFile -Append -Encoding utf8
"Size: $([math]::Round($latestJournal.Length / 1KB, 1)) KB" | Out-File $outputFile -Append -Encoding utf8
"Last Modified: $($latestJournal.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss'))" | Out-File $outputFile -Append -Encoding utf8
"" | Out-File $outputFile -Append -Encoding utf8

# ── 4. Lấy 50 dòng cuối FULL — KHÔNG LỌC, KHÔNG BỎ SÓT ──
"--- LAST 50 LINES (FULL, UNFILTERED) ---" | Out-File $outputFile -Append -Encoding utf8
$last50 = Get-Content $latestJournal.FullName -Tail 50 -ErrorAction SilentlyContinue
$lineNum = (Get-Content $latestJournal.FullName | Measure-Object -Line).Lines
$startLine = [math]::Max(1, $lineNum - 49)

$i = $startLine
foreach ($line in $last50) {
    "[$i] $line" | Out-File $outputFile -Append -Encoding utf8
    $i++
}

"" | Out-File $outputFile -Append -Encoding utf8

# ── 5. Tìm TẤT CẢ lỗi/cảnh báo trong toàn bộ journal ──
"=== ALL ERRORS & WARNINGS IN JOURNAL ===" | Out-File $outputFile -Append -Encoding utf8
$allContent = Get-Content $latestJournal.FullName -ErrorAction SilentlyContinue
$errorLines = @()
$lineIdx = 0
foreach ($line in $allContent) {
    $lineIdx++
    if ($line -match "TaskDialog|error|exception|warning|fail|Error|Exception|WARNING|FAIL" -and 
        $line -notmatch "ErrorAction|SilentlyContinue|NoError|WarningAction") {
        $errorLines += "[$lineIdx] $line"
    }
}

if ($errorLines.Count -gt 0) {
    "Found $($errorLines.Count) error/warning lines:" | Out-File $outputFile -Append -Encoding utf8
    # Lấy 30 lỗi cuối cùng (gần nhất)
    $errorLines | Select-Object -Last 30 | Out-File $outputFile -Append -Encoding utf8
} else {
    "No errors or warnings found in this journal session." | Out-File $outputFile -Append -Encoding utf8
}

"" | Out-File $outputFile -Append -Encoding utf8

# ── 6. Tìm file Revit đang mở (từ journal) ──
"=== REVIT FILES DETECTED ===" | Out-File $outputFile -Append -Encoding utf8
$rvtFiles = @()
foreach ($line in $allContent) {
    # Pattern: Jrn.Data "File Name" , "IDOK", "path.rvt"
    if ($line -match '\.rvt"?\s*$' -or $line -match 'File Name.*\.rvt' -or $line -match 'Jrn\.Data.*\.rvt') {
        $rvtFiles += $line.Trim()
    }
}

# Lấy các tham chiếu gần nhất
$rvtFiles | Select-Object -Last 10 | Out-File $outputFile -Append -Encoding utf8

# Cũng tìm backup .rvt gần đây trong journal folder
"" | Out-File $outputFile -Append -Encoding utf8
"--- Recent .rvt backups in journal folder ---" | Out-File $outputFile -Append -Encoding utf8
$rvtBackups = Get-ChildItem $latestJournal.DirectoryName -Filter "*.rvt" -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 5
foreach ($bk in $rvtBackups) {
    "  $($bk.Name) | $([math]::Round($bk.Length / 1MB, 1)) MB | $($bk.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss'))" | Out-File $outputFile -Append -Encoding utf8
}

"" | Out-File $outputFile -Append -Encoding utf8

# ── 7. Thông tin tất cả Revit versions ──
"=== REVIT VERSIONS INSTALLED ===" | Out-File $outputFile -Append -Encoding utf8
foreach ($dir in $allJournalDirs) {
    $versionName = $dir.Parent.Name
    $journalCount = (Get-ChildItem $dir.FullName -Filter "journal.*.txt" -ErrorAction SilentlyContinue).Count
    $lastJournal = Get-ChildItem $dir.FullName -Filter "journal.*.txt" -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    $lastTime = if ($lastJournal) { $lastJournal.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss') } else { "N/A" }
    "  $versionName | $journalCount journals | Last: $lastTime" | Out-File $outputFile -Append -Encoding utf8
}

"" | Out-File $outputFile -Append -Encoding utf8
"=== END OF REVIT CONTEXT ===" | Out-File $outputFile -Append -Encoding utf8

Write-Host "XONG! Revit context đã được capture vào: $outputFile" -ForegroundColor Green
