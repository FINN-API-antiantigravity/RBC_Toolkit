using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RBC.Revit.Services;
using RBC.UI.Views;
using RBC.UI.ViewModels;

namespace RBC.Revit.Commands
{
    /// <summary>
    /// Lệnh tạo chống thấm mặt bên và mặt đáy hàng loạt cho nhiều đối tượng
    /// Hỗ trợ: Pre-selection (chọn trước) hoặc PickObjects
    /// Hiển thị dialog cho phép chọn Category và loại chống thấm
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class Cmd_BatchWaterproofing : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            try
            {
                // 1. Khởi tạo Service
                var service = new WaterproofingService(uidoc);

                // 2. Lấy đối tượng đã chọn sẵn (Pre-selection) hoặc cho chọn mới
                var selectedElements = GetSelectedElements(uidoc, doc, service);
                if (selectedElements.Count == 0)
                {
                    TaskDialog.Show("Thông báo", "Không có đối tượng nào được chọn.\n\nVui lòng chọn các đối tượng (móng, cột, dầm...) trước khi chạy lệnh, hoặc chọn trong hộp thoại.");
                    return Result.Cancelled;
                }

                // 3. Nhóm elements theo Category và đếm số lượng
                var categoryCount = selectedElements
                    .Where(e => e.Category != null)
                    .GroupBy(e => e.Category.Name)
                    .ToDictionary(g => g.Key, g => g.Count());

                if (categoryCount.Count == 0)
                {
                    TaskDialog.Show("Thông báo", "Các đối tượng được chọn không có Category hợp lệ.");
                    return Result.Cancelled;
                }

                // 4. Hiển thị Dialog chọn Category và Options
                var viewModel = new BatchWaterproofingViewModel(null);
                viewModel.LoadCategories(categoryCount);

                var dialog = new BatchWaterproofingView();
                // Gán close action
                viewModel = new BatchWaterproofingViewModel(() => dialog.Close());
                viewModel.LoadCategories(categoryCount);
                dialog.DataContext = viewModel;

                bool? dialogResult = dialog.ShowDialog();
                
                if (!viewModel.IsConfirmed)
                {
                    return Result.Cancelled;
                }

                // 5. Lấy options từ dialog
                var selectedCategories = viewModel.GetSelectedCategories();
                var options = new BatchWaterproofingOptions
                {
                    CreateSideWaterproofing = viewModel.CreateSideWaterproofing,
                    CreateBottomWaterproofing = viewModel.CreateBottomWaterproofing,
                    SelectedCategories = selectedCategories
                };

                // 6. Lọc elements theo categories đã chọn
                var filteredElements = selectedElements
                    .Where(e => e.Category != null && selectedCategories.Contains(e.Category.Name))
                    .ToList();

                if (filteredElements.Count == 0)
                {
                    TaskDialog.Show("Thông báo", "Không có đối tượng nào thuộc các Category đã chọn.");
                    return Result.Cancelled;
                }

                // 7. Tạo chống thấm hàng loạt
                BatchWaterproofingResult result;
                using (Transaction t = new Transaction(doc, "RBC: Tạo Chống Thấm Hàng Loạt"))
                {
                    t.Start();
                    result = service.CreateBatchWaterproofingWithOptions(filteredElements, options);
                    
                    if (!result.Success && result.WallsCreated == 0 && result.FloorsCreated == 0)
                    {
                        t.RollBack();
                        TaskDialog.Show("Lỗi", result.Message);
                        return Result.Failed;
                    }
                    
                    t.Commit();
                }

                // 8. Hiển thị kết quả
                TaskDialog resultDialog = new TaskDialog("Hoàn thành");
                resultDialog.MainInstruction = "Đã tạo chống thấm thành công!";
                resultDialog.MainContent = 
                    $"Đối tượng đã xử lý: {result.ElementsProcessed}\n" +
                    $"────────────────────\n" +
                    $"Tường (mặt bên): {result.WallsCreated} | Diện tích: {result.TotalWallArea:F2} m²\n" +
                    $"Sàn (mặt đáy): {result.FloorsCreated} | Diện tích: {result.TotalFloorArea:F2} m²\n" +
                    $"────────────────────\n" +
                    $"TỔNG DIỆN TÍCH: {result.TotalArea:F2} m²";
                
                if (result.SkippedAdjacentFaces > 0 || result.SkippedExistingWalls > 0 || result.SkippedExistingFloors > 0)
                {
                    resultDialog.MainContent += $"\n\nBỏ qua: {result.SkippedAdjacentFaces} mặt tiếp giáp, " +
                        $"{result.SkippedExistingWalls} tường đã có, {result.SkippedExistingFloors} sàn đã có";
                }
                
                if (result.FailedFaces > 0 || result.FailedElements > 0)
                {
                    resultDialog.MainContent += $"\n\nLỗi: {result.FailedFaces} mặt, {result.FailedElements} đối tượng";
                }
                
                resultDialog.Show();

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show("Lỗi", $"Đã xảy ra lỗi: {ex.Message}");
                return Result.Failed;
            }
        }

        /// <summary>
        /// Lấy các đối tượng đã chọn sẵn hoặc cho người dùng chọn mới
        /// Hỗ trợ tất cả đối tượng có geometry (bao gồm Family)
        /// </summary>
        private IList<Element> GetSelectedElements(UIDocument uidoc, Document doc, WaterproofingService service)
        {
            // Kiểm tra pre-selection
            var currentSelection = uidoc.Selection.GetElementIds();
            if (currentSelection.Count > 0)
            {
                // Lọc các đối tượng có geometry từ pre-selection
                var validElements = currentSelection
                    .Select(id => doc.GetElement(id))
                    .Where(e => e != null && HasGeometry(e))
                    .ToList();

                if (validElements.Count > 0)
                {
                    return validElements;
                }
            }

            // Nếu không có pre-selection phù hợp, cho chọn mới
            return service.PickMultipleElements();
        }

        /// <summary>
        /// Kiểm tra element có geometry không
        /// </summary>
        private bool HasGeometry(Element elem)
        {
            Options opt = new Options { ComputeReferences = true };
            GeometryElement geom = elem.get_Geometry(opt);
            return geom != null;
        }
    }
}
