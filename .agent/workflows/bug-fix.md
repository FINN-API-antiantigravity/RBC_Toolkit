---
description: 🐛 Quy trình xử lý lỗi (Bug Fix) chuyên nghiệp cho Revit Addin
---

# 🐛 Bug Fix Workflow

Quy trình này được sử dụng khi người dùng báo cáo lỗi hoặc công cụ hoạt động không đúng mong đợi. Nó đảm bảo mọi lỗi đều được điều tra kỹ lưỡng, sửa đổi an toàn và không gây ra lỗi hệ quả (regression).

> [!NOTE]
> **Bắt buộc đọc** [core-principles.md](core-principles.md) trước khi bắt đầu.
> Review `MyAddin/.agent/lesson_learned.md` để kiểm tra lessons liên quan đến bug này.

---

## ⚠️ QUY TẮC INCREMENTAL TESTING BẮT BUỘC

> [!IMPORTANT]
> **Step-by-Step Verification (SSV)**: Khi sửa lỗi, agent **BẮT BUỘC** phải:
> 1. **Chia nhỏ fix thành từng bước** có thể test độc lập.
> 2. **Viết code test cho từng bước** để User có thể verify kết quả trung gian.
> 3. **Build & yêu cầu User test** sau mỗi thay đổi logic.
> 4. **Chờ User xác nhận** bước hiện tại đúng rồi mới sửa tiếp.
> 5. **KHÔNG được sửa nhiều chỗ một lần** rồi mới test.

### Ví dụ: Fix lỗi "Pipe sizing sai khi có nhiều sprinkler"
```
Bước 1: Thêm debug log để xem sprinkler count
   → Build → User test (kiểm tra count có đúng không)
   → User xác nhận: "Count đang bị đếm sai" ✅
   
Bước 2: Sửa logic đếm sprinkler
   → Build → User test (kiểm tra count đã đúng chưa)
   → User xác nhận: "Count đã đúng rồi" ✅
   
Bước 3: Áp dụng sizing dựa trên count mới
   → Build → User test final
   → User xác nhận: "Pipe size đã đúng" ✅
```

### Cách viết code test cho từng bước:
```csharp
// Debug output để User verify
Debug.WriteLine($"[SSV] Sprinkler count: {count}");
TaskDialog.Show("SSV Check", $"Đếm được {count} sprinklers. Đúng chưa?");
```

---

## 🤖 Nguyên tắc Autonomous Bug Fixing

> [!IMPORTANT]
> Khi nhận bug report → **tự chủ fix**, không hỏi User hướng dẫn từng bước.
> - Tự tìm logs, errors, code liên quan → resolve.
> - **Zero context switching** cho User.
> - Chỉ hỏi User khi **thực sự thiếu thông tin** (file Revit mẫu, điều kiện tái hiện đặc biệt).
> - Nếu fix đang sai hướng (>2 lần thử thất bại) → **DỪNG, re-plan ngay**.

---

## 🛠️ Các Giai Đoạn Xử Lý

### Giai Đoạn 0: 📋 [Plan] - Lập kế hoạch
**Mục tiêu**: Ghi plan vào `tasks/todo.md` trước khi bắt đầu.

1. **Tạo checklist** trong `tasks/todo.md` với các bước dự kiến.
2. **Check-in với User** nếu task phức tạp (≥3 bước hoặc có quyết định kiến trúc).
3. **Cập nhật tiến độ** bằng cách đánh dấu `[x]` khi hoàn thành từng bước.

### Giai Đoạn 1: 🔍 [Diagnostic] - Tái hiện & Phân tích
**Mục tiêu**: Hiểu rõ vấn đề và tìm ra nguyên nhân gốc rễ (Root Cause).

1. **Duyệt Lesson Learned (BẮT BUỘC)**:
   - Truy cập `MyAddin/.agent/lesson_learned.md`.
   - Kiểm tra các lỗi tương tự đã từng xảy ra để tránh lặp lại hoặc áp dụng giải pháp đã có.
2. **Thu thập thông tin**:
   - Yêu cầu User cung cấp thông báo lỗi (Error Message), ảnh chụp màn hình hoặc file Revit mẫu nếu cần.
   - Kiểm tra log file nếu project có cài đặt `Logger.cs`.
3. **Tái hiện lỗi**:
   - Sử dụng Revit API để kiểm tra các điều kiện đầu vào của Element.
   - Kiểm tra logic trong code tại các vị trí nghi vấn.
4. **Phân tích nguyên nhân**:
   - Xác định lỗi thuộc nhóm nào: `NullReferenceException`, `InvalidOperationException` (do Transaction), `Revit API version compatibility`, hay `UI binding error`.
5. **Lập kế hoạch SSV**:
   - Liệt kê các bước fix sẽ thực hiện.
   - Xác định cách test từng bước.
6. **Đầu ra**: 
   - `BugReport.md`: Mô tả lỗi, Root Cause và SSV Plan (các bước fix + cách test).

### Giai Đoạn 2: 🩹 [Repair] - Khắc phục TỪNG BƯỚC
**Mục tiêu**: Sửa lỗi mà không làm ảnh hưởng đến các tính năng khác.

> [!CAUTION]
> **ÁP DỤNG SSV TẠI ĐÂY**: Đây là giai đoạn quan trọng nhất cần tuân thủ Step-by-Step Verification.

1. **Viết Fix THEO TỪNG BƯỚC**:
   - **Bước N**: Sửa 1 phần logic nhỏ.
   - **Thêm code test**: `TaskDialog.Show()` hoặc `Debug.WriteLine()` để verify.
   - **Build & yêu cầu User test**.
   - **Chờ User xác nhận** → Mới sửa Bước N+1.
2. **Review code**:
   - Đảm bảo code follow theo structure MVVM của dự án.
   - Đảm bảo các Transaction được đóng/mở đúng cách.
3. **Cập nhật Project (nếu thêm file mới)**:
   - Sử dụng `cspromgr.ps1` từ `revit-dev` skill để đăng ký file mới vào `.csproj`.
4. **Đầu ra**: Code đã được sửa đổi, từng bước đã verified.

### Giai Đoạn 3: 🧪 [Verification] - Kiểm thử & Đóng gói
**Mục tiêu**: Xác nhận lỗi đã được fix và build thành công.

> [!CAUTION]
> Tự hỏi: **"Một staff engineer có approve code này không?"** Nếu không chắc → refactor trước khi submit.

1. **Build đa phiên bản**:
   // turbo
   ```powershell
   $msbuild = "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe"
   & $msbuild MyAddin.csproj /t:Rebuild /p:Configuration=Release2023 /p:Platform="AnyCPU" /m
   & $msbuild MyAddin.csproj /t:Rebuild /p:Configuration=Release2024 /p:Platform="AnyCPU" /m
   ```
2. **Kiểm tra Sync GDrive**: Sau khi build, bundle sẽ tự động được sync tới `G:\My Drive\CentralBIMTool_Installer\` thông qua script `SyncBundleToGDrive.ps1`.
3. **Regression Test**: Kiểm tra nhanh các tính năng liên quan để đảm bảo không bị "vỡ".
4. **Elegance Check**: Nếu fix phức tạp → hỏi _"Có cách elegant hơn không?"_ trước khi finalize.
5. **Ghi kết quả** vào `tasks/todo.md` (Review section).
6. **Đầu ra**: Walkthrough video/ảnh chứng minh lỗi đã được fix.

### Giai Đoạn 4: 🧠 [Post-mortem] - Bài học kinh nghiệm
**Mục tiêu**: Ghi lại bài học để tránh lỗi tương tự trong tương lai.

1. **Cập nhật `lesson_learned.md`**:
   - Ghi lỗi và giải pháp vào `MyAddin/.agent/lesson_learned.md` ngay lập tức.

---

## 🚀 Cách sử dụng

Khi gặp lỗi, hãy yêu cầu Antigravity:
"Sử dụng workflow **/bug-fix**, hãy điều tra lỗi [Mô tả lỗi của bạn] và đưa ra phương án xử lý."

## Checklist Xử Lý Lỗi
- [ ] Đã ghi plan vào `tasks/todo.md`.
- [ ] Đã xác định được Root Cause.
- [ ] Code fix đã có đầy đủ Null-check và Error handling.
- [ ] Staff engineer sẽ approve code này.
- [ ] Build thành công cho tất cả các phiên bản hỗ trợ.
- [ ] Đã cập nhật vào `lesson_learned.md`.
- [ ] Đã ghi kết quả review vào `tasks/todo.md`.
- [ ] **Mọi bước fix đã được User test và xác nhận (SSV)**.
