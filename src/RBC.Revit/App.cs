using System;
using System.Reflection;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;

namespace RBC.Revit
{
    public class App : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication a)
        {
            string tabName = "RBC TOOLKIT";
            try { a.CreateRibbonTab(tabName); } catch { } // Bỏ qua nếu tab đã có

            // Tạo Panel
            RibbonPanel panel = a.CreateRibbonPanel(tabName, "Auditor");

            // Tạo Nút Bấm
            string path = Assembly.GetExecutingAssembly().Location;
            PushButtonData btnData = new PushButtonData(
                "cmdBeamAuditor",
                "Beam\nAuditor",
                path,
                "RBC.Revit.Commands.Auditor.CadBeamAuditorCommand"); // Namespace phải chính xác

            // Thêm Tooltip
            btnData.ToolTip = "Kiểm tra sai khác giữa Dầm Revit và CAD Link.";

            // (Tùy chọn) Thêm Icon nếu bạn có file ảnh trong Resources
            // btnData.LargeImage = new BitmapImage(new Uri("pack://application:,,,/RBC.Revit;component/Resources/icon.png"));

            panel.AddItem(btnData);

            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication a)
        {
            return Result.Succeeded;
        }
    }
}