using System;
using System.Reflection;
using Autodesk.Revit.UI;

namespace RBC.Revit
{
    public class App : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication a)
        {
            string tabName = "RBC TOOLKIT";
            string assemblyPath = Assembly.GetExecutingAssembly().Location;
            try { a.CreateRibbonTab(tabName); } catch { }

            RibbonPanel panelWall = null;
            try { panelWall = a.CreateRibbonPanel(tabName, "Architecture"); }
            catch { foreach (RibbonPanel p in a.GetRibbonPanels(tabName)) if (p.Name == "Architecture") panelWall = p; }

            if (panelWall != null)
            {
                PushButtonData btnData = new PushButtonData("cmdAttachBaseWall", "Attach\nBase Wall", assemblyPath, "RBC.Revit.Commands.AttachWallCommand");
                btnData.ToolTip = "Attach chân tường xuống dầm/sàn Link (Hybrid V2).";
                panelWall.AddItem(btnData);
            }
            return Result.Succeeded;
        }
        public Result OnShutdown(UIControlledApplication a) => Result.Succeeded;
    }
}