using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using Autodesk.Revit.UI;
using RBC.Core.Features.Auditor.Models;
using RBC.Core.Interfaces;
using RBC.UI.ViewModels;

namespace RBC.Revit.Handlers
{
    public class AuditHandler : IExternalEventHandler
    {
        private AuditorViewModel _viewModel;
        private IAuditorService _service;

        // Dữ liệu đầu vào (được truyền từ ViewModel sang)
        public List<string> SelectedLines { get; set; }
        public List<string> SelectedTexts { get; set; }
        public double ToleranceFeet { get; set; }

        // Hàm thiết lập tham số trước khi chạy
        public void Setup(AuditorViewModel vm, IAuditorService service)
        {
            _viewModel = vm;
            _service = service;
        }

        public void Execute(UIApplication app)
        {
            try
            {
                // 1. CHẠY LOGIC TÍNH TOÁN (An toàn trên luồng Revit)
                var results = _service.RunAudit(SelectedLines, SelectedTexts, ToleranceFeet);

                // 2. CẬP NHẬT GIAO DIỆN (UI)
                // Vì ObservableCollection phải được update, ta làm sạch và thêm lại
                // Lưu ý: Việc update UI từ luồng Revit là an toàn
                if (results != null && results.Count > 0)
                {
                    _viewModel.ErrorReport.Clear();
                    foreach (var item in results)
                    {
                        _viewModel.ErrorReport.Add(item);
                    }

                    // 3. TÔ MÀU
                    _service.ColorizeElements(results);

                    // 4. HIỂN THỊ BÁO CÁO
                    ShowSummary(results);
                }
                else
                {
                    MessageBox.Show("Đã chạy xong nhưng không tìm thấy kết quả nào.\nVui lòng kiểm tra lại Layer hoặc View.", "RBC Auditor");
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Lỗi khi chạy Audit: {ex.Message}", "Lỗi Fatal");
            }
        }

        private void ShowSummary(List<BeamAuditResult> results)
        {
            int total = results.Count;
            int pass = results.Count(x => x.Status == "Blue");
            int failSize = results.Count(x => x.Status == "Red");
            int posFail = results.Count(x => x.Status == "Yellow"); // Vàng là sai vị trí
            int noData = results.Count(x => x.Status == "Cyan");

            string msg = $"HOÀN THÀNH KIỂM TRA!\n" +
                         $"-----------------------------\n" +
                         $"Tổng số: {total}\n" +
                         $"- ✔ Đúng: {pass}\n" +
                         $"- ✖ Sai kích thước: {failSize}\n" +
                         $"- ⚠ Sai vị trí: {posFail}\n" +
                         $"- ? Thiếu dữ liệu: {noData}\n\n" +
                         $"Bạn có muốn xuất file Excel không?";

            if (MessageBox.Show(msg, "Kết quả RBC", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            {
                _viewModel.ExportReport(results);
            }
        }

        public string GetName() => "RBC Audit Logic Handler";
    }
}