# ============================================================
# CAPTURE REVIT CONTEXT — Toàn cảnh Revit cho AI
# Lấy TẤT CẢ dữ liệu: journal, commands, errors, files, addins
# ============================================================

param(
    [int]$TailLines = 200  # Mặc định 200 dòng cuối, có thể tùy chỉnh
)

$outputFile = Join-Path $PSScriptRoot "Revit_Context.txt"

# Xóa file cũ
"=== REVIT CONTEXT CAPTURE (FULL) ===" | Out-File $outputFile -Encoding utf8
"Captured at: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')" | Out-File $outputFile -Append -Encoding utf8
"Tail lines: $TailLines" | Out-File $outputFile -Append -Encoding utf8
"" | Out-File $outputFile -Append -Encoding utf8

# ── 1. Tìm tất cả Revit versions đã cài ──
$revitLocalBase = "$env:LOCALAPPDATA\Autodesk\Revit"
$allJournalDirs = Get-ChildItem "$revitLocalBase\Autodesk Revit *\Journals" -Directory -ErrorAction SilentlyContinue

if ($allJournalDirs.Count -eq 0) {
    "!! Không tìm thấy thư mục Journals của Revit" | Out-File $outputFile -Append -Encoding utf8
    Write-Host "Không tìm thấy Revit Journals" -ForegroundColor Red
    exit
}

# ── 2. Tìm journal file mới nhất ──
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

# ── 3. Thông tin journal ──
"=== REVIT JOURNAL (LATEST) ===" | Out-File $outputFile -Append -Encoding utf8
"File: $($latestJournal.FullName)" | Out-File $outputFile -Append -Encoding utf8
"Size: $([math]::Round($latestJournal.Length / 1KB, 1)) KB" | Out-File $outputFile -Append -Encoding utf8
"Last Modified: $($latestJournal.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss'))" | Out-File $outputFile -Append -Encoding utf8
$totalLines = (Get-Content $latestJournal.FullName | Measure-Object -Line).Lines
"Total Lines: $totalLines" | Out-File $outputFile -Append -Encoding utf8
"" | Out-File $outputFile -Append -Encoding utf8

# ── 4. Lấy N dòng cuối FULL — KHÔNG LỌC, KHÔNG BỎ SÓT ──
"--- LAST $TailLines LINES (FULL, UNFILTERED) ---" | Out-File $outputFile -Append -Encoding utf8
$lastN = Get-Content $latestJournal.FullName -Tail $TailLines -ErrorAction SilentlyContinue
$startLine = [math]::Max(1, $totalLines - $TailLines + 1)

$i = $startLine
foreach ($line in $lastN) {
    "[$i] $line" | Out-File $outputFile -Append -Encoding utf8
    $i++
}
"" | Out-File $outputFile -Append -Encoding utf8

# ── 5. TẤT CẢ TaskDialog (hộp thoại từ Revit + add-in) ──
"=== ALL TASKDIALOGS IN SESSION ===" | Out-File $outputFile -Append -Encoding utf8
$allContent = Get-Content $latestJournal.FullName -ErrorAction SilentlyContinue
$taskDialogs = @()
$lineIdx = 0
foreach ($line in $allContent) {
    $lineIdx++
    if ($line -match "TaskDialog|TaskDialogResult") {
        $taskDialogs += "[$lineIdx] $line"
    }
}
if ($taskDialogs.Count -gt 0) {
    "Found $($taskDialogs.Count) TaskDialog entries:" | Out-File $outputFile -Append -Encoding utf8
    $taskDialogs | Out-File $outputFile -Append -Encoding utf8
} else {
    "No TaskDialogs in this session." | Out-File $outputFile -Append -Encoding utf8
}
"" | Out-File $outputFile -Append -Encoding utf8

# ── 6. TẤT CẢ External Commands (RBC Toolkit + các add-in khác) ──
"=== ALL EXTERNAL COMMANDS EXECUTED ===" | Out-File $outputFile -Append -Encoding utf8
$commands = @()
$lineIdx = 0
foreach ($line in $allContent) {
    $lineIdx++
    if ($line -match "ExternalCommand|AddInEvent|ExternalEventExecution|API External Command") {
        $commands += "[$lineIdx] $line"
    }
}
if ($commands.Count -gt 0) {
    "Found $($commands.Count) command executions:" | Out-File $outputFile -Append -Encoding utf8
    $commands | Out-File $outputFile -Append -Encoding utf8
} else {
    "No external commands in this session." | Out-File $outputFile -Append -Encoding utf8
}
"" | Out-File $outputFile -Append -Encoding utf8

# ── 7. TẤT CẢ lỗi/cảnh báo ──
"=== ALL ERRORS & WARNINGS ===" | Out-File $outputFile -Append -Encoding utf8
$errorLines = @()
$lineIdx = 0
foreach ($line in $allContent) {
    $lineIdx++
    if ($line -match "API_ERROR|DBG_INFO|error|exception|FAIL|warning" -and 
        $line -notmatch "ErrorAction|SilentlyContinue|NoError|WarningAction|_error") {
        $errorLines += "[$lineIdx] $line"
    }
}
if ($errorLines.Count -gt 0) {
    "Found $($errorLines.Count) error/warning lines:" | Out-File $outputFile -Append -Encoding utf8
    $errorLines | Out-File $outputFile -Append -Encoding utf8
} else {
    "No errors or warnings in this session." | Out-File $outputFile -Append -Encoding utf8
}
"" | Out-File $outputFile -Append -Encoding utf8

# ── 8. User actions (thao tác người dùng) ──
"=== USER ACTIONS (Commands, Selections, Modifications) ===" | Out-File $outputFile -Append -Encoding utf8
$actions = @()
$lineIdx = 0
foreach ($line in $allContent) {
    $lineIdx++
    if ($line -match "Jrn\.Command|Jrn\.RibbonEvent|Jrn\.KeyboardEvent|Jrn\.PushButton") {
        $actions += "[$lineIdx] $line"
    }
}
if ($actions.Count -gt 0) {
    "Found $($actions.Count) user actions:" | Out-File $outputFile -Append -Encoding utf8
    $actions | Out-File $outputFile -Append -Encoding utf8
} else {
    "No recorded user actions." | Out-File $outputFile -Append -Encoding utf8
}
"" | Out-File $outputFile -Append -Encoding utf8

# ── 9. File Revit đang mở ──
"=== REVIT FILES OPENED ===" | Out-File $outputFile -Append -Encoding utf8
$rvtFiles = @()
foreach ($line in $allContent) {
    if ($line -match '\.rvt"?\s*$' -or $line -match 'File Name.*\.rvt' -or $line -match 'Jrn\.Data.*\.rvt' -or $line -match 'AFileNavDialog.*\.rvt') {
        $rvtFiles += $line.Trim()
    }
}
$rvtFiles | Select-Object -Last 10 | Out-File $outputFile -Append -Encoding utf8

"" | Out-File $outputFile -Append -Encoding utf8
"--- Recent .rvt backups ---" | Out-File $outputFile -Append -Encoding utf8
Get-ChildItem $latestJournal.DirectoryName -Filter "*.rvt" -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 5 |
    ForEach-Object {
        "  $($_.Name) | $([math]::Round($_.Length / 1MB, 1)) MB | $($_.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss'))"
    } | Out-File $outputFile -Append -Encoding utf8

"" | Out-File $outputFile -Append -Encoding utf8

# ── 10. Revit versions ──
"=== REVIT VERSIONS INSTALLED ===" | Out-File $outputFile -Append -Encoding utf8
foreach ($dir in $allJournalDirs) {
    $versionName = $dir.Parent.Name
    $journalCount = (Get-ChildItem $dir.FullName -Filter "journal.*.txt" -ErrorAction SilentlyContinue).Count
    $lastJ = Get-ChildItem $dir.FullName -Filter "journal.*.txt" -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    $lastTime = if ($lastJ) { $lastJ.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss') } else { "N/A" }
    "  $versionName | $journalCount journals | Last: $lastTime" | Out-File $outputFile -Append -Encoding utf8
}

# ── 11. Installed Add-ins ──
"" | Out-File $outputFile -Append -Encoding utf8
"=== INSTALLED REVIT ADDINS ===" | Out-File $outputFile -Append -Encoding utf8
$addinsRoot = "$env:APPDATA\Autodesk\Revit\Addins"
Get-ChildItem "$addinsRoot\*\*.addin" -ErrorAction SilentlyContinue |
    Sort-Object Directory |
    ForEach-Object {
        "  [$($_.Directory.Name)] $($_.Name)"
    } | Out-File $outputFile -Append -Encoding utf8

# ── 12. RBC Toolkit version ──
"" | Out-File $outputFile -Append -Encoding utf8
"=== RBC TOOLKIT STATUS ===" | Out-File $outputFile -Append -Encoding utf8
$versionFile = Join-Path $PSScriptRoot "src\RBC.Core\AppVersion.cs"
if (Test-Path $versionFile) {
    $versionContent = Get-Content $versionFile -Raw
    if ($versionContent -match 'Current\s*=\s*"([^"]+)"') {
        "  Version: $($Matches[1])" | Out-File $outputFile -Append -Encoding utf8
    }
}
$rbcDll = "$addinsRoot\2023\RBC_Toolkit\RBC.Revit.dll"
if (Test-Path $rbcDll) {
    $dllInfo = Get-Item $rbcDll
    "  Installed DLL: $($dllInfo.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss')) ($([math]::Round($dllInfo.Length / 1KB, 1)) KB)" | Out-File $outputFile -Append -Encoding utf8
} else {
    "  RBC Toolkit NOT installed in Revit 2023 Addins" | Out-File $outputFile -Append -Encoding utf8
}

"" | Out-File $outputFile -Append -Encoding utf8

# ── 13. RBC Runtime Log (ghi bởi RbcLogger trong tool) ──
"=== RBC RUNTIME LOG (TOOL EXECUTION) ===" | Out-File $outputFile -Append -Encoding utf8
$runtimeLog = Join-Path $PSScriptRoot "RBC_Runtime_Log.txt"
if (Test-Path $runtimeLog) {
    $logInfo = Get-Item $runtimeLog
    "File: $runtimeLog" | Out-File $outputFile -Append -Encoding utf8
    "Last Modified: $($logInfo.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss'))" | Out-File $outputFile -Append -Encoding utf8
    "" | Out-File $outputFile -Append -Encoding utf8
    Get-Content $runtimeLog -Encoding UTF8 | Out-File $outputFile -Append -Encoding utf8
} else {
    "No runtime log found (RBC_Runtime_Log.txt). Tools haven't been run yet in this session." | Out-File $outputFile -Append -Encoding utf8
}

"" | Out-File $outputFile -Append -Encoding utf8

# ── 14. RBC Element Dump (ghi bởi Cmd_DebugElementInfo) ──
"=== RBC ELEMENT DUMP (LAST INSPECTION) ===" | Out-File $outputFile -Append -Encoding utf8
$elementDump = Join-Path $PSScriptRoot "RBC_Element_Dump.txt"
if (Test-Path $elementDump) {
    $dumpInfo = Get-Item $elementDump
    "File: $elementDump" | Out-File $outputFile -Append -Encoding utf8
    "Last Modified: $($dumpInfo.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss'))" | Out-File $outputFile -Append -Encoding utf8
    "" | Out-File $outputFile -Append -Encoding utf8
    Get-Content $elementDump -Encoding UTF8 | Out-File $outputFile -Append -Encoding utf8
} else {
    "No element dump found (RBC_Element_Dump.txt). Use Debug Element Info tool in Revit to inspect an element." | Out-File $outputFile -Append -Encoding utf8
}

"" | Out-File $outputFile -Append -Encoding utf8
"=== END OF REVIT CONTEXT ===" | Out-File $outputFile -Append -Encoding utf8

Write-Host "XONG! Revit context FULL đã capture vào: $outputFile" -ForegroundColor Green
