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

        // Locate Handler (Bidirectional UI)
        private static LocateHandler _locateHandler;
        private static ExternalEvent _locateEvent;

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

            // Khởi tạo Locate Handler
            if (_locateHandler == null) _locateHandler = new LocateHandler();
            if (_locateEvent == null) _locateEvent = ExternalEvent.Create(_locateHandler);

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
                    _auditHandler.CadUnitMultiplier = vm.GetCadUnitMultiplier();
                    _auditEvent.Raise();
                }
            };

            Action runFixAction = () =>
            {
                if (_viewInstance.DataContext is AuditorViewModel vm)
                {
                    var errors = vm.ErrorReport.Where(x => x.Status == "Red").ToList();
                    if (errors.Count == 0)
                    {
                        System.Windows.MessageBox.Show("Không có lỗi kích thước nào để sửa.", "Thông báo");
                        return;
                    }

                    _fixHandler.Setup(vm, errors, vm.GetCadUnitMultiplier());
                    _fixEvent.Raise();
                }
            };

            // Locate: Đọc selection trực tiếp (không cần ExternalEvent → instant)
            Action locateAction = () =>
            {
                try
                {
                    var selectedIds = uidoc.Selection.GetElementIds();
                    if (selectedIds.Count == 0)
                    {
                        System.Windows.MessageBox.Show("Vui lòng chọn 1 dầm trên View trước.", "RBC Auditor");
                        return;
                    }

                    string targetId = selectedIds.First().ToString();
                    var vm = _viewInstance.DataContext as AuditorViewModel;
                    if (vm == null) return;

                    var match = vm.ErrorReport.FirstOrDefault(x => x.ElementId == targetId);
                    if (match == null)
                    {
                        System.Windows.MessageBox.Show($"Dầm ID={targetId} không có trong bảng kết quả.\nHãy chạy Kiểm tra trước.", "RBC Auditor");
                        return;
                    }

                    // Trực tiếp "click" vào dòng trên DataGrid
                    var grid = _viewInstance.FindName("ReportGrid") as System.Windows.Controls.DataGrid;
                    if (grid != null)
                    {
                        grid.SelectedItem = match;
                        grid.ScrollIntoView(match);
                        grid.UpdateLayout();
                        grid.Focus();
                    }
                }
                catch { }
            };

            // 4. Init VM
            var viewModel = new AuditorViewModel(auditorService, zoomAction, runAuditAction, runFixAction, locateAction);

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