# Chỉnh sửa đường dẫn thực tế của bạn tại đây
$Source = "C:\Users\trict\Downloads\RBC_Toolkit\RBC_Toolkit"
$Destination = "C:\Users\trict\Desktop\0.TOOL\0. RBC_Toolkit"

Write-Host "--- DANG DONG BO TINH NANG PICK FACE FINISH ---" -ForegroundColor Cyan

# Lấy danh sách file loại trừ rác (bin, obj)
$files = Get-ChildItem -Path $Source -Recurse -File | Where-Object { 
    $_.FullName -notmatch "bin|obj|.git|.vs" 
}

foreach ($file in $files) {
    # Xác định đường dẫn đích tương ứng
    $relativeName = $file.FullName.Substring($Source.Length)
    $destFile = $Destination + $relativeName
    $destDir = [System.IO.Path]::GetDirectoryName($destFile)

    # Nếu file chưa có hoặc file nguồn mới hơn file đích
    if (!(Test-Path $destFile) -or ($file.LastWriteTime -gt (Get-Item $destFile).LastWriteTime)) {
        if (!(Test-Path $destDir)) { New-Item -ItemType Directory -Path $destDir -Force }
        Copy-Item -Path $file.FullName -Destination $destFile -Force
        Write-Host "Da cap nhat: $relativeName" -ForegroundColor Green
    }
}

Write-Host "`n--- DONG BO HOAN TAT ---" -ForegroundColor Yellow
Pause