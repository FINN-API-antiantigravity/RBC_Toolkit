using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RBC.UI.ViewModels;
using RBC.UI.Views;
using RBC.Revit.Handlers;

namespace RBC.Revit.Commands.Auditor
{
    [Transaction(TransactionMode.Manual)]
    public class CadBeamAuditorCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                // 1. Khởi tạo External Event (Để sửa lỗi sau này)
                FixBeamSizeHandler handler = new FixBeamSizeHandler();
                ExternalEvent exEvent = ExternalEvent.Create(handler);

                // 2. Khởi tạo ViewModel và View
                AuditorViewModel viewModel = new AuditorViewModel();
                AuditorView view = new AuditorView(viewModel);

                // 3. Hiển thị cửa sổ (Modal)
                // Gán owner để cửa sổ luôn nổi trên Revit
                System.Windows.Interop.WindowInteropHelper helper = new System.Windows.Interop.WindowInteropHelper(view);
                helper.Owner = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;

                view.ShowDialog();

                // 4. Xử lý sau khi đóng cửa sổ (Nếu người dùng bấm Run)
                if (viewModel.WasRunClicked)
                {
                    TaskDialog.Show("RBC", "Bạn đã bấm nút CHẠY! (Logic quét dầm sẽ được thêm vào đây)");
                    // TODO: Gọi hàm ScanBeam() và tính toán ở đây...
                }

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }
    }
}