using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace RBC.Revit.Commands
{
    [Transaction(TransactionMode.Manual)]
    public class Cmd_DebugBeamLogic : IExternalCommand
    {
        // --- COPY CẤU HÌNH TỪ SERVICE ĐỂ MÔ PHỎNG CHÍNH XÁC ---
        private const double FEET_TO_MM = 304.8;
        private const double PARALLEL_TOLERANCE = 0.98; // ~11 độ
        private const double SEARCH_OFFSET_EDGE_MM = 1200.0;
        private const double SEARCH_EXTEND_END_MM = 500.0;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            try
            {
                // 1. CHỌN DẦM BỊ LỖI
                Reference rBeam = uidoc.Selection.PickObject(ObjectType.Element, "CHỌN DẦM BỊ LỖI (Để phân tích)");
                FamilyInstance beam = doc.GetElement(rBeam) as FamilyInstance;
                if (beam == null || beam.Category.Name != "Structural Framing") return Result.Failed;

                // 2. CHỌN 1 TEXT ĐÚNG (MÀ TOOL KHÔNG NHẬN) - ĐỂ SO SÁNH
                Reference rText = null;
                try
                {
                    rText = uidoc.Selection.PickObject(ObjectType.Element, "CHỌN TEXT ĐÚNG GẦN ĐÓ (Để xem tại sao nó bị loại - Nhấn Esc để bỏ qua)");
                }
                catch { }

                // 3. CHUẨN BỊ DỮ LIỆU
                StringBuilder logs = new StringBuilder();
                logs.AppendLine($"=== DEBUG REPORT: ID {beam.Id} ===");

                // Lấy thông tin hình học Dầm
                XYZ p1, p2, beamDir;
                double b_mm;
                GetBeamGeometry(beam, out p1, out p2, out beamDir, out b_mm);

                logs.AppendLine($"Beam Name: {beam.Name}");
                logs.AppendLine($"Width (b): {b_mm:F1} mm");
                logs.AppendLine($"Half Width: {b_mm / 2:F1} mm");
                logs.AppendLine($"Length: {p1.DistanceTo(p2) * FEET_TO_MM:F0} mm");
                logs.AppendLine($"Direction: {beamDir}");

                // Vẽ Visual Debug (Đường tim dầm)
                DrawDebugLine(doc, p1, p2, new Color(0, 0, 255)); // Blue

                // =========================================================
                // PHẦN 1: PHÂN TÍCH TEXT (TẠI SAO NHẬN SAI / KHÔNG NHẬN)
                // =========================================================
                logs.AppendLine("\n-------------------------------------------");
                logs.AppendLine("PART 1: TEXT ANALYSIS (Phân tích Text)");
                logs.AppendLine("-------------------------------------------");

                // Lấy tất cả Text trong View
                var allTexts = new FilteredElementCollector(doc, doc.ActiveView.Id)
                    .OfClass(typeof(TextNote))
                    .Cast<TextNote>()
                    .ToList();

                logs.AppendLine($"Total Text in View: {allTexts.Count}");

                double minD = double.MaxValue;
                TextNote bestText = null;

                foreach (var tn in allTexts)
                {
                    // Nếu người dùng chọn Text cụ thể để debug, ta sẽ log chi tiết hơn cho Text đó
                    bool isTargetDebug = (rText != null && tn.Id == rText.ElementId);

                    XYZ textLoc = tn.Coord;
                    XYZ textDir = tn.BaseDirection;

                    // 1. Check Góc (Parallel)
                    double dot = Math.Abs(beamDir.DotProduct(textDir));
                    if (dot < 0.70) // Góc quá lớn
                    {
                        if (isTargetDebug) logs.AppendLine($"[TARGET TEXT FAIL] Góc lệch quá lớn: Dot={dot:F2} (Yêu cầu > 0.7)");
                        continue;
                    }

                    // 2. Check Vùng Chiếu (Projection)
                    XYZ vecStartToText = textLoc - p1;
                    double t = vecStartToText.DotProduct(beamDir);
                    // Quy đổi limit ra feet
                    double limitLong = SEARCH_EXTEND_END_MM / FEET_TO_MM;

                    if (t < -limitLong || t > p1.DistanceTo(p2) + limitLong)
                    {
                        if (isTargetDebug) logs.AppendLine($"[TARGET TEXT FAIL] Nằm ngoài vùng dọc trục (Longitudinal): t={t * FEET_TO_MM:F0} mm");
                        continue;
                    }

                    // 3. Check Khoảng Cách Ngang (Lateral Distance)
                    // Công thức tính khoảng cách từ điểm đến đường thẳng
                    double latDist = Math.Abs(vecStartToText.X * beamDir.Y - vecStartToText.Y * beamDir.X);
                    double limitLat = (SEARCH_OFFSET_EDGE_MM + b_mm / 2) / FEET_TO_MM;

                    if (latDist > limitLat)
                    {
                        if (isTargetDebug) logs.AppendLine($"[TARGET TEXT FAIL] Nằm quá xa mép dầm: Dist={latDist * FEET_TO_MM:F0} mm (Max cho phép: {limitLat * FEET_TO_MM:F0})");
                        continue;
                    }

                    // 4. Nếu vượt qua mọi bài test -> Là ứng viên
                    double distToCenter = CalculateDistanceToLineSegment(textLoc, p1, p2);

                    string prefix = "  [Candidate]";
                    if (isTargetDebug) prefix = "  [TARGET CANDIDATE]";

                    logs.AppendLine($"{prefix} ID:{tn.Id} | Content: '{tn.Text}' | DistToCenter: {distToCenter * FEET_TO_MM:F0} mm");

                    if (distToCenter < minD)
                    {
                        minD = distToCenter;
                        bestText = tn;
                    }
                }

                if (bestText != null)
                {
                    logs.AppendLine($"\n=> WINNER TEXT: '{bestText.Text}' (ID: {bestText.Id})");
                    DrawDebugLine(doc, (p1 + p2) / 2, bestText.Coord, new Color(0, 255, 0)); // Green line to winner
                }
                else
                {
                    logs.AppendLine("\n=> NO TEXT FOUND (Không tìm thấy Text nào thỏa mãn)");
                }


                // =========================================================
                // PHẦN 2: PHÂN TÍCH VỊ TRÍ (TẠI SAO BÁO VÀNG)
                // =========================================================
                logs.AppendLine("\n-------------------------------------------");
                logs.AppendLine("PART 2: POSITION ANALYSIS (Phân tích Vị trí)");
                logs.AppendLine("-------------------------------------------");

                // Lấy tất cả Line trong View
                var allLines = new FilteredElementCollector(doc, doc.ActiveView.Id)
                    .OfClass(typeof(CurveElement))
                    .WhereElementIsNotElementType()
                    .Cast<CurveElement>()
                    .Where(c => c.GeometryCurve is Line)
                    .ToList();

                int matchEdgesCount = 0;
                int zoneCount = 0;
                double toleranceFeet = 5.0 / 304.8; // Giả sử dung sai mặc định 5mm

                logs.AppendLine($"Tolerance Setting: 5 mm");

                foreach (var ce in allLines)
                {
                    Line l = ce.GeometryCurve as Line;
                    XYZ lDir = (l.GetEndPoint(1) - l.GetEndPoint(0)).Normalize();

                    // 1. Check Song song
                    if (Math.Abs(beamDir.DotProduct(lDir)) < PARALLEL_TOLERANCE) continue;

                    // 2. Check Vùng
                    XYZ midLine = l.Evaluate(0.5, true);
                    double distToCenter = CalculateDistanceToLineSegment(midLine, p1, p2);
                    double halfWidth = (b_mm / 2.0) / FEET_TO_MM;

                    // Chỉ xét Line nằm gần dầm (trong vòng HalfWidth + 100mm)
                    if (distToCenter < halfWidth + (100.0 / FEET_TO_MM))
                    {
                        zoneCount++;

                        // Tính Delta (Độ lệch so với mép dầm lý tưởng)
                        double delta = Math.Abs(distToCenter - halfWidth);
                        double deltaMM = delta * FEET_TO_MM;

                        string status = "FAIL";
                        if (distToCenter < toleranceFeet)
                        {
                            status = "CENTER-LINE (Trùng tim)";
                        }
                        else if (delta <= toleranceFeet)
                        {
                            status = "MATCH EDGE (Khớp mép)";
                            matchEdgesCount++;
                        }
                        else
                        {
                            status = $"OFFSET (Lệch {deltaMM:F1} mm)";
                        }

                        logs.AppendLine($"Line ID:{ce.Id} | Layer: {ce.LineStyle.Name} | DistToCenter: {(distToCenter * FEET_TO_MM):F1} mm | Delta: {deltaMM:F1} mm -> {status}");

                        // Vẽ line đỏ tới các đường này để dễ nhìn
                        DrawDebugLine(doc, (p1 + p2) / 2, midLine, new Color(255, 0, 0));
                    }
                }

                logs.AppendLine($"\nSUMMARY POSITION:");
                logs.AppendLine($"- Lines in Zone: {zoneCount}");
                logs.AppendLine($"- Matched Edges: {matchEdgesCount} (Yêu cầu >= 2 để Xanh)");

                if (matchEdgesCount >= 2) logs.AppendLine("=> RESULT: BLUE (Đúng vị trí)");
                else if (zoneCount > 0) logs.AppendLine("=> RESULT: YELLOW (Sai vị trí / Lệch mép)");
                else logs.AppendLine("=> RESULT: CYAN (Thiếu nét CAD)");

                // Show Log
                TaskDialog dlg = new TaskDialog("RBC Debugger");
                dlg.MainInstruction = "Kết quả phân tích Dầm";
                dlg.MainContent = logs.ToString();
                dlg.Show();

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }

        // --- HELPERS ---
        private void GetBeamGeometry(FamilyInstance beam, out XYZ p1, out XYZ p2, out XYZ dir, out double b_mm)
        {
            var lc = beam.Location as LocationCurve;
            Line l = lc.Curve as Line;
            p1 = new XYZ(l.GetEndPoint(0).X, l.GetEndPoint(0).Y, 0);
            p2 = new XYZ(l.GetEndPoint(1).X, l.GetEndPoint(1).Y, 0);
            dir = (p2 - p1).Normalize();

            // Lấy Width
            Parameter p = beam.LookupParameter("b") ?? beam.LookupParameter("Width") ?? beam.Symbol.LookupParameter("b") ?? beam.Symbol.LookupParameter("Width");
            b_mm = (p != null) ? p.AsDouble() * 304.8 : 200;
        }

        private double CalculateDistanceToLineSegment(XYZ pt, XYZ p1, XYZ p2)
        {
            // Project point onto line infinite
            XYZ v = p2 - p1;
            XYZ w = pt - p1;
            double c1 = w.DotProduct(v);
            double c2 = v.DotProduct(v);
            double b = c1 / c2;

            // Clamp to segment
            if (b < 0) b = 0;
            if (b > 1) b = 1;

            XYZ projectedPt = p1 + b * v;
            return pt.DistanceTo(projectedPt);
        }

        private void DrawDebugLine(Document doc, XYZ p1, XYZ p2, Color color)
        {
            using (Transaction t = new Transaction(doc, "Debug Line"))
            {
                t.Start();
                try
                {
                    Plane plane = Plane.CreateByNormalAndOrigin(XYZ.BasisZ, p1);
                    SketchPlane sk = SketchPlane.Create(doc, plane);
                    Line l = Line.CreateBound(p1, p2);
                    ModelCurve mc = doc.Create.NewModelCurve(l, sk);

                    OverrideGraphicSettings ogs = new OverrideGraphicSettings();
                    ogs.SetProjectionLineColor(color);
                    ogs.SetProjectionLineWeight(4);
                    doc.ActiveView.SetElementOverrides(mc.Id, ogs);
                }
                catch { }
                t.Commit();
            }
        }
    }
}