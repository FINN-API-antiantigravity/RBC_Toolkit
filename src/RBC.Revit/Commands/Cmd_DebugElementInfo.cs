using System;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace RBC.Revit.Commands
{
    [Transaction(TransactionMode.Manual)]
    public class Cmd_DebugElementInfo : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            try
            {
                // 1. Pick Object
                Reference refElem = uidoc.Selection.PickObject(ObjectType.Element, "Chọn cấu kiện để kiểm tra thông tin");
                Element elem = doc.GetElement(refElem);

                if (elem == null) return Result.Failed;

                // 2. Build Info
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("=== DEBUG INFO ===");
                sb.AppendLine($"ID: {elem.Id}");
                sb.AppendLine($"Name: {elem.Name}");
                sb.AppendLine($"Category: {elem.Category?.Name}");

                if (elem is FamilyInstance fi)
                {
                    sb.AppendLine($"\n--- FAMILY INFO ---");
                    sb.AppendLine($"Family: {fi.Symbol.Family.Name}");
                    sb.AppendLine($"Type: {fi.Symbol.Name}");

                    // Check Instance Params
                    sb.AppendLine($"\n--- INSTANCE PARAMS ---");
                    CheckParam(elem, "b", sb);
                    CheckParam(elem, "Width", sb);
                    CheckParam(elem, "Rộng", sb);
                    CheckParam(elem, "h", sb);
                    CheckParam(elem, "Height", sb);
                    CheckParam(elem, "Cao", sb);

                    // Check Type Params
                    sb.AppendLine($"\n--- TYPE PARAMS ---");
                    CheckParam(fi.Symbol, "b", sb);
                    CheckParam(fi.Symbol, "Width", sb);
                    CheckParam(fi.Symbol, "Rộng", sb);
                    CheckParam(fi.Symbol, "h", sb);
                    CheckParam(fi.Symbol, "Height", sb);
                    CheckParam(fi.Symbol, "Cao", sb);
                }
                else if (elem is TextNote tn)
                {
                    sb.AppendLine($"\n--- TEXT NOTE ---");
                    sb.AppendLine($"Content: {tn.Text}");
                    sb.AppendLine($"Type: {tn.TextNoteType.Name}");
                }
                else if (elem is CurveElement ce)
                {
                    sb.AppendLine($"\n--- CURVE ELEMENT ---");
                    GraphicsStyle gs = ce.LineStyle as GraphicsStyle;
                    sb.AppendLine($"Line Style: {gs?.Name ?? "N/A"}");
                }

                // 3. Show
                TaskDialog.Show("RBC Debugger", sb.ToString());
                return Result.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return Result.Cancelled;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }

        private void CheckParam(Element e, string name, StringBuilder sb)
        {
            Parameter p = e.LookupParameter(name);
            if (p != null)
            {
                string val = "";
                if (p.StorageType == StorageType.Double) val = $"{p.AsDouble() * 304.8:F2} mm";
                else if (p.StorageType == StorageType.String) val = p.AsString();
                else val = p.AsValueString();

                sb.AppendLine($"- {name}: {val} (HasValue: {p.HasValue})");
            }
        }
    }
}