using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RBC.Core.Models;
using RBC.Revit.Models;

namespace RBC.Revit.Handlers
{
    public class FixBeamSizeHandler : IExternalEventHandler
    {
        private List<BeamAuditData> _errorsToFix;
        private const double FEET_TO_MM = 304.8;

        // Hàm nhận dữ liệu từ ViewModel
        public void SetData(List<BeamAuditData> errors)
        {
            _errorsToFix = errors;
        }

        public void Execute(UIApplication app)
        {
            if (_errorsToFix == null || _errorsToFix.Count == 0) return;

            Document doc = app.ActiveUIDocument.Document;
            int count = 0;

            using (Transaction t = new Transaction(doc, "RBC Fix Beam Size"))
            {
                t.Start();
                foreach (var item in _errorsToFix)
                {
                    if (item.MatchedCadText == null) continue;

                    FamilyInstance beam = item.BeamData.Beam;
                    // Logic đơn giản: Set tham số b/h (Có thể nâng cấp Swap Type sau)
                    Parameter b = beam.LookupParameter("b") ?? beam.Symbol.LookupParameter("b");
                    Parameter h = beam.LookupParameter("h") ?? beam.Symbol.LookupParameter("h");

                    if (b != null && !b.IsReadOnly && h != null && !h.IsReadOnly)
                    {
                        b.Set(item.MatchedCadText.WidthMM / FEET_TO_MM);
                        h.Set(item.MatchedCadText.HeightMM / FEET_TO_MM);
                        count++;
                    }
                }
                t.Commit();
            }
            TaskDialog.Show("RBC Fix", $"Đã sửa xong {count} dầm.");
        }

        public string GetName() => "FixBeamSizeHandler";
    }
}