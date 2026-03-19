# SHAFT FROM CAD — Full Development Log

**Ngày**: 2026-03-18 → 2026-03-19  
**Version cuối**: v1.7.0 (tag `v1.7.0`)

---

## Tổng quan

Phát triển tính năng tự động tạo Shaft Opening từ file CAD trong Revit. Tool đọc layer CAD, nhận diện dấu X (X markers), tạo đường bao rectangle, và vẽ Shaft Opening hàng loạt.

## Git Version History

| Tag | Commit | Mô tả |
|-----|--------|-------|
| v1.3.0 | a053ef5 | Baseline — AABB pipeline, angle 5°-91° |
| v1.4.0 | 61521bc | OBB Smart Snap (FAILED — rolled back) |
| v1.5.0 | ed6c644 | Minimal angle fix: 5° → 1.0° trên v1.3.0 |
| v1.5.1 | 4c969f7 | Highlight shafts (OverrideGraphicSettings) |
| v1.5.2 | 4574981 | Error diagnostics cho failed profiles |
| v1.5.3 | 7410757 | Snap collapse prevention (chưa fix root cause) |
| v1.5.4 | 165750d | Green detail line boundaries (thay OverrideGraphics) |
| v1.6.0 | 3beffab | Anti-Sliver 50mm + Area Shield (chưa fix root cause) |
| v1.6.1 | a4d78e7 | DIAGNOSTIC: Tắt Snap + edge logging |
| v1.6.2 | bff435f | Per-edge IsAlmostEqualTo debug logging |
| **v1.7.0** | **f88f666** | **FIX ROOT CAUSE: IsAlmostEqualTo → DistanceTo** |

## Root Cause (phát hiện tại v1.6.2)

### Triệu chứng
- 264 X markers detected → 186 shafts OK + **78 PROFILE<3 failures**
- ALL 78 polygons có 4 points, ALL edges 150-800mm, nhưng `profile.Size = 2`

### Nguyên nhân
`XYZ.IsAlmostEqualTo(XYZ, double)` của Revit API trả về **TRUE sai** cho edges 150mm:

```
v1.6.2-DEBUG output:
e0:OK(300.0mm) e1:SKIP(150.0mm) e2:OK(300.0mm) e3:SKIP(150.0mm)
```

Pattern: cạnh ngắn (~150mm) luôn bị SKIP, cạnh dài OK.

### Fix v1.7.0
```diff
- if (!p1.IsAlmostEqualTo(p2, 0.001))
+ if (p1.DistanceTo(p2) > 0.001)
```

Áp dụng tại 2 vị trí:
- Profile building (shaft creation) — `Cmd_ShaftFromCad.cs` line ~301
- Boundary drawing (detail lines) — `Cmd_ShaftFromCad.cs` line ~218

## Kiến trúc Pipeline

```
Bước 1: ExtractLinesFromLayer() → allLines (2554)
Bước 1b: Vẽ Detail Lines (transaction)
Bước 2a: FindXMarkersWithEndpoints → CreateRectanglePointsFromXMarker → rects (264)
Bước 2.5: MergeAdjacentRectangles → polygons (264)
Bước 2b: Vẽ boundary Detail Lines (transaction)
Bước 2.5b: SnapPolygonsToStructuralEdges (Area Shield validation)
Bước 3: Batch NewOpening → Shaft Openings (transaction)
Bước 3b: Vẽ đường bao xanh lá (RBC_ShaftHighlight subcategory)
Bước 4: Xóa detail lines tạm
```

## Files liên quan

| File | Nội dung |
|------|----------|
| `Cmd_ShaftFromCad.cs` | Pipeline chính, Snap, Highlight, batch shaft creation |
| `CadOpeningExtractorService.cs` | X marker detection, AABB rectangle, Merge, Validate |

## Tính năng

- **X Marker Detection**: Angle 1.0°-95.0°, length ratio ≥0.10, symmetry ≥0.02
- **AABB Rectangle**: Anti-Sliver (min 50mm dimension)
- **Snap to Structural**: Area Shield (3-layer validation: area + edge 3mm)
- **Batch Creation**: Single transaction, FailureHandler
- **Visual Feedback**: Green detail line boundaries (RBC_ShaftHighlight subcategory)
- **Error Diagnostics**: PROFILE<3/EXCEPTION/NULL_RETURN breakdown

## Lessons Learned

1. **`XYZ.IsAlmostEqualTo` KHÔNG đáng tin** — luôn dùng `DistanceTo` trực tiếp
2. **Version tag trong dialog** — PHẢI có để verify đúng build đang chạy
3. **Revit DLL lock** — phải đóng Revit trước khi copy DLL mới
4. **Diagnostic-first debugging** — thêm logging trước, fix sau
5. **Deep Think v4 analysis** — phân tích AABB illusion + snap + tolerance chain
