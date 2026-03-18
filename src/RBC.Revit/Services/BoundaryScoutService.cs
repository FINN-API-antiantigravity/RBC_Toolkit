// RBC_BoundaryScout - Version: V1.0
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using RBC.Revit.Utils;

namespace RBC.Revit.Services
{
    /// <summary>
    /// Service nhận diện biên dạng phòng từ điểm pick
    /// Sử dụng 2 phương pháp: Temporary Room (chính) và Ray-casting (backup)
    /// </summary>
    public class BoundaryScoutService
    {
        private readonly Document _doc;
        private readonly RevitLinkInstance _linkInstance;
        private readonly Transform _linkTransform;

        // Cấu hình Ray-casting
        private const double RAY_LENGTH = 50.0; // feet (~15m)
        private const double Z_OFFSET = -0.5; // ~150mm dưới mặt sàn để tìm tường biên phòng
        private const int DEFAULT_RAY_COUNT = 360; // Mỗi tia 1 độ (để giảm thiểu vạt góc)

        public BoundaryScoutService(Document doc, RevitLinkInstance linkInstance = null)
        {
            _doc = doc;
            _linkInstance = linkInstance;
            _linkTransform = CoordinateTransformer.GetLinkTransform(linkInstance);
        }

        #region Temporary Room Method (Primary)

        /// <summary>
        /// Lấy biên dạng phòng bằng phương pháp tạo Room tạm thời
        /// Đây là phương pháp chính vì tận dụng engine của Revit
        /// </summary>
        public BoundaryResult GetBoundaryFromTemporaryRoom(XYZ pickPoint, double elevation)
        {
            var result = new BoundaryResult();

            try
            {
                // Tìm Level phù hợp
                Level level = FindNearestLevel(elevation);
                if (level == null)
                {
                    result.Message = "Không tìm thấy Level phù hợp.";
                    return result;
                }

                // Điểm tạo Room (trong Host coordinates)
                XYZ roomPoint = new XYZ(pickPoint.X, pickPoint.Y, level.Elevation);
                UV uvPoint = new UV(pickPoint.X, pickPoint.Y);

                using (SubTransaction subTrans = new SubTransaction(_doc))
                {
                    subTrans.Start();

                    try
                    {
                        // Tạo Room tạm thời
                        Room tempRoom = _doc.Create.NewRoom(level, uvPoint);

                        if (tempRoom == null || tempRoom.Area < 0.001)
                        {
                            subTrans.RollBack();
                            result.Message = "Không thể tạo Room tại vị trí này. Có thể vị trí không được bao quanh bởi tường/dầm.";
                            return result;
                        }

                        // Lấy boundary segments
                        SpatialElementBoundaryOptions options = new SpatialElementBoundaryOptions();
                        options.SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish;

                        IList<IList<BoundarySegment>> boundaryLoops = tempRoom.GetBoundarySegments(options);

                        if (boundaryLoops == null || boundaryLoops.Count == 0)
                        {
                            subTrans.RollBack();
                            result.Message = "Không tìm thấy boundary segments cho Room.";
                            return result;
                        }

                        // Chuyển đổi BoundarySegments thành CurveLoops
                        result.OuterLoops = new List<CurveLoop>();
                        result.VoidLoops = new List<CurveLoop>();

                        bool isFirst = true;
                        foreach (IList<BoundarySegment> segmentList in boundaryLoops)
                        {
                            CurveLoop curveLoop = ConvertSegmentsToCurveLoop(segmentList);
                            if (curveLoop != null && curveLoop.GetExactLength() > 0)
                            {
                                if (isFirst)
                                {
                                    result.OuterLoops.Add(curveLoop);
                                    isFirst = false;
                                }
                                else
                                {
                                    // Các loop sau là void (cột, shaft)
                                    result.VoidLoops.Add(curveLoop);
                                }
                            }
                        }

                        result.Success = result.OuterLoops.Count > 0;
                        result.Elevation = elevation;

                        // Xóa Room tạm
                        subTrans.RollBack();
                    }
                    catch
                    {
                        subTrans.RollBack();
                        throw;
                    }
                }
            }
            catch (Exception ex)
            {
                result.Message = $"Lỗi khi tạo Temporary Room: {ex.Message}";
            }

            return result;
        }

        /// <summary>
        /// Chuyển đổi danh sách BoundarySegment thành CurveLoop
        /// </summary>
        private CurveLoop ConvertSegmentsToCurveLoop(IList<BoundarySegment> segments)
        {
            if (segments == null || segments.Count == 0)
                return null;

            CurveLoop loop = new CurveLoop();
            foreach (BoundarySegment segment in segments)
            {
                Curve curve = segment.GetCurve();
                if (curve != null)
                {
                    loop.Append(curve);
                }
            }
            return loop;
        }

        #endregion

        #region Face Topology Method (Primary - Most Accurate)

        /// <summary>
        /// Phương pháp 1 (Deep Research): Lấy biên dạng trực tiếp từ Face Topology
        /// Đây là phương pháp chính xác nhất vì giữ nguyên 100% hình học gốc
        /// </summary>
        /// <param name="face">PlanarFace đã pick</param>
        /// <param name="targetElevation">Cao độ Z để flatten CurveLoop</param>
        /// <returns>BoundaryResult với OuterLoops và VoidLoops</returns>
        public BoundaryResult GetBoundaryFromFaceTopology(PlanarFace face, double targetElevation)
        {
            return GetBoundaryFromFaceTopologyAtPoint(face, targetElevation, null);
        }

        /// <summary>
        /// Lấy biên dạng từ Face Topology tại vị trí cụ thể
        /// Tìm loop CHỨA pickPoint thay vì lấy loop đầu tiên
        /// </summary>
        public BoundaryResult GetBoundaryFromFaceTopologyAtPoint(PlanarFace face, double targetElevation, XYZ pickPoint)
        {
            var result = new BoundaryResult();

            try
            {
                if (face == null)
                {
                    result.Message = "Face không hợp lệ.";
                    return result;
                }

                // 1. Lấy EdgeLoops trực tiếp từ Face topology
                IList<CurveLoop> faceLoops = face.GetEdgesAsCurveLoops();
                
                if (faceLoops == null || faceLoops.Count == 0)
                {
                    result.Message = "Không thể lấy biên dạng từ Face.";
                    return result;
                }

                // 2. Transform từ Link sang Host coordinates (nếu là Link element)
                // và làm sạch CurveLoops
                List<CurveLoop> cleanedLoops = CurveLoopCleaner.CleanAndTransform(
                    faceLoops, 
                    _linkTransform, 
                    targetElevation);

                if (cleanedLoops == null || cleanedLoops.Count == 0)
                {
                    result.Message = "Không thể làm sạch biên dạng Face (có thể do micro-edges).";
                    return result;
                }

                System.Diagnostics.Debug.WriteLine($"[BoundaryScout] Face có {cleanedLoops.Count} loops");

                // 3. Tìm loop CHỨA pickPoint (nếu có pickPoint)
                CurveLoop bestLoop = null;
                if (pickPoint != null)
                {
                    XYZ testPoint = new XYZ(pickPoint.X, pickPoint.Y, targetElevation);
                    
                    foreach (var loop in cleanedLoops)
                    {
                        if (IsPointInsideLoop(loop, testPoint))
                        {
                            bestLoop = loop;
                            System.Diagnostics.Debug.WriteLine($"[BoundaryScout] Tìm thấy loop chứa pickPoint!");
                            break;
                        }
                    }
                    
                    // Nếu không tìm thấy exact match, tìm loop gần nhất
                    if (bestLoop == null)
                    {
                        double minDist = double.MaxValue;
                        foreach (var loop in cleanedLoops)
                        {
                            XYZ center = GetLoopCenter(loop);
                            double dist = center.DistanceTo(testPoint);
                            if (dist < minDist)
                            {
                                minDist = dist;
                                bestLoop = loop;
                            }
                        }
                        System.Diagnostics.Debug.WriteLine($"[BoundaryScout] Không tìm thấy exact match, dùng loop gần nhất (dist={minDist:F2})");
                    }
                }
                
                // Fallback: dùng loop đầu tiên (lớn nhất)
                if (bestLoop == null)
                {
                    bestLoop = cleanedLoops[0];
                }

                result.OuterLoops = new List<CurveLoop> { bestLoop };
                result.VoidLoops = new List<CurveLoop>();
                
                // Void loops = các loop khác nằm trong bestLoop
                foreach (var loop in cleanedLoops)
                {
                    if (loop != bestLoop && IsLoopInsideLoop(loop, bestLoop))
                    {
                        result.VoidLoops.Add(loop);
                    }
                }

                result.Success = true;
                result.Elevation = targetElevation;
                result.Message = $"Đã lấy biên dạng từ Face Topology ({cleanedLoops.Count} loops, 1 selected)";
            }
            catch (Exception ex)
            {
                result.Message = $"Lỗi Face Topology: {ex.Message}";
            }

            return result;
        }

        /// <summary>
        /// Kiểm tra điểm có nằm trong loop không (2D check)
        /// </summary>
        private bool IsPointInsideLoop(CurveLoop loop, XYZ point)
        {
            try
            {
                // Simple bounding box check first
                double minX = double.MaxValue, maxX = double.MinValue;
                double minY = double.MaxValue, maxY = double.MinValue;
                
                foreach (Curve c in loop)
                {
                    XYZ pt = c.GetEndPoint(0);
                    if (pt.X < minX) minX = pt.X;
                    if (pt.X > maxX) maxX = pt.X;
                    if (pt.Y < minY) minY = pt.Y;
                    if (pt.Y > maxY) maxY = pt.Y;
                }
                
                // Point phải nằm trong bounding box
                if (point.X < minX || point.X > maxX || point.Y < minY || point.Y > maxY)
                    return false;
                
                // Ray casting algorithm
                int crossings = 0;
                List<XYZ> vertices = new List<XYZ>();
                foreach (Curve c in loop)
                {
                    vertices.Add(c.GetEndPoint(0));
                }
                
                for (int i = 0; i < vertices.Count; i++)
                {
                    XYZ v1 = vertices[i];
                    XYZ v2 = vertices[(i + 1) % vertices.Count];
                    
                    if ((v1.Y <= point.Y && v2.Y > point.Y) || (v2.Y <= point.Y && v1.Y > point.Y))
                    {
                        double xIntersect = v1.X + (point.Y - v1.Y) / (v2.Y - v1.Y) * (v2.X - v1.X);
                        if (point.X < xIntersect)
                            crossings++;
                    }
                }
                
                return (crossings % 2) == 1;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Lấy tâm của loop
        /// </summary>
        private XYZ GetLoopCenter(CurveLoop loop)
        {
            double sumX = 0, sumY = 0, sumZ = 0;
            int count = 0;
            foreach (Curve c in loop)
            {
                XYZ pt = c.GetEndPoint(0);
                sumX += pt.X;
                sumY += pt.Y;
                sumZ += pt.Z;
                count++;
            }
            return new XYZ(sumX / count, sumY / count, sumZ / count);
        }

        /// <summary>
        /// Kiểm tra loop A có nằm trong loop B không
        /// </summary>
        private bool IsLoopInsideLoop(CurveLoop inner, CurveLoop outer)
        {
            XYZ center = GetLoopCenter(inner);
            return IsPointInsideLoop(outer, center);
        }

        #endregion

        #region Ray-casting Method (Backup)

        /// <summary>
        /// Lấy biên dạng bằng phương pháp bắn tia (backup khi Temporary Room không hoạt động)
        /// </summary>
        public BoundaryResult GetBoundaryFromRayCast(View3D view, XYZ origin, int rayCount = DEFAULT_RAY_COUNT)
        {
            var result = new BoundaryResult();
            result.OuterLoops = new List<CurveLoop>();
            result.VoidLoops = new List<CurveLoop>();
            result.DebugPoints = new List<XYZ>();

            try
            {
                // Điểm gốc bắn tia (offset lên một chút để tránh va chạm sàn)
                XYZ rayOrigin = new XYZ(origin.X, origin.Y, origin.Z + Z_OFFSET);

                // Tạo ReferenceIntersector
                ElementMulticategoryFilter filter = new ElementMulticategoryFilter(
                    new List<BuiltInCategory> 
                    { 
                        BuiltInCategory.OST_Walls,
                        BuiltInCategory.OST_StructuralFraming,
                        BuiltInCategory.OST_StructuralColumns,
                        BuiltInCategory.OST_Floors, // Added Floors
                        BuiltInCategory.OST_GenericModel // Added Generic Models
                    });

                ReferenceIntersector intersector = new ReferenceIntersector(filter, FindReferenceTarget.Face, view);
                intersector.FindReferencesInRevitLinks = true;

                // Bắn tia theo các hướng
                List<XYZ> hitPoints = new List<XYZ>();
                double angleStep = 2 * Math.PI / rayCount;

                for (int i = 0; i < rayCount; i++)
                {
                    double angle = i * angleStep;
                    XYZ direction = new XYZ(Math.Cos(angle), Math.Sin(angle), 0);

                    ReferenceWithContext refWithContext = intersector.FindNearest(rayOrigin, direction);
                    if (refWithContext != null && refWithContext.Proximity < RAY_LENGTH)
                    {
                        XYZ hitPoint = rayOrigin + direction * refWithContext.Proximity;
                        hitPoints.Add(hitPoint);
                        result.DebugPoints.Add(hitPoint);
                        
                        try
                        {
                            result.DebugLines.Add(Line.CreateBound(rayOrigin, hitPoint));
                        }
                        catch {}
                    }
                    else
                    {
                        // Nếu miss, vẽ tia ngắn để biết hướng bắn (optional)
                        // try { result.DebugLines.Add(Line.CreateBound(rayOrigin, rayOrigin + direction * 2.0)); } catch {}
                    }
                }

                if (hitPoints.Count < 3)
                {
                    result.Message = "Không đủ điểm va chạm để tạo biên dạng (cần ít nhất 3 điểm).";
                    return result;
                }

                // Sắp xếp các điểm theo góc từ tâm
                XYZ centroid = GetCentroid(hitPoints);
                hitPoints = hitPoints.OrderBy(p => Math.Atan2(p.Y - centroid.Y, p.X - centroid.X)).ToList();

                // OPTIMIZATION: Simplify points (hợp nhất các điểm thẳng hàng)
                // Giảm số lượng điểm từ 360 xuống các đỉnh quan trọng
                hitPoints = SimplifyPolyline(hitPoints, 0.05); // Tolerance 0.05 feet (~15mm)

                // Tạo CurveLoop từ các điểm
                CurveLoop outerLoop = CreateCurveLoopFromPoints(hitPoints, origin.Z);
                if (outerLoop != null)
                {
                    result.OuterLoops.Add(outerLoop);
                    result.Success = true;
                    result.Elevation = origin.Z;
                }
            }
            catch (Exception ex)
            {
                result.Message = $"Lỗi Ray-casting: {ex.Message}";
            }

            return result;
        }

        /// <summary>
        /// Tạo CurveLoop từ danh sách điểm (đóng thành polygon)
        /// </summary>
        private CurveLoop CreateCurveLoopFromPoints(List<XYZ> points, double z)
        {
            if (points.Count < 3) return null;

            CurveLoop loop = new CurveLoop();

            // Đảm bảo tất cả điểm cùng cao độ
            List<XYZ> flatPoints = points.Select(p => new XYZ(p.X, p.Y, z)).ToList();

            for (int i = 0; i < flatPoints.Count; i++)
            {
                XYZ start = flatPoints[i];
                XYZ end = flatPoints[(i + 1) % flatPoints.Count];

                if (start.DistanceTo(end) > 0.001) // Tránh line có độ dài 0
                {
                    loop.Append(Line.CreateBound(start, end));
                }
            }

            return loop;
        }

        /// <summary>
        /// Tính centroid của tập điểm
        /// </summary>
        private XYZ GetCentroid(List<XYZ> points)
        {
            double sumX = 0, sumY = 0, sumZ = 0;
            foreach (XYZ p in points)
            {
                sumX += p.X;
                sumY += p.Y;
                sumZ += p.Z;
            }
            int count = points.Count;
            return new XYZ(sumX / count, sumY / count, sumZ / count);
        }

        #endregion

        #region Helpers

        /// <summary>
        /// Tìm Level gần nhất với cao độ cho trước
        /// </summary>
        private Level FindNearestLevel(double elevation)
        {
            return new FilteredElementCollector(_doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => Math.Abs(l.Elevation - elevation))
                .FirstOrDefault();
        }

        /// <summary>
        /// Lấy tất cả Levels trong document
        /// </summary>
        public static List<Level> GetAllLevels(Document doc)
        {
            return new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => l.Elevation)
                .ToList();
        }

        /// <summary>
        /// Flatten CurveLoops về cùng một cao độ Z
        /// </summary>
        public static List<CurveLoop> FlattenCurveLoops(IEnumerable<CurveLoop> loops, double targetZ)
        {
            List<CurveLoop> result = new List<CurveLoop>();

            foreach (CurveLoop loop in loops)
            {
                CurveLoop flatLoop = new CurveLoop();
                foreach (Curve curve in loop)
                {
                    XYZ start = curve.GetEndPoint(0);
                    XYZ end = curve.GetEndPoint(1);

                    XYZ flatStart = new XYZ(start.X, start.Y, targetZ);
                    XYZ flatEnd = new XYZ(end.X, end.Y, targetZ);

                    if (flatStart.DistanceTo(flatEnd) > 0.001)
                    {
                        flatLoop.Append(Line.CreateBound(flatStart, flatEnd));
                    }
                }
                if (flatLoop.GetExactLength() > 0)
                {
                    result.Add(flatLoop);
                }
            }

            return result;
        }

        private List<XYZ> SimplifyPolyline(List<XYZ> points, double tolerance)
        {
            if (points.Count < 3) return points;
            
            List<XYZ> simplified = new List<XYZ>(points);
            bool removed = true;
            while (removed)
            {
                removed = false;
                if (simplified.Count < 3) break;
                
                for (int i = 0; i < simplified.Count; i++)
                {
                    XYZ p1 = simplified[(i - 1 + simplified.Count) % simplified.Count];
                    XYZ p2 = simplified[i];
                    XYZ p3 = simplified[(i + 1) % simplified.Count];
                    
                    if (IsCollinear(p1, p2, p3, tolerance))
                    {
                        simplified.RemoveAt(i);
                        removed = true;
                        break; // Restart loop
                    }
                }
            }
            return simplified;
        }

        private bool IsCollinear(XYZ p1, XYZ p2, XYZ p3, double tolerance)
        {
            try
            {
                if (p1.DistanceTo(p3) < tolerance) return true;
                Line line = Line.CreateBound(p1, p3);
                return line.Distance(p2) < tolerance / 10.0; // Stricter tolerance for collinearity
            }
            catch 
            {
                return false;
            }
        }

        #endregion

        #region Obstacle Detection (Columns, Walls, Beams)

        /// <summary>
        /// Thu thập các obstacle (cột/vách/dầm) giao với vùng boundary
        /// Hỗ trợ cả Host và Link documents
        /// </summary>
        /// <param name="pickPoint">Điểm trung tâm</param>
        /// <param name="radius">Bán kính tìm kiếm (feet)</param>
        /// <param name="elevation">Cao độ Z để project footprint</param>
        /// <returns>Danh sách ObstacleInfo với footprint 2D</returns>
        public List<ObstacleInfo> GetObstacleSolidsAtElevation(XYZ pickPoint, double radius, double elevation)
        {
            var obstacles = new List<ObstacleInfo>();
            
            try
            {
                // Tạo Outline quanh pickPoint
                XYZ minPt = new XYZ(pickPoint.X - radius, pickPoint.Y - radius, elevation - 5);
                XYZ maxPt = new XYZ(pickPoint.X + radius, pickPoint.Y + radius, elevation + 5);
                Outline outline = new Outline(minPt, maxPt);

                // Thu thập từ Host
                CollectObstaclesFromDocument(_doc, outline, elevation, Transform.Identity, false, obstacles);

                // Thu thập từ tất cả Links
                var linkInstances = new FilteredElementCollector(_doc)
                    .OfClass(typeof(RevitLinkInstance))
                    .Cast<RevitLinkInstance>();

                foreach (RevitLinkInstance linkInstance in linkInstances)
                {
                    Document linkDoc = linkInstance.GetLinkDocument();
                    if (linkDoc == null) continue;

                    Transform linkTransform = linkInstance.GetTotalTransform();
                    
                    // Transform outline về Link coordinates
                    XYZ linkMinPt = linkTransform.Inverse.OfPoint(minPt);
                    XYZ linkMaxPt = linkTransform.Inverse.OfPoint(maxPt);
                    Outline linkOutline = new Outline(
                        new XYZ(Math.Min(linkMinPt.X, linkMaxPt.X), Math.Min(linkMinPt.Y, linkMaxPt.Y), Math.Min(linkMinPt.Z, linkMaxPt.Z)),
                        new XYZ(Math.Max(linkMinPt.X, linkMaxPt.X), Math.Max(linkMinPt.Y, linkMaxPt.Y), Math.Max(linkMinPt.Z, linkMaxPt.Z))
                    );

                    CollectObstaclesFromDocument(linkDoc, linkOutline, elevation, linkTransform, true, obstacles);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[BoundaryScout] Error collecting obstacles: {ex.Message}");
            }

            return obstacles;
        }

        /// <summary>
        /// Thu thập obstacles từ một Document cụ thể
        /// </summary>
        private void CollectObstaclesFromDocument(
            Document doc, 
            Outline outline, 
            double targetZ,
            Transform transform,
            bool isFromLink,
            List<ObstacleInfo> results)
        {
            try
            {
                BoundingBoxIntersectsFilter bbFilter = new BoundingBoxIntersectsFilter(outline);

                // Categories cần thu thập
                var categories = new List<BuiltInCategory>
                {
                    BuiltInCategory.OST_StructuralColumns,
                    BuiltInCategory.OST_Columns,
                    BuiltInCategory.OST_Walls,
                    BuiltInCategory.OST_StructuralFraming // Dầm
                };

                foreach (var category in categories)
                {
                    var elements = new FilteredElementCollector(doc)
                        .OfCategory(category)
                        .WherePasses(bbFilter)
                        .WhereElementIsNotElementType()
                        .ToElements();

                    foreach (Element elem in elements)
                    {
                        CurveLoop footprint = GetElementFootprint(elem, targetZ, transform);
                        if (footprint != null && footprint.GetExactLength() > 0.01)
                        {
                            results.Add(new ObstacleInfo
                            {
                                FootPrint = footprint,
                                Category = category,
                                IsFromLink = isFromLink,
                                ElementId = elem.Id
                            });
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[BoundaryScout] Error in CollectObstaclesFromDocument: {ex.Message}");
            }
        }

        /// <summary>
        /// Lấy footprint 2D của element tại cao độ targetZ
        /// </summary>
        private CurveLoop GetElementFootprint(Element elem, double targetZ, Transform transform)
        {
            try
            {
                Options geoOpt = new Options { ComputeReferences = false };
                GeometryElement geoElem = elem.get_Geometry(geoOpt);
                if (geoElem == null) return null;

                // Tìm face có normal hướng lên hoặc xuống (horizontal face)
                foreach (GeometryObject gObj in geoElem)
                {
                    CurveLoop footprint = ExtractFootprintFromGeometry(gObj, targetZ, transform);
                    if (footprint != null) return footprint;
                }
            }
            catch { }

            return null;
        }

        /// <summary>
        /// Trích xuất footprint từ geometry object
        /// </summary>
        private CurveLoop ExtractFootprintFromGeometry(GeometryObject gObj, double targetZ, Transform transform)
        {
            if (gObj is Solid solid && solid.Volume > 0)
            {
                // Tìm face horizontal có diện tích lớn nhất
                Face bestFace = null;
                double maxArea = 0;

                foreach (Face face in solid.Faces)
                {
                    if (face is PlanarFace pf)
                    {
                        // Chỉ lấy face horizontal (normal gần Z)
                        double normalZ = Math.Abs(pf.FaceNormal.Z);
                        if (normalZ > 0.9 && face.Area > maxArea)
                        {
                            maxArea = face.Area;
                            bestFace = face;
                        }
                    }
                }

                if (bestFace != null)
                {
                    IList<CurveLoop> loops = bestFace.GetEdgesAsCurveLoops();
                    if (loops.Count > 0)
                    {
                        // Transform và flatten về targetZ
                        CurveLoop loop = loops[0];
                        List<XYZ> points = new List<XYZ>();

                        foreach (Curve c in loop)
                        {
                            XYZ pt = c.GetEndPoint(0);
                            
                            // Transform từ Link sang Host
                            if (transform != null && !transform.IsIdentity)
                            {
                                pt = transform.OfPoint(pt);
                            }
                            
                            // Flatten về targetZ
                            points.Add(new XYZ(pt.X, pt.Y, targetZ));
                        }

                        if (points.Count >= 3)
                        {
                            return CreateLoopFromPoints(points);
                        }
                    }
                }
            }
            else if (gObj is GeometryInstance gi)
            {
                foreach (var subObj in gi.GetInstanceGeometry())
                {
                    CurveLoop result = ExtractFootprintFromGeometry(subObj, targetZ, transform);
                    if (result != null) return result;
                }
            }

            return null;
        }

        /// <summary>
        /// Tạo CurveLoop từ danh sách điểm
        /// </summary>
        private CurveLoop CreateLoopFromPoints(List<XYZ> points)
        {
            if (points.Count < 3) return null;

            try
            {
                CurveLoop loop = new CurveLoop();
                for (int i = 0; i < points.Count; i++)
                {
                    XYZ start = points[i];
                    XYZ end = points[(i + 1) % points.Count];

                    if (start.DistanceTo(end) > 0.001)
                    {
                        loop.Append(Line.CreateBound(start, end));
                    }
                }
                return loop;
            }
            catch
            {
                return null;
            }
        }

        #endregion
    }

    /// <summary>
    /// Kết quả trả về từ BoundaryScoutService
    /// </summary>
    public class BoundaryResult
    {
        /// <summary>
        /// Biên dạng ngoài của phòng
        /// </summary>
        public List<CurveLoop> OuterLoops { get; set; } = new List<CurveLoop>();

        /// <summary>
        /// Các lỗ mở (void) - cột, shaft, hộp kỹ thuật
        /// </summary>
        public List<CurveLoop> VoidLoops { get; set; } = new List<CurveLoop>();

        /// <summary>
        /// Cao độ của biên dạng
        /// </summary>
        public double Elevation { get; set; }

        /// <summary>
        /// Trạng thái thành công
        /// </summary>
        public bool Success { get; set; }

        /// <summary>
        /// Thông báo lỗi hoặc cảnh báo
        /// </summary>
        public string Message { get; set; }

        /// <summary>
        /// Các điểm debug (cho chế độ hiển thị ray)
        /// </summary>
        public List<XYZ> DebugPoints { get; set; } = new List<XYZ>();

        /// <summary>
        /// Các đường ray debug (cho chế độ hiển thị ray)
        /// </summary>
        public List<Line> DebugLines { get; set; } = new List<Line>();

        /// <summary>
        /// Gộp tất cả CurveLoops (outer + void) thành danh sách cho Ceiling.Create
        /// </summary>
        public List<CurveLoop> GetAllLoopsForCeiling()
        {
            List<CurveLoop> allLoops = new List<CurveLoop>();
            allLoops.AddRange(OuterLoops);
            allLoops.AddRange(VoidLoops);
            return allLoops;
        }
    }

    /// <summary>
    /// Thông tin về một obstacle (cột/vách/dầm)
    /// </summary>
    public class ObstacleInfo
    {
        /// <summary>
        /// Thiết diện 2D đã project về mặt phẳng Z
        /// </summary>
        public CurveLoop FootPrint { get; set; }

        /// <summary>
        /// Loại cấu kiện
        /// </summary>
        public BuiltInCategory Category { get; set; }

        /// <summary>
        /// Có phải từ Link file không
        /// </summary>
        public bool IsFromLink { get; set; }

        /// <summary>
        /// ElementId của obstacle
        /// </summary>
        public ElementId ElementId { get; set; }
    }
}
