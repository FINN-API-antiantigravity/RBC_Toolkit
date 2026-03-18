using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RBC.Core.Features.Auditor.Models;
using RBC.UI.ViewModels;

namespace RBC.Revit.Handlers
{
    public class FixHandler : IExternalEventHandler
    {
        private AuditorViewModel _viewModel;
        private List<BeamAuditResult> _errorsToFix;
        private const double FEET_TO_MM = 304.8;
        private double _cadUnitMultiplier = 1.0;

        public void Setup(AuditorViewModel vm, List<BeamAuditResult> errors, double cadUnitMultiplier)
        {
            _viewModel = vm;
            _errorsToFix = errors;
            _cadUnitMultiplier = cadUnitMultiplier;
        }

        public void Execute(UIApplication app)
        {
            Document doc = app.ActiveUIDocument.Document;
            int successCount = 0;
            int failCount = 0;
            List<string> logs = new List<string>();

            using (Transaction tx = new Transaction(doc, "RBC Auto-Fix"))
            {
                tx.Start();

                foreach (var item in _errorsToFix)
                {
                    // Chỉ sửa dầm bị báo Đỏ (Sai kích thước)
                    if (item.Status != "Red") continue;

                    if (!ElementId.TryParse(item.ElementId, out ElementId eid)) continue;
                    FamilyInstance beam = doc.GetElement(eid) as FamilyInstance;
                    if (beam == null) continue;

                    // 1. Lấy kích thước mục tiêu từ Text CAD (dùng BxH pattern, không bắt số rác)
                    List<int> targetDims = ExtractBeamDimensions(item.CadInfo);
                    if (targetDims.Count < 2) continue; // Không đọc được BxH từ CAD

                    // Quy đổi đơn vị CAD sang mm
                    int b_mm = (int)(targetDims[0] * _cadUnitMultiplier);
                    int h_mm = (int)(targetDims[1] * _cadUnitMultiplier);

                    // 2. Sửa dầm (luôn là BxH đơn)
                    bool isFixed = FixSimpleBeam(doc, beam, b_mm, h_mm);

                    if (isFixed)
                    {
                        item.Status = "Blue"; // Cập nhật màu trên bảng
                        item.RevitInfo = item.CadInfo + " (Đã sửa)";
                        successCount++;
                    }
                    else
                    {
                        failCount++;
                        logs.Add($"Dầm {item.ElementId}: Không tìm thấy/tạo được Type phù hợp.");
                    }
                }

                tx.Commit();
            }

            // Refresh lại màn hình để thấy dầm thay đổi kích thước
            app.ActiveUIDocument.RefreshActiveView();

            // Thông báo kết quả
            string msg = $"Đã sửa xong!\n✔ Thành công: {successCount}\n✖ Thất bại/Bỏ qua: {failCount}";
            if (failCount > 0) msg += "\n(Các dầm phức tạp chưa có Type sẵn cần bạn tạo Type thủ công).";

            MessageBox.Show(msg, "Kết quả Fix");
        }

        // --- LOGIC 1: SỬA DẦM ĐƠN GIẢN ---
        private bool FixSimpleBeam(Document doc, FamilyInstance beam, int b_mm, int h_mm)
        {
            Family family = beam.Symbol.Family;

            // A. Tìm Type có sẵn
            foreach (ElementId id in family.GetFamilySymbolIds())
            {
                FamilySymbol type = doc.GetElement(id) as FamilySymbol;
                if (IsSizeMatch(type, b_mm, h_mm))
                {
                    if (!type.IsActive) type.Activate();
                    beam.Symbol = type;
                    return true;
                }
            }

            // B. Nếu không có -> Duplicate Type mới
            try
            {
                string newName = $"{b_mm}x{h_mm}"; // Tên chuẩn
                // Kiểm tra trùng tên
                FamilySymbol newType = null;
                try
                {
                    newType = beam.Symbol.Duplicate(newName) as FamilySymbol;
                }
                catch
                {
                    // Nếu tên tồn tại mà thông số sai, ta thêm hậu tố
                    newName += "_RBC";
                    newType = beam.Symbol.Duplicate(newName) as FamilySymbol;
                }

                if (newType != null)
                {
                    // Set tham số b, h
                    bool setB = SetParam(newType, "b", b_mm) || SetParam(newType, "Width", b_mm) || SetParam(newType, "Rộng", b_mm);
                    bool setH = SetParam(newType, "h", h_mm) || SetParam(newType, "Height", h_mm) || SetParam(newType, "Cao", h_mm);

                    if (setB && setH)
                    {
                        beam.Symbol = newType;
                        return true;
                    }
                    else
                    {
                        // Nếu family không có tham số b/h chuẩn -> Xóa type rác
                        doc.Delete(newType.Id);
                    }
                }
            }
            catch { }

            return false;
        }


        // --- HELPERS ---
        private bool IsSizeMatch(FamilySymbol type, int b_target, int h_target)
        {
            double b = (GetParamValue(type, "b") ?? GetParamValue(type, "Width") ?? 0) * FEET_TO_MM;
            double h = (GetParamValue(type, "h") ?? GetParamValue(type, "Height") ?? 0) * FEET_TO_MM;
            return Math.Abs(b - b_target) < 1 && Math.Abs(h - h_target) < 1;
        }

        private double? GetParamValue(Element e, string name)
        {
            Parameter p = e.LookupParameter(name);
            return (p != null && p.StorageType == StorageType.Double) ? p.AsDouble() : (double?)null;
        }

        private bool SetParam(Element e, string name, double mmVal)
        {
            Parameter p = e.LookupParameter(name);
            if (p != null && !p.IsReadOnly)
            {
                p.Set(mmVal / FEET_TO_MM);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Trích xuất kích thước BxH từ text CAD (cùng logic với AuditorService).
        /// Ưu tiên format trong ngoặc: (BxH), fallback: BxH bất kỳ đâu.
        /// </summary>
        private List<int> ExtractBeamDimensions(string s)
        {
            var list = new List<int>();
            if (string.IsNullOrEmpty(s)) return list;

            // Pattern 1: Tìm trong ngoặc đơn (40X60) hoặc ( 40 x 60 )
            var parenthesesMatch = Regex.Match(s, @"\(\s*(\d+)\s*[xX×]\s*(\d+)\s*\)");
            if (parenthesesMatch.Success)
            {
                if (int.TryParse(parenthesesMatch.Groups[1].Value, out int b)) list.Add(b);
                if (int.TryParse(parenthesesMatch.Groups[2].Value, out int h)) list.Add(h);
                return list;
            }

            // Pattern 2: Fallback - Tìm BxH bất kỳ đâu trong text
            var simpleMatch = Regex.Match(s, @"(\d+)\s*[xX×]\s*(\d+)");
            if (simpleMatch.Success)
            {
                if (int.TryParse(simpleMatch.Groups[1].Value, out int b)) list.Add(b);
                if (int.TryParse(simpleMatch.Groups[2].Value, out int h)) list.Add(h);
            }

            return list;
        }


        public string GetName() => "RBC Fix Handler";
    }
}