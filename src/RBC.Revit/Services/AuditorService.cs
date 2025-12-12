using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RBC.Core.Interfaces;
using RBC.Core.Features.Auditor.Models;

namespace RBC.Revit.Services
{
    public class AuditorService : IAuditorService
    {
        private readonly Document _doc;
        private readonly UIDocument _uidoc;

        // --- CẤU HÌNH KỸ THUẬT (MM) ---
        private const double FEET_TO_MM = 304.8;
        // Dung sai Vector (0.98 ~ 11 độ, 0.70 ~ 45 độ)
        private const double PARALLEL_CAD_LINE_TOLERANCE = 0.98;
        private const double PARALLEL_TEXT_TOLERANCE = 0.70;

        // Vùng tìm kiếm Text
        private const double SEARCH_OFFSET_EDGE_MM = 1200.0; // Từ mép dầm ra
        private const double SEARCH_EXTEND_END_MM = 500.0;   // Dọc trục

        // Cấu hình Nhóm dầm
        private const double GROUP_GAP_TOLERANCE_MM = 500.0;
        private const double GROUP_ALIGN_TOLERANCE_MM = 50.0;

        public AuditorService(UIDocument uidoc)
        {
            _uidoc = uidoc;
            _doc = uidoc.Document;
        }

        // --- 1. BỘ LỌC ĐẦU VÀO THÔNG MINH (QUÉT THỰC TẾ & LỌC RÁC) ---
        public List<string> GetExplodedLineStyles()
        {
            var styles = new HashSet<string>();
            try
            {
                // Chỉ lấy các Line đang HIỆN HỮU trong View hiện tại (DetailLine hoặc ModelLine)
                var curveElements = new FilteredElementCollector(_doc, _uidoc.ActiveView.Id)
                    .OfClass(typeof(CurveElement))
                    .WhereElementIsNotElementType();

                foreach (CurveElement c in curveElements)
                {
                    GraphicsStyle gs = c.LineStyle as GraphicsStyle;
                    if (gs != null)
                    {
                        string name = gs.Name;
                        // LỌC RÁC: Bỏ qua các nét hệ thống bắt đầu bằng "<" (vd: <Thin Lines>, <Centerline>)
                        if (!name.StartsWith("<"))
                        {
                            styles.Add(name);
                        }
                    }
                }
            }
            catch { }
            return styles.OrderBy(x => x).ToList();
        }

        public List<string> GetVisibleTextTypes()
        {
            var types = new HashSet<string>();
            try
            {
                // Chỉ lấy các Text đang HIỆN HỮU trong View
                var textNotes = new FilteredElementCollector(_doc, _uidoc.ActiveView.Id)
                    .OfClass(typeof(TextNote))
                    .WhereElementIsNotElementType()
                    .Cast<TextNote>();

                foreach (var tn in textNotes)
                {
                    TextNoteType tnt = _doc.GetElement(tn.GetTypeId()) as TextNoteType;
                    if (tnt != null)
                    {
                        types.Add(tnt.Name);
                    }
                }
            }
            catch { }
            return types.OrderBy(x => x).ToList();
        }

        // --- 2. LOGIC CHÍNH: RUN AUDIT (3 BƯỚC) ---
        public List<BeamAuditResult> RunAudit(List<string> selectedLines, List<string> selectedTexts, double toleranceFeet)
        {
            var reportList = new List<BeamAuditResult>();
            View activeView = _uidoc.ActiveView;

            // A. LẤY DỮ LIỆU
            var rawBeams = new FilteredElementCollector(_doc, activeView.Id)
                .OfCategory(BuiltInCategory.OST_StructuralFraming)
                .WhereElementIsNotElementType()
                .Cast<FamilyInstance>()
                .Select(b => new BeamDataInternal(b))
                .Where(b => b.IsValid)
                .ToList();

            if (rawBeams.Count == 0) return reportList;

            var cadTexts = ScanCadTexts(activeView, selectedTexts);
            var cadLines = ScanCadLines(activeView, selectedLines);

            // B. BƯỚC 1: GOM NHÓM DẦM (GROUPING)
            List<List<BeamDataInternal>> beamGroups = GroupBeams(rawBeams);

            // C. BƯỚC 2 & 3: XỬ LÝ TỪNG NHÓM
            foreach (var group in beamGroups)
            {
                // Dầm đại diện để lấy thông tin Type/Tên
                var representative = group.First();
                List<int> revitNums = ExtractNumbers(representative.Beam.Name);

                // [UPDATE FIX 1] Lấy nguyên tên Type để hiển thị đầy đủ (xử lý dầm giật cấp)
                string revitSizeDisplay = representative.Beam.Name;

                // --- LOGIC TÌM TEXT THÔNG MINH (SMART TEXT ASSIGNMENT) ---
                // Lấy tất cả Text nằm trong vùng của nhóm
                List<CadTextData> groupPotentialTexts = GetTextsInGroupZone(group, cadTexts, revitNums.FirstOrDefault());

                // --- LOGIC CHECK VỊ TRÍ (FILTER 2 - DOUBLE EDGE) ---
                // Kiểm tra Line CAD cho cả nhóm (0: Không Line, 1: Lệch, 2: Khớp)
                int positionStatus = CheckGroupPositionStatus(group, cadLines, toleranceFeet);
                bool hasLines = (positionStatus > 0);
                bool isPosMatch = (positionStatus == 2);

                // --- KẾT LUẬN CHO TỪNG DẦM CON ---
                foreach (var beam in group)
                {
                    // Tìm Text gần nhất cho RIÊNG dầm này (Xử lý trường hợp nhóm có nhiều text khác nhau)
                    CadTextData bestText = FindNearestText(beam, groupPotentialTexts);

                    bool hasText = (bestText != null);
                    bool isSizeMatch = false;
                    string cadInfoDisplay = "No Text";

                    if (hasText)
                    {
                        cadInfoDisplay = bestText.RawValue;
                        // So sánh kích thước (Full dãy số)
                        isSizeMatch = CompareBeamSize(revitNums, bestText.RawValue);
                    }

                    // --- TỔNG HỢP TRẠNG THÁI (MA TRẬN QUYẾT ĐỊNH) ---
                    string finalStatus = "Error";
                    string note = "";

                    if (hasText)
                    {
                        if (isSizeMatch)
                        {
                            // Size OK -> Check Pos
                            if (isPosMatch) finalStatus = "Blue";       // Case A: Size OK + Pos OK
                            else if (hasLines) finalStatus = "Yellow";  // Size OK + Pos Fail -> Sai vị trí
                            else finalStatus = "Cyan";                  // Size OK + No Lines -> Thiếu nét CAD
                        }
                        else
                        {
                            finalStatus = "Red"; // Case B: Sai kích thước (Ưu tiên báo lỗi này)
                        }
                    }
                    else // Không có Text
                    {
                        if (isPosMatch)
                        {
                            finalStatus = "Cyan"; // Case C: Vị trí OK nhưng thiếu Text
                            note = "(Thiếu Text Note)";
                        }
                        else if (hasLines)
                        {
                            finalStatus = "Yellow"; // Case D: Có Line nhưng lệch + Thiếu Text -> Báo Sai Vị Trí
                            note = "(Lệch & Thiếu Text)";
                        }
                        else
                        {
                            finalStatus = "Cyan"; // Case E: Không Text + Không Line -> Dư Dầm
                            note = "(Dư dầm / Rác)";
                            cadInfoDisplay = "No Geometry";
                        }
                    }

                    reportList.Add(new BeamAuditResult
                    {
                        ElementId = beam.Beam.Id.ToString(),
                        Status = finalStatus,
                        CadInfo = cadInfoDisplay + " " + note,
                        RevitInfo = revitSizeDisplay
                    });
                }
            }

            return reportList;
        }

        // --- 3. TÔ MÀU TOÀN DIỆN (PROJECTION + CUT) ---
        public void ColorizeElements(List<BeamAuditResult> results)
        {
            if (results == null || results.Count == 0) return;

            // Bảng màu
            Color cRed = new Color(255, 0, 0);
            Color cBlue = new Color(0, 0, 255);
            Color cCyan = new Color(0, 255, 255);
            Color cYellow = new Color(255, 255, 0);
            Color cGray = new Color(128, 128, 128);

            // Tìm mẫu tô Solid
            FillPatternElement solidFill = new FilteredElementCollector(_doc)
                .OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>()
                .FirstOrDefault(p => p.GetFillPattern().IsSolidFill);

            using (Transaction t = new Transaction(_doc, "RBC Colorize"))
            {
                t.Start();
                View view = _uidoc.ActiveView;
                foreach (var item in results)
                {
                    if (!ElementId.TryParse(item.ElementId, out ElementId eid)) continue;

                    OverrideGraphicSettings ogs = new OverrideGraphicSettings();
                    Color applyColor = cGray;

                    switch (item.Status)
                    {
                        case "Red": applyColor = cRed; break;
                        case "Blue": applyColor = cBlue; break;
                        case "Cyan": applyColor = cCyan; break;
                        case "Yellow": applyColor = cYellow; break;
                        default: applyColor = cGray; break;
                    }

                    view.SetElementOverrides(eid, new OverrideGraphicSettings()); // Reset

                    // A. CẤU HÌNH NÉT THẤY (PROJECTION)
                    ogs.SetProjectionLineColor(applyColor);
                    ogs.SetProjectionLineWeight(6);
                    if (solidFill != null)
                    {
                        ogs.SetSurfaceForegroundPatternId(solidFill.Id);
                        ogs.SetSurfaceForegroundPatternColor(applyColor);
                    }

                    // B. CẤU HÌNH NÉT CẮT (CUT)
                    ogs.SetCutLineColor(applyColor);
                    ogs.SetCutLineWeight(6);
                    if (solidFill != null)
                    {
                        ogs.SetCutForegroundPatternId(solidFill.Id);
                        ogs.SetCutForegroundPatternColor(applyColor);
                    }

                    try { view.SetElementOverrides(eid, ogs); } catch { }
                }
                t.Commit();
            }
            _uidoc.RefreshActiveView();
        }

        // =========================================================================
        // LOGIC NHÓM DẦM (GROUPING)
        // =========================================================================
        private List<List<BeamDataInternal>> GroupBeams(List<BeamDataInternal> allBeams)
        {
            var groups = new List<List<BeamDataInternal>>();
            var processedIds = new HashSet<ElementId>();
            var byNameGroups = allBeams.GroupBy(b => b.Beam.Name);

            foreach (var nameGroup in byNameGroups)
            {
                var candidates = nameGroup.ToList();
                while (candidates.Count > 0)
                {
                    var seed = candidates[0];
                    candidates.RemoveAt(0);
                    if (processedIds.Contains(seed.Beam.Id)) continue;

                    var currentGroup = new List<BeamDataInternal> { seed };
                    processedIds.Add(seed.Beam.Id);

                    bool found = true;
                    while (found)
                    {
                        found = false;
                        for (int i = candidates.Count - 1; i >= 0; i--)
                        {
                            var target = candidates[i];
                            if (processedIds.Contains(target.Beam.Id)) continue;

                            if (IsConnected(target, currentGroup))
                            {
                                currentGroup.Add(target);
                                processedIds.Add(target.Beam.Id);
                                candidates.RemoveAt(i);
                                found = true;
                            }
                        }
                    }
                    groups.Add(currentGroup);
                }
            }
            return groups;
        }

        private bool IsConnected(BeamDataInternal candidate, List<BeamDataInternal> group)
        {
            foreach (var member in group)
            {
                if (Math.Abs(candidate.Direction.DotProduct(member.Direction)) < 0.99) continue; // Song song

                double distToLine = member.FlatLine.Distance(candidate.FlatLine.GetEndPoint(0));
                if (distToLine > (GROUP_ALIGN_TOLERANCE_MM / FEET_TO_MM)) continue; // Thẳng hàng

                double gap = GetGap(candidate.FlatLine, member.FlatLine);
                if (gap < (GROUP_GAP_TOLERANCE_MM / FEET_TO_MM)) return true; // Nối tiếp
            }
            return false;
        }

        private double GetGap(Line l1, Line l2)
        {
            XYZ[] p1 = { l1.GetEndPoint(0), l1.GetEndPoint(1) };
            XYZ[] p2 = { l2.GetEndPoint(0), l2.GetEndPoint(1) };
            double min = double.MaxValue;
            foreach (var a in p1) foreach (var b in p2) min = Math.Min(min, a.DistanceTo(b));
            return min;
        }

        // =========================================================================
        // LOGIC CHECK VỊ TRÍ (UPDATE FIX 2: SỬA LỖI LINE DÀI)
        // =========================================================================
        private int CheckGroupPositionStatus(List<BeamDataInternal> group, List<CadLineItem> cadLines, double toleranceFeet)
        {
            foreach (var beam in group)
            {
                if (beam.BValue_mm <= 0) continue;

                double halfWidth = (beam.BValue_mm / 2.0) / FEET_TO_MM;
                int matchEdgesCount = 0;
                int foundLinesInZone = 0;

                // Lấy tâm dầm để dùng làm điểm tham chiếu
                XYZ beamMid = beam.FlatLine.Evaluate(0.5, true);

                foreach (var line in cadLines)
                {
                    // 1. Check Song song (Giữ nguyên)
                    if (Math.Abs(beam.Direction.DotProduct(line.Direction)) < PARALLEL_CAD_LINE_TOLERANCE) continue;

                    // [FIX LOGIC QUAN TRỌNG]
                    // Thay vì lấy trung điểm CAD, ta lấy tâm Dầm đo khoảng cách tới đoạn thẳng CAD.
                    // Nếu Line CAD dài bao trùm dầm, Distance sẽ trả về khoảng cách vuông góc chính xác.
                    double distToCenter = line.FlatLine.Distance(beamMid);

                    // Chỉ xét các Line nằm trong phạm vi ảnh hưởng (HalfWidth + Tolerance + 0.5ft dư)
                    if (distToCenter <= halfWidth + toleranceFeet + 0.5)
                    {
                        foundLinesInZone++;

                        // Logic xác định khớp hay lệch
                        if (distToCenter < toleranceFeet)
                        {
                            /* Trùng tim -> Coi như Fail vì dầm biên cần 2 nét mép */
                        }
                        else if (Math.Abs(distToCenter - halfWidth) < toleranceFeet)
                        {
                            matchEdgesCount++;
                        }
                    }
                }

                // Logic kết luận
                if (matchEdgesCount >= 2)
                {
                    /* OK - Đủ 2 mép */
                }
                else if (foundLinesInZone > 0)
                {
                    return 1; // Yellow (Lệch)
                }
                else
                {
                    return 0; // Cyan (Không tìm thấy line trong vùng)
                }
            }
            return 2; // Blue
        }

        // --- HELPERS (TEXT & PARAMS) ---
        private List<CadTextData> GetTextsInGroupZone(List<BeamDataInternal> group, List<CadTextData> allTexts, int b_Revit_mm)
        {
            var potentialTexts = new List<CadTextData>();
            double halfWidthFeet = (b_Revit_mm / 2.0) / FEET_TO_MM;
            double limitLatFeet = (SEARCH_OFFSET_EDGE_MM / FEET_TO_MM) + halfWidthFeet;
            double limitLongFeet = SEARCH_EXTEND_END_MM / FEET_TO_MM;

            foreach (var txt in allTexts)
            {
                foreach (var beam in group)
                {
                    if (Math.Abs(beam.Direction.DotProduct(txt.Orientation)) < PARALLEL_TEXT_TOLERANCE) continue;

                    XYZ vecStartToText = txt.Location - beam.FlatLine.GetEndPoint(0);
                    double t = vecStartToText.DotProduct(beam.Direction);

                    if (t < -limitLongFeet || t > beam.FlatLine.Length + limitLongFeet) continue;

                    double latDist = Math.Abs(vecStartToText.X * beam.Direction.Y - vecStartToText.Y * beam.Direction.X);
                    if (latDist <= limitLatFeet)
                    {
                        potentialTexts.Add(txt);
                        break;
                    }
                }
            }
            return potentialTexts;
        }

        private CadTextData FindNearestText(BeamDataInternal beam, List<CadTextData> candidates)
        {
            if (candidates == null || candidates.Count == 0) return null;
            CadTextData best = null;
            double minD = double.MaxValue;
            XYZ beamCenter = (beam.FlatLine.GetEndPoint(0) + beam.FlatLine.GetEndPoint(1)) / 2.0;

            foreach (var txt in candidates)
            {
                double d = beamCenter.DistanceTo(txt.Location);
                if (d < minD) { minD = d; best = txt; }
            }
            return best;
        }

        private List<int> ExtractNumbers(string s)
        {
            var list = new List<int>();
            if (string.IsNullOrEmpty(s)) return list;
            foreach (Match m in Regex.Matches(s, @"\d+"))
                if (int.TryParse(m.Value, out int v)) list.Add(v);
            return list;
        }

        private bool CompareBeamSize(List<int> revit, string cadText)
        {
            var cadNums = ExtractNumbers(cadText);
            if (revit.Count == 0 || cadNums.Count == 0) return false;
            if (revit.Count != cadNums.Count) return false;
            for (int i = 0; i < revit.Count; i++) if (revit[i] != cadNums[i]) return false;
            return true;
        }

        // --- SCANNING HELPERS ---
        private List<CadTextData> ScanCadTexts(View v, List<string> layers)
        {
            var res = new List<CadTextData>();
            var s = new HashSet<string>(layers);
            foreach (TextNote t in new FilteredElementCollector(_doc, v.Id).OfClass(typeof(TextNote)).Cast<TextNote>())
            {
                if (!s.Contains(t.TextNoteType.Name)) continue;
                res.Add(new CadTextData { RawValue = t.Text, Location = new XYZ(t.Coord.X, t.Coord.Y, 0), Orientation = new XYZ(t.BaseDirection.X, t.BaseDirection.Y, 0).Normalize() });
            }
            return res;
        }

        private List<CadLineItem> ScanCadLines(View v, List<string> layers)
        {
            var res = new List<CadLineItem>();
            var s = new HashSet<string>(layers);
            foreach (CurveElement c in new FilteredElementCollector(_doc, v.Id).OfClass(typeof(CurveElement)).Cast<CurveElement>())
            {
                GraphicsStyle g = c.LineStyle as GraphicsStyle;
                if (g != null && s.Contains(g.Name))
                {
                    if (c.GeometryCurve is Line l)
                    {
                        XYZ p1 = new XYZ(l.GetEndPoint(0).X, l.GetEndPoint(0).Y, 0);
                        XYZ p2 = new XYZ(l.GetEndPoint(1).X, l.GetEndPoint(1).Y, 0);
                        if (p1.IsAlmostEqualTo(p2)) continue;
                        res.Add(new CadLineItem { FlatLine = Line.CreateBound(p1, p2), Direction = (p2 - p1).Normalize() });
                    }
                }
            }
            return res;
        }

        private class BeamDataInternal
        {
            public FamilyInstance Beam { get; }
            public Line FlatLine { get; }
            public XYZ Direction { get; }
            public double BValue_mm { get; }
            public bool IsValid => FlatLine != null;
            public BeamDataInternal(FamilyInstance b)
            {
                Beam = b;
                BValue_mm = (GetParam(b, "b") ?? GetParam(b, "Width") ?? GetParam(b, "Rộng") ?? 0) * 304.8;
                var c = (b.Location as LocationCurve)?.Curve;
                if (c is Line l)
                {
                    XYZ p1 = new XYZ(l.GetEndPoint(0).X, l.GetEndPoint(0).Y, 0);
                    XYZ p2 = new XYZ(l.GetEndPoint(1).X, l.GetEndPoint(1).Y, 0);
                    if (!p1.IsAlmostEqualTo(p2)) { FlatLine = Line.CreateBound(p1, p2); Direction = (p2 - p1).Normalize(); }
                }
            }
            private double? GetParam(Element e, string n) { Parameter p = e.LookupParameter(n) ?? (e as FamilyInstance)?.Symbol.LookupParameter(n); return (p != null && p.HasValue) ? p.AsDouble() : (double?)null; }
        }
        private class CadTextData { public string RawValue; public XYZ Location; public XYZ Orientation; }
        private class CadLineItem { public Line FlatLine; public XYZ Direction; }
    }
}