using System;
using System.Collections.Generic;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RBC.Core;
using RBC.Revit.Services;
using RBC.Revit.Utils;

namespace RBC.Revit.Commands
{
    [Transaction(TransactionMode.Manual)]
    public class Cmd_ColorizeFloorsByElevation : IExternalCommand
    {
        private const string ToolName = "Floor Elevation";

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var uiapp = commandData.Application;
            var uidoc = uiapp.ActiveUIDocument;
            var doc = uidoc.Document;

            try
            {
                var activeView = doc.ActiveView;

                if (!activeView.AreGraphicsOverridesAllowed())
                {
                    RbcDialog.ShowError(ToolName,
                        "View hiện tại không hỗ trợ ghi đè đồ họa.\n" +
                        "Vui lòng mở View 3D hoặc Floor Plan rồi thử lại.");
                    return Result.Failed;
                }

                var service = new FloorElevationColorizerService(doc, activeView);

                // ── TOGGLE: nếu đã có filter → reset, nếu chưa → apply ──
                if (service.HasExistingOverrides())
                {
                    string resetReport = service.ClearAllOverrides();
                    RbcDialog.Show(ToolName, resetReport);
                    return Result.Succeeded;
                }

                // ── APPLY MODE ──
                var hostFloors = service.CollectHostFloors();
                var linkFloors = service.CollectLinkFloors();

                var allFloors = new List<FloorElevationEntry>();
                allFloors.AddRange(hostFloors);
                allFloors.AddRange(linkFloors);

                if (allFloors.Count == 0)
                {
                    RbcDialog.Show(ToolName,
                        "Không tìm thấy sàn nào trong View hiện tại.\n" +
                        "Đảm bảo View hiển thị các đối tượng Floors.");
                    return Result.Succeeded;
                }

                string report = service.ApplyColorOverrides(allFloors);
                RbcDialog.Show(ToolName, report);

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                RbcDialog.ShowError(ToolName, $"Lỗi: {ex.Message}\n\n{ex.StackTrace}");
                return Result.Failed;
            }
        }
    }
}
