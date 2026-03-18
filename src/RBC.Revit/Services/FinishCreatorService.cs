// RBC_FinishCreator - Version: V1.0
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.IFC;
using RBC.Revit.Utils;

namespace RBC.Revit.Services
{
    /// <summary>
    /// Service tạo các cấu kiện hoàn thiện (trần, tường, sàn)
    /// Hỗ trợ 2 mode cho Ceiling: Align-to-Face và Level-Based
    /// </summary>
    public class FinishCreatorService
    {
        private readonly Document _doc;
        
        // Hằng số chuyển đổi
        private const double MM_TO_FEET = 1.0 / 304.8;
        private const double FEET_TO_MM = 304.8;

        public FinishCreatorService(Document doc)
        {
            _doc = doc;
        }

        #region Ceiling Creation

        /// <summary>
        /// MODE 1: Tạo trần align trực tiếp vào mặt đã pick (Lớp trát hoàn thiện)
        /// Cao độ trần = cao độ của Face (không cần chọn Level/Offset)
        /// </summary>
        public FinishResult CreateCeilingAlignToFace(
            List<CurveLoop> boundaryLoops,
            ElementId ceilingTypeId,
            double faceElevation)
        {
            var result = new FinishResult();

            try
            {
                // Validate inputs
                if (boundaryLoops == null || boundaryLoops.Count == 0)
                {
                    result.Message = "Không có biên dạng để tạo trần.";
                    return result;
                }

                CeilingType ceilingType = _doc.GetElement(ceilingTypeId) as CeilingType;
                if (ceilingType == null)
                {
                    result.Message = "Không tìm thấy CeilingType.";
                    return result;
                }

                // Tìm Level gần nhất với cao độ face
                Level level = FindNearestLevel(faceElevation);
                if (level == null)
                {
                    result.Message = "Không tìm thấy Level phù hợp.";
                    return result;
                }

                // Flatten các CurveLoop về cùng cao độ
                List<CurveLoop> flatLoops = BoundaryScoutService.FlattenCurveLoops(boundaryLoops, faceElevation);

                // Tạo Ceiling
                Ceiling ceiling = Ceiling.Create(_doc, flatLoops, ceilingTypeId, level.Id);

                if (ceiling == null)
                {
                    result.Message = "Không thể tạo Ceiling.";
                    return result;
                }

                // Tính độ dày trần để align TOP (Mép trên) vào Face
                double thickness = GetCeilingThickness(ceilingType);
                
                // Set offset từ Level
                // Ceiling grows UP from Reference Level/Offset
                // Start (Bottom) = Target (Top) - Thickness
                double offsetFromLevel = faceElevation - level.Elevation - thickness;
                
                ceiling.get_Parameter(BuiltInParameter.CEILING_HEIGHTABOVELEVEL_PARAM)?.Set(offsetFromLevel);

                result.Success = true;
                result.CreatedElementId = ceiling.Id;
                result.AreaSquareMeters = CalculateArea(flatLoops);
                result.Message = $"Đã tạo trần align-to-face tại cao độ {faceElevation * FEET_TO_MM:F0}mm";
            }
            catch (Exception ex)
            {
                result.Message = $"Lỗi tạo Ceiling (Align-to-Face): {ex.Message}";
            }

            return result;
        }

        /// <summary>
        /// MODE 2: Tạo trần với Level + Offset do người dùng chọn (Trần thạch cao)
        /// </summary>
        public FinishResult CreateCeilingWithLevelOffset(
            List<CurveLoop> boundaryLoops,
            ElementId ceilingTypeId,
            ElementId levelId,
            double offsetFromLevelMm)
        {
            var result = new FinishResult();

            try
            {
                // Validate inputs
                if (boundaryLoops == null || boundaryLoops.Count == 0)
                {
                    result.Message = "Không có biên dạng để tạo trần.";
                    return result;
                }

                CeilingType ceilingType = _doc.GetElement(ceilingTypeId) as CeilingType;
                if (ceilingType == null)
                {
                    result.Message = "Không tìm thấy CeilingType.";
                    return result;
                }

                Level level = _doc.GetElement(levelId) as Level;
                if (level == null)
                {
                    result.Message = "Không tìm thấy Level.";
                    return result;
                }

                // Chuyển offset từ mm sang feet
                double offsetFeet = offsetFromLevelMm * MM_TO_FEET;
                double targetElevation = level.Elevation + offsetFeet;

                // Flatten các CurveLoop về cao độ target
                List<CurveLoop> flatLoops = BoundaryScoutService.FlattenCurveLoops(boundaryLoops, targetElevation);

                // Tạo Ceiling
                Ceiling ceiling = Ceiling.Create(_doc, flatLoops, ceilingTypeId, levelId);

                if (ceiling == null)
                {
                    result.Message = "Không thể tạo Ceiling.";
                    return result;
                }

                // Set offset từ Level
                ceiling.get_Parameter(BuiltInParameter.CEILING_HEIGHTABOVELEVEL_PARAM)?.Set(offsetFeet);

                result.Success = true;
                result.CreatedElementId = ceiling.Id;
                result.AreaSquareMeters = CalculateArea(flatLoops);
                result.Message = $"Đã tạo trần thạch cao tại Level {level.Name}, offset {offsetFromLevelMm:F0}mm";
            }
            catch (Exception ex)
            {
                result.Message = $"Lỗi tạo Ceiling (Level-Based): {ex.Message}";
            }

            return result;
        }

        #endregion

        #region Wall Creation

        /// <summary>
        /// Tạo tường hoàn thiện từ PlanarFace
        /// Logic mới: 
        /// - Cao độ đáy = cao độ đáy face pick
        /// - Cao độ đỉnh = dừng khi gặp vật cản (dầm, sàn giật cấp)
        /// - Tuân thủ Level nghiêm ngặt dựa trên cao độ đáy
        /// - [NEW] Tìm baseLine gần pickPoint nhất thay vì thấp nhất
        /// </summary>
        public FinishResult CreateFinishWall(
            PlanarFace face,
            ElementId wallTypeId,
            ElementId levelId,
            XYZ pickPoint,
            RevitLinkInstance linkInstance = null,
            View3D view3D = null)
        {
            var result = new FinishResult();

            try
            {
                WallType wallType = _doc.GetElement(wallTypeId) as WallType;
                if (wallType == null)
                {
                    result.Message = "Không tìm thấy WallType.";
                    return result;
                }

                // Lấy thông số từ face
                Transform tf = CoordinateTransformer.GetLinkTransform(linkInstance);
                IList<CurveLoop> faceLoops = face.GetEdgesAsCurveLoops();

                // Transform nếu từ Link
                if (linkInstance != null)
                {
                    faceLoops = CoordinateTransformer.TransformCurveLoops(faceLoops, tf);
                }

                // Phân tích face geometry - NEW: Truyền pickPoint để tìm baseLine gần nhất
                var faceAnalysis = AnalyzeFaceGeometry(faceLoops, pickPoint);
                if (!faceAnalysis.IsValid)
                {
                    result.Message = faceAnalysis.ErrorMessage;
                    return result;
                }

                double baseZ = faceAnalysis.MinZ;
                double faceTopZ = faceAnalysis.MaxZ;
                Line baseLine = faceAnalysis.BaseLine;

                // TÌM LEVEL NGHIÊM NGẶT dựa trên cao độ đáy
                Level baseLevel = FindLevelForBaseElevation(baseZ);
                if (baseLevel == null)
                {
                    result.Message = "Không tìm thấy Level phù hợp với cao độ đáy tường.";
                    return result;
                }

                // XÁC ĐỊNH CHIỀU CAO - Dừng khi gặp vật cản
                double effectiveTopZ = faceTopZ;
                if (view3D != null)
                {
                    double obstacleZ = DetectObstacleAbove(baseLine, baseZ, faceTopZ, view3D);
                    if (obstacleZ < faceTopZ)
                    {
                        effectiveTopZ = obstacleZ;
                    }
                }

                double wallHeight = effectiveTopZ - baseZ;
                if (wallHeight < 0.01) // < 3mm
                {
                    result.Message = "Chiều cao tường quá nhỏ (< 3mm).";
                    return result;
                }

                // OFFSET BASELINE: Đảm bảo mặt FINISH (exterior) của Wall align vào Face đã pick
                // [FIX V4] Logic mới:
                // 1. Dùng faceNormal trực tiếp (đây là normal của face user đã pick)
                // 2. Đảm bảo baseLine direction nhất quán với faceNormal
                //    - Wall.Create tạo wall với exterior face ở bên PHẢI của line direction (right-hand rule)
                //    - Nên ta cần điều chỉnh baseLine direction để exterior hướng ra ngoài (theo faceNormal)
                
                // Lấy faceNormal và project xuống XY plane
                XYZ faceNormal = face.FaceNormal;
                if (linkInstance != null)
                {
                    faceNormal = tf.OfVector(faceNormal);
                }
                XYZ faceNormalXY = new XYZ(faceNormal.X, faceNormal.Y, 0);
                if (faceNormalXY.GetLength() < 1e-9)
                {
                    // Face gần như nằm ngang (normal pointing up/down) - không tạo wall đứng được
                    result.Message = "Mặt đã pick không phải mặt đứng.";
                    return result;
                }
                faceNormalXY = faceNormalXY.Normalize();
                
                // [FIX V6] Xác định hướng baseLine cho Wall exterior = faceNormal
                // ===============================================================
                // Revit Wall logic:
                // - Wall EXTERIOR face nằm ở bên PHẢI của line direction (right-hand rule)
                // - Nếu lineDir = North (0,1,0), CrossProduct(BasisZ) = West (-1,0,0)
                // - Vậy LEFT side = CrossProduct(BasisZ), RIGHT side (exterior) = -CrossProduct(BasisZ)
                // 
                // Mục tiêu: Wall exterior hướng theo faceNormal
                // - wallExteriorDir = -perpToBaseLine = -baseLineDir.CrossProduct(BasisZ)
                // - Ta muốn: wallExteriorDir = faceNormalXY
                // - Tức là: -perpToBaseLine = faceNormalXY
                // - Hay: perpToBaseLine = -faceNormalXY
                // - DotProduct(perpToBaseLine, faceNormalXY) < 0 là ĐÚNG hướng
                // - DotProduct(perpToBaseLine, faceNormalXY) > 0 là SAI hướng, cần flip
                
                XYZ baseLineDir = (baseLine.GetEndPoint(1) - baseLine.GetEndPoint(0)).Normalize();
                XYZ perpToBaseLine = baseLineDir.CrossProduct(XYZ.BasisZ); // LEFT side of line
                
                double dotProduct = perpToBaseLine.DotProduct(faceNormalXY);
                
                Line finalBaseLine;
                XYZ wallExteriorDir; // Hướng của wall exterior sau khi xác định
                
                if (dotProduct > 0)
                {
                    // perpToBaseLine cùng hướng faceNormal → wall exterior ngược hướng faceNormal
                    // Cần FLIP baseLine để wall exterior hướng theo faceNormal
                    finalBaseLine = Line.CreateBound(baseLine.GetEndPoint(1), baseLine.GetEndPoint(0));
                    wallExteriorDir = faceNormalXY; // Sau flip, exterior hướng theo faceNormal
                }
                else
                {
                    // perpToBaseLine ngược hướng faceNormal → wall exterior cùng hướng faceNormal ✓
                    finalBaseLine = baseLine;
                    wallExteriorDir = faceNormalXY; // Đã đúng hướng
                }
                
                // Offset baseLine để mặt INTERIOR của wall TRÙNG với face pick
                // ===============================================================
                // User yêu cầu: Mặt trong (interior) của wall chạm vào dầm
                // Face pick là foreground (faceNormal hướng ra ngoài dầm/về phía camera)
                // → Offset centerline = +faceNormal × T/2 (ra ngoài dầm)
                // → Wall interior = centerline - wallExteriorDir × T/2 = face pick ✓
                // → Wall exterior = centerline + wallExteriorDir × T/2 = nằm ngoài dầm
                double wallThickness = wallType.Width;
                XYZ offsetVector = faceNormalXY * (wallThickness / 2.0);  // THEO HƯỚNG faceNormal (ra ngoài)
                Transform offsetTransform = Transform.CreateTranslation(offsetVector);
                Line offsetBaseLine = finalBaseLine.CreateTransformed(offsetTransform) as Line;

                // Tạo Wall với Level đã xác định (sử dụng offsetBaseLine thay vì baseLine)
                Wall wall = Wall.Create(_doc, offsetBaseLine, wallTypeId, baseLevel.Id, wallHeight, 0, false, false);

                if (wall == null)
                {
                    result.Message = "Không thể tạo Wall.";
                    return result;
                }

                // Set Base Offset từ Level
                double baseOffset = baseZ - baseLevel.Elevation;
                wall.get_Parameter(BuiltInParameter.WALL_BASE_OFFSET)?.Set(baseOffset);

                // Đảm bảo Top constraint là Unconnected
                wall.get_Parameter(BuiltInParameter.WALL_HEIGHT_TYPE)?.Set(ElementId.InvalidElementId);

                result.Success = true;
                result.CreatedElementId = wall.Id;
                result.AreaSquareMeters = (offsetBaseLine.Length * wallHeight) * 0.092903; // sq.feet to m²
                result.Message = $"Đã tạo tường hoàn thiện tại Level {baseLevel.Name}, " +
                                 $"cao {wallHeight * FEET_TO_MM:F0}mm, diện tích {result.AreaSquareMeters:F2} m²";
            }
            catch (Exception ex)
            {
                result.Message = $"Lỗi tạo Wall: {ex.Message}";
            }

            return result;
        }

        /// <summary>
        /// Phân tích geometry của Face để lấy thông số
        /// [NEW] Tìm baseLine gần pickPoint nhất thay vì baseLine thấp nhất
        /// </summary>
        private FaceAnalysisResult AnalyzeFaceGeometry(IList<CurveLoop> faceLoops, XYZ pickPoint)
        {
            var result = new FaceAnalysisResult();
            result.MinZ = double.MaxValue;
            result.MaxZ = double.MinValue;

            // Collect all horizontal lines (potential baseLines)
            List<Line> horizontalLines = new List<Line>();

            foreach (CurveLoop loop in faceLoops)
            {
                foreach (Curve curve in loop)
                {
                    XYZ start = curve.GetEndPoint(0);
                    XYZ end = curve.GetEndPoint(1);

                    result.MinZ = Math.Min(result.MinZ, Math.Min(start.Z, end.Z));
                    result.MaxZ = Math.Max(result.MaxZ, Math.Max(start.Z, end.Z));

                    // Tìm đường nằm ngang (horizontal line - potential base line)
                    if (Math.Abs(start.Z - end.Z) < 0.001 && curve is Line line)
                    {
                        horizontalLines.Add(line);
                    }
                }
            }

            // [FIX V2] Tìm baseLine gần pickPoint nhất theo KHOẢNG CÁCH VUÔNG GÓC
            // Thay vì dùng khoảng cách đến midpoint (sai với cấu kiện dài)
            if (pickPoint != null && horizontalLines.Count > 0)
            {
                double minDist = double.MaxValue;
                foreach (Line line in horizontalLines)
                {
                    // Bỏ qua các đường nằm ở đỉnh của Face (gây lỗi chiều cao = 0)
                    if (Math.Abs(line.GetEndPoint(0).Z - result.MaxZ) < 0.005 && horizontalLines.Count > 1) 
                    {
                        continue;
                    }

                    // Tính khoảng cách vuông góc từ pickPoint đến LINE (không phải midpoint)
                    double dist = DistanceToLineSegmentXY(pickPoint, line);
                    
                    if (dist < minDist)
                    {
                        minDist = dist;
                        result.BaseLine = line;
                    }
                }
                
                // Nếu tìm được baseLine gần pickPoint, cập nhật MinZ theo baseLine đó
                if (result.BaseLine != null)
                {
                    result.MinZ = result.BaseLine.GetEndPoint(0).Z;
                }
            }
            else if (horizontalLines.Count > 0)
            {
                // Fallback: Lấy baseLine thấp nhất nếu không có pickPoint
                result.BaseLine = horizontalLines.OrderBy(l => l.GetEndPoint(0).Z).FirstOrDefault();
                if (result.BaseLine != null)
                {
                    result.MinZ = result.BaseLine.GetEndPoint(0).Z;
                }
            }

            if (result.BaseLine == null)
            {
                result.ErrorMessage = "Không tìm thấy đường chân tường.";
            }
            else
            {
                result.IsValid = true;
            }

            return result;
        }

        /// <summary>
        /// Tìm Level phù hợp với cao độ đáy tường
        /// Logic: Chọn Level có cao độ <= baseZ và gần nhất
        /// </summary>
        private Level FindLevelForBaseElevation(double baseZ)
        {
            var levels = new FilteredElementCollector(_doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderByDescending(l => l.Elevation)
                .ToList();

            // Tìm Level có cao độ <= baseZ và gần nhất
            Level bestLevel = null;
            foreach (Level level in levels)
            {
                if (level.Elevation <= baseZ + 0.01) // +3mm tolerance
                {
                    bestLevel = level;
                    break;
                }
            }

            // Nếu không có level nào thấp hơn, lấy level thấp nhất
            if (bestLevel == null && levels.Count > 0)
            {
                bestLevel = levels.Last();
            }

            return bestLevel;
        }

        /// <summary>
        /// Phát hiện vật cản phía trên (dầm, sàn, sàn giật cấp) bằng Ray-trace
        /// Trả về cao độ Z của vật cản nếu tìm thấy, hoặc maxZ nếu không có vật cản
        /// </summary>
        private double DetectObstacleAbove(Line baseLine, double startZ, double maxZ, View3D view3D)
        {
            double lowestObstacle = maxZ;

            try
            {
                // Tạo filter cho các category có thể là vật cản
                ElementMulticategoryFilter obstacleFilter = new ElementMulticategoryFilter(
                    new List<BuiltInCategory>
                    {
                        BuiltInCategory.OST_StructuralFraming,  // Dầm
                        BuiltInCategory.OST_Floors,              // Sàn
                        BuiltInCategory.OST_Ceilings,            // Trần
                        BuiltInCategory.OST_Walls,               // Walls (e.g. headers)
                        BuiltInCategory.OST_StructuralColumns,   // Columns
                        BuiltInCategory.OST_GenericModel        // Generic Models
                    });

                ReferenceIntersector intersector = new ReferenceIntersector(
                    obstacleFilter, 
                    FindReferenceTarget.Face, 
                    view3D);
                intersector.FindReferencesInRevitLinks = true;

                // Lấy 3 điểm dọc theo base line để kiểm tra
                XYZ start = baseLine.GetEndPoint(0);
                XYZ end = baseLine.GetEndPoint(1);
                XYZ mid = baseLine.Evaluate(0.5, true);

                List<XYZ> checkPoints = new List<XYZ> { start, mid, end };
                
                // [FIX] Start raycast from MID-HEIGHT to avoid self-intersection with source element base/details
                double rayStartZ = (startZ + maxZ) / 2.0;

                // Safety fallback: If mid-height is too close to top (very short wall), use small offset from bottom
                if (rayStartZ >= maxZ - 0.01) 
                {
                    rayStartZ = startZ + 0.1; 
                }

                foreach (XYZ pt in checkPoints)
                {
                    XYZ rayOrigin = new XYZ(pt.X, pt.Y, rayStartZ);
                    
                    // Bắn tia lên trên
                    IList<ReferenceWithContext> hits = intersector.Find(rayOrigin, XYZ.BasisZ);
                    
                    foreach (ReferenceWithContext hit in hits)
                    {
                        double hitZ = rayOrigin.Z + hit.Proximity;
                        
                        // Chỉ xét các vật cản trong phạm vi chiều cao tường
                        if (hitZ > startZ && hitZ < lowestObstacle)
                        {
                            lowestObstacle = hitZ;
                        }
                    }
                }
            }
            catch
            {
                // Nếu ray-trace thất bại, giữ nguyên chiều cao face
            }

            return lowestObstacle;
        }

        /// <summary>
        /// Kết quả phân tích Face
        /// </summary>
        private class FaceAnalysisResult
        {
            public double MinZ { get; set; }
            public double MaxZ { get; set; }
            public Line BaseLine { get; set; }
            public bool IsValid { get; set; }
            public string ErrorMessage { get; set; }
        }

        #endregion

        #region Floor Creation

        /// <summary>
        /// Tạo sàn hoàn thiện
        /// </summary>
        public FinishResult CreateFinishFloor(
            List<CurveLoop> boundaryLoops,
            ElementId floorTypeId,
            ElementId levelId)
        {
            var result = new FinishResult();

            try
            {
                if (boundaryLoops == null || boundaryLoops.Count == 0)
                {
                    result.Message = "Không có biên dạng để tạo sàn.";
                    return result;
                }

                FloorType floorType = _doc.GetElement(floorTypeId) as FloorType;
                if (floorType == null)
                {
                    result.Message = "Không tìm thấy FloorType.";
                    return result;
                }

                Level level = _doc.GetElement(levelId) as Level;
                if (level == null)
                {
                    result.Message = "Không tìm thấy Level.";
                    return result;
                }

                // Tạo Floor
                Floor floor = Floor.Create(_doc, boundaryLoops, floorTypeId, levelId);

                if (floor == null)
                {
                    result.Message = "Không thể tạo Floor.";
                    return result;
                }

                result.Success = true;
                result.CreatedElementId = floor.Id;
                result.AreaSquareMeters = CalculateArea(boundaryLoops);
                result.Message = $"Đã tạo sàn hoàn thiện, diện tích {result.AreaSquareMeters:F2} m²";
            }
            catch (Exception ex)
            {
                result.Message = $"Lỗi tạo Floor: {ex.Message}";
            }

            return result;
        }

        #endregion

        #region RBC Parameters

        /// <summary>
        /// Gán các tham số RBC cho element (HAM/DE/THAP, KHU VỰC, VỊ TRÍ, LOẠI PHÒNG)
        /// </summary>
        public void SetRbcParameters(Element element, RbcFinishParameters parameters)
        {
            if (element == null || parameters == null) return;

            SetParameterIfExists(element, "HAM/DE/THAP", parameters.HamDeThap);
            SetParameterIfExists(element, "KHU VUC", parameters.KhuVuc);
            SetParameterIfExists(element, "VI TRI", parameters.ViTri);
            SetParameterIfExists(element, "LOAI PHONG", parameters.LoaiPhong);
        }

        private void SetParameterIfExists(Element element, string paramName, string value)
        {
            if (string.IsNullOrEmpty(value)) return;

            Parameter param = element.LookupParameter(paramName);
            if (param != null && !param.IsReadOnly)
            {
                param.Set(value);
            }
        }

        #endregion

        #region Helpers

        /// <summary>
        /// Tìm Level gần nhất với cao độ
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
        /// Tính diện tích từ CurveLoops (đơn vị m²)
        /// </summary>
        private double CalculateArea(List<CurveLoop> loops)
        {
            if (loops == null || loops.Count == 0) return 0;

            double totalAreaSqFeet = 0;
            foreach (CurveLoop loop in loops)
            {
                // Sử dụng shoelace formula cho polygon
                double area = 0;
                foreach (Curve curve in loop)
                {
                    XYZ p1 = curve.GetEndPoint(0);
                    XYZ p2 = curve.GetEndPoint(1);
                    area += (p1.X * p2.Y - p2.X * p1.Y);
                }
                totalAreaSqFeet += Math.Abs(area) / 2.0;
            }

            // Chuyển từ sq.feet sang m²
            return totalAreaSqFeet * 0.092903;
        }

        /// <summary>
        /// Lấy tất cả CeilingTypes có prefix "01."
        /// </summary>
        public List<CeilingType> GetRbcCeilingTypes()
        {
            return new FilteredElementCollector(_doc)
                .OfClass(typeof(CeilingType))
                .Cast<CeilingType>()
                .Where(ct => ct.Name.StartsWith("01."))
                .OrderBy(ct => ct.Name)
                .ToList();
        }

        /// <summary>
        /// Lấy tất cả WallTypes có prefix "01."
        /// </summary>
        public List<WallType> GetRbcWallTypes()
        {
            return new FilteredElementCollector(_doc)
                .OfClass(typeof(WallType))
                .Cast<WallType>()
                .Where(wt => wt.Name.StartsWith("01.") && wt.Kind == WallKind.Basic)
                .OrderBy(wt => wt.Name)
                .ToList();
        }

        /// <summary>
        /// Lấy tất cả FloorTypes có prefix "01."
        /// </summary>
        public List<FloorType> GetRbcFloorTypes()
        {
            return new FilteredElementCollector(_doc)
                .OfClass(typeof(FloorType))
                .Cast<FloorType>()
                .Where(ft => ft.Name.StartsWith("01."))
                .OrderBy(ft => ft.Name)
                .ToList();
        }

        /// <summary>
        /// Lấy tất cả Levels
        /// </summary>
        public List<Level> GetAllLevels()
        {
            return new FilteredElementCollector(_doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => l.Elevation)
                .ToList();
        }

        /// <summary>
        /// Tính khoảng cách vuông góc từ điểm đến đoạn thẳng (chỉ xét mặt phẳng XY)
        /// </summary>
        private double DistanceToLineSegmentXY(XYZ point, Line line)
        {
            XYZ a = line.GetEndPoint(0);
            XYZ b = line.GetEndPoint(1);
            
            // Project point onto XY plane
            XYZ p = new XYZ(point.X, point.Y, 0);
            XYZ p1 = new XYZ(a.X, a.Y, 0);
            XYZ p2 = new XYZ(b.X, b.Y, 0);
            
            XYZ ab = p2 - p1;
            double abLen = ab.GetLength();
            if (abLen < 1e-9) return p.DistanceTo(p1);
            
            // Parameter t for projection onto line
            double t = (p - p1).DotProduct(ab) / (abLen * abLen);
            
            // Clamp t to [0,1] to stay within segment
            t = Math.Max(0, Math.Min(1, t));
            
            // Closest point on segment
            XYZ closest = p1 + t * ab;
            return p.DistanceTo(closest);
        }

        private double GetCeilingThickness(CeilingType type)
        {
            try
            {
                CompoundStructure structure = type.GetCompoundStructure();
                if (structure != null)
                {
                    return structure.GetWidth();
                }
            }
            catch { }
            return 0;
        }

        #endregion
    }

    /// <summary>
    /// Tham số RBC cho cấu kiện hoàn thiện
    /// </summary>
    public class RbcFinishParameters
    {
        public string HamDeThap { get; set; }
        public string KhuVuc { get; set; }
        public string ViTri { get; set; }
        public string LoaiPhong { get; set; }
    }

    /// <summary>
    /// Kết quả tạo cấu kiện hoàn thiện
    /// </summary>
    public class FinishResult
    {
        public bool Success { get; set; }
        public ElementId CreatedElementId { get; set; }
        public double AreaSquareMeters { get; set; }
        public string Message { get; set; }
    }
}
