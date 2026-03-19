using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RBC.UI.ViewModels;
using RBC.UI.Views;

namespace RBC.Revit.Commands.Management
{
    [Transaction(TransactionMode.Manual)]
    public class Cmd_AdvancedSelection : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            try
            {
                // 1. Get current selection
                ICollection<ElementId> selectedIds = uidoc.Selection.GetElementIds();
                
                if (selectedIds.Count == 0)
                {
                    TaskDialog.Show("Info", "Vui lòng chọn (quét) các đối tượng trước khi chạy lệnh.");
                    return Result.Cancelled;
                }

                // 2. Process Data
                List<Element> selectedElements = new List<Element>();
                foreach (ElementId id in selectedIds)
                {
                    Element e = doc.GetElement(id);
                    if (e != null && e.Category != null)
                    {
                        selectedElements.Add(e);
                    }
                }

                if (selectedElements.Count == 0)
                {
                    TaskDialog.Show("Info", "Không có đối tượng hợp lệ trong vùng chọn.");
                    return Result.Cancelled;
                }

                // Group by Category
                var categoryGroups = selectedElements
                    .GroupBy(e => e.Category.Id.IntegerValue)
                    .Select(g => new AdvancedSelectionViewModel.CategoryInfo
                    {
                        Id = g.Key,
                        Name = g.First().Category.Name,
                        Count = g.Count(),
                        // Group by Type within Category
                        Types = g.GroupBy(e => e.GetTypeId())
                                 .Select(tg => {
                                     ElementId typeId = tg.Key;
                                     string typeName = "<No Type>";
                                     if (typeId != ElementId.InvalidElementId)
                                     {
                                         Element typeElem = doc.GetElement(typeId);
                                         typeName = typeElem?.Name ?? "<Unknown>";
                                     }
                                     
                                     return new AdvancedSelectionViewModel.TypeInfo
                                     {
                                         ElementTypeId = typeId, // Store as ElementId object (or int for older logic, but object safe)
                                         Id = typeId.ToString(),
                                         Name = typeName,
                                         Count = tg.Count(),
                                         IsChecked = false
                                     };
                                 }).ToList()
                    })
                    .ToList();

                // 3. Show UI
                var view = new AdvancedSelectionView();
                var viewModel = new AdvancedSelectionViewModel(() => view.Close());
                viewModel.LoadData(categoryGroups);
                view.DataContext = viewModel;
                
                view.ShowDialog();

                // 4. Update Selection
                if (viewModel.IsConfirmed)
                {
                    // Filter logic:
                    // Only keep elements that belong to Selected Category AND one of the Selected Types
                    int targetCatId = viewModel.SelectedCategory.Id;
                    HashSet<ElementId> targetTypeIds = new HashSet<ElementId>(
                        viewModel.SelectedTypeIds.Cast<ElementId>()
                    );

                    List<ElementId> finalSelection = new List<ElementId>();

                    foreach (Element e in selectedElements)
                    {
#pragma warning disable CS0618
                        if (e.Category.Id.IntegerValue == targetCatId)
#pragma warning restore CS0618
                        {
                            if (targetTypeIds.Contains(e.GetTypeId()))
                            {
                                finalSelection.Add(e.Id);
                            }
                        }
                    }

                    if (finalSelection.Count > 0)
                    {
                        uidoc.Selection.SetElementIds(finalSelection);
                        // TaskDialog.Show("Success", $"Đã lọc còn {finalSelection.Count} đối tượng.");
                    }
                    else
                    {
                        TaskDialog.Show("Info", "Không có đối tượng nào thỏa mãn điều kiện lọc.");
                        uidoc.Selection.SetElementIds(new List<ElementId>());
                    }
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
