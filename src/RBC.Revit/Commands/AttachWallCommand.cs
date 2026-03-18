using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RBC.Core.Models;
using RBC.Core.ViewModels;
using RBC.Revit.Handlers; // Đảm bảo đã using namespace chứa Handler
using RBC.UI.ViewModels;
using RBC.UI.Views;

namespace RBC.Revit.Commands
{
    [Transaction(TransactionMode.Manual)]
    public class AttachWallCommand : IExternalCommand
    {
        // Giữ các biến static để quản lý cửa sổ và event không bị mất khi Revit giải phóng bộ nhớ
        public static AttachWallView _inputView;
        public static AttachWallReportView _reportView;

        private static AttachWallHandler _mainHandler;
        private static ExternalEvent _mainEvent;
        private static SectionBoxHandler _sbHandler;
        private static ExternalEvent _sbEvent;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            try
            {
                // 1. KHỞI TẠO CÁC HANDLER VÀ EVENT (CHỈ 1 LẦN)
                if (_mainHandler == null) _mainHandler = new AttachWallHandler();
                if (_mainEvent == null) _mainEvent = ExternalEvent.Create(_mainHandler);

                if (_sbHandler == null) _sbHandler = new SectionBoxHandler();
                if (_sbEvent == null) _sbEvent = ExternalEvent.Create(_sbHandler);

                // 2. XỬ LÝ DỮ LIỆU ĐẦU VÀO (SELECTION)
                var selectionService = new Services.SelectionService(); // Hoặc namespace chứa SelectionService của bạn
                var currentIds = uidoc.Selection.GetElementIds();

                // Lọc lấy ID tường từ selection hiện tại
                var refinedIds = UnpackSelection(doc, currentIds);

                // Lấy danh sách tường để hiển thị lên UI
                List<WallTypeItemViewModel> selectedWallsOnly = null;
                List<WallTypeItemViewModel> allWallsInView = selectionService.GetGroupedWalls(doc, null);

                // Nếu người dùng đang chọn tường, ưu tiên hiển thị danh sách đó
                bool hasValidSelection = false;
                if (refinedIds.Count > 0)
                {
                    selectedWallsOnly = selectionService.GetGroupedWalls(doc, refinedIds);
                    if (selectedWallsOnly != null && selectedWallsOnly.Count > 0)
                    {
                        foreach (var g in selectedWallsOnly) g.IsSelected = true;
                        hasValidSelection = true;
                    }
                }

                // Nếu không có tường nào trong View và cũng không chọn gì -> Báo lỗi nhẹ
                if ((allWallsInView == null || allWallsInView.Count == 0) && !hasValidSelection)
                {
                    TaskDialog.Show("RBC Info", "Không tìm thấy tường nào trong View hiện tại.");
                    return Result.Succeeded;
                }

                // 3. ĐỊNH NGHĨA HÀNH ĐỘNG KHI BẤM NÚT "RUN" TRÊN UI
                Action<List<WallTypeItemViewModel>> onRunAction = (selectedGroups) =>
                {
                    // Truyền dữ liệu vào Handler
                    _mainHandler.SetData(selectedGroups);
                    // Truyền context để Handler có thể gọi ngược lại (Zoom/SectionBox)
                    _mainHandler.SetInteractionContext(_sbHandler, _sbEvent);

                    // Kích hoạt Event chạy tính toán (V15 Logic)
                    _mainEvent.Raise();

                    // Đóng cửa sổ chọn
                    if (_inputView != null)
                    {
                        _inputView.Close();
                        _inputView = null;
                    }
                };

                // 4. KHỞI TẠO VIEW MODEL VÀ VIEW
                var vm = new AttachWallViewModel(allWallsInView, selectedWallsOnly, onRunAction);

                // Cấu hình trạng thái mặc định của UI
                vm.HasSelection = hasValidSelection;
                if (hasValidSelection)
                {
                    vm.IsScopeSelection = true;
                    vm.IsScopeEntireView = false;
                }
                else
                {
                    vm.IsScopeSelection = false;
                    vm.IsScopeEntireView = true;
                }

                // 5. HIỂN THỊ CỬA SỔ WPF
                if (_inputView != null)
                {
                    _inputView.Close();
                    _inputView = null;
                }
                _inputView = new AttachWallView();
                _inputView.DataContext = vm;

                // Gán chủ sở hữu cửa sổ là Revit (để cửa sổ luôn nổi bên trên)
                new WindowInteropHelper(_inputView).Owner = commandData.Application.MainWindowHandle;
                _inputView.Show();
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }

            return Result.Succeeded;
        }

        // Hàm hỗ trợ lọc ID tường (xử lý cả trường hợp Group)
        private ICollection<ElementId> UnpackSelection(Document doc, ICollection<ElementId> ids)
        {
            HashSet<ElementId> wallIds = new HashSet<ElementId>();
            foreach (var id in ids)
            {
                Element e = doc.GetElement(id);
                if (e == null) continue;

                if (e is Wall)
                {
                    wallIds.Add(id);
                }
                else if (e is Group group)
                {
                    foreach (var mid in group.GetMemberIds())
                    {
                        if (doc.GetElement(mid) is Wall) wallIds.Add(mid);
                    }
                }
            }
            return wallIds;
        }
    }
}