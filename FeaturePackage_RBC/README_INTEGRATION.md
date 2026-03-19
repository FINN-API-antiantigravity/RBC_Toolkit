# 📦 Feature Package từ RBC_Toolkit → MyAddin

**Ngày đóng gói**: 2026-03-19  
**Tác giả**: Trí (RBC_Toolkit)  
**Mục tiêu**: Tích hợp 4 tính năng mới vào dự án MyAddin

---

## 📋 Danh sách tính năng

| # | Tính năng | Mô tả | Độ phức tạp |
|---|-----------|-------|-------------|
| 1 | **Shaft từ CAD** | Tự động tạo Shaft Opening từ dấu X trong CAD link | ⭐⭐⭐ |
| 2 | **Auto Wall from CAD** | Nhận diện hatch tường từ CAD và vẽ tường tự động | ⭐⭐⭐ |
| 3 | **Toggle Revit Links** | Ẩn/Hiện tất cả Revit Links trong view (1 click) | ⭐ |
| 4 | **Advanced Selection** | Lọc đối tượng nâng cao theo Category + Type | ⭐⭐ |

---

## 🛠️ Hướng dẫn chung

### Bước tổng quan
1. Copy file vào project MyAddin  
2. Đổi namespace từ `RBC.*` → `MyAddin.*`  
3. Include vào `.csproj`  
4. Thêm ribbon button vào `App.cs`

### ⚠️ Lưu ý quan trọng

- MyAddin ĐÃ CÓ `Common/Mvvm/BaseViewModel.cs` và `RelayCommand.cs` → **KHÔNG cần copy** folder `Common/Mvvm/`
- Namespace mapping chung:
  ```
  RBC.Core.Models        → MyAddin.Features.{FeatureName}.Models  (hoặc MyAddin.Common.Models)
  RBC.Core.Mvvm          → MyAddin.Common.Mvvm                    (đã có sẵn!)
  RBC.UI.Views           → MyAddin.Features.{FeatureName}.View
  RBC.UI.ViewModels      → MyAddin.Features.{FeatureName}.ViewModel
  RBC.Revit.Commands.*   → MyAddin.Features.{FeatureName}
  RBC.Revit.Services     → MyAddin.Features.{FeatureName}.Revit
  ```

---

## 🚀 Feature 1: Toggle Revit Links (Đơn giản nhất — bắt đầu từ đây)

### Files cần copy
```
FeaturePackage_RBC/Features/ToggleRevitLinks/Cmd_ToggleRevitLinks.cs
    → MyAddin/Features/ToggleRevitLinks/ToggleRevitLinksCommand.cs
```

### Namespace cần đổi
```diff
- namespace RBC.Revit.Commands.Management
+ namespace MyAddin.Features.ToggleRevitLinks
```

### Không cần using nào từ RBC (self-contained 100%)

### Thêm vào csproj
```xml
<Compile Include="Features\ToggleRevitLinks\ToggleRevitLinksCommand.cs" />
```

### Thêm Ribbon Button vào App.cs
```csharp
// Trong CreateManagementPanel() hoặc tạo panel mới
var pbdToggleLinks = new PushButtonData(
    "ToggleRevitLinks", "Toggle Links", assemblyPath,
    "MyAddin.Features.ToggleRevitLinks.Cmd_ToggleRevitLinks");
pbdToggleLinks.Image = icon;
```

---

## 🚀 Feature 2: Advanced Selection

### Files cần copy  
```
Features/AdvancedSelection/Cmd_AdvancedSelection.cs
    → MyAddin/Features/AdvancedSelection/AdvancedSelectionCommand.cs

Features/AdvancedSelection/View/AdvancedSelectionView.xaml
Features/AdvancedSelection/View/AdvancedSelectionView.xaml.cs
    → MyAddin/Features/AdvancedSelection/View/

Features/AdvancedSelection/ViewModel/AdvancedSelectionViewModel.cs
    → MyAddin/Features/AdvancedSelection/ViewModel/
```

### Namespace cần đổi

**Cmd_AdvancedSelection.cs:**
```diff
- using RBC.UI.ViewModels;
- using RBC.UI.Views;
- namespace RBC.Revit.Commands.Management
+ using MyAddin.Features.AdvancedSelection.ViewModel;
+ using MyAddin.Features.AdvancedSelection.View;
+ namespace MyAddin.Features.AdvancedSelection
```

**AdvancedSelectionView.xaml:**
```diff
- xmlns:local="clr-namespace:RBC.UI.Views;assembly=RBC.UI"
+ xmlns:local="clr-namespace:MyAddin.Features.AdvancedSelection.View"
```

**AdvancedSelectionView.xaml.cs:**
```diff
- namespace RBC.UI.Views
+ namespace MyAddin.Features.AdvancedSelection.View
```

**AdvancedSelectionViewModel.cs:**
```diff
- using RBC.Core.Mvvm;
- namespace RBC.UI.ViewModels
+ using MyAddin.Common.Mvvm;
+ namespace MyAddin.Features.AdvancedSelection.ViewModel
```

### Thêm vào csproj
```xml
<Compile Include="Features\AdvancedSelection\AdvancedSelectionCommand.cs" />
<Compile Include="Features\AdvancedSelection\View\AdvancedSelectionView.xaml.cs">
  <DependentUpon>AdvancedSelectionView.xaml</DependentUpon>
</Compile>
<Page Include="Features\AdvancedSelection\View\AdvancedSelectionView.xaml">
  <SubType>Designer</SubType>
  <Generator>MSBuild:Compile</Generator>
</Page>
<Compile Include="Features\AdvancedSelection\ViewModel\AdvancedSelectionViewModel.cs" />
```

### Thêm Ribbon Button
```csharp
var pbdAdvSel = new PushButtonData(
    "AdvancedSelection", "Advanced Selection", assemblyPath,
    "MyAddin.Features.AdvancedSelection.Cmd_AdvancedSelection");
pbdAdvSel.Image = icon;
```

---

## 🚀 Feature 3: Shaft từ CAD

### Files cần copy

**Feature chính:**
```
Features/ShaftFromCad/Cmd_ShaftFromCad.cs
    → MyAddin/Features/ShaftFromCad/ShaftFromCadCommand.cs
```

**Services dùng chung:**
```
Services/CadOpeningExtractorService.cs
    → MyAddin/Features/ShaftFromCad/Revit/CadOpeningExtractorService.cs
```

**UI cho hiển thị lỗi:**
```
UI/Views/ShaftErrorView.xaml + .cs
    → MyAddin/Features/ShaftFromCad/View/

UI/Views/LayerSelectionWindow.cs
    → MyAddin/Features/ShaftFromCad/View/

UI/ViewModels/ShaftErrorViewModel.cs
    → MyAddin/Features/ShaftFromCad/ViewModel/
```

**Models:**
```
Models/ShaftErrorInfo.cs
Models/CadOpeningInfo.cs
    → MyAddin/Features/ShaftFromCad/Models/   (hoặc MyAddin/Common/Models/)
```

### Namespace cần đổi

**Cmd_ShaftFromCad.cs:**
```diff
- using RBC.Core.Models;
- using RBC.Revit.Services;
- using RBC.UI.ViewModels;
- using RBC.UI.Views;
- namespace RBC.Revit.Commands.Structure
+ using MyAddin.Features.ShaftFromCad.Models;
+ using MyAddin.Features.ShaftFromCad.Revit;
+ using MyAddin.Features.ShaftFromCad.ViewModel;
+ using MyAddin.Features.ShaftFromCad.View;
+ namespace MyAddin.Features.ShaftFromCad
```

**CadOpeningExtractorService.cs:**
```diff
- namespace RBC.Revit.Services
+ namespace MyAddin.Features.ShaftFromCad.Revit
```

**ShaftErrorInfo.cs:**
```diff
- namespace RBC.Core.Models
+ namespace MyAddin.Features.ShaftFromCad.Models
```

**CadOpeningInfo.cs:**
```diff
- namespace RBC.Core.Models
+ namespace MyAddin.Features.ShaftFromCad.Models
```

**ShaftErrorView.xaml + .cs:**
```diff
- namespace RBC.UI.Views
+ namespace MyAddin.Features.ShaftFromCad.View
```

**ShaftErrorViewModel.cs:**
```diff
- using RBC.Core.Models;
- using RBC.Core.Mvvm;
- namespace RBC.UI.ViewModels
+ using MyAddin.Features.ShaftFromCad.Models;
+ using MyAddin.Common.Mvvm;
+ namespace MyAddin.Features.ShaftFromCad.ViewModel
```

**LayerSelectionWindow.cs:**
```diff
- namespace RBC.UI.Views
+ namespace MyAddin.Features.ShaftFromCad.View
```

### Thêm vào csproj
```xml
<!-- Shaft từ CAD -->
<Compile Include="Features\ShaftFromCad\ShaftFromCadCommand.cs" />
<Compile Include="Features\ShaftFromCad\Revit\CadOpeningExtractorService.cs" />
<Compile Include="Features\ShaftFromCad\Models\ShaftErrorInfo.cs" />
<Compile Include="Features\ShaftFromCad\Models\CadOpeningInfo.cs" />
<Compile Include="Features\ShaftFromCad\View\LayerSelectionWindow.cs" />
<Compile Include="Features\ShaftFromCad\View\ShaftErrorView.xaml.cs">
  <DependentUpon>ShaftErrorView.xaml</DependentUpon>
</Compile>
<Page Include="Features\ShaftFromCad\View\ShaftErrorView.xaml">
  <SubType>Designer</SubType>
  <Generator>MSBuild:Compile</Generator>
</Page>
<Compile Include="Features\ShaftFromCad\ViewModel\ShaftErrorViewModel.cs" />
```

### Thêm Ribbon Button
```csharp
var pbdShaftCad = new PushButtonData(
    "ShaftFromCad", "Shaft từ CAD", assemblyPath,
    "MyAddin.Features.ShaftFromCad.Cmd_ShaftFromCad");
pbdShaftCad.Image = icon;
```

---

## 🚀 Feature 4: Auto Wall from CAD (Phức tạp nhất)

### Files cần copy

**Feature chính:**
```
Features/AutoWallFromCad/Cmd_AutoWallFromCad.cs
    → MyAddin/Features/AutoWallFromCad/AutoWallFromCadCommand.cs
```

**Services:**
```
Features/AutoWallFromCad/Services/CadWallExtractorService.cs
    → MyAddin/Features/AutoWallFromCad/Revit/CadWallExtractorService.cs
```

**Views:**
```
Features/AutoWallFromCad/View/AutoWallFromCadView.xaml + .cs
Features/AutoWallFromCad/View/AutoWallProgressView.xaml + .cs
Features/AutoWallFromCad/View/MultiLayerPickerWindow.cs
    → MyAddin/Features/AutoWallFromCad/View/
```

**ViewModel:**
```
Features/AutoWallFromCad/ViewModel/AutoWallFromCadViewModel.cs
    → MyAddin/Features/AutoWallFromCad/ViewModel/
```

**Models:**
```
Models/AutoWallSettings.cs
Models/CadWallSegment.cs
    → MyAddin/Features/AutoWallFromCad/Models/
```

### Namespace cần đổi

**Cmd_AutoWallFromCad.cs:**
```diff
- using RBC.Core.Models;
- using RBC.Revit.Services;
- using RBC.UI.ViewModels;
- using RBC.UI.Views;
- namespace RBC.Revit.Commands.Structure
+ using MyAddin.Features.AutoWallFromCad.Models;
+ using MyAddin.Features.AutoWallFromCad.Revit;
+ using MyAddin.Features.AutoWallFromCad.ViewModel;
+ using MyAddin.Features.AutoWallFromCad.View;
+ namespace MyAddin.Features.AutoWallFromCad
```

**CadWallExtractorService.cs:**
```diff
- using RBC.Core.Models;
- namespace RBC.Revit.Services
+ using MyAddin.Features.AutoWallFromCad.Models;
+ namespace MyAddin.Features.AutoWallFromCad.Revit
```

**AutoWallFromCadView.xaml:**
```diff
- xmlns:local="clr-namespace:RBC.UI.Views;assembly=RBC.UI"
+ xmlns:local="clr-namespace:MyAddin.Features.AutoWallFromCad.View"
```

**AutoWallFromCadView.xaml.cs:**
```diff
- namespace RBC.UI.Views
+ namespace MyAddin.Features.AutoWallFromCad.View
```

**AutoWallProgressView.xaml + .cs:**
```diff
- namespace RBC.UI.Views
+ namespace MyAddin.Features.AutoWallFromCad.View
```

**MultiLayerPickerWindow.cs:**
```diff
- namespace RBC.UI.Views
+ namespace MyAddin.Features.AutoWallFromCad.View
```

**AutoWallFromCadViewModel.cs:**
```diff
- using RBC.Core.Models;
- using RBC.Core.Mvvm;
- namespace RBC.UI.ViewModels
+ using MyAddin.Features.AutoWallFromCad.Models;
+ using MyAddin.Common.Mvvm;
+ namespace MyAddin.Features.AutoWallFromCad.ViewModel
```

**AutoWallSettings.cs + CadWallSegment.cs:**
```diff
- namespace RBC.Core.Models
+ namespace MyAddin.Features.AutoWallFromCad.Models
```

### Thêm vào csproj
```xml
<!-- Auto Wall from CAD -->
<Compile Include="Features\AutoWallFromCad\AutoWallFromCadCommand.cs" />
<Compile Include="Features\AutoWallFromCad\Revit\CadWallExtractorService.cs" />
<Compile Include="Features\AutoWallFromCad\Models\AutoWallSettings.cs" />
<Compile Include="Features\AutoWallFromCad\Models\CadWallSegment.cs" />
<Compile Include="Features\AutoWallFromCad\View\AutoWallFromCadView.xaml.cs">
  <DependentUpon>AutoWallFromCadView.xaml</DependentUpon>
</Compile>
<Page Include="Features\AutoWallFromCad\View\AutoWallFromCadView.xaml">
  <SubType>Designer</SubType>
  <Generator>MSBuild:Compile</Generator>
</Page>
<Compile Include="Features\AutoWallFromCad\View\AutoWallProgressView.xaml.cs">
  <DependentUpon>AutoWallProgressView.xaml</DependentUpon>
</Compile>
<Page Include="Features\AutoWallFromCad\View\AutoWallProgressView.xaml">
  <SubType>Designer</SubType>
  <Generator>MSBuild:Compile</Generator>
</Page>
<Compile Include="Features\AutoWallFromCad\View\MultiLayerPickerWindow.cs" />
<Compile Include="Features\AutoWallFromCad\ViewModel\AutoWallFromCadViewModel.cs" />
```

### Thêm Ribbon Button
```csharp
var pbdAutoWall = new PushButtonData(
    "AutoWallFromCad", "Auto Wall CAD", assemblyPath,
    "MyAddin.Features.AutoWallFromCad.Cmd_AutoWallFromCad");
pbdAutoWall.Image = icon;
```

---

## ✅ Checklist tổng hợp

- [ ] Feature 1: Toggle Links — Copy 1 file, đổi namespace, add button
- [ ] Feature 2: Advanced Selection — Copy 4 files, đổi namespace, add button
- [ ] Feature 3: Shaft từ CAD — Copy 8 files, đổi namespace, add button
- [ ] Feature 4: Auto Wall from CAD — Copy 11 files, đổi namespace, add button
- [ ] Build thử — F5 / MSBuild kiểm tra compile
- [ ] Test chạy thực tế trên Revit

---

## 💡 Mẹo cho Antigravity

Nếu sếp dùng Antigravity, chỉ cần paste đoạn sau vào chat:

> "Tích hợp Feature Package RBC theo README_INTEGRATION.md. Bắt đầu từ Toggle Links (đơn giản nhất), rồi đến Advanced Selection, Shaft từ CAD, cuối cùng Auto Wall from CAD."

---

## 📝 Ghi chú kỹ thuật

- **Revit API Target**: 2023+ (dùng `ElementId.IntegerValue`, cần check nếu chạy 2025+)
- **WPF**: Các View dùng WPF Window, cần `PresentationCore`, `PresentationFramework`, `WindowsBase` references (MyAddin đã có)
- **Không dependency ngoài**: Tất cả code chỉ dùng Revit API + WPF, không cần NuGet package bổ sung
- **BooleanToVisibilityConverter**: File `UI/Converters/BooleanToVisibilityConverter.cs` chỉ cần nếu XAML tham chiếu — kiểm tra trong các file `.xaml`
