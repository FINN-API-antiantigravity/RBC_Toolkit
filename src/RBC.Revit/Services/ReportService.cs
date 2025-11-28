using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Diagnostics;
using RBC.Core.Models; // Chứa WallAttachReport

namespace RBC.Revit.Services
{
    public class ReportService
    {
        public static void ExportToCsv(List<WallAttachReport> reports, string jobName)
        {
            if (reports == null || reports.Count == 0) return;

            // Tạo tên file theo ngày giờ: Report_AttachWall_20251128_1530.csv
            string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string fileName = $"Report_{jobName}_{timestamp}.csv";
            string folderPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments); // Lưu vào MyDocuments
            string fullPath = Path.Combine(folderPath, fileName);

            var sb = new StringBuilder();

            // Header (Tiêu đề cột - format tiếng Việt bảng mã UTF-8)
            sb.AppendLine("Wall ID,Family Type,Trạng Thái,Offset Cũ (mm),Offset Mới (mm),Chênh lệch (mm),Ghi Chú");

            foreach (var r in reports)
            {
                // Chỉ xuất những tường có thay đổi hoặc có lỗi/cảnh báo
                if (r.Status != AttachStatus.Success || r.HasChanged)
                {
                    string statusStr = GetStatusString(r.Status);
                    // Format CSV: "Dữ liệu","Dữ liệu",...
                    string line = $"{r.WallId},\"{r.WallType}\",{statusStr},{r.OldOffset * 304.8:F1},{r.NewOffset * 304.8:F1},{(r.NewOffset - r.OldOffset) * 304.8:F1},\"{r.Note}\"";
                    sb.AppendLine(line);
                }
            }

            try
            {
                // Ghi file với encoding UTF-8 có BOM để Excel đọc được tiếng Việt
                File.WriteAllText(fullPath, sb.ToString(), Encoding.UTF8);

                // Mở file ngay sau khi xuất xong
                Process.Start(fullPath);
            }
            catch (Exception ex)
            {
                // Không throw lỗi để tránh crash tool, chỉ debug
                Debug.WriteLine("Lỗi xuất file: " + ex.Message);
            }
        }

        private static string GetStatusString(AttachStatus status)
        {
            switch (status)
            {
                case AttachStatus.Success: return "Thành công";
                case AttachStatus.NoTargetFound: return "Không tìm thấy đích (Reset 0)";
                case AttachStatus.ComplexConflict: return "Xung đột (Đã chọn thấp nhất)";
                case AttachStatus.Error: return "Lỗi";
                default: return "";
            }
        }
    }
}