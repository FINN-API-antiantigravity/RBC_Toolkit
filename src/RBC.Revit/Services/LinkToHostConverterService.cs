// RBC_LinkToHostConverter - Version: V2.0
// Chuyển đối tượng từ Revit Link thành Family Instance (Generic Model) trong Host
// Tạo FreeFormElement trong Family → có thể Join Geometry
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using RBC.Revit.Utils;

namespace RBC.Revit.Services
{
    /// <summary>
    /// Kết quả chuyển đổi
    /// </summary>
    public class LinkConvertResult
    {
        public bool Success { get; set; }
        public int ConvertedCount { get; set; }
        public int SkippedCount { get; set; }
        public string Message { get; set; }
        public List<ElementId> CreatedIds { get; set; } = new List<ElementId>();
    }

    /// <summary>
    /// Thông tin Category để hiển thị UI
    /// </summary>
    public class LinkCategoryInfo
    {
        public string Name { get; set; }
        public ElementId CategoryId { get; set; }
        public int Count { get; set; }
        public bool IsChecked { get; set; } = true;
        public string DisplayName => $"{Name} ({Count})";
    }

    /// <summary>
    /// Service chính: chuyển đối tượng Link → Family Instance (Generic Model) trong Host
    /// Tạo FreeFormElement Family → hỗ trợ Join Geometry
    /// 3 modes: Window Selection, Active View, All with Category Filter
    /// </summary>
    public class LinkToHostConverterService
    {
        private readonly Document _hostDoc;
        private readonly Application _app;

        public LinkToHostConverterService(Document hostDoc, Application app = null)
        {
            _hostDoc = hostDoc;
            _app = app ?? hostDoc.Application;
        }

        #region Mode 1: Window Selection (Quét chọn)

        /// <summary>
        /// Chuyển đổi các đối tượng Link nằm trong vùng quét chọn (PickBox)
        /// Thuật toán: Tạo Virtual Solid → Inverse Transform → ElementIntersectsSolidFilter
        /// </summary>
        public LinkConvertResult ConvertByWindowSelection(
            RevitLinkInstance linkInstance, 
            PickedBox pickedBox)
        {
            if (linkInstance == null || pickedBox == null)
                return new LinkConvertResult { Message = "Thiếu thông tin Link hoặc vùng chọn." };

            Document linkedDoc = linkInstance.GetLinkDocument();
            if (linkedDoc == null)
                return new LinkConvertResult { Message = "Không truy cập được Link Document." };

            Transform linkTransform = CoordinateTransformer.GetLinkTransform(linkInstance);

            try
            {
                // STEP 1: Tạo Virtual Solid từ PickBox (trong Host coordinate)
                XYZ min = pickedBox.Min;
                XYZ max = pickedBox.Max;

                // Normalize min/max
                double xMin = Math.Min(min.X, max.X);
                double yMin = Math.Min(min.Y, max.Y);
                double xMax = Math.Max(min.X, max.X);
                double yMax = Math.Max(min.Y, max.Y);

                // Z range: bao trùm toàn bộ mô hình (± 1000 feet ≈ ± 300m)
                double zMin = -1000;
                double zMax = 1000;

                Solid virtualSolid = CreateBoxSolid(xMin, yMin, zMin, xMax, yMax, zMax);
                if (virtualSolid == null)
                    return new LinkConvertResult { Message = "Không thể tạo vùng chọn 3D." };

                // STEP 2: Inverse Transform — đưa vùng chọn về hệ tọa độ Link
                Solid inverseSolid = SolidUtils.CreateTransformed(virtualSolid, linkTransform.Inverse);

                // STEP 3: Filter elements trong Link bằng Solid intersection
                var collector = new FilteredElementCollector(linkedDoc)
                    .WherePasses(new ElementIntersectsSolidFilter(inverseSolid))
                    .WhereElementIsNotElementType();

                var elements = collector.ToElements();

                // STEP 4: Chuyển đổi
                return ConvertElements(elements, linkTransform, linkedDoc);
            }
            catch (Exception ex)
            {
                return new LinkConvertResult { Message = $"Lỗi quét chọn: {ex.Message}" };
            }
        }

        /// <summary>
        /// Tạo khối hộp Solid từ 6 thông số min/max
        /// </summary>
        private Solid CreateBoxSolid(double xMin, double yMin, double zMin,
                                      double xMax, double yMax, double zMax)
        {
            try
            {
                // Tạo CurveLoop hình chữ nhật trên mặt phẳng Z = zMin
                XYZ p0 = new XYZ(xMin, yMin, zMin);
                XYZ p1 = new XYZ(xMax, yMin, zMin);
                XYZ p2 = new XYZ(xMax, yMax, zMin);
                XYZ p3 = new XYZ(xMin, yMax, zMin);

                CurveLoop loop = new CurveLoop();
                loop.Append(Line.CreateBound(p0, p1));
                loop.Append(Line.CreateBound(p1, p2));
                loop.Append(Line.CreateBound(p2, p3));
                loop.Append(Line.CreateBound(p3, p0));

                double height = zMax - zMin;

                return GeometryCreationUtilities.CreateExtrusionGeometry(
                    new List<CurveLoop> { loop }, XYZ.BasisZ, height);
            }
            catch
            {
                return null;
            }
        }

        #endregion

        #region Mode 2: Active View

        /// <summary>
        /// Chuyển đổi tất cả đối tượng Link hiển thị trong View hiện tại
        /// Ưu tiên Revit 2024+ API, fallback Solid intersection
        /// </summary>
        public LinkConvertResult ConvertByActiveView(
            RevitLinkInstance linkInstance,
            View activeView)
        {
            if (linkInstance == null || activeView == null)
                return new LinkConvertResult { Message = "Thiếu thông tin Link hoặc View." };

            Document linkedDoc = linkInstance.GetLinkDocument();
            if (linkedDoc == null)
                return new LinkConvertResult { Message = "Không truy cập được Link Document." };

            Transform linkTransform = CoordinateTransformer.GetLinkTransform(linkInstance);

            try
            {
                IList<Element> elements = null;

                // Thử Revit 2024+ API: FilteredElementCollector(hostDoc, viewId, linkId)
                try
                {
                    var collector = new FilteredElementCollector(_hostDoc, activeView.Id, linkInstance.Id)
                        .WhereElementIsNotElementType();

                    elements = collector.ToElements();
                    System.Diagnostics.Debug.WriteLine(
                        $"[LinkToHost] Revit 2024+ API: found {elements.Count} elements");
                }
                catch (Autodesk.Revit.Exceptions.ArgumentException)
                {
                    // Fallback: Revit < 2024 — dùng View bounds + Solid intersection
                    System.Diagnostics.Debug.WriteLine(
                        "[LinkToHost] Fallback to Solid intersection (pre-2024 API)");
                    elements = CollectByViewBounds(linkedDoc, activeView, linkTransform);
                }

                if (elements == null || elements.Count == 0)
                    return new LinkConvertResult { Message = "Không tìm thấy đối tượng trong View." };

                return ConvertElements(elements, linkTransform, linkedDoc);
            }
            catch (Exception ex)
            {
                return new LinkConvertResult { Message = $"Lỗi xử lý View: {ex.Message}" };
            }
        }

        /// <summary>
        /// Fallback cho Revit < 2024: dùng View BoundingBox làm Virtual Solid
        /// </summary>
        private IList<Element> CollectByViewBounds(Document linkedDoc, View view, Transform linkTransform)
        {
            try
            {
                BoundingBoxXYZ viewBox = view.CropBox;
                if (viewBox == null)
                {
                    // Nếu view không có CropBox, lấy tất cả
                    return new FilteredElementCollector(linkedDoc)
                        .WhereElementIsNotElementType()
                        .ToElements();
                }

                // Tạo Solid từ CropBox
                Transform viewTransform = viewBox.Transform;
                XYZ min = viewBox.Min;
                XYZ max = viewBox.Max;

                // Convert từ View local coords sang World coords
                XYZ worldMin = viewTransform.OfPoint(min);
                XYZ worldMax = viewTransform.OfPoint(max);

                double xMin = Math.Min(worldMin.X, worldMax.X);
                double yMin = Math.Min(worldMin.Y, worldMax.Y);
                double xMax = Math.Max(worldMin.X, worldMax.X);
                double yMax = Math.Max(worldMin.Y, worldMax.Y);

                // Z range: dùng view range nếu có, fallback toàn bộ
                double zMin = Math.Min(worldMin.Z, worldMax.Z) - 100;
                double zMax = Math.Max(worldMin.Z, worldMax.Z) + 100;

                Solid viewSolid = CreateBoxSolid(xMin, yMin, zMin, xMax, yMax, zMax);
                if (viewSolid == null)
                {
                    return new FilteredElementCollector(linkedDoc)
                        .WhereElementIsNotElementType()
                        .ToElements();
                }

                // Inverse transform về Link space
                Solid inverseSolid = SolidUtils.CreateTransformed(viewSolid, linkTransform.Inverse);

                return new FilteredElementCollector(linkedDoc)
                    .WherePasses(new ElementIntersectsSolidFilter(inverseSolid))
                    .WhereElementIsNotElementType()
                    .ToElements();
            }
            catch
            {
                // Ultimate fallback: lấy tất cả
                return new FilteredElementCollector(linkedDoc)
                    .WhereElementIsNotElementType()
                    .ToElements();
            }
        }

        #endregion

        #region Mode 3: All with Category Filter

        /// <summary>
        /// Quét tất cả Category có dữ liệu trong Link Document
        /// Chỉ trả về CategoryType.Model + có element thực tế
        /// </summary>
        public List<LinkCategoryInfo> GetAvailableCategories(RevitLinkInstance linkInstance)
        {
            var result = new List<LinkCategoryInfo>();

            Document linkedDoc = linkInstance?.GetLinkDocument();
            if (linkedDoc == null) return result;

            try
            {
                // Thu thập tất cả instances (không lấy Types)
                var allElements = new FilteredElementCollector(linkedDoc)
                    .WhereElementIsNotElementType()
                    .WhereElementIsViewIndependent()
                    .ToElements();

                // Nhóm theo Category, chỉ lấy Model categories
                var categoryGroups = new Dictionary<int, LinkCategoryInfo>();

                foreach (var elem in allElements)
                {
                    Category cat = elem.Category;
                    if (cat == null) continue;
                    if (cat.CategoryType != CategoryType.Model) continue;

                    // Bỏ qua các category hệ thống không có hình học
                    int catId = cat.Id.IntegerValue;
                    if (IsSystemCategory(catId)) continue;

                    if (!categoryGroups.ContainsKey(catId))
                    {
                        categoryGroups[catId] = new LinkCategoryInfo
                        {
                            Name = cat.Name,
                            CategoryId = cat.Id,
                            Count = 0,
                            IsChecked = true
                        };
                    }
                    categoryGroups[catId].Count++;
                }

                result = categoryGroups.Values
                    .OrderBy(c => c.Name)
                    .ToList();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[LinkToHost] GetCategories error: {ex.Message}");
            }

            return result;
        }

        /// <summary>
        /// Chuyển đổi theo danh sách Category đã chọn
        /// Dùng ElementMulticategoryFilter (Quick Filter — cực nhanh)
        /// </summary>
        public LinkConvertResult ConvertByCategories(
            RevitLinkInstance linkInstance,
            List<ElementId> selectedCategoryIds)
        {
            if (linkInstance == null || selectedCategoryIds == null || selectedCategoryIds.Count == 0)
                return new LinkConvertResult { Message = "Chưa chọn Category nào." };

            Document linkedDoc = linkInstance.GetLinkDocument();
            if (linkedDoc == null)
                return new LinkConvertResult { Message = "Không truy cập được Link Document." };

            Transform linkTransform = CoordinateTransformer.GetLinkTransform(linkInstance);

            try
            {
                // ElementMulticategoryFilter = Quick Filter, xử lý ở tầng Native C++
                var multiCatFilter = new ElementMulticategoryFilter(
                    (ICollection<ElementId>)selectedCategoryIds);

                var elements = new FilteredElementCollector(linkedDoc)
                    .WherePasses(multiCatFilter)
                    .WhereElementIsNotElementType()
                    .WhereElementIsViewIndependent()
                    .ToElements();

                if (elements.Count == 0)
                    return new LinkConvertResult { Message = "Không tìm thấy đối tượng nào thuộc Category đã chọn." };

                return ConvertElements(elements, linkTransform, linkedDoc);
            }
            catch (Exception ex)
            {
                return new LinkConvertResult { Message = $"Lỗi chuyển đổi: {ex.Message}" };
            }
        }

        #endregion

        #region Core Converter

        // Cache template path — tìm 1 lần duy nhất
        private static string _cachedTemplatePath;
        // Giới hạn edge an toàn cho 1 Family (Revit limit ~30K, dùng 20K để an toàn)
        private const int MAX_EDGES_PER_FAMILY = 20000;

        /// <summary>
        /// Trích xuất Solid từ tất cả Elements, tạo Family Instance (joinable)
        /// Tự động chia nhỏ nếu vượt giới hạn edge của Revit
        /// </summary>
        private LinkConvertResult ConvertElements(
            IList<Element> elements, 
            Transform linkTransform, 
            Document linkedDoc)
        {
            var result = new LinkConvertResult();
            int processedCount = 0;
            int skippedCount = 0;

            // Tìm template 1 lần duy nhất (cache)
            if (_cachedTemplatePath == null || !File.Exists(_cachedTemplatePath))
            {
                _cachedTemplatePath = FindGenericModelTemplate();
            }
            if (_cachedTemplatePath == null)
            {
                return new LinkConvertResult
                {
                    Message = "Không tìm thấy Generic Model Family Template. Kiểm tra cài đặt Revit."
                };
            }

            // STEP 1: Thu thập tất cả solid đã transform (cần biết edge count trước)
            var allSolids = new List<Solid>();

            Options geoOpt = new Options
            {
                DetailLevel = ViewDetailLevel.Medium,
                ComputeReferences = false,
                IncludeNonVisibleObjects = false
            };

            foreach (Element elem in elements)
            {
                try
                {
                    GeometryElement geoElem = elem.get_Geometry(geoOpt);
                    if (geoElem == null) { skippedCount++; continue; }

                    bool hasGeometry = false;
                    foreach (var solid in IterateSolids(geoElem))
                    {
                        Solid transformed = SolidUtils.CreateTransformed(solid, linkTransform);
                        if (transformed != null && transformed.Volume > 1e-9)
                        {
                            allSolids.Add(transformed);
                            hasGeometry = true;
                        }
                    }

                    if (hasGeometry) processedCount++;
                    else skippedCount++;
                }
                catch { skippedCount++; }
            }

            if (allSolids.Count == 0)
            {
                return new LinkConvertResult
                {
                    Message = $"Không trích xuất được hình khối nào (đã bỏ qua {skippedCount} đối tượng)."
                };
            }

            // STEP 2: Chia solid thành các batch theo giới hạn edge
            var batches = SplitByEdgeCount(allSolids);

            // STEP 3: Tạo Family → Load → Place cho từng batch
            string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var tempFiles = new List<string>();

            try
            {
                using (Transaction t = new Transaction(_hostDoc, "RBC: Link to Host"))
                {
                    t.Start();

                    for (int batchIdx = 0; batchIdx < batches.Count; batchIdx++)
                    {
                        var batch = batches[batchIdx];
                        string familyName = batches.Count == 1
                            ? $"RBC_Linked_{timestamp}"
                            : $"RBC_Linked_{timestamp}_P{batchIdx + 1}";
                        string tempRfaPath = Path.Combine(Path.GetTempPath(), familyName + ".rfa");
                        tempFiles.Add(tempRfaPath);

                        // Tạo Family Document
                        Document familyDoc = _app.NewFamilyDocument(_cachedTemplatePath);
                        try
                        {
                            using (Transaction ft = new Transaction(familyDoc, "Create Geometry"))
                            {
                                ft.Start();
                                foreach (var solid in batch)
                                {
                                    FreeFormElement.Create(familyDoc, solid);
                                }
                                ft.Commit();
                            }

                            familyDoc.SaveAs(tempRfaPath, new SaveAsOptions
                            {
                                OverwriteExistingFile = true,
                                Compact = false
                            });
                        }
                        finally
                        {
                            familyDoc.Close(false);
                        }

                        // Load + Place
                        Family family = null;
                        _hostDoc.LoadFamily(tempRfaPath, new FamilyLoadOverwriter(), out family);

                        if (family == null) continue;

                        FamilySymbol symbol = null;
                        foreach (ElementId sid in family.GetFamilySymbolIds())
                        {
                            symbol = _hostDoc.GetElement(sid) as FamilySymbol;
                            break;
                        }
                        if (symbol == null) continue;

                        if (!symbol.IsActive) symbol.Activate();

                        FamilyInstance instance = _hostDoc.Create.NewFamilyInstance(
                            XYZ.Zero, symbol,
                            Autodesk.Revit.DB.Structure.StructuralType.NonStructural);

                        result.CreatedIds.Add(instance.Id);
                    }

                    t.Commit();
                }

                result.Success = true;
                result.ConvertedCount = processedCount;
                result.SkippedCount = skippedCount;

                string partInfo = batches.Count > 1
                    ? $" (chia thành {batches.Count} phần do giới hạn Revit)"
                    : "";

                result.Message = $"Đã tạo {result.CreatedIds.Count} Generic Model (Family) từ {processedCount} đối tượng{partInfo}. " +
                                 $"Có thể Join Geometry. Bỏ qua {skippedCount}.";
                return result;
            }
            catch (Exception ex)
            {
                return new LinkConvertResult { Message = $"Lỗi tạo Family: {ex.Message}" };
            }
            finally
            {
                // Xóa tất cả file tạm
                foreach (var f in tempFiles)
                {
                    try { if (File.Exists(f)) File.Delete(f); } catch { }
                }
            }
        }

        /// <summary>
        /// Chia danh sách Solid thành các batch, mỗi batch không vượt MAX_EDGES_PER_FAMILY
        /// </summary>
        private List<List<Solid>> SplitByEdgeCount(List<Solid> solids)
        {
            var batches = new List<List<Solid>>();
            var currentBatch = new List<Solid>();
            int currentEdges = 0;

            foreach (var solid in solids)
            {
                int edgeCount = solid.Edges.Size;

                // Nếu batch hiện tại + solid mới vượt giới hạn → tạo batch mới
                if (currentBatch.Count > 0 && currentEdges + edgeCount > MAX_EDGES_PER_FAMILY)
                {
                    batches.Add(currentBatch);
                    currentBatch = new List<Solid>();
                    currentEdges = 0;
                }

                currentBatch.Add(solid);
                currentEdges += edgeCount;
            }

            if (currentBatch.Count > 0)
                batches.Add(currentBatch);

            System.Diagnostics.Debug.WriteLine(
                $"[LinkToHost] Split: {solids.Count} solids → {batches.Count} batch(es)");

            return batches;
        }

        /// <summary>
        /// Iterator trích xuất Solid — yield return, không tạo List trung gian
        /// Xử lý cả GeometryInstance (Family nested geometry)
        /// </summary>
        private IEnumerable<Solid> IterateSolids(GeometryElement geoElem)
        {
            foreach (GeometryObject geoObj in geoElem)
            {
                if (geoObj is Solid solid && solid.Volume > 1e-9)
                {
                    yield return solid;
                }
                else if (geoObj is GeometryInstance geoInst)
                {
                    GeometryElement instanceGeo = geoInst.GetInstanceGeometry();
                    if (instanceGeo != null)
                    {
                        foreach (var innerSolid in IterateSolids(instanceGeo))
                        {
                            yield return innerSolid;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Tìm Generic Model Family template (.rft)
        /// Tự động dò theo ngôn ngữ Revit
        /// </summary>
        private string FindGenericModelTemplate()
        {
            string templateDir = _app.FamilyTemplatePath;

            if (string.IsNullOrEmpty(templateDir) || !Directory.Exists(templateDir))
                return null;

            // Các tên template phổ biến (EN, VI, và pattern chung)
            var templateNames = new[]
            {
                "Metric Generic Model.rft",
                "Generic Model.rft",
                "Mô hình chung hệ mét.rft",
                "Mô hình Chung.rft",
            };

            // Tìm trực tiếp trong thư mục template
            foreach (var name in templateNames)
            {
                string path = Path.Combine(templateDir, name);
                if (File.Exists(path)) return path;
            }

            // Tìm đệ quy trong tất cả subdirectory
            try
            {
                var allRft = Directory.GetFiles(templateDir, "*.rft", SearchOption.AllDirectories);
                
                var genericTemplate = allRft.FirstOrDefault(f =>
                    Path.GetFileName(f).IndexOf("Generic", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    Path.GetFileName(f).IndexOf("Model", StringComparison.OrdinalIgnoreCase) >= 0);

                if (genericTemplate != null) return genericTemplate;
                if (allRft.Length > 0) return allRft[0];
            }
            catch { }

            return null;
        }

        /// <summary>
        /// IFamilyLoadOptions — tự động overwrite khi family trùng tên
        /// </summary>
        private class FamilyLoadOverwriter : IFamilyLoadOptions
        {
            public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues)
            {
                overwriteParameterValues = true;
                return true;
            }

            public bool OnSharedFamilyFound(
                Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues)
            {
                source = FamilySource.Family;
                overwriteParameterValues = true;
                return true;
            }
        }


        /// <summary>
        /// Trích xuất tất cả Solid có thể tích từ Element
        /// Hỗ trợ cả Solid trực tiếp và GeometryInstance (Family symbols)
        /// </summary>
        private List<Solid> ExtractSolids(Element elem)
        {
            var solids = new List<Solid>();

            Options geoOpt = new Options
            {
                DetailLevel = ViewDetailLevel.Fine,
                ComputeReferences = false,
                IncludeNonVisibleObjects = false
            };

            GeometryElement geoElem = elem.get_Geometry(geoOpt);
            if (geoElem == null) return solids;

            ExtractSolidsRecursive(geoElem, solids);

            return solids;
        }

        /// <summary>
        /// Đệ quy trích xuất Solid từ GeometryElement
        /// Xử lý cả GeometryInstance (Family) — dùng GetInstanceGeometry() 
        /// (trả geometry đã transform theo instance placement)
        /// </summary>
        private void ExtractSolidsRecursive(GeometryElement geoElem, List<Solid> solids)
        {
            foreach (GeometryObject geoObj in geoElem)
            {
                if (geoObj is Solid solid && solid.Volume > 1e-9)
                {
                    solids.Add(solid);
                }
                else if (geoObj is GeometryInstance geoInst)
                {
                    // GetInstanceGeometry() trả geometry ĐÃ transform theo instance placement
                    // (khác với GetSymbolGeometry() trả geometry gốc)
                    GeometryElement instanceGeo = geoInst.GetInstanceGeometry();
                    if (instanceGeo != null)
                    {
                        ExtractSolidsRecursive(instanceGeo, solids);
                    }
                }
            }
        }

        /// <summary>
        /// Kiểm tra Category có phải là category hệ thống không có giá trị 3D không
        /// </summary>
        private bool IsSystemCategory(int categoryId)
        {
            // Loại bỏ các category không cần thiết
            var excludedCategories = new HashSet<int>
            {
                (int)BuiltInCategory.OST_Grids,                // Lưới trục
                (int)BuiltInCategory.OST_Levels,               // Cao độ
                (int)BuiltInCategory.OST_ReferencePoints,      // Điểm tham chiếu
                (int)BuiltInCategory.OST_CLines,               // Lines
                (int)BuiltInCategory.OST_RoomSeparationLines,  // Room separation
                (int)BuiltInCategory.OST_AreaSchemes,          // Area schemes
                (int)BuiltInCategory.OST_VolumeOfInterest,     // Scope boxes
                (int)BuiltInCategory.OST_Matchline,            // Match lines
                (int)BuiltInCategory.OST_Cameras,              // Cameras

                // Analytical categories
                (int)BuiltInCategory.OST_AnalyticalNodes,
                (int)BuiltInCategory.OST_AnalyticalRigidLinks,
            };

            return excludedCategories.Contains(categoryId);
        }

        #endregion

        #region Helpers

        /// <summary>
        /// Lấy tất cả RevitLinkInstance trong Host doc
        /// </summary>
        public static List<RevitLinkInstance> GetAllLinkInstances(Document hostDoc)
        {
            return new FilteredElementCollector(hostDoc)
                .OfClass(typeof(RevitLinkInstance))
                .WhereElementIsNotElementType()
                .Cast<RevitLinkInstance>()
                .Where(link => link.GetLinkDocument() != null) // chỉ lấy link đã load
                .ToList();
        }

        #endregion
    }
}
