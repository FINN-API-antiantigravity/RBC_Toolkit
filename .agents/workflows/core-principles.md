---
description: 🎯 Nguyên tắc nền tảng áp dụng cho TẤT CẢ workflows
---

# 🎯 Core Principles

> [!IMPORTANT]
> Đây là bộ nguyên tắc nền tảng mà agent **BẮT BUỘC** phải tuân thủ trong MỌI workflow.
> Tất cả các workflow khác (`/bug-fix`, `/feature-request`, `/revit-mvvm-feature`) đều phải tham chiếu file này.

---

## 1. 📐 Plan Node Default — Luôn lập kế hoạch trước

- **Bắt buộc vào plan mode** cho bất kỳ task nào ≥3 bước hoặc có quyết định kiến trúc.
- **Re-plan ngay** nếu gặp vấn đề — DỪNG lại, không cố đẩy tiếp.
- Dùng plan mode cho cả bước verification, không chỉ bước build.
- Viết spec chi tiết trước khi code để giảm mơ hồ.
- Ghi plan vào `tasks/todo.md` với checklist cụ thể.

### Quy tắc re-plan:
```
Nếu đang implement mà:
  - Phát hiện complexity mới không lường trước → DỪNG, re-plan
  - Fix đang sai hướng (>2 lần thử thất bại) → DỪNG, re-plan
  - User feedback cho thấy hiểu sai yêu cầu → DỪNG, re-plan
```

---

## 2. 🧠 Self-Improvement Loop — Tự cải tiến liên tục

- Sau **MỌI correction** từ User: cập nhật `MyAddin/.agent/lesson_learned.md` ngay lập tức.
- Viết **rule cụ thể** để phòng tránh, không chỉ ghi nhận lỗi.
- Review `lesson_learned.md` khi bắt đầu session mới cho project liên quan.

### Flow:
```
User correction → Cập nhật lesson_learned.md ngay lập tức
```

---

## 3. ✅ Verification Before Done — Chứng minh trước khi hoàn thành

- **KHÔNG BAO GIỜ** đánh dấu task hoàn thành mà không chứng minh nó hoạt động.
- Diff behavior giữa trước và sau thay đổi khi relevant.
- Tự hỏi: **"Một staff engineer có approve code này không?"**
- Chạy build, kiểm tra log, demonstrate tính đúng đắn.
- Ghi kết quả verification vào `tasks/todo.md` (Review section).

---

## 4. 💎 Demand Elegance (Balanced) — Đòi hỏi sự tinh tế, nhưng cân bằng

- Với thay đổi **phức tạp**: pause và hỏi _"Có cách nào elegant hơn không?"_
- Nếu fix có vẻ hacky → implement giải pháp elegant hơn.
- **Bỏ qua** bước này cho fix đơn giản, rõ ràng — đừng over-engineer.
- Challenge chính work của mình trước khi present cho User.

### Checklist Elegance:
```
□ Code có đơn giản nhất có thể không?
□ Có pattern nào đã tồn tại trong project mà mình nên follow không?
□ Có cách nào giảm số dòng code mà vẫn giữ rõ ràng không?
□ Fix này có gây tech debt không?
```

---

## 5. 🤖 Autonomous Bug Fixing — Tự chủ sửa bug

- Khi nhận bug report → **cứ fix luôn**, không hỏi User hướng dẫn từng bước.
- Tự tìm logs, errors, failing tests → resolve.
- **Zero context switching** cho User — User không cần cầm tay chỉ việc.
- Tự đi fix CI/build failures mà không cần được chỉ cách.
- Chỉ hỏi User khi **thực sự thiếu thông tin** (file Revit mẫu, điều kiện tái hiện đặc biệt).

---

## 6. 📋 Task Management — Quản lý công việc

| Bước | Hành động | File |
|------|-----------|------|
| 1 | Viết plan với checklist | `tasks/todo.md` |
| 2 | Check-in với User trước khi implement | — |
| 3 | Đánh dấu items hoàn thành khi làm xong | `tasks/todo.md` |
| 4 | Giải thích thay đổi ở mức high-level | — |
| 5 | Ghi kết quả review | `tasks/todo.md` |
| 6 | Cập nhật lessons sau correction | `lesson_learned.md` |

---

## 7. 🧱 Core Values — Giá trị cốt lõi

### Simplicity First
> Mỗi thay đổi đơn giản nhất có thể. Impact minimal code.

### No Laziness
> Tìm root cause. Không fix tạm. Tiêu chuẩn senior developer.

### Minimal Impact
> Chỉ chạm vào code cần thiết. Tránh introduce bugs mới.

---

## 🚀 Cách áp dụng

Agent **BẮT BUỘC** phải:
1. **Đọc file này** trước khi bắt đầu bất kỳ task nào.
2. **Review `MyAddin/.agent/lesson_learned.md`** để kiểm tra lessons liên quan.
3. **Ghi plan** vào `tasks/todo.md` nếu task ≥3 bước.
4. **Cập nhật `lesson_learned.md`** ngay sau mỗi correction từ User.
5. **Chứng minh kết quả** trước khi đánh dấu task hoàn thành.
