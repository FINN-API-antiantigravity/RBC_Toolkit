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
            string assemblyPath = Assembly.GetExecutingAssembly().Location;

            // 1. Tạo Tab (Nếu chưa có)
            try { a.CreateRibbonTab(tabName); } catch { }

            // =========================================================
            // PANEL 1: AUDITOR (Cũ)
            // =========================================================
            RibbonPanel panelAuditor = null;
            try
            {
                // Thử tạo panel mới
                panelAuditor = a.CreateRibbonPanel(tabName, "Auditor");
            }
            catch
            {
                // Nếu panel đã tồn tại thì lấy lại (đề phòng lỗi)
                foreach (RibbonPanel p in a.GetRibbonPanels(tabName))
                {
                    if (p.Name == "Auditor") panelAuditor = p;
                }
            }

            if (panelAuditor != null)
            {
                PushButtonData btnAuditorData = new PushButtonData(
                    "cmdBeamAuditor",
                    "Beam\nAuditor",
                    assemblyPath,
                    "RBC.Revit.Commands.Auditor.CadBeamAuditorCommand");

                btnAuditorData.ToolTip = "Kiểm tra sai khác giữa Dầm Revit và CAD Link.";
                // btnAuditorData.LargeImage = new BitmapImage(new Uri("pack://application:,,,/RBC.Revit;component/Resources/Icons/AuditorIcon32.png"));

                panelAuditor.AddItem(btnAuditorData);
            }

            // =========================================================
            // PANEL 2: WALL TOOLS (Mới - Chứa lệnh Attach Wall)
            // =========================================================
            RibbonPanel panelWall = null;
            try
            {
                panelWall = a.CreateRibbonPanel(tabName, "Architecture");
            }
            catch
            {
                foreach (RibbonPanel p in a.GetRibbonPanels(tabName))
                {
                    if (p.Name == "Architecture") panelWall = p;
                }
            }

            if (panelWall != null)
            {
                PushButtonData btnAttachWallData = new PushButtonData(
                    "cmdAttachBaseWall", // ID duy nhất của nút
                    "Attach\nBase Wall", // Tên hiển thị (xuống dòng bằng \n)
                    assemblyPath,
                    "RBC.Revit.Commands.AttachWallCommand"); // Full namespace của Command mới

                btnAttachWallData.ToolTip = "Tự động Attach chân tường (Base) xuống Sàn/Dầm Linked.";

                // Nếu bạn có icon, hãy bỏ comment dòng dưới và đảm bảo Build Action của ảnh là 'Resource'
                // btnAttachWallData.LargeImage = new BitmapImage(new Uri("pack://application:,,,/RBC.Revit;component/Resources/Icons/AttachIcon32.png"));

                panelWall.AddItem(btnAttachWallData);
            }

            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication a)
        {
            return Result.Succeeded;
        }
    }
}