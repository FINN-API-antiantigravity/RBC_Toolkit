using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using RBC.Revit.Utils;

namespace RBC.Revit.Commands
{
    /// <summary>
    /// Debug command: Phân tích trần đã vẽ đúng để học cách nhận diện boundary
    /// Workflow: Pick sàn Link → Pick trần mẫu → Phân tích và so sánh
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class Cmd_DebugCeilingBoundary : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            StringBuilder log = new StringBuilder();
            log.AppendLine("=== DEBUG CEILING BOUNDARY ANALYSIS ===\n");

            try
            {
                // BƯỚC 1: Pick sàn từ Link
                log.AppendLine("[BƯỚC 1] Pick mặt đáy sàn từ Link file...");
                TaskDialog.Show("Bước 1", "Nhấn OK rồi pick vào MẶT ĐÁY SÀN trong Link file");

                Reference floorRef = uidoc.Selection.PickObject(
                    ObjectType.PointOnElement,
                    new LinkOnlyFilter(),
                    "Pick mặt đáy sàn trong Link");

                if (floorRef == null) return Result.Cancelled;

                Element linkElem = doc.GetElement(floorRef.ElementId);
                RevitLinkInstance rli = linkElem as RevitLinkInstance;
                Document linkDoc = rli.GetLinkDocument();
                Transform linkTransform = rli.GetTotalTransform();

                Element srcFloor = linkDoc.GetElement(floorRef.LinkedElementId);
                XYZ pickPoint = floorRef.GlobalPoint;

                log.AppendLine($"[BƯỚC 1] Sàn: {srcFloor?.Name}");
                log.AppendLine($"    Pick Point (Global): {FormatXYZ(pickPoint)}");
                log.AppendLine($"    Elevation: {pickPoint.Z:F3} ft ({pickPoint.Z * 304.8:F0} mm)");

                // BƯỚC 2: Pick trần mẫu đã vẽ đúng
                log.AppendLine("\n[BƯỚC 2] Pick trần mẫu (đã vẽ đúng)...");
                TaskDialog.Show("Bước 2", "Nhấn OK rồi pick vào TRẦN MẪU mà bạn đã vẽ đúng");

                Reference ceilingRef = uidoc.Selection.PickObject(
                    ObjectType.Element,
                    new CeilingFilter(),
                    "Pick trần mẫu đã vẽ đúng");

                if (ceilingRef == null) return Result.Cancelled;

                Ceiling ceiling = doc.GetElement(ceilingRef) as Ceiling;
                if (ceiling == null)
                {
                    TaskDialog.Show("Lỗi", "Element không phải Ceiling");
                    return Result.Failed;
                }

                log.AppendLine($"[BƯỚC 2] Trần mẫu: {ceiling.Name}");
                log.AppendLine($"    Id: {ceiling.Id}");

                // BƯỚC 3: Phân tích boundary của trần mẫu
                log.AppendLine("\n[BƯỚC 3] Phân tích boundary của trần mẫu...");
                
                // Lấy sketch của ceiling
                AnalyzeCeilingBoundary(ceiling, doc, log);

                // BƯỚC 4: So sánh với face edges của sàn
                log.AppendLine("\n[BƯỚC 4] So sánh với face edges của sàn...");
                
                Face bottomFace = FindBottomFace(srcFloor, linkTransform.Inverse.OfPoint(pickPoint));
                if (bottomFace != null)
                {
                    IList<CurveLoop> faceLoops = bottomFace.GetEdgesAsCurveLoops();
                    log.AppendLine($"    Sàn có {faceLoops.Count} loops tổng");
                    
                    // Tìm loop phù hợp nhất với trần
                    FindMatchingLoop(ceiling, faceLoops, linkTransform, doc, log);
                }

                // BƯỚC 5: Phân tích vật cản xung quanh
                log.AppendLine("\n[BƯỚC 5] Phân tích vật cản xung quanh trần...");
                AnalyzeSurroundingElements(ceiling, doc, rli, log);

                TaskDialog.Show("Debug Ceiling Boundary", log.ToString());
                return Result.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return Result.Cancelled;
            }
            catch (Exception ex)
            {
                TaskDialog.Show("Lỗi", $"{ex.Message}\n\n{ex.StackTrace}");
                return Result.Failed;
            }
        }

        /// <summary>
        /// Phân tích boundary curves của ceiling
        /// </summary>
        private void AnalyzeCeilingBoundary(Ceiling ceiling, Document doc, StringBuilder log)
        {
            try
            {
                // Lấy geometry của ceiling
                Options geoOpt = new Options { ComputeReferences = true };
                GeometryElement geoElem = ceiling.get_Geometry(geoOpt);

                double ceilingZ = 0;
                List<CurveLoop> ceilingLoops = new List<CurveLoop>();

                foreach (GeometryObject gObj in geoElem)
                {
                    if (gObj is Solid solid && solid.Faces.Size > 0)
                    {
                        // Tìm bottom face của ceiling
                        foreach (Face face in solid.Faces)
                        {
                            if (face is PlanarFace pf && pf.FaceNormal.Z < -0.9)
                            {
                                ceilingZ = pf.Origin.Z;
                                ceilingLoops = face.GetEdgesAsCurveLoops().ToList();
                                break;
                            }
                        }
                    }
                }

                log.AppendLine($"    Ceiling Z: {ceilingZ:F3} ft ({ceilingZ * 304.8:F0} mm)");
                log.AppendLine($"    Số loops: {ceilingLoops.Count}");

                for (int i = 0; i < ceilingLoops.Count; i++)
                {
                    var loop = ceilingLoops[i];
                    double area = Math.Abs(GetLoopArea(loop));
                    log.AppendLine($"\n    Loop {i + 1}: Area = {area:F2} sq ft ({area * 0.0929:F2} m²)");
                    log.AppendLine($"             Curves: {loop.NumberOfCurves()}");

                    int curveIdx = 0;
                    foreach (Curve curve in loop)
                    {
                        curveIdx++;
                        XYZ start = curve.GetEndPoint(0);
                        XYZ end = curve.GetEndPoint(1);
                        double len = curve.Length;

                        log.AppendLine($"      Curve {curveIdx}: Length = {len:F3} ft ({len * 304.8:F0} mm)");
                        log.AppendLine($"               Start: ({start.X:F3}, {start.Y:F3})");
                        log.AppendLine($"               End:   ({end.X:F3}, {end.Y:F3})");
                    }
                }
            }
            catch (Exception ex)
            {
                log.AppendLine($"    Lỗi: {ex.Message}");
            }
        }

        /// <summary>
        /// Tìm loop từ sàn khớp với ceiling
        /// </summary>
        private void FindMatchingLoop(Ceiling ceiling, IList<CurveLoop> faceLoops, Transform tf, Document doc, StringBuilder log)
        {
            // Lấy bounding box của ceiling
            BoundingBoxXYZ ceilingBB = ceiling.get_BoundingBox(null);
            if (ceilingBB == null)
            {
                log.AppendLine("    Không lấy được BoundingBox của ceiling");
                return;
            }

            double ceilingMinX = ceilingBB.Min.X;
            double ceilingMaxX = ceilingBB.Max.X;
            double ceilingMinY = ceilingBB.Min.Y;
            double ceilingMaxY = ceilingBB.Max.Y;
            double ceilingArea = (ceilingMaxX - ceilingMinX) * (ceilingMaxY - ceilingMinY);

            log.AppendLine($"    Ceiling BoundingBox:");
            log.AppendLine($"      X: [{ceilingMinX:F2}, {ceilingMaxX:F2}]");
            log.AppendLine($"      Y: [{ceilingMinY:F2}, {ceilingMaxY:F2}]");
            log.AppendLine($"      Area: {ceilingArea:F2} sq ft");

            // Tìm loop từ sàn có bounding box gần nhất
            int bestLoopIdx = -1;
            double bestMatch = double.MaxValue;

            for (int i = 0; i < faceLoops.Count; i++)
            {
                var loop = faceLoops[i];
                
                // Transform loop về host coordinates
                double minX = double.MaxValue, minY = double.MaxValue;
                double maxX = double.MinValue, maxY = double.MinValue;

                foreach (Curve curve in loop)
                {
                    XYZ start = tf.OfPoint(curve.GetEndPoint(0));
                    XYZ end = tf.OfPoint(curve.GetEndPoint(1));

                    minX = Math.Min(minX, Math.Min(start.X, end.X));
                    minY = Math.Min(minY, Math.Min(start.Y, end.Y));
                    maxX = Math.Max(maxX, Math.Max(start.X, end.X));
                    maxY = Math.Max(maxY, Math.Max(start.Y, end.Y));
                }

                // So sánh với ceiling bounding box
                double diffMinX = Math.Abs(minX - ceilingMinX);
                double diffMaxX = Math.Abs(maxX - ceilingMaxX);
                double diffMinY = Math.Abs(minY - ceilingMinY);
                double diffMaxY = Math.Abs(maxY - ceilingMaxY);
                double totalDiff = diffMinX + diffMaxX + diffMinY + diffMaxY;

                if (totalDiff < bestMatch)
                {
                    bestMatch = totalDiff;
                    bestLoopIdx = i;
                }
            }

            if (bestLoopIdx >= 0)
            {
                log.AppendLine($"\n    >>> Loop khớp nhất: Loop {bestLoopIdx + 1} (sai lệch: {bestMatch:F2} ft)");
            }
        }

        /// <summary>
        /// Phân tích các element xung quanh ceiling
        /// </summary>
        private void AnalyzeSurroundingElements(Ceiling ceiling, Document doc, RevitLinkInstance rli, StringBuilder log)
        {
            BoundingBoxXYZ bb = ceiling.get_BoundingBox(null);
            if (bb == null) return;

            // Mở rộng bounding box một chút
            XYZ minPt = new XYZ(bb.Min.X - 1, bb.Min.Y - 1, bb.Min.Z - 1);
            XYZ maxPt = new XYZ(bb.Max.X + 1, bb.Max.Y + 1, bb.Max.Z + 1);
            Outline outline = new Outline(minPt, maxPt);

            // Tìm trong Host doc
            log.AppendLine("\n    Elements trong HOST gần ceiling:");
            FindElementsInBoundingBox(doc, outline, log, "      ");

            // Tìm trong Link doc
            if (rli != null)
            {
                Document linkDoc = rli.GetLinkDocument();
                Transform tf = rli.GetTotalTransform();
                
                // Transform outline về Link coordinates
                XYZ linkMinPt = tf.Inverse.OfPoint(minPt);
                XYZ linkMaxPt = tf.Inverse.OfPoint(maxPt);
                Outline linkOutline = new Outline(
                    new XYZ(Math.Min(linkMinPt.X, linkMaxPt.X), Math.Min(linkMinPt.Y, linkMaxPt.Y), Math.Min(linkMinPt.Z, linkMaxPt.Z)),
                    new XYZ(Math.Max(linkMinPt.X, linkMaxPt.X), Math.Max(linkMinPt.Y, linkMaxPt.Y), Math.Max(linkMinPt.Z, linkMaxPt.Z))
                );

                log.AppendLine("\n    Elements trong LINK gần ceiling:");
                FindElementsInBoundingBox(linkDoc, linkOutline, log, "      ");
            }
        }

        private void FindElementsInBoundingBox(Document doc, Outline outline, StringBuilder log, string indent)
        {
            try
            {
                BoundingBoxIntersectsFilter bbFilter = new BoundingBoxIntersectsFilter(outline);

                // Tìm walls
                var walls = new FilteredElementCollector(doc)
                    .OfClass(typeof(Wall))
                    .WherePasses(bbFilter)
                    .ToElements();
                log.AppendLine($"{indent}Walls: {walls.Count}");

                // Tìm beams
                var beams = new FilteredElementCollector(doc)
                    .OfCategory(BuiltInCategory.OST_StructuralFraming)
                    .WherePasses(bbFilter)
                    .ToElements();
                log.AppendLine($"{indent}Beams: {beams.Count}");

                // Tìm columns
                var columns = new FilteredElementCollector(doc)
                    .OfCategory(BuiltInCategory.OST_StructuralColumns)
                    .WherePasses(bbFilter)
                    .ToElements();
                log.AppendLine($"{indent}Columns: {columns.Count}");
            }
            catch (Exception ex)
            {
                log.AppendLine($"{indent}Lỗi: {ex.Message}");
            }
        }

        private Face FindBottomFace(Element elem, XYZ point)
        {
            if (elem == null) return null;

            Options geoOpt = new Options { ComputeReferences = true };
            GeometryElement geoElem = elem.get_Geometry(geoOpt);
            if (geoElem == null) return null;

            Face bestFace = null;
            double bestScore = double.MaxValue;

            foreach (GeometryObject gObj in geoElem)
            {
                FindBottomFaceInGeometry(gObj, point, ref bestFace, ref bestScore);
            }

            return bestFace;
        }

        private void FindBottomFaceInGeometry(GeometryObject gObj, XYZ point, ref Face bestFace, ref double bestScore)
        {
            if (gObj is Solid solid && solid.Faces.Size > 0)
            {
                foreach (Face face in solid.Faces)
                {
                    if (!(face is PlanarFace pf)) continue;
                    if (pf.FaceNormal.Z > -0.9) continue;
                    if (face.Area < 10) continue;

                    try
                    {
                        IntersectionResult result = face.Project(point);
                        if (result != null && result.Distance < bestScore)
                        {
                            bestScore = result.Distance;
                            bestFace = face;
                        }
                    }
                    catch { }
                }
            }
            else if (gObj is GeometryInstance gi)
            {
                foreach (var subObj in gi.GetInstanceGeometry())
                {
                    FindBottomFaceInGeometry(subObj, point, ref bestFace, ref bestScore);
                }
            }
        }

        private double GetLoopArea(CurveLoop loop)
        {
            List<XYZ> points = new List<XYZ>();
            foreach (Curve curve in loop)
            {
                points.Add(curve.GetEndPoint(0));
            }

            if (points.Count < 3) return 0;

            double area = 0;
            for (int i = 0; i < points.Count; i++)
            {
                int j = (i + 1) % points.Count;
                area += points[i].X * points[j].Y;
                area -= points[j].X * points[i].Y;
            }

            return area / 2.0;
        }

        private string FormatXYZ(XYZ xyz)
        {
            if (xyz == null) return "null";
            return $"({xyz.X:F3}, {xyz.Y:F3}, {xyz.Z:F3})";
        }
    }

    public class CeilingFilter : ISelectionFilter
    {
        public bool AllowElement(Element elem) => elem is Ceiling;
        public bool AllowReference(Reference reference, XYZ position) => true;
    }
}
