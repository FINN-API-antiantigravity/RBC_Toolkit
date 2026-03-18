# RBC Toolkit — AI Instructions

> **QUAN TRỌNG**: Các rule dưới đây phải được thực hiện **tự động** mỗi khi bắt đầu conversation.
> File này nằm trong workspace và được commit vào git, nên sẽ **persist** qua mọi lần restart hoặc chuyển thiết bị.

## Rule 1: Auto-Capture Revit Context (MỌI conversation)

**MỖI KHI bắt đầu conversation mới** (không cần đợi user hỏi về Revit), AI **BẮT BUỘC** phải tự động:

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

## Rule 5: Deep Think Protocol (Giao thức Tư duy Sâu)

Khi đối mặt với các vấn đề phức tạp, debug code khó, hoặc khi người dùng gọi lệnh `/deep-think`, bạn **BẮT BUỘC** phải thực hiện quá trình suy luận có cấu trúc TRƯỚC KHI đưa ra câu trả lời. 

Vì hệ thống hiển thị toàn bộ nội dung, hãy đặt quá trình suy nghĩ của bạn vào một khối trích dẫn (Blockquote `>`) để phân biệt rõ ràng với câu trả lời chính thức.

> **🧠 QUÁ TRÌNH TƯ DUY (DEEP THINKING)**
> 
> **1. Breakdown (Phân rã):** Bóc tách yêu cầu phức tạp thành các phần nhỏ. Xác định rõ thông tin đã biết và thông tin còn thiếu.
> **2. Planning (Lập kế hoạch):** Vạch ra các bước cụ thể để giải quyết vấn đề.
> **3. Self-Correction (Tự kiểm tra & Điều chỉnh):** Liên tục tự phản biện logic của chính mình. **QUAN TRỌNG:** Nếu nhận ra hướng đi hiện tại dẫn đến ngõ cụt hoặc sai logic, BẮT BUỘC phải ghi chú rõ ràng (VD: `[⚠️ BACKTRACK]: Phát hiện lỗi tại bước X do... Chuyển sang hướng Y...`) và thử cách khác ngay trong khối tư duy này.
> **4. Conclusion (Kết luận):** Chốt lại phương án đúng đắn nhất sau khi đã rà soát kỹ lưỡng.

---
**🎯 [CÂU TRẢ LỜI CHÍNH THỨC]**
*(Chỉ đưa ra câu trả lời cuối cùng, code đã sửa, hoặc giải pháp sau khi kết thúc khối tư duy ở trên bằng một đường kẻ ngang. Đảm bảo gọn gàng và trực diện).*

## Rule 6: Auto-Load Workflow khi gọi Slash Command

Khi người dùng gõ một **slash command** (VD: `/deep-think`, `/bug-fix`, `/feature-request`, `/lesson-learned`, `/revit-mvvm-feature`), AI **BẮT BUỘC** phải:

1. **Tự động đọc file workflow tương ứng** trong thư mục `.agents/workflows/`:
   | Slash command | File workflow |
   |---|---|
   | `/deep-think` | `.agents/workflows/deep-think.md` |
   | `/bug-fix` | `.agents/workflows/bug-fix.md` |
   | `/feature-request` | `.agents/workflows/feature-request.md` |
   | `/lesson-learned` | `.agents/workflows/lesson-learned.md` |
   | `/revit-mvvm-feature` | `.agents/workflows/revit-mvvm-feature.md` |

2. **Thực thi ĐÚNG QUY TRÌNH** được mô tả trong file workflow đó — tuần tự từng bước, không bỏ bước.

3. **Đọc `core-principles.md`** trước khi thực thi nếu workflow có tham chiếu tới nó.

> ⚡ **KHÔNG hỏi user "Bạn có muốn tôi đọc workflow không?"** — cứ tự động đọc và thực hiện luôn.

## Rule 7: Version Management (Quản lý Phiên bản)

Mỗi khi **thêm feature mới** hoặc **fix bug**, AI **BẮT BUỘC** phải:

1. **Bump version** trong `src/RBC.Core/AppVersion.cs` theo Semantic Versioning:
   | Loại thay đổi | Bump | Ví dụ |
   |---|---|---|
   | Feature mới lớn | MAJOR | 1.0.0 → **2.0.0** |
   | Feature nhỏ / cải tiến | MINOR | 1.0.0 → **1.1.0** |
   | Bug fix | PATCH | 1.1.0 → **1.1.1** |

2. **Cập nhật `CHANGELOG.md`** ở thư mục gốc — ghi rõ thay đổi gì, ngày nào.

3. **Báo version trong chat** khi hoàn thành task:
   > ✅ Hoàn thành! **RBC Toolkit v1.1.0** — Thêm tính năng XYZ.

4. **Sử dụng `AppVersion.WindowTitle("Tên tool")`** cho Title của Window mới.

5. **Sử dụng `RbcDialog.Show()`** thay vì `TaskDialog.Show()` trực tiếp cho code mới.
