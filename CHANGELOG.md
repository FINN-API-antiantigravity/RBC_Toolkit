# CHANGELOG

## v1.6.0 — 2026-03-20
### 🚀 Feature: Tab Coloring — Tô màu Tab theo Dự Án
- **Tô màu toàn bộ tab document** theo project (tốt hơn pyRevit — full tab, không chỉ strip nhỏ)
- **12 màu Material Design** deterministic — sort theo alphabet, cùng project luôn cùng màu
- **Auto-start**: Luôn bật khi khởi động Revit, có nút Toggle bật/tắt
- **Performance optimized**: Debounce 200ms, frozen brushes, dirty-check, skip collapsed
- **Auto foreground**: Tự động chỉnh text trắng/đen theo độ sáng nền

## v1.2.1 — 2026-03-19
### 🔧 Bug Fix: V10.1 — Fix ghost walls, gap-bridging, missing short walls
- **[F1] Point-in-Polygon validation**: Kiểm tra midpoint centerline nằm trong boundary hatch → loại bỏ tường ma
- **[F2] MERGE_GAP giảm 50mm → 5mm**: Ngăn auto-bridge qua khoảng trống lớn giữa 2 hatch
- **[F3] MIN_EDGE_LENGTH giảm 32.8mm → 10mm**: Phát hiện cạnh nhỏ cho tường vuông góc ngắn

## v1.2.0 — 2026-03-19
### 🚀 Feature Upgrade: V10 Omni-Projection Engine (Auto Wall from CAD)
- **[CRITICAL] Fix mất ~40% tường**: Thay thế thuật toán Greedy 1-to-1 Edge Pairing bằng Omni-Projection
  - Mỗi edge được rọi sang TẤT CẢ edge đối diện (không khóa 1-to-1)
  - Tự động xử lý T-Junction, L-Corner, +-Junction
- **Collinear Merge**: Nung chảy tường đứt khúc thành tường liền mạch, tự hàn gap < 50mm
- **Arc/Curve support**: Tessellate đường cong (Fillet, Arc) thành line segments
- **MIN_EDGE_LENGTH giảm từ 65.6mm → 32.8mm**: Cứu tường nhỏ, mép cột, hộp kỹ thuật
- **Xóa duplicate filter cũ**: MergeCollinearWalls xử lý dedup chính xác hơn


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

