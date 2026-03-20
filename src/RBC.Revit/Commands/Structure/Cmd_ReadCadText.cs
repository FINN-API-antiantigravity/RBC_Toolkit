using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using RBC.Core.Models;
using RBC.Revit.Services;

namespace RBC.Revit.Commands.Structure
{
    /// <summary>
    /// RBC_ReadCadText V1.1 — POC Command + Visual Verification.
    /// Đọc text từ CAD link KHÔNG cần Explode, sử dụng ACadSharp.
    /// SSV: file path → text count → sample data → VẼ DẤU X tại vị trí text.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class Cmd_ReadCadText : IExternalCommand
    {
        private const string VERSION = "1.1";
        private const double MM_TO_FEET = 1.0 / 304.8;
        // Kích thước dấu X (nửa cạnh) = 150mm ≈ 0.5 feet
        private const double MARKER_HALF_SIZE = 150 * MM_TO_FEET;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            try
            {
                // === BƯỚC 1: Pick CAD link ===
                TaskDialog.Show("RBC Read CAD Text v" + VERSION,
                    "Pick vào CAD link để đọc text.\n" +
                    "Tool sẽ đọc trực tiếp file DWG — KHÔNG cần Explode.\n\n" +
                    "Sau khi đọc xong, bạn có thể chọn VẼ DẤU X\n" +
                    "tại vị trí từng text để kiểm tra độ chính xác.");

                Reference pickedRef;
                try
                {
                    pickedRef = uidoc.Selection.PickObject(
                        ObjectType.Element,
                        new CadLinkFilter(doc),
                        "Chọn CAD link để đọc text");
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    return Result.Cancelled;
                }

                if (pickedRef == null) return Result.Cancelled;

                Element element = doc.GetElement(pickedRef.ElementId);
                if (!(element is ImportInstance cadLink))
                {
                    TaskDialog.Show("Lỗi", "Element được chọn không phải CAD link.");
                    return Result.Failed;
                }

                // === BƯỚC 2: Lấy file path ===
                string dwgPath = GetDwgFilePath(doc, cadLink);
                if (string.IsNullOrEmpty(dwgPath))
                {
                    TaskDialog.Show("Lỗi",
                        "Không tìm được đường dẫn file DWG.\n" +
                        "Có thể đây là Import (không phải Link) hoặc file trên BIM360.");
                    return Result.Failed;
                }

                if (!File.Exists(dwgPath))
                {
                    TaskDialog.Show("Lỗi",
                        $"File không tồn tại:\n{dwgPath}\n\n" +
                        "Kiểm tra lại đường dẫn hoặc kết nối network.");
                    return Result.Failed;
                }

                // === BƯỚC 3: Đọc text từ DWG ===
                var extractor = new CadTextExtractorService();
                List<CadTextInfo> allTexts;
                try
                {
                    allTexts = extractor.ExtractAllTexts(dwgPath);
                }
                catch (Exception ex)
                {
                    TaskDialog.Show("Lỗi đọc DWG",
                        $"ACadSharp không đọc được file:\n{dwgPath}\n\n" +
                        $"Lỗi: {ex.Message}");
                    return Result.Failed;
                }

                if (allTexts.Count == 0)
                {
                    TaskDialog.Show("Kết quả",
                        $"File: {Path.GetFileName(dwgPath)}\n\n" +
                        "Không tìm thấy text nào trong file CAD.");
                    return Result.Succeeded;
                }

                // === BƯỚC 4: Lấy Transform + Convert tọa độ ===
                Transform totalTransform = cadLink.GetTotalTransform();

                // Transform tất cả text positions sang Revit space
                var transformedTexts = TransformTextsToRevit(allTexts, totalTransform);

                // === BƯỚC 5: Hiển thị báo cáo ===
                var report = BuildReport(dwgPath, transformedTexts);

                // Hiển thị + hỏi vẽ marker
                TaskDialog td = new TaskDialog("RBC Read CAD Text v" + VERSION);
                td.MainInstruction = $"Đọc thành công {transformedTexts.Count} text từ {Path.GetFileName(dwgPath)}";
                td.MainContent = report;
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1,
                    "VẼ DẤU X tại vị trí text (kiểm tra độ chính xác)",
                    $"Vẽ {transformedTexts.Count} dấu X bằng Detail Lines trên view hiện tại.\n" +
                    "Dùng để đối chiếu vị trí text với CAD link.");
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2,
                    "Chỉ xem báo cáo, không vẽ",
                    "Đóng hộp thoại mà không tạo thêm gì.");
                td.CommonButtons = TaskDialogCommonButtons.Close;

                var result = td.Show();

                // === BƯỚC 6: Vẽ dấu X nếu user chọn ===
                if (result == TaskDialogResult.CommandLink1)
                {
                    int markerCount = DrawMarkersAtTextPositions(doc, transformedTexts, uidoc.ActiveView);

                    TaskDialog.Show("SSV Hoàn tất",
                        $"Đã vẽ {markerCount} dấu X trên view hiện tại.\n\n" +
                        "Cách kiểm tra:\n" +
                        "1. Zoom vào vùng có text trên CAD link\n" +
                        "2. Kiểm tra dấu X có trùng vị trí với text không\n" +
                        "3. Nếu lệch → cần debug Transform\n\n" +
                        "Dùng Ctrl+Z để xóa dấu X sau khi kiểm tra.");
                }

                // Ghi log
                try
                {
                    string logPath = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                        "RBC_ReadCadText_Log.txt");
                    File.WriteAllText(logPath, report);
                }
                catch { }

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show("Lỗi", $"ReadCadText error:\n{ex.Message}\n\n{ex.StackTrace}");
                return Result.Failed;
            }
        }

        #region Transform Logic — Blind Spot #2

        /// <summary>
        /// Transform tọa độ text từ CAD (mm) sang Revit (feet) dùng GetTotalTransform.
        /// </summary>
        private List<CadTextInfo> TransformTextsToRevit(List<CadTextInfo> cadTexts, Transform totalTransform)
        {
            var result = new List<CadTextInfo>();

            foreach (var t in cadTexts)
            {
                // 1. Convert CAD mm → feet
                double xFeet = t.Position[0] * MM_TO_FEET;
                double yFeet = t.Position[1] * MM_TO_FEET;
                double zFeet = t.Position[2] * MM_TO_FEET;

                XYZ cadPointFeet = new XYZ(xFeet, yFeet, zFeet);

                // 2. Apply Revit total transform (bao gồm True North, Shared Coords)
                XYZ revitPoint = totalTransform.OfPoint(cadPointFeet);

                // 3. Transform height
                double heightFeet = t.Height * MM_TO_FEET;

                // 4. Compute total rotation (CAD rotation + transform rotation)
                double cadRotation = t.Rotation;
                double transformRotation = Math.Atan2(
                    totalTransform.BasisX.Y,
                    totalTransform.BasisX.X);
                double totalRotation = cadRotation + transformRotation;

                result.Add(new CadTextInfo
                {
                    Content = t.Content,
                    LayerName = t.LayerName,
                    Position = new[] { revitPoint.X, revitPoint.Y, revitPoint.Z },
                    Rotation = totalRotation,
                    Height = heightFeet,
                    EntityType = t.EntityType,
                    FontName = t.FontName
                });
            }

            return result;
        }

        #endregion

        #region Visual Markers — SSV Verification

        /// <summary>
        /// Vẽ dấu X nhỏ (Detail Lines) tại vị trí mỗi text.
        /// </summary>
        private int DrawMarkersAtTextPositions(Document doc, List<CadTextInfo> texts, View view)
        {
            int count = 0;

            using (Transaction trans = new Transaction(doc, "RBC - Draw Text Position Markers"))
            {
                trans.Start();

                foreach (var t in texts)
                {
                    try
                    {
                        XYZ center = new XYZ(t.Position[0], t.Position[1], t.Position[2]);

                        // Vẽ dấu X: 2 đường chéo
                        XYZ p1 = center + new XYZ(-MARKER_HALF_SIZE, -MARKER_HALF_SIZE, 0);
                        XYZ p2 = center + new XYZ(MARKER_HALF_SIZE, MARKER_HALF_SIZE, 0);
                        XYZ p3 = center + new XYZ(-MARKER_HALF_SIZE, MARKER_HALF_SIZE, 0);
                        XYZ p4 = center + new XYZ(MARKER_HALF_SIZE, -MARKER_HALF_SIZE, 0);

                        Line line1 = Line.CreateBound(p1, p2);
                        Line line2 = Line.CreateBound(p3, p4);

                        doc.Create.NewDetailCurve(view, line1);
                        doc.Create.NewDetailCurve(view, line2);

                        count++;
                    }
                    catch
                    {
                        // Skip individual failures (e.g. zero-length line)
                    }
                }

                trans.Commit();
            }

            return count;
        }

        #endregion

        #region Reports

        private string BuildReport(string dwgPath, List<CadTextInfo> texts)
        {
            var report = new StringBuilder();
            report.AppendLine($"=== RBC READ CAD TEXT v{VERSION} ===");
            report.AppendLine();
            report.AppendLine($"File: {Path.GetFileName(dwgPath)}");
            report.AppendLine($"Path: {dwgPath}");
            report.AppendLine($"Tổng số text: {texts.Count}");
            report.AppendLine();

            // Entity type stats
            var byType = texts.GroupBy(t => t.EntityType).OrderBy(g => g.Key);
            report.AppendLine("Theo loại Entity:");
            foreach (var g in byType)
                report.AppendLine($"   {g.Key}: {g.Count()}");
            report.AppendLine();

            // Layer stats
            var byLayer = texts.GroupBy(t => t.LayerName).OrderByDescending(g => g.Count());
            report.AppendLine($"Theo Layer ({byLayer.Count()} layers):");
            foreach (var g in byLayer.Take(15))
                report.AppendLine($"   \"{g.Key}\": {g.Count()} text");
            if (byLayer.Count() > 15)
                report.AppendLine($"   ... và {byLayer.Count() - 15} layers khác");
            report.AppendLine();

            // === BẢNG CẤU KIỆN / SỐ LƯỢNG ===
            var byContent = texts
                .Where(t => !string.IsNullOrWhiteSpace(t.Content))
                .GroupBy(t => t.Content.Trim())
                .OrderByDescending(g => g.Count())
                .ToList();

            report.AppendLine($"Thống kê theo nội dung ({byContent.Count} loại):");
            report.AppendLine("   CẤU KIỆN                    SỐ LƯỢNG");
            report.AppendLine("   ──────────────────────────── ────────");
            foreach (var g in byContent.Take(30))
            {
                string name = g.Key.Length > 28 ? g.Key.Substring(0, 25) + "..." : g.Key;
                report.AppendLine($"   {name,-30} {g.Count(),5}");
            }
            if (byContent.Count > 30)
                report.AppendLine($"   ... và {byContent.Count - 30} loại khác");
            report.AppendLine();

            // Sample data — 20 dòng, hiển thị tọa độ ĐÃ TRANSFORM (mm)
            report.AppendLine("Mẫu dữ liệu (20 đầu, tọa độ Revit quy mm):");
            report.AppendLine("─────────────────────────────────");
            int sampleCount = Math.Min(20, texts.Count);
            for (int i = 0; i < sampleCount; i++)
            {
                var t = texts[i];

                // Hiển thị ở mm (thân thiện hơn)
                double xMm = t.Position[0] / MM_TO_FEET;
                double yMm = t.Position[1] / MM_TO_FEET;

                string contentPreview = t.Content?.Length > 30
                    ? t.Content.Substring(0, 30) + "..."
                    : t.Content ?? "(rỗng)";

                report.AppendLine(
                    $"  [{t.EntityType,-6}] \"{contentPreview}\"");
                report.AppendLine(
                    $"          Layer: {t.LayerName} | RevitPos(mm): ({xMm:F0}, {yMm:F0}) | Font: {t.FontName}");
            }

            // Encoding warnings
            var tcvn3 = texts.Where(t =>
                !string.IsNullOrEmpty(t.FontName) &&
                t.FontName.StartsWith(".Vn", StringComparison.OrdinalIgnoreCase));
            var vni = texts.Where(t =>
                !string.IsNullOrEmpty(t.FontName) &&
                t.FontName.StartsWith("VNI", StringComparison.OrdinalIgnoreCase));

            if (tcvn3.Any() || vni.Any())
            {
                report.AppendLine();
                report.AppendLine("CẢNH BÁO ENCODING:");
                if (tcvn3.Any())
                    report.AppendLine($"   {tcvn3.Count()} text dùng font TCVN3 (.Vn*) — cần chuyển mã!");
                if (vni.Any())
                    report.AppendLine($"   {vni.Count()} text dùng font VNI — cần chuyển mã!");
            }

            return report.ToString();
        }

        #endregion

        #region File Path Resolution

        private string GetDwgFilePath(Document doc, ImportInstance cadLink)
        {
            try
            {
                var extRef = ExternalFileUtils.GetExternalFileReference(doc, cadLink.Id);
                if (extRef != null && extRef.GetLinkedFileStatus() != LinkedFileStatus.NotFound)
                {
                    ModelPath modelPath = extRef.GetAbsolutePath();
                    if (modelPath != null)
                    {
                        string path = ModelPathUtils.ConvertModelPathToUserVisiblePath(modelPath);
                        if (!string.IsNullOrEmpty(path) && File.Exists(path))
                            return path;
                    }
                }
            }
            catch { }

            try
            {
                var typeId = cadLink.GetTypeId();
                if (typeId != ElementId.InvalidElementId)
                {
                    var cadType = doc.GetElement(typeId) as CADLinkType;
                    if (cadType != null)
                    {
                        var extRef = cadType.GetExternalFileReference();
                        if (extRef != null)
                        {
                            ModelPath modelPath = extRef.GetAbsolutePath();
                            if (modelPath != null)
                            {
                                string path = ModelPathUtils.ConvertModelPathToUserVisiblePath(modelPath);
                                if (!string.IsNullOrEmpty(path))
                                    return path;
                            }
                        }
                    }
                }
            }
            catch { }

            return null;
        }

        #endregion

        private class CadLinkFilter : ISelectionFilter
        {
            private readonly Document _doc;
            public CadLinkFilter(Document doc) { _doc = doc; }
            public bool AllowElement(Element elem) => elem is ImportInstance;
            public bool AllowReference(Reference reference, XYZ position)
                => _doc.GetElement(reference.ElementId) is ImportInstance;
        }
    }
}
