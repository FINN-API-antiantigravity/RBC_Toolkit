---
description: 🧠 Quy trình tổng hợp và ghi nhận Lesson Learned + Self-Improvement Loop
---

# 🧠 Lesson Learned Workflow

Quy trình này đảm bảo mọi bài học đều được ghi nhận vào **một file duy nhất**: `MyAddin/.agent/lesson_learned.md`.

> [!NOTE]
> **Bắt buộc đọc** [core-principles.md](core-principles.md) trước khi bắt đầu.

---

## ⚡ Auto-trigger (Không cần User kích hoạt)

> [!IMPORTANT]
> Sau **MỌI correction** từ User → agent **BẮT BUỘC** cập nhật `lesson_learned.md` ngay lập tức.
> Không cần chờ đến khi tool hoàn thành.

### Format entry:
```markdown
| LL-XXX | [Tool/Feature] | [Mô tả vấn đề] | [Giải pháp + Rule phòng tránh] |
```

### Quy tắc viết Rule:
- Rule phải **cụ thể và actionable** — có thể kiểm tra được.
- ❌ Sai: "Cẩn thận hơn khi code"
- ✅ Đúng: "Luôn dùng `Autodesk.Revit.DB.View` thay vì `View` để tránh xung đột namespace"

---

## 📋 Manual trigger (Tùy chọn — khi muốn tổng hợp đầy đủ)

User có thể kích hoạt `/lesson-learned` khi muốn agent review toàn diện một session:

### Bước 1: Tổng hợp (Review)
- Xem lại lịch sử chat và các file đã sửa đổi.
- Xác định các lỗi build (Compile-time errors).
- Xác định các lỗi logic/runtime (Logic/Runtime errors).
- Xác định các thay đổi về thiết kế/UI để đáp ứng yêu cầu.

### Bước 2: Phân loại
- Phân loại lỗi vào các nhóm: `Revit API`, `WPF/UI`, `C#/.NET`, `Architecture`.

### Bước 3: Ghi chép vào `lesson_learned.md`
- Cập nhật thông tin vào file `MyAddin/.agent/lesson_learned.md`.
- Mỗi entry cần có:
    - **Vấn đề**: Mô tả ngắn gọn lỗi hoặc khó khăn.
    - **Nguyên nhân**: Tại sao nó xảy ra.
    - **Giải pháp**: Cách đã khắc phục thành công.
    - **Phòng tránh**: Rule cụ thể để không lặp lại.

### Bước 4: Thông báo cho User
- Tóm tắt các bài học mới đã được ghi nhận.

---

## 🚀 Cách sử dụng

### Tự động (mặc định):
Agent tự cập nhật `lesson_learned.md` sau mỗi correction từ User. **Không cần gọi workflow.**

### Thủ công (tùy chọn):
"Sử dụng workflow **/lesson-learned**, hãy tổng hợp các lỗi và bài học từ quá trình xây dựng tool này vào sổ tay."
