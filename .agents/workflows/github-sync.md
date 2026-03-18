---
description: 🔄 Đồng bộ code lên GitHub (commit + push)
---

# GitHub Sync Workflow

Quy trình commit và push code lên GitHub nhanh chóng.

// turbo-all

## Các bước thực hiện

1. Kiểm tra trạng thái hiện tại
```bash
git status
```

2. Stage toàn bộ thay đổi
```bash
git add -A
```

3. Commit với message mô tả (thay `<message>` bằng nội dung phù hợp)
```bash
git commit -m "<message>"
```

4. Push lên GitHub
```bash
git push origin main
```

5. Xác nhận kết quả
```bash
git log --oneline -3
```

## Lưu ý
- Luôn kiểm tra `git status` trước khi commit
- Message commit nên ngắn gọn, rõ ràng, mô tả thay đổi chính
- Nếu push bị reject (do conflict), cần `git pull --rebase` trước
