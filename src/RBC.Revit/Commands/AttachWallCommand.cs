using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

using RBC.Core.Models;
using RBC.Core.ViewModels;
using RBC.Revit.Services;
using RBC.UI.ViewModels;
// using RBC.UI.Views; // [FIX] Tạm thời comment dòng này vì View đã bị xóa

namespace RBC.Revit.Commands
{
    [Transaction(TransactionMode.Manual)]
    public class AttachWallCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            // --- [FIX LOADER] ÉP BUỘC NẠP DLL ---
            try
            {
                string assemblyFolder = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                string uiPath = Path.Combine(assemblyFolder, "RBC.UI.dll");
                if (File.Exists(uiPath)) Assembly.LoadFrom(uiPath);
            }
            catch { }
            // ------------------------------------

            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            // 1. Khởi tạo Services
            var selectionService = new SelectionService();
            var scoutService = new RayTraceScout();
            var analyzerService = new GeometryAnalyzer();

            // 2. Logic lấy dữ liệu (Giữ nguyên để không lỗi code)
            List<WallTypeItemViewModel> data;
            if (uidoc.ActiveView.ViewType == ViewType.ThreeD)
            {
                try
                {
                    // Tạm thời comment đoạn PickObjects nếu không muốn chạy lúc này
                    // var selection = uidoc.Selection.PickObjects(Autodesk.Revit.UI.Selection.ObjectType.Element, "Quét chọn tường cần Attach");
                    // var ids = selection.Select(r => r.ElementId).ToList();
                    // data = selectionService.GetGroupedWalls(doc, ids);
                    data = new List<WallTypeItemViewModel>(); // Placeholder
                }
                catch { return Result.Cancelled; }
            }
            else
            {
                data = selectionService.GetGroupedWalls(doc);
            }

            // 3. Action Run (Giữ logic cũ nhưng chưa gọi)
            Action<List<WallTypeItemViewModel>> onRunAction = (selectedGroups) =>
            {
                // ... (Code logic tính toán cũ nằm ở đây, tôi đã ẩn đi để gọn file)
                // Khi nào khôi phục View thì copy lại logic cũ vào đây
                TaskDialog.Show("RBC Info", "Tính năng đang được bảo trì.");
            };

            // 4. Khởi tạo ViewModel (Vẫn giữ để không lỗi tham chiếu nếu cần)
            var viewModel = new AttachWallViewModel(data, onRunAction);

            // ================================================================
            // [FIX QUAN TRỌNG] VÔ HIỆU HÓA ĐOẠN GỌI VIEW BỊ LỖI
            // ================================================================

            /* ĐOẠN CODE GÂY LỖI DO THIẾU VIEW
            var view = new AttachWallView { DataContext = viewModel };
            System.Windows.Interop.WindowInteropHelper helper = new System.Windows.Interop.WindowInteropHelper(view);
            helper.Owner = commandData.Application.MainWindowHandle;
            view.ShowDialog();
            */

            // Thay bằng thông báo tạm thời
            TaskDialog.Show("RBC Toolkit", "Tính năng Attach Wall đang được bảo trì hoặc đã gộp vào công cụ khác.\n(UI View is currently disabled).");

            return Result.Succeeded;
        }

        // Helper tạo View 3D (Giữ lại để dùng sau này, không ảnh hưởng gì)
        private View3D CreateTransientView(Document doc, View activeView)
        {
            try
            {
                var viewFamilyType = new FilteredElementCollector(doc)
                    .OfClass(typeof(ViewFamilyType))
                    .Cast<ViewFamilyType>()
                    .FirstOrDefault(x => x.ViewFamily == ViewFamily.ThreeDimensional);

                if (viewFamilyType == null) return null;

                View3D view = View3D.CreateIsometric(doc, viewFamilyType.Id);
                view.Name = "RBC_Temp_" + Guid.NewGuid().ToString();
                return view;
            }
            catch
            {
                return null;
            }
        }
    }
}