# 🔍 BÁO CÁO TỔNG HỢP: Auto Wall From CAD — Phân tích toàn diện cho Gemini Deep-Think

> **Version hiện tại:** 1.3.3 | **Date:** 2026-03-19  
> **Kết quả S-Thay:** 856 walls (mục tiêu: ~1500)  
> **Tỷ lệ phát hiện:** ~57%

---

## 1. TỔNG QUAN VẤN ĐỀ

Tool vẽ tường từ CAD hatch boundaries chỉ đạt ~57% số tường mong đợi. Đã thử:
- V9 (greedy pairing): 492 walls
- V10 (Omni-Projection): 815 walls
- V10.3 (best-fit tolerance 15mm): **856 walls**
- Mục tiêu: **~1500 walls**

---

## 2. DEBUG LOG V10.3 — S-Thay (kết quả mới nhất)

```
Layer: S-Thay
WallTypes: Gosan_100(100mm), Gosan_140(140mm), Gosan_180(180mm), 
           Gosan_200(200mm), Gosan_245(245mm), Gosan_80(80mm), 
           Gosan_GLC1_120(120mm), Gosan_GLC1_150(150mm)

[STAGE 1] BOUNDARIES: 472 boundaries, 2929 points
  tiny(<6pts): 293 boundaries
  small(6-9): 170 boundaries  
  normal(10+): 9 boundaries

[STAGE 2] EDGES: 2457 raw → 2456 kept, 1 filtered (<10mm)
  >1000mm: 498 edges
  200-1000mm: 1057 edges
  50-200mm: 901 edges

[STAGE 3] Omni-Projection: 1,506,756 candidate pairs
  ✅ Accepted: 885
  ❌ perpDist out-of-range: 1,464,390 (97.2%)
  ❌ no WallType match: 34,820 (2.3%)
  ❌ no/short overlap: 6,661 (0.4%)
  ❌ not-parallel: 0

  Unmatched perpDist (34,820 pairs):
    <50mm: 449 | 50-100: 389 | 200-500: 6,807 | >500: 27,175

[STAGE 4] MERGE: 885 raw → 856 final (29 merged)
  Gosan_80: 380 walls (44.4%)
  Gosan_180: 207 walls (24.2%)
  Gosan_GLC1_120: 133 walls (15.5%)
  Gosan_GLC1_150: 50 walls (5.8%)
  Gosan_245: 48 walls (5.6%)
  Gosan_100: 34 walls (4.0%)
  Gosan_140: 3 walls (0.4%)
  Gosan_200: 1 wall (0.1%)

SUMMARY: 472 boundaries → 2456 edges → 885 raw → 856 final
```

---

## 3. PHÂN TÍCH BOTTLENECK — Tại sao chỉ 856/1500?

### 3.1 Stage 1: Boundary Extraction — CÓ VẤN ĐỀ LỚN

**472 boundaries** cho 856 tường ≈ 1.8 tường/boundary.

**Vấn đề:** Mỗi hatch boundary là 1 closed polygon (hình chữ nhật). Mỗi polygon có 4-5 edges. Một bức tường cần 2 edge song song (1 cặp). Nếu mỗi boundary tạo tối đa 2 cặp (ngang + dọc), thì 472 boundaries → tối đa ~944 walls.

**⚠️ Nhưng mục tiêu 1500 walls → cần ~750 boundaries** mà chỉ có 472.

**Câu hỏi quan trọng:** 
- Có bao nhiêu hatch boundary trong CAD thực tế? 
- 472 có đúng không? Hay bị thiếu nhiều?
- Khi tôi cần layer "S-Thay", liệu tên layer trong CAD có match chính xác không?
- Có boundaries nào bị reject vì không closed (<16mm tolerance)?

### 3.2 Stage 2: Edge Building — OK

2457 raw → 2456 kept. Chỉ filter 1 edge. Không mất data ở đây.

### 3.3 Stage 3: Omni-Projection — CÓ VẤN ĐỀ

**6,661 pairs bị reject vì no/short overlap.** Tại sao?

Khi 2 edge song song, cùng thickness, nhưng overlap < 32.8mm — có thể do:
- Edge quá ngắn (50-200mm range) ở góc hatch polygon
- 2 edge song song nhưng shifted (không overlap đủ)
- Tường vuông góc: edge A nằm trên cạnh dọc, edge B nằm trên cạnh ngang kế bên — chúng KHÔNG overlap dọc

**34,820 pairs no WallType match** (sau best-fit 15mm):
- 449 ở <50mm: quá mỏng — không phải wall
- 389 ở 50-100mm: **có thể là wall 60mm, 70mm, 90mm** mà user chưa tạo WallType
- 6,807 ở 200-500mm: đa số false positive (2 boundaries xa nhau)
- 27,175 ở >500mm: false positive

### 3.4 Stage 4: Merge — OK

885 → 856 (chỉ merge 29). Rất ít merge, có thể do:
- COLLINEAR_LATERAL_TOL = 49.2mm quá lỏng
- MERGE_GAP = 164mm khá lớn nhưng chỉ merge 29

---

## 4. ĐIỂM MÙ (BLIND SPOTS) — Những gì tôi KHÔNG biết

| # | Điểm mù | Tại sao quan trọng |
|---|---------|---------------------|
| 1 | **Tổng số hatch trong CAD thực tế** | Nếu CAD có 1000 hatches mà tool chỉ extract 472, vấn đề ở boundary extraction |
| 2 | **Layer naming** | `IsLayerMatch` dùng `Contains` — có thể match SAI layer hoặc BỎ SÓT layer |
| 3 | **Hatch dạng khác** | Một số CAD hatch có boundary là Solid/Region, không phải PolyLine/Line |
| 4 | **PolyLine không closed** | Nếu gap > 16mm, boundary bị reject. Tolerance nên nới? |
| 5 | **Fill pattern lines** | Loose Lines bao gồm cả hatch fill pattern. BuildClosedLoops có thể tạo FALSE boundaries từ fill lines |
| 6 | **Nested blocks** | Recursive traversal xuống depth 5 — đủ chưa? |
| 7 | **User có bao nhiêu layers?** | Có thể cần chạy trên nhiều layers (S-Thay + S-Manh + ...) |
| 8 | **MIN_OVERLAP_FEET quá lớn** | 32.8mm overlap tối thiểu — tường ngắn 50mm ở góc chỉ overlap 20mm → bị reject |
| 9 | **Angle bucketing edge case** | Bucket size = 3° — edge ở 0° và 179° nằm khác bucket nhưng gần song song |
| 10 | **PolyEdge.Direction flip** | Normalize hướng nhưng edge trên boundary ngược chiều vẫn cùng direction → tốt. Nhưng nếu dir flipped sai? |

---

## 5. GIẢ THUYẾT VỀ NGUYÊN NHÂN ~650 WALLS THIẾU

### Giả thuyết A: Thiếu Boundaries (xác suất CAO)
- 472 boundaries → ~856 walls
- Cần ~750+ boundaries cho ~1500 walls
- Nguyên nhân: hatch boundary dạng Solid/Region bị bỏ qua, hoặc layer filtering sai

### Giả thuyết B: Edge quá ngắn bị bỏ (xác suất TRUNG BÌNH)
- MIN_EDGE_LENGTH = 32.8mm filter edge ngắn
- Nhiều tường ở góc có edge ngắn 10-30mm
- Nhưng debug cho thấy chỉ filter 1 edge → KHÔNG PHẢI nguyên nhân chính

### Giả thuyết C: Overlap quá nhỏ bị reject (xác suất TRUNG BÌNH)
- 6,661 pairs bị reject vì no/short overlap
- Nếu giảm MIN_OVERLAP_FEET xuống 5mm → có thể thêm 100-200 walls

### Giả thuyết D: thiếu WallType cho thickness nào đó (xác suất THẤP)
- Đã dùng best-fit 15mm tolerance
- Chỉ thêm 41 walls (815→856) — không đáng kể
- 389 pairs ở 50-100mm unmatched — nhưng đây là edge count, không phải wall count

---

## 6. ĐỀ XUẤT HƯỚNG TIẾP CẬN

1. **Xác nhận số lượng boundary thực tế**: thêm log đếm TẤT CẢ geometry objects trên layer (kể cả non-polyline) 
2. **Giảm MIN_OVERLAP_FEET**: từ 32.8mm xuống 5mm → bắt thêm tường ngắn
3. **Kiểm tra layer**: log tên layer match vs reject
4. **Hỗ trợ Solid/Region**: thêm handler cho GeometryObject dạng Solid  
5. **Giảm MIN_WALL_LENGTH**: từ 65.6mm xuống 20mm → giữ tường ngắn

---

## 7. FULL SOURCE CODE

Xem file: `docs/wall_from_cad_code_capture.md`
