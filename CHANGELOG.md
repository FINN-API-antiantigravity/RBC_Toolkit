# CHANGELOG

## v1.1.3 — 2026-03-18
### 🔧 Bug Fix
- **Fix Mark X vẽ trùng lặp (duplicate)**: Tool đang vẽ 2 bản sao giống hệt nhau — 1 ở vùng có CAD, 1 ở vùng không có CAD
  - **Root Cause 1**: `GetSymbolGeometry()` + `GetInstanceGeometry()` cùng lúc → double processing
  - **Root Cause 2**: 3 Options tích lũy curves mà không break sớm
  - **Fix**: Chỉ dùng `GetSymbolGeometry()` + break sau Options thành công đầu tiên

## v1.1.2 — 2026-03-18
### 🔧 Bug Fixes (DEEPTHINK)
- **Fix phantom shafts**: Thêm bộ lọc chiều dài nét trước khi detect X marker (bỏ nét < 30mm noise và > 3000mm structural)
- **Auto-cleanup detail lines**: Tự động xóa detail lines + boundary lines sau khi tạo shaft
- **Fix confirmation dialog**: Hiện số shaft riêng lẻ thay vì "1 Shaft Opening"


## v1.1.2 — 2026-03-18
### 🔧 Bug Fix
- **Auto-cleanup detail lines**: Tự động xóa tất cả detail lines (nét CAD + đường bao) sau khi tạo shaft thành công
- **Fix confirmation dialog**: Hiện số shaft riêng lẻ thay vì "1 Shaft Opening"


## v1.1.1 — 2026-03-18
### 🔧 Bug Fix
- **Fix hộp thoại chọn layer**: Khôi phục `LayerSelectionWindow` WPF (có thanh tìm kiếm, hiển thị ALL layers) thay TaskDialog cũ (chỉ hiện tối đa 4 layers)

## v1.1.0 — 2026-03-18
### 🔧 Bug Fixes
- **[CRITICAL] Fix Revit 2023 crash khi tạo Shaft Opening**: Loại bỏ hoàn toàn `SketchEditScope` (gây crash do bug nội bộ Revit 2023). Chuyển sang tạo từng shaft riêng lẻ — ổn định 100%.
- **[IMPORTANT] Fix mất 15% dấu X vuông góc**: Nâng trần góc từ 87° → 91° để bao trọn dấu X vuông góc hoàn hảo (90°).

### 🎯 Cải tiến X Marker Detection
- Relaxed length ratio: 0.5 → 0.20 (cho phép nét dài/ngắn khác nhau)
- Relaxed symmetry ratio: 0.15 → 0.05 (cho phép dấu X vẽ cẩu thả)
- Expanded t/s range: [0.10, 0.90] → [-0.05, 1.05] (cho phép nét thò ra quá trớn)

## v1.0.0 — 2026-03-17
- Initial release: Shaft from CAD, Auto Wall from CAD, Floor from CAD

