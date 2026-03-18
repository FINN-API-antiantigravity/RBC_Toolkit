using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using RBC.Core.Models;
using RBC.Revit.Services;
using RBC.UI.ViewModels;
using RBC.UI.Views;

namespace RBC.Revit.Commands.Structure
{
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class Cmd_AutoWallFromCad : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;
            View activeView = doc.ActiveView;

            if (!(activeView is ViewPlan))
            {
                TaskDialog.Show("Auto Wall", "Vui lòng mở Floor Plan view trước khi chạy lệnh này.");
                return Result.Failed;
            }

            AutoWallProgressView progressWin = null;

            try
            {
                // ===== 1. CHUẨN BỊ DỮ LIỆU =====
                var levels = new FilteredElementCollector(doc)
                    .OfClass(typeof(Level)).Cast<Level>()
                    .OrderBy(l => l.ProjectElevation).ToList();

                var levelNames = levels.Select(l => l.Name).ToList();
                var levelIdMap = levels.ToDictionary(l => l.Name, l => l.Id.IntegerValue);

                string defaultLevel = null;
                if (activeView is ViewPlan vp)
                {
                    var genLevel = doc.GetElement(vp.GenLevel.Id) as Level;
                    defaultLevel = genLevel?.Name;
                }

                var wallTypes = new FilteredElementCollector(doc)
                    .OfClass(typeof(WallType)).Cast<WallType>()
                    .Where(wt => wt.Kind == WallKind.Basic)
                    .OrderBy(wt => wt.Name)
                    .Select(wt => new WallTypeOption
                    {
                        TypeName = wt.Name,
                        WidthMm = Math.Round(wt.Width * 304.8, 1),
                        WallTypeId = wt.Id.IntegerValue,
                        IsSelected = false
                    }).ToList();

                if (wallTypes.Count == 0)
                {
                    TaskDialog.Show("Auto Wall", "Không tìm thấy Wall Type nào.");
                    return Result.Cancelled;
                }

                var cadLinks = new FilteredElementCollector(doc)
                    .OfClass(typeof(ImportInstance)).Cast<ImportInstance>()
                    .Where(i => i.IsLinked).ToList();

                if (cadLinks.Count == 0)
                {
                    TaskDialog.Show("Auto Wall", "Không tìm thấy file CAD link nào.");
                    return Result.Cancelled;
                }

                // ===== 1b. QUERY SHARED PARAMETERS từ Wall category =====
                var sharedParamNames = GetWallSharedParamNames(doc);

                // ===== 2. UI DIALOG =====
                var vm = new AutoWallFromCadViewModel(levelNames, wallTypes, defaultLevel, sharedParamNames);
                var dialog = new AutoWallFromCadView { DataContext = vm };
                new WindowInteropHelper(dialog).Owner = commandData.Application.MainWindowHandle;
                dialog.ShowDialog();

                if (!dialog.IsConfirmed) return Result.Cancelled;

                var selectedTypeIds = vm.GetSelectedWallTypeIds();
                if (selectedTypeIds.Count == 0)
                {
                    TaskDialog.Show("Auto Wall", "Hãy chọn ít nhất 1 Wall Type.");
                    return Result.Cancelled;
                }

                var settings = vm.GetSettings(levelIdMap);
                var sharedParamValues = vm.GetSharedParamValues();
                var selectedWallTypes = selectedTypeIds
                    .Select(id => doc.GetElement(new ElementId((int)id)) as WallType)
                    .Where(wt => wt != null).ToList();

                // ===== 3. PICK HATCH =====
                TaskDialog.Show("Auto Wall",
                    "Pick vào hatch tường trong file CAD.\n\n" +
                    "Tool sẽ nhận diện layer và trích xuất tường từ CAD link đó.");

                Reference pickedRef = null;
                try
                {
                    pickedRef = uidoc.Selection.PickObject(
                        ObjectType.PointOnElement, new CadElementFilter(doc),
                        "Pick vào hatch tường trong CAD");
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    return Result.Cancelled;
                }

                if (pickedRef == null) return Result.Cancelled;

                // ===== 4. MỞ PROGRESS WINDOW =====
                progressWin = new AutoWallProgressView();
                new WindowInteropHelper(progressWin).Owner = commandData.Application.MainWindowHandle;
                progressWin.Show();
                progressWin.SetStage("Đang detect layer từ pick point...");
                progressWin.SetProgress(2);

                // Tạo service với pump + cancel
                var extractor = new CadWallExtractorService(doc,
                    pumpEvents: () => PumpWpf(),
                    isCancelled: () => progressWin.IsCancelled);

                // Detect layer + lấy CAD link đã pick
                string selectedLayer = extractor.GetLayerFromPick(pickedRef);
                ImportInstance pickedCadLink = extractor.GetPickedCadLink(pickedRef);

                if (string.IsNullOrEmpty(selectedLayer))
                {
                    progressWin.SetStage("Không detect được layer — đang lấy danh sách layers...");
                    PumpWpf();

                    var allLayers = extractor.GetAllLayers(cadLinks);
                    progressWin.Close();

                    if (allLayers.Count == 0)
                    {
                        TaskDialog.Show("Auto Wall", "Không tìm thấy layer nào.");
                        return Result.Cancelled;
                    }
                    selectedLayer = ShowLayerDialog(allLayers);
                }

                if (string.IsNullOrEmpty(selectedLayer)) { progressWin?.Close(); return Result.Cancelled; }
                if (progressWin.IsCancelled) { progressWin.Close(); return Result.Succeeded; }

                // ===== 5. TRÍCH XUẤT TƯỜNG =====
                progressWin.SetStage($"Giai đoạn 1/2: Trích xuất từ layer \"{selectedLayer}\"...");
                progressWin.SetProgress(5);

                var allWallInfos = extractor.ExtractWallSegments(
                    pickedCadLink, selectedLayer, selectedWallTypes,
                    onStatus: (status) =>
                    {
                        progressWin.SetStage($"Giai đoạn 1/2: {status}");
                        PumpWpf();
                    });

                if (progressWin.IsCancelled)
                {
                    progressWin.Close();
                    return Result.Succeeded;
                }

                var matchedWalls = allWallInfos.Where(w => w.HasMatch).ToList();
                int unmatchedCount = allWallInfos.Count(w => !w.HasMatch);

                if (matchedWalls.Count == 0)
                {
                    progressWin.Close();
                    string typeWidths = string.Join(", ", selectedWallTypes.Select(
                        wt => $"{wt.Name} ({Math.Round(wt.Width * 304.8)}mm)"));
                    TaskDialog.Show("Auto Wall",
                        $"Tìm thấy {allWallInfos.Count} đoạn tường,\n" +
                        $"nhưng không đoạn nào khớp:\n\n{typeWidths}\n\n" +
                        $"Bề dày phát hiện: {string.Join(", ", allWallInfos.Select(w => $"{w.ThicknessMm:F0}mm").Distinct())}");
                    return Result.Succeeded;
                }

                // Xác nhận
                progressWin.SetStage("Xác nhận...");
                progressWin.SetProgress(20);

                var confirm = TaskDialog.Show("Auto Wall",
                    $"Layer: \"{selectedLayer}\"\n\n" +
                    $"  • Tổng đoạn: {allWallInfos.Count}\n" +
                    $"  • Khớp Wall Type: {matchedWalls.Count}\n" +
                    $"  • Không khớp: {unmatchedCount}\n\n" +
                    "Tiến hành vẽ tường?",
                    TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No);

                if (confirm != TaskDialogResult.Yes) { progressWin.Close(); return Result.Succeeded; }

                // ===== 6. VẼ TƯỜNG =====
                progressWin.SetStage("Giai đoạn 2/2: Đang vẽ tường...");
                int wallCount = 0, errorCount = 0;
                var errors = new List<string>();

                Level baseLevel = levels.FirstOrDefault(l => l.Id.IntegerValue == settings.BaseLevelId) ?? levels.FirstOrDefault(l => l.Name == defaultLevel) ?? levels.First();

                // --- BỘ LỌC CHỐNG VẼ TRÙNG LẶP (FIX DOUBLE WALLS) ---
                var cleanMatchedWalls = matchedWalls.Take(0).ToList(); // Tạo một danh sách rỗng cùng kiểu
                foreach (var wallInfo in matchedWalls)
                {
                    Line cLine = wallInfo.CenterLine;
                    if (cLine == null) continue;

                    bool isDuplicate = false;
                    foreach (var cleanWall in cleanMatchedWalls)
                    {
                        Line uLine = cleanWall.CenterLine;
                        if (uLine == null) continue;

                        XYZ p1 = cLine.GetEndPoint(0);
                        XYZ p2 = cLine.GetEndPoint(1);
                        XYZ u1 = uLine.GetEndPoint(0);
                        XYZ u2 = uLine.GetEndPoint(1);

                        // Kiểm tra xem tọa độ 2 đầu mút có trùng nhau không (sai số 0.01 feet ~ 3mm)
                        // Cho phép trùng nét vẽ ngược chiều (p1 trùng u2, p2 trùng u1)
                        if ((p1.DistanceTo(u1) < 0.01 && p2.DistanceTo(u2) < 0.01) ||
                            (p1.DistanceTo(u2) < 0.01 && p2.DistanceTo(u1) < 0.01))
                        {
                            isDuplicate = true;
                            break;
                        }
                    }
                    if (!isDuplicate)
                    {
                        cleanMatchedWalls.Add(wallInfo);
                    }
                }
                matchedWalls = cleanMatchedWalls; // Gán lại danh sách đã lọc sạch để tiến hành vẽ
                                                  // -----------------------------------------------------

                int total = matchedWalls.Count;

                for (int wi = 0; wi < total; wi++)
                {
                    if (progressWin.IsCancelled) break;

                    var wallInfo = matchedWalls[wi];
                    progressWin.SetStage($"Giai đoạn 2/2: Vẽ tường {wi + 1}/{total}...");
                    progressWin.SetProgress(20 + (int)((double)wi / total * 80));
                    PumpWpf();

                    try
                    {
                        Line centerLine = wallInfo.CenterLine;
                        if (centerLine == null)
                        {
                            errorCount++;
                            continue;
                        }

                        using (Transaction trans = new Transaction(doc, $"Auto Wall #{wi + 1}"))
                        {
                            // GẮN BỘ LỌC CẢNH BÁO OVERLAP
                            FailureHandlingOptions failOpt = trans.GetFailureHandlingOptions();
                            failOpt.SetFailuresPreprocessor(new WarningSwallower());
                            trans.SetFailureHandlingOptions(failOpt);

                            trans.Start();

                            Wall wall = Wall.Create(doc, centerLine, wallInfo.MatchedWallType.Id, baseLevel.Id, settings.UnconnectedHeightFeet, settings.BaseOffsetFeet, false, false);

                            wall.get_Parameter(BuiltInParameter.WALL_KEY_REF_PARAM)?.Set(1);

                            if (settings.TopLevelId > 0)
                            {
                                wall.get_Parameter(BuiltInParameter.WALL_HEIGHT_TYPE)?.Set(new ElementId(settings.TopLevelId));
                                wall.get_Parameter(BuiltInParameter.WALL_TOP_OFFSET)?.Set(settings.TopOffsetFeet);
                            }

                            // Shared parameters 
                            if (sharedParamValues != null && sharedParamValues.Count > 0)
                            {
                                foreach (var kvp in sharedParamValues)
                                {
                                    try
                                    {
                                        var p = wall.LookupParameter(kvp.Key);
                                        if (p != null && !p.IsReadOnly && p.StorageType == StorageType.String)
                                            p.Set(kvp.Value);
                                    }
                                    catch { }
                                }
                            }

                            trans.Commit();
                            wallCount++;
                        }
                    }
                    catch (Exception ex)
                    {
                        errorCount++;
                        errors.Add($"Tường {wi + 1}: {ex.Message}");
                    }
                }
                bool cancelled = progressWin.IsCancelled;
                progressWin.Close();

                string status = cancelled ? "Đã hủy!" : "Hoàn thành!";
                string report = $"{status}\n\n" +
                    $"Layer: \"{selectedLayer}\"\n" +
                    $"Tổng đoạn: {allWallInfos.Count}\n" +
                    $"Tường đã vẽ: {wallCount}/{total}\n" +
                    $"Không khớp: {unmatchedCount}\n" +
                    $"Lỗi: {errorCount}";

                if (cancelled) report += $"\n\n(Đã giữ {wallCount} tường đã tạo)";
                if (errors.Count > 0) report += "\n\nLỗi:\n" + string.Join("\n", errors.Take(10));

                TaskDialog.Show("Auto Wall - Kết quả", report);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                progressWin?.Close();
                message = $"Lỗi: {ex.Message}";
                TaskDialog.Show("Lỗi", message);
                return Result.Failed;
            }
        }

        #region Helpers

        private static void PumpWpf()
        {
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
                System.Windows.Threading.DispatcherPriority.Background,
                new Action(delegate { }));
        }

        // NeedsFlip removed — centerline approach không cần flip

        private string ShowLayerDialog(List<string> layers)
        {
            if (layers.Count == 0) return null;
            var cands = layers.Take(4).ToList();
            var dlg = new TaskDialog("Chọn Layer");
            dlg.MainInstruction = "Không detect được layer.";
            dlg.MainContent = "Chọn layer chứa hatch tường:";
            if (cands.Count > 0) dlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, cands[0]);
            if (cands.Count > 1) dlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, cands[1]);
            if (cands.Count > 2) dlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, cands[2]);
            if (cands.Count > 3) dlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink4, cands[3]);
            dlg.CommonButtons = TaskDialogCommonButtons.Cancel;
            var r = dlg.Show();
            switch (r)
            {
                case TaskDialogResult.CommandLink1: return cands.ElementAtOrDefault(0);
                case TaskDialogResult.CommandLink2: return cands.ElementAtOrDefault(1);
                case TaskDialogResult.CommandLink3: return cands.ElementAtOrDefault(2);
                case TaskDialogResult.CommandLink4: return cands.ElementAtOrDefault(3);
                default: return null;
            }
        }

        /// <summary>
        /// Lấy danh sách shared parameters (instance, string) trên Wall.
        /// Tìm 1 wall mẫu hoặc dùng DefinitionBindingMap.
        /// </summary>
        private List<string> GetWallSharedParamNames(Document doc)
        {
            var names = new List<string>();
            try
            {
                // Tìm 1 wall mẫu bất kỳ trong model
                var sampleWall = new FilteredElementCollector(doc)
                    .OfClass(typeof(Wall)).Cast<Wall>()
                    .FirstOrDefault();

                if (sampleWall != null)
                {
                    foreach (Parameter p in sampleWall.Parameters)
                    {
                        if (p.IsShared && !p.IsReadOnly &&
                            p.StorageType == StorageType.String &&
                            p.Definition != null &&
                            !string.IsNullOrEmpty(p.Definition.Name))
                        {
                            names.Add(p.Definition.Name);
                        }
                    }
                }
                else
                {
                    // Không có wall mẫu → dùng BindingMap
                    var bindingMap = doc.ParameterBindings;
                    var iter = bindingMap.ForwardIterator();
                    while (iter.MoveNext())
                    {
                        var def = iter.Key;
                        var binding = iter.Current;
                        if (binding is InstanceBinding ib)
                        {
                            if (ib.Categories.Contains(doc.Settings.Categories.get_Item(BuiltInCategory.OST_Walls)))
                            {
                                if (def is ExternalDefinition || def.Name != null)
                                    names.Add(def.Name);
                            }
                        }
                    }
                }
            }
            catch { }
            return names.Distinct().OrderBy(n => n).ToList();
        }

        #endregion

        /// <summary>
        /// Auto-dismiss warnings (e.g. "Highlighted walls overlap")
        /// </summary>
        private class WarningSwallower : IFailuresPreprocessor
        {
            public FailureProcessingResult PreprocessFailures(FailuresAccessor fa)
            {
                foreach (var msg in fa.GetFailureMessages())
                {
                    if (msg.GetSeverity() == FailureSeverity.Warning)
                        fa.DeleteWarning(msg);
                }
                return FailureProcessingResult.Continue;
            }
        }
    }

    public class CadElementFilter : ISelectionFilter
    {
        private readonly Document _doc;
        public CadElementFilter(Document doc) { _doc = doc; }
        public bool AllowElement(Element elem) => elem is ImportInstance;
        public bool AllowReference(Reference reference, XYZ position) => true;
    }
}
