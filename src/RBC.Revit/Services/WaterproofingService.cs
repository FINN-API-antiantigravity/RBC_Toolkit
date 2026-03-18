using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace RBC.Revit.Services
{
    /// <summary>
    /// Service xử lý tạo lớp chống thấm từ bề mặt được chọn
    /// Phiên bản 2: Sử dụng Wall/Floor hệ thống thay vì DirectShape
    /// </summary>
    public class WaterproofingService
    {
        private readonly Document _doc;
        private readonly UIDocument _uidoc;

        // Cấu hình mặc định
        private const double DEFAULT_THICKNESS_MM = 10.0;
        private const string WALL_TYPE_NAME = "RBC_Chống thấm 10mm";
        private const string FLOOR_TYPE_NAME = "RBC_Chống thấm 10mm";

        public WaterproofingService(UIDocument uidoc)
        {
            _uidoc = uidoc;
            _doc = uidoc.Document;
        }

        /// <summary>
        /// Cho phép người dùng chọn bề mặt phẳng
        /// </summary>
        public Reference PickPlanarFace()
        {
            try
            {
                return _uidoc.Selection.PickObject(
                    ObjectType.Face,
                    new PlanarFaceSelectionFilter(_doc),
                    "Chọn bề mặt phẳng để tạo lớp chống thấm"
                );
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return null;
            }
        }

        /// <summary>
        /// Cho phép người dùng chọn nhiều đối tượng để tạo chống thấm mặt bên
        /// </summary>
        public IList<Element> PickMultipleElements()
        {
            try
            {
                var refs = _uidoc.Selection.PickObjects(
                    ObjectType.Element,
                    new StructuralElementFilter(_doc),
                    "Chọn các đối tượng (móng, cột, dầm...) để tạo chống thấm mặt bên"
                );
                return refs.Select(r => _doc.GetElement(r)).ToList();
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return new List<Element>();
            }
        }

        /// <summary>
        /// Tạo tường chống thấm với options tuỳ chỉnh (WallType, chiều cao)
        /// LUÔN tạo Wall, KHÔNG dùng DirectShape
        /// </summary>
        public WaterproofingResult CreateWaterproofingWallWithOptions(
            PlanarFace face, 
            Element hostElement, 
            ElementId wallTypeId,
            double heightMm,       // Chiều cao mm, 0 = dùng chiều cao face
            bool useFaceHeight)    // True = dùng chiều cao face
        {
            var result = new WaterproofingResult();

            try
            {
                // 1. Tìm hoặc tạo WallType
                WallType wallType = _doc.GetElement(wallTypeId) as WallType;
                if (wallType == null)
                {
                    wallType = GetOrCreateWallType();
                }
                if (wallType == null)
                {
                    result.Success = false;
                    result.Message = "Không thể tạo WallType chống thấm.";
                    return result;
                }

                // 2. Lấy các cạnh của face
                IList<CurveLoop> loops = face.GetEdgesAsCurveLoops();
                if (loops.Count == 0)
                {
                    result.Success = false;
                    result.Message = "Không thể lấy biên dạng mặt đứng.";
                    return result;
                }

                // 3. Thu thập tất cả điểm và tính minZ, maxZ
                var allPoints = new List<XYZ>();
                double minZ = double.MaxValue;
                double maxZ = double.MinValue;

                foreach (CurveLoop loop in loops)
                {
                    foreach (Curve curve in loop)
                    {
                        XYZ pt = curve.GetEndPoint(0);
                        allPoints.Add(pt);
                        minZ = Math.Min(minZ, pt.Z);
                        maxZ = Math.Max(maxZ, pt.Z);
                    }
                }

                if (allPoints.Count < 2)
                {
                    result.Success = false;
                    result.Message = "Không đủ điểm để tạo tường.";
                    return result;
                }

                // 4. Xác định chiều cao
                double faceHeight = maxZ - minZ;
                double wallHeight;
                
                if (useFaceHeight || heightMm <= 0)
                {
                    wallHeight = faceHeight;
                }
                else
                {
                    wallHeight = UnitUtils.ConvertToInternalUnits(heightMm, UnitTypeId.Millimeters);
                }

                if (wallHeight < 0.01)
                {
                    result.Success = false;
                    result.Message = "Chiều cao quá nhỏ.";
                    return result;
                }

                // 5. Tính direction của face (vuông góc với normal)
                XYZ faceNormal = face.FaceNormal;
                XYZ faceDirection = new XYZ(-faceNormal.Y, faceNormal.X, 0).Normalize();

                // 6. Project tất cả điểm lên faceDirection để tìm chiều rộng
                double minProj = double.MaxValue;
                double maxProj = double.MinValue;
                XYZ centerPoint = face.Origin;

                foreach (XYZ pt in allPoints)
                {
                    XYZ relative = pt - centerPoint;
                    double proj = relative.DotProduct(faceDirection);
                    minProj = Math.Min(minProj, proj);
                    maxProj = Math.Max(maxProj, proj);
                }

                double faceWidth = maxProj - minProj;
                if (faceWidth < 0.01)
                {
                    faceWidth = 1.0; // Fallback
                }

                // 7. Tạo đường cơ sở tại minZ
                XYZ startPt = new XYZ(centerPoint.X + faceDirection.X * minProj, 
                                       centerPoint.Y + faceDirection.Y * minProj, 
                                       minZ);
                XYZ endPt = new XYZ(centerPoint.X + faceDirection.X * maxProj, 
                                     centerPoint.Y + faceDirection.Y * maxProj, 
                                     minZ);

                Line baseLine = Line.CreateBound(startPt, endPt);

                // 8. Tìm Level gần nhất
                Level baseLevel = GetNearestLevel(minZ);
                if (baseLevel == null)
                {
                    result.Success = false;
                    result.Message = "Không tìm thấy Level phù hợp.";
                    return result;
                }

                double baseOffset = minZ - baseLevel.Elevation;

                // 9. Offset đường base theo normal
                double wallThickness = wallType.Width;
                XYZ offsetDir = new XYZ(faceNormal.X, faceNormal.Y, 0).Normalize();
                Transform offsetTransform = Transform.CreateTranslation(offsetDir * (wallThickness / 2.0));
                Line offsetLine = baseLine.CreateTransformed(offsetTransform) as Line;

                // 10. Tạo Wall
                Wall newWall = Wall.Create(_doc, offsetLine, wallType.Id, baseLevel.Id, wallHeight, baseOffset, false, false);

                // 11. Tính diện tích
                double areaSquareMeters = UnitUtils.ConvertFromInternalUnits(
                    offsetLine.Length * wallHeight, UnitTypeId.SquareMeters);
                result.AreaSquareMeters = areaSquareMeters;

                // 12. Gán comment
                Parameter comments = newWall.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
                if (comments != null && !comments.IsReadOnly)
                {
                    comments.Set($"Chống thấm ({hostElement.Category?.Name}) - {areaSquareMeters:F2} m²");
                }

                result.Success = true;
                result.ElementId = newWall.Id;
                result.ElementType = "Wall";
                result.Message = $"Đã tạo tường: {areaSquareMeters:F2} m²";
                return result;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Message = $"Lỗi tạo tường: {ex.Message}";
                return result;
            }
        }

        /// <summary>
        /// Tạo tường chống thấm với chiều cao và cao độ đáy cố định
        /// LUÔN tạo Wall cho mặt phẳng, KHÔNG dùng DirectShape
        /// </summary>
        public WaterproofingResult CreateWaterproofingWallWithFixedParams(
            PlanarFace face, 
            Element hostElement, 
            ElementId wallTypeId,
            double heightFeet,      // Chiều cao cố định (internal units)
            double baseZFeet)       // Cao độ đáy cố định (internal units)
        {
            var result = new WaterproofingResult();

            try
            {
                // Tìm hoặc tạo WallType
                WallType wallType = _doc.GetElement(wallTypeId) as WallType;
                if (wallType == null)
                {
                    wallType = GetOrCreateWallType();
                }
                if (wallType == null)
                {
                    result.Success = false;
                    result.Message = "Không thể tạo WallType chống thấm.";
                    return result;
                }

                // Tìm Level gần nhất
                Level baseLevel = GetNearestLevel(baseZFeet);
                if (baseLevel == null)
                {
                    result.Success = false;
                    result.Message = "Không tìm thấy Level phù hợp.";
                    return result;
                }

                double baseOffset = baseZFeet - baseLevel.Elevation;

                // Lấy các cạnh của face để tính đường base
                IList<CurveLoop> loops = face.GetEdgesAsCurveLoops();
                if (loops.Count == 0)
                {
                    result.Success = false;
                    result.Message = "Không thể lấy biên dạng mặt đứng.";
                    return result;
                }

                // Tìm TẤT CẢ các điểm và xác định bounding box 2D
                var allPoints = new List<XYZ>();
                foreach (CurveLoop loop in loops)
                {
                    foreach (Curve curve in loop)
                    {
                        allPoints.Add(curve.GetEndPoint(0));
                    }
                }

                if (allPoints.Count < 2)
                {
                    result.Success = false;
                    result.Message = "Không đủ điểm để tạo tường.";
                    return result;
                }

                // Tính center và direction của face
                XYZ faceNormal = face.FaceNormal;
                XYZ faceDirection = new XYZ(-faceNormal.Y, faceNormal.X, 0).Normalize(); // Vuông góc với normal

                // Project tất cả điểm lên faceDirection để tìm min/max
                double minProj = double.MaxValue;
                double maxProj = double.MinValue;
                XYZ centerPoint = face.Origin;

                foreach (XYZ pt in allPoints)
                {
                    XYZ relative = pt - centerPoint;
                    double proj = relative.DotProduct(faceDirection);
                    minProj = Math.Min(minProj, proj);
                    maxProj = Math.Max(maxProj, proj);
                }

                double faceWidth = maxProj - minProj;
                if (faceWidth < 0.01)
                {
                    faceWidth = 1.0; // Fallback min width
                }

                // Tạo đường cơ sở ở cao độ baseZFeet
                XYZ startPt = new XYZ(centerPoint.X + faceDirection.X * minProj, 
                                       centerPoint.Y + faceDirection.Y * minProj, 
                                       baseZFeet);
                XYZ endPt = new XYZ(centerPoint.X + faceDirection.X * maxProj, 
                                     centerPoint.Y + faceDirection.Y * maxProj, 
                                     baseZFeet);

                Line baseLine = Line.CreateBound(startPt, endPt);

                // Offset theo normal
                double wallThickness = wallType.Width;
                XYZ offsetDir = new XYZ(faceNormal.X, faceNormal.Y, 0).Normalize();
                Transform offsetTransform = Transform.CreateTranslation(offsetDir * (wallThickness / 2.0));
                Line offsetLine = baseLine.CreateTransformed(offsetTransform) as Line;

                // Tạo Wall
                Wall newWall = Wall.Create(_doc, offsetLine, wallType.Id, baseLevel.Id, heightFeet, baseOffset, false, false);

                // Tính diện tích
                double areaSquareMeters = UnitUtils.ConvertFromInternalUnits(
                    offsetLine.Length * heightFeet, UnitTypeId.SquareMeters);
                result.AreaSquareMeters = areaSquareMeters;

                // Gán comment
                Parameter comments = newWall.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
                if (comments != null && !comments.IsReadOnly)
                {
                    comments.Set($"Chống thấm ({hostElement.Category?.Name}) - {areaSquareMeters:F2} m²");
                }

                result.Success = true;
                result.ElementId = newWall.Id;
                result.ElementType = "Wall";
                result.Message = $"Đã tạo tường: {areaSquareMeters:F2} m²";
                return result;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Message = $"Lỗi tạo tường: {ex.Message}";
                return result;
            }
        }

        /// <summary>
        /// Tạo DirectShape với chiều cao và cao độ đáy cố định
        /// </summary>
        private WaterproofingResult CreateWaterproofingDirectShapeWithFixedParams(
            PlanarFace face, 
            Element hostElement, 
            ElementId wallTypeId,
            double heightFeet,
            double baseZFeet)
        {
            var result = new WaterproofingResult();

            try
            {
                // Lấy các cạnh của face để tính chiều rộng
                IList<CurveLoop> loops = face.GetEdgesAsCurveLoops();
                if (loops.Count == 0)
                {
                    result.Success = false;
                    result.Message = "Không thể lấy biên dạng.";
                    return result;
                }

                // Tìm chiều rộng từ đường ngang
                double width = 0;
                foreach (Curve curve in loops[0])
                {
                    XYZ start = curve.GetEndPoint(0);
                    XYZ end = curve.GetEndPoint(1);
                    if (Math.Abs(start.Z - end.Z) < 0.01)
                    {
                        width = Math.Max(width, curve.Length);
                    }
                }
                if (width < 0.01)
                {
                    width = Math.Sqrt(face.Area); // Fallback
                }

                XYZ normal = face.FaceNormal;
                WallType wallType = _doc.GetElement(wallTypeId) as WallType;
                double thickness = wallType?.Width ?? UnitUtils.ConvertToInternalUnits(DEFAULT_THICKNESS_MM, UnitTypeId.Millimeters);

                // Tạo profile hình chữ nhật với chiều cao và cao độ cố định
                XYZ origin = face.Origin;
                XYZ p1 = new XYZ(origin.X - width/2, origin.Y, baseZFeet);
                XYZ p2 = new XYZ(origin.X + width/2, origin.Y, baseZFeet);
                XYZ p3 = new XYZ(origin.X + width/2, origin.Y, baseZFeet + heightFeet);
                XYZ p4 = new XYZ(origin.X - width/2, origin.Y, baseZFeet + heightFeet);
                
                // Tạo CurveLoop
                var rectangleLoop = new CurveLoop();
                rectangleLoop.Append(Line.CreateBound(p1, p2));
                rectangleLoop.Append(Line.CreateBound(p2, p3));
                rectangleLoop.Append(Line.CreateBound(p3, p4));
                rectangleLoop.Append(Line.CreateBound(p4, p1));

                var profileLoops = new List<CurveLoop> { rectangleLoop };

                Solid waterproofingSolid = GeometryCreationUtilities.CreateExtrusionGeometry(
                    profileLoops, normal, thickness);

                if (waterproofingSolid == null || waterproofingSolid.Volume < 0.0001)
                {
                    result.Success = false;
                    result.Message = "Không thể tạo geometry.";
                    return result;
                }

                DirectShape ds = DirectShape.CreateElement(_doc, new ElementId(BuiltInCategory.OST_Walls));
                ds.SetShape(new GeometryObject[] { waterproofingSolid });
                ds.SetName($"RBC_Chống thấm ({hostElement.Category?.Name})");

                double areaSquareMeters = UnitUtils.ConvertFromInternalUnits(width * heightFeet, UnitTypeId.SquareMeters);

                Parameter comments = ds.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
                if (comments != null && !comments.IsReadOnly)
                {
                    comments.Set($"Chống thấm ({hostElement.Category?.Name}) - {areaSquareMeters:F2} m²");
                }

                result.Success = true;
                result.ElementId = ds.Id;
                result.ElementType = "DirectShape";
                result.AreaSquareMeters = areaSquareMeters;
                result.Message = $"Đã tạo chống thấm: {areaSquareMeters:F2} m²";
                return result;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Message = $"Lỗi DirectShape: {ex.Message}";
                return result;
            }
        }

        /// <summary>
        /// Tạo DirectShape với WallType ID chỉ định, hỗ trợ chiều cao tuỳ chỉnh
        /// </summary>
        private WaterproofingResult CreateWaterproofingDirectShapeFromFaceWithType(
            PlanarFace face, 
            Element hostElement, 
            ElementId wallTypeId,
            double heightMm = 0,
            bool useFaceHeight = true)
        {
            var result = new WaterproofingResult();

            try
            {
                IList<CurveLoop> loops = face.GetEdgesAsCurveLoops();
                if (loops.Count == 0)
                {
                    result.Success = false;
                    result.Message = "Không thể lấy biên dạng.";
                    return result;
                }

                XYZ normal = face.FaceNormal;
                WallType wallType = _doc.GetElement(wallTypeId) as WallType;
                double thickness = wallType?.Width ?? UnitUtils.ConvertToInternalUnits(DEFAULT_THICKNESS_MM, UnitTypeId.Millimeters);

                // Tính toán chiều cao nếu cần cắt
                IList<CurveLoop> finalLoops = loops;
                double areaSquareFeet = face.Area;

                if (!useFaceHeight && heightMm > 0)
                {
                    // Cần cắt theo chiều cao - tìm minZ và maxZ
                    double minZ = double.MaxValue;
                    double maxZ = double.MinValue;
                    
                    foreach (CurveLoop loop in loops)
                    {
                        foreach (Curve curve in loop)
                        {
                            XYZ start = curve.GetEndPoint(0);
                            XYZ end = curve.GetEndPoint(1);
                            minZ = Math.Min(minZ, Math.Min(start.Z, end.Z));
                            maxZ = Math.Max(maxZ, Math.Max(start.Z, end.Z));
                        }
                    }

                    double faceHeight = maxZ - minZ;
                    double targetHeightFeet = UnitUtils.ConvertToInternalUnits(heightMm, UnitTypeId.Millimeters);
                    
                    if (targetHeightFeet < faceHeight)
                    {
                        // Tạo loops mới với chiều cao cắt
                        double newMaxZ = minZ + targetHeightFeet;
                        
                        // Tạo solid từ face gốc, sau đó sẽ tính area theo tỷ lệ
                        areaSquareFeet = face.Area * (targetHeightFeet / faceHeight);
                    }
                }

                double areaSquareMeters = UnitUtils.ConvertFromInternalUnits(areaSquareFeet, UnitTypeId.SquareMeters);

                Solid waterproofingSolid = GeometryCreationUtilities.CreateExtrusionGeometry(
                    finalLoops, normal, thickness);

                if (waterproofingSolid == null || waterproofingSolid.Volume < 0.0001)
                {
                    result.Success = false;
                    result.Message = "Không thể tạo geometry.";
                    return result;
                }

                DirectShape ds = DirectShape.CreateElement(_doc, new ElementId(BuiltInCategory.OST_Walls));
                ds.SetShape(new GeometryObject[] { waterproofingSolid });
                ds.SetName($"RBC_Chống thấm ({hostElement.Category?.Name})");

                Parameter comments = ds.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
                if (comments != null && !comments.IsReadOnly)
                {
                    comments.Set($"Chống thấm ({hostElement.Category?.Name}) - {areaSquareMeters:F2} m²");
                }

                result.Success = true;
                result.ElementId = ds.Id;
                result.ElementType = "DirectShape";
                result.AreaSquareMeters = areaSquareMeters;
                result.Message = $"Đã tạo chống thấm: {areaSquareMeters:F2} m²";
                return result;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Message = $"Lỗi DirectShape: {ex.Message}";
                return result;
            }
        }

        /// <summary>
        /// Tạo chống thấm hàng loạt cho tất cả mặt bên của các đối tượng
        /// Bỏ qua các mặt tiếp giáp với đối tượng khác để tránh trùng diện tích
        /// </summary>
        public BatchWaterproofingResult CreateBatchWaterproofing(IList<Element> elements)
        {
            // Gọi method mới với options mặc định (chỉ mặt bên)
            var options = new BatchWaterproofingOptions
            {
                CreateSideWaterproofing = true,
                CreateBottomWaterproofing = false
            };
            return CreateBatchWaterproofingWithOptions(elements, options);
        }

        /// <summary>
        /// Tạo chống thấm hàng loạt với options (mặt bên + mặt đáy)
        /// </summary>
        public BatchWaterproofingResult CreateBatchWaterproofingWithOptions(IList<Element> elements, BatchWaterproofingOptions options)
        {
            var result = new BatchWaterproofingResult();
            
            // Đảm bảo có WallType và FloorType trước
            WallType wallType = null;
            FloorType floorType = null;

            if (options.CreateSideWaterproofing)
            {
                wallType = GetOrCreateWallType();
                if (wallType == null)
                {
                    result.Success = false;
                    result.Message = "Không thể tạo WallType chống thấm.";
                    return result;
                }
            }

            if (options.CreateBottomWaterproofing)
            {
                floorType = GetOrCreateFloorType();
                if (floorType == null)
                {
                    result.Success = false;
                    result.Message = "Không thể tạo FloorType chống thấm.";
                    return result;
                }
            }

            // Lấy danh sách ElementId để kiểm tra tiếp giáp
            var elementIds = new HashSet<ElementId>(elements.Select(e => e.Id));

            foreach (var element in elements)
            {
                try
                {
                    // XỬ LÝ MẶT BÊN (Tường)
                    if (options.CreateSideWaterproofing)
                    {
                        var verticalFaces = GetVerticalFaces(element);
                        
                        foreach (var face in verticalFaces)
                        {
                            if (IsFaceAdjacentToOtherElement(face, element, elementIds))
                            {
                                result.SkippedAdjacentFaces++;
                                continue;
                            }

                            if (HasExistingWaterproofingWall(face))
                            {
                                result.SkippedExistingWalls++;
                                continue;
                            }

                            var wallResult = CreateWaterproofingWallFromFace(face, element);
                            if (wallResult.Success)
                            {
                                result.WallsCreated++;
                                result.TotalWallArea += wallResult.AreaSquareMeters;
                            }
                            else
                            {
                                result.FailedFaces++;
                            }
                        }
                    }

                    // XỬ LÝ MẶT ĐÁY (Sàn)
                    if (options.CreateBottomWaterproofing)
                    {
                        var bottomFaces = GetBottomHorizontalFaces(element);
                        
                        foreach (var face in bottomFaces)
                        {
                            // Kiểm tra đã có sàn chống thấm chưa
                            if (HasExistingWaterproofingFloor(face))
                            {
                                result.SkippedExistingFloors++;
                                continue;
                            }

                            var floorResult = CreateWaterproofingFloorFromBottomFace(face, element);
                            if (floorResult.Success)
                            {
                                result.FloorsCreated++;
                                result.TotalFloorArea += floorResult.AreaSquareMeters;
                            }
                            else
                            {
                                result.FailedFaces++;
                            }
                        }
                    }
                    
                    result.ElementsProcessed++;
                }
                catch
                {
                    result.FailedElements++;
                }
            }

            result.Success = result.WallsCreated > 0 || result.FloorsCreated > 0 || 
                            result.SkippedExistingWalls > 0 || result.SkippedExistingFloors > 0;
            
            // Tạo message
            var msgParts = new List<string>();
            msgParts.Add($"Đã xử lý {result.ElementsProcessed} đối tượng");
            
            if (result.WallsCreated > 0)
                msgParts.Add($"tạo {result.WallsCreated} tường ({result.TotalWallArea:F2} m²)");
            if (result.FloorsCreated > 0)
                msgParts.Add($"tạo {result.FloorsCreated} sàn ({result.TotalFloorArea:F2} m²)");
            
            result.Message = string.Join(", ", msgParts);
            
            if (result.SkippedAdjacentFaces > 0)
                result.Message += $" | Bỏ qua: {result.SkippedAdjacentFaces} mặt tiếp giáp";
            if (result.SkippedExistingWalls > 0 || result.SkippedExistingFloors > 0)
                result.Message += $" | Đã có: {result.SkippedExistingWalls} tường, {result.SkippedExistingFloors} sàn";
            if (result.FailedFaces > 0 || result.FailedElements > 0)
                result.Message += $" | Lỗi: {result.FailedFaces} mặt, {result.FailedElements} đối tượng";

            return result;
        }


        /// <summary>
        /// Lấy tất cả mặt đứng (vertical faces) của một element
        /// </summary>
        private List<PlanarFace> GetVerticalFaces(Element element)
        {
            var verticalFaces = new List<PlanarFace>();
            
            Options options = new Options
            {
                ComputeReferences = true,
                IncludeNonVisibleObjects = false,
                DetailLevel = ViewDetailLevel.Fine
            };

            GeometryElement geomElement = element.get_Geometry(options);
            if (geomElement == null) return verticalFaces;

            foreach (GeometryObject geomObj in geomElement)
            {
                // Xử lý Solid trực tiếp
                if (geomObj is Solid solid && solid.Faces.Size > 0)
                {
                    ExtractVerticalFacesFromSolid(solid, verticalFaces);
                }
                // Xử lý GeometryInstance (cho Family instances)
                else if (geomObj is GeometryInstance geomInstance)
                {
                    GeometryElement instGeom = geomInstance.GetInstanceGeometry();
                    foreach (GeometryObject instObj in instGeom)
                    {
                        if (instObj is Solid instSolid && instSolid.Faces.Size > 0)
                        {
                            ExtractVerticalFacesFromSolid(instSolid, verticalFaces);
                        }
                    }
                }
            }

            return verticalFaces;
        }

        /// <summary>
        /// Trích xuất các mặt đứng từ Solid
        /// </summary>
        private void ExtractVerticalFacesFromSolid(Solid solid, List<PlanarFace> verticalFaces)
        {
            foreach (Face face in solid.Faces)
            {
                if (face is PlanarFace planarFace)
                {
                    XYZ normal = planarFace.FaceNormal;
                    // Mặt đứng: normal nằm ngang (Z ≈ 0)
                    if (Math.Abs(normal.Z) < 0.1 && planarFace.Area > 0.1)
                    {
                        verticalFaces.Add(planarFace);
                    }
                }
            }
        }

        /// <summary>
        /// Lấy mặt đáy (nằm ngang, hướng xuống) của element
        /// </summary>
        public List<PlanarFace> GetBottomHorizontalFaces(Element element)
        {
            var bottomFaces = new List<PlanarFace>();
            
            Options options = new Options
            {
                ComputeReferences = true,
                IncludeNonVisibleObjects = false,
                DetailLevel = ViewDetailLevel.Fine
            };

            GeometryElement geomElement = element.get_Geometry(options);
            if (geomElement == null) return bottomFaces;

            foreach (GeometryObject geomObj in geomElement)
            {
                if (geomObj is Solid solid && solid.Faces.Size > 0)
                {
                    ExtractBottomFacesFromSolid(solid, bottomFaces);
                }
                else if (geomObj is GeometryInstance geomInstance)
                {
                    GeometryElement instGeom = geomInstance.GetInstanceGeometry();
                    foreach (GeometryObject instObj in instGeom)
                    {
                        if (instObj is Solid instSolid && instSolid.Faces.Size > 0)
                        {
                            ExtractBottomFacesFromSolid(instSolid, bottomFaces);
                        }
                    }
                }
            }

            return bottomFaces;
        }

        /// <summary>
        /// Trích xuất các mặt đáy từ Solid (normal hướng xuống dưới)
        /// </summary>
        private void ExtractBottomFacesFromSolid(Solid solid, List<PlanarFace> bottomFaces)
        {
            foreach (Face face in solid.Faces)
            {
                if (face is PlanarFace planarFace)
                {
                    XYZ normal = planarFace.FaceNormal;
                    // Mặt đáy: normal hướng xuống (Z < -0.9)
                    if (normal.Z < -0.9 && planarFace.Area > 0.1)
                    {
                        bottomFaces.Add(planarFace);
                    }
                }
            }
        }

        /// <summary>
        /// Kiểm tra xem mặt có tiếp giáp/gần với đối tượng khác không
        /// Sử dụng BoundingBox để tìm đối tượng gần với mặt
        /// </summary>
        private bool IsFaceAdjacentToOtherElement(PlanarFace face, Element currentElement, HashSet<ElementId> selectedElementIds)
        {
            try
            {
                // Lấy tâm và hướng của face
                XYZ faceCentroid = GetFaceCentroid(face);
                XYZ faceNormal = face.FaceNormal;

                // Bắn tia từ tâm face theo hướng normal để kiểm tra có đối tượng khác không
                double checkDistance = UnitUtils.ConvertToInternalUnits(100, UnitTypeId.Millimeters); // 100mm
                
                // Tạo BoundingBox nhỏ xung quanh điểm kiểm tra
                XYZ checkPoint = faceCentroid + faceNormal * checkDistance;
                XYZ minPoint = checkPoint - new XYZ(0.5, 0.5, 0.5);
                XYZ maxPoint = checkPoint + new XYZ(0.5, 0.5, 0.5);
                
                Outline checkOutline = new Outline(minPoint, maxPoint);
                BoundingBoxIntersectsFilter bbFilter = new BoundingBoxIntersectsFilter(checkOutline);

                // Tìm các đối tượng kết cấu trong vùng
                var nearbyElements = new FilteredElementCollector(_doc)
                    .WherePasses(bbFilter)
                    .WhereElementIsNotElementType()
                    .Where(e => e.Id != currentElement.Id) // Bỏ qua chính nó
                    .Where(e => e.Category != null)
                    .Where(e => IsStructuralCategory((BuiltInCategory)e.Category.Id.IntegerValue))
                    .ToList();

                // Nếu có đối tượng khác trong danh sách được chọn, bỏ qua mặt này
                foreach (var nearbyElem in nearbyElements)
                {
                    if (selectedElementIds.Contains(nearbyElem.Id))
                    {
                        return true; // Mặt này tiếp giáp với đối tượng khác trong selection
                    }
                }

                return false;
            }
            catch
            {
                return false; // Nếu lỗi, cho qua
            }
        }

        /// <summary>
        /// Kiểm tra xem tại vị trí mặt này đã có tường chống thấm RBC chưa
        /// </summary>
        private bool HasExistingWaterproofingWall(PlanarFace face)
        {
            try
            {
                // Lấy tâm và hướng của face
                XYZ faceCentroid = GetFaceCentroid(face);
                XYZ faceNormal = face.FaceNormal;

                // Tạo vùng kiểm tra nhỏ phía trước mặt
                double checkDistance = UnitUtils.ConvertToInternalUnits(50, UnitTypeId.Millimeters);
                XYZ checkPoint = faceCentroid + faceNormal * checkDistance;
                
                XYZ minPoint = checkPoint - new XYZ(0.3, 0.3, 0.3);
                XYZ maxPoint = checkPoint + new XYZ(0.3, 0.3, 0.3);
                
                Outline checkOutline = new Outline(minPoint, maxPoint);
                BoundingBoxIntersectsFilter bbFilter = new BoundingBoxIntersectsFilter(checkOutline);

                // Tìm các tường chống thấm RBC trong vùng
                var existingWalls = new FilteredElementCollector(_doc)
                    .OfClass(typeof(Wall))
                    .WherePasses(bbFilter)
                    .Cast<Wall>()
                    .Where(w => w.WallType.Name == WALL_TYPE_NAME)
                    .ToList();

                return existingWalls.Count > 0;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Kiểm tra xem tại vị trí mặt đáy này đã có sàn chống thấm RBC chưa
        /// </summary>
        private bool HasExistingWaterproofingFloor(PlanarFace face)
        {
            try
            {
                XYZ faceCentroid = GetFaceCentroid(face);
                XYZ faceNormal = face.FaceNormal;

                // Tạo vùng kiểm tra phía dưới mặt đáy
                double checkDistance = UnitUtils.ConvertToInternalUnits(50, UnitTypeId.Millimeters);
                XYZ checkPoint = faceCentroid + faceNormal * checkDistance;
                
                XYZ minPoint = checkPoint - new XYZ(0.3, 0.3, 0.2);
                XYZ maxPoint = checkPoint + new XYZ(0.3, 0.3, 0.2);
                
                Outline checkOutline = new Outline(minPoint, maxPoint);
                BoundingBoxIntersectsFilter bbFilter = new BoundingBoxIntersectsFilter(checkOutline);

                // Tìm các sàn chống thấm RBC trong vùng
                var existingFloors = new FilteredElementCollector(_doc)
                    .OfClass(typeof(Floor))
                    .WherePasses(bbFilter)
                    .Cast<Floor>()
                    .Where(f => f.FloorType.Name == FLOOR_TYPE_NAME)
                    .ToList();

                return existingFloors.Count > 0;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Tạo sàn chống thấm từ mặt đáy của đối tượng (móng, dầm...)
        /// Giữ nguyên biên dạng từ mặt đáy
        /// </summary>
        private WaterproofingResult CreateWaterproofingFloorFromBottomFace(PlanarFace face, Element hostElement)
        {
            var result = new WaterproofingResult();

            try
            {
                // 1. Lấy CurveLoops từ face
                IList<CurveLoop> loops = face.GetEdgesAsCurveLoops();
                if (loops.Count == 0)
                {
                    result.Success = false;
                    result.Message = "Không thể lấy biên dạng mặt đáy.";
                    return result;
                }

                // 2. Tìm Level gần nhất với cao độ mặt đáy
                double faceZ = face.Origin.Z;
                Level nearestLevel = GetNearestLevel(faceZ);
                if (nearestLevel == null)
                {
                    result.Success = false;
                    result.Message = "Không tìm thấy Level phù hợp.";
                    return result;
                }

                // 3. Tìm hoặc tạo FloorType
                FloorType floorType = GetOrCreateFloorType();
                if (floorType == null)
                {
                    result.Success = false;
                    result.Message = "Không thể tạo FloorType chống thấm.";
                    return result;
                }

                // 4. Offset cao độ: đẩy xuống dưới mặt đáy 1 khoảng = độ dày
                XYZ normal = face.FaceNormal;
                double thicknessFeet = UnitUtils.ConvertToInternalUnits(DEFAULT_THICKNESS_MM, UnitTypeId.Millimeters);
                
                // normal.Z < 0 (hướng xuống) nên offset Z = thicknessFeet (xuống thêm)
                double floorElevation = faceZ - nearestLevel.Elevation - thicknessFeet;

                // 5. Tạo Floor với biên dạng giữ nguyên
                Floor newFloor = Floor.Create(_doc, loops, floorType.Id, nearestLevel.Id);
                
                // Điều chỉnh offset
                Parameter offsetParam = newFloor.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM);
                if (offsetParam != null && !offsetParam.IsReadOnly)
                {
                    offsetParam.Set(floorElevation);
                }

                // 6. Regenerate để Floor có geometry
                _doc.Regenerate();

                // 7. Tính diện tích
                double areaSquareMeters = GetFloorArea(newFloor);
                result.AreaSquareMeters = areaSquareMeters;

                // 8. Gán comment
                Parameter comments = newFloor.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
                if (comments != null && !comments.IsReadOnly)
                {
                    comments.Set($"Chống thấm đáy ({hostElement.Category?.Name}) - {areaSquareMeters:F2} m²");
                }

                result.Success = true;
                result.ElementId = newFloor.Id;
                result.ElementType = "Floor";
                result.Message = $"Đã tạo sàn chống thấm đáy từ {hostElement.Category?.Name}: {areaSquareMeters:F2} m²";
                return result;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Message = $"Lỗi tạo sàn chống thấm đáy: {ex.Message}";
                return result;
            }
        }


        /// <summary>
        /// Lấy tâm của face
        /// </summary>
        private XYZ GetFaceCentroid(PlanarFace face)
        {
            BoundingBoxUV bbox = face.GetBoundingBox();
            UV midUV = (bbox.Min + bbox.Max) / 2.0;
            return face.Evaluate(midUV);
        }

        /// <summary>
        /// Kiểm tra category có phải là kết cấu không
        /// </summary>
        private bool IsStructuralCategory(BuiltInCategory bic)
        {
            return bic == BuiltInCategory.OST_StructuralFoundation ||
                   bic == BuiltInCategory.OST_StructuralColumns ||
                   bic == BuiltInCategory.OST_StructuralFraming ||
                   bic == BuiltInCategory.OST_Walls ||
                   bic == BuiltInCategory.OST_Columns;
        }


        /// <summary>
        /// Tạo lớp chống thấm từ Reference - Phân loại mặt đứng/mặt bằng
        /// </summary>
        public WaterproofingResult CreateWaterproofingLayer(Reference faceRef)
        {
            var result = new WaterproofingResult();

            // 1. Lấy đối tượng hình học từ Reference
            Element hostElement = _doc.GetElement(faceRef);
            GeometryObject geoObj = hostElement.GetGeometryObjectFromReference(faceRef);

            if (!(geoObj is PlanarFace face))
            {
                result.Success = false;
                result.Message = "Bề mặt được chọn không phải là mặt phẳng.";
                return result;
            }

            // 2. Phân loại bề mặt: Mặt đứng hay Mặt bằng
            XYZ normal = face.FaceNormal;
            bool isVertical = Math.Abs(normal.Z) < 0.1; // Normal nằm ngang => Mặt đứng

            if (isVertical)
            {
                // Mặt đứng trên bất kỳ đối tượng nào -> Tạo Wall
                if (hostElement is Wall hostWall)
                {
                    // Nếu là tường, lấy thông tin từ tường host
                    return CreateWaterproofingWall(face, hostWall);
                }
                else
                {
                    // Nếu là đối tượng khác (cột, móng, dầm...), tự tính từ face
                    return CreateWaterproofingWallFromFace(face, hostElement);
                }
            }
            else
            {
                // Mặt bằng (ngang) -> Tạo Floor
                return CreateWaterproofingFloor(face, hostElement);
            }
        }

        /// <summary>
        /// Tạo tường chống thấm từ mặt tường được chọn
        /// LUÔN tạo Wall, KHÔNG dùng DirectShape
        /// </summary>
        private WaterproofingResult CreateWaterproofingWall(PlanarFace face, Wall hostWall)
        {
            // Chuyển hướng đến method tạo Wall từ face để đồng bộ logic
            return CreateWaterproofingWallFromFace(face, hostWall);
        }

        /// <summary>
        /// Tạo tường chống thấm từ mặt đứng của đối tượng bất kỳ (cột, móng, dầm...)
        /// LUÔN tạo Wall, KHÔNG dùng DirectShape
        /// </summary>
        private WaterproofingResult CreateWaterproofingWallFromFace(PlanarFace face, Element hostElement)
        {
            var result = new WaterproofingResult();

            try
            {
                // 1. Tìm hoặc tạo WallType
                WallType wallType = GetOrCreateWallType();
                if (wallType == null)
                {
                    result.Success = false;
                    result.Message = "Không thể tạo WallType chống thấm.";
                    return result;
                }

                // 2. Lấy các cạnh của face
                IList<CurveLoop> loops = face.GetEdgesAsCurveLoops();
                if (loops.Count == 0)
                {
                    result.Success = false;
                    result.Message = "Không thể lấy biên dạng mặt đứng.";
                    return result;
                }

                // 3. Thu thập tất cả điểm và tính minZ, maxZ
                var allPoints = new List<XYZ>();
                double minZ = double.MaxValue;
                double maxZ = double.MinValue;

                foreach (CurveLoop loop in loops)
                {
                    foreach (Curve curve in loop)
                    {
                        XYZ pt = curve.GetEndPoint(0);
                        allPoints.Add(pt);
                        minZ = Math.Min(minZ, pt.Z);
                        maxZ = Math.Max(maxZ, pt.Z);
                    }
                }

                if (allPoints.Count < 2)
                {
                    result.Success = false;
                    result.Message = "Không đủ điểm để tạo tường.";
                    return result;
                }

                double height = maxZ - minZ;
                if (height < 0.01)
                {
                    result.Success = false;
                    result.Message = "Chiều cao mặt đứng quá nhỏ.";
                    return result;
                }

                // 4. Tính direction của face (vuông góc với normal)
                XYZ faceNormal = face.FaceNormal;
                XYZ faceDirection = new XYZ(-faceNormal.Y, faceNormal.X, 0).Normalize();

                // 5. Project tất cả điểm lên faceDirection để tìm chiều rộng
                double minProj = double.MaxValue;
                double maxProj = double.MinValue;
                XYZ centerPoint = face.Origin;

                foreach (XYZ pt in allPoints)
                {
                    XYZ relative = pt - centerPoint;
                    double proj = relative.DotProduct(faceDirection);
                    minProj = Math.Min(minProj, proj);
                    maxProj = Math.Max(maxProj, proj);
                }

                double faceWidth = maxProj - minProj;
                if (faceWidth < 0.01)
                {
                    faceWidth = 1.0; // Fallback
                }

                // 6. Tạo đường cơ sở tại minZ
                XYZ startPt = new XYZ(centerPoint.X + faceDirection.X * minProj, 
                                       centerPoint.Y + faceDirection.Y * minProj, 
                                       minZ);
                XYZ endPt = new XYZ(centerPoint.X + faceDirection.X * maxProj, 
                                     centerPoint.Y + faceDirection.Y * maxProj, 
                                     minZ);

                Line baseLine = Line.CreateBound(startPt, endPt);

                // 7. Tìm Level gần nhất
                Level baseLevel = GetNearestLevel(minZ);
                if (baseLevel == null)
                {
                    result.Success = false;
                    result.Message = "Không tìm thấy Level phù hợp.";
                    return result;
                }

                double baseOffset = minZ - baseLevel.Elevation;

                // 8. Offset đường base theo normal
                double wallThickness = wallType.Width;
                XYZ offsetDir = new XYZ(faceNormal.X, faceNormal.Y, 0).Normalize();
                Transform offsetTransform = Transform.CreateTranslation(offsetDir * (wallThickness / 2.0));
                Line offsetLine = baseLine.CreateTransformed(offsetTransform) as Line;

                // 9. Tạo Wall
                Wall newWall = Wall.Create(_doc, offsetLine, wallType.Id, baseLevel.Id, height, baseOffset, false, false);

                // 10. Tính diện tích
                double areaSquareMeters = UnitUtils.ConvertFromInternalUnits(
                    offsetLine.Length * height, UnitTypeId.SquareMeters);
                result.AreaSquareMeters = areaSquareMeters;

                // 11. Gán comment
                Parameter comments = newWall.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
                if (comments != null && !comments.IsReadOnly)
                {
                    comments.Set($"Chống thấm ({hostElement.Category?.Name}) - {areaSquareMeters:F2} m²");
                }

                result.Success = true;
                result.ElementId = newWall.Id;
                result.ElementType = "Wall";
                result.Message = $"Đã tạo tường chống thấm: {areaSquareMeters:F2} m²";
                return result;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Message = $"Lỗi tạo tường: {ex.Message}";
                return result;
            }
        }

        /// <summary>
        /// Tạo chống thấm bằng DirectShape cho mặt phức tạp (có void, opening, edit profile)
        /// DirectShape sử dụng category Walls để thống kê
        /// </summary>
        private WaterproofingResult CreateWaterproofingDirectShapeFromFace(PlanarFace face, Element hostElement, bool isVertical)
        {
            var result = new WaterproofingResult();

            try
            {
                // 1. Lấy tất cả CurveLoops (bao gồm cả inner loops cho lỗ)
                IList<CurveLoop> loops = face.GetEdgesAsCurveLoops();
                if (loops.Count == 0)
                {
                    result.Success = false;
                    result.Message = "Không thể lấy biên dạng mặt.";
                    return result;
                }

                // 2. Tính diện tích từ face
                double areaSquareFeet = face.Area;
                double areaSquareMeters = UnitUtils.ConvertFromInternalUnits(areaSquareFeet, UnitTypeId.SquareMeters);

                // 3. Offset loops theo hướng normal
                XYZ normal = face.FaceNormal;
                double thicknessFeet = UnitUtils.ConvertToInternalUnits(DEFAULT_THICKNESS_MM, UnitTypeId.Millimeters);

                // 4. Tạo Solid bằng cách extrude profile theo normal
                Solid waterproofingSolid = GeometryCreationUtilities.CreateExtrusionGeometry(
                    loops, 
                    normal, 
                    thicknessFeet
                );

                if (waterproofingSolid == null || waterproofingSolid.Volume < 0.0001)
                {
                    result.Success = false;
                    result.Message = "Không thể tạo geometry cho chống thấm.";
                    return result;
                }

                // 5. Tạo DirectShape với category Walls
                DirectShape ds = DirectShape.CreateElement(
                    _doc, 
                    new ElementId(BuiltInCategory.OST_Walls)
                );

                ds.SetShape(new GeometryObject[] { waterproofingSolid });
                ds.SetName($"RBC_Chống thấm ({hostElement.Category?.Name})");

                // 6. Gán thông tin vào Comments để thống kê
                Parameter comments = ds.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
                if (comments != null && !comments.IsReadOnly)
                {
                    string faceType = isVertical ? "mặt bên" : "mặt đáy";
                    comments.Set($"Chống thấm {faceType} ({hostElement.Category?.Name}) - Diện tích: {areaSquareMeters:F2} m²");
                }

                result.Success = true;
                result.ElementId = ds.Id;
                result.ElementType = "DirectShape (Wall)";
                result.AreaSquareMeters = areaSquareMeters;
                result.Message = $"Đã tạo chống thấm (DirectShape) từ {hostElement.Category?.Name}: {areaSquareMeters:F2} m²";
                return result;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Message = $"Lỗi tạo DirectShape chống thấm: {ex.Message}";
                return result;
            }
        }

        /// <summary>
        /// Tạo sàn chống thấm từ mặt phẳng ngang với đục lỗ tại vị trí móng/dầm
        /// </summary>
        private WaterproofingResult CreateWaterproofingFloor(PlanarFace face, Element hostElement)
        {
            var result = new WaterproofingResult();

            try
            {
                // 1. Lấy CurveLoops
                IList<CurveLoop> loops = face.GetEdgesAsCurveLoops();
                if (loops.Count == 0)
                {
                    result.Success = false;
                    result.Message = "Không thể lấy biên dạng bề mặt.";
                    return result;
                }

                // 2. Tìm Level gần nhất
                Level nearestLevel = GetNearestLevel(face.Origin.Z);
                if (nearestLevel == null)
                {
                    result.Success = false;
                    result.Message = "Không tìm thấy Level phù hợp.";
                    return result;
                }

                // 3. Tìm hoặc tạo FloorType
                FloorType floorType = GetOrCreateFloorType();
                if (floorType == null)
                {
                    result.Success = false;
                    result.Message = "Không thể tạo FloorType chống thấm.";
                    return result;
                }

                // 4. Offset loops theo hướng normal để đẩy ra ngoài
                XYZ normal = face.FaceNormal;
                double thicknessFeet = UnitUtils.ConvertToInternalUnits(DEFAULT_THICKNESS_MM, UnitTypeId.Millimeters);
                double offsetZ = normal.Z > 0 ? thicknessFeet : -thicknessFeet;
                double floorElevation = face.Origin.Z + offsetZ - nearestLevel.Elevation;

                // 5. Đảm bảo CurveLoops có hướng đúng (counterclockwise khi nhìn từ trên xuống)
                var correctedLoops = new List<CurveLoop>();
                foreach (var loop in loops)
                {
                    // Kiểm tra hướng: IsCounterClockwise trả về true nếu loop đúng hướng cho sàn
                    if (!loop.IsCounterclockwise(XYZ.BasisZ))
                    {
                        // Đảo ngược loop
                        var reversedLoop = CurveLoop.CreateViaCopy(loop);
                        reversedLoop.Flip();
                        correctedLoops.Add(reversedLoop);
                    }
                    else
                    {
                        correctedLoops.Add(loop);
                    }
                }

                // 6. Tạo Floor
                Floor newFloor = Floor.Create(_doc, correctedLoops, floorType.Id, nearestLevel.Id);
                
                // Điều chỉnh offset
                Parameter offsetParam = newFloor.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM);
                if (offsetParam != null && !offsetParam.IsReadOnly)
                {
                    offsetParam.Set(floorElevation);
                }

                // 6. Regenerate để Floor có geometry
                _doc.Regenerate();

                // 7. TẠO LỖ ĐỤC CHO MÓNG VÀ DẦM
                int openingCount = CreateOpeningsForClashingElements(newFloor, face.Origin.Z);

                // 8. Tính diện tích (sau khi đục lỗ)
                _doc.Regenerate();
                double areaSquareMeters = GetFloorArea(newFloor);
                result.AreaSquareMeters = areaSquareMeters;

                // 9. Gán comment
                Parameter comments = newFloor.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
                if (comments != null && !comments.IsReadOnly)
                {
                    string openingInfo = openingCount > 0 ? $" (Đã đục {openingCount} lỗ)" : "";
                    comments.Set($"Chống thấm - Diện tích: {areaSquareMeters:F2} m²{openingInfo}");
                }

                result.Success = true;
                result.ElementId = newFloor.Id;
                result.ElementType = "Floor";
                result.Message = $"Đã tạo sàn chống thấm: {areaSquareMeters:F2} m²" + 
                    (openingCount > 0 ? $" (Đã đục {openingCount} lỗ cho móng/dầm)" : "");
                return result;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Message = $"Lỗi tạo sàn: {ex.Message}";
                return result;
            }
        }

        /// <summary>
        /// Tạo lỗ đục cho các đối tượng va chạm (móng, dầm)
        /// </summary>
        private int CreateOpeningsForClashingElements(Floor floor, double floorZ)
        {
            int count = 0;
            
            // Lấy BoundingBox của Floor
            BoundingBoxXYZ floorBB = floor.get_BoundingBox(null);
            if (floorBB == null) return 0;

            // Mở rộng vùng tìm kiếm theo chiều Z
            Outline searchOutline = new Outline(
                new XYZ(floorBB.Min.X, floorBB.Min.Y, floorZ - 5),
                new XYZ(floorBB.Max.X, floorBB.Max.Y, floorZ + 5)
            );

            BoundingBoxIntersectsFilter bbFilter = new BoundingBoxIntersectsFilter(searchOutline);

            // Tìm móng (Structural Foundation)
            var foundations = new FilteredElementCollector(_doc)
                .OfCategory(BuiltInCategory.OST_StructuralFoundation)
                .WherePasses(bbFilter)
                .WhereElementIsNotElementType()
                .ToList();

            // Tìm dầm (Structural Framing)
            var beams = new FilteredElementCollector(_doc)
                .OfCategory(BuiltInCategory.OST_StructuralFraming)
                .WherePasses(bbFilter)
                .WhereElementIsNotElementType()
                .ToList();

            // Tạo lỗ cho móng
            foreach (var foundation in foundations)
            {
                if (CreateOpeningForElement(floor, foundation, floorZ))
                    count++;
            }

            // Tạo lỗ cho dầm
            foreach (var beam in beams)
            {
                if (CreateOpeningForElement(floor, beam, floorZ))
                    count++;
            }

            return count;
        }

        /// <summary>
        /// Tạo lỗ đục trong Floor cho một đối tượng cụ thể
        /// </summary>
        private bool CreateOpeningForElement(Floor floor, Element clashElement, double floorZ)
        {
            try
            {
                // Lấy BoundingBox của element
                BoundingBoxXYZ bb = clashElement.get_BoundingBox(null);
                if (bb == null) return false;

                // Kiểm tra xem có thực sự giao với floor không
                if (bb.Max.Z < floorZ - 0.5 || bb.Min.Z > floorZ + 0.5)
                    return false;

                // Tạo biên dạng hình chữ nhật từ BoundingBox (mở rộng 50mm mỗi bên)
                double margin = UnitUtils.ConvertToInternalUnits(50, UnitTypeId.Millimeters);
                double minX = bb.Min.X - margin;
                double minY = bb.Min.Y - margin;
                double maxX = bb.Max.X + margin;
                double maxY = bb.Max.Y + margin;

                // Tạo CurveArray cho Opening
                CurveArray curveArray = new CurveArray();
                curveArray.Append(Line.CreateBound(new XYZ(minX, minY, floorZ), new XYZ(maxX, minY, floorZ)));
                curveArray.Append(Line.CreateBound(new XYZ(maxX, minY, floorZ), new XYZ(maxX, maxY, floorZ)));
                curveArray.Append(Line.CreateBound(new XYZ(maxX, maxY, floorZ), new XYZ(minX, maxY, floorZ)));
                curveArray.Append(Line.CreateBound(new XYZ(minX, maxY, floorZ), new XYZ(minX, minY, floorZ)));

                // Tạo Opening
                Opening opening = _doc.Create.NewOpening(floor, curveArray, false);
                
                return opening != null;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Lấy diện tích thực của Floor (sau khi đục lỗ)
        /// </summary>
        private double GetFloorArea(Floor floor)
        {
            Parameter areaParam = floor.get_Parameter(BuiltInParameter.HOST_AREA_COMPUTED);
            if (areaParam != null && areaParam.HasValue)
            {
                return UnitUtils.ConvertFromInternalUnits(areaParam.AsDouble(), UnitTypeId.SquareMeters);
            }
            return 0;
        }


        /// <summary>
        /// Tìm hoặc tạo WallType chống thấm 10mm (chỉ 1 lớp duy nhất)
        /// </summary>
        private WallType GetOrCreateWallType()
        {
            // Tìm WallType có sẵn
            WallType existingType = new FilteredElementCollector(_doc)
                .OfClass(typeof(WallType))
                .Cast<WallType>()
                .FirstOrDefault(wt => wt.Name == WALL_TYPE_NAME);

            if (existingType != null)
            {
                // Kiểm tra xem đã đúng 10mm chưa, nếu chưa thì sửa lại
                double currentWidth = existingType.Width;
                double targetWidth = UnitUtils.ConvertToInternalUnits(DEFAULT_THICKNESS_MM, UnitTypeId.Millimeters);
                if (Math.Abs(currentWidth - targetWidth) > 0.001)
                {
                    // Sửa lại cấu trúc
                    FixWallTypeStructure(existingType, targetWidth);
                }
                return existingType;
            }

            // Tạo mới từ WallType Basic Wall có sẵn
            WallType templateType = new FilteredElementCollector(_doc)
                .OfClass(typeof(WallType))
                .Cast<WallType>()
                .FirstOrDefault(wt => wt.Kind == WallKind.Basic);

            if (templateType == null) return null;

            // Duplicate
            WallType newType = templateType.Duplicate(WALL_TYPE_NAME) as WallType;
            if (newType == null) return null;

            // Tạo CompoundStructure mới với chỉ 1 lớp 10mm
            double thicknessFeet = UnitUtils.ConvertToInternalUnits(DEFAULT_THICKNESS_MM, UnitTypeId.Millimeters);
            FixWallTypeStructure(newType, thicknessFeet);

            return newType;
        }

        /// <summary>
        /// Sửa cấu trúc tường thành 1 lớp duy nhất với chiều dày chỉ định
        /// </summary>
        private void FixWallTypeStructure(WallType wallType, double thicknessFeet)
        {
            CompoundStructure cs = wallType.GetCompoundStructure();
            if (cs == null) return;

            // Lấy MaterialId từ layer đầu tiên (nếu có)
            ElementId materialId = ElementId.InvalidElementId;
            IList<CompoundStructureLayer> oldLayers = cs.GetLayers();
            if (oldLayers.Count > 0)
            {
                materialId = oldLayers[0].MaterialId;
            }

            // Tạo danh sách layer mới với chỉ 1 lớp
            var newLayers = new List<CompoundStructureLayer>
            {
                new CompoundStructureLayer(thicknessFeet, MaterialFunctionAssignment.Structure, materialId)
            };

            // Tạo CompoundStructure mới
            CompoundStructure newCs = CompoundStructure.CreateSimpleCompoundStructure(newLayers);
            newCs.SetNumberOfShellLayers(ShellLayerType.Exterior, 0);
            newCs.SetNumberOfShellLayers(ShellLayerType.Interior, 0);

            wallType.SetCompoundStructure(newCs);
        }


        /// <summary>
        /// Tìm hoặc tạo FloorType chống thấm 10mm
        /// </summary>
        private FloorType GetOrCreateFloorType()
        {
            // Tìm FloorType có sẵn
            FloorType existingType = new FilteredElementCollector(_doc)
                .OfClass(typeof(FloorType))
                .Cast<FloorType>()
                .FirstOrDefault(ft => ft.Name == FLOOR_TYPE_NAME);

            if (existingType != null) return existingType;

            // Tạo mới từ FloorType có sẵn
            FloorType templateType = new FilteredElementCollector(_doc)
                .OfClass(typeof(FloorType))
                .Cast<FloorType>()
                .FirstOrDefault(ft => ft.IsFoundationSlab == false);

            if (templateType == null) return null;

            // Duplicate và chỉnh sửa
            FloorType newType = templateType.Duplicate(FLOOR_TYPE_NAME) as FloorType;
            if (newType == null) return null;

            // Chỉnh chiều dày thành 10mm
            double thicknessFeet = UnitUtils.ConvertToInternalUnits(DEFAULT_THICKNESS_MM, UnitTypeId.Millimeters);
            CompoundStructure cs = newType.GetCompoundStructure();
            if (cs != null)
            {
                IList<CompoundStructureLayer> layers = cs.GetLayers();
                if (layers.Count > 0)
                {
                    cs.SetLayerWidth(0, thicknessFeet);
                    newType.SetCompoundStructure(cs);
                }
            }

            return newType;
        }

        /// <summary>
        /// Tìm Level gần nhất với cao độ Z cho trước
        /// </summary>
        private Level GetNearestLevel(double elevation)
        {
            return new FilteredElementCollector(_doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => Math.Abs(l.Elevation - elevation))
                .FirstOrDefault();
        }
    }

    /// <summary>
    /// Kết quả tạo lớp chống thấm
    /// </summary>
    public class WaterproofingResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public double AreaSquareMeters { get; set; }
        public ElementId ElementId { get; set; }
        public string ElementType { get; set; } // "Wall" hoặc "Floor"
    }

    /// <summary>
    /// Bộ lọc chỉ cho phép chọn bề mặt phẳng (PlanarFace) - Hỗ trợ tất cả đối tượng
    /// </summary>
    public class PlanarFaceSelectionFilter : ISelectionFilter
    {
        private readonly Document _doc;

        public PlanarFaceSelectionFilter(Document doc)
        {
            _doc = doc;
        }

        public bool AllowElement(Element elem)
        {
            // Cho phép tất cả element có geometry (bao gồm Family)
            if (elem == null) return false;
            
            // Kiểm tra có geometry không
            Options opt = new Options { ComputeReferences = true };
            GeometryElement geom = elem.get_Geometry(opt);
            return geom != null;
        }

        public bool AllowReference(Reference reference, XYZ position)
        {
            GeometryObject geoObj = _doc.GetElement(reference).GetGeometryObjectFromReference(reference);
            return geoObj is PlanarFace;
        }
    }

    /// <summary>
    /// Bộ lọc cho phép chọn tất cả đối tượng có geometry (bao gồm Family)
    /// </summary>
    public class StructuralElementFilter : ISelectionFilter
    {
        private readonly Document _doc;

        public StructuralElementFilter(Document doc)
        {
            _doc = doc;
        }

        public bool AllowElement(Element elem)
        {
            // Cho phép tất cả element có geometry
            if (elem == null) return false;
            
            // Kiểm tra có geometry không
            Options opt = new Options { ComputeReferences = true };
            GeometryElement geom = elem.get_Geometry(opt);
            return geom != null;
        }

        public bool AllowReference(Reference reference, XYZ position)
        {
            return true;
        }
    }

    /// <summary>
    /// Kết quả tạo chống thấm hàng loạt
    /// </summary>
    public class BatchWaterproofingResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public int ElementsProcessed { get; set; }
        public int WallsCreated { get; set; }
        public int FloorsCreated { get; set; }
        public int SkippedAdjacentFaces { get; set; }
        public int SkippedExistingWalls { get; set; }
        public int SkippedExistingFloors { get; set; }
        public int FailedFaces { get; set; }
        public int FailedElements { get; set; }
        public double TotalWallArea { get; set; }
        public double TotalFloorArea { get; set; }
        public double TotalArea => TotalWallArea + TotalFloorArea;
    }

    /// <summary>
    /// Options cho việc tạo chống thấm hàng loạt
    /// </summary>
    public class BatchWaterproofingOptions
    {
        /// <summary>
        /// Tạo chống thấm cho mặt bên (tường)
        /// </summary>
        public bool CreateSideWaterproofing { get; set; } = true;

        /// <summary>
        /// Tạo chống thấm cho mặt đáy (sàn)
        /// </summary>
        public bool CreateBottomWaterproofing { get; set; } = true;

        /// <summary>
        /// Danh sách Category được chọn để xử lý
        /// </summary>
        public List<string> SelectedCategories { get; set; } = new List<string>();
    }
}

