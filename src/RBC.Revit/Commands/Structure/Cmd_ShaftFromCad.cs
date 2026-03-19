using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using RBC.Core.Models;
using RBC.Revit.Services;
using RBC.UI.ViewModels;
using RBC.UI.Views;

namespace RBC.Revit.Commands.Structure
{
    /// <summary>
    /// Command tự động tạo đường bao Opening từ dấu X trong CAD link
    /// Workflow 2 bước:
    ///   Bước 1: Vẽ lại tất cả nét từ layer CAD (giống Cmd_MarkXPositions)
    ///   Bước 2: Từ các nét đã vẽ, nhận diện cặp dấu X → vẽ đường bao rectangle
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class Cmd_ShaftFromCad : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;
            View activeView = doc.ActiveView;

            // Kiểm tra view phải là plan view
            if (!(activeView is ViewPlan))
            {
                TaskDialog.Show("Lỗi", "Vui lòng mở Floor Plan view trước khi chạy lệnh này.");
                return Result.Failed;
            }

            try
            {
                // Bước 0: Tìm tất cả CAD links
                var cadLinks = new FilteredElementCollector(doc)
                    .OfClass(typeof(ImportInstance))
                    .Cast<ImportInstance>()
                    .Where(i => i.IsLinked)
                    .ToList();

                if (cadLinks.Count == 0)
                {
                    TaskDialog.Show("Shaft từ CAD", "Không tìm thấy file CAD link nào trong dự án.");
                    return Result.Cancelled;
                }

                // Bước 1a: Yêu cầu user pick vào dấu X để xác định layer
                TaskDialog.Show("Shaft từ CAD",
                    "Pick vào một nét của dấu X trong file CAD.\n\n" +
                    "Tool sẽ:\n" +
                    "  1. Vẽ lại TẤT CẢ nét trên layer đó\n" +
                    "  2. Nhận diện cặp dấu X\n" +
                    "  3. Vẽ đường bao rectangle");

                string selectedLayer = null;

                try
                {
                    Reference pickedRef = uidoc.Selection.PickObject(
                        ObjectType.PointOnElement,
                        new CadLineFilter(doc),
                        "Pick vào một nét của dấu X trong CAD");

                    if (pickedRef != null)
                    {
                        selectedLayer = GetLayerFromPick(doc, pickedRef);
                    }
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    return Result.Cancelled;
                }

                if (string.IsNullOrEmpty(selectedLayer))
                {
                    // Fallback: hiển thị danh sách layer để chọn
                    var allLayers = GetAllLayers(doc, cadLinks);
                    if (allLayers.Count == 0)
                    {
                        TaskDialog.Show("Lỗi", "Không tìm thấy layer nào trong file CAD.");
                        return Result.Cancelled;
                    }
                    selectedLayer = ShowLayerDialog(allLayers);
                }

                if (string.IsNullOrEmpty(selectedLayer))
                {
                    return Result.Cancelled;
                }

                // Bước 1b: Trích xuất TẤT CẢ lines từ layer
                var allLines = new List<Line>();
                foreach (var cadLink in cadLinks)
                {
                    var lines = ExtractLinesFromLayer(doc, cadLink, selectedLayer);
                    allLines.AddRange(lines);
                }

                if (allLines.Count == 0)
                {
                    TaskDialog.Show("Shaft từ CAD",
                        $"Không tìm thấy đường nào trong layer \"{selectedLayer}\".");
                    return Result.Cancelled;
                }

                // Bước 1c: Vẽ TẤT CẢ lines thành Detail Lines (giống MarkXPositions)
                int drawnLineCount = 0;
                int tooShortCount = 0;
                var allDetailLineIds = new List<ElementId>(); // Track để xóa sau

                using (Transaction trans = new Transaction(doc, $"Bước 1: Vẽ nét từ layer {selectedLayer}"))
                {
                    trans.Start();

                    GraphicsStyle lineStyle = GetWideLineStyle(doc);

                    foreach (var line in allLines)
                    {
                        try
                        {
                            XYZ start = new XYZ(line.GetEndPoint(0).X, line.GetEndPoint(0).Y, 0);
                            XYZ end = new XYZ(line.GetEndPoint(1).X, line.GetEndPoint(1).Y, 0);

                            if (start.DistanceTo(end) < 0.001)
                            {
                                tooShortCount++;
                                continue;
                            }

                            Line flatLine = Line.CreateBound(start, end);
                            DetailCurve detailCurve = doc.Create.NewDetailCurve(activeView, flatLine);

                            if (detailCurve != null)
                            {
                                if (lineStyle != null)
                                    detailCurve.LineStyle = lineStyle;
                                allDetailLineIds.Add(detailCurve.Id);
                            }

                            drawnLineCount++;
                        }
                        catch { }
                    }

                    trans.Commit();
                }

                // Bước 2a: Nhận diện cặp dấu X → tạo rectangles
                var cadExtractor = new CadOpeningExtractorService(uidoc);
                var xMarkers = cadExtractor.FindXMarkersWithEndpoints(allLines);

                // Tạo rectangles từ X markers
                var individualRects = new List<List<XYZ>>();
                foreach (var marker in xMarkers)
                {
                    var rect = cadExtractor.CreateRectanglePointsFromXMarker(marker);
                    if (rect != null && rect.Count >= 4)
                        individualRects.Add(rect);
                }

                // Bước 2.5: Merge rectangles kề nhau → polygons (L, U, T)
                var mergedPolygons = cadExtractor.MergeAdjacentRectangles(individualRects);

                // Hiển thị xác nhận
                string mergeInfo = individualRects.Count != mergedPolygons.Count
                    ? $"→ Merge thành {mergedPolygons.Count} đường bao (L/U/T)\n\n"
                    : "\n";

                // Debug: thống kê rejection
                string debugInfo = "";
                if (cadExtractor.DebugRejections.Count > 0)
                {
                    var rejectionSummary = cadExtractor.DebugRejections
                        .GroupBy(r => r.Split(':')[0])
                        .Select(g => $"  {g.Key}: {g.Count()}")
                        .Take(5);
                    debugInfo = $"\n\n[DEBUG] Lines input: {allLines.Count}" +
                                $"\n  Unique: {cadExtractor.DebugUniqueLineCount}" +
                                $"\n  Groups: {cadExtractor.DebugGroupCount}" +
                                $"\n  Rejections:\n{string.Join("\n", rejectionSummary)}";
                }

                var confirmResult = TaskDialog.Show("Shaft từ CAD",
                    $"Bước 1: Đã vẽ {drawnLineCount} nét từ layer \"{selectedLayer}\"\n\n" +
                    $"Bước 2: Nhận diện {xMarkers.Count} dấu X → {individualRects.Count} rectangles\n" +
                    mergeInfo +
                    debugInfo +
                    "\n\nTiến hành vẽ đường bao?",
                    TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No);

                if (confirmResult != TaskDialogResult.Yes)
                    return Result.Succeeded;

                // Bước 2b: Vẽ đường bao polygons
                int polyCount = 0;
                int errorCount = 0;

                using (Transaction trans = new Transaction(doc, "Bước 2: Vẽ đường bao từ dấu X"))
                {
                    trans.Start();

                    foreach (var polygon in mergedPolygons)
                    {
                        try
                        {
                            for (int i = 0; i < polygon.Count; i++)
                            {
                                int next = (i + 1) % polygon.Count;
                                XYZ p1 = new XYZ(polygon[i].X, polygon[i].Y, 0);
                                XYZ p2 = new XYZ(polygon[next].X, polygon[next].Y, 0);

                                if (!p1.IsAlmostEqualTo(p2, 0.001))
                                {
                                    Line detailLine = Line.CreateBound(p1, p2);
                                    var boundaryLine = doc.Create.NewDetailCurve(activeView, detailLine);
                                    if (boundaryLine != null)
                                        allDetailLineIds.Add(boundaryLine.Id);
                                }
                            }
                            polyCount++;
                        }
                        catch
                        {
                            errorCount++;
                        }
                    }

                    trans.Commit();
                }
                // Bước 3: Tạo Shaft Opening
                // Tự động lấy level từ mặt bằng chứa file CAD
                Level selectedLevel = null;
                if (activeView is ViewPlan viewPlan)
                    selectedLevel = doc.GetElement(viewPlan.GenLevel.Id) as Level;

                if (selectedLevel == null)
                {
                    TaskDialog.Show("Shaft từ CAD",
                        "Không thể xác định Level từ view hiện tại.\n" +
                        "Hãy mở mặt bằng (Floor Plan) chứa file CAD rồi chạy lại.");
                    return Result.Succeeded;
                }

                // Hỏi xác nhận tạo shaft
                var shaftConfirm = TaskDialog.Show("Shaft từ CAD",
                    $"Bước 1-2 hoàn thành:\n" +
                    $"  • {drawnLineCount} nét, {polyCount} đường bao, {xMarkers.Count} dấu X\n\n" +
                    $"Bước 3: Tạo {mergedPolygons.Count} Shaft Opening riêng lẻ?\n" +
                    $"  • Level: {selectedLevel.Name}\n" +
                    $"  • Offset: ±1000mm\n" +
                    $"  • Sau khi tạo xong sẽ tự động xóa detail lines",
                    TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No);

                if (shaftConfirm != TaskDialogResult.Yes)
                    return Result.Succeeded;

                // 1000mm = 3.28084 feet
                const double OFFSET_FEET = 3.28084;
                int shaftCount = 0;
                string shaftErrorMsg = "";
                var allCollectedErrors = new List<ShaftErrorInfo>();

                // Bước 2.5: Snap boundary edges vào Floor edges gần nhất (< 30mm)
                // 🔥 v1.6.1 TEST: TẮT SNAP để isolate root cause 78 PROFILE<3
                // mergedPolygons = SnapPolygonsToStructuralEdges(doc, mergedPolygons, activeView);

                try
                {
                    int successCount = 0;
                    int failCount = 0;
                    string stepErrors = "";
                    var createdShaftIds = new List<ElementId>(); // Track created shaft IDs
                    var createdShaftPolygons = new List<List<XYZ>>(); // Track polygons for green boundary drawing
                    var failedProfiles = new List<string>(); // Thu thập lỗi chi tiết

                    // ★ PERF: Tạo TẤT CẢ shafts trong 1 transaction duy nhất
                    // NewOpening() không dùng SketchEditScope → an toàn batch
                    using (Transaction trans = new Transaction(doc, "Tạo Shaft Openings"))
                    {
                        trans.Start();
                        var failOpts = trans.GetFailureHandlingOptions();
                        var shaftHandler = new ShaftFailureHandler();
                        failOpts.SetFailuresPreprocessor(shaftHandler);
                        trans.SetFailureHandlingOptions(failOpts);

                        foreach (var poly in mergedPolygons)
                        {
                            CurveArray profile = new CurveArray();
                            var buildLog = new System.Text.StringBuilder();
                            for (int i = 0; i < poly.Count; i++)
                            {
                                int next = (i + 1) % poly.Count;
                                XYZ p1 = new XYZ(poly[i].X, poly[i].Y, 0);
                                XYZ p2 = new XYZ(poly[next].X, poly[next].Y, 0);
                                bool almostEqual = p1.IsAlmostEqualTo(p2, 0.001);
                                double dist = p1.DistanceTo(p2);
                                if (!almostEqual)
                                {
                                    try
                                    {
                                        profile.Append(Line.CreateBound(p1, p2));
                                        buildLog.Append($"e{i}:OK({dist * 304.8:F1}mm) ");
                                    }
                                    catch (Exception lineEx)
                                    {
                                        buildLog.Append($"e{i}:THROW({dist * 304.8:F1}mm,{lineEx.Message.Substring(0, Math.Min(20, lineEx.Message.Length))}) ");
                                    }
                                }
                                else
                                {
                                    buildLog.Append($"e{i}:SKIP({dist * 304.8:F1}mm) ");
                                }
                            }

                            // Validate profile trước khi gọi API
                            if (profile.Size < 3)
                            {
                                failCount++;
                                double w = (poly.Max(p => p.X) - poly.Min(p => p.X)) * 304.8;
                                double h = (poly.Max(p => p.Y) - poly.Min(p => p.Y)) * 304.8;
                                failedProfiles.Add($"PROFILE<3: {profile.Size}cv, {w:F0}x{h:F0}mm, {poly.Count}pts, {buildLog.ToString().Trim()}");
                                continue;
                            }

                            try
                            {
                                Opening tempOpening = doc.Create.NewOpening(selectedLevel, selectedLevel, profile);
                                if (tempOpening != null)
                                {
                                    var baseOffsetParam = tempOpening.get_Parameter(BuiltInParameter.WALL_BASE_OFFSET);
                                    if (baseOffsetParam != null && !baseOffsetParam.IsReadOnly)
                                        baseOffsetParam.Set(-OFFSET_FEET);

                                    var topOffsetParam = tempOpening.get_Parameter(BuiltInParameter.WALL_TOP_OFFSET);
                                    if (topOffsetParam != null && !topOffsetParam.IsReadOnly)
                                        topOffsetParam.Set(OFFSET_FEET);

                                    successCount++;
                                    createdShaftIds.Add(tempOpening.Id);
                                    createdShaftPolygons.Add(poly);
                                }
                                else
                                {
                                    failCount++;
                                    failedProfiles.Add($"NULL_RETURN: {profile.Size} curves");
                                }
                            }
                            catch (Exception ex)
                            {
                                failCount++;
                                double w = (poly.Max(p => p.X) - poly.Min(p => p.X)) * 304.8;
                                double h = (poly.Max(p => p.Y) - poly.Min(p => p.Y)) * 304.8;
                                failedProfiles.Add($"EXCEPTION: {w:F0}x{h:F0}mm - {ex.Message.Split('\n')[0]}");
                            }
                        }

                        trans.Commit();
                        allCollectedErrors.AddRange(shaftHandler.CollectedErrors);
                    }

                    shaftCount = successCount;
                    shaftErrorMsg = $"Thành công: {successCount}/{mergedPolygons.Count}";
                    if (failCount > 0)
                    {
                        shaftErrorMsg += $" ({failCount} lỗi)";

                        // Phân tích lỗi theo loại
                        var errorBreakdown = failedProfiles
                            .GroupBy(e => e.Split(':')[0])
                            .Select(g => $"  {g.Key}: {g.Count()}")
                            .ToList();
                        shaftErrorMsg += "\n\n[Chi tiết lỗi]\n" + string.Join("\n", errorBreakdown);

                        // Top 5 lỗi cụ thể
                        if (failedProfiles.Count > 0)
                            shaftErrorMsg += "\n\nMẫu lỗi:\n" + string.Join("\n", failedProfiles.Take(5));
                    }

                    // ★ HIGHLIGHT: Vẽ đường bao XANH LÁ cho các shaft đã tạo thành công
                    if (createdShaftPolygons.Count > 0)
                    {
                        try
                        {
                            using (Transaction hlTrans = new Transaction(doc, "Vẽ đường bao xanh lá cho Shaft"))
                            {
                                hlTrans.Start();

                                // Tạo/tìm loại nét xanh lá đậm
                                GraphicsStyle greenStyle = null;
                                var lineCategories = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
                                foreach (Category subCat in lineCategories.SubCategories)
                                {
                                    if (subCat.Name == "RBC_ShaftHighlight")
                                    {
                                        greenStyle = subCat.GetGraphicsStyle(GraphicsStyleType.Projection);
                                        break;
                                    }
                                }

                                if (greenStyle == null)
                                {
                                    // Tạo subcategory mới cho đường highlight
                                    var newCat = doc.Settings.Categories.NewSubcategory(lineCategories, "RBC_ShaftHighlight");
                                    newCat.LineColor = new Autodesk.Revit.DB.Color(0, 200, 0);
                                    newCat.SetLineWeight(5, GraphicsStyleType.Projection);
                                    greenStyle = newCat.GetGraphicsStyle(GraphicsStyleType.Projection);
                                }

                                foreach (var poly in createdShaftPolygons)
                                {
                                    for (int i = 0; i < poly.Count; i++)
                                    {
                                        int next = (i + 1) % poly.Count;
                                        XYZ pt1 = new XYZ(poly[i].X, poly[i].Y, 0);
                                        XYZ pt2 = new XYZ(poly[next].X, poly[next].Y, 0);
                                        if (!pt1.IsAlmostEqualTo(pt2, 0.001))
                                        {
                                            try
                                            {
                                                var hlLine = doc.Create.NewDetailCurve(activeView, Line.CreateBound(pt1, pt2));
                                                if (hlLine != null && greenStyle != null)
                                                    hlLine.LineStyle = greenStyle;
                                            }
                                            catch { }
                                        }
                                    }
                                }

                                hlTrans.Commit();
                            }

                            // Select các shaft để user thấy
                            if (createdShaftIds.Count > 0)
                            {
                                uidoc.Selection.SetElementIds(createdShaftIds);
                                uidoc.ShowElements(createdShaftIds);
                            }
                        }
                        catch { }
                    }
                }
                catch (Exception ex)
                {
                    shaftErrorMsg = ex.Message;
                    System.Diagnostics.Debug.WriteLine($"Shaft error: {ex.Message}\n{ex.StackTrace}");
                }

                // Bước 4: Xóa tất cả detail lines (Step 1 + Step 2) — dọn dẹp sau khi tạo shaft
                int deletedDetailCount = 0;
                if (allDetailLineIds.Count > 0)
                {
                    using (Transaction cleanTrans = new Transaction(doc, "Xóa detail lines tạm"))
                    {
                        cleanTrans.Start();
                        foreach (var detailId in allDetailLineIds)
                        {
                            try
                            {
                                if (doc.GetElement(detailId) != null)
                                {
                                    doc.Delete(detailId);
                                    deletedDetailCount++;
                                }
                            }
                            catch { }
                        }
                        cleanTrans.Commit();
                    }
                }

                // Báo cáo kết quả
                TaskDialog.Show("Shaft từ CAD [v1.6.2-DEBUG]",
                    $"Hoàn thành!\n\n" +
                    $"Bước 1 - Vẽ nét: {drawnLineCount} lines\n" +
                    $"Bước 2 - Đường bao: {polyCount} polygons\n" +
                    $"Bước 3 - Shaft: {shaftCount} opening ({shaftErrorMsg})\n" +
                    $"Bước 4 - Xóa detail: {deletedDetailCount} lines\n\n" +
                    $"★ Các Shaft đã tạo được TÔ MÀU XANH LÁ trong view.\n" +
                    $"Kiểm tra vị trí nào chưa có Shaft và bổ sung thủ công.");

                // Bước 4: Hiển thị UI danh sách lỗi nếu có
                if (allCollectedErrors.Count > 0)
                {
                    // Đánh số thứ tự
                    for (int i = 0; i < allCollectedErrors.Count; i++)
                        allCollectedErrors[i].Index = i + 1;

                    Action<List<long>> zoomAction = (elementIds) =>
                    {
                        try
                        {
                            var ids = elementIds
                                .Select(id => new ElementId(id))
                                .Where(id => doc.GetElement(id) != null)
                                .ToList();
                            if (ids.Count > 0)
                            {
                                uidoc.Selection.SetElementIds(ids);
                                uidoc.ShowElements(ids);
                            }
                        }
                        catch { }
                    };

                    var errorView = new ShaftErrorView();
                    var errorVm = new ShaftErrorViewModel(
                        allCollectedErrors,
                        zoomAction,
                        () => errorView.Close());
                    errorView.DataContext = errorVm;
                    errorView.Show();
                }

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = $"Lỗi: {ex.Message}";
                TaskDialog.Show("Lỗi", message);
                return Result.Failed;
            }
        }

        #region Layer Detection (logic từ Cmd_MarkXPositions)

        private string GetLayerFromPick(Document doc, Reference pickedRef)
        {
            try
            {
                Element element = doc.GetElement(pickedRef.ElementId);
                if (!(element is ImportInstance importInstance)) return null;

                XYZ pickedPoint = pickedRef.GlobalPoint;
                if (pickedPoint == null) return null;

                Options opt = new Options { ComputeReferences = true };
                var geoElement = importInstance.get_Geometry(opt);
                if (geoElement == null) return null;

                double minDistance = double.MaxValue;
                string closestLayer = null;

                ProcessGeometryForLayer(doc, geoElement, importInstance.GetTransform(),
                    pickedPoint, ref minDistance, ref closestLayer);

                if (minDistance < 3.0 && !string.IsNullOrEmpty(closestLayer))
                    return closestLayer;
            }
            catch { }

            return null;
        }

        private void ProcessGeometryForLayer(Document doc, GeometryElement geoElement, Transform transform,
            XYZ pickedPoint, ref double minDistance, ref string closestLayer)
        {
            foreach (GeometryObject geoObj in geoElement)
            {
                if (geoObj is GeometryInstance geoInst)
                {
                    Transform nestedTransform = transform.Multiply(geoInst.Transform);
                    var symbolGeo = geoInst.GetSymbolGeometry();
                    if (symbolGeo != null)
                        ProcessGeometryForLayer(doc, symbolGeo, nestedTransform, pickedPoint, ref minDistance, ref closestLayer);
                }
                else
                {
                    string layerName = GetLayerNameFromGeo(doc, geoObj);
                    if (string.IsNullOrEmpty(layerName) || layerName.StartsWith("Defpoints")) continue;

                    double dist = GetDistanceToGeometry(geoObj, transform, pickedPoint);
                    if (dist < minDistance)
                    {
                        minDistance = dist;
                        closestLayer = layerName;
                    }
                }
            }
        }

        private double GetDistanceToGeometry(GeometryObject obj, Transform transform, XYZ point)
        {
            try
            {
                if (obj is Line line)
                {
                    XYZ start = transform.OfPoint(line.GetEndPoint(0));
                    XYZ end = transform.OfPoint(line.GetEndPoint(1));
                    return DistancePointToSegment(point, start, end);
                }
                else if (obj is PolyLine polyline)
                {
                    var coords = polyline.GetCoordinates();
                    double minDist = double.MaxValue;
                    for (int i = 0; i < coords.Count - 1; i++)
                    {
                        XYZ start = transform.OfPoint(coords[i]);
                        XYZ end = transform.OfPoint(coords[i + 1]);
                        double dist = DistancePointToSegment(point, start, end);
                        if (dist < minDist) minDist = dist;
                    }
                    return minDist;
                }
                else if (obj is Curve curve)
                {
                    XYZ start = transform.OfPoint(curve.GetEndPoint(0));
                    XYZ end = transform.OfPoint(curve.GetEndPoint(1));
                    return DistancePointToSegment(point, start, end);
                }
            }
            catch { }
            return double.MaxValue;
        }

        private double DistancePointToSegment(XYZ point, XYZ start, XYZ end)
        {
            XYZ v = end - start;
            XYZ w = point - start;
            double c1 = w.DotProduct(v);
            if (c1 <= 0) return point.DistanceTo(start);
            double c2 = v.DotProduct(v);
            if (c2 <= c1) return point.DistanceTo(end);
            double b = c1 / c2;
            XYZ pb = start + b * v;
            return point.DistanceTo(pb);
        }

        #endregion

        #region Extract from CAD (logic từ Cmd_MarkXPositions)

        private List<Line> ExtractLinesFromLayer(Document doc, ImportInstance instance, string targetLayer)
        {
            var lines = new List<Line>();
            Transform transform = instance.GetTransform();
            string targetLayerLower = targetLayer.ToLower();

            var optionsList = new List<Options>
            {
                new Options { ComputeReferences = false, IncludeNonVisibleObjects = false },
                new Options { ComputeReferences = false, IncludeNonVisibleObjects = true },
                new Options { ComputeReferences = true, IncludeNonVisibleObjects = true }
            };

            foreach (var opt in optionsList)
            {
                try
                {
                    GeometryElement geoElement = instance.get_Geometry(opt);
                    if (geoElement == null) continue;
                    ProcessGeometryForLines(doc, geoElement, transform, targetLayerLower, lines);
                    
                    // FIX: Break sau khi tìm được — tránh vẽ trùng từ nhiều Options
                    if (lines.Count > 0)
                        break;
                }
                catch { }
            }

            return lines;
        }

        private void ProcessGeometryForLines(Document doc, GeometryElement geoElement, Transform transform,
            string targetLayerLower, List<Line> lines)
        {
            foreach (GeometryObject geoObj in geoElement)
            {
                try
                {
                    if (geoObj is GeometryInstance geoInst)
                    {
                        // Dùng GetInstanceGeometry() — trả geometry đã transform sẵn về project coordinates
                        var instanceGeo = geoInst.GetInstanceGeometry();
                        if (instanceGeo != null)
                            ProcessGeometryForLines(doc, instanceGeo, Transform.Identity, targetLayerLower, lines);
                    }
                    else
                    {
                        string layerName = GetLayerNameFromGeo(doc, geoObj);
                        if (string.IsNullOrEmpty(layerName)) continue;

                        string layerLower = layerName.ToLower();
                        bool isMatch = layerLower.Equals(targetLayerLower) ||
                                       layerLower.Contains(targetLayerLower) ||
                                       targetLayerLower.Contains(layerLower);
                        if (!isMatch) continue;

                        if (geoObj is Line line)
                        {
                            XYZ start = transform.OfPoint(line.GetEndPoint(0));
                            XYZ end = transform.OfPoint(line.GetEndPoint(1));
                            if (!start.IsAlmostEqualTo(end, 0.001))
                                lines.Add(Line.CreateBound(start, end));
                        }
                        else if (geoObj is PolyLine polyline)
                        {
                            var coords = polyline.GetCoordinates();
                            for (int i = 0; i < coords.Count - 1; i++)
                            {
                                XYZ start = transform.OfPoint(coords[i]);
                                XYZ end = transform.OfPoint(coords[i + 1]);
                                if (!start.IsAlmostEqualTo(end, 0.001))
                                    lines.Add(Line.CreateBound(start, end));
                            }
                        }
                        else if (geoObj is Curve curve)
                        {
                            XYZ start = transform.OfPoint(curve.GetEndPoint(0));
                            XYZ end = transform.OfPoint(curve.GetEndPoint(1));
                            if (!start.IsAlmostEqualTo(end, 0.001))
                                lines.Add(Line.CreateBound(start, end));
                        }
                    }
                }
                catch { }
            }
        }

        #endregion

        #region Helpers

        private string GetLayerNameFromGeo(Document doc, GeometryObject geoObj)
        {
            try
            {
                if (geoObj.GraphicsStyleId != ElementId.InvalidElementId)
                {
                    GraphicsStyle style = doc.GetElement(geoObj.GraphicsStyleId) as GraphicsStyle;
                    return style?.GraphicsStyleCategory?.Name;
                }
            }
            catch { }
            return null;
        }

        private GraphicsStyle GetWideLineStyle(Document doc)
        {
            var categories = doc.Settings.Categories;
            Category linesCat = categories.get_Item(BuiltInCategory.OST_Lines);
            if (linesCat == null) return null;

            foreach (Category subCat in linesCat.SubCategories)
            {
                if (subCat.Name == "Wide Lines" || subCat.Name.Contains("Wide"))
                    return subCat.GetGraphicsStyle(GraphicsStyleType.Projection);
            }
            foreach (Category subCat in linesCat.SubCategories)
            {
                if (subCat.Name.Contains("Medium"))
                    return subCat.GetGraphicsStyle(GraphicsStyleType.Projection);
            }
            return linesCat.GetGraphicsStyle(GraphicsStyleType.Projection);
        }

        private List<string> GetAllLayers(Document doc, List<ImportInstance> cadLinks)
        {
            var layers = new HashSet<string>();
            foreach (var instance in cadLinks)
            {
                try
                {
                    Options opt = new Options();
                    var geoElement = instance.get_Geometry(opt);
                    if (geoElement == null) continue;
                    CollectLayersRecursive(doc, geoElement, layers);
                }
                catch { }
            }

            return layers
                .Where(l => !string.IsNullOrEmpty(l) && !l.StartsWith("Defpoints"))
                .OrderBy(l => l)
                .ToList();
        }

        private void CollectLayersRecursive(Document doc, GeometryElement geoElement, HashSet<string> layers)
        {
            foreach (GeometryObject geoObj in geoElement)
            {
                if (geoObj is GeometryInstance geoInst)
                {
                    var symbolGeo = geoInst.GetSymbolGeometry();
                    if (symbolGeo != null)
                        CollectLayersRecursive(doc, symbolGeo, layers);
                }
                else
                {
                    string layer = GetLayerNameFromGeo(doc, geoObj);
                    if (!string.IsNullOrEmpty(layer))
                        layers.Add(layer);
                }
            }
        }

        private string ShowLayerDialog(List<string> layers)
        {
            if (layers.Count == 0) return null;

            try
            {
                var dialog = new LayerSelectionWindow(layers.OrderBy(l => l).ToList(),
                    $"Không thể tự động xác định layer từ điểm pick");
                dialog.Title = "RBC Toolkit - Chọn Layer Dấu X";

                bool? result = dialog.ShowDialog();
                if (result == true && !string.IsNullOrEmpty(dialog.SelectedLayerResult))
                    return dialog.SelectedLayerResult;
            }
            catch (Exception)
            {
                // Fallback: TaskDialog khi WPF window lỗi (Add-In Manager runtime issue)
                var sorted = layers.OrderBy(l => l).Take(4).ToList();
                TaskDialog td = new TaskDialog("Chọn Layer");
                td.MainInstruction = "Chọn layer cần vẽ";
                td.MainContent = $"Tìm thấy {layers.Count} layers.";
                if (sorted.Count > 0) td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, sorted[0]);
                if (sorted.Count > 1) td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, sorted[1]);
                if (sorted.Count > 2) td.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, sorted[2]);
                if (sorted.Count > 3) td.AddCommandLink(TaskDialogCommandLinkId.CommandLink4, sorted[3]);
                td.CommonButtons = TaskDialogCommonButtons.Cancel;
                var r = td.Show();
                switch (r)
                {
                    case TaskDialogResult.CommandLink1: return sorted.ElementAtOrDefault(0);
                    case TaskDialogResult.CommandLink2: return sorted.ElementAtOrDefault(1);
                    case TaskDialogResult.CommandLink3: return sorted.ElementAtOrDefault(2);
                    case TaskDialogResult.CommandLink4: return sorted.ElementAtOrDefault(3);
                }
            }

            return null;
        }

        private Level ShowLevelSelectionDialog(List<Level> levels, Level defaultLevel)
        {
            if (levels.Count == 0) return null;

            // Ưu tiên hiển thị level mặc định đầu tiên
            var sortedLevels = new List<Level>(levels);
            if (defaultLevel != null && sortedLevels.Contains(defaultLevel))
            {
                sortedLevels.Remove(defaultLevel);
                sortedLevels.Insert(0, defaultLevel);
            }

            // Chỉ hiển thị max 4 levels (giới hạn TaskDialog)
            var displayLevels = sortedLevels.Take(4).ToList();

            TaskDialog dialog = new TaskDialog("Chọn Level cho Shaft");
            dialog.MainInstruction = "Chọn Level để tạo Shaft Opening";
            dialog.MainContent = "Shaft sẽ được tạo tại level đã chọn với offset ±1000mm";

            for (int i = 0; i < displayLevels.Count; i++)
            {
                var lv = displayLevels[i];
                string suffix = (lv == defaultLevel) ? " ← mặc định" : "";
                string text = $"{lv.Name} (Elev: {lv.ProjectElevation * 304.8:F0}mm){suffix}";

                switch (i)
                {
                    case 0: dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, text); break;
                    case 1: dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, text); break;
                    case 2: dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, text); break;
                    case 3: dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink4, text); break;
                }
            }

            dialog.CommonButtons = TaskDialogCommonButtons.Cancel;

            var result = dialog.Show();
            switch (result)
            {
                case TaskDialogResult.CommandLink1: return displayLevels.ElementAtOrDefault(0);
                case TaskDialogResult.CommandLink2: return displayLevels.ElementAtOrDefault(1);
                case TaskDialogResult.CommandLink3: return displayLevels.ElementAtOrDefault(2);
                case TaskDialogResult.CommandLink4: return displayLevels.ElementAtOrDefault(3);
                default: return null;
            }
        }

        /// <summary>
        /// Ray casting algorithm để kiểm tra điểm có nằm trong polygon
        /// </summary>
        private bool IsPointInPolygon(XYZ point, List<XYZ> polygon)
        {
            bool inside = false;
            int n = polygon.Count;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                double xi = polygon[i].X, yi = polygon[i].Y;
                double xj = polygon[j].X, yj = polygon[j].Y;

                if (((yi > point.Y) != (yj > point.Y)) &&
                    (point.X < (xj - xi) * (point.Y - yi) / (yj - yi) + xi))
                {
                    inside = !inside;
                }
            }
            return inside;
        }

        /// <summary>
        /// Snap polygon vertices vào edges của các đối tượng kết cấu (Sàn, Dầm, Cột, Vách)
        /// Tối ưu: Lọc giao cắt BBox cực nhanh trước khi lấy Geometry để hết lag
        /// </summary>
        private List<List<XYZ>> SnapPolygonsToStructuralEdges(
            Document doc, List<List<XYZ>> polygons, View activeView)
        {
            const double SNAP_TOLERANCE = 30.0 / 304.8; // 30mm
            var snappedPolygons = new List<List<XYZ>>(polygons.Count);

            try
            {
                var multiFilter = new ElementMulticategoryFilter(new[] {
                    BuiltInCategory.OST_Floors,
                    BuiltInCategory.OST_Walls,
                    BuiltInCategory.OST_StructuralColumns,
                    BuiltInCategory.OST_StructuralFraming
                });

                var activeElements = new FilteredElementCollector(doc, activeView.Id)
                    .WherePasses(multiFilter)
                    .WhereElementIsNotElementType()
                    .ToList();

                var elementBBoxes = new Dictionary<Element, BoundingBoxXYZ>();
                foreach (var e in activeElements)
                {
                    try {
                        var bb = e.get_BoundingBox(activeView);
                        if (bb != null) elementBBoxes[e] = bb;
                    } catch { }
                }

                var options = new Options
                {
                    ComputeReferences = false,
                    IncludeNonVisibleObjects = false,
                    View = activeView
                };

                foreach (var polygon in polygons)
                {
                    // Tính BBox cục bộ cho poly này
                    double minX = double.MaxValue, minY = double.MaxValue;
                    double maxX = double.MinValue, maxY = double.MinValue;
                    foreach (var pt in polygon)
                    {
                        if (pt.X < minX) minX = pt.X; if (pt.Y < minY) minY = pt.Y;
                        if (pt.X > maxX) maxX = pt.X; if (pt.Y > maxY) maxY = pt.Y;
                    }
                    minX -= SNAP_TOLERANCE; minY -= SNAP_TOLERANCE;
                    maxX += SNAP_TOLERANCE; maxY += SNAP_TOLERANCE;

                    var localEdges = new List<Tuple<XYZ, XYZ>>();

                    foreach (var kvp in elementBBoxes)
                    {
                        var bb = kvp.Value;
                        if (bb.Max.X < minX || bb.Min.X > maxX || bb.Max.Y < minY || bb.Min.Y > maxY)
                            continue; // Bỏ qua nếu hoàn toàn không chạm nhau (tiết kiệm get_Geometry)

                        try {
                            var geom = kvp.Key.get_Geometry(options);
                            if (geom != null) ExtractEdgesFromGeometry(geom, localEdges);
                        } catch { }
                    }

                    if (localEdges.Count == 0)
                    {
                        snappedPolygons.Add(new List<XYZ>(polygon));
                        continue;
                    }

                    var snappedPoly = new List<XYZ>();
                    foreach (var vertex in polygon)
                    {
                        XYZ snappedVertex = vertex;
                        double minDist = SNAP_TOLERANCE;

                        foreach (var edge in localEdges)
                        {
                            XYZ projected = ProjectPointOnLine(vertex, edge.Item1, edge.Item2);
                            if (projected == null) continue;

                            double dist = Math.Sqrt(Math.Pow(vertex.X - projected.X, 2) + Math.Pow(vertex.Y - projected.Y, 2));
                            if (dist < minDist)
                            {
                                minDist = dist;
                                snappedVertex = new XYZ(projected.X, projected.Y, vertex.Z);
                            }
                        }
                        snappedPoly.Add(snappedVertex);
                    }

                    // 🔥 KIỂM ĐỊNH HẬU SNAP BẰNG DIỆN TÍCH VÀ KHOẢNG CÁCH THỰC
                    bool snapValid = false;
                    if (snappedPoly.Count >= 3)
                    {
                        double origArea = GetPolygonArea2D(polygon);
                        double snappedArea = GetPolygonArea2D(snappedPoly);

                        // Lớp khiên 1 & 2: Diện tích > 0 (chống sập thành line)
                        // VÀ không sụt > 40% so với gốc (chống bị dầm nuốt)
                        if (snappedArea > 0.0001 && snappedArea > origArea * 0.6)
                        {
                            snapValid = true;
                            // Lớp khiên 3: Chống cạnh siêu ngắn (0.01 ft = 3mm >> Revit 0.8mm)
                            for (int si = 0; si < snappedPoly.Count; si++)
                            {
                                int sNext = (si + 1) % snappedPoly.Count;
                                if (snappedPoly[si].DistanceTo(snappedPoly[sNext]) < 0.01) // ~3mm
                                {
                                    snapValid = false;
                                    break;
                                }
                            }
                        }
                    }

                    // TỐI HẬU THƯ: Snap an toàn → nhận. Snap phá hỏng → trả về hình gốc.
                    snappedPolygons.Add(snapValid ? snappedPoly : new List<XYZ>(polygon));
                }
            }
            catch
            {
                return polygons;
            }

            return snappedPolygons;
        }

        /// <summary>
        /// Tính diện tích 2D của đa giác (Shoelace formula).
        /// Vũ khí tối thượng phát hiện hình bị bóp bẹp sau Snap.
        /// </summary>
        private double GetPolygonArea2D(List<XYZ> polygon)
        {
            if (polygon == null || polygon.Count < 3) return 0;
            double area = 0;
            int n = polygon.Count;
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                area += polygon[i].X * polygon[j].Y - polygon[j].X * polygon[i].Y;
            }
            return Math.Abs(area / 2.0);
        }

        private void ExtractEdgesFromGeometry(GeometryElement geomElem, List<Tuple<XYZ, XYZ>> edges)
        {
            foreach (var geomObj in geomElem)
            {
                if (geomObj is Solid solid && solid.Faces.Size > 0)
                {
                    foreach (Edge edge in solid.Edges)
                    {
                        var curve = edge.AsCurve();
                        if (curve is Line line)
                        {
                            var p1 = line.GetEndPoint(0);
                            var p2 = line.GetEndPoint(1);
                            // Chỉ lấy các cạnh nằm ngang
                            if (Math.Abs(p1.Z - p2.Z) < 1e-4)
                            {
                                edges.Add(Tuple.Create(new XYZ(p1.X, p1.Y, 0), new XYZ(p2.X, p2.Y, 0)));
                            }
                        }
                    }
                }
                else if (geomObj is GeometryInstance geomInst)
                {
                    var instGeom = geomInst.GetInstanceGeometry();
                    if (instGeom != null)
                        ExtractEdgesFromGeometry(instGeom, edges);
                }
            }
        }
        /// <summary>
        /// Project điểm lên đoạn thẳng AB (2D, giữ Z)
        /// Trả về null nếu projection nằm ngoài đoạn AB
        /// </summary>
        private XYZ ProjectPointOnLine(XYZ point, XYZ a, XYZ b)
        {
            // Tính vector AB (2D)
            double abX = b.X - a.X;
            double abY = b.Y - a.Y;
            double abLenSq = abX * abX + abY * abY;

            if (abLenSq < 1e-10) return null;

            // Tính t parameter
            double apX = point.X - a.X;
            double apY = point.Y - a.Y;
            double t = (apX * abX + apY * abY) / abLenSq;

            // Mở rộng 1% để cover trường hợp vertex nằm gần đầu/cuối edge
            if (t < -0.01 || t > 1.01) return null;

            // Clamp t vào [0, 1]
            t = Math.Max(0, Math.Min(1, t));

            return new XYZ(a.X + t * abX, a.Y + t * abY, point.Z);
        }

        #endregion
    }

    /// <summary>
    /// Selection filter cho CAD elements
    /// </summary>
    public class CadLineFilter : ISelectionFilter
    {
        private readonly Document _doc;

        public CadLineFilter(Document doc)
        {
            _doc = doc;
        }

        public bool AllowElement(Element elem)
        {
            return elem is ImportInstance;
        }

        public bool AllowReference(Reference reference, XYZ position)
        {
            Element elem = _doc.GetElement(reference.ElementId);
            return elem is ImportInstance;
        }
    }

    /// <summary>
    /// Callback cho SketchEditScope.Commit
    /// Hủy ngay nếu có Error để tránh crash, đồng thời thu thập thông tin lỗi
    /// </summary>
    public class SketchEditCallback : IFailuresPreprocessor
    {
        public List<ShaftErrorInfo> CollectedErrors { get; } = new List<ShaftErrorInfo>();

        public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
        {
            var failures = failuresAccessor.GetFailureMessages();
            if (failures.Count == 0) return FailureProcessingResult.Continue;

            foreach (var failure in failures)
            {
                if (failure.GetSeverity() == FailureSeverity.Error)
                {
                    var errorInfo = new ShaftErrorInfo
                    {
                        ErrorMessage = failure.GetDescriptionText(),
                        FailingElementIds = failure.GetFailingElementIds()
                            .Select(id => (long)id.IntegerValue).ToList(),
                        ElementInfo = string.Join(", ", failure.GetFailingElementIds()
                            .Select(id => $"id {id.IntegerValue}"))
                    };
                    CollectedErrors.Add(errorInfo);
                    return FailureProcessingResult.ProceedWithRollBack;
                }
                
                if (failure.GetSeverity() == FailureSeverity.Warning)
                {
                    failuresAccessor.DeleteWarning(failure);
                }
            }

            return FailureProcessingResult.ProceedWithCommit;
        }
    }

    /// <summary>
    /// Failure handler cho shaft creation - bypass "Can't make cut-out" warnings
    /// Hủy ngay lập tức nếu lỗi Error thực tế xảy ra, thu thập thông tin lỗi
    /// </summary>
    public class ShaftFailureHandler : IFailuresPreprocessor
    {
        public List<ShaftErrorInfo> CollectedErrors { get; } = new List<ShaftErrorInfo>();

        public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
        {
            var failures = failuresAccessor.GetFailureMessages();
            if (failures.Count == 0) return FailureProcessingResult.Continue;

            foreach (var failure in failures)
            {
                if (failure.GetSeverity() == FailureSeverity.Error)
                {
                    var errorInfo = new ShaftErrorInfo
                    {
                        ErrorMessage = failure.GetDescriptionText(),
                        FailingElementIds = failure.GetFailingElementIds()
                            .Select(id => (long)id.IntegerValue).ToList(),
                        ElementInfo = string.Join(", ", failure.GetFailingElementIds()
                            .Select(id => $"id {id.IntegerValue}"))
                    };
                    CollectedErrors.Add(errorInfo);
                    return FailureProcessingResult.ProceedWithRollBack;
                }

                if (failure.GetSeverity() == FailureSeverity.Warning)
                {
                    failuresAccessor.DeleteWarning(failure);
                }
            }

            return FailureProcessingResult.ProceedWithCommit;
        }
    }
}
