# 2026-03-18: Setup GitHub & Conversation Storage

## Chủ đề
Đưa dự án RBC_Toolkit lên GitHub để quản lý version control và đồng bộ giữa các thiết bị. Thiết lập hệ thống lưu trữ nội dung chat AI.

## Quyết định
- Sử dụng repo đã có: `https://github.com/Finn-155/RBC_Toolkit.git`
- Tạo `.gitignore` chuẩn cho C#/.NET (ignore `bin/`, `obj/`, `.vs/`, `*.zip`, `*.bmp`, context files)
- Lưu trữ tóm tắt hội thoại trong `docs/conversations/`
- Tạo workflow `/github-sync` để commit & push nhanh

## Thay đổi code
- **[NEW]** `.gitignore` — ignore build output, VS settings, generated files
- **[NEW]** `docs/conversations/README.md` — hướng dẫn lưu trữ hội thoại
- **[UPDATED]** `.agents/workflows/github-sync.md` — workflow đồng bộ GitHub
- **[CONFIG]** Git user: `Finn-155` / `thanhtri00762@gmail.com`

## Lesson Learned
- Khi dùng máy khác cần `git config --global --add safe.directory` nếu gặp lỗi "dubious ownership"
- Drive không phải giải pháp version control — GitHub là lựa chọn tốt hơn cho sync code
