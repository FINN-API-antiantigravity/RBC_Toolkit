---
description: 🚀 Quy trình phát triển tính năng mới (Feature Request) cho RBC Toolkit
---

# 🚀 Feature Request Workflow — RBC Toolkit

Quy trình tiếp nhận, thiết kế và triển khai tính năng mới cho RBC Toolkit Revit Addin.

> [!NOTE]
> **Bắt buộc đọc** [core-principles.md](core-principles.md) trước khi bắt đầu.
> Review `.agents/lesson_learned.md` để kiểm tra lessons liên quan.

---

## ⚠️ QUY TẮC INCREMENTAL TESTING BẮT BUỘC

> [!IMPORTANT]
> **Step-by-Step Verification (SSV)**: Khi triển khai logic code, agent **BẮT BUỘC** phải:
> 1. **Chia nhỏ logic thành từng bước** (micro-tasks) có thể test độc lập.
> 2. **Viết code test cho từng bước** để User verify kết quả trung gian.
> 3. **Build & yêu cầu User reload Addin Manager** sau mỗi bước logic.
> 4. **Chờ User xác nhận** bước hiện tại đúng rồi mới viết logic tiếp.
> 5. **KHÔNG được viết toàn bộ logic một lần** rồi mới test.

### Ví dụ: Feature "Tự động tạo Opening từ CAD"
```
Bước 1: Viết code lấy CAD geometry
   → Build → User reload Addin Manager → test
   → User xác nhận: "Geometry đúng" ✅
   
Bước 2: Viết code nhận diện boundary
   → Build → User reload Addin Manager → test
   → User xác nhận: "Boundary đúng" ✅
   
Bước 3: Viết code tạo Opening
   → Build → User reload → test final
   → User xác nhận hoàn thành ✅
```

### Cách viết code test:
```csharp
// Debug output — dùng RbcDialog
var elements = GetCadGeometry(cadLink);
RbcDialog.Show("SSV Check", $"Tìm thấy {elements.Count} elements. Đúng chưa?");
```

---

## 🛠️ Các Giai Đoạn Phát Triển

### Giai Đoạn 1: 📋 [Analysis] - Phân tích yêu cầu
**Mục tiêu**: Xác định phạm vi (Scope) và tính khả thi.

1. **Duyệt Lesson Learned (BẮT BUỘC)**:
   - Truy cập `.agents/lesson_learned.md`.
   - Xem lại các bài học từ các tính năng trước.
2. **Lấy yêu cầu**:
   - User mô tả tính năng mong muốn.
   - Xác định đối tượng sử dụng và mục tiêu cuối cùng.
3. **Nghiên cứu khả thi**:
   - Kiểm tra Revit API có hỗ trợ không.
   - Tìm kiếm các giải pháp tương tự.
4. **Lập kế hoạch SSV**:
   - Liệt kê các micro-tasks sẽ triển khai.
   - Xác định output test được của từng bước.
   - **Check-in với User** trước khi bắt đầu implement.

### Giai Đoạn 2: 📐 [Design] - Thiết kế Hệ thống & UI
**Mục tiêu**: Xây dựng cấu trúc bền vững.

1. **Thiết kế UI/UX**: Phác thảo giao diện WPF (nếu có).
2. **Thiết kế Data Model**: Xác định các class dữ liệu — đặt trong `RBC.Core/Models/`.
3. **Xác định logic nghiệp vụ**: Xử lý dữ liệu Revit — đặt trong `RBC.Revit/Services/`.

### Giai Đoạn 3: 💻 [Implementation] - Triển khai code TỪNG BƯỚC
**Mục tiêu**: Viết code sạch, đúng chuẩn MVVM.

> [!CAUTION]
> **ÁP DỤNG SSV TẠI ĐÂY**: Tuân thủ Step-by-Step Verification.
> Nếu phát hiện complexity mới → **DỪNG, re-plan ngay**.

1. **Cấu trúc file theo project**:
   | Loại file | Đặt tại |
   |---|---|
   | Command (IExternalCommand) | `src/RBC.Revit/Commands/` |
   | Service (logic nghiệp vụ) | `src/RBC.Revit/Services/` |
   | Handler (IExternalEventHandler) | `src/RBC.Revit/Handlers/` |
   | Model (POCO data) | `src/RBC.Core/Models/` |
   | ViewModel | `src/RBC.UI/ViewModels/` hoặc `src/RBC.Core/ViewModels/` |
   | View (XAML) | `src/RBC.UI/Views/` |

2. **Viết Logic THEO TỪNG BƯỚC** với SSV.
3. **SDK-style csproj**: Không cần đăng ký file mới — tự động include.
4. **Đăng ký Ribbon**: Cập nhật `src/RBC.Revit/App.cs` để thêm nút bấm.
5. **Dùng `RbcDialog.Show()`** thay vì `TaskDialog.Show()` cho dialog mới.
6. **Dùng `AppVersion.WindowTitle("Tên tool")`** cho Title Window.

### Giai Đoạn 4: 🏁 [Deployment & QA] - Kiểm thử & Bàn giao
**Mục tiêu**: Đảm bảo chất lượng sản phẩm cuối.

> [!CAUTION]
> Tự hỏi: **"Một staff engineer có approve code này không?"**

1. **Build & Deploy**:
   // turbo
   ```powershell
   powershell -ExecutionPolicy Bypass -File dev_build.ps1
   ```
   Output: `output\dev\` (Addin Manager) + `output\` (Revit restart)
2. **Test qua Addin Manager**: Load `output\dev\RBC.Revit.dll` trong Addin Manager.
3. **Bump version**: Cập nhật `src/RBC.Core/AppVersion.cs` + `CHANGELOG.md`.
4. **Cập nhật `.agents/lesson_learned.md`** nếu có bài học mới.

---

## 🏗️ Quy trình Build & Test cho RBC Toolkit

> [!IMPORTANT]
> **Luôn dùng `dev_build.ps1`**:
> ```powershell
> powershell -ExecutionPolicy Bypass -File dev_build.ps1
> ```
> - **Revit đang mở**: Load `output\dev\RBC.Revit.dll` trong Addin Manager
> - **Restart Revit**: Đóng Revit → dev_build → mở Revit (load từ `output\`)

---

## Checklist Tính Năng Mới
- [ ] Requirements đã rõ ràng và khả thi.
- [ ] UI thân thiện, tuân thủ Style Guide của dự án.
- [ ] Đã handle các trường hợp ngoại lệ (Edge cases).
- [ ] Staff engineer sẽ approve code này.
- [ ] Đã đăng ký nút bấm vào Ribbon (`src/RBC.Revit/App.cs`).
- [ ] Build thành công: `dotnet build -c Release`.
- [ ] Đã install và test qua Addin Manager.
- [ ] Đã bump version + cập nhật `CHANGELOG.md`.
- [ ] Đã cập nhật `.agents/lesson_learned.md` (nếu có correction).
- [ ] **Mọi bước logic đã được User test và xác nhận (SSV)**.
