using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace RBC.Revit.Commands.Structure
{
    /// <summary>
    /// Debug tool chi tiết - Pick vào line CAD cụ thể để xem thông tin đầy đủ
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class Cmd_DebugPickedLine : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;
            View activeView = doc.ActiveView;

            try
            {
                TaskDialog.Show("Debug Picked Line", 
                    "Pick CHÍNH XÁC vào line CAD bị thiếu.\n\n" +
                    "Tool sẽ thu thập TẤT CẢ thông tin có thể về line đó.");

                Reference pickedRef = null;
                try
                {
                    pickedRef = uidoc.Selection.PickObject(
                        ObjectType.PointOnElement,
                        new CadOnlyFilter(doc),
                        "Pick vào line CAD bị thiếu");
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    return Result.Cancelled;
                }

                if (pickedRef == null) return Result.Cancelled;

                // Thu thập thông tin
                var info = new StringBuilder();
                info.AppendLine("═══════════════════════════════════════════════");
                info.AppendLine("       DEBUG PICKED CAD LINE - CHI TIẾT");
                info.AppendLine("═══════════════════════════════════════════════\n");

                // 1. Thông tin cơ bản
                Element element = doc.GetElement(pickedRef.ElementId);
                XYZ pickedPoint = pickedRef.GlobalPoint;

                info.AppendLine("【1. THÔNG TIN CƠ BẢN】");
                info.AppendLine($"  Element Type: {element?.GetType().Name ?? "null"}");
                info.AppendLine($"  Element ID: {pickedRef.ElementId}");
                info.AppendLine($"  Is ImportInstance: {element is ImportInstance}");
                
                if (pickedPoint != null)
                {
                    info.AppendLine($"  Picked Point (feet): ({pickedPoint.X:F4}, {pickedPoint.Y:F4}, {pickedPoint.Z:F4})");
                    info.AppendLine($"  Picked Point (mm): ({pickedPoint.X * 304.8:F1}, {pickedPoint.Y * 304.8:F1}, {pickedPoint.Z * 304.8:F1})");
                }

                if (!(element is ImportInstance importInstance))
                {
                    TaskDialog.Show("Debug", info.ToString() + "\n\nKhông phải CAD link!");
                    return Result.Failed;
                }

                // 2. Thông tin CAD Link
                info.AppendLine("\n【2. THÔNG TIN CAD LINK】");
                info.AppendLine($"  Name: {importInstance.Name}");
                info.AppendLine($"  Category: {importInstance.Category?.Name ?? "null"}");
                info.AppendLine($"  IsLinked: {importInstance.IsLinked}");
                
                Transform transform = importInstance.GetTransform();
                info.AppendLine($"  Transform Origin: ({transform.Origin.X:F4}, {transform.Origin.Y:F4}, {transform.Origin.Z:F4})");
                info.AppendLine($"  Transform Scale: {transform.Scale}");
                info.AppendLine($"  Transform IsIdentity: {transform.IsIdentity}");

                // 3. Thông tin View
                info.AppendLine("\n【3. THÔNG TIN VIEW】");
                info.AppendLine($"  View Name: {activeView.Name}");
                info.AppendLine($"  View Type: {activeView.ViewType}");
                
                if (activeView is ViewPlan viewPlan)
                {
                    info.AppendLine($"  GenLevel: {viewPlan.GenLevel?.Name ?? "null"}");
                    info.AppendLine($"  GenLevel Elevation: {viewPlan.GenLevel?.Elevation ?? 0} feet = {(viewPlan.GenLevel?.Elevation ?? 0) * 304.8:F1} mm");
                }

                // 4. Tìm geometry GẦN NHẤT với điểm pick
                info.AppendLine("\n【4. TÌM GEOMETRY GẦN NHẤT】");
                
                var nearestGeometry = FindNearestGeometry(doc, importInstance, pickedPoint, 1.0); // 1 foot = ~30cm
                
                if (nearestGeometry.Count == 0)
                {
                    info.AppendLine("  ⚠️ KHÔNG TÌM THẤY geometry nào trong bán kính 30cm!");
                    info.AppendLine("  Có thể geometry không được extract đúng cách.");
                }
                else
                {
                    info.AppendLine($"  Tìm thấy {nearestGeometry.Count} geometry trong bán kính 30cm:");
                    
                    foreach (var geo in nearestGeometry.Take(5))
                    {
                        info.AppendLine($"\n  ● Geometry #{nearestGeometry.IndexOf(geo) + 1}:");
                        info.AppendLine($"    Type: {geo.GeometryType}");
                        info.AppendLine($"    Layer: \"{geo.LayerName}\"");
                        info.AppendLine($"    GraphicsStyleId: {geo.GraphicsStyleId}");
                        info.AppendLine($"    Distance: {geo.Distance * 304.8:F1} mm");
                        info.AppendLine($"    Source: {geo.Source}");
                        
                        if (geo.StartPoint != null && geo.EndPoint != null)
                        {
                            info.AppendLine($"    Start (feet): ({geo.StartPoint.X:F4}, {geo.StartPoint.Y:F4}, {geo.StartPoint.Z:F4})");
                            info.AppendLine($"    End (feet): ({geo.EndPoint.X:F4}, {geo.EndPoint.Y:F4}, {geo.EndPoint.Z:F4})");
                            info.AppendLine($"    Length: {geo.Length * 304.8:F1} mm");
                            info.AppendLine($"    Z coordinate: {geo.StartPoint.Z:F4} feet = {geo.StartPoint.Z * 304.8:F1} mm");
                        }
                        
                        if (!string.IsNullOrEmpty(geo.Extra))
                            info.AppendLine($"    Extra: {geo.Extra}");
                    }
                }

                // 5. Thử vẽ line gần nhất
                if (nearestGeometry.Count > 0)
                {
                    var nearest = nearestGeometry.First();
                    info.AppendLine("\n【5. THỬ VẼ LINE GẦN NHẤT】");
                    
                    if (nearest.OriginalLine != null)
                    {
                        using (Transaction trans = new Transaction(doc, "Debug - Thử vẽ line"))
                        {
                            trans.Start();
                            
                            // Thử 3 phương pháp
                            info.AppendLine(TryDrawLine(doc, activeView, nearest.OriginalLine, "PHƯƠNG PHÁP 1: Line gốc"));
                            
                            // Project to view elevation
                            if (activeView is ViewPlan vp && vp.GenLevel != null)
                            {
                                double viewZ = vp.GenLevel.Elevation;
                                XYZ s = new XYZ(nearest.StartPoint.X, nearest.StartPoint.Y, viewZ);
                                XYZ e = new XYZ(nearest.EndPoint.X, nearest.EndPoint.Y, viewZ);
                                if (s.DistanceTo(e) > 0.001)
                                {
                                    Line projectedLine = Line.CreateBound(s, e);
                                    info.AppendLine(TryDrawLine(doc, activeView, projectedLine, $"PHƯƠNG PHÁP 2: Project to Z={viewZ:F2}"));
                                }
                            }
                            
                            // Flatten to Z=0
                            {
                                XYZ s = new XYZ(nearest.StartPoint.X, nearest.StartPoint.Y, 0);
                                XYZ e = new XYZ(nearest.EndPoint.X, nearest.EndPoint.Y, 0);
                                if (s.DistanceTo(e) > 0.001)
                                {
                                    Line flatLine = Line.CreateBound(s, e);
                                    info.AppendLine(TryDrawLine(doc, activeView, flatLine, "PHƯƠNG PHÁP 3: Flatten Z=0"));
                                }
                            }
                            
                            trans.Commit();
                        }
                    }
                    else
                    {
                        info.AppendLine("  ⚠️ Geometry gần nhất không phải Line!");
                    }
                }

                // 6. Liệt kê tất cả layers trong CAD
                info.AppendLine("\n【6. TẤT CẢ LAYERS TRONG CAD】");
                var allLayers = GetAllLayers(doc, importInstance);
                info.AppendLine($"  Tổng: {allLayers.Count} layers");
                foreach (var layer in allLayers.Take(20))
                {
                    info.AppendLine($"  • {layer}");
                }
                if (allLayers.Count > 20)
                    info.AppendLine($"  ... và {allLayers.Count - 20} layers khác");

                // Hiển thị kết quả
                TaskDialog td = new TaskDialog("Debug Picked Line - Kết Quả");
                td.MainInstruction = "Thông tin chi tiết về line CAD";
                td.MainContent = info.ToString();
                td.Show();

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show("Lỗi", $"{ex.Message}\n\n{ex.StackTrace}");
                return Result.Failed;
            }
        }

        private string TryDrawLine(Document doc, View view, Line line, string methodName)
        {
            try
            {
                DetailCurve curve = doc.Create.NewDetailCurve(view, line);
                if (curve != null)
                    return $"  ✓ {methodName}: THÀNH CÔNG (ElementId: {curve.Id})";
                else
                    return $"  ✗ {methodName}: Trả về null";
            }
            catch (Exception ex)
            {
                return $"  ✗ {methodName}: THẤT BẠI - {ex.Message}";
            }
        }

        private List<GeometryInfo> FindNearestGeometry(Document doc, ImportInstance instance, XYZ pickedPoint, double searchRadius)
        {
            var results = new List<GeometryInfo>();
            Transform transform = instance.GetTransform();

            var optionsList = new List<Options>
            {
                new Options { ComputeReferences = false, IncludeNonVisibleObjects = false },
                new Options { ComputeReferences = false, IncludeNonVisibleObjects = true },
                new Options { ComputeReferences = true, IncludeNonVisibleObjects = true }
            };

            int optionIndex = 0;
            foreach (var opt in optionsList)
            {
                optionIndex++;
                try
                {
                    GeometryElement geoElement = instance.get_Geometry(opt);
                    if (geoElement == null) continue;

                    ProcessGeometry(doc, geoElement, transform, pickedPoint, searchRadius, results, $"Opt{optionIndex}");
                }
                catch { }
            }

            return results.OrderBy(g => g.Distance).ToList();
        }

        private void ProcessGeometry(Document doc, GeometryElement geoElement, Transform transform,
            XYZ pickedPoint, double searchRadius, List<GeometryInfo> results, string source)
        {
            foreach (GeometryObject geoObj in geoElement)
            {
                try
                {
                    if (geoObj is GeometryInstance geoInst)
                    {
                        Transform nestedTransform = transform.Multiply(geoInst.Transform);
                        
                        var symbolGeo = geoInst.GetSymbolGeometry();
                        if (symbolGeo != null)
                            ProcessGeometry(doc, symbolGeo, nestedTransform, pickedPoint, searchRadius, results, source + "/Symbol");
                        
                        var instanceGeo = geoInst.GetInstanceGeometry();
                        if (instanceGeo != null)
                            ProcessGeometry(doc, instanceGeo, Transform.Identity, pickedPoint, searchRadius, results, source + "/Inst");
                    }
                    else if (geoObj is Line line)
                    {
                        XYZ start = transform.OfPoint(line.GetEndPoint(0));
                        XYZ end = transform.OfPoint(line.GetEndPoint(1));
                        double dist = DistancePointToSegment(pickedPoint, start, end);
                        
                        if (dist <= searchRadius)
                        {
                            string layerName = GetLayerName(doc, geoObj);
                            
                            // Tạo line mới với transformed coordinates
                            Line transformedLine = null;
                            try
                            {
                                if (!start.IsAlmostEqualTo(end, 0.001))
                                    transformedLine = Line.CreateBound(start, end);
                            }
                            catch { }

                            results.Add(new GeometryInfo
                            {
                                GeometryType = "Line",
                                LayerName = layerName ?? "(null)",
                                GraphicsStyleId = geoObj.GraphicsStyleId.ToString(),
                                Distance = dist,
                                Source = source,
                                StartPoint = start,
                                EndPoint = end,
                                Length = start.DistanceTo(end),
                                OriginalLine = transformedLine,
                                Extra = $"Original Z: start={line.GetEndPoint(0).Z:F4}, end={line.GetEndPoint(1).Z:F4}"
                            });
                        }
                    }
                    else if (geoObj is PolyLine polyline)
                    {
                        var coords = polyline.GetCoordinates();
                        for (int i = 0; i < coords.Count - 1; i++)
                        {
                            XYZ start = transform.OfPoint(coords[i]);
                            XYZ end = transform.OfPoint(coords[i + 1]);
                            double dist = DistancePointToSegment(pickedPoint, start, end);
                            
                            if (dist <= searchRadius)
                            {
                                string layerName = GetLayerName(doc, geoObj);
                                
                                Line transformedLine = null;
                                try
                                {
                                    if (!start.IsAlmostEqualTo(end, 0.001))
                                        transformedLine = Line.CreateBound(start, end);
                                }
                                catch { }

                                results.Add(new GeometryInfo
                                {
                                    GeometryType = $"PolyLine[{i}]",
                                    LayerName = layerName ?? "(null)",
                                    GraphicsStyleId = geoObj.GraphicsStyleId.ToString(),
                                    Distance = dist,
                                    Source = source,
                                    StartPoint = start,
                                    EndPoint = end,
                                    Length = start.DistanceTo(end),
                                    OriginalLine = transformedLine,
                                    Extra = $"Segment {i + 1}/{coords.Count - 1}, Original Z: {coords[i].Z:F4}"
                                });
                            }
                        }
                    }
                }
                catch { }
            }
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

        private List<string> GetAllLayers(Document doc, ImportInstance instance)
        {
            var layers = new HashSet<string>();
            
            Options opt = new Options { ComputeReferences = false, IncludeNonVisibleObjects = true };
            var geoElement = instance.get_Geometry(opt);
            if (geoElement != null)
                CollectLayers(doc, geoElement, layers);

            return layers.Where(l => !string.IsNullOrEmpty(l)).OrderBy(l => l).ToList();
        }

        private void CollectLayers(Document doc, GeometryElement geoElement, HashSet<string> layers)
        {
            foreach (GeometryObject geoObj in geoElement)
            {
                if (geoObj is GeometryInstance geoInst)
                {
                    var symbolGeo = geoInst.GetSymbolGeometry();
                    if (symbolGeo != null) CollectLayers(doc, symbolGeo, layers);
                }
                else
                {
                    string layer = GetLayerName(doc, geoObj);
                    if (!string.IsNullOrEmpty(layer)) layers.Add(layer);
                }
            }
        }
    }

    public class GeometryInfo
    {
        public string GeometryType { get; set; }
        public string LayerName { get; set; }
        public string GraphicsStyleId { get; set; }
        public double Distance { get; set; }
        public string Source { get; set; }
        public XYZ StartPoint { get; set; }
        public XYZ EndPoint { get; set; }
        public double Length { get; set; }
        public Line OriginalLine { get; set; }
        public string Extra { get; set; }
    }

    public class CadOnlyFilter : ISelectionFilter
    {
        private readonly Document _doc;

        public CadOnlyFilter(Document doc) { _doc = doc; }

        public bool AllowElement(Element elem) => elem is ImportInstance;
        public bool AllowReference(Reference reference, XYZ position) => _doc.GetElement(reference.ElementId) is ImportInstance;
    }
}
