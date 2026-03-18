using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RBC.Revit.Handlers
{
    public class SectionBoxHandler : IExternalEventHandler
    {
        private ElementId _targetWallId;

        public void SetTarget(ElementId id) => _targetWallId = id;

        public void Execute(UIApplication app)
        {
            if (_targetWallId == null) return;
            UIDocument uidoc = app.ActiveUIDocument;

            try
            {
                // 1. Kiểm tra View 3D
                if (!(uidoc.ActiveView is View3D))
                {
                    TaskDialog.Show("RBC", "Vui lòng mở View 3D trước khi soi lỗi.");
                    return;
                }

                // 2. Chọn đối tượng (Set Selection)
                uidoc.Selection.SetElementIds(new List<ElementId> { _targetWallId });

                // 3. Gọi lệnh "Selection Box" (BX) của Revit
                // Lệnh này tự động tính toán Box, tự xoay, tự zoom, tự padding chuẩn chỉ.
                RevitCommandId bxCommandId = RevitCommandId.LookupPostableCommandId(PostableCommand.SelectionBox);

                if (app.CanPostCommand(bxCommandId))
                {
                    app.PostCommand(bxCommandId);
                }
                else
                {
                    TaskDialog.Show("RBC", "Không thể gọi lệnh Selection Box (BX).");
                }
            }
            catch (Exception ex)
            {
                TaskDialog.Show("RBC Error", "Lỗi: " + ex.Message);
            }
        }

        public string GetName() => "Native BX Command Handler";
    }
}