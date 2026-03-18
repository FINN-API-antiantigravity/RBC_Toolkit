# 🧠 DEEP THINK: Shaft Opening Detection — Vấn đề, Lỗ hổng Logic & Code Snapshot

**Version hiện tại**: v1.3.0 (git tag)  
**Ngày**: 2026-03-18  
**Trạng thái**: Tool vẽ đúng vị trí nhưng THIẾU nhiều shaft openings

---

## 1. TỔNG QUAN PIPELINE

```
ExtractLinesFromLayer()          ← Trích xuất lines từ CAD layer
    ↓
allLines (VD: 714 lines)
    ↓
[Step 1] Vẽ Detail Lines         ← OK, vẽ ĐỦ, ĐÚNG vị trí
    ↓
FindXMarkersWithEndpoints()      ← ★ BOTTLENECK: bỏ sót nhiều X
    ↓ Filter: length 30mm-3000mm
    ↓ DeduplicateLines (O(n) hash)
    ↓ GroupLinesByProximity (O(n) grid, radius=5.0 ft ≈ 150cm)
    ↓ ValidateXMarkerPair (5 checks)
    ↓ Greedy assign (multi-X per group, used-line tracking)
    ↓
xMarkers (VD: chỉ ~30/60 detected)
    ↓
CreateRectanglePointsFromXMarker  ← AABB từ 4 endpoints
    ↓
MergeAdjacentRectangles           ← Merge L/U/T shapes
    ↓
[Step 3] Create Shaft Openings    ← Batched single transaction
```

---

## 2. CÁC VẤN ĐỀ ĐÃ XÁC ĐỊNH

### 2.1 ❌ Dấu X có nét song song bao ngoài

**Pattern thực tế trong CAD:**
```
│ ╲  ╱ │     = 4 nét: 2 chéo (╳) + 2 dọc song song (│ │)  
│  ╲╱  │     Tool detect 2 nét chéo = OK
│  ╱╲  │     2 nét dọc = BOUNDARY THẬT — nhưng bị bỏ qua
│ ╱  ╲ │     
```

**Hậu quả**: Rectangle tạo từ X endpoints **NHỎ HƠN** kích thước lỗ mở thật.

**Đã thử**: `ExpandRectsWithParallelLines()` → THẤT BẠI vì expand quá rộng trong vùng dày đặc, gộp nhiều X lại thành 1 shaft khổng lồ.

**Chưa giải quyết**.

---

### 2.2 ❌ Dấu X chỉ trích xuất được 2 nét song song (thiếu 2 nét chéo)

**Nguyên nhân**: `ExtractLinesFromLayer` break sau Options đầu tiên thành công (line 545-546). Một số nét chéo chỉ visible ở Options khác.

**Hoặc**: Nét chéo nằm trong nested block CAD → không được flatten ra.

**Hậu quả**: Chỉ có 2 nét song song → `ValidateXMarkerPair` reject vì `cross ≈ 0` (parallel).

**Đã thử**: `FindParallelPairRectangles()` + cross-validation → logic đúng nhưng cần kiểm tra thêm.

---

### 2.3 ⚠️ GroupLinesByProximity gom lines sai group

**Logic hiện tại**: Group bằng midpoint distance < 5.0 ft (~150cm).  
**Lỗ hổng**: 
- 2 nét của 1 X có midpoint xa nhau → chia vào 2 groups khác nhau → KHÔNG BAO GIỜ được so sánh
- Spatial grid chỉ check 9 cells lân cận → nếu 2 midpoints ở cell xa nhau → miss

**Ví dụ**: X mark 1m x 2m → midpoint line 1 và midpoint line 2 cách nhau ~1.5m → OK (< 5ft). Nhưng X mark rất lớn (2m x 3m) → midpoints cách >5ft → CHIA GROUP.

---

### 2.4 ⚠️ usedLineIndices trong greedy assign

**Logic**: Sort candidates by score → assign best first → mark lines as used.  
**Lỗ hổng**: Trong group lớn (nhiều X marks gần nhau), 1 nét có thể là cạnh của 2 X marks khác nhau. Greedy assign cho score tốt nhất → nét bị "ăn mất" → X kia thiếu nét → MISS.

---

### 2.5 ⚠️ Duplicate check quá chặt hoặc quá lỏng

```csharp
bool isDuplicate = markers.Any(m => m.Center.DistanceTo(marker.Center) < X_MARKER_TOLERANCE * 3);
```

**Lỗ hổng**: 
- `X_MARKER_TOLERANCE` = ? (cần kiểm tra giá trị)
- Nếu tolerance quá lớn → 2 X gần nhau bị coi là duplicate → MISS
- Nếu quá nhỏ → 1 X bị detect 2 lần → duplicate shaft

---

## 3. CODE SNAPSHOT — ValidateXMarkerPair (5 checks)

```csharp
// Check 1: Không song song
double cross = d1x * d2y - d1y * d2x;
if (Math.Abs(cross) < 1e-10) return null;      // ← REJECT nét song song (parallel pair)

// Check 2: Giao điểm nằm trên đoạn thẳng
if (t < -0.15 || t > 1.15 || s < -0.15 || s > 1.15) return null;

// Check 3: Tỷ lệ chiều dài (ratio > 0.10)
double lengthRatio = Min(len1,len2) / Max(len1,len2);
if (lengthRatio < 0.10) return null;            // ← X rất dẹt (200x2000mm) OK

// Check 4: Góc 5° - 91°
double angleDeg = Acos(|dot|) * 180/π;
if (angleDeg < 5 || angleDeg > 91) return null;

// Check 5: Symmetry (min/max distance from intersection to endpoints)
if (maxDist == 0 || (minDist/maxDist) < 0.02) return null;
```

### Điểm mù của 5 checks:
1. **Check 1**: Reject TẤT CẢ nét song song — đúng cho X detection nhưng miss pattern │╳│
2. **Check 2**: ±0.15 có thể quá chặt cho nét vẽ cẩu thả trong CAD
3. **Check 5**: Symmetry 0.02 rất lỏng — có thể sinh phantom X giữa 2 nét ngẫu nhiên

---

## 4. CODE SNAPSHOT — GroupLinesByProximity (spatial grid)

```csharp
// Cell size = tolerance (5.0 ft)
// Mỗi line → grid cell dựa trên MIDPOINT
// Group: check 9 cells lân cận (3x3)
// Lỗ hổng: chỉ group theo seed line → không transitive
//   Nếu A gần B, B gần C, nhưng A xa C → C KHÔNG vào group của A
```

### Lỗ hổng quan trọng:
**KHÔNG có transitive grouping.** Hiện tại chỉ group lines gần seed line (line i), không mở rộng group chain.

---

## 5. CODE SNAPSHOT — ExtractLinesFromLayer

```csharp
var optionsList = new List<Options>
{
    new Options { ComputeReferences = false, IncludeNonVisibleObjects = false },
    new Options { ComputeReferences = false, IncludeNonVisibleObjects = true },
    new Options { ComputeReferences = true, IncludeNonVisibleObjects = true }
};

foreach (var opt in optionsList)
{
    GeometryElement geoElement = instance.get_Geometry(opt);
    ProcessGeometryForLines(doc, geoElement, transform, targetLayerLower, lines);
    if (lines.Count > 0) break;   // ← BREAK SAU OPTIONS ĐẦU TIÊN
}
```

### Điểm mù:
**Break after first success** → nếu Options 1 trả về MỘT SỐ lines nhưng Options 2 trả về THÊM lines khác → bị miss. Tuy nhiên user xác nhận Step 1 vẽ ĐỦ lines → bottleneck KHÔNG phải ở đây.

---

## 6. CODE SNAPSHOT — CreateRectanglePointsFromXMarker

```csharp
// AABB (Axis-Aligned Bounding Box) từ 4 endpoints
double minX = endpoints.Min(p => p.X);
double maxX = endpoints.Max(p => p.X);
double minY = endpoints.Min(p => p.Y);
double maxY = endpoints.Max(p => p.Y);
// → Rectangle song song trục X/Y
```

### Điểm mù:
- Nếu X xoay → AABB lớn hơn kích thước thật
- KHÔNG hỗ trợ Oriented Bounding Box

---

## 7. BẢNG TỔNG HỢP VẤN ĐỀ

| # | Vấn đề | Mức độ | Đã fix? | Ghi chú |
|---|--------|--------|---------|---------|
| 1 | 1 X per group | Cao | ✅ | Multi-X + greedy assign |
| 2 | Validation quá chặt | Trung bình | ✅ | Loosened thresholds |
| 3 | O(n²) perf | Cao | ✅ | Hash + spatial grid |
| 4 | 300 transactions | Cao | ✅ | Batched 1 transaction |
| 5 | Nét // bao ngoài X | **Cao** | ❌ | Expand gây giant shaft |
| 6 | X chỉ có 2 nét // | **Cao** | ❌ | Parallel pair cần refine |
| 7 | Grouping không transitive | Trung bình | ❌ | Có thể chia X ra 2 groups |
| 8 | usedLines ăn mất nét | Thấp-TB | ❌ | Greedy assign tradeoff |
| 9 | Duplicate tolerance | Thấp | ❌ | Cần check X_MARKER_TOLERANCE |

---

## 8. ĐỀ XUẤT HƯỚNG GIẢI QUYẾT (chưa implement)

### Cho vấn đề #5 + #6 (nét song song):
**Phương án A**: Detect TOÀN BỘ pattern │╳│ cùng lúc (4 nét → 1 shaft)
- Tìm group 4 nét: 2 chéo giao nhau + 2 song song bao ngoài
- Rectangle lấy từ nét song song (không từ X endpoints)
- Cần algorithm mới hoàn toàn

**Phương án B**: Detect cặp song song + cross-validation, nhưng GIỚI HẠN expand
- FindParallelPairRectangles + HasCrossingLineBetween (đã code)
- Nhưng KHÔNG expand X marker rects
- Parallel pairs tạo THÊM rects riêng (không merge với X rects)

### Cho vấn đề #7 (grouping):
**Phương án**: Union-Find (Disjoint Set Union) thay vì seed-based grouping
- Transitive: nếu A gần B và B gần C → A,B,C cùng group
- Hiệu năng O(n·α(n)) ≈ O(n)

---

## 9. FILE LIÊN QUAN

| File | Dòng | Chức năng |
|------|------|-----------|
| `Cmd_ShaftFromCad.cs` | 80-200 | Pipeline chính |
| `Cmd_ShaftFromCad.cs` | 523-551 | ExtractLinesFromLayer |
| `CadOpeningExtractorService.cs` | 429-512 | FindXMarkersWithEndpoints |
| `CadOpeningExtractorService.cs` | 518-600 | ValidateXMarkerPair |
| `CadOpeningExtractorService.cs` | 730-770 | DeduplicateLines |
| `CadOpeningExtractorService.cs` | 1070-1130 | GroupLinesByProximity |
| `CadOpeningExtractorService.cs` | 770-800 | CreateRectanglePointsFromXMarker |
