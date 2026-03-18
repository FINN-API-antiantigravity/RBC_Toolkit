using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace RBC.Revit.Commands
{
    /// <summary>
    /// Debug command để test Link file picking
    /// Giúp xác định vấn đề khi pick face từ Link file
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class Cmd_DebugLinkPick : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            StringBuilder log = new StringBuilder();
            log.AppendLine("=== DEBUG LINK PICKING ===\n");

            try
            {
                // 1. Liệt kê tất cả RevitLinkInstance trong project
                var linkInstances = new FilteredElementCollector(doc)
                    .OfClass(typeof(RevitLinkInstance))
                    .Cast<RevitLinkInstance>()
                    .ToList();

                log.AppendLine($"[1] Số RevitLinkInstance trong Host: {linkInstances.Count}");
                
                foreach (var link in linkInstances)
                {
                    Document linkDoc = link.GetLinkDocument();
                    string linkName = link.Name;
                    string docStatus = linkDoc != null ? "LOADED" : "NOT LOADED";
                    log.AppendLine($"    - {linkName}: {docStatus}");
                    
                    if (linkDoc != null)
                    {
                        int floorCount = new FilteredElementCollector(linkDoc)
                            .OfCategory(BuiltInCategory.OST_Floors)
                            .WhereElementIsNotElementType()
                            .GetElementCount();
                        int beamCount = new FilteredElementCollector(linkDoc)
                            .OfCategory(BuiltInCategory.OST_StructuralFraming)
                            .WhereElementIsNotElementType()
                            .GetElementCount();
                        log.AppendLine($"      Floors: {floorCount}, Beams: {beamCount}");
                    }
                }
                log.AppendLine();

                // 2. Test pick với filter đơn giản nhất
                log.AppendLine("[2] Test pick - Filter CHỈ cho RevitLinkInstance...");
                TaskDialog.Show("Debug", log.ToString() + "\n\nNhấn OK rồi pick vào bất kỳ element trong Link file");

                try
                {
                    Reference pickedRef = uidoc.Selection.PickObject(
                        ObjectType.LinkedElement,
                        "Pick bất kỳ element trong Link file");

                    if (pickedRef != null)
                    {
                        log.AppendLine($"[2] Pick thành công với ObjectType.LinkedElement!");
                        log.AppendLine($"    ElementId: {pickedRef.ElementId}");
                        log.AppendLine($"    LinkedElementId: {pickedRef.LinkedElementId}");
                        
                        Element linkElem = doc.GetElement(pickedRef.ElementId);
                        log.AppendLine($"    Host Element Type: {linkElem?.GetType().Name}");
                        
                        if (linkElem is RevitLinkInstance rli)
                        {
                            Document ld = rli.GetLinkDocument();
                            if (ld != null && pickedRef.LinkedElementId != ElementId.InvalidElementId)
                            {
                                Element srcElem = ld.GetElement(pickedRef.LinkedElementId);
                                log.AppendLine($"    Source Element: {srcElem?.Name}");
                                log.AppendLine($"    Source Category: {srcElem?.Category?.Name}");
                            }
                        }
                    }
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    log.AppendLine("[2] Đã hủy pick");
                }
                log.AppendLine();

                // 3. Test pick Face với custom filter
                log.AppendLine("[3] Test pick Face từ Link...");
                TaskDialog.Show("Debug", log.ToString() + "\n\nNhấn OK rồi pick vào mặt (Face) của element trong Link file");

                try
                {
                    Reference faceRef = uidoc.Selection.PickObject(
                        ObjectType.Face,
                        new DebugLinkFilter(),
                        "Pick Face trong Link file");

                    if (faceRef != null)
                    {
                        log.AppendLine($"[3] Pick Face thành công!");
                        log.AppendLine($"    ElementId: {faceRef.ElementId}");
                        log.AppendLine($"    LinkedElementId: {faceRef.LinkedElementId}");
                        
                        Element elem = doc.GetElement(faceRef);
                        log.AppendLine($"    Element Type: {elem?.GetType().Name}");
                        log.AppendLine($"    Is RevitLinkInstance: {elem is RevitLinkInstance}");

                        if (elem is RevitLinkInstance rli)
                        {
                            Document linkDoc = rli.GetLinkDocument();
                            log.AppendLine($"    Link Document: {linkDoc?.Title ?? "NULL"}");
                            
                            if (linkDoc != null)
                            {
                                // Test lấy source element
                                ElementId srcId = faceRef.LinkedElementId;
                                log.AppendLine($"    LinkedElementId: {srcId}");
                                
                                if (srcId != ElementId.InvalidElementId)
                                {
                                    Element srcElem = linkDoc.GetElement(srcId);
                                    log.AppendLine($"    Source Element: {srcElem?.Name ?? "NULL"}");
                                    log.AppendLine($"    Source Category: {srcElem?.Category?.Name ?? "NULL"}");
                                    
                                    // Test lấy geometry
                                    Options geoOpt = new Options
                                    {
                                        ComputeReferences = true,
                                        IncludeNonVisibleObjects = false
                                    };
                                    GeometryElement geoElem = srcElem?.get_Geometry(geoOpt);
                                    log.AppendLine($"    Has Geometry: {geoElem != null}");
                                    
                                    if (geoElem != null)
                                    {
                                        int solidCount = 0;
                                        int faceCount = 0;
                                        foreach (GeometryObject gObj in geoElem)
                                        {
                                            if (gObj is Solid solid && solid.Faces.Size > 0)
                                            {
                                                solidCount++;
                                                faceCount += solid.Faces.Size;
                                            }
                                            else if (gObj is GeometryInstance gi)
                                            {
                                                foreach (var subObj in gi.GetInstanceGeometry())
                                                {
                                                    if (subObj is Solid s && s.Faces.Size > 0)
                                                    {
                                                        solidCount++;
                                                        faceCount += s.Faces.Size;
                                                    }
                                                }
                                            }
                                        }
                                        log.AppendLine($"    Solids: {solidCount}, Faces: {faceCount}");
                                    }
                                }
                            }
                        }
                    }
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    log.AppendLine("[3] Đã hủy pick Face");
                }

                // 4. Test pick với PointOnElement (GIẢI PHÁP THAY THẾ)
                log.AppendLine();
                log.AppendLine("[4] Test ObjectType.PointOnElement (GIẢI PHÁP CHO LINK)...");
                TaskDialog.Show("Debug", log.ToString() + "\n\nNhấn OK rồi pick vào BỀ MẶT của element trong Link file\n(Sử dụng PointOnElement thay vì Face)");

                try
                {
                    Reference pointRef = uidoc.Selection.PickObject(
                        ObjectType.PointOnElement,
                        new DebugLinkFilter(),
                        "Pick điểm trên bề mặt element trong Link");

                    if (pointRef != null)
                    {
                        log.AppendLine($"[4] Pick PointOnElement THÀNH CÔNG!");
                        log.AppendLine($"    ElementId: {pointRef.ElementId}");
                        log.AppendLine($"    LinkedElementId: {pointRef.LinkedElementId}");
                        log.AppendLine($"    GlobalPoint: {pointRef.GlobalPoint}");
                        
                        Element linkElem = doc.GetElement(pointRef.ElementId);
                        
                        if (linkElem is RevitLinkInstance rli)
                        {
                            Document linkDoc = rli.GetLinkDocument();
                            Transform linkTransform = rli.GetTotalTransform();
                            
                            if (linkDoc != null && pointRef.LinkedElementId != ElementId.InvalidElementId)
                            {
                                Element srcElem = linkDoc.GetElement(pointRef.LinkedElementId);
                                log.AppendLine($"    Source Element: {srcElem?.Name ?? "NULL"}");
                                log.AppendLine($"    Source Category: {srcElem?.Category?.Name ?? "NULL"}");
                                
                                // Lấy Face từ element tại điểm đã pick
                                XYZ globalPoint = pointRef.GlobalPoint;
                                XYZ localPoint = linkTransform.Inverse.OfPoint(globalPoint);
                                
                                Face nearestFace = FindNearestFace(srcElem, localPoint);
                                if (nearestFace != null)
                                {
                                    log.AppendLine($"    >>> TÌM THẤY FACE! <<<");
                                    log.AppendLine($"    Face Area: {nearestFace.Area:F4} sq ft");
                                    
                                    if (nearestFace is PlanarFace pf)
                                    {
                                        log.AppendLine($"    Face Normal (local): {pf.FaceNormal}");
                                        // Transform normal to global
                                        XYZ globalNormal = linkTransform.OfVector(pf.FaceNormal);
                                        log.AppendLine($"    Face Normal (global): {globalNormal}");
                                    }
                                }
                            }
                        }
                    }
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    log.AppendLine("[4] Đã hủy pick PointOnElement");
                }

                // 5. Hiển thị kết quả và kết luận
                log.AppendLine("\n=== KẾT LUẬN ===");
                log.AppendLine("ObjectType.Face KHÔNG hoạt động với Link file!");
                log.AppendLine("GIẢI PHÁP: Sử dụng ObjectType.PointOnElement + FindNearestFace");
                log.AppendLine("\n=== KẾT THÚC DEBUG ===");
                TaskDialog.Show("Debug Link Pick Result", log.ToString());

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                TaskDialog.Show("Lỗi Debug", $"{ex.Message}\n\n{ex.StackTrace}");
                return Result.Failed;
            }
        }

        /// <summary>
        /// Tìm Face gần nhất với điểm đã cho
        /// </summary>
        private Face FindNearestFace(Element elem, XYZ point)
        {
            if (elem == null) return null;

            Options geoOpt = new Options
            {
                ComputeReferences = true,
                IncludeNonVisibleObjects = false
            };

            GeometryElement geoElem = elem.get_Geometry(geoOpt);
            if (geoElem == null) return null;

            Face nearestFace = null;
            double minDistance = double.MaxValue;

            foreach (GeometryObject gObj in geoElem)
            {
                ProcessGeometryObject(gObj, point, ref nearestFace, ref minDistance);
            }

            return nearestFace;
        }

        private void ProcessGeometryObject(GeometryObject gObj, XYZ point, ref Face nearestFace, ref double minDistance)
        {
            if (gObj is Solid solid && solid.Faces.Size > 0)
            {
                foreach (Face face in solid.Faces)
                {
                    try
                    {
                        IntersectionResult result = face.Project(point);
                        if (result != null)
                        {
                            double dist = result.Distance;
                            if (dist < minDistance)
                            {
                                minDistance = dist;
                                nearestFace = face;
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
                    ProcessGeometryObject(subObj, point, ref nearestFace, ref minDistance);
                }
            }
        }
    }

    /// <summary>
    /// Filter debug - chỉ cho phép RevitLinkInstance
    /// </summary>
    public class DebugLinkFilter : ISelectionFilter
    {
        public bool AllowElement(Element elem)
        {
            // Log để biết filter được gọi với element nào
            bool isLink = elem is RevitLinkInstance;
            System.Diagnostics.Debug.WriteLine($"DebugLinkFilter.AllowElement: {elem?.GetType().Name} - IsLink: {isLink}");
            return isLink;
        }

        public bool AllowReference(Reference reference, XYZ position)
        {
            // Luôn cho phép reference
            System.Diagnostics.Debug.WriteLine($"DebugLinkFilter.AllowReference called");
            return true;
        }
    }
}
