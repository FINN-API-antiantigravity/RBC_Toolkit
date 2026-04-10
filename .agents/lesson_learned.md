# 📝 RBC Toolkit — Lesson Learned

> File này được AI tự động cập nhật sau mỗi correction từ User.
> Đọc file này ở đầu mỗi session để tránh lặp lại sai lầm cũ.

| ID | Tool/Feature | Vấn đề | Giải pháp + Rule phòng tránh |
|---|---|---|---|
| LL-001 | Build | Dùng MSBuild + `Release2023`/`Release2024` cho RBC Toolkit | RBC Toolkit dùng SDK-style csproj → `dotnet build -c Release`. KHÔNG dùng MSBuild |
| LL-002 | Encoding | Dùng PowerShell `Set-Content` cho file `.cs` có tiếng Việt → ký tự rác | KHÔNG dùng `Get-Content \| Set-Content` / `Out-File` cho `.cs`. Chỉ dùng `view_file` + `replace_file_content` |
| LL-003 | Shaft from CAD | 78/264 shaft opening thất bại với lỗi `PROFILE<3` | Profile có < 3 curves → boundary không đủ cạnh. Cần xử lý edge case khi rectangle chỉ có 2 lines |
| LL-004 | Test | Build xong nhưng Revit không thấy tool mới | Phải chạy `install.ps1` để copy DLLs vào Revit Addins folder, sau đó restart Revit hoặc reload qua Addin Manager |
| LL-005 | Deploy | DLLs mới chỉ copy vào 1 folder Revit, user dùng version khác → load bản cũ | **LUÔN deploy tới TẤT CẢ Revit version folders (2022-2026)**. Kiểm tra `.addin` manifest trỏ đúng `RBC_Toolkit\RBC.Revit.dll`. Xóa DLLs cũ ở root level nếu có |
| LL-006 | Dev Workflow | Revit lock DLLs → build không overwrite được → Addin Manager load bản cũ | **Dùng `dev_build.ps1`** thay vì `dotnet build` trực tiếp. Script compile → copy obj → staging folder. User load từ `bin\dev_staging\` trong Addin Manager. **KHÔNG load từ `bin\Release\net48`** (path cũ, không có x64) |
| LL-007 | Revit API | Structural Plans dùng `ViewType.EngineeringPlan`, KHÔNG phải `ViewType.FloorPlan` | Khi check ViewType hợp lệ, **LUÔN bao gồm**: `ThreeD, FloorPlan, CeilingPlan, EngineeringPlan, AreaPlan, Section, Elevation, Detail, DraftingView` |
| LL-008 | Deploy | `.addin` manifest dùng absolute path tới `bin\x64\Release\net48\` → Revit load bản cũ bị lock thay vì bản mới trong Addins folder | `.addin` **PHẢI dùng absolute path tới `output\`**: `<Assembly>C:\...\RBC_Toolkit\output\RBC.Revit.dll</Assembly>`. KHÔNG trỏ tới bin folders |
| LL-009 | Dev Workflow | Khi Revit open, output\ bi lock. Can dev path rieng cho Addin Manager | **Dual-path**: `output\` cho .addin (restart), `output\dev\` cho Addin Manager (luon cap nhat duoc). `dev_build.ps1` copy ca 2. Addin Manager load tu `output\dev\RBC.Revit.dll` |
| LL-010 | Cross-DLL | Thay doi constructor/method signature RBC.UI -> Addin Manager load RBC.Revit moi nhung Revit da lock RBC.UI cu -> MissingMethodException | **KHONG thay doi public API (constructor, method signatures) cua RBC.UI khi dev qua Addin Manager**. Chi thay doi internal logic. Moi thay doi signature phai restart Revit |
| LL-011 | RayTrace Perf | `GetElementFromReference()` goi 150-250 lan/tuong vao linked docs -> 2-3s/tuong | **Cache element lookups** (`_elemCache` dict). Dung `GetCategoryId()` cached thay vi full `GetElementFromReference()` |
| LL-012 | RayTrace Perf | Deep scan luon ban TAT CA tia du 1 ung vien da chiem 80%+ | **Early exit**: kiem tra sau moi segment, break ngay khi maxVotes > 80% totalRays. Giam 50-70% thoi gian |
| LL-013 | RayTrace Logic | TOP voting pure vote-count -> san gan (thap) nhieu tia hon -> tuong ho | **Weighted scoring**: Score = 0.6*NormZ + 0.4*NormVote. `SelectTopWinner()` thay `OrderByDescending(HitCount)` |
| LL-014 | WPF/Revit | `DispatcherPriority.Render` chi refresh hinh anh, bo qua click -> nut Cancel khong nhan duoc | Dung `DispatcherPriority.Background` — xu ly TAT CA pending messages bao gom input events |
| LL-015 | RayTrace | `ReferenceIntersector` phu thuoc View3D section box -> user cat mat san tren thi tia khong tim duoc | Tao View3D rieng `RBC_RayTrace` **khong section box**, cache `_cachedRayViewId` tai su dung |
| LL-016 | Revit API | `System.Windows.Controls.Grid` xung dot voi `Autodesk.Revit.DB.Grid` | Dung fully qualified `System.Windows.Controls.Grid`. `GridLength`/`GridUnitType` nam trong `System.Windows` |
| LL-017 | RayTrace Logic | Weighted scoring (0.6*Z + 0.4*Vote) lam tuong bo qua dam (thap hon) de chon san (cao hon) | **Category-aware**: dam (`OST_StructuralFraming`) >= 30% votes → chon dam (nearest). Chi dung weighted scoring khi chi co san canh tranh |
| LL-018 | RayTrace Perf | Moi tuong Transaction commit → View3D dirty → Revit regen `RBC_RayTrace` truoc Find() tiep | **2-Phase**: Phase 1 scan ALL walls (khong Transaction) → Phase 2 apply ket qua. View chi regen 1 lan |
| LL-019 | Dev Process | Agent quen bump version khi build → User khong biet dang chay ban nao | **BAT BUOC**: Moi lan build PHAI bump version trong `RBC.Core.csproj` (Version + FileVersion + AssemblyVersion). KHONG bao gio build ma khong bump |
| LL-020 | Revit Transactions | TransactionGroup lồng bên trong handler → CutSingleWall tạo Transaction riêng → `TransactionGroup started within existing Transaction` → fail silently | **KHÔNG wrap TransactionGroup** khi method con (CutSingleWall) tự quản lý Transaction + SketchEditScope. Nếu cần atomic rollback thì dùng TransactionGroup ở TOP LEVEL DUY NHẤT |
| LL-021 | Performance | CollectLinkSolids duyệt TẤT CẢ linked elements (hàng nghìn) → quá chậm | **BBox pre-filter**: Tính combined BoundingBox của tất cả tường → chỉ collect linked elements có BB giao. Dùng `elem.get_BoundingBox(null)` + transform TRƯỚC KHI `GetSolidFromElement()` (đắt hơn nhiều) |
| LL-022 | SketchEditScope | `SketchEditScope` fail vì tường có Top Constraint → transaction mở→ Revit discard TẤT CẢ | **BẮT BUỘC** gọi `PrepareWallForSketching()` trước `SketchEditScope`: (1) Detach Top Constraint, (2) Zero offsets, (3) UnjoinGeometry. Nếu port từ MyAddin thì port ĐẦY ĐỦ, KHÔNG bỏ bước chuẩn bị |
| LL-023 | AssemblyVersion | Bump `AssemblyVersion` → RBC.Revit mới reference v1.8.x nhưng Revit giữ v1.7.x loaded → MissingMethodException khi hot-reload qua Addin Manager | **KHÔNG BAO GIỜ thay đổi `AssemblyVersion`** — giữ cố định `1.0.0.0`. Chỉ bump `Version` (display) + `FileVersion` (file props). `AssemblyVersion` là .NET runtime binding key — thay đổi = break hot-reload |

| LL-024 | RayTrace Logic | BASE attach d�ng nearest hit -> ch?n nh?m s�n cao nh?t ph�a du?i thay v� s�n th?p nh?t | **Inverted Weighted Scoring**: �p d?ng chung logic v?i TOP nhung d?o ngu?c di?m Z. Score = 0.6*(maxZ - hitZ)/zRange + 0.4*normVote. S�n c�ng TH?P di?m Z c�ng cao |
