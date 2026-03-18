using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using RBC.Revit.Utils;

namespace RBC.Revit.Commands
{
    [Transaction(TransactionMode.Manual)]
    public class Cmd_TestTypeFilter : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            try
            {
                // Step 1: Pick source element
                TaskDialog.Show("Test Filter", "Bước 1: Chọn một đối tượng MẪU để lấy Type cần lọc.");
                
                Reference refSample = uidoc.Selection.PickObject(ObjectType.Element, "Chọn đối tượng mẫu");
                Element sampleElem = doc.GetElement(refSample);
                
                ElementId targetTypeId = sampleElem.GetTypeId();
                if (targetTypeId == ElementId.InvalidElementId)
                {
                    TaskDialog.Show("Error", "Đối tượng này không có Type ID hợp lệ.");
                    return Result.Failed;
                }

#pragma warning disable CS0618
                BuiltInCategory targetCategory = (BuiltInCategory)sampleElem.Category.Id.IntegerValue;
#pragma warning restore CS0618
                
                string typeName = doc.GetElement(targetTypeId)?.Name ?? "Unknown";
                string catName = sampleElem.Category.Name;

                TaskDialog.Show("Filter Activated", $"Đã thiết lập Filter:\n- Category: {catName}\n- Type: {typeName}\n\nThử chọn các đối tượng khác. Bạn sẽ chỉ chọn được đối tượng cùng Type này!");

                // Step 2: Initialize Filter
                var myFilter = new CategoryAndTypeSelectionFilter(targetCategory, targetTypeId);

                // Step 3: Pick loop using filter
                while (true)
                {
                    try
                    {
                        Reference r = uidoc.Selection.PickObject(ObjectType.Element, myFilter, $"Pick {catName}: {typeName} (ESC để dừng)");
                        Element picked = doc.GetElement(r);
                        
                        // Show tooltip/status in Revit status bar roughly, but here dialog for confirmation
                        // TaskDialog.Show("Success", $"Đã pick: {picked.Name}");
                    }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                    {
                        break;
                    }
                }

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
