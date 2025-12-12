using System;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace RBC.Revit.Commands
{
    [Transaction(TransactionMode.Manual)]
    public class Cmd_AnalyzeExplodedCad : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            try
            {
                // 1. Chọn đối tượng cần soi
                Reference refElem = uidoc.Selection.PickObject(ObjectType.Element, "Chọn Line hoặc Text (từ CAD Explode) để phân tích");
                Element elem = doc.GetElement(refElem);

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("=== PHÂN TÍCH ĐỐI TƯỢNG CAD ===");
                sb.AppendLine($"Class Type: {elem.GetType().Name}");
                sb.AppendLine($"Category: {elem.Category?.Name}");
                sb.AppendLine($"ID: {elem.Id}");

                // 2. Phân tích nếu là Line (CurveElement)
                if (elem is CurveElement curveElem)
                {
                    sb.AppendLine("\n--- THÔNG TIN LINE (NÉT VẼ) ---");

                    // Kiểm tra LineStyle
                    ElementId styleId = curveElem.LineStyle.Id;
                    GraphicsStyle gs = doc.GetElement(styleId) as GraphicsStyle;

                    if (gs != null)
                    {
                        sb.AppendLine($"GraphicsStyle Name (Tên Layer): '{gs.Name}'");
                        sb.AppendLine($"GraphicsStyle Category: '{gs.GraphicsStyleCategory.Name}'");

                        // Kiểm tra Parent Category (Quan trọng để lọc)
                        if (gs.GraphicsStyleCategory.Parent != null)
                        {
                            sb.AppendLine($"Parent Category: '{gs.GraphicsStyleCategory.Parent.Name}'");
                        }
                    }
                    else
                    {
                        sb.AppendLine("LineStyle: Null hoặc không xác định.");
                    }

                    // Kiểm tra loại đường (Model hay Detail)
                    if (elem is ModelCurve) sb.AppendLine("Loại: Model Line (3D)");
                    else if (elem is DetailCurve) sb.AppendLine("Loại: Detail Line (2D)");
                }
                // 3. Phân tích nếu là Text (TextNote)
                else if (elem is TextNote textNote)
                {
                    sb.AppendLine("\n--- THÔNG TIN TEXT ---");
                    sb.AppendLine($"Nội dung: '{textNote.Text}'");

                    TextNoteType type = doc.GetElement(textNote.GetTypeId()) as TextNoteType;
                    if (type != null)
                    {
                        sb.AppendLine($"Type Name: '{type.Name}'");
                        sb.AppendLine($"Family Name: '{type.FamilyName}'");
                    }
                }

                // 4. Kiểm tra xem có bị Group hay Pin không? (CAD nổ thường hay bị Group)
                sb.AppendLine($"\nGroupId: {elem.GroupId}");
                sb.AppendLine($"Pinned: {elem.Pinned}");

                TaskDialog.Show("RBC Deep Scanner", sb.ToString());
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
    }
}