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
    /// Command DEBUG: Kiểm tra geometry tại vị trí được pick
    /// Giúp tìm hiểu tại sao một số nét không được đồ
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class Cmd_DebugCadGeometry : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            try
            {
                // Yêu cầu pick vào vị trí cần kiểm tra
                TaskDialog.Show("Debug CAD", 
                    "Pick vào vị trí BỊ THIẾU nét.\n\n" +
                    "Tool sẽ hiển thị thông tin chi tiết về geometry tại đó.");

                Reference pickedRef = null;
                try
                {
                    pickedRef = uidoc.Selection.PickObject(
                        ObjectType.PointOnElement,
                        new CadFilter(doc),
                        "Pick vào vị trí cần debug");
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    return Result.Cancelled;
                }

                if (pickedRef == null) return Result.Cancelled;

                Element element = doc.GetElement(pickedRef.ElementId);
                if (!(element is ImportInstance importInstance))
                {
                    TaskDialog.Show("Debug", "Element được pick không phải CAD link.");
                    return Result.Failed;
                }

                XYZ pickedPoint = pickedRef.GlobalPoint;
                
                // Thu thập thông tin debug
                var debugInfo = new System.Text.StringBuilder();
                debugInfo.AppendLine("=== DEBUG CAD GEOMETRY ===\n");
                debugInfo.AppendLine($"CAD Link: {importInstance.Name}");
                debugInfo.AppendLine($"Element ID: {importInstance.Id}");
                debugInfo.AppendLine($"Picked Point: ({pickedPoint.X * 304.8:F0}, {pickedPoint.Y * 304.8:F0}, {pickedPoint.Z * 304.8:F0}) mm");
                debugInfo.AppendLine();

                // Tìm geometry trong bán kính 2m từ điểm pick
                double searchRadius = 6.5; // ~2m
                var nearbyGeometry = new List<GeometryDebugInfo>();
                
                Transform transform = importInstance.GetTransform();

                // Thử nhiều Options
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
                        GeometryElement geoElement = importInstance.get_Geometry(opt);
                        if (geoElement == null) continue;

                        AnalyzeGeometryNearPoint(doc, geoElement, transform, pickedPoint, searchRadius, nearbyGeometry, $"Opt{optionIndex}");
                    }
                    catch (Exception ex)
                    {
                        debugInfo.AppendLine($"Option {optionIndex} error: {ex.Message}");
                    }
                }

                // Tổng hợp kết quả
                debugInfo.AppendLine($"Tìm thấy {nearbyGeometry.Count} geometry trong bán kính 2m:");
                debugInfo.AppendLine();

                // Nhóm theo loại
                var byType = nearbyGeometry.GroupBy(g => g.GeometryType).OrderBy(g => g.Key);
                foreach (var group in byType)
                {
                    debugInfo.AppendLine($"• {group.Key}: {group.Count()} objects");
                }
                debugInfo.AppendLine();

                // Nhóm theo layer
                var byLayer = nearbyGeometry.GroupBy(g => g.LayerName).OrderBy(g => g.Key);
                debugInfo.AppendLine("Theo Layer:");
                foreach (var group in byLayer)
                {
                    debugInfo.AppendLine($"• \"{group.Key}\": {group.Count()} objects");
                }
                debugInfo.AppendLine();

                // Chi tiết 10 gần nhất
                var nearest = nearbyGeometry.OrderBy(g => g.Distance).Take(10).ToList();
                if (nearest.Count > 0)
                {
                    debugInfo.AppendLine("Top 10 gần nhất:");
                    foreach (var geo in nearest)
                    {
                        debugInfo.AppendLine($"  - {geo.GeometryType} | Layer: \"{geo.LayerName}\" | Dist: {geo.Distance * 304.8:F0}mm | {geo.Source}");
                        if (!string.IsNullOrEmpty(geo.Details))
                            debugInfo.AppendLine($"    {geo.Details}");
                    }
                }

                // Hiển thị kết quả
                TaskDialog td = new TaskDialog("Debug CAD Geometry");
                td.MainInstruction = $"Tìm thấy {nearbyGeometry.Count} geometry gần điểm pick";
                td.MainContent = debugInfo.ToString();
                td.Show();

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show("Lỗi", $"Debug error: {ex.Message}\n\n{ex.StackTrace}");
                return Result.Failed;
            }
        }

        private void AnalyzeGeometryNearPoint(Document doc, GeometryElement geoElement, Transform transform,
            XYZ pickedPoint, double searchRadius, List<GeometryDebugInfo> results, string source)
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
                            AnalyzeGeometryNearPoint(doc, symbolGeo, nestedTransform, pickedPoint, searchRadius, results, source + "/Symbol");
                        
                        var instanceGeo = geoInst.GetInstanceGeometry();
                        if (instanceGeo != null)
                            AnalyzeGeometryNearPoint(doc, instanceGeo, Transform.Identity, pickedPoint, searchRadius, results, source + "/Inst");
                    }
                    else
                    {
                        double distance = GetDistanceToGeometry(geoObj, transform, pickedPoint);
                        
                        if (distance <= searchRadius)
                        {
                            string layerName = GetLayerName(doc, geoObj) ?? "(null)";
                            string geoType = geoObj.GetType().Name;
                            string details = GetGeometryDetails(geoObj, transform);

                            results.Add(new GeometryDebugInfo
                            {
                                GeometryType = geoType,
                                LayerName = layerName,
                                Distance = distance,
                                Source = source,
                                Details = details
                            });
                        }
                    }
                }
                catch { }
            }
        }

        private string GetGeometryDetails(GeometryObject geoObj, Transform transform)
        {
            try
            {
                if (geoObj is Line line)
                {
                    XYZ start = transform.OfPoint(line.GetEndPoint(0));
                    XYZ end = transform.OfPoint(line.GetEndPoint(1));
                    double length = start.DistanceTo(end) * 304.8;
                    return $"Length: {length:F0}mm";
                }
                else if (geoObj is Arc arc)
                {
                    double radius = arc.Radius * 304.8;
                    return $"Radius: {radius:F0}mm";
                }
                else if (geoObj is PolyLine polyline)
                {
                    return $"Vertices: {polyline.GetCoordinates().Count}";
                }
                else if (geoObj is Curve curve)
                {
                    double length = curve.Length * 304.8;
                    return $"CurveType: {curve.GetType().Name}, Length: {length:F0}mm";
                }
            }
            catch { }
            return "";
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
                else if (obj is Arc arc)
                {
                    XYZ start = transform.OfPoint(arc.GetEndPoint(0));
                    XYZ end = transform.OfPoint(arc.GetEndPoint(1));
                    XYZ mid = transform.OfPoint(arc.Evaluate(0.5, true));
                    return Math.Min(Math.Min(point.DistanceTo(start), point.DistanceTo(end)), point.DistanceTo(mid));
                }
                else if (obj is PolyLine polyline)
                {
                    var coords = polyline.GetCoordinates();
                    double minDist = double.MaxValue;
                    for (int i = 0; i < coords.Count - 1; i++)
                    {
                        XYZ start = transform.OfPoint(coords[i]);
                        XYZ end = transform.OfPoint(coords[i + 1]);
                        minDist = Math.Min(minDist, DistancePointToSegment(point, start, end));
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
    }

    /// <summary>
    /// Thông tin debug cho một geometry object
    /// </summary>
    public class GeometryDebugInfo
    {
        public string GeometryType { get; set; }
        public string LayerName { get; set; }
        public double Distance { get; set; }
        public string Source { get; set; }
        public string Details { get; set; }
    }
}
