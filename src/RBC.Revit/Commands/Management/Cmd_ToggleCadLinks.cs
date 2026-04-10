using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RBC.Revit.Commands.Management
{
    /// <summary>
    /// Toggle Isolate/Reset tất cả CAD Links trong view hiện tại.
    /// Tối ưu hiệu năng tối đa cho phím tắt — zero dialog, minimal transaction.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class Cmd_ToggleCadLinks : IExternalCommand
    {
        // Failure handler tái sử dụng — tránh tạo mới mỗi lần gọi
        private static readonly FailureHandlingOptions _fastFailOpts = null;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                UIDocument uidoc = commandData.Application.ActiveUIDocument;
                Document doc = uidoc?.Document;
                View activeView = uidoc?.ActiveView;

                if (doc == null || activeView == null) return Result.Failed;

                // Quick reject: view type check
                var vt = activeView.ViewType;
                if (vt != ViewType.ThreeD &&
                    vt != ViewType.FloorPlan &&
                    vt != ViewType.CeilingPlan &&
                    vt != ViewType.EngineeringPlan &&
                    vt != ViewType.AreaPlan &&
                    vt != ViewType.Section &&
                    vt != ViewType.Elevation &&
                    vt != ViewType.Detail &&
                    vt != ViewType.DraftingView)
                {
                    return Result.Cancelled;
                }

                // Toggle: đang isolate → reset, chưa → isolate
                if (activeView.IsTemporaryHideIsolateActive())
                {
                    // UNISOLATE — transaction tối giản
                    using (var t = new Transaction(doc))
                    {
                        ConfigureFastTransaction(t);
                        t.Start("_");
                        activeView.DisableTemporaryViewMode(
                            TemporaryViewMode.TemporaryHideIsolate);
                        t.Commit();
                    }
                }
                else
                {
                    // ISOLATE — collect CAD links + isolate trong 1 transaction
                    var cadIds = new FilteredElementCollector(doc)
                        .OfClass(typeof(ImportInstance))
                        .WhereElementIsNotElementType()
                        .ToElementIds();

                    if (cadIds.Count == 0) return Result.Succeeded;

                    using (var t = new Transaction(doc))
                    {
                        ConfigureFastTransaction(t);
                        t.Start("_");
                        activeView.IsolateElementsTemporary(cadIds);
                        t.Commit();
                    }
                }

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }

        /// <summary>
        /// Cấu hình transaction nhanh nhất — bỏ qua tất cả warnings/modal.
        /// </summary>
        private static void ConfigureFastTransaction(Transaction t)
        {
            var opts = t.GetFailureHandlingOptions();
            opts.SetClearAfterRollback(true);
            opts.SetDelayedMiniWarnings(false);
            opts.SetForcedModalHandling(false);
            t.SetFailureHandlingOptions(opts);
        }
    }
}
