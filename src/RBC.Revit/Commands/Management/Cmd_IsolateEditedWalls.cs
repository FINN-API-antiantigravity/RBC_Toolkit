using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RBC.Revit.Commands.Management
{
    /// <summary>
    /// Isolate tường đã bị Edit Profile trong View hiện tại.
    /// Phát hiện dựa trên thuộc tính SketchId của Wall.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class Cmd_IsolateEditedWalls : IExternalCommand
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

                // Kiểm tra view type - hỗ trợ 3D, Plan, Section
                if (activeView.ViewType != ViewType.ThreeD && 
                    activeView.ViewType != ViewType.FloorPlan && 
                    activeView.ViewType != ViewType.CeilingPlan &&
                    activeView.ViewType != ViewType.Section &&
                    activeView.ViewType != ViewType.Elevation)
                {
                    TaskDialog.Show("RBC Toolkit", "Lệnh này chỉ hoạt động trên 3D View, Floor Plan, Ceiling Plan, Section hoặc Elevation.");
                    return Result.Cancelled;
                }

                // Lấy tất cả tường trong View hiện tại
                var allWalls = new FilteredElementCollector(doc, activeView.Id)
                    .OfClass(typeof(Wall))
                    .WhereElementIsNotElementType()
                    .Cast<Wall>()
                    .ToList();

                // Lọc tường đã bị Edit Profile (có SketchId khác InvalidElementId)
                List<ElementId> editedWallIds = allWalls
                    .Where(w => w.SketchId != ElementId.InvalidElementId)
                    .Select(w => w.Id)
                    .ToList();

                // Kiểm tra thêm tường trong Group
                var groupedWalls = new FilteredElementCollector(doc, activeView.Id)
                    .OfClass(typeof(Group))
                    .Cast<Group>()
                    .SelectMany(g => g.GetMemberIds())
                    .Select(id => doc.GetElement(id))
                    .OfType<Wall>()
                    .Where(w => w.SketchId != ElementId.InvalidElementId)
                    .Select(w => w.Id)
                    .ToList();

                // Gộp danh sách (loại bỏ trùng lặp)
                var allEditedIds = editedWallIds.Union(groupedWalls).ToList();

                if (allEditedIds.Count == 0)
                {
                    TaskDialog.Show("RBC Toolkit", "Không tìm thấy tường nào bị chỉnh sửa Profile trong View này.");
                    return Result.Succeeded;
                }

                using (Transaction t = new Transaction(doc, "RBC_IsolateEditedWalls"))
                {
                    var failOpts = t.GetFailureHandlingOptions();
                    failOpts.SetClearAfterRollback(true);
                    failOpts.SetDelayedMiniWarnings(false);
                    t.SetFailureHandlingOptions(failOpts);

                    t.Start();

                    // Cô lập tạm thời các tường này
                    activeView.IsolateElementsTemporary(allEditedIds);

                    t.Commit();
                }

                // Hiển thị kết quả
                string msg = $"✓ Tìm thấy {allEditedIds.Count} tường đã bị chỉnh sửa Profile.\n\n";
                msg += $"   • Tường thường: {editedWallIds.Count}\n";
                msg += $"   • Tường trong Group: {groupedWalls.Count}\n\n";
                msg += "Các tường này đã được Isolate tạm thời.\n";
                msg += "Nhấn Reset Temporary Hide/Isolate để hiển thị lại tất cả.";
                
                TaskDialog.Show("RBC Toolkit - Edited Walls", msg);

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
