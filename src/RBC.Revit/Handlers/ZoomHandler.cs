using Autodesk.Revit.UI;
using Autodesk.Revit.DB;
using System.Collections.Generic;

namespace RBC.Revit.Handlers
{
    public class ZoomHandler : IExternalEventHandler
    {
        private ElementId _targetId;

        // Hàm nhận ID từ ViewModel
        public void SetTarget(string elementIdStr)
        {
            if (ElementId.TryParse(elementIdStr, out ElementId eid))
            {
                _targetId = eid;
            }
            else
            {
                _targetId = ElementId.InvalidElementId;
            }
        }

        public void Execute(UIApplication app)
        {
            if (_targetId == null || _targetId == ElementId.InvalidElementId) return;

            UIDocument uidoc = app.ActiveUIDocument;

            try
            {
                // 1. Chọn đối tượng
                uidoc.Selection.SetElementIds(new List<ElementId> { _targetId });

                // 2. Zoom tới đối tượng (ShowElements tự động zoom và pan tới view tốt nhất)
                uidoc.ShowElements(_targetId);
            }
            catch { }
        }

        public string GetName() => "RBC Zoom Handler";
    }
}