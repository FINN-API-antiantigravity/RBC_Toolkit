using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using RBC.Revit.Utils;
using RBC.Revit.Services;

namespace RBC.Revit.Commands
{
    /// <summary>
    /// Debug command để tìm nguyên nhân lỗi "Curve length too small" khi tạo trần từ Link
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class Cmd_DebugCeilingFromLink : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            StringBuilder log = new StringBuilder();
            log.AppendLine("=== DEBUG CEILING FROM LINK ===\n");

            try
            {
                // 1. Pick element từ Link
                log.AppendLine("[1] Pick element từ Link file...");
                TaskDialog.Show("Debug", "Nhấn OK rồi pick vào MẶT ĐÁY SÀN trong Link file");

                Reference pickedRef = uidoc.Selection.PickObject(
                    ObjectType.PointOnElement,
                    new LinkOnlyFilter(),
                    "Pick mặt đáy sàn trong Link");

                if (pickedRef == null)
                {
                    TaskDialog.Show("Debug", "Không pick được element");
                    return Result.Cancelled;
                }

                Element linkElem = doc.GetElement(pickedRef.ElementId);
                if (!(linkElem is RevitLinkInstance rli))
                {
                    TaskDialog.Show("Debug", "Element không phải RevitLinkInstance");
                    return Result.Failed;
                }

                Document linkDoc = rli.GetLinkDocument();
                Transform linkTransform = rli.GetTotalTransform();
                
                log.AppendLine($"[1] Pick thành công!");
                log.AppendLine($"    LinkedElementId: {pickedRef.LinkedElementId}");
                log.AppendLine($"    GlobalPoint: {FormatXYZ(pickedRef.GlobalPoint)}");

                // 2. Lấy source element và tìm Face
                Element srcElem = linkDoc.GetElement(pickedRef.LinkedElementId);
                log.AppendLine($"\n[2] Source Element:");
                log.AppendLine($"    Name: {srcElem?.Name}");
                log.AppendLine($"    Category: {srcElem?.Category?.Name}");

                // Tìm Face gần nhất
                XYZ globalPoint = pickedRef.GlobalPoint;
                XYZ localPoint = linkTransform.Inverse.OfPoint(globalPoint);
                
                Face bottomFace = FindBottomFace(srcElem, localPoint);
                
                if (bottomFace == null)
                {
                    log.AppendLine($"    >>> KHÔNG TÌM THẤY BOTTOM FACE! <<<");
                    TaskDialog.Show("Debug", log.ToString());
                    return Result.Failed;
                }

                log.AppendLine($"\n[3] Bottom Face:");
                log.AppendLine($"    Area: {bottomFace.Area:F4} sq ft ({bottomFace.Area * 0.092903:F2} m²)");
                
                if (bottomFace is PlanarFace pf)
                {
                    log.AppendLine($"    Normal (local): {FormatXYZ(pf.FaceNormal)}");
                    log.AppendLine($"    Origin (local): {FormatXYZ(pf.Origin)}");
                }

                // 3. Lấy CurveLoops từ Face
                IList<CurveLoop> originalLoops = bottomFace.GetEdgesAsCurveLoops();
                log.AppendLine($"\n[4] CurveLoops từ Face:");
                log.AppendLine($"    Số loops: {originalLoops.Count}");

                double shortCurveTolerance = doc.Application.ShortCurveTolerance;
                log.AppendLine($"    Revit ShortCurveTolerance: {shortCurveTolerance:F6} ft ({shortCurveTolerance * 304.8:F3} mm)");

                int totalCurves = 0;
                int shortCurves = 0;
                double minCurveLength = double.MaxValue;

                for (int i = 0; i < originalLoops.Count; i++)
                {
                    var loop = originalLoops[i];
                    log.AppendLine($"\n    Loop {i + 1}: {loop.NumberOfCurves()} curves");
                    
                    int curveIdx = 0;
                    foreach (Curve curve in loop)
                    {
                        curveIdx++;
                        totalCurves++;
                        double len = curve.Length;
                        
                        if (len < minCurveLength) minCurveLength = len;
                        
                        string status = "";
                        if (len < shortCurveTolerance)
                        {
                            shortCurves++;
                            status = " <<< QUÁ NGẮN!";
                        }
                        
                        log.AppendLine($"      Curve {curveIdx}: {len:F6} ft ({len * 304.8:F2} mm){status}");
                    }
                }

                log.AppendLine($"\n[5] THỐNG KÊ:");
                log.AppendLine($"    Tổng curves: {totalCurves}");
                log.AppendLine($"    Curves quá ngắn: {shortCurves}");
                log.AppendLine($"    Min curve length: {minCurveLength:F6} ft ({minCurveLength * 304.8:F3} mm)");

                // 4. Transform loops và kiểm tra lại
                log.AppendLine($"\n[6] SAU KHI TRANSFORM:");
                IList<CurveLoop> transformedLoops = CoordinateTransformer.TransformCurveLoops(originalLoops, linkTransform);

                for (int i = 0; i < transformedLoops.Count; i++)
                {
                    var loop = transformedLoops[i];
                    log.AppendLine($"    Loop {i + 1}: {loop.NumberOfCurves()} curves");
                    
                    int curveIdx = 0;
                    foreach (Curve curve in loop)
                    {
                        curveIdx++;
                        double len = curve.Length;
                        
                        string status = len < shortCurveTolerance ? " <<< QUÁ NGẮN!" : "";
                        log.AppendLine($"      Curve {curveIdx}: {len:F6} ft ({len * 304.8:F2} mm){status}");
                    }
                }

                // 5. Thử tạo Ceiling
                log.AppendLine($"\n[7] THỬ TẠO CEILING...");
                
                if (shortCurves > 0)
                {
                    log.AppendLine($"    >>> CÓ {shortCurves} CURVES QUÁ NGẮN - REVIT SẼ LỖI! <<<");
                    log.AppendLine($"\n=== GIẢI PHÁP ===");
                    log.AppendLine($"Cần SimplifyCurveLoops để gộp các curves ngắn");
                }

                TaskDialog.Show("Debug Ceiling From Link", log.ToString());

                return Result.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return Result.Cancelled;
            }
            catch (Exception ex)
            {
                TaskDialog.Show("Lỗi Debug", $"{ex.Message}\n\n{ex.StackTrace}");
                return Result.Failed;
            }
        }

        private Face FindBottomFace(Element elem, XYZ point)
        {
            if (elem == null) return null;

            Options geoOpt = new Options
            {
                ComputeReferences = true,
                IncludeNonVisibleObjects = false
            };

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
                    
                    // Chỉ xét face hướng xuống (normal.Z < -0.9)
                    if (pf.FaceNormal.Z > -0.9) continue;
                    
                    // Bỏ qua face nhỏ (< 10 sq ft ~ 1 m²)
                    if (face.Area < 10) continue;

                    try
                    {
                        IntersectionResult result = face.Project(point);
                        if (result != null)
                        {
                            double score = result.Distance;
                            if (score < bestScore)
                            {
                                bestScore = score;
                                bestFace = face;
                            }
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

        private string FormatXYZ(XYZ xyz)
        {
            if (xyz == null) return "null";
            return $"({xyz.X:F3}, {xyz.Y:F3}, {xyz.Z:F3})";
        }
    }

    public class LinkOnlyFilter : ISelectionFilter
    {
        public bool AllowElement(Element elem) => elem is RevitLinkInstance;
        public bool AllowReference(Reference reference, XYZ position) => true;
    }
}
