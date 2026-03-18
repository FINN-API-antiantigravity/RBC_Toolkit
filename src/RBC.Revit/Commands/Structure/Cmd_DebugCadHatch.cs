using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using RBC.Revit.Services;

namespace RBC.Revit.Commands.Structure
{
    /// <summary>
    /// DEBUG: Người dùng pick 1 hatch "mồi" → tool tìm TẤT CẢ hatch
    /// cùng loại (cùng bề dày) trên layer → vẽ đường bao tất cả.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class Cmd_DebugCadHatch : IExternalCommand
    {
        // Tolerance khi so sánh min-dimension (bề dày) giữa các boundaries
        private const double DIM_TOLERANCE_MM = 30.0;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;
            View activeView = doc.ActiveView;

            if (!(activeView is ViewPlan))
            {
                TaskDialog.Show("Debug Hatch", "Vui lòng mở Floor Plan view.");
                return Result.Failed;
            }

            try
            {
                // === 1. PICK SEED HATCH ===
                TaskDialog.Show("Debug Hatch",
                    "Pick vào 1 hatch tường làm MẪU.\n\n" +
                    "Tool sẽ tìm TẤT CẢ hatch cùng loại\n" +
                    "trên layer và vẽ đường bao.");

                Reference pickedRef;
                try
                {
                    pickedRef = uidoc.Selection.PickObject(
                        ObjectType.PointOnElement,
                        new CadElementFilter(doc),
                        "Pick hatch mẫu");
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                { return Result.Cancelled; }

                if (pickedRef == null) return Result.Cancelled;

                // === 2. DETECT LAYER + PICK POINT ===
                var extractor = new CadWallExtractorService(doc);
                string layer = extractor.GetLayerFromPick(pickedRef);
                ImportInstance cadLink = extractor.GetPickedCadLink(pickedRef);

                if (cadLink == null || string.IsNullOrEmpty(layer))
                {
                    TaskDialog.Show("Debug Hatch", "Không detect được CAD / layer.");
                    return Result.Cancelled;
                }

                XYZ pickPt = new XYZ(pickedRef.GlobalPoint.X, pickedRef.GlobalPoint.Y, 0);

                // === 3. EXTRACT ALL CLOSED POLYLINES ===
                var allClosed = ExtractClosedPolylines(cadLink, layer, doc);
                if (allClosed.Count == 0)
                {
                    TaskDialog.Show("Debug Hatch", $"Layer \"{layer}\" - không có closed polyline.");
                    return Result.Succeeded;
                }

                // === 4. TÌM SEED BOUNDARY (chứa pick point) ===
                List<XYZ> seedBoundary = null;
                foreach (var poly in allClosed)
                {
                    if (PointInPolygon(pickPt, poly))
                    {
                        if (seedBoundary == null ||
                            Math.Abs(ShoelaceArea(poly)) > Math.Abs(ShoelaceArea(seedBoundary)))
                            seedBoundary = poly; // lấy cái lớn nhất chứa pick point
                    }
                }

                if (seedBoundary == null)
                {
                    // Fallback: gần nhất
                    double minD = double.MaxValue;
                    foreach (var poly in allClosed)
                    {
                        double d = MinDistToPolygon(pickPt, poly);
                        if (d < minD) { minD = d; seedBoundary = poly; }
                    }
                }

                if (seedBoundary == null)
                {
                    TaskDialog.Show("Debug Hatch", "Không tìm thấy boundary tại pick point.");
                    return Result.Succeeded;
                }

                // === 5. XÁC ĐỊNH ĐẶC TRƯNG SEED (min-dimension = bề dày tường) ===
                double seedMinDimMm = GetMinDimension(seedBoundary) * 304.8;
                double seedAreaSqft = Math.Abs(ShoelaceArea(seedBoundary));
                int seedEdges = seedBoundary.Count - 1;

                // === 6. TÌM TẤT CẢ BOUNDARIES CÙNG LOẠI ===
                // Điều kiện: min-dimension tương tự seed (= cùng bề dày tường)
                var matchingBoundaries = new List<List<XYZ>>();
                var rejectedTooSmall = 0;  // fill pattern
                var rejectedDiffThick = 0; // khác bề dày (sàn, loại tường khác)

                foreach (var poly in allClosed)
                {
                    double areaSqft = Math.Abs(ShoelaceArea(poly));

                    // Bỏ fill pattern (diện tích quá nhỏ)
                    if (areaSqft < 0.1) // < ~930mm² ≈ 30×30mm
                    { rejectedTooSmall++; continue; }

                    double minDimMm = GetMinDimension(poly) * 304.8;

                    // So sánh min-dimension với seed (= cùng bề dày tường)
                    if (Math.Abs(minDimMm - seedMinDimMm) <= DIM_TOLERANCE_MM)
                        matchingBoundaries.Add(poly);
                    else
                        rejectedDiffThick++;
                }

                if (matchingBoundaries.Count == 0)
                {
                    TaskDialog.Show("Debug Hatch",
                        $"Seed: {seedEdges} edges, bề dày {seedMinDimMm:F0}mm\n" +
                        $"Không tìm thấy boundary nào cùng loại.");
                    return Result.Succeeded;
                }

                // === 7. VẼ DETAIL LINES ===
                int totalEdges = 0;
                double viewZ = (activeView as ViewPlan)?.GenLevel?.ProjectElevation ?? 0;

                using (Transaction trans = new Transaction(doc, "Debug: All Matching Hatch Boundaries"))
                {
                    trans.Start();

                    foreach (var boundary in matchingBoundaries)
                    {
                        for (int i = 0; i < boundary.Count - 1; i++)
                        {
                            XYZ s = boundary[i];
                            XYZ e = boundary[i + 1];
                            if (s.DistanceTo(e) < 0.001) continue;

                            try
                            {
                                Line line = Line.CreateBound(
                                    new XYZ(s.X, s.Y, viewZ),
                                    new XYZ(e.X, e.Y, viewZ));
                                doc.Create.NewDetailCurve(activeView, line);
                                totalEdges++;
                            }
                            catch { }
                        }
                    }

                    trans.Commit();
                }

                // === 8. BÁO CÁO ===
                string report = $"Layer: \"{layer}\"\n\n" +
                    $"=== SEED HATCH (MẪU) ===\n" +
                    $"  Edges: {seedEdges}\n" +
                    $"  Bề dày (min-dim): {seedMinDimMm:F0}mm\n" +
                    $"  Diện tích: {seedAreaSqft * 304.8 * 304.8 / 1e6:F3}m²\n\n" +
                    $"=== KẾT QUẢ TÌM KIẾM ===\n" +
                    $"  Tổng polylines trên layer: {allClosed.Count}\n" +
                    $"  ✅ Cùng loại (bề dày ±{DIM_TOLERANCE_MM:F0}mm): {matchingBoundaries.Count}\n" +
                    $"  ❌ Fill pattern (quá nhỏ): {rejectedTooSmall}\n" +
                    $"  ❌ Khác bề dày: {rejectedDiffThick}\n\n" +
                    $"Đã vẽ {totalEdges} Detail Lines cho {matchingBoundaries.Count} boundaries.";

                TaskDialog.Show("Debug Hatch - Tất cả cùng loại", report);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                TaskDialog.Show("Debug Hatch - Lỗi", ex.Message);
                return Result.Failed;
            }
        }

        #region Extract Polylines

        private List<List<XYZ>> ExtractClosedPolylines(
            ImportInstance instance, string targetLayer, Document doc)
        {
            var result = new List<List<XYZ>>();
            string targetLower = targetLayer.ToLower();

            try
            {
                var opt = new Options { ComputeReferences = false, IncludeNonVisibleObjects = false };
                var geoElement = instance.get_Geometry(opt);
                if (geoElement == null) return result;

                foreach (GeometryObject geoObj in geoElement)
                {
                    if (geoObj is GeometryInstance geoInst)
                    {
                        var instanceGeo = geoInst.GetInstanceGeometry();
                        if (instanceGeo == null) continue;

                        foreach (GeometryObject innerObj in instanceGeo)
                        {
                            string objLayer = GetLayerName(innerObj, doc);
                            if (string.IsNullOrEmpty(objLayer)) continue;
                            if (!IsLayerMatch(objLayer.ToLower(), targetLower)) continue;

                            if (innerObj is PolyLine poly)
                            {
                                var coords = poly.GetCoordinates();
                                if (coords.Count >= 4)
                                {
                                    var pts = coords.Select(p => new XYZ(p.X, p.Y, 0)).ToList();
                                    if (pts.First().DistanceTo(pts.Last()) < 5.0 / 304.8)
                                        result.Add(pts);
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            return result;
        }

        #endregion

        #region Geometry Helpers

        /// <summary>
        /// Tính min-dimension (chiều nhỏ nhất) của bounding box.
        /// Cho wall boundary: min-dim ≈ bề dày tường.
        /// </summary>
        private double GetMinDimension(List<XYZ> pts)
        {
            double minX = double.MaxValue, maxX = double.MinValue;
            double minY = double.MaxValue, maxY = double.MinValue;
            foreach (var p in pts)
            {
                if (p.X < minX) minX = p.X;
                if (p.X > maxX) maxX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.Y > maxY) maxY = p.Y;
            }
            return Math.Min(maxX - minX, maxY - minY);
        }

        private bool PointInPolygon(XYZ pt, List<XYZ> polygon)
        {
            bool inside = false;
            int n = polygon.Count;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                double yi = polygon[i].Y, yj = polygon[j].Y;
                double xi = polygon[i].X, xj = polygon[j].X;
                if (((yi > pt.Y) != (yj > pt.Y)) &&
                    (pt.X < (xj - xi) * (pt.Y - yi) / (yj - yi) + xi))
                    inside = !inside;
            }
            return inside;
        }

        private double MinDistToPolygon(XYZ pt, List<XYZ> polygon)
        {
            double min = double.MaxValue;
            for (int i = 0; i < polygon.Count - 1; i++)
            {
                XYZ a = polygon[i], b = polygon[i + 1];
                XYZ v = b - a, w = pt - a;
                double c1 = w.DotProduct(v);
                double d;
                if (c1 <= 0) d = pt.DistanceTo(a);
                else
                {
                    double c2 = v.DotProduct(v);
                    d = c2 <= c1 ? pt.DistanceTo(b) : pt.DistanceTo(a + (c1 / c2) * v);
                }
                if (d < min) min = d;
            }
            return min;
        }

        private double ShoelaceArea(List<XYZ> pts)
        {
            double area = 0;
            for (int i = 0; i < pts.Count - 1; i++)
                area += pts[i].X * pts[i + 1].Y - pts[i + 1].X * pts[i].Y;
            return area / 2.0;
        }

        private string GetLayerName(GeometryObject obj, Document doc)
        {
            try
            {
                if (obj.GraphicsStyleId != ElementId.InvalidElementId)
                    return (doc.GetElement(obj.GraphicsStyleId) as GraphicsStyle)?.GraphicsStyleCategory?.Name;
            }
            catch { }
            return null;
        }

        private bool IsLayerMatch(string layerLower, string targetLower)
        {
            return layerLower.Equals(targetLower) ||
                   layerLower.Contains(targetLower) ||
                   targetLower.Contains(layerLower);
        }

        #endregion

        private class CadElementFilter : ISelectionFilter
        {
            private readonly Document _doc;
            public CadElementFilter(Document doc) { _doc = doc; }
            public bool AllowElement(Element e) => e is ImportInstance;
            public bool AllowReference(Reference r, XYZ p)
                => _doc.GetElement(r.ElementId) is ImportInstance;
        }
    }
}
