# 🧠 DEEP THINK: Shaft Opening Merge Crash — Revit 2023

## TÓM TẮT NHANH
- Tool "Shaft from CAD" tạo **56 shaft rời** thành công ✅
- Gộp 56 shaft → 1 shaft: **12/56 OK, loop 13 → CRASH Revit** ❌
- Đã thử **5 fix** khác nhau → tất cả FAIL
- Root cause: **BUG NỘI BỘ Revit 2023** trong `SketchEditScope`

---

## VẤN ĐỀ 1: MERGE SHAFT CRASH

### Tình huống
1. Tạo 56 shaft openings rời (mỗi cái = 1 boundary loop khép kín) → ✅ Thành công
2. Gộp vào 1 shaft:
   - Lấy boundary curves từ sketch.Profile của 56 shaft (đã được Revit validate)
   - Xóa 56 shaft rời
   - Tạo 1 shaft mới với boundary[0]
   - Dùng `SketchEditScope` thêm từng boundary[1..55]
   - **Loop 1→12: OK** (failureItems.size() == 0)
   - **Loop 13: CRASH** ("Lines must be in closed loops")

### Journal Evidence (journal.0092.txt)
```
[3090-3100] updateForChangedSketch : failureItems.size() == 0  (loops 2-12 OK)
[3101] updateForChangedSketch : failureItems.size() == 2, errorMsg = Lines must be in closed loops
[3103] Error dialog for transaction "Thêm boundary 13"
[3105] Failing: <Sketch> Model Lines id 6290734, id 6290736
[3109] DBG_WARN: An internal error has occurred.
[3111] Expect a soft crash after this warning.
[3113] TransactionGroup::rollBack() → dump file (.dmp)
[3114] EditScope called cancel() in destructor, but exception thrown out
```

### Crash Chain (BẤT BIẾN — xảy ra MỌI LẦN)
```
addTrans.Commit()
  → Revit internal: updateForChangedSketch()
    → failureItems detected (lines not in closed loops)
      → ShaftFailureHandler.PreprocessFailures() called
        → returns ProceedWithRollBack
          → Revit internal: TransactionGroup::rollBack()
            → ApplicationException thrown
              → SketchEditScope destructor tries cancel()
                → CRASH (EditScope.cpp:47)
```

### 5 Fix Attempts — TẤT CẢ FAIL

| # | Fix | Kết quả |
|---|---|---|
| 1 | `SketchEditCallback` trả `ProceedWithRollBack` thay vì `ProceedWithCommit` | ❌ Crash vẫn xảy ra — crash trong `TransactionGroup::rollBack()` nội bộ |
| 2 | `SketchEditCallback` trả `Continue` (không `ProceedWithCommit`) | ❌ Crash vẫn — crash xảy ra TRƯỚC callback return |
| 3 | Kiểm tra `addTrans.GetStatus() != Committed` → Cancel editScope | ❌ Crash xảy ra TRONG `addTrans.Commit()`, code không kịp chạy |
| 4 | Pre-validate `ValidateClosedLoop()` trước Commit | ❌ Curves riêng lẻ OK nhưng GEOMETRIC INTERFERENCE với existing sketch lines |
| 5 | Tách thành 2 bước riêng biệt (tạo rời → dialog → gộp) | ❌ Vẫn crash vì dùng SketchEditScope |

### Tại sao curves hợp lệ khi rời nhưng lỗi khi gộp?

**GEOMETRIC INTERFERENCE**: Khi sketch có 12+ boundary loops, Revit validate TẤT CẢ lines trong sketch cùng lúc. Nếu lines của loop 13 nằm QUÁ GẦN hoặc GIAO NHAU với lines của loops 1-12 → Revit coi chúng "connected" → loop mở → "Lines must be in closed loops".

Đây KHÔNG phải lỗi code — đây là hành vi nội bộ của Revit khi validate sketch geometry.

### Kết luận VẤN ĐỀ 1
**`SketchEditScope` trong Revit 2023 KHÔNG AN TOÀN khi `Commit()` gặp lỗi sketch validation.** Không có public API workaround. Crash xảy ra bên trong Revit code (TransactionGroup.gen.cpp:232, EditScope.cpp:47).

---

## VẤN ĐỀ 2: TOOL VẼ THIẾU SHAFT OPENING (X MARKER DETECTION)

### Tình huống
- File CAD có ~70+ dấu X marker
- Tool chỉ detect ~56 dấu X
- Một số dấu X bị bỏ qua

### Đã fix (relaxed parameters)
- `GroupLinesByProximity`: 2.0 → 5.0 feet
- `symmetryRatio`: 0.25 → 0.15
- `t,s range`: [0.15, 0.85] → [0.10, 0.90]

### Vẫn thiếu — có thể do:
1. Dấu X quá nhỏ hoặc quá lớn → ngoài size range
2. Dấu X nằm trong nested CAD block → không được explode
3. Lines của dấu X bị trùng (duplicate) → bị loại bởi `DeduplicateLines`
4. Dấu X có góc quá nhọn hoặc quá tù → bị loại bởi angle check (5°-87°)

---

## CÂU HỎI CHO GEMINI

1. **Có API nào trong Revit 2023 để tạo Shaft Opening với MULTIPLE boundary loops KHÔNG dùng SketchEditScope?**
   - `doc.Create.NewOpening(Level, Level, CurveArray)` chỉ nhận 1 CurveArray = 1 boundary
   - Cần cách thêm boundary thứ 2, 3... mà không crash

2. **SketchEditScope crash khi Commit gặp lỗi — đây có phải known bug Revit 2023?**
   - Crash path: `TransactionGroup.gen.cpp:232` + `EditScope.cpp:47`
   - Có workaround nào không?

3. **Có cách nào validate sketch geometry TRƯỚC khi gọi Transaction.Commit() bên trong SketchEditScope?**
   - Hiện tại crash xảy ra trong `updateForChangedSketch` gọi bởi `Commit()`
   - Nếu validate trước → RollBack thay vì Commit → tránh crash

4. **Geometric interference**: Có cách nào check lines mới có giao nhau / nằm quá gần lines cũ trong sketch không?

5. **Alternative approach**: Thay vì gộp shaft, có thể tạo `Group` chứa 56 shaft không?

---

## CODE HIỆN TẠI

### MergeShaftOpenings (simplified)
```csharp
private void MergeShaftOpenings(Document doc, List<ElementId> shaftIds, Level level)
{
    // M1: Extract boundaries từ individual shafts (đã Revit-validated)
    var allBoundaries = new List<CurveArray>();
    foreach (var shaftId in shaftIds) {
        var shaft = doc.GetElement(shaftId) as Opening;
        var sketch = doc.GetElement(shaft.SketchId) as Sketch;
        foreach (CurveArray loop in sketch.Profile)
            allBoundaries.Add(loop);  // Curves đã valid!
    }

    // M2: Xóa shafts rời
    doc.Delete(shaftIds);  // Transaction riêng

    // M3: Tạo shaft mới với boundary[0]
    mergedShaft = doc.Create.NewOpening(level, level, allBoundaries[0]);

    // M4: Thêm boundary[1..N] via SketchEditScope ← CRASH TẠI ĐÂY
    for (int li = 1; li < allBoundaries.Count; li++) {
        editScope = new SketchEditScope(doc, "...");
        editScope.Start(sketchId);

        addTrans.Start();
        foreach (Curve curve in allBoundaries[li])
            doc.Create.NewModelCurve(Line.CreateBound(sp, ep), sketchPlane);
        
        addTrans.Commit();  // ← CRASH: updateForChangedSketch → TransactionGroup::rollBack()
        editScope.Commit(callback);  // ← NEVER REACHED if loop fails
    }
}
```

### SketchEditCallback
```csharp
public class SketchEditCallback : IFailuresPreprocessor
{
    public FailureProcessingResult PreprocessFailures(FailuresAccessor fa)
    {
        // Fix attempt: Never return ProceedWithCommit
        return hasErrors ? ProceedWithRollBack : Continue;
        // ← DOESN'T HELP — crash happens BEFORE this returns
    }
}
```

### FindXMarkersWithEndpoints (key params)
```csharp
GroupLinesByProximity(uniqueLines, 5.0);  // ~150cm proximity
// Validation:
t,s ∈ [0.10, 0.90]  // giao điểm nằm trong line
lengthRatio >= 0.5   // 2 nét gần bằng nhau  
angleDeg ∈ [5°, 87°] // góc giao
symmetryRatio >= 0.15 // đối xứng
```

---

## MÔI TRƯỜNG

| Item | Value |
|---|---|
| Revit | 2023 (Build px64) |
| .NET | Framework 4.8 |
| API | Nice3point.Revit.Toolkit 2024.* |
| OS | Windows |
| CAD file | .dwg, layer "shaftOP" |
| X markers | ~56 detected / ~70+ expected |
| Individual shafts | 56/68 OK (12 skipped) |
| Merge result | 12/56 OK → crash at boundary 13 |

---

## FILES ĐẦY ĐỦ

Xem file kèm: `DEEP_THINK_Code_Snapshot.txt` (chứa full source code + journal)
