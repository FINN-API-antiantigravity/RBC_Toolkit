# RBC Toolkit — AI Instructions

> **QUAN TRỌNG**: Các rule dưới đây phải được thực hiện **tự động** mỗi khi bắt đầu conversation.
> File này nằm trong workspace và được commit vào git, nên sẽ **persist** qua mọi lần restart hoặc chuyển thiết bị.

## Rule 1: Auto-Capture Revit Context

**Mỗi khi bắt đầu task liên quan đến Revit hoặc RBC Toolkit**, AI phải:

1. Chạy script capture:
```powershell
// turbo
powershell -ExecutionPolicy Bypass -File "Capture_Revit_Context.ps1"
```
(Chạy từ thư mục gốc workspace: `c:\Users\trict\Desktop\0.TOOL\RBC_Toolkit`)

2. Đọc file **`Revit_Context.txt`** (output của script trên) để hiểu:
   - File Revit nào đang mở
   - 50 dòng cuối journal (full, không lọc) — thao tác gần nhất
   - Tất cả lỗi/warning từ Revit
   - Backup files gần đây
   - Version Revit đang dùng

3. Nếu user hỏi về lỗi Revit → tìm trong phần `ALL ERRORS & WARNINGS` 
4. Nếu user hỏi về thao tác gần đây → đọc phần `LAST 50 LINES`

## Rule 2: Auto-Read Source Code (khi cần)

Nếu cần hiểu source code toàn dự án:
```powershell
// turbo
powershell -ExecutionPolicy Bypass -File "Pack_Project.ps1"
```
Sau đó đọc file **`RBC_Full_Context.txt`**.

## Rule 3: Project Structure

```
RBC_Toolkit/
├── src/
│   ├── RBC.Core/        # Core logic, models, MVVM base
│   ├── RBC.Revit/       # Revit commands, services, handlers  
│   ├── RBC.Revit.2025/  # Revit 2025 specific
│   └── RBC.UI/          # WPF Views & ViewModels
├── Capture_Revit_Context.ps1  ← Script capture Revit data
├── Pack_Project.ps1           ← Script capture source code
├── install.ps1                ← Build & install add-in
└── .agents/instructions.md   ← File này (KHÔNG XÓA!)
```

## Rule 4: Paths quan trọng

| Mục đích | Đường dẫn |
|---|---|
| Workspace root | `c:\Users\trict\Desktop\0.TOOL\RBC_Toolkit` |
| Revit journals | `%LOCALAPPDATA%\Autodesk\Revit\Autodesk Revit {version}\Journals\` |
| Revit addins | `%APPDATA%\Autodesk\Revit\Addins\{version}\` |
| Revit context output | `Revit_Context.txt` (workspace root) |
| Source code output | `RBC_Full_Context.txt` (workspace root) |
