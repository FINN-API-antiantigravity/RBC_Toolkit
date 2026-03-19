# 🔬 Auto Wall From CAD — Full Code Capture v1.5.3 (V12.1 Engine)

## 📊 Trạng thái

| Version | Boundaries | Edges | Raw | Final | Notes |
|---------|-----------|-------|-----|-------|-------|
| V10.3 (1.4.x) | 472 | 2456 | 885 | 885 | Baseline |
| V12 (1.5.2) | 472 | 2456 | 1017 | 943 | +Smart Corner, +Ghost Filter |
| V12.1 (1.5.3) | 472 | 2456 | TBD | TBD | extDist: t/2→t/4 |

## 🔧 V12 Features
1. **Point-In-Polygon Ghost Filter** — Ray-Casting 2D. Reject centerline nếu midpoint nằm NGOÀI mọi boundary polygon.
2. **True-Centerline** — Chiếu endpoints lên CẢ HAI edges rồi lấy midpoint. Fix tường lệch do CAD vẽ "cưa".
3. **Smart Corner Extension** — Bơm dài centerline thêm `thickness/4` ở 2 đầu (nếu đầu mở rộng vẫn nằm trong hatch). Fix mất cạnh L.

## 🐛 5 Bug Reports V12

| # | ID | Bug | Status | Root Cause |
|---|-----|-----|--------|------------|
| 1 | 2086776 | Tường lệch ~245mm | ⚠️ CAD data | 2 edge hơi lệch góc → True-Midpoint vẫn hơi nghiêng |
| 2 | 2086614 | Tường dư 80mm trong hatch 180mm | ⚠️ Complex | Hatch nhỏ nằm TRONG hatch lớn → midpoint pass PIP |
| 3 | 2086182 | Double tường tại góc L 150mm | ✅ Fixed v1.5.3 | extDist t/2 quá lớn → overlap 2 tường |
| 4 | 2087445 | Tường lệch ~180mm tại góc | ⚠️ CAD data | Giống bug 1 |
| 5 | 2087671 | Thiếu tường 180mm tại GCT2 | ⚠️ Investigate | Edge pair không match hoặc PIP false negative |

## 📐 Constants V12.1

```csharp
THICKNESS_TOLERANCE_MM = 15.0;      // WallType matching ±15mm
PARALLEL_ANGLE_TOL_DEG = 3.0;       // Song song tolerance
MIN_EDGE_LENGTH_FEET = 10mm;        // Bỏ edge < 10mm
MIN_OVERLAP_FEET = 3mm;             // Overlap tối thiểu
MIN_PERP_DIST_MM = 30.0;            // Tường mỏng nhất
MAX_PERP_DIST_MM = 1500.0;          // Tường dày nhất
COLLINEAR_LATERAL_TOL_FEET = 10mm;  // Merge tolerance ngang
MERGE_GAP_FEET = 5mm;               // Gap khi merge
MIN_WALL_LENGTH_FEET = 10mm;        // Tường ngắn nhất
Smart Corner extDist = thickness/4  // V12.1: giảm từ t/2
```

## 📐 Pipeline V12.1

```
CAD Link → Pick → Layer Picker Dialog (multi-select) →
ExtractClosedBoundaries (PolyLine/Solid/LooseLines) →
Build PolyEdges (with BoundaryIndex) →
Omni-Projection:
  → Angle Bucketing O(N*k)
  → Parallel check (3° tolerance)
  → PerpDist filter (30-1500mm)
  → WallType best-fit (±15mm)
  → GetOverlapCenterline V12:
      1. Overlap via DotProduct+swap
      2. TRUE MIDPOINT (project onto both edges)
      3. SMART CORNER (extend thickness/4 if inside hatch)
      4. GHOST FILTER (Point-In-Polygon ray-cast midpoint)
→ MergeCollinearWalls (lateral 10mm, gap 5mm)
→ Wall.Create (center ref, auto-join enabled)
```

## 📝 KEY FUNCTIONS (simplified)

### GetOverlapCenterline V12 (core algorithm)
```csharp
private Line GetOverlapCenterline(PolyEdge a, PolyEdge b, double thicknessMm, List<List<XYZ>> boundaries)
{
    // 1. OVERLAP
    double a0 = 0, a1 = (a.End - a.Start).DotProduct(a.Direction);
    if (a0 > a1) swap;
    double b0/b1 = project b onto dirA;
    overlapStart = Max(a0, bMin); overlapEnd = Min(a1, bMax);

    // 2. TRUE MIDPOINT
    pA_start/end = points on edge A at overlap range
    pB_start/end = project pA points onto edge B line
    cStart = (pA_start + pB_start) / 2
    cEnd = (pA_end + pB_end) / 2

    // 3. SMART CORNER (thickness/4)
    extDist = thicknessMm / 4 / 304.8;
    if (extended start inside hatch) → extend
    if (extended end inside hatch) → extend

    // 4. GHOST FILTER
    if midpoint NOT inside any boundary → reject
    return finalLine;
}
```

### IsPointInsideAnyBoundary (Ray-Casting)
```csharp
private bool IsPointInsideAnyBoundary(XYZ pt, List<List<XYZ>> boundaries, double tol)
{
    foreach boundary:
        // AABB quick reject
        if outside bounding box → skip
        // Ray-cast crossing number
        for each edge of polygon:
            if ray crosses edge → toggle inside
        if inside → return true
    return false;
}
```

## 📋 Debug Log V12 (S-Thay)

```
472 boundaries → 2456 edges → 1017 raw → 943 final

Type breakdown:
  Gosan_80:       455 raw → 453 final (48%!)
  Gosan_180:      292 raw → 229 final
  Gosan_GLC1_120: 135 raw → 133 final
  Gosan_245:       54 raw →  52 final
  Gosan_GLC1_150:  40 raw →  38 final
  Gosan_100:       34 raw →  34 final
  Gosan_140:        6 raw →   3 final
  Gosan_200:        1 raw →   1 final

Rejection stats (1.5M pairs):
  perpDist out-of-range: 1,464,390 (97.2%)
  no WallType match:        34,820 (2.3%)
  no/short overlap:          6,529 (0.4%)
  Accepted:                  1,017 (0.07%)
```

## ❓ Câu hỏi mở cho Gemini

1. **Gosan_80 chiếm 48% tường** — có hợp lý không? Hay nhiều edge pairs vô tình match 80mm?
2. **Bug 2 (hatch lồng nhau)** — làm sao phân biệt "hatch cửa sổ bên trong hatch tường"?
3. **Bug 5 (thiếu tường)** — cần thêm gì để debug specific missing wall?
