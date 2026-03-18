using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RBC.Core.Models;
using RBC.Core.ViewModels;
using RBC.Revit.Commands;
using RBC.Revit.Services;
using RBC.UI.ViewModels;
using RBC.UI.Views;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Interop;

namespace RBC.Revit.Handlers
{
    public class AttachWallHandler : IExternalEventHandler
    {
        // [VERSION] V22.0 - High Density Scout (9 Rays vs 50 Rays)
        private const string CURRENT_VERSION = "v22.0 - High Density";

        private List<WallTypeItemViewModel> _groups;
        private SectionBoxHandler _sbHandler;
        private ExternalEvent _sbEvent;
        private GeometryAnalyzer _analyzer;

        public void SetData(List<WallTypeItemViewModel> groups) => _groups = groups;
        public void SetInteractionContext(SectionBoxHandler sbh, ExternalEvent sbe) { _sbHandler = sbh; _sbEvent = sbe; }

        public void Execute(UIApplication app)
        {
            try
            {
                Document doc = app.ActiveUIDocument.Document;
                View3D view3D = doc.ActiveView as View3D;
                if (view3D == null || view3D.IsTemplate) return;

                _analyzer = new GeometryAnalyzer();

                List<ElementId> wallIds = new List<ElementId>();
                if (_groups != null)
                    foreach (var g in _groups)
                        if (g.IsSelected) foreach (long id in g.WallIds) wallIds.Add(new ElementId(id));

                if (wallIds.Count == 0) return;

                List<WallAttachReport> finalReports = new List<WallAttachReport>();

                var targetCats = new List<BuiltInCategory>
                {
                    BuiltInCategory.OST_Floors,
                    BuiltInCategory.OST_StructuralFraming,
                    BuiltInCategory.OST_StructuralFoundation,
                    BuiltInCategory.OST_Walls
                };
                ElementMulticategoryFilter catFilter = new ElementMulticategoryFilter(targetCats);
                ReferenceIntersector intersector = new ReferenceIntersector(catFilter, FindReferenceTarget.All, view3D);
                intersector.FindReferencesInRevitLinks = true;

                using (TransactionGroup tg = new TransactionGroup(doc, "RBC Attach V22.0"))
                {
                    tg.Start();

                    foreach (ElementId wId in wallIds)
                    {
                        Wall wall = doc.GetElement(wId) as Wall;
                        if (wall == null) continue;

                        var rp = new WallAttachReport { WallId = wId.ToString(), WallType = wall.Name, Status = AttachStatus.Error };

                        using (Transaction t = new Transaction(doc, "Offset Wall"))
                        {
                            var detachHandler = new ForceDetachFailureHandler();
                            var opt = t.GetFailureHandlingOptions();
                            opt.SetFailuresPreprocessor(detachHandler);
                            opt.SetClearAfterRollback(true);
                            t.SetFailureHandlingOptions(opt);

                            t.Start();

                            try
                            {
                                Parameter pOff = wall.get_Parameter(BuiltInParameter.WALL_BASE_OFFSET);
                                double currentOffsetVal = (pOff != null) ? pOff.AsDouble() : 0;
                                rp.OldOffset = currentOffsetVal;

                                double levelZ = 0;
                                Level level = doc.GetElement(wall.LevelId) as Level;
                                if (level != null) levelZ = level.Elevation;

                                double visualBottomZ = levelZ + currentOffsetVal;
                                double rayStartZ = visualBottomZ + 1.0;

                                // =========================================================
                                // CHIẾN THUẬT V22: 9-RAY SCOUT vs 50-RAY DEEP
                                // =========================================================

                                // Giai đoạn 1: Trinh sát 9 điểm (Đầu/Giữa/Cuối x Trái/Tim/Phải)
                                ScoutResult scout = RunScout_9Points(wall, doc, intersector, rayStartZ, wId);

                                CandidateResult finalDecision = null;

                                if (scout.IsUnanimous)
                                {
                                    finalDecision = scout.Winner;
                                    rp.Note = $"FAST (9 Rays): Attach {finalDecision.ElementName}.";
                                }
                                else
                                {
                                    // Giai đoạn 2: Quét sâu ~50 điểm
                                    finalDecision = RunDeepScan_50Points(wall, doc, intersector, rayStartZ, wId);
                                    rp.Note = $"DEEP (50 Rays): Attach {finalDecision?.ElementName ?? "None"}.";
                                }

                                // Thực thi
                                if (finalDecision != null)
                                {
                                    double distToMove = finalDecision.Proximity - 1.0;
                                    double newOffset = currentOffsetVal - distToMove;

                                    if (Math.Abs(newOffset - currentOffsetVal) > 0.003)
                                    {
                                        if (pOff != null && !pOff.IsReadOnly)
                                        {
                                            pOff.Set(newOffset);
                                            doc.Regenerate();
                                            t.Commit();

                                            rp.NewOffset = newOffset;
                                            rp.Status = AttachStatus.Success;
                                            if (detachHandler.WasDetached)
                                            {
                                                rp.Note += " [Auto Unjoin]";
                                                rp.Status = AttachStatus.ComplexConflict;
                                            }
                                        }
                                    }
                                    else
                                    {
                                        rp.NewOffset = currentOffsetVal;
                                        rp.Status = AttachStatus.Success;
                                        rp.Note += " Đã đúng vị trí.";
                                        t.RollBack();
                                    }
                                }
                                else
                                {
                                    rp.Status = AttachStatus.NoTargetFound;
                                    rp.Note = "Không tìm thấy (Scan Failed).";
                                    t.RollBack();
                                }
                            }
                            catch (Exception ex)
                            {
                                rp.Note = "Lỗi: " + ex.Message;
                                if (t.GetStatus() == TransactionStatus.Started) t.RollBack();
                            }
                        }
                        finalReports.Add(rp);
                    }
                    tg.Assimilate();
                }
                ShowReportUI(app, finalReports);
            }
            catch (Exception ex) { TaskDialog.Show("Critical Error", ex.ToString()); }
        }

        // --- SCOUT 9 ĐIỂM (3x3) ---
        private ScoutResult RunScout_9Points(Wall wall, Document doc, ReferenceIntersector intersector, double z, ElementId wId)
        {
            LocationCurve loc = wall.Location as LocationCurve;
            if (loc == null) return new ScoutResult { IsUnanimous = false };

            Curve c = loc.Curve;
            XYZ start = c.GetEndPoint(0);
            XYZ end = c.GetEndPoint(1);
            XYZ mid = c.Evaluate(0.5, true);

            XYZ dir = (end - start).Normalize();
            XYZ right = dir.CrossProduct(XYZ.BasisZ).Normalize();

            double offsetLong = 0.32; // Thụt đầu đuôi 100mm
            double halfWidth = wall.Width / 2.0;
            double offsetLat = halfWidth - 0.05; // Thụt mép 15mm

            // 3 vị trí dọc
            var longPoints = new List<XYZ> {
                start + dir * offsetLong,
                mid,
                end - dir * offsetLong
            };

            var hits = new List<CandidateResult>();

            foreach (var pt in longPoints)
            {
                // Tại mỗi vị trí dọc, bắn 3 điểm ngang (Tim, Trái, Phải)
                var latPoints = new List<XYZ> {
                    new XYZ(pt.X, pt.Y, z),                         // Tim
                    new XYZ(pt.X, pt.Y, z) + right * offsetLat,     // Phải
                    new XYZ(pt.X, pt.Y, z) - right * offsetLat      // Trái
                };

                foreach (var scanPt in latPoints)
                {
                    var hit = ShootRay(intersector, scanPt, wId, doc);
                    if (hit != null) hits.Add(hit);
                }
            }

            // ĐÁNH GIÁ ĐỒNG THUẬN (9 TIA)
            if (hits.Count < 3) return new ScoutResult { IsUnanimous = false }; // Ít nhất 3 tia trúng mới tính

            // Gom nhóm theo UniqueID
            var groups = hits.GroupBy(h => h.UniqueKey).OrderByDescending(g => g.Count()).ToList();

            // Nếu có một đối tượng chiếm đa số áp đảo (> 2/3 số tia trúng) -> Chốt luôn
            // Ví dụ bắn 9 tia, trúng 7 tia cùng 1 sàn -> OK
            var dominantGroup = groups.First();
            if (dominantGroup.Count() >= (hits.Count * 0.7))
            {
                // Kiểm tra độ phẳng (Flatness) của nhóm thắng cuộc
                double minP = dominantGroup.Min(h => h.Proximity);
                double maxP = dominantGroup.Max(h => h.Proximity);

                if (Math.Abs(maxP - minP) < 0.03) // Chênh lệch < 10mm
                {
                    return new ScoutResult { IsUnanimous = true, Winner = dominantGroup.First() };
                }
            }

            return new ScoutResult { IsUnanimous = false };
        }

        // --- DEEP SCAN 50 ĐIỂM ---
        private CandidateResult RunDeepScan_50Points(Wall wall, Document doc, ReferenceIntersector intersector, double z, ElementId wId)
        {
            List<XYZ> rayPoints = _analyzer.GenerateDenseGridPoints(wall, z);
            var votes = new Dictionary<string, CandidateStats>();

            foreach (XYZ origin in rayPoints)
            {
                var hit = ShootRay(intersector, origin, wId, doc);
                if (hit != null)
                {
                    if (!votes.ContainsKey(hit.UniqueKey))
                        votes[hit.UniqueKey] = new CandidateStats { Candidate = hit, HitCount = 0, MinProximity = double.MaxValue };

                    votes[hit.UniqueKey].HitCount++;
                    if (hit.Proximity < votes[hit.UniqueKey].MinProximity)
                    {
                        votes[hit.UniqueKey].MinProximity = hit.Proximity;
                        votes[hit.UniqueKey].Candidate = hit;
                    }
                }
            }

            if (votes.Count == 0) return null;

            // Bỏ phiếu: Nhiều phiếu nhất thắng
            return votes.Values.OrderByDescending(v => v.HitCount).ThenBy(v => v.MinProximity).First().Candidate;
        }

        private CandidateResult ShootRay(ReferenceIntersector intersector, XYZ origin, ElementId ignoreId, Document doc)
        {
            XYZ dir = new XYZ(0, 0, -1);
            IList<ReferenceWithContext> hits = intersector.Find(origin, dir);
            ReferenceWithContext best = null;
            double minProximity = double.MaxValue;

            foreach (var hit in hits)
            {
                if (hit.Proximity > 100.0) continue;
                Reference r = hit.GetReference();
                if (r.ElementId == ignoreId) continue;

                if (hit.Proximity < minProximity)
                {
                    minProximity = hit.Proximity;
                    best = hit;
                }
            }

            if (best == null) return null;
            Reference refHit = best.GetReference();
            Element e = GetElementFromReference(doc, refHit);
            string key = refHit.LinkedElementId == ElementId.InvalidElementId ? refHit.ElementId.ToString() : $"{refHit.ElementId}:{refHit.LinkedElementId}";

            return new CandidateResult
            {
                UniqueKey = key,
                Proximity = best.Proximity,
                ElementName = e != null ? $"{e.Category.Name}: {e.Name}" : "Unknown"
            };
        }

        private class ScoutResult { public bool IsUnanimous { get; set; } public CandidateResult Winner { get; set; } }
        private class CandidateResult { public string UniqueKey { get; set; } public double Proximity { get; set; } public string ElementName { get; set; } }
        private class CandidateStats { public CandidateResult Candidate { get; set; } public int HitCount { get; set; } public double MinProximity { get; set; } }

        private Element GetElementFromReference(Document doc, Reference r)
        {
            if (r.LinkedElementId != ElementId.InvalidElementId)
            {
                RevitLinkInstance link = doc.GetElement(r.ElementId) as RevitLinkInstance;
                return link?.GetLinkDocument()?.GetElement(r.LinkedElementId);
            }
            return doc.GetElement(r.ElementId);
        }

        public class ForceDetachFailureHandler : IFailuresPreprocessor
        {
            public bool WasDetached { get; private set; } = false;
            public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
            {
                IList<FailureMessageAccessor> failures = failuresAccessor.GetFailureMessages();
                if (failures.Count == 0) return FailureProcessingResult.Continue;
                bool hasResolution = false;
                foreach (FailureMessageAccessor fma in failures)
                {
                    if (fma.GetSeverity() == FailureSeverity.Warning) { failuresAccessor.DeleteWarning(fma); WasDetached = true; }
                    else if (fma.GetSeverity() == FailureSeverity.Error)
                    {
                        if (failuresAccessor.IsFailureResolutionPermitted(fma, FailureResolutionType.DetachElements)) { failuresAccessor.ResolveFailure(fma); WasDetached = true; hasResolution = true; }
                        else return FailureProcessingResult.ProceedWithRollBack;
                    }
                }
                if (hasResolution) return FailureProcessingResult.ProceedWithCommit;
                return FailureProcessingResult.Continue;
            }
        }

        private void ShowReportUI(UIApplication app, List<WallAttachReport> reports)
        {
            try
            {
                Action<string> zoomAction = (strId) => { if (_sbHandler != null && ElementId.TryParse(strId, out ElementId eid)) { _sbHandler.SetTarget(eid); _sbEvent.Raise(); } };
                Action closeAction = () => { if (AttachWallCommand._reportView != null) { AttachWallCommand._reportView.Close(); AttachWallCommand._reportView = null; } };
                var vm = new AttachWallReportViewModel(reports, zoomAction, closeAction, CURRENT_VERSION);
                if (AttachWallCommand._reportView != null) { AttachWallCommand._reportView.Close(); AttachWallCommand._reportView = null; }
                AttachWallCommand._reportView = new AttachWallReportView();
                AttachWallCommand._reportView.DataContext = vm;
                new WindowInteropHelper(AttachWallCommand._reportView).Owner = app.MainWindowHandle;
                AttachWallCommand._reportView.Show();
            }
            catch (Exception) { }
        }
        public string GetName() => "RBC Attach Handler V22.0";
    }
}