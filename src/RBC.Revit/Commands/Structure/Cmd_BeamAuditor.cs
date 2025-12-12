using System; // [FIX] Cần thiết cho Action<>
using System.Linq;
using System.Windows.Interop; // [FIX] Cần thiết cho WindowInteropHelper
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

// [FIX] Thêm các namespace này để nhận diện Class
using RBC.Revit.Handlers;
using RBC.Revit.Services;
using RBC.UI.ViewModels;
using RBC.UI.Views;

namespace RBC.Revit.Commands.Structure
{
    [Transaction(TransactionMode.Manual)]
    public class Cmd_BeamAuditor : IExternalCommand
    {
        // View nên để static để giữ trạng thái khi chạy lại lệnh
        public static AuditorView _viewInstance;

        // Handlers
        private static ZoomHandler _zoomHandler;
        private static ExternalEvent _zoomEvent;

        private static AuditHandler _auditHandler;
        private static ExternalEvent _auditEvent;

        // Fix Handler
        private static FixHandler _fixHandler;
        private static ExternalEvent _fixEvent;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;

            // Nếu View đang mở thì chỉ cần Activate nó lên
            if (_viewInstance != null && _viewInstance.IsLoaded)
            {
                _viewInstance.Activate();
                return Result.Succeeded;
            }

            // 1. Init Service
            var auditorService = new AuditorService(uidoc);

            // 2. Init Handlers
            if (_zoomHandler == null) _zoomHandler = new ZoomHandler();
            if (_zoomEvent == null) _zoomEvent = ExternalEvent.Create(_zoomHandler);

            if (_auditHandler == null) _auditHandler = new AuditHandler();
            if (_auditEvent == null) _auditEvent = ExternalEvent.Create(_auditHandler);

            // Khởi tạo Fix Handler
            if (_fixHandler == null) _fixHandler = new FixHandler();
            if (_fixEvent == null) _fixEvent = ExternalEvent.Create(_fixHandler);

            // 3. Define Actions
            Action<string> zoomAction = (id) =>
            {
                _zoomHandler.SetTarget(id);
                _zoomEvent.Raise();
            };

            Action runAuditAction = () =>
            {
                if (_viewInstance.DataContext is AuditorViewModel vm)
                {
                    if (vm.GetSelectedLines().Count == 0 && vm.GetSelectedTexts().Count == 0)
                    {
                        System.Windows.MessageBox.Show("Vui lòng chọn Layer Line hoặc Text để kiểm tra!", "Cảnh báo");
                        return;
                    }
                    _auditHandler.Setup(vm, auditorService);
                    _auditHandler.SelectedLines = vm.GetSelectedLines();
                    _auditHandler.SelectedTexts = vm.GetSelectedTexts();
                    _auditHandler.ToleranceFeet = vm.GetTolerance();
                    _auditEvent.Raise();
                }
            };

            Action runFixAction = () =>
            {
                if (_viewInstance.DataContext is AuditorViewModel vm)
                {
                    // Lấy danh sách lỗi màu Đỏ
                    var errors = vm.ErrorReport.Where(x => x.Status == "Red").ToList();
                    if (errors.Count == 0)
                    {
                        System.Windows.MessageBox.Show("Không có lỗi kích thước nào để sửa.", "Thông báo");
                        return;
                    }

                    _fixHandler.Setup(vm, errors);
                    _fixEvent.Raise();
                }
            };

            // 4. Init VM (Truyền đủ 4 tham số)
            var viewModel = new AuditorViewModel(auditorService, zoomAction, runAuditAction, runFixAction);

            // 5. Init View
            _viewInstance = new AuditorView(viewModel);

            // Helper giúp Window WPF luôn nằm trên Revit Main Window
            var helper = new WindowInteropHelper(_viewInstance);
            helper.Owner = commandData.Application.MainWindowHandle;

            _viewInstance.Show();

            return Result.Succeeded;
        }
    }
}