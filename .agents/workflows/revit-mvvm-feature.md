---
description: 🛡️ Quy trình MVVM Squad để tạo Feature Revit mới cho RBC Toolkit (SDK-style csproj)
---

# 🛡️ Revit MVVM Feature Workflow — RBC Toolkit

Quy trình "Biệt đội MVVM Squad" để tạo feature mới trong RBC Toolkit (SDK-style csproj — tự động include file).

> [!NOTE]
> **Bắt buộc đọc** [core-principles.md](core-principles.md) trước khi bắt đầu.
> Review `.agents/lesson_learned.md` để kiểm tra lessons liên quan.

---

## ⚠️ QUY TẮC INCREMENTAL TESTING BẮT BUỘC

> [!IMPORTANT]
> **Step-by-Step Verification (SSV)**: Agent **BẮT BUỘC** phải:
> 1. **Chia nhỏ logic thành từng bước** có thể test độc lập.
> 2. **Viết code test cho từng bước** để User verify.
> 3. **Build & yêu cầu User reload Addin Manager** sau mỗi bước.
> 4. **Chờ User xác nhận** → Mới viết logic tiếp.
> 5. **KHÔNG viết toàn bộ logic một lần** rồi mới test.

### Ví dụ: Feature "Auto Wall from CAD"
```
Bước 1: Viết code detect CAD hatch boundaries
   → Build → User reload Addin Manager → test
   → User xác nhận: "Nhận đúng 15 hatches" ✅
   
Bước 2: Viết code convert hatch → wall curves
   → Build → User reload Addin Manager → test
   → User xác nhận: "Curves đúng vị trí" ✅
   
Bước 3: Viết code tạo Wall từ curves
   → Build → User reload → test final
   → User xác nhận hoàn thành ✅
```

---

## 👥 Các Giai Đoạn & Vai Trò

### Giai Đoạn 1: 🟢 [Architect] - Nghiên cứu & Thiết kế Hệ thống
**Mục tiêu**: Đảm bảo tính khả thi và cấu trúc vững chắc.

1. **Duyệt Lesson Learned**: Truy cập `.agents/lesson_learned.md`.
2. **Nghiên cứu Revit API**: Kiểm tra class/method trong `Autodesk.Revit.DB` / `Autodesk.Revit.UI`.
3. **Lập kế hoạch SSV**: Liệt kê micro-tasks + output kiểm tra.
4. **Check-in với User** trước khi bắt đầu implement.
5. **Đầu ra**: Phương án kỹ thuật + SSV Plan.

### Giai Đoạn 2: 🎨 [Designer] - UI/UX & Cấu trúc File
**Mục tiêu**: Tạo giao diện và tổ chức file chuẩn.

1. **Tạo file đúng vị trí** (SDK-style — tự động include, KHÔNG cần đăng ký vào csproj):

   | Loại file | Vị trí trong RBC Toolkit |
   |---|---|
   | Command | `src/RBC.Revit/Commands/{Category}/Cmd_{FeatureName}.cs` |
   | Service | `src/RBC.Revit/Services/{FeatureName}Service.cs` |
   | Handler | `src/RBC.Revit/Handlers/{FeatureName}Handler.cs` |
   | Model | `src/RBC.Core/Models/{FeatureName}Model.cs` |
   | ViewModel | `src/RBC.UI/ViewModels/{FeatureName}ViewModel.cs` |
   | View (XAML) | `src/RBC.UI/Views/{FeatureName}View.xaml` |

2. **Thiết kế WPF**: Sử dụng style Dark Mode, Modern Typography.
3. ⚠️ **LƯU Ý**: Luôn dùng tên đầy đủ `Autodesk.Revit.DB.View` trong code để tránh xung đột namespace.

### Giai Đoạn 3: ⚙️ [Engineer] - Logic Nghiệp vụ & Revit API
**Mục tiêu**: Hiện thực hóa tính năng.

> [!CAUTION]
> **ÁP DỤNG SSV TẠI ĐÂY**: Tuân thủ Step-by-Step Verification.
> Phát hiện complexity mới → **DỪNG, re-plan ngay**.

1. **Duyệt Lesson Learned**: Kiểm tra `.agents/lesson_learned.md`.
2. **Viết Logic THEO TỪNG BƯỚC** với SSV.
3. **Sau khi tất cả bước đã xác nhận**:
   - Triển khai `ViewModel` (kế thừa `BaseViewModel` từ `RBC.Core/Mvvm/`).
   - Xây dựng `Services` trong `RBC.Revit/Services/`.
   - Cài đặt `IExternalEventHandler` trong `RBC.Revit/Handlers/`.
4. **Dùng `RbcDialog.Show()`** thay vì `TaskDialog.Show()`.
5. **Dùng `AppVersion.WindowTitle("Tên tool")`** cho Title Window.

### Giai Đoạn 4: 🛠️ [DevOps] - Tích hợp & Kiểm thử
**Mục tiêu**: Đưa code vào dự án và đảm bảo build thành công.

> [!CAUTION]
> Tự hỏi: **"Một staff engineer có approve code này không?"**

1. **SDK-style csproj**: File `.cs` và `.xaml` **tự động include** — KHÔNG cần chạy script đăng ký.
2. **Đăng ký Ribbon**: Cập nhật `src/RBC.Revit/App.cs` để thêm nút bấm mới.
3. **Build & Install**:
   // turbo
   ```powershell
   dotnet build src\RBC.Revit\RBC.Revit.csproj -c Release
   powershell -ExecutionPolicy Bypass -File install.ps1
   ```
4. **Test qua Addin Manager**:
   - Mở Revit → Add-in Manager → Load/Reload `RBC_Toolkit`
   - Kiểm tra phiên bản mới nhất hiển thị đúng
   - Revit sẽ tự hỏi reload khi restart nếu DLL đã thay đổi
5. **Bump version**: `src/RBC.Core/AppVersion.cs` + `CHANGELOG.md`.
6. **Cập nhật `.agents/lesson_learned.md`** nếu có bài học mới.

---

## 🏗️ Quy trình Build & Test cho RBC Toolkit

> [!IMPORTANT]
> **CHUẨN MỰC** — áp dụng cho MỌI lần build:
> 1. `dotnet build src\RBC.Revit\RBC.Revit.csproj -c Release`
> 2. `powershell -ExecutionPolicy Bypass -File install.ps1`
> 3. **Restart Revit** → Revit tự hỏi reload
> 4. Hoặc **Addin Manager** → Reload DLL mới nhất (không cần restart)
>
> **KHÔNG** dùng:
> - ~~MSBuild~~
> - ~~`Release2023` / `Release2024`~~
> - ~~`cspromgr.ps1`~~
> - ~~`SyncBundleToGDrive.ps1`~~
>
> Đây là **SDK-style project** dùng `dotnet build` + tự động include files.

---

## Checklist Cuối Cùng
- [ ] Đã kiểm tra tính khả thi API.
- [ ] Không bị lỗi namespace `View` vs `Autodesk.Revit.DB.View`.
- [ ] Đã đăng ký nút trong `src/RBC.Revit/App.cs`.
- [ ] Staff engineer sẽ approve code này.
- [ ] Build thành công: `dotnet build -c Release`.
- [ ] Đã install và test qua Addin Manager.
- [ ] Đã bump version + cập nhật `CHANGELOG.md`.
- [ ] Đã cập nhật `.agents/lesson_learned.md` (nếu có correction).
- [ ] **Mọi bước logic đã được User test và xác nhận (SSV)**.
