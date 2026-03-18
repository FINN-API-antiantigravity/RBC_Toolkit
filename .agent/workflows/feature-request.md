---
description: 🚀 Quy trình phát triển tính năng mới (Feature Request) theo chuẩn IT
---

# 🚀 Feature Request Workflow

Quy trình này hướng dẫn cách tiếp nhận, thiết kế và triển khai một tính năng mới hoặc bản cập nhật lớn cho Revit Addin.

> [!NOTE]
> **Bắt buộc đọc** [core-principles.md](core-principles.md) trước khi bắt đầu.
> Review `MyAddin/.agent/lesson_learned.md` để kiểm tra lessons liên quan.

---

## ⚠️ QUY TẮC INCREMENTAL TESTING BẮT BUỘC

> [!IMPORTANT]
> **Step-by-Step Verification (SSV)**: Khi triển khai logic code, agent **BẮT BUỘC** phải:
> 1. **Chia nhỏ logic thành từng bước** (micro-tasks) có thể test độc lập.
> 2. **Viết code test cho từng bước** để User có thể verify kết quả trung gian.
> 3. **Build & yêu cầu User test** sau mỗi bước logic.
> 4. **Chờ User xác nhận** bước hiện tại đúng rồi mới viết logic tiếp theo.
> 5. **KHÔNG được viết toàn bộ logic một lần** rồi mới test.

### Ví dụ: Feature "Tự động đặt Tag cho Door"
```
Bước 1: Viết code lấy tất cả Door trong View
   → Build → User test (kiểm tra list Door đúng chưa)
   → User xác nhận OK ✅
   
Bước 2: Viết code xác định vị trí đặt Tag
   → Build → User test (kiểm tra position có hợp lý không)
   → User xác nhận OK ✅
   
Bước 3: Viết code tạo Tag tại các vị trí đó
   → Build → User test final
   → User xác nhận hoàn thành ✅
```

### Cách viết code test cho từng bước:
```csharp
// Debug output để User verify
var doors = GetDoorsInView(view);
TaskDialog.Show("SSV Check", $"Tìm thấy {doors.Count} doors. Đúng chưa?");
// Chờ User xác nhận, rồi mới viết tiếp phần position...
```

---

## 🛠️ Các Giai Đoạn Phát Triển

### Giai Đoạn 1: 📋 [Analysis] - Phân tích yêu cầu
**Mục tiêu**: Xác định phạm vi (Scope) và tính khả thi.

1. **Duyệt Lesson Learned (BẮT BUỘC)**:
   - Truy cập `MyAddin/.agent/lesson_learned.md`.
   - Xem lại các bài học từ các tính năng trước để thiết kế hệ thống tối ưu hơn.
2. **Lấy yêu cầu**:
   - User mô tả tính năng mong muốn.
   - Xác định đối tượng sử dụng và mục tiêu cuối cùng của tool.
3. **Nghiên cứu khả thi (Feasibility Study)**:
   - Kiểm tra xem Revit API có hỗ trợ không.
   - Tìm kiếm các giải pháp tương tự hoặc các snippet liên quan.
4. **Lập kế hoạch và ghi vào `tasks/todo.md`**:
   - Liệt kê các micro-tasks sẽ triển khai (SSV Plan).
   - Xác định output test được của từng bước.
   - **Check-in với User** trước khi bắt đầu implement.
5. **Đầu ra**: 
   - `Implementation_Plan.md`: Bản kế hoạch chi tiết + SSV Plan.
   - `tasks/todo.md`: Checklist theo dõi tiến độ.

### Giai Đoạn 2: 📐 [Design] - Thiết kế Hệ thống & UI
**Mục tiêu**: Xây dựng cấu trúc bền vững.

1. **Thiết kế UI/UX**: Phác thảo giao diện WPF (nếu có).
2. **Thiết kế Data Model**: Xác định các class dữ liệu.
3. **Xác định logic nghiệp vụ**: Quy trình xử lý dữ liệu Revit.
4. **Đầu ra**: Cấu trúc thư mục feature và các file XAML mẫu.

### Giai Đoạn 3: 💻 [Implementation] - Triển khai code TỪNG BƯỚC
**Mục tiêu**: Viết code sạch, đúng chuẩn MVVM.

> [!CAUTION]
> **ÁP DỤNG SSV TẠI ĐÂY**: Đây là giai đoạn quan trọng nhất cần tuân thủ Step-by-Step Verification.
> Nếu đang implement mà phát hiện complexity mới → **DỪNG, re-plan ngay**, cập nhật `tasks/todo.md`.

1. **Sử dụng **/revit-mvvm-feature** kết hợp với **`revit-dev` Skill**:
   - Tự động tạo khung (Scaffolding) và đăng ký project (Project Manager).
   - Tuân thủ các vai trò: [Architect], [Designer], [Engineer], [DevOps].
2. **Viết Logic THEO TỪNG BƯỚC**:
   - **Bước N**: Viết code cho 1 phần logic nhỏ.
   - **Thêm code test**: `TaskDialog.Show()` hoặc `Debug.WriteLine()` để verify output.
   - **Build & yêu cầu User test**.
   - **Chờ User xác nhận** → Mới viết Bước N+1.
   - **Đánh dấu `[x]`** trong `tasks/todo.md` sau mỗi bước hoàn thành.
3. **Elegance Check**: Sau khi logic hoàn thành, hỏi _"Có cách elegant hơn không?"_ cho phần phức tạp.
4. **Cập nhật `lesson_learned.md`** ngay sau mỗi correction từ User.
5. **Đầu ra**: Feature hoàn chỉnh, từng bước đã verified, build không lỗi.

### Giai Đoạn 4: 🏁 [Deployment & QA] - Kiểm thử & Bàn giao
**Mục tiêu**: Đảm bảo chất lượng sản phẩm cuối cùng.

> [!CAUTION]
> Tự hỏi: **"Một staff engineer có approve code này không?"** Nếu không chắc → refactor trước khi submit.

1. **Build & Install**:
   - Chạy build test cho Revit 2023, 2024, 2025.
   - Cài đặt vào thư mục `%AppData%` của User.
   - Bundle sẽ tự động được sync tới GDrive installer folder sau build thành công.
2. **Viết Walkthrough**:
   - Tạo file `walkthrough.md` để hướng dẫn User cách dùng.
3. **Ghi kết quả** vào `tasks/todo.md` (Review section).
4. **Cập nhật `lesson_learned.md`** nếu có bài học mới.
5. **Đầu ra**: Sản phẩm sẵn sàng sử dụng.

---

## 🚀 Cách sử dụng

Khi muốn thêm tính năng mới, hãy yêu cầu Antigravity:
"Sử dụng workflow **/feature-request**, hãy giúp tôi phát triển tính năng [Tên tính năng] với yêu cầu như sau: [Mô tả chi tiết]."

## Checklist Tính Năng Mới
- [ ] Đã ghi plan vào `tasks/todo.md`.
- [ ] Requirements đã rõ ràng và khả thi.
- [ ] UI thân thiện, tuân thủ Style Guide của dự án.
- [ ] Đã handle các trường hợp ngoại lệ (Edge cases).
- [ ] Staff engineer sẽ approve code này.
- [ ] Đã đăng ký nút bấm vào Ribbon hệ thống (`App.cs`).
- [ ] Build thành công và có tài liệu hướng dẫn (`walkthrough.md`).
- [ ] Đã cập nhật `lesson_learned.md` (nếu có correction).
- [ ] Đã ghi kết quả review vào `tasks/todo.md`.
- [ ] **Mọi bước logic đã được User test và xác nhận (SSV)**.
