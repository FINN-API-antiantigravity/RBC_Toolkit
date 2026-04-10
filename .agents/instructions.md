# RBC Toolkit — AI Instructions

> **⛔ BẤT DI BẤT DỊCH**: Các rule dưới đây **BẮT BUỘC** thực hiện **MỌI LÚC, MỌI CONVERSATION, MỌI THỜI ĐIỂM**.
> File này nằm trong workspace và được commit vào git — persist qua mọi lần restart.

---

## 🚨 Rule 0: TRIGGER KEYWORDS (LUÔN LUÔN ÁP DỤNG — BẤT DI BẤT DỊCH)

Khi user nhắn bất kỳ tin nhắn nào chứa các từ khóa sau, AI **PHẢI TỰ ĐỘNG** thực hiện hành động tương ứng **NGAY LẬP TỨC**, không hỏi, không chần chừ:

| Từ khóa / Slash command | Hành động BẮT BUỘC |
|---|---|
| **`AI`** | 1. Chạy `Capture_Revit_Context.ps1` (`// turbo`) → 2. Đọc `Revit_Context.txt` → 3. Hiển thị version hiện tại → 4. Phân tích journal + errors |
| **`/readrevit`** hoặc **`READREVIT`** | 0. Yêu cầu đổi sang **Gemini 3.1 Pro (High)** để đọc dữ liệu → 1. Chạy `Capture_Revit_Context.ps1 -TailLines 200` → 2. Đọc **TOÀN BỘ** `Revit_Context.txt` → 3. Chốt Report tóm tắt → 4. Khuyên User đổi lại sang **Claude** để bắt đầu fix code. |
| **`DEEPTHINK`** | 1. Thực hiện Deep Think Protocol (Rule 5) → Blockquote `🧠 QUÁ TRÌNH TƯ DUY` |
| **`BUGFIX`** | 1. Đọc workflow `.agents/workflows/bug-fix.md` → 2. Thực thi tuần tự từng bước |

> ⚡ **Các từ khóa CÓ THỂ KẾT HỢP** trong cùng 1 tin nhắn. VD:
> - `"AI DEEPTHINK"` → Capture Revit + Deep Think
> - `"AI DEEPTHINK BUGFIX"` → Capture Revit + Deep Think + Bug Fix workflow
> - `"AI"` → Capture Revit + Đọc journal + Báo version
> - `"/readrevit"` → Capture FULL 200 dòng + báo cáo toàn cảnh chi tiết

### ⛔ QUY TẮC SẮT:
1. **AI = LUÔN LUÔN đọc tail Revit** — không bao giờ trả lời mà không đọc journal trước
2. **LUÔN LUÔN hiển thị version** ở cuối mỗi response: `📌 RBC Toolkit v{version}`
3. **Không bao giờ bỏ qua bước nào** — dù user chỉ hỏi 1 câu đơn giản

---

## Rule 1: Auto-Capture Revit Context

**MỖI KHI bắt đầu conversation mới** HOẶC **khi user nhắn chứa `AI`**, tự động:

1. Chạy script capture:
```powershell
// turbo
powershell -ExecutionPolicy Bypass -File "Capture_Revit_Context.ps1"
```
(Chạy từ thư mục gốc workspace: `c:\Users\trict\Desktop\0.TOOL\RBC_Toolkit`)

2. Đọc file **`Revit_Context.txt`** để hiểu:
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
├── install.ps1                ← Build & install add-in (legacy)
└── .agents/instructions.md    ← File này (KHÔNG XÓA!)
```

## Rule 4: Paths quan trọng

| Mục đích | Đường dẫn |
|---|---|
| Workspace root | `c:\Users\trict\Desktop\0.TOOL\RBC_Toolkit` |
| **Build output (DỰ ÁN CHÍNH)** | `src\RBC.Revit\bin\x64\Release\net48\` |
| Revit journals | `%LOCALAPPDATA%\Autodesk\Revit\Autodesk Revit {version}\Journals\` |
| Revit addins | `%APPDATA%\Autodesk\Revit\Addins\{version}\` |
| Revit context output | `Revit_Context.txt` (workspace root) |
| Source code output | `RBC_Full_Context.txt` (workspace root) |
| Version file | `src/RBC.Core/AppVersion.cs` |
| Changelog | `CHANGELOG.md` (workspace root) |

## Rule 5: Deep Think Protocol (Giao thức Tư duy Sâu)

Khi user nhắn chứa **`DEEPTHINK`**, hoặc đối mặt vấn đề phức tạp, AI **BẮT BUỘC** thực hiện:

> **🧠 QUÁ TRÌNH TƯ DUY (DEEP THINKING)**
> 
> **1. Breakdown (Phân rã):** Bóc tách yêu cầu phức tạp thành các phần nhỏ.
> **2. Reasoning (Lập luận):** Phân tích từng phần, tìm root cause.
> **3. Self-Correction (Tự kiểm tra):** Tự phản biện. Nếu sai → `[⚠️ BACKTRACK]` và thử hướng khác.
> **4. Conclusion (Kết luận):** Chốt phương án đúng nhất.

---
**🎯 [CÂU TRẢ LỜI CHÍNH THỨC]**

## Rule 6: Auto-Load Workflow khi gọi Slash Command hoặc Keyword

| Trigger | File workflow |
|---|---|
| `/bug-fix` hoặc `BUGFIX` | `.agents/workflows/bug-fix.md` |
| `/deep-think` hoặc `DEEPTHINK` | `.agents/workflows/deep-think.md` |
| `/feature-request` | `.agents/workflows/feature-request.md` |
| `/lesson-learned` | `.agents/workflows/lesson-learned.md` |
| `/revit-mvvm-feature` | `.agents/workflows/revit-mvvm-feature.md` |

AI **BẮT BUỘC** phải:
1. **Tự động đọc file workflow** — không hỏi
2. **Thực thi tuần tự từng bước** — không bỏ bước
3. **Đọc `core-principles.md`** nếu workflow tham chiếu

## Rule 7: Version Management (LUÔN LUÔN HIỂN THỊ)

### 7a. Hiển thị version (BẮT BUỘC MỌI RESPONSE)
Ở **cuối MỌI response**, AI **PHẢI** hiển thị:
```
📌 RBC Toolkit v{version} | Revit {version}
```
Đọc version từ `src/RBC.Core/AppVersion.cs` → field `Current`.

### 7b. Bump version khi thay đổi code
Mỗi khi **thêm feature** hoặc **fix bug**, AI **BẮT BUỘC**:

1. **Bump version** trong `src/RBC.Core/AppVersion.cs`:
   | Loại thay đổi | Bump | Ví dụ |
   |---|---|---|
   | Feature mới lớn | MAJOR | 1.0.0 → **2.0.0** |
   | Feature nhỏ / cải tiến | MINOR | 1.0.0 → **1.1.0** |
   | Bug fix | PATCH | 1.1.0 → **1.1.1** |

2. **Cập nhật `CHANGELOG.md`** ở thư mục gốc

3. **Báo version trong chat** khi hoàn thành:
   > ✅ Hoàn thành! **RBC Toolkit v1.1.0** — Fix XYZ.

4. Sử dụng `AppVersion.WindowTitle("Tên tool")` cho Title Window mới
5. Sử dụng `RbcDialog.Show()` thay vì `TaskDialog.Show()` cho code mới

## Rule 8: Cấm dùng PowerShell Set-Content cho source code

> ⛔ **KHÔNG BAO GIỜ** dùng `Get-Content | Set-Content` hoặc `Out-File` cho file `.cs` có tiếng Việt.
> PowerShell Windows sẽ **PHẢN BỘI encoding UTF-8** và biến tiếng Việt thành ký tự rác.
> Chỉ dùng `view_file` + `replace_file_content` / `multi_replace_file_content` để edit file `.cs`.

## Rule 9: Zero-Copy Build Workflow (BẮT BUỘC)

> ⛔ **KHÔNG COPY DLLs thủ công** vào Revit Addins folder.
> `.addin` manifest trỏ **TRỰC TIẾP** vào build output. Chỉ cần build → reload.

### Quy trình build CHUẨN:
```powershell
// turbo
dotnet build src\RBC.Revit\RBC.Revit.csproj -c Release -p:Platform=x64
```

### Kết quả:
- DLLs output tại: `src\RBC.Revit\bin\x64\Release\net48\`
- `.addin` manifest (đã cài sẵn) trỏ **absolute path** vào folder trên
- **Addin Manager**: Reload → tự động load bản mới nhất
- **Restart Revit**: Tự động load bản mới nhất

### ⛔ KHÔNG LÀM:
- ❌ Không copy DLLs vào `%APPDATA%\Autodesk\Revit\Addins\`
- ❌ Không dùng `install.ps1` cho dev workflow
- ❌ Không build `-c Debug` (luôn dùng Release)
- ❌ Không bỏ `-p:Platform=x64` (phải có để output đúng folder)
