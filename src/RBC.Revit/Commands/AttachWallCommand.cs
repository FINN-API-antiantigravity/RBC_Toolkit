using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using RBC.Core.ViewModels;
using RBC.Revit.Services;
using RBC.UI.ViewModels;
using RBC.UI.Views;
using System;
using System.Collections.Generic;
using System.Linq; // [QUAN TRỌNG] Để sửa lỗi .Cast<>()
using System.Windows.Interop;

namespace RBC.Revit.Commands
{
    [Transaction(TransactionMode.Manual)]
    public class AttachWallCommand : IExternalCommand
    {
        public static AttachWallView _viewInstance;
        private static AttachWallHandler _handler;
        private static ExternalEvent _exEvent;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            try
            {
                // 1. Lấy Selection
                ICollection<ElementId> currentSelection = uidoc.Selection.GetElementIds();

                // 2. Lấy Data
                var selectionService = new SelectionService();
                List<WallTypeItemViewModel> allWallsInView = selectionService.GetGroupedWalls(doc, null);
                List<WallTypeItemViewModel> selectedWallsOnly = null;

                if (currentSelection.Count > 0)
                {
                    selectedWallsOnly = selectionService.GetGroupedWalls(doc, currentSelection);
                }

                if (allWallsInView == null || allWallsInView.Count == 0)
                {
                    TaskDialog.Show("RBC Info", "Không tìm thấy tường nào trong View hiện tại.");
                    return Result.Cancelled;
                }

                // 3. Init Handler
                if (_handler == null) _handler = new AttachWallHandler();
                if (_exEvent == null) _exEvent = ExternalEvent.Create(_handler);

                Action<List<WallTypeItemViewModel>> onRunAction = (selectedGroups) =>
                {
                    _handler.SetData(selectedGroups);
                    _exEvent.Raise();
                };

                // 4. Init UI
                var viewModel = new AttachWallViewModel(allWallsInView, selectedWallsOnly, onRunAction);
                _handler.SetViewModel(viewModel);

                _viewInstance = new AttachWallView();
                _viewInstance.DataContext = viewModel;
                viewModel.CloseAction = new Action(() => _viewInstance.Close());

                var helper = new WindowInteropHelper(_viewInstance);
                helper.Owner = commandData.Application.MainWindowHandle;
                _viewInstance.Show();
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }

            return Result.Succeeded;
        }
    }

    // --- SERVICE SELECT ---
    public class SelectionService
    {
        public List<WallTypeItemViewModel> GetGroupedWalls(Document doc, ICollection<ElementId> specificIds)
        {
            List<Wall> walls;
            if (specificIds != null && specificIds.Count > 0)
            {
                walls = specificIds.Select(id => doc.GetElement(id)).OfType<Wall>().ToList();
            }
            else
            {
                if (doc.ActiveView.ViewType != ViewType.FloorPlan &&
                    doc.ActiveView.ViewType != ViewType.CeilingPlan &&
                    doc.ActiveView.ViewType != ViewType.ThreeD)
                    return new List<WallTypeItemViewModel>();

                walls = new FilteredElementCollector(doc, doc.ActiveView.Id)
                        .OfClass(typeof(Wall))
                        .WhereElementIsNotElementType()
                        .Cast<Wall>()
                        .ToList();
            }

            return walls.GroupBy(w => w.GetTypeId()).Select(g =>
            {
                var type = doc.GetElement(g.Key) as WallType;
                bool isStruct = g.Any(w => w.StructuralUsage != StructuralWallUsage.NonBearing);
                return new WallTypeItemViewModel
                {
                    TypeName = type != null ? type.Name : "Unknown",
                    Count = g.Count(),
                    IsStructural = isStruct,
                    IsSelected = false,
#pragma warning disable CS0618 
                    WallIds = g.Select(w => (long)w.Id.IntegerValue).ToList()
#pragma warning restore CS0618
                };
            }).OrderBy(x => x.TypeName).ToList();
        }
    }

    // --- OPTIMIZED HANDLER ---
    public class AttachWallHandler : IExternalEventHandler
    {
        private List<WallTypeItemViewModel> _selectedGroups;
        private AttachWallViewModel _viewModel;

        // Services
        private RayTraceService _rayScout;
        private GeometryAnalyzer _geoAnalyzer;

        // Caching Structure
        private class CachedStructureItem
        {
            public ElementId LinkId { get; set; }
            public ElementId ElementId { get; set; }
            public BoundingBoxXYZ BoxInHost { get; set; }
            public Reference Reference { get; set; }
        }
        private List<CachedStructureItem> _cachedStructures;

        public void SetData(List<WallTypeItemViewModel> groups) => _selectedGroups = groups;
        public void SetViewModel(AttachWallViewModel vm) => _viewModel = vm;

        public void Execute(UIApplication app)
        {
            Document doc = app.ActiveUIDocument.Document;

            if (_rayScout == null) _rayScout = new RayTraceService();
            if (_geoAnalyzer == null) _geoAnalyzer = new GeometryAnalyzer();

            // Clear Cache
            _geoAnalyzer.ClearCache();
            _cachedStructures = new List<CachedStructureItem>();

            int successCount = 0;
            int failCount = 0;

            View3D analysisView = GetOrCreate3DView(doc);
            if (analysisView == null)
            {
                TaskDialog.Show("Error", "Cần có View 3D '{3D}' hoặc View 3D bất kỳ để chạy lệnh.");
                FinishLoading();
                return;
            }

            // Gom ID Tường
            List<Wall> wallsToProcess = new List<Wall>();
            if (_selectedGroups != null)
            {
                foreach (var group in _selectedGroups)
                {
                    foreach (long idLong in group.WallIds)
                    {
                        var w = doc.GetElement(new ElementId(idLong)) as Wall;
                        if (w != null) wallsToProcess.Add(w);
                    }
                }
            }

            if (wallsToProcess.Count == 0) { FinishLoading(); return; }

            // [OPTIMIZATION] 1. Quét trước toàn bộ Dầm/Sàn trong Link
            PreScanStructuralElements(doc, analysisView);

            // [OPTIMIZATION] 2. Khởi tạo Súng bắn tia 1 lần
            using (var intersector = _rayScout.CreateIntersector(analysisView))
            {
                using (Transaction t = new Transaction(doc, "RBC Attach Base"))
                {
                    t.Start();

                    FailureHandlingOptions options = t.GetFailureHandlingOptions();
                    options.SetFailuresPreprocessor(new DeleteWarningSwallower());
                    t.SetFailureHandlingOptions(options);

                    foreach (Wall wall in wallsToProcess)
                    {
                        try
                        {
                            double? targetZ = null;

                            // A. Fast Path (Ray)
                            targetZ = _rayScout.FindTargetWithIntersector(intersector, wall);

                            // B. Slow Path (Geometry)
                            if (targetZ == null)
                            {
                                List<Reference> candidates = FindCandidatesOptimized(wall);
                                if (candidates.Count > 0)
                                {
                                    targetZ = _geoAnalyzer.AnalyzeContactArea(doc, wall, candidates, 5.0);
                                }
                            }

                            // C. Apply
                            if (targetZ.HasValue)
                            {
                                if (ApplyWallBaseOffset(wall, targetZ.Value)) successCount++;
                                else failCount++;
                            }
                            else
                            {
                                failCount++;
                            }
                        }
                        catch
                        {
                            failCount++;
                        }
                    }
                    t.Commit();
                }
            }

            // Cleanup
            _cachedStructures.Clear();
            _geoAnalyzer.ClearCache();

            FinishLoading();
            TaskDialog.Show("RBC Report", $"Hoàn tất Attach tối ưu.\n✔ Thành công: {successCount}\n⚠ Bỏ qua: {failCount}");
        }

        private void PreScanStructuralElements(Document doc, View3D view)
        {
            var links = new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(RevitLinkInstance))
                .Cast<RevitLinkInstance>();

            foreach (var link in links)
            {
                Document linkDoc = link.GetLinkDocument();
                if (linkDoc == null) continue;
                Transform tf = link.GetTotalTransform();

                var elements = new FilteredElementCollector(linkDoc)
                    .WhereElementIsNotElementType()
                    .WherePasses(new ElementMulticategoryFilter(new List<BuiltInCategory> {
                        BuiltInCategory.OST_StructuralFraming,
                        BuiltInCategory.OST_Floors
                    }));

                foreach (Element e in elements)
                {
                    BoundingBoxXYZ rawBox = e.get_BoundingBox(null);
                    if (rawBox == null) continue;

                    BoundingBoxXYZ transformedBox = TransformBox(rawBox, tf);

                    _cachedStructures.Add(new CachedStructureItem
                    {
                        LinkId = link.Id,
                        ElementId = e.Id,
                        BoxInHost = transformedBox,
                        Reference = new Reference(e).CreateLinkReference(link)
                    });
                }
            }
        }

        private List<Reference> FindCandidatesOptimized(Wall wall)
        {
            var results = new List<Reference>();
            BoundingBoxXYZ wBox = wall.get_BoundingBox(null);
            if (wBox == null) return results;

            XYZ min = new XYZ(wBox.Min.X, wBox.Min.Y, wBox.Min.Z - 6.5);
            XYZ max = new XYZ(wBox.Max.X, wBox.Max.Y, wBox.Min.Z + 1.0);

            foreach (var item in _cachedStructures)
            {
                if (IsBoxOverlap(min, max, item.BoxInHost))
                {
                    results.Add(item.Reference);
                }
            }
            return results;
        }

        private bool IsBoxOverlap(XYZ min1, XYZ max1, BoundingBoxXYZ box2)
        {
            return (min1.X <= box2.Max.X && max1.X >= box2.Min.X) &&
                   (min1.Y <= box2.Max.Y && max1.Y >= box2.Min.Y) &&
                   (min1.Z <= box2.Max.Z && max1.Z >= box2.Min.Z);
        }

        private BoundingBoxXYZ TransformBox(BoundingBoxXYZ box, Transform tf)
        {
            XYZ p1 = tf.OfPoint(box.Min);
            XYZ p2 = tf.OfPoint(box.Max);
            return new BoundingBoxXYZ
            {
                Min = new XYZ(Math.Min(p1.X, p2.X), Math.Min(p1.Y, p2.Y), Math.Min(p1.Z, p2.Z)),
                Max = new XYZ(Math.Max(p1.X, p2.X), Math.Max(p1.Y, p2.Y), Math.Max(p1.Z, p2.Z))
            };
        }

        private void FinishLoading() { if (_viewModel != null) { _viewModel.IsLoading = false; _viewModel.StatusMessage = "Done."; } }
        public string GetName() => "RBC Attach Handler";
        private bool ApplyWallBaseOffset(Wall wall, double targetWorldZ)
        {
            try
            {
                Parameter bp = wall.get_Parameter(BuiltInParameter.WALL_BASE_CONSTRAINT);
                Parameter op = wall.get_Parameter(BuiltInParameter.WALL_BASE_OFFSET);
                if (bp == null || op == null || op.IsReadOnly) return false;
                Document doc = wall.Document;
                Level l = doc.GetElement(bp.AsElementId()) as Level;
                op.Set(targetWorldZ - (l?.Elevation ?? 0));
                return true;
            }
            catch { return false; }
        }
        private View3D GetOrCreate3DView(Document doc)
        {
            if (doc.ActiveView is View3D v3d && !v3d.IsTemplate && !v3d.IsAssemblyView) return v3d;
            return new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>().FirstOrDefault(v => v.Name.Contains("{3D}") && !v.IsTemplate);
        }
    }

    // --- [FIX LỖI] CLASS XỬ LÝ CẢNH BÁO ---
    public class DeleteWarningSwallower : IFailuresPreprocessor
    {
        public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
        {
            IList<FailureMessageAccessor> failures = failuresAccessor.GetFailureMessages();
            if (failures.Count == 0) return FailureProcessingResult.Continue;
            foreach (FailureMessageAccessor f in failures) failuresAccessor.DeleteWarning(f);
            return FailureProcessingResult.Continue;
        }
    }
}