using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RBC.Core.Models;

namespace RBC.Revit.Services
{
    /// <summary>
    /// Service xử lý tự động cắt sàn clash với cột/dầm bằng Model In Place Void
    /// Dành cho Revit 2023
    /// </summary>
    public class FloorVoidCutterService
    {
        private readonly UIDocument _uidoc;
        private readonly Document _doc;
        
        // Family Template path cho Revit 2023
        private const string FAMILY_TEMPLATE_PATH = @"C:\ProgramData\Autodesk\RVT 2023\Family Templates\English\Metric Generic Model.rft";
        private const string VOID_FAMILY_NAME_PREFIX = "RBC_AutoVoid_";

        public FloorVoidCutterService(UIDocument uidoc)
        {
            _uidoc = uidoc;
            _doc = uidoc.Document;
        }

        #region Clash Detection

        /// <summary>
        /// Tìm tất cả clash giữa sàn và cột/dầm trong view hiện tại
        /// </summary>
        public List<FloorClashInfo> DetectAllClashes()
        {
            var clashes = new List<FloorClashInfo>();

            // Lấy tất cả sàn trong view hiện tại
            var floors = new FilteredElementCollector(_doc, _doc.ActiveView.Id)
                .OfClass(typeof(Floor))
                .Cast<Floor>()
                .ToList();

            foreach (var floor in floors)
            {
                var floorClashes = DetectClashesForFloor(floor);
                clashes.AddRange(floorClashes);
            }

            return clashes;
        }

        /// <summary>
        /// Tìm clash cho một sàn cụ thể - ENHANCED VERSION
        /// Phát hiện tất cả các cấu kiện giao cắt với sàn, không chỉ cột/dầm
        /// </summary>
        public List<FloorClashInfo> DetectClashesForFloor(Floor floor)
        {
            var clashes = new List<FloorClashInfo>();
            var detectedIds = new HashSet<int>(); // Tránh trùng lặp

            // Danh sách categories cần kiểm tra
            var categoriesToCheck = new List<BuiltInCategory>
            {
                BuiltInCategory.OST_StructuralColumns,      // Cột kết cấu
                BuiltInCategory.OST_Columns,                // Cột kiến trúc
                BuiltInCategory.OST_StructuralFraming,      // Dầm kết cấu
                BuiltInCategory.OST_StructuralFoundation,   // Móng kết cấu
                BuiltInCategory.OST_GenericModel,           // Generic Model
                BuiltInCategory.OST_Walls,                  // Tường (có thể cần cắt)
            };

            // PHƯƠNG PHÁP 1: ElementIntersectsElementFilter (chính xác nhất)
            foreach (var category in categoriesToCheck)
            {
                try
                {
                    var intersectFilter = new ElementIntersectsElementFilter(floor);
                    var clashingElements = new FilteredElementCollector(_doc)
                        .OfCategory(category)
                        .WherePasses(intersectFilter)
                        .ToElements();

                    foreach (var element in clashingElements)
                    {
                        // Bỏ qua nếu là chính sàn đó hoặc đã detect
                        if (element.Id == floor.Id) continue;
                        if (detectedIds.Contains(element.Id.IntegerValue)) continue;

                        detectedIds.Add(element.Id.IntegerValue);
                        clashes.Add(CreateClashInfo(floor, element, GetCategoryDisplayName(category)));
                    }
                }
                catch
                {
                    // Bỏ qua nếu category không tồn tại hoặc lỗi
                }
            }

            // PHƯƠNG PHÁP 2: BoundingBox overlap (fallback cho các element phức tạp)
            BoundingBoxXYZ floorBB = floor.get_BoundingBox(null);
            if (floorBB != null)
            {
                // Tạo outline từ BoundingBox của sàn (mở rộng một chút)
                double tolerance = 0.1; // ~30mm
                Outline outline = new Outline(
                    new XYZ(floorBB.Min.X - tolerance, floorBB.Min.Y - tolerance, floorBB.Min.Z - tolerance),
                    new XYZ(floorBB.Max.X + tolerance, floorBB.Max.Y + tolerance, floorBB.Max.Z + tolerance));

                var bbFilter = new BoundingBoxIntersectsFilter(outline);

                foreach (var category in categoriesToCheck)
                {
                    try
                    {
                        var elementsInRange = new FilteredElementCollector(_doc)
                            .OfCategory(category)
                            .WherePasses(bbFilter)
                            .ToElements();

                        foreach (var element in elementsInRange)
                        {
                            // Bỏ qua nếu là chính sàn đó hoặc đã detect
                            if (element.Id == floor.Id) continue;
                            if (detectedIds.Contains(element.Id.IntegerValue)) continue;

                            // Kiểm tra thêm bằng solid intersection để chắc chắn
                            if (CheckRealIntersection(floor, element))
                            {
                                detectedIds.Add(element.Id.IntegerValue);
                                clashes.Add(CreateClashInfo(floor, element, GetCategoryDisplayName(category)));
                            }
                        }
                    }
                    catch
                    {
                        // Bỏ qua nếu lỗi
                    }
                }
            }

            // PHƯƠNG PHÁP 3: Tìm tất cả FamilyInstance trong BoundingBox của sàn
            if (floorBB != null)
            {
                try
                {
                    Outline outline = new Outline(
                        new XYZ(floorBB.Min.X, floorBB.Min.Y, floorBB.Min.Z),
                        new XYZ(floorBB.Max.X, floorBB.Max.Y, floorBB.Max.Z));
                    var bbFilter = new BoundingBoxIntersectsFilter(outline);

                    // Tìm tất cả FamilyInstance không thuộc categories đã check
                    var allFamilyInstances = new FilteredElementCollector(_doc)
                        .OfClass(typeof(FamilyInstance))
                        .WherePasses(bbFilter)
                        .Cast<FamilyInstance>()
                        .Where(fi => fi.Id != floor.Id && !detectedIds.Contains(fi.Id.IntegerValue))
                        .ToList();

                    foreach (var fi in allFamilyInstances)
                    {
                        // Kiểm tra thực sự giao nhau
                        if (CheckRealIntersection(floor, fi))
                        {
                            detectedIds.Add(fi.Id.IntegerValue);
                            string catName = fi.Category?.Name ?? "FamilyInstance";
                            clashes.Add(CreateClashInfo(floor, fi, catName));
                        }
                    }
                }
                catch
                {
                    // Bỏ qua nếu lỗi
                }
            }

            return clashes;
        }

        /// <summary>
        /// Kiểm tra xem 2 element có thực sự giao nhau không (bằng BoundingBox và/hoặc Solid)
        /// </summary>
        private bool CheckRealIntersection(Floor floor, Element obstacle)
        {
            try
            {
                // Phương pháp 1: ElementIntersectsElementFilter
                var intersectFilter = new ElementIntersectsElementFilter(floor);
                if (intersectFilter.PassesFilter(obstacle))
                    return true;

                // Phương pháp 2: BoundingBox overlap check
                BoundingBoxXYZ floorBB = floor.get_BoundingBox(null);
                BoundingBoxXYZ obstacleBB = obstacle.get_BoundingBox(null);
                
                if (floorBB != null && obstacleBB != null)
                {
                    double tolerance = 0.033; // ~10mm
                    bool xOverlap = floorBB.Min.X - tolerance <= obstacleBB.Max.X && 
                                    floorBB.Max.X + tolerance >= obstacleBB.Min.X;
                    bool yOverlap = floorBB.Min.Y - tolerance <= obstacleBB.Max.Y && 
                                    floorBB.Max.Y + tolerance >= obstacleBB.Min.Y;
                    bool zOverlap = floorBB.Min.Z - tolerance <= obstacleBB.Max.Z && 
                                    floorBB.Max.Z + tolerance >= obstacleBB.Min.Z;
                    
                    return xOverlap && yOverlap && zOverlap;
                }

                return false;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Lấy tên hiển thị cho category
        /// </summary>
        private string GetCategoryDisplayName(BuiltInCategory category)
        {
            switch (category)
            {
                case BuiltInCategory.OST_StructuralColumns:
                case BuiltInCategory.OST_Columns:
                    return "Column";
                case BuiltInCategory.OST_StructuralFraming:
                    return "Beam";
                case BuiltInCategory.OST_StructuralFoundation:
                    return "Foundation";
                case BuiltInCategory.OST_GenericModel:
                    return "GenericModel";
                case BuiltInCategory.OST_Walls:
                    return "Wall";
                default:
                    return "Element";
            }
        }

        /// <summary>
        /// Tìm clash cho các sàn được chọn
        /// </summary>
        public List<FloorClashInfo> DetectClashesForFloors(IList<Floor> floors)
        {
            var clashes = new List<FloorClashInfo>();
            
            foreach (var floor in floors)
            {
                clashes.AddRange(DetectClashesForFloor(floor));
            }

            return clashes;
        }

        private FloorClashInfo CreateClashInfo(Floor floor, Element obstacle, string obstacleType)
        {
            string floorName = floor.Name;
            var floorMark = floor.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString();
            if (!string.IsNullOrEmpty(floorMark))
                floorName = $"{floorName} [{floorMark}]";

            string obstacleName = obstacle.Name;
            if (obstacle is FamilyInstance fi)
            {
                var mark = fi.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString();
                if (!string.IsNullOrEmpty(mark))
                    obstacleName = $"{fi.Symbol.FamilyName} [{mark}]";
                else
                    obstacleName = fi.Symbol.FamilyName;
            }

            string levelName = "";
            var levelId = floor.LevelId;
            if (levelId != ElementId.InvalidElementId)
            {
                var level = _doc.GetElement(levelId) as Level;
                levelName = level?.Name ?? "";
            }

            return new FloorClashInfo
            {
                FloorId = floor.Id.IntegerValue,
                FloorName = floorName,
                ObstacleId = obstacle.Id.IntegerValue,
                ObstacleType = obstacleType,
                ObstacleName = obstacleName,
                LevelName = levelName,
                IsSelected = true
            };
        }

        #endregion

        #region Geometry Extraction

        // Cache Options để tái sử dụng - PERFORMANCE OPTIMIZATION
        private static readonly Options _geometryOptions = new Options
        {
            DetailLevel = ViewDetailLevel.Coarse, // Coarse nhanh hơn Fine
            ComputeReferences = false // Không cần reference, giảm thời gian đáng kể
        };

        /// <summary>
        /// Trích xuất Solid từ element (cột/dầm) - OPTIMIZED
        /// </summary>
        private Solid GetSolidFromElement(Element element)
        {
            GeometryElement geoElem = element.get_Geometry(_geometryOptions);
            if (geoElem == null) return null;

            foreach (GeometryObject obj in geoElem)
            {
                // Nếu là Solid trực tiếp
                if (obj is Solid solid && solid.Volume > 0)
                    return solid;

                // Nếu là GeometryInstance (Family Instance)
                if (obj is GeometryInstance geoInst)
                {
                    foreach (GeometryObject instObj in geoInst.GetInstanceGeometry())
                    {
                        if (instObj is Solid instSolid && instSolid.Volume > 0)
                            return instSolid;
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Tính phần giao (intersection) giữa 2 solid
        /// </summary>
        private Solid GetIntersectionSolid(Solid solid1, Solid solid2)
        {
            try
            {
                return BooleanOperationsUtils.ExecuteBooleanOperation(
                    solid1, solid2, BooleanOperationsType.Intersect);
            }
            catch
            {
                return null;
            }
        }

        #endregion

        #region Void Family Creation

        /// <summary>
        /// Tạo Void Family từ danh sách Solid và load vào project
        /// </summary>
        private Family CreateAndLoadVoidFamily(List<Solid> solids, string familyName)
        {
            // Kiểm tra template path
            if (!System.IO.File.Exists(FAMILY_TEMPLATE_PATH))
            {
                throw new System.IO.FileNotFoundException(
                    $"Không tìm thấy Family Template tại: {FAMILY_TEMPLATE_PATH}\n" +
                    "Vui lòng kiểm tra cài đặt Revit 2023.");
            }

            // Tạo Family Document mới
            Document familyDoc = _doc.Application.NewFamilyDocument(FAMILY_TEMPLATE_PATH);

            try
            {
                using (Transaction famTrans = new Transaction(familyDoc, "Create Void Elements"))
                {
                    famTrans.Start();

                    // QUAN TRỌNG: Bật "Cut with Voids When Loaded" cho Family TRƯỚC KHI tạo void
                    Parameter cutWithVoidsParam = familyDoc.OwnerFamily.get_Parameter(BuiltInParameter.FAMILY_ALLOW_CUT_WITH_VOIDS);
                    if (cutWithVoidsParam != null && !cutWithVoidsParam.IsReadOnly)
                    {
                        cutWithVoidsParam.Set(1);
                    }

                    foreach (var solid in solids)
                    {
                        if (solid == null || solid.Volume <= 0) continue;

                        // Tạo FreeFormElement từ Solid
                        FreeFormElement voidElement = FreeFormElement.Create(familyDoc, solid);

                        // Set là Void bằng cách dùng Subcategory
                        // Tìm hoặc tạo Void subcategory
                        Category voidCategory = familyDoc.OwnerFamily.FamilyCategory;
                        if (voidCategory != null)
                        {
                            // Tìm subcategory "Void" nếu có
                            Category voidSubcat = null;
                            foreach (Category subcat in voidCategory.SubCategories)
                            {
                                if (subcat.Name.Contains("Void") || subcat.Name.Contains("void"))
                                {
                                    voidSubcat = subcat;
                                    break;
                                }
                            }
                            
                            // Nếu không tìm thấy, dùng cách set ELEMENT_IS_CUTTING
                            Parameter isCuttingParam = voidElement.get_Parameter(BuiltInParameter.ELEMENT_IS_CUTTING);
                            if (isCuttingParam != null && !isCuttingParam.IsReadOnly)
                            {
                                isCuttingParam.Set(1); // 1 = Void
                            }
                            
                            // Thử set subcategory nếu tìm thấy
                            if (voidSubcat != null)
                            {
                                Parameter subcatParam = voidElement.get_Parameter(BuiltInParameter.FAMILY_ELEM_SUBCATEGORY);
                                if (subcatParam != null && !subcatParam.IsReadOnly)
                                {
                                    subcatParam.Set(voidSubcat.Id);
                                }
                            }
                        }
                    }

                    famTrans.Commit();
                }

                // QUAN TRỌNG: Regenerate document để đảm bảo geometry được cập nhật
                familyDoc.Regenerate();

                // Load Family vào Project
                Family loadedFamily = familyDoc.LoadFamily(_doc, new VoidFamilyLoadOptions());
                
                return loadedFamily;
            }
            finally
            {
                // Đóng family doc mà không lưu file tạm
                familyDoc.Close(false);
            }
        }

        #endregion

        #region Main Processing

        /// <summary>
        /// Xử lý cắt sàn cho danh sách clash đã chọn
        /// </summary>
        public FloorVoidCutterResult ProcessClashes(List<FloorClashInfo> selectedClashes)
        {
            var result = new FloorVoidCutterResult();

            if (selectedClashes == null || selectedClashes.Count == 0)
            {
                result.Success = false;
                result.Message = "Không có clash nào được chọn để xử lý.";
                return result;
            }

            // Nhóm clash theo FloorId
            var clashGroups = selectedClashes
                .Where(c => c.IsSelected)
                .GroupBy(c => c.FloorId)
                .ToList();

            int totalVoidsCreated = 0;
            int totalClashesCut = 0;
            int totalFailed = 0;

            foreach (var group in clashGroups)
            {
                var floorId = new ElementId(group.Key);
                var floor = _doc.GetElement(floorId) as Floor;
                if (floor == null) continue;

                // Lấy Solid của sàn
                Solid floorSolid = GetSolidFromElement(floor);
                if (floorSolid == null)
                {
                    result.Errors.Add($"Không thể lấy geometry của sàn ID {group.Key}");
                    totalFailed += group.Count();
                    continue;
                }

                // Thu thập các intersection solid
                var intersectionSolids = new List<Solid>();
                
                foreach (var clash in group)
                {
                    var obstacleId = new ElementId(clash.ObstacleId);
                    var obstacle = _doc.GetElement(obstacleId);
                    if (obstacle == null) continue;

                    Solid obstacleSolid = GetSolidFromElement(obstacle);
                    if (obstacleSolid == null)
                    {
                        result.Errors.Add($"Không thể lấy geometry của {clash.ObstacleType} ID {clash.ObstacleId}");
                        totalFailed++;
                        continue;
                    }

                    // Tính phần giao
                    Solid intersectionSolid = GetIntersectionSolid(floorSolid, obstacleSolid);
                    if (intersectionSolid != null && intersectionSolid.Volume > 0)
                    {
                        intersectionSolids.Add(intersectionSolid);
                    }
                    else
                    {
                        // Nếu không tính được intersection, dùng toàn bộ obstacleSolid
                        intersectionSolids.Add(obstacleSolid);
                    }
                }

                if (intersectionSolids.Count == 0) continue;

                try
                {
                    // Tạo Family chứa void cho floor này
                    string familyName = $"{VOID_FAMILY_NAME_PREFIX}Floor_{group.Key}";
                    Family voidFamily = CreateAndLoadVoidFamily(intersectionSolids, familyName);

                    if (voidFamily != null)
                    {
                        // Lấy FamilySymbol
                        FamilySymbol symbol = null;
                        foreach (ElementId symbolId in voidFamily.GetFamilySymbolIds())
                        {
                            symbol = _doc.GetElement(symbolId) as FamilySymbol;
                            if (symbol != null)
                            {
                                if (!symbol.IsActive)
                                    symbol.Activate();
                                break;
                            }
                        }

                        if (symbol != null)
                        {
                            // Đặt instance tại gốc toạ độ (vì solid đã có world coords)
                            FamilyInstance voidInstance = _doc.Create.NewFamilyInstance(
                                XYZ.Zero,
                                symbol,
                                Autodesk.Revit.DB.Structure.StructuralType.NonStructural);

                            // Thực hiện cắt
                            if (InstanceVoidCutUtils.CanBeCutWithVoid(floor))
                            {
                                InstanceVoidCutUtils.AddInstanceVoidCut(_doc, floor, voidInstance);
                                totalClashesCut += group.Count();
                            }
                            else
                            {
                                result.Errors.Add($"Sàn ID {group.Key} không hỗ trợ cắt bằng Void.");
                                totalFailed += group.Count();
                            }

                            result.VoidFamilyIds.Add(voidFamily.Id.IntegerValue);
                            totalVoidsCreated++;
                        }
                    }
                }
                catch (Exception ex)
                {
                    result.Errors.Add($"Lỗi khi xử lý sàn ID {group.Key}: {ex.Message}");
                    totalFailed += group.Count();
                }

                result.FloorsProcessed++;
            }

            result.VoidsCreated = totalVoidsCreated;
            result.ClashesCut = totalClashesCut;
            result.FailedClashes = totalFailed;
            result.Success = totalClashesCut > 0;
            result.Message = $"Đã xử lý {result.FloorsProcessed} sàn, cắt {totalClashesCut} clash, tạo {totalVoidsCreated} Void Family.";

            if (totalFailed > 0)
            {
                result.Message += $" ({totalFailed} clash thất bại)";
            }

            return result;
        }

        /// <summary>
        /// Xử lý cắt sàn cho một cặp Floor-Obstacle cụ thể (chế độ single-pick)
        /// Sử dụng phương pháp tạo Opening trực tiếp trên sàn
        /// </summary>
        public FloorVoidCutterResult ProcessSingleClash(Floor floor, Element obstacle)
        {
            var result = new FloorVoidCutterResult();

            if (floor == null || obstacle == null)
            {
                result.Success = false;
                result.Message = "Sàn hoặc obstacle không hợp lệ.";
                return result;
            }

            try
            {
                // 1. Lấy Solid của floor và obstacle
                Solid floorSolid = GetSolidFromElement(floor);
                Solid obstacleSolid = GetSolidFromElement(obstacle);
                
                if (floorSolid == null)
                {
                    result.Success = false;
                    result.Message = "Không thể lấy geometry của sàn.";
                    return result;
                }
                
                if (obstacleSolid == null)
                {
                    result.Success = false;
                    result.Message = $"Không thể lấy geometry của obstacle ID {obstacle.Id.IntegerValue}";
                    return result;
                }

                // Lấy thông tin BoundingBox
                BoundingBoxXYZ floorBB = floor.get_BoundingBox(null);
                BoundingBoxXYZ obstacleBB = obstacle.get_BoundingBox(null);
                double floorTopZ = floorBB?.Max.Z ?? 0;
                double floorBottomZ = floorBB?.Min.Z ?? 0;

                // 2. Kiểm tra có giao nhau không (bằng nhiều phương pháp)
                bool hasIntersection = false;
                
                // 2a. Kiểm tra bằng ElementFilter (nhanh nhất)
                try
                {
                    var intersectFilter = new ElementIntersectsElementFilter(floor);
                    hasIntersection = intersectFilter.PassesFilter(obstacle);
                }
                catch { }
                
                // 2b. Fallback: Kiểm tra BoundingBox overlap
                if (!hasIntersection && floorBB != null && obstacleBB != null)
                {
                    double tolerance = 0.033; // ~10mm
                    bool xOverlap = floorBB.Min.X - tolerance <= obstacleBB.Max.X && 
                                    floorBB.Max.X + tolerance >= obstacleBB.Min.X;
                    bool yOverlap = floorBB.Min.Y - tolerance <= obstacleBB.Max.Y && 
                                    floorBB.Max.Y + tolerance >= obstacleBB.Min.Y;
                    bool zOverlap = floorBB.Min.Z - tolerance <= obstacleBB.Max.Z && 
                                    floorBB.Max.Z + tolerance >= obstacleBB.Min.Z;
                    hasIntersection = xOverlap && yOverlap && zOverlap;
                }

                if (!hasIntersection)
                {
                    result.Success = false;
                    result.Message = "Sàn và obstacle không giao nhau.";
                    return result;
                }

                // 3. Thử tính INTERSECTION SOLID (có thể thất bại với geometry phức tạp)
                Solid intersectionSolid = null;
                string booleanError = null;
                try
                {
                    intersectionSolid = BooleanOperationsUtils.ExecuteBooleanOperation(
                        floorSolid, obstacleSolid, BooleanOperationsType.Intersect);
                    
                    // Kiểm tra solid có valid không
                    if (intersectionSolid == null || intersectionSolid.Volume < 1e-9)
                    {
                        intersectionSolid = null;
                    }
                }
                catch (Exception boolEx)
                {
                    // Boolean thất bại - không báo lỗi, tiếp tục với fallback
                    booleanError = boolEx.Message;
                    intersectionSolid = null;
                }

                // 4. Lấy profile cho opening
                CurveArray openingProfile = null;
                string profileMethod = "";
                
                // 4a. Ưu tiên 1: Lấy từ intersection solid (nếu Boolean thành công)
                if (intersectionSolid != null)
                {
                    openingProfile = GetProfileFromIntersectionSolid(intersectionSolid, floorTopZ);
                    if (openingProfile != null && openingProfile.Size > 0)
                        profileMethod = "intersection_solid";
                }
                
                // 4b. Fallback 2: Project obstacle solid qua floor plane
                if (openingProfile == null || openingProfile.Size == 0)
                {
                    openingProfile = GetProfileByProjectingObstacle(obstacleSolid, floorTopZ, floorBottomZ);
                    if (openingProfile != null && openingProfile.Size > 0)
                        profileMethod = "projected_obstacle";
                }
                
                // 4c. Fallback 3: Tìm mặt ngang từ obstacle solid (dầm vuông góc)
                if (openingProfile == null || openingProfile.Size == 0)
                {
                    openingProfile = GetHorizontalProfileFromSolid(obstacleSolid, floor);
                    if (openingProfile != null && openingProfile.Size > 0)
                        profileMethod = "horizontal_face";
                }
                
                // 4d. Fallback 4: Dùng BoundingBox của obstacle
                if (openingProfile == null || openingProfile.Size == 0)
                {
                    if (obstacleBB != null)
                    {
                        openingProfile = GetProfileFromBoundingBox(obstacleBB, floorTopZ);
                        if (openingProfile != null && openingProfile.Size > 0)
                            profileMethod = "bounding_box";
                    }
                }

                if (openingProfile == null || openingProfile.Size == 0)
                {
                    // Debug message
                    string debugInfo = $"Floor: {floor.Id}, Obstacle: {obstacle.Id}";
                    if (booleanError != null)
                        debugInfo += $"\nBoolean error: {booleanError}";
                    debugInfo += $"\nFloor bounds: ({floorBB?.Min.X:F2},{floorBB?.Min.Y:F2},{floorBB?.Min.Z:F2}) - ({floorBB?.Max.X:F2},{floorBB?.Max.Y:F2},{floorBB?.Max.Z:F2})";
                    debugInfo += $"\nObstacle bounds: ({obstacleBB?.Min.X:F2},{obstacleBB?.Min.Y:F2},{obstacleBB?.Min.Z:F2}) - ({obstacleBB?.Max.X:F2},{obstacleBB?.Max.Y:F2},{obstacleBB?.Max.Z:F2})";
                    
                    result.Success = false;
                    result.Message = $"Không thể trích xuất profile.\n\nDebug:\n{debugInfo}";
                    return result;
                }

                // 5. Tạo Opening
                var openingResult = TryCreateOpeningWithResult(floor, openingProfile);
                if (openingResult.Success && !string.IsNullOrEmpty(profileMethod))
                {
                    openingResult.Message += $" (method: {profileMethod})";
                }
                return openingResult;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Message = $"Lỗi khi xử lý: {ex.Message}";
                result.Errors.Add(ex.Message);
                return result;
            }
        }

        /// <summary>
        /// Tạo profile từ BoundingBox (fallback khi không lấy được từ solid)
        /// </summary>
        private CurveArray GetProfileFromBoundingBox(BoundingBoxXYZ bbox, double z)
        {
            CurveArray curveArray = new CurveArray();
            
            try
            {
                XYZ p1 = new XYZ(bbox.Min.X, bbox.Min.Y, z);
                XYZ p2 = new XYZ(bbox.Max.X, bbox.Min.Y, z);
                XYZ p3 = new XYZ(bbox.Max.X, bbox.Max.Y, z);
                XYZ p4 = new XYZ(bbox.Min.X, bbox.Max.Y, z);
                
                curveArray.Append(Line.CreateBound(p1, p2));
                curveArray.Append(Line.CreateBound(p2, p3));
                curveArray.Append(Line.CreateBound(p3, p4));
                curveArray.Append(Line.CreateBound(p4, p1));
                
                return curveArray;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Thử tạo Opening trên sàn
        /// </summary>
        private bool TryCreateOpening(Floor floor, CurveArray openingProfile, FloorVoidCutterResult result)
        {
            try
            {
                using (Transaction t = new Transaction(_doc, "RBC: Tạo Opening Trên Sàn"))
                {
                    FailureHandlingOptions failOpt = t.GetFailureHandlingOptions();
                    failOpt.SetFailuresPreprocessor(new FloorOpeningFailureHandler());
                    t.SetFailureHandlingOptions(failOpt);

                    t.Start();

                    try
                    {
                        Opening opening = _doc.Create.NewOpening(floor, openingProfile, false);

                        if (opening != null)
                        {
                            t.Commit();
                            result.Success = true;
                            result.FloorsProcessed = 1;
                            result.ClashesCut = 1;
                            result.VoidsCreated = 1;
                            result.VoidFamilyIds.Add(opening.Id.IntegerValue);
                            result.Message = "Đã tạo Opening cắt sàn thành công!";
                            return true;
                        }
                        else
                        {
                            t.RollBack();
                            return false;
                        }
                    }
                    catch
                    {
                        if (t.HasStarted() && !t.HasEnded())
                            t.RollBack();
                        return false;
                    }
                }
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Tạo Opening và trả về result
        /// </summary>
        private FloorVoidCutterResult TryCreateOpeningWithResult(Floor floor, CurveArray openingProfile)
        {
            var result = new FloorVoidCutterResult();

            try
            {
                using (Transaction t = new Transaction(_doc, "RBC: Tạo Opening Trên Sàn"))
                {
                    FailureHandlingOptions failOpt = t.GetFailureHandlingOptions();
                    failOpt.SetFailuresPreprocessor(new FloorOpeningFailureHandler());
                    t.SetFailureHandlingOptions(failOpt);

                    t.Start();

                    try
                    {
                        Opening opening = _doc.Create.NewOpening(floor, openingProfile, false);

                        if (opening != null)
                        {
                            t.Commit();
                            result.Success = true;
                            result.FloorsProcessed = 1;
                            result.ClashesCut = 1;
                            result.VoidsCreated = 1;
                            result.VoidFamilyIds.Add(opening.Id.IntegerValue);
                            result.Message = "Đã tạo Opening cắt sàn thành công!";
                            return result;
                        }
                        else
                        {
                            t.RollBack();
                            result.Success = false;
                            result.Message = "Không thể tạo Opening - có thể profile không hợp lệ.";
                            return result;
                        }
                    }
                    catch (Exception ex)
                    {
                        if (t.HasStarted() && !t.HasEnded())
                            t.RollBack();
                        result.Success = false;
                        result.Message = $"Lỗi khi tạo Opening: {ex.Message}";
                        return result;
                    }
                }
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Message = $"Lỗi: {ex.Message}";
                return result;
            }
        }

        /// <summary>
        /// Xử lý cắt sàn KHÔNG TẠO TRANSACTION (dùng cho batch mode)
        /// Caller phải tự quản lý transaction
        /// </summary>
        public FloorVoidCutterResult ProcessSingleClashNoTransaction(Floor floor, Element obstacle)
        {
            var result = new FloorVoidCutterResult();

            if (floor == null || obstacle == null)
            {
                result.Success = false;
                result.Message = "Sàn hoặc obstacle không hợp lệ.";
                return result;
            }

            try
            {
                // 1. Lấy Solid của floor và obstacle
                Solid floorSolid = GetSolidFromElement(floor);
                Solid obstacleSolid = GetSolidFromElement(obstacle);
                
                if (floorSolid == null)
                {
                    result.Success = false;
                    result.Message = "Không thể lấy geometry của sàn.";
                    return result;
                }
                
                if (obstacleSolid == null)
                {
                    result.Success = false;
                    result.Message = "Không thể lấy geometry của obstacle.";
                    return result;
                }

                // Lấy thông tin BoundingBox
                BoundingBoxXYZ floorBB = floor.get_BoundingBox(null);
                BoundingBoxXYZ obstacleBB = obstacle.get_BoundingBox(null);
                double floorTopZ = floorBB?.Max.Z ?? 0;
                double floorBottomZ = floorBB?.Min.Z ?? 0;

                // 2. Thử tính INTERSECTION SOLID
                Solid intersectionSolid = null;
                try
                {
                    intersectionSolid = BooleanOperationsUtils.ExecuteBooleanOperation(
                        floorSolid, obstacleSolid, BooleanOperationsType.Intersect);
                    if (intersectionSolid == null || intersectionSolid.Volume < 1e-9)
                        intersectionSolid = null;
                }
                catch
                {
                    intersectionSolid = null;
                }

                // 3. Kiểm tra có intersection thực sự không
                if (intersectionSolid == null)
                {
                    bool hasIntersection = false;
                    try
                    {
                        var intersectFilter = new ElementIntersectsElementFilter(floor);
                        hasIntersection = intersectFilter.PassesFilter(obstacle);
                    }
                    catch { }

                    // Fallback: BoundingBox check
                    if (!hasIntersection && floorBB != null && obstacleBB != null)
                    {
                        double tolerance = 0.033;
                        bool xOverlap = floorBB.Min.X - tolerance <= obstacleBB.Max.X && 
                                        floorBB.Max.X + tolerance >= obstacleBB.Min.X;
                        bool yOverlap = floorBB.Min.Y - tolerance <= obstacleBB.Max.Y && 
                                        floorBB.Max.Y + tolerance >= obstacleBB.Min.Y;
                        bool zOverlap = floorBB.Min.Z - tolerance <= obstacleBB.Max.Z && 
                                        floorBB.Max.Z + tolerance >= obstacleBB.Min.Z;
                        hasIntersection = xOverlap && yOverlap && zOverlap;
                    }

                    if (!hasIntersection)
                    {
                        result.Success = false;
                        result.Message = "Không giao nhau.";
                        return result;
                    }
                }

                // 4. Lấy profile cho opening (nhiều fallback)
                CurveArray openingProfile = null;
                
                // 4a. Từ intersection solid
                if (intersectionSolid != null)
                {
                    openingProfile = GetProfileFromIntersectionSolid(intersectionSolid, floorTopZ);
                }
                
                // 4b. Project obstacle qua floor plane
                if (openingProfile == null || openingProfile.Size == 0)
                {
                    openingProfile = GetProfileByProjectingObstacle(obstacleSolid, floorTopZ, floorBottomZ);
                }
                
                // 4c. Tìm mặt ngang từ obstacle solid
                if (openingProfile == null || openingProfile.Size == 0)
                {
                    openingProfile = GetHorizontalProfileFromSolid(obstacleSolid, floor);
                }
                
                // 4d. BoundingBox của obstacle
                if (openingProfile == null || openingProfile.Size == 0)
                {
                    if (obstacleBB != null)
                    {
                        openingProfile = GetProfileFromBoundingBox(obstacleBB, floorTopZ);
                    }
                }

                if (openingProfile == null || openingProfile.Size == 0)
                {
                    result.Success = false;
                    result.Message = "Không thể trích xuất profile.";
                    return result;
                }

                // 5. QUAN TRỌNG: Validate và clip profile vào boundary của sàn
                // Đảm bảo opening không vượt ra ngoài biên sàn
                openingProfile = ClipProfileToFloorBoundary(openingProfile, floorBB, floorTopZ);
                
                if (openingProfile == null || openingProfile.Size < 3)
                {
                    result.Success = false;
                    result.Message = "Profile sau khi clip không hợp lệ.";
                    return result;
                }

                // 6. Validate profile curves liên tục và khép kín
                if (!ValidateCurveArrayClosure(openingProfile))
                {
                    // Thử sửa bằng cách tạo lại từ BoundingBox của intersection
                    if (intersectionSolid != null)
                    {
                        var intersectionBB = intersectionSolid.GetBoundingBox();
                        if (intersectionBB != null)
                        {
                            // Chuyển đổi BoundingBox từ local sang global coords nếu cần
                            openingProfile = GetProfileFromBoundingBox(
                                new BoundingBoxXYZ
                                {
                                    Min = intersectionBB.Transform.OfPoint(intersectionBB.Min),
                                    Max = intersectionBB.Transform.OfPoint(intersectionBB.Max)
                                }, floorTopZ);
                            openingProfile = ClipProfileToFloorBoundary(openingProfile, floorBB, floorTopZ);
                        }
                    }
                    
                    if (openingProfile == null || openingProfile.Size < 3)
                    {
                        result.Success = false;
                        result.Message = "Không thể tạo profile khép kín hợp lệ.";
                        return result;
                    }
                }

                // 7. Tạo Opening (không có transaction wrapper)
                Opening opening = _doc.Create.NewOpening(floor, openingProfile, false);

                if (opening != null)
                {
                    result.Success = true;
                    result.FloorsProcessed = 1;
                    result.ClashesCut = 1;
                    result.VoidsCreated = 1;
                    result.VoidFamilyIds.Add(opening.Id.IntegerValue);
                    result.Message = "OK";
                }
                else
                {
                    result.Success = false;
                    result.Message = "Không thể tạo Opening.";
                }

                return result;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Message = $"Lỗi: {ex.Message}";
                result.Errors.Add(ex.Message);
                return result;
            }
        }

        /// <summary>
        /// Trích xuất profile ngang từ Solid để tạo opening - OPTIMIZED
        /// </summary>
        private CurveArray GetHorizontalProfileFromSolid(Solid solid, Floor floor)
        {
            CurveArray curveArray = new CurveArray();

            try
            {
                // Lấy cao độ sàn từ bounding box
                double floorTopZ = floor.get_BoundingBox(null).Max.Z;

                // Tìm mặt nằm ngang nhanh nhất - dùng LINQ với early exit
                PlanarFace bestFace = null;
                double bestDistance = double.MaxValue;

                foreach (Face face in solid.Faces)
                {
                    if (!(face is PlanarFace planarFace)) continue;
                    
                    // Kiểm tra mặt nằm ngang
                    if (Math.Abs(planarFace.FaceNormal.Z) <= 0.9) continue;
                    
                    double distance = Math.Abs(planarFace.Origin.Z - floorTopZ);
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        bestFace = planarFace;
                        
                        // Early exit nếu tìm được mặt rất gần sàn
                        if (distance < 0.01) break;
                    }
                }

                if (bestFace == null) return null;

                // Lấy EdgeLoops và convert sang CurveArray - OPTIMIZED
                if (bestFace.EdgeLoops.Size == 0) return null;
                
                EdgeArray outerLoop = bestFace.EdgeLoops.get_Item(0);
                foreach (Edge edge in outerLoop)
                {
                    Curve projectedCurve = ProjectCurveToZ(edge.AsCurve(), floorTopZ);
                    if (projectedCurve != null)
                        curveArray.Append(projectedCurve);
                }

                return curveArray.Size > 0 ? curveArray : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Trích xuất profile từ INTERSECTION SOLID (giao giữa floor và obstacle)
        /// Đây là phương pháp chính xác nhất, đặc biệt cho dầm nghiêng
        /// </summary>
        private CurveArray GetProfileFromIntersectionSolid(Solid intersectionSolid, double targetZ)
        {
            CurveArray curveArray = new CurveArray();

            try
            {
                if (intersectionSolid == null || intersectionSolid.Faces.Size == 0)
                    return null;

                // Phương pháp 1: Tìm mặt TRÊN của intersection solid
                // Mặt trên là mặt nằm ngang (normal.Z gần 1) ở cao độ cao nhất
                PlanarFace topFace = null;
                double topZ = double.MinValue;

                // Phương pháp 2: Nếu không có mặt ngang, tìm mặt có diện tích lớn nhất
                Face largestFace = null;
                double largestArea = 0;

                foreach (Face face in intersectionSolid.Faces)
                {
                    double faceArea = face.Area;
                    
                    // Track mặt lớn nhất (fallback)
                    if (faceArea > largestArea)
                    {
                        largestArea = faceArea;
                        largestFace = face;
                    }

                    // Ưu tiên tìm mặt nằm ngang (normal.Z gần ±1)
                    if (face is PlanarFace planarFace)
                    {
                        double normalZ = planarFace.FaceNormal.Z;
                        if (Math.Abs(normalZ) > 0.9) // Mặt gần nằm ngang
                        {
                            // Lấy mặt có Z cao nhất (mặt trên)
                            double faceZ = planarFace.Origin.Z;
                            if (normalZ > 0.9 && faceZ > topZ)
                            {
                                topZ = faceZ;
                                topFace = planarFace;
                            }
                        }
                    }
                }

                // Chọn face để lấy profile
                Face selectedFace = topFace ?? largestFace;
                if (selectedFace == null || selectedFace.EdgeLoops.Size == 0)
                    return null;

                // Lấy outer edge loop
                EdgeArray outerLoop = selectedFace.EdgeLoops.get_Item(0);
                
                // Xác định Z để project curves
                // Ưu tiên dùng targetZ (mặt trên của sàn), nếu không thì dùng Z của mặt đã chọn
                double projectZ = targetZ;
                if (topFace != null)
                {
                    // Dùng Z gần nhất với sàn top hoặc Z của mặt intersection
                    projectZ = Math.Min(targetZ, topZ);
                }

                // Project tất cả edges về mặt phẳng Z target
                foreach (Edge edge in outerLoop)
                {
                    Curve originalCurve = edge.AsCurve();
                    Curve projectedCurve = ProjectCurveToZ(originalCurve, projectZ);
                    if (projectedCurve != null)
                    {
                        curveArray.Append(projectedCurve);
                    }
                }

                // Nếu không có curve nào được project, thử fallback
                if (curveArray.Size == 0 && largestFace != null && largestFace != selectedFace)
                {
                    EdgeArray fallbackLoop = largestFace.EdgeLoops.get_Item(0);
                    foreach (Edge edge in fallbackLoop)
                    {
                        Curve projectedCurve = ProjectCurveToZ(edge.AsCurve(), projectZ);
                        if (projectedCurve != null)
                        {
                            curveArray.Append(projectedCurve);
                        }
                    }
                }

                return curveArray.Size > 0 ? curveArray : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Lấy profile bằng cách project obstacle solid qua floor plane
        /// Phương pháp này hoạt động tốt cho dầm nghiêng khi Boolean thất bại
        /// </summary>
        private CurveArray GetProfileByProjectingObstacle(Solid obstacleSolid, double floorTopZ, double floorBottomZ)
        {
            try
            {
                if (obstacleSolid == null) return null;

                // Thu thập tất cả các điểm của obstacle solid nằm trong khoảng Z của sàn
                var pointsInFloorRange = new List<XYZ>();
                double tolerance = 0.1; // ~30mm tolerance
                
                foreach (Face face in obstacleSolid.Faces)
                {
                    EdgeArrayArray edgeLoops = face.EdgeLoops;
                    for (int i = 0; i < edgeLoops.Size; i++)
                    {
                        EdgeArray loop = edgeLoops.get_Item(i);
                        foreach (Edge edge in loop)
                        {
                            Curve edgeCurve = edge.AsCurve();
                            XYZ start = edgeCurve.GetEndPoint(0);
                            XYZ end = edgeCurve.GetEndPoint(1);
                            
                            // Kiểm tra xem edge có cắt qua khoảng Z của sàn không
                            double minZ = Math.Min(start.Z, end.Z);
                            double maxZ = Math.Max(start.Z, end.Z);
                            
                            if (maxZ >= floorBottomZ - tolerance && minZ <= floorTopZ + tolerance)
                            {
                                // Edge này giao với sàn, thêm projection points
                                pointsInFloorRange.Add(new XYZ(start.X, start.Y, floorTopZ));
                                pointsInFloorRange.Add(new XYZ(end.X, end.Y, floorTopZ));
                            }
                        }
                    }
                }

                if (pointsInFloorRange.Count < 3)
                    return null;

                // Loại bỏ các điểm trùng lặp
                var uniquePoints = new List<XYZ>();
                foreach (var pt in pointsInFloorRange)
                {
                    bool isDuplicate = false;
                    foreach (var existingPt in uniquePoints)
                    {
                        if (pt.DistanceTo(existingPt) < 0.01) // ~3mm
                        {
                            isDuplicate = true;
                            break;
                        }
                    }
                    if (!isDuplicate)
                        uniquePoints.Add(pt);
                }

                if (uniquePoints.Count < 3)
                    return null;

                // Tính Convex Hull để tạo profile khép kín
                var hullPoints = ComputeConvexHull2D(uniquePoints);
                if (hullPoints == null || hullPoints.Count < 3)
                    return null;

                // Tạo CurveArray từ convex hull
                CurveArray curveArray = new CurveArray();
                for (int i = 0; i < hullPoints.Count; i++)
                {
                    XYZ p1 = hullPoints[i];
                    XYZ p2 = hullPoints[(i + 1) % hullPoints.Count];
                    
                    if (p1.DistanceTo(p2) > 0.001) // Tránh line có độ dài 0
                    {
                        curveArray.Append(Line.CreateBound(p1, p2));
                    }
                }

                return curveArray.Size >= 3 ? curveArray : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Tính Convex Hull 2D (thuật toán Graham Scan đơn giản)
        /// </summary>
        private List<XYZ> ComputeConvexHull2D(List<XYZ> points)
        {
            if (points == null || points.Count < 3)
                return points;

            // Tìm điểm có Y nhỏ nhất (và X nhỏ nhất nếu Y bằng nhau)
            XYZ pivot = points[0];
            foreach (var pt in points)
            {
                if (pt.Y < pivot.Y || (Math.Abs(pt.Y - pivot.Y) < 0.0001 && pt.X < pivot.X))
                    pivot = pt;
            }

            // Sắp xếp theo góc polar angle so với pivot
            var sortedPoints = points
                .Where(p => p.DistanceTo(pivot) > 0.001)
                .OrderBy(p => Math.Atan2(p.Y - pivot.Y, p.X - pivot.X))
                .ThenBy(p => p.DistanceTo(pivot))
                .ToList();

            if (sortedPoints.Count < 2)
                return new List<XYZ> { pivot };

            // Graham Scan
            var hull = new List<XYZ> { pivot, sortedPoints[0] };

            for (int i = 1; i < sortedPoints.Count; i++)
            {
                XYZ current = sortedPoints[i];
                
                // Loại bỏ các điểm tạo góc rẽ phải
                while (hull.Count >= 2)
                {
                    XYZ top = hull[hull.Count - 1];
                    XYZ secondTop = hull[hull.Count - 2];
                    double cross = CrossProduct2D(secondTop, top, current);
                    
                    if (cross <= 0) // Rẽ phải hoặc thẳng
                        hull.RemoveAt(hull.Count - 1);
                    else
                        break;
                }
                
                hull.Add(current);
            }

            return hull.Count >= 3 ? hull : null;
        }

        /// <summary>
        /// Tính cross product 2D: (b-a) x (c-a)
        /// Dương = rẽ trái, Âm = rẽ phải, 0 = thẳng
        /// </summary>
        private double CrossProduct2D(XYZ a, XYZ b, XYZ c)
        {
            return (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        }

        /// <summary>
        /// Project curve về mặt phẳng Z - OPTIMIZED
        /// </summary>
        private Curve ProjectCurveToZ(Curve curve, double z)
        {
            try
            {
                XYZ start = curve.GetEndPoint(0);
                XYZ end = curve.GetEndPoint(1);

                XYZ newStart = new XYZ(start.X, start.Y, z);
                XYZ newEnd = new XYZ(end.X, end.Y, z);

                // Skip nếu 2 điểm trùng nhau
                if (newStart.DistanceTo(newEnd) < 0.001)
                    return null;

                // Line là trường hợp phổ biến nhất - xử lý trước
                if (!(curve is Arc arc))
                    return Line.CreateBound(newStart, newEnd);

                // Arc: project mid-point để tạo arc mới
                try
                {
                    XYZ mid = curve.Evaluate(0.5, true);
                    XYZ newMid = new XYZ(mid.X, mid.Y, z);
                    return Arc.Create(newStart, newEnd, newMid);
                }
                catch
                {
                    // Fallback sang line nếu arc không tạo được
                    return Line.CreateBound(newStart, newEnd);
                }
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Clip profile vào boundary của sàn để đảm bảo opening không vượt ra ngoài
        /// </summary>
        private CurveArray ClipProfileToFloorBoundary(CurveArray profile, BoundingBoxXYZ floorBB, double z)
        {
            if (profile == null || profile.Size == 0 || floorBB == null)
                return profile;

            try
            {
                // Lấy min/max của profile hiện tại
                double profileMinX = double.MaxValue, profileMinY = double.MaxValue;
                double profileMaxX = double.MinValue, profileMaxY = double.MinValue;
                
                foreach (Curve curve in profile)
                {
                    XYZ start = curve.GetEndPoint(0);
                    XYZ end = curve.GetEndPoint(1);
                    
                    profileMinX = Math.Min(profileMinX, Math.Min(start.X, end.X));
                    profileMinY = Math.Min(profileMinY, Math.Min(start.Y, end.Y));
                    profileMaxX = Math.Max(profileMaxX, Math.Max(start.X, end.X));
                    profileMaxY = Math.Max(profileMaxY, Math.Max(start.Y, end.Y));
                }

                // Kiểm tra xem profile có vượt ra ngoài floor boundary không
                double margin = 0.01; // ~3mm margin để tránh edge case
                double floorMinX = floorBB.Min.X + margin;
                double floorMinY = floorBB.Min.Y + margin;
                double floorMaxX = floorBB.Max.X - margin;
                double floorMaxY = floorBB.Max.Y - margin;

                bool needsClipping = profileMinX < floorMinX || profileMinY < floorMinY ||
                                     profileMaxX > floorMaxX || profileMaxY > floorMaxY;

                if (!needsClipping)
                    return profile; // Profile đã nằm trong floor boundary

                // Clip profile bằng cách tạo rectangle mới từ intersection của profile BB và floor BB
                double clippedMinX = Math.Max(profileMinX, floorMinX);
                double clippedMinY = Math.Max(profileMinY, floorMinY);
                double clippedMaxX = Math.Min(profileMaxX, floorMaxX);
                double clippedMaxY = Math.Min(profileMaxY, floorMaxY);

                // Kiểm tra xem clipped area có hợp lệ không (có diện tích > 0)
                double minSize = 0.033; // ~10mm minimum
                if (clippedMaxX - clippedMinX < minSize || clippedMaxY - clippedMinY < minSize)
                    return null; // Profile quá nhỏ sau khi clip

                // Tạo rectangle profile mới từ clipped bounds
                return CreateRectangleProfile(clippedMinX, clippedMinY, clippedMaxX, clippedMaxY, z);
            }
            catch
            {
                return profile; // Trả về profile gốc nếu có lỗi
            }
        }

        /// <summary>
        /// Tạo CurveArray rectangle từ 4 điểm
        /// </summary>
        private CurveArray CreateRectangleProfile(double minX, double minY, double maxX, double maxY, double z)
        {
            CurveArray curveArray = new CurveArray();
            
            XYZ p1 = new XYZ(minX, minY, z);
            XYZ p2 = new XYZ(maxX, minY, z);
            XYZ p3 = new XYZ(maxX, maxY, z);
            XYZ p4 = new XYZ(minX, maxY, z);
            
            curveArray.Append(Line.CreateBound(p1, p2));
            curveArray.Append(Line.CreateBound(p2, p3));
            curveArray.Append(Line.CreateBound(p3, p4));
            curveArray.Append(Line.CreateBound(p4, p1));
            
            return curveArray;
        }

        /// <summary>
        /// Validate xem CurveArray có khép kín không (curves nối liền nhau)
        /// </summary>
        private bool ValidateCurveArrayClosure(CurveArray curves)
        {
            if (curves == null || curves.Size < 3)
                return false;

            try
            {
                double tolerance = 0.01; // ~3mm tolerance
                
                // Kiểm tra từng curve có nối với curve tiếp theo không
                for (int i = 0; i < curves.Size; i++)
                {
                    Curve current = curves.get_Item(i);
                    Curve next = curves.get_Item((i + 1) % curves.Size);
                    
                    XYZ currentEnd = current.GetEndPoint(1);
                    XYZ nextStart = next.GetEndPoint(0);
                    
                    if (currentEnd.DistanceTo(nextStart) > tolerance)
                        return false;
                }
                
                return true;
            }
            catch
            {
                return false;
            }
        }

        #endregion
    }

    /// <summary>
    /// Helper class để xử lý Load Family
    /// </summary>
    public class VoidFamilyLoadOptions : IFamilyLoadOptions
    {
        public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues)
        {
            overwriteParameterValues = true;
            return true;
        }

        public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues)
        {
            source = FamilySource.Family;
            overwriteParameterValues = true;
            return true;
        }
    }

    /// <summary>
    /// FailureHandler để tự động xử lý warnings và errors khi tạo Opening
    /// Quan trọng: Rollback transaction khi có error để tránh corrupt model
    /// </summary>
    public class FloorOpeningFailureHandler : IFailuresPreprocessor
    {
        public bool HasError { get; private set; } = false;
        public string ErrorMessage { get; private set; } = "";

        public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
        {
            IList<FailureMessageAccessor> failures = failuresAccessor.GetFailureMessages();

            foreach (FailureMessageAccessor failure in failures)
            {
                FailureSeverity severity = failure.GetSeverity();

                // Xử lý Warning - tự động xoá
                if (severity == FailureSeverity.Warning)
                {
                    failuresAccessor.DeleteWarning(failure);
                }
                // Xử lý Error - ROLLBACK để tránh corrupt model
                else if (severity == FailureSeverity.Error)
                {
                    HasError = true;
                    ErrorMessage = failure.GetDescriptionText();
                    
                    // Rollback transaction để tránh corrupt model
                    // Không cố gắng resolve vì có thể gây corrupt
                    return FailureProcessingResult.ProceedWithRollBack;
                }
            }

            return FailureProcessingResult.Continue;
        }
    }
}


