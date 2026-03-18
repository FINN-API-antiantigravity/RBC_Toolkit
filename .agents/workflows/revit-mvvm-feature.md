---
description: 🛡️ Quy trình MVVM Squad để tạo Feature Revit mới (Legacy csproj)
---

# 🛡️ Revit MVVM Feature Workflow

Quy trình này kết hợp mô hình "Biệt đội MVVM Squad" với các bước kỹ thuật bắt buộc để tạo feature trong project Revit (legacy csproj).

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

### Ví dụ: Feature "Vẽ tường dựa trên Room"
```
Bước 1: Viết code lấy Room boundary
   → Build → User test (kiểm tra boundary đã đúng chưa)
   → User xác nhận OK ✅
   
Bước 2: Viết code tạo Wall từ boundary curves
   → Build → User test (kiểm tra tường đã tạo đúng vị trí chưa)
   → User xác nhận OK ✅
   
Bước 3: Viết code set Wall parameters
   → Build → User test final
   → User xác nhận hoàn thành ✅
```

### Cách viết code test cho từng bước:
```csharp
// Bước 1: Test lấy boundary - In ra Revit console hoặc TaskDialog
var boundaries = GetRoomBoundaries(room);
TaskDialog.Show("Test Step 1", $"Tìm thấy {boundaries.Count} boundary curves");

// Sau khi User xác nhận OK, mới viết tiếp Bước 2...
```

---

## 👥 Các Giai Đoạn & Vai Trò

### Giai Đoạn 1: 🟢 [Architect] - Nghiên cứu & Thiết kế Hệ thống
**Mục tiêu**: Đảm bảo tính khả thi và cấu trúc dữ liệu vững chắc.

1. **Duyệt Lesson Learned**:
   - Truy cập `MyAddin/.agent/lesson_learned.md`.
   - Kiểm tra các lỗi đã từng xảy ra với các tool tương tự hoặc các lỗi chung để đưa vào phương án thiết kế.
2. **Nghiên cứu Revit API**:
   - Kiểm tra class/method trong `Autodesk.Revit.DB` hoặc `Autodesk.Revit.UI`.
   - Xác định xem có cần `ExternalEvent` cho Modeless Dialog không.
3. **Lập kế hoạch và ghi vào `tasks/todo.md`**:
   - Liệt kê các micro-tasks cần thực hiện (SSV Plan).
   - Xác định output kiểm tra được của từng bước.
   - **Check-in với User** trước khi bắt đầu implement.
4. **Đầu ra**: 
   - `TechnicalReport.md`: Chi tiết phương án kỹ thuật + SSV Plan.
   - `tasks/todo.md`: Checklist theo dõi tiến độ.
   - `Model/`: Các POCO class chứa dữ liệu.

### Giai Đoạn 2: 🎨 [Designer] - UI/UX & Cấu trúc Thư mục
**Mục tiêu**: Tạo giao diện hiện đại và tổ chức file chuẩn.

1. **Tạo cấu trúc feature (Sử dụng `revit-dev` Skill)**:
   - Chạy lệnh: `scaffold.ps1 -FeatureName [FeatureName]`
   - Skill sẽ tự động tạo đầy đủ folder và các file template chuẩn (Command, View, ViewModel).
2. **Thiết kế WPF**:
   - Sử dụng style Dark Mode, Modern Typography.
   - ⚠️ **LƯU Ý**: Luôn dùng tên đầy đủ `Autodesk.Revit.DB.View` trong code để tránh xung đột với folder `View/`.
3. **Đầu ra**: `View/*.xaml` và `View/*.xaml.cs`.

### Giai Đoạn 3: ⚙️ [Engineer] - Logic Nghiệp vụ & Revit API
**Mục tiêu**: Hiện thực hóa tính năng và kết nối UI/Dữ liệu.

> [!CAUTION]
> **ÁP DỤNG SSV TẠI ĐÂY**: Đây là giai đoạn quan trọng nhất cần tuân thủ Step-by-Step Verification.
> Nếu đang implement mà phát hiện complexity mới → **DỪNG, re-plan ngay**, cập nhật `tasks/todo.md`.

1. **Duyệt Lesson Learned**:
   - Kiểm tra các ghi chú về implementation thực tế trong `MyAddin/.agent/lesson_learned.md`.
2. **Viết Logic THEO TỪNG BƯỚC**:
   - **Bước N**: Viết code cho 1 phần logic nhỏ.
   - **Thêm code test**: `TaskDialog.Show()` hoặc `Debug.WriteLine()` để verify output.
   - **Build & yêu cầu User test**.
   - **Chờ User xác nhận** → Mới viết Bước N+1.
   - **Đánh dấu `[x]`** trong `tasks/todo.md` sau mỗi bước hoàn thành.
3. **Elegance Check**: Sau khi logic hoàn thành, hỏi _"Có cách elegant hơn không?"_ cho phần phức tạp.
4. **Cập nhật `lesson_learned.md`** ngay sau mỗi correction từ User.
5. **Sau khi tất cả bước đã xác nhận**:
   - Triển khai `ViewModel` (kế thừa `BaseViewModel`).
   - Xây dựng `Services` xử lý logic.
   - Cài đặt `IExternalEventHandler` trong `Revit/` folder để xử lý Transaction.
6. **Đầu ra**: Các file logic hoàn chỉnh, sẵn sàng tích hợp.

### Giai Đoạn 4: 🛠️ [DevOps] - Tích hợp & Kiểm thử (QUAN TRỌNG)
**Mục tiêu**: Đưa code vào dự án và đảm bảo build thành công.

> [!CAUTION]
> Tự hỏi: **"Một staff engineer có approve code này không?"** Nếu không chắc → refactor trước khi submit.

1. **Cập nhật `MyAddin.csproj` (Sử dụng `revit-dev` Skill)**:
   - Chạy lệnh: `cspromgr.ps1 -ProjectFile MyAddin.csproj -Files @(...)`
   - Skill sẽ tự động đăng ký các file `.cs` và `.xaml` vào project đúng chuẩn XML.
2. **Đăng ký Ribbon**: Cập nhật `App.cs` để thêm nút bấm.
3. **Build đa phiên bản**:
   // turbo
   ```powershell
   $msbuild = "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe"
   & $msbuild MyAddin.csproj /t:Rebuild /p:Configuration=Release2023 /p:Platform="AnyCPU" /m
   & $msbuild MyAddin.csproj /t:Rebuild /p:Configuration=Release2024 /p:Platform="AnyCPU" /m
   ```
4. **Kiểm tra Sync GDrive**: Sau khi build, bundle sẽ tự động được sync tới GDrive installer folder thông qua script `SyncBundleToGDrive.ps1`.
5. **Ghi kết quả** vào `tasks/todo.md` (Review section).
6. **Cập nhật `lesson_learned.md`** nếu có bài học mới.

---

## 🚀 Cách sử dụng

Khi bắt đầu một tính năng mới, hãy yêu cầu Antigravity:
1. **Phase 1**: "Sử dụng workflow **/revit-mvvm-feature**, hãy đóng vai **[Architect]** để nghiên cứu tính năng [Tên tính năng]..."
2. **Phase 2 & 3**: "Tiếp tục với vai **[Designer]** và **[Engineer]** để triển khai UI và Logic theo cấu trúc MVVM..."
3. **Phase 4**: "Đóng vai **[DevOps]** để tích hợp vào csproj, đăng ký Ribbon và build test."

## Checklist Cuối Cùng
- [ ] Đã ghi plan vào `tasks/todo.md`.
- [ ] Đã kiểm tra tính khả thi API.
- [ ] Không bị lỗi namespace `View` vs `Autodesk.Revit.DB.View`.
- [ ] Đã thêm đầy đủ file vào `.csproj` (Compile & Page).
- [ ] Đã đăng ký nút trong `App.cs`.
- [ ] Staff engineer sẽ approve code này.
- [ ] Build thành công cả 2 bản 2023 & 2024.
- [ ] Đã cập nhật `lesson_learned.md` (nếu có correction).
- [ ] Đã ghi kết quả review vào `tasks/todo.md`.
- [ ] **Mọi bước logic đã được User test và xác nhận (SSV)**.
