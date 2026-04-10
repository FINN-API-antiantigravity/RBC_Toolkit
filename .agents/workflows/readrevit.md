---
description: 📖 Đọc toàn bộ dữ liệu Revit hiện hữu — bức tranh toàn cảnh chi tiết
---

# 📖 Read Revit — Đọc toàn bộ dữ liệu Revit

Workflow này buộc AI đọc **TẤT CẢ** dữ liệu từ Revit hiện tại — không bỏ sót bất cứ thứ gì.

> [!IMPORTANT]
> **Chiến thuật sử dụng Model (Model Switching):**
> Việc đọc dữ liệu thô từ Revit cực kỳ tốn token, do đó quy trình được chia làm 2 giai đoạn:
> 1. **Giai đoạn Đọc dữ liệu:** User **BẮT BUỘC** chuyển sang model `Gemini 3.1 Pro (High)` để chạy lệnh `/readrevit`. Gemini sẽ nuốt trọn dữ liệu khổng lồ và tóm tắt thành Repot.
> 2. **Giai đoạn Code & Fix bug:** Sau khi Gemini đã xuất xong Report ngắn gọn, User chuyển model lại thành `Claude (Opus / Sonnet)` để phân tích logic và sửa code (vì Claude code tốt hơn).

---

## 🚀 Quy trình thực thi (BẮT BUỘC tuần tự)

### Bước 1: 📥 Capture dữ liệu Revit
// turbo
```powershell
powershell -ExecutionPolicy Bypass -File "Capture_Revit_Context.ps1" -TailLines 200
```
Chạy từ workspace root: `c:\Users\trict\Desktop\0.TOOL\RBC_Toolkit`

### Bước 2: 📖 ĐỌC TOÀN BỘ file `Revit_Context.txt`
AI **BẮT BUỘC** phải đọc **TOÀN BỘ** file `Revit_Context.txt` — dùng `view_file` không giới hạn dòng.
**KHÔNG được đọc tóm tắt hay chỉ đọc 1 phần.**

### Bước 3: 📊 Phân tích và báo cáo cho User

AI phải trình bày **BÁO CÁO ĐẦY ĐỦ** theo format sau:

```markdown
## 📊 REVIT CONTEXT REPORT

### 1. 📁 File đang mở
- Tên file, đường dẫn, dung lượng

### 2. 🔧 Thao tác gần đây (User Actions)
- Liệt kê các command/ribbon event người dùng đã thực hiện
- Sắp xếp theo thời gian

### 3. 🔴 Lỗi & Cảnh báo
- TẤT CẢ errors, warnings, API_ERROR
- Phân loại: Revit internal / Add-in conflict / RBC Toolkit

### 4. 💬 Hộp thoại (TaskDialogs)  
- Mọi TaskDialog đã hiện trong session
- Kết quả người dùng đã chọn

### 5. 🔌 Add-in Commands
- Các external command đã chạy
- RBC Toolkit commands vs add-in khác

### 6. 📌 Trạng thái RBC Toolkit
- Version hiện tại
- DLL installed time  
- Có cần rebuild/reinstall không?

### 7. 💾 Backup files
- Các .rvt backup gần đây

### 8. 🖥️ Revit Environment
- Version Revit đang dùng
- RAM/VM usage (nếu có trong journal)
```

### Bước 4: ❓ Hỏi User
Sau khi báo cáo, hỏi: **"Bạn muốn tôi xử lý vấn đề nào từ những dữ liệu trên?"**

---

## ⛔ QUY TẮC BẤT DI BẤT DỊCH

1. **ĐỌC HẾT** — Không bỏ sót bất kỳ section nào trong `Revit_Context.txt`
2. **BÁO CÁO HẾT** — Hiển thị đầy đủ 8 mục trên cho User
3. **KHÔNG TÓM TẮT** — Liệt kê chi tiết, đặc biệt errors và TaskDialogs
4. **KHÔNG HỎI TRƯỚC** — Cứ chạy script + đọc + báo cáo, không hỏi "có muốn đọc không?"
