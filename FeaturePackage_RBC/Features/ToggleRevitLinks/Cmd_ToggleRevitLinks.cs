using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RBC.Revit.Commands.Management
{
    /// <summary>
    /// Toggle ẩn/hiện tất cả Revit Links trong view hiện tại.
    /// Click lần 1: Ẩn tất cả, Click lần 2: Hiện tất cả.
    /// Tối ưu hiệu năng cho links nặng.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class Cmd_ToggleRevitLinks : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                UIDocument uidoc = commandData.Application.ActiveUIDocument;
                Document doc = uidoc?.Document;
                View activeView = uidoc?.ActiveView;

                if (doc == null || activeView == null)
                {
                    message = "Không có view đang mở.";
                    return Result.Failed;
                }

                // Thu thập tất cả RevitLinkInstance từ document
                var linkInstances = new FilteredElementCollector(doc)
                    .OfClass(typeof(RevitLinkInstance))
                    .Cast<RevitLinkInstance>()
                    .ToList();

                if (linkInstances.Count == 0)
                {
                    TaskDialog.Show("RBC Toolkit", "Không có Revit Link nào trong dự án.");
                    return Result.Succeeded;
                }

                // Kiểm tra trạng thái: nếu có bất kỳ link nào đang hiện → ẩn tất cả, ngược lại → hiện tất cả
                bool anyVisible = linkInstances.Any(l => !l.IsHidden(activeView));

                // Chuẩn bị danh sách IDs trước khi vào transaction (tối ưu)
                ICollection<ElementId> idsToProcess;
                bool isHiding = anyVisible;

                if (isHiding)
                {
                    idsToProcess = linkInstances
                        .Where(l => !l.IsHidden(activeView) && l.CanBeHidden(activeView))
                        .Select(l => l.Id)
                        .ToList();
                }
                else
                {
                    idsToProcess = linkInstances
                        .Where(l => l.IsHidden(activeView))
                        .Select(l => l.Id)
                        .ToList();
                }

                if (idsToProcess.Count == 0)
                {
                    return Result.Succeeded;
                }

                using (Transaction trans = new Transaction(doc, isHiding ? "Hide Revit Links" : "Show Revit Links"))
                {
                    // Tối ưu: Bỏ qua tất cả warnings để tăng tốc
                    var failOpts = trans.GetFailureHandlingOptions();
                    failOpts.SetClearAfterRollback(true);
                    failOpts.SetDelayedMiniWarnings(false);
                    failOpts.SetForcedModalHandling(false);
                    trans.SetFailureHandlingOptions(failOpts);

                    trans.Start();

                    if (isHiding)
                    {
                        activeView.HideElements(idsToProcess);
                    }
                    else
                    {
                        activeView.UnhideElements(idsToProcess);
                    }

                    trans.Commit();
                }

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = $"Lỗi: {ex.Message}";
                return Result.Failed;
            }
        }
    }
}
