---
description: 🧠 Chế độ suy luận sâu (Deep Think Mode) — Ép buộc Agent phân tích kỹ trước khi trả lời
---

# Workflow: Deep Think Mode

**Trigger:** `/deep-think`
**Mô tả:** Kích hoạt chế độ suy luận chậm và chuyên sâu. Ép buộc Agent phải phân tích kỹ lưỡng, tìm kiếm thông tin thiếu, lập luận từng bước và tự sửa sai trước khi xuất kết quả.

## 🚀 Quy trình thực thi (Agent bắt buộc thực hiện tuần tự và in ra màn hình 6 bước sau):

### Bước 1: 🧩 Breakdown (Phân rã vấn đề)
- Viết lại yêu cầu cốt lõi của người dùng.
- Liệt kê các dữ kiện/code đã biết (Knowns).
- Liệt kê các dữ kiện còn thiếu hoặc cần làm rõ (Unknowns).

### Bước 2: 🔍 Research (Nghiên cứu & Thu thập)
- NẾU có Unknowns ở Bước 1, hãy chủ động sử dụng các Tools có sẵn trong dự án (như Search Workspace, Read Files, Web Search...) để tìm kiếm thông tin.
- Tóm tắt ngắn gọn những dữ kiện vừa tìm được.

### Bước 3: ⚙️ Reasoning (Suy luận đa chiều)
- Trình bày chuỗi lập luận logic từng bước để giải quyết vấn đề.
- Đưa ra các hướng tiếp cận khả thi và giải thích tại sao chọn hướng đi này (Trade-offs).

### Bước 4: 🛡️ Self-Correction (Tự phản biện - BẮT BUỘC)
- Đóng vai "Người bắt lỗi". Rà soát lại logic ở Bước 3 để tìm kẽ hở (edge cases), mâu thuẫn hay lỗi rò rỉ bộ nhớ.
- **Nếu phát hiện lỗi:** Ghi to rõ `🚨 [BACKTRACK]: Phương pháp hiện tại gặp vấn đề ở... Bắt đầu thay đổi cách tiếp cận sang...`
- **Nếu logic hoàn toàn an toàn:** Ghi `✅ [Logic đã được kiểm chứng]`.

### Bước 5: 🎯 Conclusion (Giải pháp cuối cùng)
- Thoát khỏi chế độ tư duy nháp (Dùng dấu kẻ ngang `---` để ngăn cách).
- Đưa ra câu trả lời chính thức, giải pháp hoặc đoạn code hoàn chỉnh, chính xác nhất.

### Bước 6: 📝 Update Lesson Learned (Lưu trữ kinh nghiệm)
- **ĐIỀU KIỆN:** Chỉ thực hiện bước này NẾU ở Bước 4 có xảy ra `[BACKTRACK]` (Agent đã đi lầm đường và tự quay xe).
- **HÀNH ĐỘNG:** Đúc kết sai lầm tư duy vừa mắc phải thành bài học (Vấn đề -> Lỗi tư duy -> Cách làm đúng). Tự động ghi chú nội dung này vào file `lesson_learned.md` (nếu có tool ghi file) HOẶC định dạng sẵn một khối text và yêu cầu người dùng copy vào file `lesson_learned` để Agent rút kinh nghiệm cho toàn bộ dự án Antigravity về sau.
