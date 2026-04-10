using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RBC.Revit.Helpers;
using RBC.Core.Models;
using RBC.Core.ViewModels;
using RBC.Revit.Commands;
using RBC.Revit.Services;
using RBC.UI.ViewModels;
using RBC.UI.Views;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace RBC.Revit.Handlers
{
    /// <summary>
    /// V23.2 — Hybrid Best of Both + Weighted scoring + Performance
    /// Compatible with OLD RBC.Core.dll (no new WallAttachReport properties)
    /// </summary>
    public class AttachWallHandler : IExternalEventHandler
    {
        private const string CURRENT_VERSION = "V24.0";
        private bool _cancelRequested = false;
        private const double TOLERANCE = 0.03; // ~9mm

        private List<WallTypeItemViewModel> _groups;
        private SectionBoxHandler _sbHandler;
        private ExternalEvent _sbEvent;
        private Action<int, int> _progressCallback;
        private ElementId _cachedRayViewId;  // Cache View3D cho RayTrace

        public void SetData(List<WallTypeItemViewModel> groups) => _groups = groups;
        public void SetInteractionContext(SectionBoxHandler sbh, ExternalEvent sbe) { _sbHandler = sbh; _sbEvent = sbe; }
        public void SetProgressCallback(Action<int, int> callback) => _progressCallback = callback;

        public void Execute(UIApplication app)
        {
            try
            {
                Document doc = app.ActiveUIDocument.Document;

                // Collect wall IDs
                List<ElementId> wallIds = new List<ElementId>();
                if (_groups != null)
                    foreach (var g in _groups)
                        if (g.IsSelected)
                            foreach (long id in g.WallIds)
                                wallIds.Add(ElementIdHelper.CreateId(id));

                if (wallIds.Count == 0) return;

                // Lấy hoặc tạo View3D cho RayTrace (cached)
                var rayService = new RayTraceService();
                View3D rayView = GetCachedRayView(doc);

                if (rayView == null)
                {
                    // Tạo mới (cần Transaction)
                    using (Transaction tSetup = new Transaction(doc, "RBC Setup RayTrace View"))
                    {
                        tSetup.Start();
                        rayView = CreateRayTraceView(doc);
                        if (rayView != null)
                            _cachedRayViewId = rayView.Id;
                        tSetup.Commit();
                    }
                }

                if (rayView == null)
                {
                    TaskDialog.Show("RBC", "Không thể tạo View3D cho RayTrace.");
                    return;
                }

                var intersector = rayService.CreateIntersector(rayView);

                // Create progress window
                var progressWin = CreateProgressWindow(app, wallIds.Count);
                progressWin.Show();

                List<WallAttachReport> reports = new List<WallAttachReport>();
                int processed = 0;
                int total = wallIds.Count;
                var sw = System.Diagnostics.Stopwatch.StartNew();

                // ═══════════════════════════════════════════════════════
                // PHASE 1: BẮN TIA (read-only, KHÔNG Transaction)
                // → View3D KHÔNG bị regen giữa các tường!
                // ═══════════════════════════════════════════════════════
                var wallTargets = new List<(ElementId Id, RayTraceResult BaseResult, RayTraceResult TopResult)>();

                foreach (ElementId wId in wallIds)
                {
                    if (_cancelRequested) break;
                    processed++;
                    UpdateProgressWindow(progressWin, processed, total, $"Scan {wId}");

                    Wall wall = doc.GetElement(wId) as Wall;
                    if (wall == null) continue;

                    RayTraceResult baseResult = rayService.FindTargetElevation(wall, intersector, false, doc);
                    RayTraceResult topResult = rayService.FindTargetElevation(wall, intersector, true, doc);

                    wallTargets.Add((wId, baseResult, topResult));
                }

                if (_cancelRequested)
                {
                    sw.Stop();
                    progressWin.Close();
                    TaskDialog.Show($"RBC Attach {CURRENT_VERSION}", $"Đã hủy ở Phase 1 (scan).\n{processed}/{total} tường đã quét.");
                    return;
                }

                // ═══════════════════════════════════════════════════════
                // PHASE 2: ÁP DỤNG (TransactionGroup, 1 lần duy nhất)
                // ═══════════════════════════════════════════════════════
                processed = 0;
                using (TransactionGroup tg = new TransactionGroup(doc, $"RBC Attach {CURRENT_VERSION}"))
                {
                    tg.Start();

                    foreach (var (wId, baseResult, topResult) in wallTargets)
                    {
                        if (_cancelRequested) break;
                        processed++;
                        UpdateProgressWindow(progressWin, processed, total, $"Apply {wId}");

                        Wall wall = doc.GetElement(wId) as Wall;
                        if (wall == null) continue;

                        var rp = new WallAttachReport
                        {
                            WallId = wId.ToString(),
                            WallType = wall.Name,
                            Status = AttachStatus.NoTargetFound
                        };
                        var notesParts = new List<string>();

                        using (Transaction t = new Transaction(doc, "Attach Wall"))
                        {
                            var detachHandler = new ForceDetachFailureHandler();
                            var opt = t.GetFailureHandlingOptions();
                            opt.SetFailuresPreprocessor(detachHandler);
                            opt.SetClearAfterRollback(true);
                            t.SetFailureHandlingOptions(opt);

                            t.Start();
                            bool isModified = false;

                            try
                            {
                                // Apply BASE
                                string baseNote;
                                bool baseModified = ApplyBase(wall, doc, baseResult, rp, out baseNote);
                                isModified |= baseModified;
                                if (!string.IsNullOrEmpty(baseNote)) notesParts.Add("B:" + baseNote);

                                // Apply TOP
                                string topNote;
                                double topOld, topNew;
                                bool topModified = ApplyTop(wall, doc, topResult, out topNote, out topOld, out topNew);
                                isModified |= topModified;
                                if (!string.IsNullOrEmpty(topNote)) notesParts.Add("T:" + topNote);

                                if (isModified)
                                {
                                    t.Commit();
                                    rp.Status = AttachStatus.Success;
                                    if (detachHandler.WasDetached)
                                    {
                                        notesParts.Add("[Auto Unjoin]");
                                        rp.Status = AttachStatus.ComplexConflict;
                                    }
                                }
                                else
                                {
                                    rp.Status = AttachStatus.Success;
                                    notesParts.Add("OK");
                                    t.RollBack();
                                }
                            }
                            catch (Exception ex)
                            {
                                rp.Status = AttachStatus.Error;
                                notesParts.Add("ERR:" + ex.Message);
                                if (t.GetStatus() == TransactionStatus.Started) t.RollBack();
                            }
                        }

                        rp.Note = string.Join(" | ", notesParts);
                        reports.Add(rp);
                    }

                    if (_cancelRequested)
                        tg.RollBack();
                    else
                        tg.Assimilate();
                }

                if (_cancelRequested)
                {
                    sw.Stop();
                    progressWin.Close();
                    reports.Clear();
                    TaskDialog.Show($"RBC Attach {CURRENT_VERSION}", $"Đã hủy! Xử lý {processed}/{total} tường.\nTất cả thay đổi đã được hoàn tác.");
                    return;
                }

                sw.Stop();
                progressWin.Close();

                string timeSuffix = $" ({sw.Elapsed.TotalSeconds:F1}s)";
                ShowReportUI(app, reports, timeSuffix);
            }
            catch (Exception ex) { TaskDialog.Show("Critical Error", ex.ToString()); }
        }

        // ═══════════════════════════════════════════
        // APPLY BASE — dùng kết quả đã quét từ Phase 1
        // ═══════════════════════════════════════════
        private bool ApplyBase(Wall wall, Document doc, RayTraceResult result, WallAttachReport rp, out string note)
        {
            note = null;
            Parameter pBaseConst = wall.get_Parameter(BuiltInParameter.WALL_BASE_CONSTRAINT);
            Parameter pBaseOff = wall.get_Parameter(BuiltInParameter.WALL_BASE_OFFSET);
            if (pBaseConst == null || pBaseOff == null) return false;

            double currentOffset = pBaseOff.AsDouble();
            rp.OldOffset = currentOffset;

            if (result == null)
            {
                note = "No floor below";
                return false;
            }

            Level baseLevel = doc.GetElement(pBaseConst.AsElementId()) as Level;
            if (baseLevel == null) return false;

            double newOffset = result.TargetElevation - baseLevel.Elevation;

            if (Math.Abs(newOffset - currentOffset) > TOLERANCE)
            {
                if (!pBaseOff.IsReadOnly)
                {
                    pBaseOff.Set(newOffset);
                    rp.NewOffset = newOffset;
                    note = $"{result.ScanMode}";
                    return true;
                }
            }

            rp.NewOffset = currentOffset;
            note = "OK";
            return false;
        }

        // ═══════════════════════════════════════════
        // APPLY TOP — dùng kết quả đã quét từ Phase 1
        // ═══════════════════════════════════════════
        private bool ApplyTop(Wall wall, Document doc, RayTraceResult result, out string note, out double topOld, out double topNew)
        {
            note = null;
            topOld = 0;
            topNew = 0;

            if (result == null)
            {
                note = "No floor above";
                return false;
            }

            double targetTopZ = result.TargetElevation;

            Parameter pTopConst = wall.get_Parameter(BuiltInParameter.WALL_HEIGHT_TYPE);
            bool hasTopConstraint = pTopConst != null && pTopConst.AsElementId() != ElementId.InvalidElementId;

            if (hasTopConstraint)
            {
                Level topLevel = doc.GetElement(pTopConst.AsElementId()) as Level;
                if (topLevel == null) return false;

                Parameter pTopOff = wall.get_Parameter(BuiltInParameter.WALL_TOP_OFFSET);
                if (pTopOff == null) return false;

                double currentTopOffset = pTopOff.AsDouble();
                topOld = currentTopOffset;
                double newTopOffset = targetTopZ - topLevel.Elevation;

                if (Math.Abs(newTopOffset - currentTopOffset) > TOLERANCE)
                {
                    if (!pTopOff.IsReadOnly)
                    {
                        pTopOff.Set(newTopOffset);
                        topNew = newTopOffset;
                        note = $"{result.ScanMode}";
                        return true;
                    }
                }

                topNew = currentTopOffset;
                note = "OK";
                return false;
            }
            else
            {
                // Tường Unconnected → chỉnh Height
                double actualBaseZ = GetActualBaseElevation(wall, doc);
                double newHeight = targetTopZ - actualBaseZ;

                Parameter pHeight = wall.get_Parameter(BuiltInParameter.WALL_USER_HEIGHT_PARAM);
                if (pHeight == null || pHeight.IsReadOnly || newHeight <= 0) return false;

                double currentHeight = pHeight.AsDouble();
                topOld = currentHeight;

                if (Math.Abs(newHeight - currentHeight) > TOLERANCE)
                {
                    pHeight.Set(newHeight);
                    topNew = newHeight;
                    note = $"{result.ScanMode} Height";
                    return true;
                }

                topNew = currentHeight;
                note = "OK";
                return false;
            }
        }

        private double GetActualBaseElevation(Wall wall, Document doc)
        {
            double baseZ = 0;
            Parameter pBaseConst = wall.get_Parameter(BuiltInParameter.WALL_BASE_CONSTRAINT);
            if (pBaseConst != null)
            {
                Level bLvl = doc.GetElement(pBaseConst.AsElementId()) as Level;
                if (bLvl != null) baseZ = bLvl.Elevation;
            }
            Parameter pBaseOff = wall.get_Parameter(BuiltInParameter.WALL_BASE_OFFSET);
            if (pBaseOff != null) baseZ += pBaseOff.AsDouble();
            return baseZ;
        }

        // ═══════════════════════════════════════════
        // VIEW3D cho RayTrace — cached, tạo 1 lần duy nhất
        // ═══════════════════════════════════════════
        private const string RAY_VIEW_NAME = "RBC_RayTrace";

        /// <summary>
        /// Lấy View3D đã cache (O(1)). Return null nếu chưa tạo hoặc đã bị xóa.
        /// KHÔNG cần Transaction.
        /// </summary>
        private View3D GetCachedRayView(Document doc)
        {
            if (_cachedRayViewId == null || _cachedRayViewId == ElementId.InvalidElementId)
            {
                // Thử tìm view đã tồn tại trong project (từ lần chạy trước)
                var existing = new FilteredElementCollector(doc)
                    .OfClass(typeof(View3D))
                    .Cast<View3D>()
                    .FirstOrDefault(v => !v.IsTemplate && v.Name == RAY_VIEW_NAME);
                if (existing != null)
                {
                    _cachedRayViewId = existing.Id;
                    return existing;
                }
                return null;
            }

            // Lookup bằng cached ID (instant)
            var view = doc.GetElement(_cachedRayViewId) as View3D;
            if (view == null || view.Name != RAY_VIEW_NAME)
            {
                _cachedRayViewId = null;
                return null;
            }
            return view;
        }

        /// <summary>
        /// Tạo View3D mới cho RayTrace. Phải gọi trong Transaction.
        /// </summary>
        private View3D CreateRayTraceView(Document doc)
        {
            ViewFamilyType vft = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewFamilyType))
                .Cast<ViewFamilyType>()
                .FirstOrDefault(x => x.ViewFamily == ViewFamily.ThreeDimensional);
            if (vft == null) return null;

            View3D v = View3D.CreateIsometric(doc, vft.Id);
            v.Name = RAY_VIEW_NAME;
            v.IsSectionBoxActive = false;
            return v;
        }

        // ═══════════════════════════════════════════
        // FAILURE HANDLER (giữ từ RBC V22)
        // ═══════════════════════════════════════════
        public class ForceDetachFailureHandler : IFailuresPreprocessor
        {
            public bool WasDetached { get; private set; } = false;
            public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
            {
                IList<FailureMessageAccessor> failures = failuresAccessor.GetFailureMessages();
                if (failures.Count == 0) return FailureProcessingResult.Continue;
                bool hasResolution = false;
                foreach (FailureMessageAccessor fma in failures)
                {
                    if (fma.GetSeverity() == FailureSeverity.Warning) { failuresAccessor.DeleteWarning(fma); WasDetached = true; }
                    else if (fma.GetSeverity() == FailureSeverity.Error)
                    {
                        if (failuresAccessor.IsFailureResolutionPermitted(fma, FailureResolutionType.DetachElements)) { failuresAccessor.ResolveFailure(fma); WasDetached = true; hasResolution = true; }
                        else return FailureProcessingResult.ProceedWithRollBack;
                    }
                }
                if (hasResolution) return FailureProcessingResult.ProceedWithCommit;
                return FailureProcessingResult.Continue;
            }
        }

        // ═══════════════════════════════════════════
        // REPORT UI (giữ từ RBC V22 + SectionBox)
        // ═══════════════════════════════════════════
        private void ShowReportUI(UIApplication app, List<WallAttachReport> reports, string timeSuffix)
        {
            try
            {
                Action<string> zoomAction = (strId) =>
                {
                    if (_sbHandler != null && int.TryParse(strId, out int eidInt))
                    {
                        _sbHandler.SetTarget(new ElementId(eidInt));
                        _sbEvent.Raise();
                    }
                };
                Action closeAction = () =>
                {
                    if (AttachWallCommand._reportView != null)
                    {
                        AttachWallCommand._reportView.Close();
                        AttachWallCommand._reportView = null;
                    }
                };

                var vm = new AttachWallReportViewModel(reports, zoomAction, closeAction, CURRENT_VERSION + timeSuffix);
                if (AttachWallCommand._reportView != null) { AttachWallCommand._reportView.Close(); AttachWallCommand._reportView = null; }
                AttachWallCommand._reportView = new AttachWallReportView();
                AttachWallCommand._reportView.DataContext = vm;
                new WindowInteropHelper(AttachWallCommand._reportView).Owner = app.MainWindowHandle;
                AttachWallCommand._reportView.Show();
            }
            catch (Exception) { }
        }
        // ═══════════════════════════════════════════
        // PROGRESS WINDOW (programmatic WPF — no cross-DLL)
        // ═══════════════════════════════════════════
        private Window CreateProgressWindow(UIApplication app, int totalWalls)
        {
            _cancelRequested = false;

            var win = new Window
            {
                Title = $"RBC Attach {CURRENT_VERSION} — 0/{totalWalls}",
                Width = 420, Height = 120,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.NoResize,
                WindowStyle = WindowStyle.ToolWindow,
                Topmost = true,
                Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(30, 30, 30))
            };

            var grid = new System.Windows.Controls.Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Margin = new Thickness(15, 10, 15, 10);

            var txt = new TextBlock
            {
                Text = $"Khởi động... 0/{totalWalls} tường",
                Foreground = Brushes.White,
                FontSize = 13,
                Margin = new Thickness(0, 0, 0, 6),
                Tag = "progressText"
            };
            System.Windows.Controls.Grid.SetRow(txt, 0);
            System.Windows.Controls.Grid.SetColumnSpan(txt, 2);

            var bar = new ProgressBar
            {
                Minimum = 0, Maximum = totalWalls, Value = 0,
                Height = 14,
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0, 122, 204)),
                Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(60, 60, 60)),
                Tag = "progressBar",
                Margin = new Thickness(0, 0, 8, 0)
            };
            System.Windows.Controls.Grid.SetRow(bar, 1);
            System.Windows.Controls.Grid.SetColumn(bar, 0);

            var cancelBtn = new Button
            {
                Content = "Hủy",
                Width = 50, Height = 22,
                FontSize = 11,
                Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(80, 30, 30)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(180, 60, 60)),
                Cursor = System.Windows.Input.Cursors.Hand,
                Tag = "cancelBtn"
            };
            cancelBtn.Click += (s, e) =>
            {
                _cancelRequested = true;
                cancelBtn.IsEnabled = false;
                cancelBtn.Content = "...";
            };
            System.Windows.Controls.Grid.SetRow(cancelBtn, 1);
            System.Windows.Controls.Grid.SetColumn(cancelBtn, 1);

            grid.Children.Add(txt);
            grid.Children.Add(bar);
            grid.Children.Add(cancelBtn);
            win.Content = grid;

            new WindowInteropHelper(win).Owner = app.MainWindowHandle;
            return win;
        }

        private void UpdateProgressWindow(Window win, int current, int total, string wallId)
        {
            if (win == null || !win.IsVisible) return;

            win.Title = $"RBC Attach {CURRENT_VERSION} — {current}/{total}";

            var grid = win.Content as System.Windows.Controls.Grid;
            if (grid == null) return;

            foreach (var child in grid.Children)
            {
                if (child is TextBlock tb && "progressText".Equals(tb.Tag))
                    tb.Text = $"Đang xử lý: {current}/{total} tường — ID: {wallId}";
                if (child is ProgressBar pb && "progressBar".Equals(pb.Tag))
                    pb.Value = current;
            }

            // Force UI refresh + process input events (cancel button)
            win.Dispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
        }

        public string GetName() => $"RBC Attach Handler {CURRENT_VERSION}";
    }
}