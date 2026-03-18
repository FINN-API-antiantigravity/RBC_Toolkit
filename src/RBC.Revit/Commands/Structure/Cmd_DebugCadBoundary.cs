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
    /// DEBUG: Pick 1 line đường bao → detect layer → vẽ tất cả lines/polylines cùng layer.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class Cmd_DebugCadBoundary : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;
            View activeView = doc.ActiveView;

            if (!(activeView is ViewPlan))
            {
                TaskDialog.Show("Debug Boundary", "Vui lòng mở Floor Plan view.");
                return Result.Failed;
            }

            try
            {
                TaskDialog.Show("Debug Boundary",
                    "Pick vào ĐƯỜNG BAO trong CAD.\n\n" +
                    "Tool sẽ vẽ tất cả lines cùng layer.");

                Reference pickedRef;
                try
                {
                    pickedRef = uidoc.Selection.PickObject(
                        ObjectType.PointOnElement, new CadFilter(doc),
                        "Pick vào đường bao");
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                { return Result.Cancelled; }
                if (pickedRef == null) return Result.Cancelled;

                var extractor = new CadWallExtractorService(doc);
                string layer = extractor.GetLayerFromPick(pickedRef);
                ImportInstance cadLink = extractor.GetPickedCadLink(pickedRef);

                if (cadLink == null || string.IsNullOrEmpty(layer))
                {
                    TaskDialog.Show("Debug Boundary", "Không detect được CAD / layer.");
                    return Result.Cancelled;
                }

                // Extract ALL lines + polyline segments on this layer
                var lines = ExtractAllLineSegments(cadLink, layer, doc);

                if (lines.Count == 0)
                {
                    TaskDialog.Show("Debug Boundary",
                        $"Layer: \"{layer}\"\nKhông tìm thấy line nào.");
                    return Result.Succeeded;
                }

                // Draw Detail Lines
                int drawn = 0;
                double viewZ = (activeView as ViewPlan)?.GenLevel?.ProjectElevation ?? 0;

                using (Transaction trans = new Transaction(doc, "Debug: Boundary Lines"))
                {
                    trans.Start();

                    foreach (var seg in lines)
                    {
                        try
                        {
                            Line line = Line.CreateBound(
                                new XYZ(seg.Item1.X, seg.Item1.Y, viewZ),
                                new XYZ(seg.Item2.X, seg.Item2.Y, viewZ));
                            doc.Create.NewDetailCurve(activeView, line);
                            drawn++;
                        }
                        catch { }
                    }

                    trans.Commit();
                }

                TaskDialog.Show("Debug Boundary",
                    $"Layer: \"{layer}\"\n\n" +
                    $"Đã vẽ {drawn} Detail Lines (tất cả lines trên layer).");

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                TaskDialog.Show("Debug Boundary - Lỗi", ex.Message);
                return Result.Failed;
            }
        }

        /// <summary>
        /// Extract all Lines + PolyLine segments from a CAD layer.
        /// </summary>
        private List<Tuple<XYZ, XYZ>> ExtractAllLineSegments(
            ImportInstance instance, string targetLayer, Document doc)
        {
            var result = new List<Tuple<XYZ, XYZ>>();
            string targetLower = targetLayer.ToLower();
            double minLen = 20.0 / 304.8;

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
                            string ll = objLayer.ToLower();
                            if (!(ll.Equals(targetLower) || ll.Contains(targetLower) || targetLower.Contains(ll)))
                                continue;

                            if (innerObj is Line line)
                            {
                                XYZ s = new XYZ(line.GetEndPoint(0).X, line.GetEndPoint(0).Y, 0);
                                XYZ e = new XYZ(line.GetEndPoint(1).X, line.GetEndPoint(1).Y, 0);
                                if (s.DistanceTo(e) >= minLen)
                                    result.Add(Tuple.Create(s, e));
                            }
                            else if (innerObj is PolyLine poly)
                            {
                                var coords = poly.GetCoordinates();
                                for (int i = 0; i < coords.Count - 1; i++)
                                {
                                    XYZ s = new XYZ(coords[i].X, coords[i].Y, 0);
                                    XYZ e = new XYZ(coords[i + 1].X, coords[i + 1].Y, 0);
                                    if (s.DistanceTo(e) >= minLen)
                                        result.Add(Tuple.Create(s, e));
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            return result;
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

        private class CadFilter : ISelectionFilter
        {
            private readonly Document _doc;
            public CadFilter(Document doc) { _doc = doc; }
            public bool AllowElement(Element e) => e is ImportInstance;
            public bool AllowReference(Reference r, XYZ p)
                => _doc.GetElement(r.ElementId) is ImportInstance;
        }
    }
}
