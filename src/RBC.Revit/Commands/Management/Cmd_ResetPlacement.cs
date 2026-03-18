// RBC_ResetPlacement - Version: V3.0
// Chức năng: Mở/Đóng Floating Window để Reset Placement
// Floating Window luôn hiển thị trên cùng, hỗ trợ hotkey F12
// Tương thích: Revit 2023
using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RBC.UI.Views;

namespace RBC.Revit.Commands.Management
{
    /// <summary>
    /// Lệnh Reset Placement: Mở/Đóng Floating Window
    /// Click lần 1: Mở floating window
    /// Click lần 2: Đóng floating window
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class Cmd_ResetPlacement : IExternalCommand
    {
        private static ResetPlacementFloatingView _floatingWindow;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                // Toggle floating window
                if (_floatingWindow == null || !_floatingWindow.IsVisible)
                {
                    // Mở floating window mới
                    _floatingWindow = new ResetPlacementFloatingView(() =>
                    {
                        // Callback sau khi reset - có thể refresh UI nếu cần
                        try
                        {
                            var uiDoc = commandData.Application.ActiveUIDocument;
                            uiDoc?.RefreshActiveView();
                        }
                        catch { }
                    });

                    // Hiển thị modeless (không chặn Revit)
                    _floatingWindow.Show();

                    TaskDialog.Show("RBC Reset Placement", 
                        "✅ Floating Reset Window đã mở!\n\n" +
                        "• Nhấn F12 bất cứ lúc nào để Reset\n" +
                        "• Hoặc click nút trên floating window\n" +
                        "• Click lại nút 'Reset Placement' để đóng window\n\n" +
                        "Window sẽ luôn hiển thị trên cùng.");
                }
                else
                {
                    // Đóng floating window
                    _floatingWindow.Close();
                    _floatingWindow = null;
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
