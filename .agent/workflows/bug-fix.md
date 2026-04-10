---
description: 🐛 Quy trình xử lý lỗi (Bug Fix) cho RBC Toolkit
---

# 🐛 Bug Fix Workflow — RBC Toolkit

Quy trình điều tra và khắc phục lỗi cho RBC Toolkit Revit Addin.

> [!NOTE]
> **Bắt buộc đọc** [core-principles.md](core-principles.md) trước khi bắt đầu.
> Review `.agents/lesson_learned.md` để kiểm tra lessons liên quan đến bug này.

---

## ⚠️ QUY TẮC INCREMENTAL TESTING BẮT BUỘC

> [!IMPORTANT]
> **Step-by-Step Verification (SSV)**: Khi sửa lỗi, agent **BẮT BUỘC** phải:
> 1. **Chia nhỏ fix thành từng bước** có thể test độc lập.
> 2. **Viết code test cho từng bước** để User có thể verify kết quả trung gian.
> 3. **Build & yêu cầu User reload Addin Manager** sau mỗi thay đổi logic.
> 4. **Chờ User xác nhận** bước hiện tại đúng rồi mới sửa tiếp.
> 5. **KHÔNG được sửa nhiều chỗ một lần** rồi mới test.

### Ví dụ: Fix lỗi "Shaft boundary sai khi có profile < 3 curves"
```
Bước 1: Thêm debug log để xem profile curve count
   → Build → User reload Addin Manager → test
   → User xác nhận: "Profile đang có 2 curves thay vì 4" ✅
   
Bước 2: Sửa logic tạo profile khi < 3 curves
   → Build → User reload Addin Manager → test
   → User xác nhận: "Profile đã có 4 curves" ✅
   
Bước 3: Áp dụng tạo Shaft với profile mới
   → Build → User reload → test final
   → User xác nhận: "Shaft đã tạo đúng" ✅
```

### Cách viết code test cho từng bước:
```csharp
// Debug output để User verify — dùng RbcDialog thay TaskDialog
RbcDialog.Show("SSV Check", $"Profile có {curves.Count} curves. Đúng chưa?");
```

---

## 🤖 Nguyên tắc Autonomous Bug Fixing

> [!IMPORTANT]
> Khi nhận bug report → **tự chủ fix**, không hỏi User hướng dẫn từng bước.
> - Tự tìm logs, errors, Revit journal → resolve.
> - **Zero context switching** cho User.
> - Chỉ hỏi User khi **thực sự thiếu thông tin** (file Revit mẫu, điều kiện tái hiện đặc biệt).
> - Nếu fix đang sai hướng (>2 lần thử thất bại) → **DỪNG, re-plan ngay**.

---

## 🛠️ Các Giai Đoạn Xử Lý

### Giai Đoạn 0: 📋 [Plan] - Lập kế hoạch
**Mục tiêu**: Ghi plan trước khi bắt đầu.

1. **Chạy Capture Revit Context** để đọc journal/errors gần nhất.
2. **Tạo checklist** với các bước dự kiến.
3. **Check-in với User** nếu task phức tạp (≥3 bước hoặc có quyết định kiến trúc).

### Giai Đoạn 1: 🔍 [Diagnostic] - Tái hiện & Phân tích
**Mục tiêu**: Hiểu rõ vấn đề và tìm ra nguyên nhân gốc rễ (Root Cause).

1. **Duyệt Lesson Learned (BẮT BUỘC)**:
   - Truy cập `.agents/lesson_learned.md`.
   - Kiểm tra các lỗi tương tự đã từng xảy ra.
2. **Thu thập thông tin**:
   - Đọc `Revit_Context.txt` — kiểm tra errors/warnings từ journal.
   - Yêu cầu User cung cấp ảnh chụp hoặc file Revit mẫu nếu cần.
3. **Tái hiện lỗi**:
   - Kiểm tra logic trong code tại các vị trí nghi vấn.
4. **Phân tích nguyên nhân**:
   - Xác định lỗi thuộc nhóm nào: `NullReferenceException`, `InvalidOperationException` (do Transaction), `Revit API version compatibility`, hay `UI binding error`.
5. **Lập kế hoạch SSV**:
   - Liệt kê các bước fix và cách test từng bước.

### Giai Đoạn 2: 🩹 [Repair] - Khắc phục TỪNG BƯỚC
**Mục tiêu**: Sửa lỗi mà không ảnh hưởng tính năng khác.

> [!CAUTION]
> **ÁP DỤNG SSV TẠI ĐÂY**: Tuân thủ Step-by-Step Verification.

1. **Viết Fix THEO TỪNG BƯỚC**:
   - **Bước N**: Sửa 1 phần logic nhỏ.
   - **Thêm code test**: `RbcDialog.Show()` hoặc `Debug.WriteLine()` để verify.
   - **Build & yêu cầu User reload Addin Manager**.
   - **Chờ User xác nhận** → Mới sửa Bước N+1.
2. **Review code**:
   - Đảm bảo code follow theo structure MVVM của dự án (RBC.Core / RBC.UI / RBC.Revit).
   - Đảm bảo các Transaction được đóng/mở đúng cách.
3. **SDK-style csproj**: Không cần đăng ký file mới — file `.cs` tự động được include.

### Giai Đoạn 3: 🧪 [Verification] - Kiểm thử & Đóng gói
**Mục tiêu**: Xác nhận lỗi đã được fix và build thành công.

> [!CAUTION]
> Tự hỏi: **"Một staff engineer có approve code này không?"** Nếu không chắc → refactor.

1. **Build Release**:
   // turbo
   ```powershell
   dotnet build src\RBC.Revit\RBC.Revit.csproj -c Release
   ```
2. **Install vào Revit** (để test qua Addin Manager):
   // turbo
   ```powershell
   powershell -ExecutionPolicy Bypass -File install.ps1
   ```
3. **User test**: Mở Revit → Addin Manager → Load RBC_Toolkit → test tool.
4. **Regression Test**: Kiểm tra nhanh các tính năng liên quan.
5. **Bump version** theo Rule 7 trong instructions.md.

### Giai Đoạn 4: 🧠 [Post-mortem] - Bài học kinh nghiệm

1. **Cập nhật `lesson_learned.md`**:
   - Ghi lỗi và giải pháp vào `.agents/lesson_learned.md` ngay lập tức.

---

## 🏗️ Quy trình Build & Test cho RBC Toolkit

> [!IMPORTANT]
> **Quy trình CHUẨN** mỗi khi build xong và cần test:
> 1. `dotnet build src\RBC.Revit\RBC.Revit.csproj -c Release`
> 2. `powershell -ExecutionPolicy Bypass -File install.ps1` (copy DLLs → Revit Addins folder)
> 3. **Restart Revit** → Revit sẽ tự hỏi reload add-in
> 4. Hoặc dùng **Add-in Manager** để load lại DLL mới nhất mà KHÔNG cần restart Revit
> 
> **KHÔNG** dùng MSBuild hay `Release2023`/`Release2024` configurations — đây là SDK-style project dùng `dotnet build`.

---

## Checklist Xử Lý Lỗi
- [ ] Đã xác định được Root Cause.
- [ ] Code fix đã có đầy đủ Null-check và Error handling.
- [ ] Staff engineer sẽ approve code này.
- [ ] Build thành công: `dotnet build -c Release`.
- [ ] Đã install và test qua Addin Manager.
- [ ] Đã bump version trong `AppVersion.cs` + cập nhật `CHANGELOG.md`.
- [ ] Đã cập nhật vào `.agents/lesson_learned.md`.
- [ ] **Mọi bước fix đã được User test và xác nhận (SSV)**.
