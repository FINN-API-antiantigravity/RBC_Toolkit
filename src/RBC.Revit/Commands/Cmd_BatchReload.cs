using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RBC.Revit.Handlers;
using RBC.Revit.Services;
using RBC.UI.ViewModels;
using RBC.UI.Views;

namespace RBC.Revit.Commands
{
    /// <summary>
    /// Command khởi động tính năng Batch Reload.
    /// Hiển thị giao diện để người dùng chọn và reload các liên kết.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class Cmd_BatchReload : IExternalCommand
    {
        // External Event để gọi Revit API từ ViewModel
        private static ExternalEvent _externalEvent;
        private static BatchReloadHandler _handler;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                UIDocument uidoc = commandData.Application.ActiveUIDocument;
                Document doc = uidoc?.Document;

                if (doc == null)
                {
                    message = "Không có document đang mở.";
                    return Result.Failed;
                }

                // 1. Tạo Handler và External Event (một lần duy nhất)
                if (_handler == null)
                {
                    _handler = new BatchReloadHandler();
                    _externalEvent = ExternalEvent.Create(_handler);
                }

                // 2. Tạo ViewModel với action trigger event
                var viewModel = new BatchReloadViewModel(
                    reloadSelectedOnly =>
                    {
                        _handler.ReloadSelectedOnly = reloadSelectedOnly;
                        _externalEvent.Raise();
                    }
                );

                // 3. Gán ViewModel cho Handler
                _handler.ViewModel = viewModel;

                // 4. Callback khi reload xong
                _handler.OnReloadComplete = () =>
                {
                    viewModel.OnReloadFinished();
                };

                // 5. Thu thập links và load vào ViewModel
                var service = new LinkReloadService(doc);
                var links = service.CollectAllLinks();

                if (links.Count == 0)
                {
                    TaskDialog.Show("RBC Batch Reload", 
                        "Không tìm thấy liên kết nào trong dự án.\n\n" +
                        "Dự án này không có Revit Links hoặc CAD Links.");
                    return Result.Succeeded;
                }

                viewModel.LoadLinks(links);

                // 6. Thiết lập action refresh
                viewModel.SetRefreshAction(() =>
                {
                    var freshLinks = service.CollectAllLinks();
                    viewModel.LoadLinks(freshLinks);
                });

                // 7. Hiển thị View (modeless để ExternalEvent có thể thực thi)
                var view = new BatchReloadView { DataContext = viewModel };
                view.Show();

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = $"Lỗi: {ex.Message}";
                TaskDialog.Show("Lỗi RBC Batch Reload", ex.ToString());
                return Result.Failed;
            }
        }
    }
}
