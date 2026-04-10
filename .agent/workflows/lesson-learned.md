---
description: 🧠 Quy trình tổng hợp và ghi nhận Lesson Learned cho RBC Toolkit
---

# 🧠 Lesson Learned Workflow — RBC Toolkit

Quy trình đảm bảo mọi bài học đều được ghi nhận vào **một file duy nhất**: `.agents/lesson_learned.md`.

> [!NOTE]
> **Bắt buộc đọc** [core-principles.md](core-principles.md) trước khi bắt đầu.

---

## ⚡ Auto-trigger (Không cần User kích hoạt)

> [!IMPORTANT]
> Sau **MỌI correction** từ User → agent **BẮT BUỘC** cập nhật `.agents/lesson_learned.md` ngay lập tức.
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

## 📋 Manual trigger (Tùy chọn — khi muốn tổng hợp)

User có thể kích hoạt `/lesson-learned` khi muốn agent review toàn diện:

### Bước 1: Tổng hợp (Review)
- Xem lại lịch sử chat và các file đã sửa đổi.
- Xác định các lỗi build, logic/runtime, thiết kế/UI.

### Bước 2: Phân loại
- Phân loại lỗi vào nhóm: `Revit API`, `WPF/UI`, `C#/.NET`, `Architecture`.

### Bước 3: Ghi chép vào `.agents/lesson_learned.md`
- Mỗi entry cần có:
    - **Vấn đề**: Mô tả ngắn gọn.
    - **Nguyên nhân**: Tại sao xảy ra.
    - **Giải pháp**: Cách đã khắc phục.
    - **Phòng tránh**: Rule cụ thể để không lặp lại.

### Bước 4: Thông báo cho User
- Tóm tắt các bài học mới đã được ghi nhận.

---

## 🚀 Cách sử dụng

### Tự động (mặc định):
Agent tự cập nhật `.agents/lesson_learned.md` sau mỗi correction. **Không cần gọi workflow.**

### Thủ công (tùy chọn):
"Sử dụng workflow **/lesson-learned**, hãy tổng hợp các lỗi và bài học vào sổ tay."
