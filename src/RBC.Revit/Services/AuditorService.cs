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

        // Debug: lưu đường tâm dầm + tâm ảo CAD để vẽ
        private List<(Line beamCenter, Line cadCenter)> _debugLines = new List<(Line, Line)>();

        // --- CẤU HÌNH KỸ THUẬT (MM) ---
        private const double FEET_TO_MM = 304.8;
        // Dung sai Vector (0.98 ~ 11 độ, 0.70 ~ 45 độ)
        private const double PARALLEL_CAD_LINE_TOLERANCE = 0.98;
        private const double PARALLEL_TEXT_TOLERANCE = 0.90;

        // Vùng tìm kiếm Text (mở rộng để tìm text xa dầm)
        private const double SEARCH_OFFSET_EDGE_MM = 2500.0; // Từ mép dầm ra
        private const double SEARCH_EXTEND_END_MM = 1500.0;  // Dọc trục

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

        // --- 2. LOGIC CHÍNH: RUN AUDIT (1:1 GREEDY ASSIGNMENT) ---
        public List<BeamAuditResult> RunAudit(List<string> selectedLines, List<string> selectedTexts, double toleranceFeet, double cadUnitMultiplier)
        {
            var reportList = new List<BeamAuditResult>();
            _debugLines.Clear();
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

            // B. GREEDY ASSIGNMENT: 1 text = 1 dầm
            // B1. Tính tất cả cặp (beam, text) khả thi
            var allPairs = new List<(BeamDataInternal beam, CadTextData text, bool sizeMatch, double distance)>();

            foreach (var beam in rawBeams)
            {
                List<int> revitNums = new List<int> { (int)beam.BValue_mm, (int)beam.HValue_mm };
                var candidates = GetTextsInBeamZone(beam, cadTexts);

                foreach (var txt in candidates)
                {
                    double dist = beam.FlatLine.Distance(txt.Location);
                    bool isMatch = CompareBeamSize(revitNums, txt.RawValue, cadUnitMultiplier);
                    allPairs.Add((beam, txt, isMatch, dist));
                }
            }

            // B2. Sắp xếp: Ưu tiên size khớp trước, rồi khoảng cách gần nhất
            allPairs = allPairs
                .OrderByDescending(p => p.sizeMatch)  // true (khớp) trước false
                .ThenBy(p => p.distance)               // gần nhất trước
                .ToList();

            // B3. Greedy: gán cặp tốt nhất, loại cả 2 khỏi pool
            var assignedBeams = new HashSet<ElementId>();
            var assignedTexts = new HashSet<CadTextData>();
            var beamTextMap = new Dictionary<ElementId, CadTextData>();
            var beamSizeMatch = new Dictionary<ElementId, bool>();

            foreach (var pair in allPairs)
            {
                if (assignedBeams.Contains(pair.beam.Beam.Id)) continue;
                if (assignedTexts.Contains(pair.text)) continue;

                beamTextMap[pair.beam.Beam.Id] = pair.text;
                beamSizeMatch[pair.beam.Beam.Id] = pair.sizeMatch;
                assignedBeams.Add(pair.beam.Beam.Id);
                assignedTexts.Add(pair.text);
            }

            // C. KẾT LUẬN CHO TỪNG DẦM
            foreach (var beam in rawBeams)
            {
                bool hasText = beamTextMap.ContainsKey(beam.Beam.Id);
                bool isSizeMatch = hasText && beamSizeMatch[beam.Beam.Id];
                string cadInfoDisplay = hasText ? beamTextMap[beam.Beam.Id].RawValue : "No Text";

                // Check vị trí Line CAD cho riêng dầm
                var (positionStatus, posDetail, cadCenterOffset) = CheckBeamPositionStatus(beam, cadLines, toleranceFeet);
                bool hasLines = (positionStatus > 0);
                bool isPosMatch = (positionStatus == 2);

                // Lưu debug lines (tâm hình học dầm + tâm ảo CAD)
                if (beam.FlatLine != null)
                {
                    // perpDir: hướng vuông góc tương ứng với signed distance dương
                    XYZ perpDir = new XYZ(beam.Direction.Y, -beam.Direction.X, 0);

                    // Tâm hình học dầm Revit (từ BoundingBox, KHÔNG phải LocationCurve)
                    XYZ beamShift = perpDir * beam.GeomCenterOffset;
                    Line beamGeomCL = Line.CreateBound(
                        beam.FlatLine.GetEndPoint(0) + beamShift,
                        beam.FlatLine.GetEndPoint(1) + beamShift);

                    // Tâm ảo CAD = dịch từ LocationCurve bởi cadCenterOffset
                    XYZ cadShift = perpDir * cadCenterOffset;
                    try
                    {
                        Line cadCL = Line.CreateBound(
                            beam.FlatLine.GetEndPoint(0) + cadShift,
                            beam.FlatLine.GetEndPoint(1) + cadShift);
                        _debugLines.Add((beamGeomCL, cadCL));
                    }
                    catch { _debugLines.Add((beamGeomCL, beamGeomCL)); }
                }

                // MA TRẬN QUYẾT ĐỊNH
                string finalStatus = "Error";
                string note = "";

                if (hasText)
                {
                    if (isSizeMatch)
                    {
                        if (isPosMatch) finalStatus = "Blue";
                        else if (hasLines) { finalStatus = "Yellow"; note = posDetail; }
                        else { finalStatus = "Cyan"; note = posDetail; }
                    }
                    else
                    {
                        finalStatus = "Red";
                    }
                }
                else
                {
                    finalStatus = "Cyan";
                    note = "(Thiếu dữ liệu)";
                }

                reportList.Add(new BeamAuditResult
                {
                    ElementId = beam.Beam.Id.ToString(),
                    Status = finalStatus,
                    CadInfo = cadInfoDisplay + " " + note,
                    RevitInfo = beam.RevitSizeDisplay
                });
            }

            return reportList;
        }

        // --- 3. TÔ MÀU TOÀN DIỆN (PROJECTION + CUT) ---
        public void ColorizeElements(List<BeamAuditResult> results)
        {
            if (results == null || results.Count == 0) return;

            Color cRed = new Color(255, 0, 0);
            Color cBlue = new Color(0, 0, 255);
            Color cCyan = new Color(0, 255, 255);
            Color cYellow = new Color(255, 255, 0);
            Color cGray = new Color(128, 128, 128);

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

                    view.SetElementOverrides(eid, new OverrideGraphicSettings());

                    ogs.SetProjectionLineColor(applyColor);
                    ogs.SetProjectionLineWeight(6);
                    if (solidFill != null)
                    {
                        ogs.SetSurfaceForegroundPatternId(solidFill.Id);
                        ogs.SetSurfaceForegroundPatternColor(applyColor);
                    }

                    ogs.SetCutLineColor(applyColor);
                    ogs.SetCutLineWeight(6);
                    if (solidFill != null)
                    {
                        ogs.SetCutForegroundPatternId(solidFill.Id);
                        ogs.SetCutForegroundPatternColor(applyColor);
                    }

                    try { view.SetElementOverrides(eid, ogs); } catch { }
                }

                // Vẽ debug centerlines
                Color cMagenta = new Color(255, 0, 255);
                Color cGreen = new Color(0, 255, 0);

                foreach (var (beamCL, cadCL) in _debugLines)
                {
                    try
                    {
                        // Tim dầm Revit = MAGENTA, nét mảnh
                        var dcBeam = _doc.Create.NewDetailCurve(view, beamCL);
                        var ogsBeam = new OverrideGraphicSettings();
                        ogsBeam.SetProjectionLineColor(cMagenta);
                        ogsBeam.SetProjectionLineWeight(3);
                        view.SetElementOverrides(dcBeam.Id, ogsBeam);

                        // Tâm ảo CAD = GREEN, nét đậm
                        if (!beamCL.GetEndPoint(0).IsAlmostEqualTo(cadCL.GetEndPoint(0)))
                        {
                            var dcCad = _doc.Create.NewDetailCurve(view, cadCL);
                            var ogsCad = new OverrideGraphicSettings();
                            ogsCad.SetProjectionLineColor(cGreen);
                            ogsCad.SetProjectionLineWeight(5);
                            view.SetElementOverrides(dcCad.Id, ogsCad);
                        }
                    }
                    catch { }
                }

                t.Commit();
            }
            _uidoc.RefreshActiveView();
        }

        /// <summary>
        /// Check vị trí dầm: gom nhóm line CAD → bắt cặp mép → tạo tâm ảo → so với tim dầm.
        /// Return: (0, detail) = Cyan, (1, detail) = Yellow, (2, "") = Blue
        /// </summary>
        private (int status, string detail, double cadCenterOffset) CheckBeamPositionStatus(BeamDataInternal beam, List<CadLineItem> cadLines, double toleranceFeet)
        {
            if (beam.BValue_mm <= 0) return (0, "b=0", 0);

            double beamWidth = beam.BValue_mm / FEET_TO_MM;
            double tol_mm = toleranceFeet * FEET_TO_MM;
            double bW_mm = beam.BValue_mm;

            XYZ beamStart = beam.FlatLine.GetEndPoint(0);
            double beamLen = beam.FlatLine.Length;
            double searchLimit = beamWidth * 2.0 + 1.0;

            // 1. Thu thập signed distance của tất cả line ứng viên
            var allDists = new List<double>(); // signed distance (feet)

            foreach (var line in cadLines)
            {
                if (Math.Abs(beam.Direction.DotProduct(line.Direction)) < PARALLEL_CAD_LINE_TOLERANCE) continue;

                XYZ cadPt0 = line.FlatLine.GetEndPoint(0);
                XYZ cadPt1 = line.FlatLine.GetEndPoint(1);
                double t0 = (cadPt0 - beamStart).DotProduct(beam.Direction);
                double t1 = (cadPt1 - beamStart).DotProduct(beam.Direction);
                if (Math.Max(t0, t1) < -1.0 || Math.Min(t0, t1) > beamLen + 1.0) continue;

                XYZ vec = cadPt0 - beamStart;
                double signedDist = vec.X * beam.Direction.Y - vec.Y * beam.Direction.X;
                if (Math.Abs(signedDist) > searchLimit) continue;

                allDists.Add(signedDist);
            }

            if (allDists.Count < 2) return (0, "Không đủ line CAD", 0);

            // 2. Gom nhóm: line cách nhau < 10mm = cùng 1 mép
            double groupTol = 10.0 / FEET_TO_MM; // 10mm → feet
            allDists.Sort();
            var edges = new List<double>(); // signed distance trung bình mỗi nhóm

            int i = 0;
            while (i < allDists.Count)
            {
                double sum = allDists[i];
                int count = 1;
                int j = i + 1;
                while (j < allDists.Count && (allDists[j] - allDists[i]) < groupTol)
                {
                    sum += allDists[j];
                    count++;
                    j++;
                }
                edges.Add(sum / count);
                i = j;
            }

            if (edges.Count < 2) return (0, "Không đủ mép CAD", 0);

            // 3. Bắt cặp: tìm 2 mép có spacing ≈ beamWidth (phải khác phía hoặc cách xa)
            double bestDiff = double.MaxValue;
            double bestEdge1 = 0, bestEdge2 = 0;

            for (int a = 0; a < edges.Count; a++)
            {
                for (int b = a + 1; b < edges.Count; b++)
                {
                    double spacing = Math.Abs(edges[b] - edges[a]);
                    double diff = Math.Abs(spacing - beamWidth);
                    if (diff < bestDiff) { bestDiff = diff; bestEdge1 = edges[a]; bestEdge2 = edges[b]; }
                }
            }

            double spacing_mm = Math.Abs(bestEdge2 - bestEdge1) * FEET_TO_MM;

            // Cặp phải có spacing gần beamWidth (trong 3x tolerance)
            if (bestDiff > toleranceFeet * 3)
                return (0, $"Spacing={spacing_mm:F0}mm ≠ b={bW_mm:F0}mm", 0);

            // 4. Tạo TÂM ẢO = trung bình 2 mép
            double cadCenter = (bestEdge1 + bestEdge2) / 2.0;

            // 5. So sánh: |cadCenter - beamGeomCenter| < tolerance → Blue
            double offset = cadCenter - beam.GeomCenterOffset;
            double offset_mm = offset * FEET_TO_MM;

            if (Math.Abs(offset) < toleranceFeet)
                return (2, "", cadCenter);

            return (1, $"Lệch={offset_mm:F0}mm (tol={tol_mm:F0}mm) Sp={spacing_mm:F0}mm", cadCenter);
        }

        // =========================================================================
        // TÌM TEXT TRONG VÙNG CỦA 1 DẦM
        // =========================================================================
        private List<CadTextData> GetTextsInBeamZone(BeamDataInternal beam, List<CadTextData> allTexts)
        {
            var result = new List<CadTextData>();
            double halfWidthFeet = (beam.BValue_mm / 2.0) / FEET_TO_MM;
            double limitLatFeet = (SEARCH_OFFSET_EDGE_MM / FEET_TO_MM) + halfWidthFeet;
            double limitLongFeet = SEARCH_EXTEND_END_MM / FEET_TO_MM;

            foreach (var txt in allTexts)
            {
                // Lọc hướng text
                if (Math.Abs(beam.Direction.DotProduct(txt.Orientation)) < PARALLEL_TEXT_TOLERANCE) continue;

                XYZ vecStartToText = txt.Location - beam.FlatLine.GetEndPoint(0);
                double t = vecStartToText.DotProduct(beam.Direction);

                // Lọc dọc trục
                if (t < -limitLongFeet || t > beam.FlatLine.Length + limitLongFeet) continue;

                // Lọc ngang
                double latDist = Math.Abs(vecStartToText.X * beam.Direction.Y - vecStartToText.Y * beam.Direction.X);
                if (latDist <= limitLatFeet)
                {
                    result.Add(txt);
                }
            }
            return result;
        }

        /// <summary>
        /// Trích xuất kích thước BxH từ text CAD.
        /// Ưu tiên tìm format trong ngoặc: (BxH) hoặc (B X H)
        /// Nếu không có ngoặc, tìm pattern BxH trong toàn bộ text.
        /// </summary>
        private List<int> ExtractBeamDimensions(string s)
        {
            var list = new List<int>();
            if (string.IsNullOrEmpty(s)) return list;

            // Pattern 1: Tìm trong ngoặc đơn (25x50) hoặc ( 60X70 )
            var parenthesesMatch = Regex.Match(s, @"\(\s*(\d+)\s*[xX×]\s*(\d+)\s*\)");
            if (parenthesesMatch.Success)
            {
                if (int.TryParse(parenthesesMatch.Groups[1].Value, out int b))
                    list.Add(b);
                if (int.TryParse(parenthesesMatch.Groups[2].Value, out int h))
                    list.Add(h);
                return list;
            }

            // Pattern 2: Fallback - Tìm BxH bất kỳ đâu trong text (không có ngoặc)
            var simpleMatch = Regex.Match(s, @"(\d+)\s*[xX×]\s*(\d+)");
            if (simpleMatch.Success)
            {
                if (int.TryParse(simpleMatch.Groups[1].Value, out int b))
                    list.Add(b);
                if (int.TryParse(simpleMatch.Groups[2].Value, out int h))
                    list.Add(h);
            }

            return list;
        }

        private bool CompareBeamSize(List<int> revit, string cadText, double cadUnitMultiplier)
        {
            var cadNums = ExtractBeamDimensions(cadText);
            if (revit.Count == 0 || cadNums.Count == 0) return false;
            if (revit.Count != cadNums.Count) return false;
            for (int i = 0; i < revit.Count; i++)
            {
                // Quy đổi giá trị CAD sang mm trước khi so sánh
                int cadValueInMm = (int)(cadNums[i] * cadUnitMultiplier);
                if (revit[i] != cadValueInMm) return false;
            }
            return true;
        }

        // --- SCANNING HELPERS ---
        private List<CadTextData> ScanCadTexts(View v, List<string> layers)
        {
            var res = new List<CadTextData>();
            var s = new HashSet<string>(layers);
            
            // Regex để kiểm tra text có chứa pattern BxH hợp lệ
            var bxhPattern = new Regex(@"(\d+)\s*[xX×]\s*(\d+)");
            
            foreach (TextNote t in new FilteredElementCollector(_doc, v.Id).OfClass(typeof(TextNote)).Cast<TextNote>())
            {
                if (!s.Contains(t.TextNoteType.Name)) continue;
                
                // [MỚI] Chỉ lấy text có pattern BxH hợp lệ
                if (!bxhPattern.IsMatch(t.Text)) continue;
                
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
            public double HValue_mm { get; }
            public double GeomCenterOffset { get; } // Offset từ LocationCurve đến tâm hình học (feet, theo signed distance convention)
            public string RevitSizeDisplay => $"{(int)BValue_mm}x{(int)HValue_mm}";
            public bool IsValid => FlatLine != null;
            public BeamDataInternal(FamilyInstance b)
            {
                Beam = b;
                BValue_mm = (GetParam(b, "b") ?? GetParam(b, "Width") ?? GetParam(b, "Rộng") ?? 0) * 304.8;
                HValue_mm = (GetParam(b, "h") ?? GetParam(b, "Height") ?? GetParam(b, "Cao") ?? 0) * 304.8;
                GeomCenterOffset = 0;
                var c = (b.Location as LocationCurve)?.Curve;
                if (c is Line l)
                {
                    XYZ p1 = new XYZ(l.GetEndPoint(0).X, l.GetEndPoint(0).Y, 0);
                    XYZ p2 = new XYZ(l.GetEndPoint(1).X, l.GetEndPoint(1).Y, 0);
                    if (!p1.IsAlmostEqualTo(p2))
                    {
                        FlatLine = Line.CreateBound(p1, p2);
                        Direction = (p2 - p1).Normalize();

                        // Tính tâm hình học từ BoundingBox (2D)
                        try
                        {
                            BoundingBoxXYZ bbox = b.get_BoundingBox(null);
                            if (bbox != null)
                            {
                                XYZ bboxMid = new XYZ(
                                    (bbox.Min.X + bbox.Max.X) / 2.0,
                                    (bbox.Min.Y + bbox.Max.Y) / 2.0, 0);
                                XYZ flatMid = new XYZ(
                                    (p1.X + p2.X) / 2.0,
                                    (p1.Y + p2.Y) / 2.0, 0);
                                XYZ diff = bboxMid - flatMid;
                                // Signed distance convention: vec.X * dirY - vec.Y * dirX
                                GeomCenterOffset = diff.X * Direction.Y - diff.Y * Direction.X;
                            }
                        }
                        catch { }
                    }
                }
            }
            private double? GetParam(Element e, string n) { Parameter p = e.LookupParameter(n) ?? (e as FamilyInstance)?.Symbol.LookupParameter(n); return (p != null && p.HasValue) ? p.AsDouble() : (double?)null; }
        }
        private class CadTextData { public string RawValue; public XYZ Location; public XYZ Orientation; }
        private class CadLineItem { public Line FlatLine; public XYZ Direction; }
    }
}