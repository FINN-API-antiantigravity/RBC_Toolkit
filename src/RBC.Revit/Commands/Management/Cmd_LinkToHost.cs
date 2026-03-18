// RBC_LinkToHost - Command V1.0
// Chuyển đối tượng từ Revit Link thành Generic Model trong Host
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using RBC.Revit.Services;
using RBC.UI.Views;
using RBC.UI.ViewModels;

namespace RBC.Revit.Commands.Management
{
    [Transaction(TransactionMode.Manual)]
    public class Cmd_LinkToHost : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            try
            {
                // 1. Tìm tất cả Link Instances đã load
                var linkInstances = LinkToHostConverterService.GetAllLinkInstances(doc);

                if (linkInstances.Count == 0)
                {
                    TaskDialog.Show("Link to Host", "Không tìm thấy Revit Link nào đã load trong dự án.");
                    return Result.Succeeded;
                }

                // 2. Hiện Dialog
                var dialog = new LinkToHostConverterView();
                var vm = new LinkToHostConverterViewModel(() => dialog.Close());

                // Đổ danh sách Links vào VM
                foreach (var link in linkInstances)
                {
                    string linkName = link.GetLinkDocument()?.Title ?? link.Name;
                    vm.AddLink(link.Id.ToString(), linkName);
                }

                // Chọn link đầu tiên mặc định
                if (vm.AvailableLinks.Count > 0)
                    vm.SelectedLink = vm.AvailableLinks[0];

                dialog.DataContext = vm;
                dialog.ShowDialog();

                if (!vm.IsConfirmed || vm.SelectedLink == null)
                    return Result.Succeeded;

                // 3. Resolve selected link
                ElementId linkId = new ElementId(int.Parse(vm.SelectedLink.Id));
                RevitLinkInstance selectedLink = doc.GetElement(linkId) as RevitLinkInstance;

                if (selectedLink == null)
                {
                    TaskDialog.Show("Lỗi", "Không tìm thấy Link Instance đã chọn.");
                    return Result.Failed;
                }

                var service = new LinkToHostConverterService(doc);
                LinkConvertResult result = null;

                // 4. Xử lý theo Mode
                switch (vm.SelectedMode)
                {
                    case LinkToHostConverterViewModel.ConvertMode.WindowSelection:
                        result = ExecuteWindowSelection(uidoc, service, selectedLink);
                        break;

                    case LinkToHostConverterViewModel.ConvertMode.ActiveView:
                        result = service.ConvertByActiveView(selectedLink, doc.ActiveView);
                        break;

                    case LinkToHostConverterViewModel.ConvertMode.AllWithCategory:
                        result = ExecuteCategoryFilter(service, selectedLink, vm);
                        break;
                }

                // 5. Hiện kết quả
                if (result != null)
                {
                    string title = result.Success ? "Hoàn thành" : "Cảnh báo";
                    TaskDialog.Show(title, result.Message);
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
                TaskDialog.Show("Lỗi", $"Đã xảy ra lỗi: {ex.Message}\n\n{ex.StackTrace}");
                return Result.Failed;
            }
        }

        /// <summary>
        /// Mode 1: Quét chọn — gọi PickBox rồi chuyển đổi
        /// </summary>
        private LinkConvertResult ExecuteWindowSelection(
            UIDocument uidoc, 
            LinkToHostConverterService service, 
            RevitLinkInstance linkInstance)
        {
            try
            {
                // PickBox cho phép user vẽ hình chữ nhật
                PickedBox pickedBox = uidoc.Selection.PickBox(
                    PickBoxStyle.Crossing, 
                    "Quét chọn vùng chứa đối tượng Link cần chuyển đổi");

                return service.ConvertByWindowSelection(linkInstance, pickedBox);
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return new LinkConvertResult { Message = "Đã hủy thao tác quét chọn." };
            }
        }

        /// <summary>
        /// Mode 3: Lọc Category — load categories, hiện dialog 2, rồi chuyển đổi
        /// </summary>
        private LinkConvertResult ExecuteCategoryFilter(
            LinkToHostConverterService service, 
            RevitLinkInstance linkInstance,
            LinkToHostConverterViewModel vm)
        {
            // Load categories nếu chưa có
            if (vm.Categories.Count == 0)
            {
                var categories = service.GetAvailableCategories(linkInstance);
                if (categories.Count == 0)
                {
                    return new LinkConvertResult { Message = "Không tìm thấy Category nào trong Link." };
                }

                // Chuyển đổi sang format VM
                var catData = categories.Select(c => 
                    Tuple.Create(c.Name, (object)c.CategoryId, c.Count)).ToList();
                vm.LoadCategories(catData);

                // Hiện dialog lần 2 để chọn categories  
                var catDialog = new LinkToHostConverterView();
                // Force mode 3 and load data
                var catVm = new LinkToHostConverterViewModel(() => catDialog.Close());
                catVm.IsAllWithCategory = true;
                catVm.AddLink(vm.SelectedLink.Id, vm.SelectedLink.Name);
                catVm.SelectedLink = catVm.AvailableLinks[0];
                catVm.LoadCategories(catData);

                catDialog.DataContext = catVm;
                catDialog.ShowDialog();

                if (!catVm.IsConfirmed)
                    return new LinkConvertResult { Message = "Đã hủy chọn Category." };

                // Lấy category IDs đã chọn
                var selectedIds = catVm.SelectedCategoryIds
                    .Cast<ElementId>()
                    .ToList();

                return service.ConvertByCategories(linkInstance, selectedIds);
            }
            else
            {
                // Categories đã được load trước đó (từ dialog chính)
                var selectedIds = vm.SelectedCategoryIds
                    .Cast<ElementId>()
                    .ToList();

                return service.ConvertByCategories(linkInstance, selectedIds);
            }
        }
    }
}
