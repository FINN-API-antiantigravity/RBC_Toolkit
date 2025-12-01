using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Linq; // Nhớ using Linq
using RBC.Core.Models;

namespace RBC.Revit.Services
{
    public class ReportService
    {
        public static void ExportToCsv(List<WallAttachReport> reports, string jobName)
        {
            if (reports == null || reports.Count == 0) return;

            // --- LOGIC MỚI: CHỈ LẤY TƯỜNG LỖI HOẶC CẢNH BÁO ---
            // Bỏ qua AttachStatus.Success
            var failedReports = reports.Where(r => r.Status != AttachStatus.Success).ToList();

            if (failedReports.Count == 0) return; // Nếu thành công hết thì không xuất file

            string fileName = $"Report_{jobName}_{DateTime.Now:yyyyMMdd_HHmmss}.csv";
            string fullPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), fileName);

            var sb = new StringBuilder();
            sb.AppendLine("Wall ID,Family Type,Trạng Thái,Offset Cũ (mm),Offset Mới (mm),Chênh lệch (mm),Ghi Chú");

            foreach (var r in failedReports)
            {
                sb.AppendLine($"{r.WallId},\"{r.WallType}\",{r.Status},{r.OldOffset * 304.8:F1},{r.NewOffset * 304.8:F1},{(r.NewOffset - r.OldOffset) * 304.8:F1},\"{r.Note}\"");
            }

            try
            {
                File.WriteAllText(fullPath, sb.ToString(), Encoding.UTF8);
                Process.Start(fullPath);
            }
            catch { }
        }
    }
}