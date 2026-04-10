---
description: 🎯 Nguyên tắc nền tảng áp dụng cho TẤT CẢ workflows của RBC Toolkit
---

# 🎯 Core Principles — RBC Toolkit

> [!IMPORTANT]
> Đây là bộ nguyên tắc nền tảng mà agent **BẮT BUỘC** phải tuân thủ trong MỌI workflow.
> Tất cả các workflow (`/bug-fix`, `/feature-request`, `/revit-mvvm-feature`) đều tham chiếu file này.

---

## 1. 📐 Plan Node Default — Luôn lập kế hoạch trước

- **Bắt buộc vào plan mode** cho task ≥3 bước hoặc có quyết định kiến trúc.
- **Re-plan ngay** nếu gặp vấn đề — DỪNG lại, không cố đẩy tiếp.
- Viết spec chi tiết trước khi code.

### Quy tắc re-plan:
```
Nếu đang implement mà:
  - Phát hiện complexity mới → DỪNG, re-plan
  - Fix sai hướng (>2 lần thử thất bại) → DỪNG, re-plan
  - User feedback cho thấy hiểu sai yêu cầu → DỪNG, re-plan
```

---

## 2. 🧠 Self-Improvement Loop — Tự cải tiến liên tục

- Sau **MỌI correction** từ User: cập nhật `.agents/lesson_learned.md` ngay lập tức.
- Viết **rule cụ thể** để phòng tránh, không chỉ ghi nhận lỗi.
- Review `.agents/lesson_learned.md` khi bắt đầu session mới.

---

## 3. ✅ Verification Before Done — Chứng minh trước khi hoàn thành

- **KHÔNG BAO GIỜ** đánh dấu task hoàn thành mà không chứng minh nó hoạt động.
- Tự hỏi: **"Một staff engineer có approve code này không?"**
- Chạy build, test qua Addin Manager, demonstrate tính đúng đắn.

---

## 4. 💎 Demand Elegance (Balanced)

- Với thay đổi **phức tạp**: pause và hỏi _"Có cách elegant hơn không?"_
- **Bỏ qua** bước này cho fix đơn giản — đừng over-engineer.

---

## 5. 🤖 Autonomous Bug Fixing

- Khi nhận bug report → **cứ fix luôn**, không hỏi User hướng dẫn.
- **Zero context switching** cho User.
- Chỉ hỏi User khi **thực sự thiếu thông tin**.

---

## 6. 🏗️ Build & Test (CHUẨN MỰC cho RBC Toolkit)

> [!IMPORTANT]
> **Quy trình build ĐÚNG** cho RBC Toolkit (SDK-style project):
> ```powershell
> # 1. Build
> dotnet build src\RBC.Revit\RBC.Revit.csproj -c Release
> # 2. Install vào Revit
> powershell -ExecutionPolicy Bypass -File install.ps1
> # 3. Test: Restart Revit (sẽ hỏi reload) HOẶC dùng Addin Manager
> ```
>
> **KHÔNG dùng**: MSBuild, `Release2023`/`Release2024`, `cspromgr.ps1`, `SyncBundleToGDrive.ps1`

---

## 7. 📋 Task Management

| Bước | Hành động |
|------|-----------|
| 1 | Viết plan nếu task ≥3 bước |
| 2 | Check-in với User trước khi implement |
| 3 | Build → Install → Test qua Addin Manager |
| 4 | Bump version (`AppVersion.cs`) + `CHANGELOG.md` |
| 5 | Cập nhật `.agents/lesson_learned.md` sau correction |

---

## 8. 🧱 Core Values

### Simplicity First
> Mỗi thay đổi đơn giản nhất có thể. Impact minimal code.

### No Laziness
> Tìm root cause. Không fix tạm. Tiêu chuẩn senior developer.

### Minimal Impact
> Chỉ chạm vào code cần thiết. Tránh introduce bugs mới.

---

## 🚀 Áp dụng

Agent **BẮT BUỘC** phải:
1. **Đọc file này** trước khi bắt đầu bất kỳ task nào.
2. **Review `.agents/lesson_learned.md`** để kiểm tra lessons liên quan.
3. **Build đúng cách**: `dotnet build -c Release` + `install.ps1`.
4. **Test qua Addin Manager**: Đảm bảo phiên bản mới nhất.
5. **Bump version + CHANGELOG** sau mỗi thay đổi code.
6. **Cập nhật `.agents/lesson_learned.md`** ngay sau mỗi correction.
