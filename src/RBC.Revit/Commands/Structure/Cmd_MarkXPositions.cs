using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace RBC.Revit.Commands.Structure
{
    /// <summary>
    /// Command đồ lại TẤT CẢ các nét từ layer CAD link
    /// Vẽ Detail Lines theo đúng kích thước và vị trí gốc
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class Cmd_MarkXPositions : IExternalCommand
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
                // Bước 1: Tìm tất cả CAD links
                var cadLinks = new FilteredElementCollector(doc)
                    .OfClass(typeof(ImportInstance))
                    .Cast<ImportInstance>()
                    .Where(i => i.IsLinked)
                    .ToList();

                if (cadLinks.Count == 0)
                {
                    TaskDialog.Show("Lỗi", "Không tìm thấy file CAD link nào trong dự án.");
                    return Result.Cancelled;
                }

                // Bước 2: Yêu cầu user pick vào nét trong layer cần đồ
                TaskDialog.Show("Hướng dẫn", 
                    "Pick vào một nét trong layer bạn muốn đồ lại.\n\n" +
                    "Tool sẽ tìm TẤT CẢ các nét cùng layer và vẽ Detail Lines\n" +
                    "theo đúng kích thước và vị trí gốc.");

                string selectedLayer = null;

                try
                {
                    Reference pickedRef = uidoc.Selection.PickObject(
                        ObjectType.PointOnElement,
                        new CadFilter(doc),
                        "Pick vào một nét trong CAD");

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
                    TaskDialog.Show("Lỗi", "Không thể xác định layer.");
                    return Result.Cancelled;
                }

                // Bước 3: Trích xuất TẤT CẢ lines từ layer - TỪ TẤT CẢ CAD LINKS
                var allLines = new List<Line>();
                var allArcs = new List<Arc>();

                foreach (var cadLink in cadLinks)
                {
                    var (lines, arcs) = ExtractAllCurvesFromLayer(doc, cadLink, selectedLayer);
                    allLines.AddRange(lines);
                    allArcs.AddRange(arcs);
                }

                int totalCurves = allLines.Count + allArcs.Count;

                if (totalCurves == 0)
                {
                    TaskDialog.Show("Kết quả", 
                        $"Không tìm thấy đường nào trong layer \"{selectedLayer}\".\n\n" +
                        "Layer matching có thể không chính xác.\n" +
                        "Thử pick lại vào đường khác.");
                    return Result.Cancelled;
                }

                // Hiển thị xác nhận - VẼ TẤT CẢ, KHÔNG LOẠI BỎ GÌ
                var confirmResult = TaskDialog.Show("Xác nhận",
                    $"Layer: \"{selectedLayer}\"\n\n" +
                    $"Tìm thấy: {allLines.Count} lines, {allArcs.Count} arcs\n" +
                    $"Sẽ vẽ TẤT CẢ (không loại bỏ duplicates)\n\n" +
                    "Tiến hành vẽ Detail Lines?",
                    TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No);

                if (confirmResult != TaskDialogResult.Yes)
                    return Result.Cancelled;

                // Bước 4: Vẽ Detail Lines - VẼ TẤT CẢ
                int lineCount = 0;
                int arcCount = 0;
                int errorCount = 0;
                int tooShortCount = 0;
                var errorMessages = new List<string>();

                using (Transaction trans = new Transaction(doc, $"Đồ layer {selectedLayer} từ CAD"))
                {
                    trans.Start();

                    // Lấy Wide Lines style
                    GraphicsStyle lineStyle = GetWideLineStyle(doc);

                    // Vẽ TẤT CẢ Lines (không dùng uniqueLines)
                    foreach (var line in allLines)
                    {
                        try
                        {
                            // DetailCurves trong Revit là 2D - Z không quan trọng
                            // Chỉ cần X, Y coordinates đúng
                            XYZ start = new XYZ(line.GetEndPoint(0).X, line.GetEndPoint(0).Y, 0);
                            XYZ end = new XYZ(line.GetEndPoint(1).X, line.GetEndPoint(1).Y, 0);
                            
                            double length = start.DistanceTo(end);
                            if (length < 0.001) // ~0.3mm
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
                                lineCount++;
                            }
                            else
                            {
                                errorCount++;
                                if (errorMessages.Count < 5)
                                    errorMessages.Add($"Line returned null at ({start.X:F2}, {start.Y:F2})");
                            }
                        }
                        catch (Exception ex)
                        { 
                            errorCount++;
                            if (errorMessages.Count < 10)
                            {
                                XYZ s = line.GetEndPoint(0);
                                XYZ e = line.GetEndPoint(1);
                                errorMessages.Add($"Line ({s.X:F2},{s.Y:F2}) to ({e.X:F2},{e.Y:F2}): {ex.Message}");
                            }
                        }
                    }

                    // Vẽ TẤT CẢ Arcs - cách đơn giản với Z=0
                    foreach (var arc in allArcs)
                    {
                        try
                        {
                            // DetailCurves là 2D - Z không quan trọng
                            XYZ start = new XYZ(arc.GetEndPoint(0).X, arc.GetEndPoint(0).Y, 0);
                            XYZ end = new XYZ(arc.GetEndPoint(1).X, arc.GetEndPoint(1).Y, 0);
                            XYZ mid = new XYZ(arc.Evaluate(0.5, true).X, arc.Evaluate(0.5, true).Y, 0);
                            
                            if (start.DistanceTo(end) < 0.001)
                                continue;
                            
                            Arc flatArc = Arc.Create(start, end, mid);
                            DetailCurve detailCurve = doc.Create.NewDetailCurve(activeView, flatArc);
                            
                            if (detailCurve != null)
                            {
                                if (lineStyle != null)
                                    detailCurve.LineStyle = lineStyle;
                                arcCount++;
                            }
                        }
                        catch (Exception ex)
                        { 
                            errorCount++;
                            if (errorMessages.Count < 5)
                                errorMessages.Add($"Arc: {ex.Message}");
                        }
                    }

                    trans.Commit();
                }

                // Báo cáo kết quả
                string resultMessage = $"Đã đồ layer \"{selectedLayer}\" từ CAD!\n\n" +
                    $"✓ Lines: {lineCount}\n" +
                    $"✓ Arcs: {arcCount}\n" +
                    $"↔ Quá ngắn (bỏ qua): {tooShortCount}\n" +
                    $"✗ Lỗi: {errorCount}";
                
                if (errorMessages.Count > 0)
                {
                    resultMessage += "\n\nChi tiết lỗi:\n" + string.Join("\n", errorMessages);
                }

                TaskDialog.Show("Hoàn thành", resultMessage);

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = $"Lỗi: {ex.Message}";
                TaskDialog.Show("Lỗi", message);
                return Result.Failed;
            }
        }

        #region Deduplication

        /// <summary>
        /// Loại bỏ các lines trùng lặp (cùng start/end point)
        /// </summary>
        private List<Line> DeduplicateLines(List<Line> lines)
        {
            var unique = new List<Line>();
            double tolerance = 0.01; // ~3mm

            foreach (var line in lines)
            {
                XYZ start = line.GetEndPoint(0);
                XYZ end = line.GetEndPoint(1);

                bool isDuplicate = unique.Any(existing =>
                {
                    XYZ existStart = existing.GetEndPoint(0);
                    XYZ existEnd = existing.GetEndPoint(1);

                    // Check if same line (same or reversed direction)
                    return (start.IsAlmostEqualTo(existStart, tolerance) && end.IsAlmostEqualTo(existEnd, tolerance)) ||
                           (start.IsAlmostEqualTo(existEnd, tolerance) && end.IsAlmostEqualTo(existStart, tolerance));
                });

                if (!isDuplicate)
                    unique.Add(line);
            }

            return unique;
        }

        /// <summary>
        /// Loại bỏ các arcs trùng lặp
        /// </summary>
        private List<Arc> DeduplicateArcs(List<Arc> arcs)
        {
            var unique = new List<Arc>();
            double tolerance = 0.01; // ~3mm

            foreach (var arc in arcs)
            {
                XYZ start = arc.GetEndPoint(0);
                XYZ end = arc.GetEndPoint(1);
                XYZ mid = arc.Evaluate(0.5, true);

                bool isDuplicate = unique.Any(existing =>
                {
                    XYZ existStart = existing.GetEndPoint(0);
                    XYZ existEnd = existing.GetEndPoint(1);
                    XYZ existMid = existing.Evaluate(0.5, true);

                    return start.IsAlmostEqualTo(existStart, tolerance) &&
                           end.IsAlmostEqualTo(existEnd, tolerance) &&
                           mid.IsAlmostEqualTo(existMid, tolerance);
                });

                if (!isDuplicate)
                    unique.Add(arc);
            }

            return unique;
        }

        #endregion

        #region Extract Curves from CAD

        /// <summary>
        /// Trích xuất tất cả Lines và Arcs từ layer trong CAD
        /// </summary>
        private (List<Line>, List<Arc>) ExtractAllCurvesFromLayer(Document doc, ImportInstance instance, string targetLayer)
        {
            var lines = new List<Line>();
            var arcs = new List<Arc>();
            
            Transform transform = instance.GetTransform();
            string targetLayerLower = targetLayer.ToLower();

            // Thử nhiều Options để lấy đủ geometry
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

                    ProcessGeometryForCurves(doc, geoElement, transform, targetLayerLower, lines, arcs);
                    
                    // KHÔNG break sớm - tiếp tục thu thập từ tất cả options
                }
                catch { }
            }

            return (lines, arcs);
        }

        /// <summary>
        /// Đệ quy xử lý geometry để lấy curves
        /// </summary>
        private void ProcessGeometryForCurves(Document doc, GeometryElement geoElement, Transform transform,
            string targetLayerLower, List<Line> lines, List<Arc> arcs)
        {
            foreach (GeometryObject geoObj in geoElement)
            {
                try
                {
                    if (geoObj is GeometryInstance geoInst)
                    {
                        // Đệ quy vào GeometryInstance - lấy TỪ CẢ HAI để đảm bảo không thiếu
                        Transform nestedTransform = transform.Multiply(geoInst.Transform);
                        
                        // Lấy từ SymbolGeometry với transform
                        var symbolGeo = geoInst.GetSymbolGeometry();
                        if (symbolGeo != null)
                            ProcessGeometryForCurves(doc, symbolGeo, nestedTransform, targetLayerLower, lines, arcs);
                        
                        // CŨNG lấy từ InstanceGeometry (đã có transform built-in)
                        var instanceGeo = geoInst.GetInstanceGeometry();
                        if (instanceGeo != null)
                            ProcessGeometryForCurves(doc, instanceGeo, Transform.Identity, targetLayerLower, lines, arcs);
                    }
                    else
                    {
                        // Kiểm tra layer
                        string layerName = GetLayerName(doc, geoObj);
                        if (string.IsNullOrEmpty(layerName)) continue;

                        string layerLower = layerName.ToLower();
                        
                        // Match layer - linh hoạt
                        bool isMatch = layerLower.Equals(targetLayerLower) ||
                                       layerLower.Contains(targetLayerLower) ||
                                       targetLayerLower.Contains(layerLower);
                        
                        if (!isMatch) continue;

                        // Xử lý từng loại geometry
                        if (geoObj is Line line)
                        {
                            AddTransformedLine(line, transform, lines);
                        }
                        else if (geoObj is Arc arc)
                        {
                            AddTransformedArc(arc, transform, arcs);
                        }
                        else if (geoObj is PolyLine polyline)
                        {
                            // Chuyển PolyLine thành nhiều Lines
                            var coords = polyline.GetCoordinates();
                            for (int i = 0; i < coords.Count - 1; i++)
                            {
                                XYZ start = transform.OfPoint(coords[i]);
                                XYZ end = transform.OfPoint(coords[i + 1]);
                                
                                if (!start.IsAlmostEqualTo(end, 0.001))
                                {
                                    lines.Add(Line.CreateBound(start, end));
                                }
                            }
                        }
                        else if (geoObj is Curve curve)
                        {
                            // Các curve khác - convert to line from endpoints
                            XYZ start = transform.OfPoint(curve.GetEndPoint(0));
                            XYZ end = transform.OfPoint(curve.GetEndPoint(1));
                            
                            if (!start.IsAlmostEqualTo(end, 0.001))
                            {
                                lines.Add(Line.CreateBound(start, end));
                            }
                        }
                    }
                }
                catch { }
            }
        }

        private void AddTransformedLine(Line line, Transform transform, List<Line> lines)
        {
            try
            {
                XYZ start = transform.OfPoint(line.GetEndPoint(0));
                XYZ end = transform.OfPoint(line.GetEndPoint(1));
                
                if (!start.IsAlmostEqualTo(end, 0.001))
                {
                    lines.Add(Line.CreateBound(start, end));
                }
            }
            catch { }
        }

        private void AddTransformedArc(Arc arc, Transform transform, List<Arc> arcs)
        {
            try
            {
                XYZ start = transform.OfPoint(arc.GetEndPoint(0));
                XYZ end = transform.OfPoint(arc.GetEndPoint(1));
                XYZ mid = transform.OfPoint(arc.Evaluate(0.5, true));
                
                if (!start.IsAlmostEqualTo(end, 0.001))
                {
                    arcs.Add(Arc.Create(start, end, mid));
                }
            }
            catch { }
        }

        #endregion

        #region Layer Detection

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

                ProcessGeometryForLayer(doc, geoElement, importInstance.GetTransform(), pickedPoint, ref minDistance, ref closestLayer);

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
                    string layerName = GetLayerName(doc, geoObj);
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
            if (obj is Line line)
            {
                XYZ start = transform.OfPoint(line.GetEndPoint(0));
                XYZ end = transform.OfPoint(line.GetEndPoint(1));
                return DistancePointToSegment(point, start, end);
            }
            else if (obj is Arc arc)
            {
                XYZ start = transform.OfPoint(arc.GetEndPoint(0));
                XYZ end = transform.OfPoint(arc.GetEndPoint(1));
                XYZ mid = transform.OfPoint(arc.Evaluate(0.5, true));
                double d1 = point.DistanceTo(start);
                double d2 = point.DistanceTo(end);
                double d3 = point.DistanceTo(mid);
                return Math.Min(Math.Min(d1, d2), d3);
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

        private string GetLayerName(Document doc, GeometryObject geoObj)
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

        #endregion

        #region Line Style

        private GraphicsStyle GetWideLineStyle(Document doc)
        {
            var categories = doc.Settings.Categories;
            Category linesCat = categories.get_Item(BuiltInCategory.OST_Lines);
            
            if (linesCat == null) return null;

            // Ưu tiên Wide Lines
            foreach (Category subCat in linesCat.SubCategories)
            {
                if (subCat.Name == "Wide Lines" || subCat.Name.Contains("Wide"))
                {
                    return subCat.GetGraphicsStyle(GraphicsStyleType.Projection);
                }
            }

            // Fallback Medium Lines
            foreach (Category subCat in linesCat.SubCategories)
            {
                if (subCat.Name.Contains("Medium"))
                {
                    return subCat.GetGraphicsStyle(GraphicsStyleType.Projection);
                }
            }

            return linesCat.GetGraphicsStyle(GraphicsStyleType.Projection);
        }

        #endregion

        #region Helpers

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
                    string layer = GetLayerName(doc, geoObj);
                    if (!string.IsNullOrEmpty(layer)) 
                        layers.Add(layer);
                }
            }
        }

        private string ShowLayerDialog(List<string> layers)
        {
            if (layers.Count == 0) return null;

            // Hiển thị tối đa 4 layer
            var candidateLayers = layers.Take(4).ToList();

            TaskDialog dialog = new TaskDialog("Chọn Layer");
            dialog.MainInstruction = "Chọn layer cần đồ lại";
            dialog.MainContent = $"Tìm thấy {layers.Count} layers trong CAD.";
            
            if (candidateLayers.Count > 0)
                dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, candidateLayers[0]);
            if (candidateLayers.Count > 1)
                dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, candidateLayers[1]);
            if (candidateLayers.Count > 2)
                dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, candidateLayers[2]);
            if (candidateLayers.Count > 3)
                dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink4, candidateLayers[3]);

            dialog.CommonButtons = TaskDialogCommonButtons.Cancel;
            dialog.FooterText = "Tất cả layers: " + string.Join(", ", layers.Take(15));

            var result = dialog.Show();

            switch (result)
            {
                case TaskDialogResult.CommandLink1: return candidateLayers.ElementAtOrDefault(0);
                case TaskDialogResult.CommandLink2: return candidateLayers.ElementAtOrDefault(1);
                case TaskDialogResult.CommandLink3: return candidateLayers.ElementAtOrDefault(2);
                case TaskDialogResult.CommandLink4: return candidateLayers.ElementAtOrDefault(3);
                default: return null;
            }
        }

        #endregion
    }

    /// <summary>
    /// Filter cho CAD elements
    /// </summary>
    public class CadFilter : ISelectionFilter
    {
        private readonly Document _doc;

        public CadFilter(Document doc)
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
}
