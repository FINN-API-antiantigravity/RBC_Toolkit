using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace RBC.Revit.Services
{
    /// <summary>
    /// V23.2 RayTrace Engine — Weighted scoring + Early exit + Performance
    /// </summary>
    public class RayTraceService
    {
        // --- CONSTANTS ---
        private const double MAX_SEARCH_DIST = 10.0;        // 10ft ≈ 3m
        private const double LEVEL_SEARCH_WINDOW = 3.28;     // ±1m quanh Level
        private const double EDGE_OFFSET_LATERAL = 0.066;    // 20mm từ mép tường
        private const double END_OFFSET_LONG = 0.32;         // 100mm thụt đầu đuôi
        private const double RAY_OFFSET = 2.0;               // 2ft offset từ Level
        private const double GRID_SPACING_DEEP = 2.0;        // ~600mm cho Deep scan (V24.1: tăng từ 1.0 → 2x tốc độ)
        private const double EXPANSION_DEEP = 0.16;          // 50mm mở rộng BASE
        private const double CONSENSUS_RATIO = 0.7;          // 70% đồng thuận
        private const double THIN_WALL_THRESHOLD = 0.262;    // 80mm
        private const double THIN_WALL_LATERAL_RATIO = 0.6;  // 60% halfWidth
        private const double FLATNESS_TOLERANCE = 0.03;      // ~10mm
        private const double W_ELEVATION = 0.6;              // Trọng số cao độ TOP
        private const double W_VOTE = 0.4;                   // Trọng số số lượng tia

        // ═══ PERF: Cache element lookups across all rays for one wall ═══
        private Dictionary<string, Element> _elemCache;

        /// <summary>
        /// Tạo ReferenceIntersector
        /// </summary>
        public ReferenceIntersector CreateIntersector(View3D view3D)
        {
            var cats = new List<BuiltInCategory>
            {
                BuiltInCategory.OST_Floors,
                BuiltInCategory.OST_StructuralFraming,
                BuiltInCategory.OST_StructuralFoundation,
                BuiltInCategory.OST_Walls,
                BuiltInCategory.OST_Roofs,
                BuiltInCategory.OST_GenericModel,
                BuiltInCategory.OST_Ceilings
            };

            var filter = new ElementMulticategoryFilter(cats);
            var intersector = new ReferenceIntersector(filter, FindReferenceTarget.All, view3D);
            intersector.FindReferencesInRevitLinks = true;
            return intersector;
        }

        /// <summary>
        /// Tìm cao độ mục tiêu cho Base hoặc Top.
        /// </summary>
        public RayTraceResult FindTargetElevation(Wall wall, ReferenceIntersector intersector, bool isAttachTop, Document doc)
        {
            LocationCurve loc = wall.Location as LocationCurve;
            if (loc == null) return null;

            double? searchCenterZ = GetSearchCenterZ(wall, doc, isAttachTop);
            if (searchCenterZ == null) return null;

            // Reset element cache
            _elemCache = new Dictionary<string, Element>();

            double rayZ = isAttachTop ? (searchCenterZ.Value - RAY_OFFSET) : (searchCenterZ.Value + RAY_OFFSET);
            XYZ direction = isAttachTop ? XYZ.BasisZ : XYZ.BasisZ.Negate();

            // Tính toán geometry 1 lần, dùng cho cả Scout + Deep
            var geo = PrepareWallGeometry(wall, rayZ, isAttachTop);

            // SCOUT 5 tia (V23.2: giảm từ 9 → 5 cho speed)
            ScoutResult scout = RunScout(intersector, geo, direction, wall.Id, isAttachTop, searchCenterZ.Value, doc);

            if (scout.IsUnanimous)
            {
                return new RayTraceResult
                {
                    TargetElevation = scout.Winner.HitZ,
                    ScanMode = "FAST",
                    TargetName = ResolveName(scout.Winner, doc)
                };
            }

            // DEEP SCAN với early exit
            var winner = RunDeepScan(intersector, geo, direction, wall.Id, isAttachTop, searchCenterZ.Value, doc);
            if (winner == null) return null;

            return new RayTraceResult
            {
                TargetElevation = winner.HitZ,
                ScanMode = "DEEP",
                TargetName = ResolveName(winner, doc)
            };
        }

        // ═══════════════════════════════════════════
        // GEOMETRY — tính 1 lần dùng nhiều lần
        // ═══════════════════════════════════════════
        private struct WallGeo
        {
            public Curve Curve;
            public double RayZ;
            public XYZ Right;
            public double LateralOffset;
            public double HalfWidth;
            public bool IsThinWall;
            public bool UseExpansion;
            public double ExpansionOffset;
        }

        private WallGeo PrepareWallGeometry(Wall wall, double rayZ, bool isTop)
        {
            LocationCurve loc = wall.Location as LocationCurve;
            Curve curve = loc.Curve;
            XYZ start = curve.GetEndPoint(0);
            XYZ end = curve.GetEndPoint(1);
            XYZ dir = (end - start).Normalize();
            XYZ right = dir.CrossProduct(XYZ.BasisZ).Normalize();
            double halfWidth = wall.Width / 2.0;
            bool isThinWall = wall.Width < THIN_WALL_THRESHOLD;
            double lateralOffset = isThinWall ? halfWidth * THIN_WALL_LATERAL_RATIO : halfWidth - EDGE_OFFSET_LATERAL;
            bool useExpansion = !isThinWall && !isTop;

            return new WallGeo
            {
                Curve = curve,
                RayZ = rayZ,
                Right = right,
                LateralOffset = lateralOffset,
                HalfWidth = halfWidth,
                IsThinWall = isThinWall,
                UseExpansion = useExpansion,
                ExpansionOffset = useExpansion ? halfWidth + EXPANSION_DEEP : 0
            };
        }

        // ═══════════════════════════════════════════
        // SCOUT 3 ĐIỂM (V24.1: giảm từ 5 → 3 cho speed)
        // Start(tim) + Mid(tim) + End(tim)
        // ═══════════════════════════════════════════
        private ScoutResult RunScout(ReferenceIntersector intersector, WallGeo geo, XYZ direction, ElementId ignoreId, bool isTop, double searchCenterZ, Document doc)
        {
            Curve curve = geo.Curve;
            XYZ start = curve.GetEndPoint(0);
            XYZ end = curve.GetEndPoint(1);
            XYZ dir = (end - start).Normalize();

            XYZ pStart = start + dir * END_OFFSET_LONG;
            XYZ pMid = curve.Evaluate(0.5, true);
            XYZ pEnd = end - dir * END_OFFSET_LONG;

            // 3 điểm tim: đủ consensus, giảm 40% Find() calls
            var scanPoints = new XYZ[]
            {
                new XYZ(pStart.X, pStart.Y, geo.RayZ),
                new XYZ(pMid.X, pMid.Y, geo.RayZ),
                new XYZ(pEnd.X, pEnd.Y, geo.RayZ)
            };

            if (isTop)
            {
                var votes = new Dictionary<string, VoteStats>();
                foreach (var pt in scanPoints)
                    ShootAndVoteAllHits(intersector, pt, direction, ignoreId, geo.RayZ, searchCenterZ, doc, votes);

                if (votes.Count == 0) return new ScoutResult { IsUnanimous = false };
                var topWinner = SelectTopWinner(votes);
                if (topWinner.HitCount >= (int)(3 * CONSENSUS_RATIO))
                    return new ScoutResult { IsUnanimous = true, Winner = MakeCandidate(topWinner) };
                return new ScoutResult { IsUnanimous = false };
            }

            // BASE: nearest hit
            var hits = new List<HitCandidate>(3);
            foreach (var pt in scanPoints)
                AddNearest(intersector, pt, direction, ignoreId, geo.RayZ, searchCenterZ, doc, hits);

            if (hits.Count < 2) return new ScoutResult { IsUnanimous = false };
            var groups = hits.GroupBy(h => h.UniqueKey).OrderByDescending(g => g.Count()).ToList();
            var dominant = groups.First();
            if (dominant.Count() >= (hits.Count * CONSENSUS_RATIO))
            {
                double minZ = dominant.Min(h => h.HitZ);
                double maxZ = dominant.Max(h => h.HitZ);
                if (Math.Abs(maxZ - minZ) < FLATNESS_TOLERANCE)
                    return new ScoutResult { IsUnanimous = true, Winner = dominant.OrderByDescending(h => h.HitZ).First() };
            }
            return new ScoutResult { IsUnanimous = false };
        }

        // ═══════════════════════════════════════════
        // DEEP SCAN — V23.2: Early exit khi consensus đạt
        // ═══════════════════════════════════════════
        private HitCandidate RunDeepScan(ReferenceIntersector intersector, WallGeo geo, XYZ direction, ElementId ignoreId, bool isTop, double searchCenterZ, Document doc)
        {
            Curve curve = geo.Curve;
            double length = curve.Length;
            int segments = Math.Max(2, (int)(length / GRID_SPACING_DEEP));

            var votes = new Dictionary<string, VoteStats>();
            int totalRays = 0;

            for (int i = 0; i <= segments; i++)
            {
                double param = (double)i / segments;
                if (i == 0) param = 0.05;
                if (i == segments) param = 0.95;

                XYZ ptOnCurve = curve.Evaluate(param, true);
                XYZ center = new XYZ(ptOnCurve.X, ptOnCurve.Y, geo.RayZ);

                if (isTop)
                {
                    ShootAndVoteAllHits(intersector, center, direction, ignoreId, geo.RayZ, searchCenterZ, doc, votes);
                    ShootAndVoteAllHits(intersector, center + geo.Right * geo.LateralOffset, direction, ignoreId, geo.RayZ, searchCenterZ, doc, votes);
                    ShootAndVoteAllHits(intersector, center - geo.Right * geo.LateralOffset, direction, ignoreId, geo.RayZ, searchCenterZ, doc, votes);
                    totalRays += 3;
                }
                else
                {
                    AddNearestAndVote(intersector, center, direction, ignoreId, geo.RayZ, searchCenterZ, doc, votes);
                    AddNearestAndVote(intersector, center + geo.Right * geo.LateralOffset, direction, ignoreId, geo.RayZ, searchCenterZ, doc, votes);
                    AddNearestAndVote(intersector, center - geo.Right * geo.LateralOffset, direction, ignoreId, geo.RayZ, searchCenterZ, doc, votes);
                    totalRays += 3;
                    if (geo.UseExpansion)
                    {
                        AddNearestAndVote(intersector, center + geo.Right * geo.ExpansionOffset, direction, ignoreId, geo.RayZ, searchCenterZ, doc, votes);
                        AddNearestAndVote(intersector, center - geo.Right * geo.ExpansionOffset, direction, ignoreId, geo.RayZ, searchCenterZ, doc, votes);
                        totalRays += 2;
                    }
                }

                // ═══ V24.1: EARLY EXIT — break ngay khi 1 ứng viên chiếm > 60% ═══
                if (i >= 1 && totalRays >= 3 && votes.Count > 0)
                {
                    int maxVotes = votes.Values.Max(v => v.HitCount);
                    if (maxVotes > totalRays * 0.6)
                        break; // Đã rõ winner, không cần bắn thêm
                }
            }

            if (votes.Count == 0) return null;

            var best = isTop ? SelectTopWinner(votes) : votes.Values
                .OrderByDescending(v => v.HitCount)
                .ThenBy(v => v.Proximity)
                .First();
            return MakeCandidate(best);
        }

        // ═══════════════════════════════════════════
        // CORE RAY METHODS
        // ═══════════════════════════════════════════

        private void ShootAndVoteAllHits(ReferenceIntersector intersector, XYZ origin, XYZ direction,
            ElementId ignoreId, double rayZ, double searchCenterZ, Document doc,
            Dictionary<string, VoteStats> votes)
        {
            IList<ReferenceWithContext> allHits = intersector.Find(origin, direction);
            var perKey = new Dictionary<string, (double Proximity, int CatId)>();

            foreach (var hit in allHits)
            {
                double prox = hit.Proximity;
                if (prox > MAX_SEARCH_DIST) continue;
                Reference rf = hit.GetReference();
                if (rf.ElementId == ignoreId) continue;
                double hitZ = rayZ + prox;
                if (Math.Abs(hitZ - searchCenterZ) > LEVEL_SEARCH_WINDOW) continue;

                string key = MakeKey(rf);
                if (!perKey.ContainsKey(key))
                {
                    int catId = GetCategoryId(doc, rf, key);
                    if (catId == (int)BuiltInCategory.OST_Walls) continue;
                    perKey[key] = (prox, catId);
                }
                else if (prox < perKey[key].Proximity)
                {
                    perKey[key] = (prox, perKey[key].CatId);
                }
            }

            foreach (var kv in perKey)
            {
                string key = kv.Key;
                double prox = kv.Value.Proximity;
                double hitZ = rayZ + prox;
                if (!votes.ContainsKey(key))
                    votes[key] = new VoteStats { Key = key, HitZ = hitZ, Proximity = prox, CatId = kv.Value.CatId, HitCount = 0 };
                votes[key].HitCount++;
                if (prox < votes[key].Proximity)
                {
                    votes[key].Proximity = prox;
                    votes[key].HitZ = hitZ;
                }
            }
        }

        private void AddNearest(ReferenceIntersector intersector, XYZ origin, XYZ direction,
            ElementId ignoreId, double rayZ, double searchCenterZ, Document doc,
            List<HitCandidate> results)
        {
            IList<ReferenceWithContext> allHits = intersector.Find(origin, direction);
            double bestProx = double.MaxValue;
            Reference bestRef = null;

            foreach (var hit in allHits)
            {
                double prox = hit.Proximity;
                if (prox > MAX_SEARCH_DIST || prox >= bestProx) continue;
                Reference rf = hit.GetReference();
                if (rf.ElementId == ignoreId) continue;
                double hitZ = rayZ - prox;
                if (Math.Abs(hitZ - searchCenterZ) > LEVEL_SEARCH_WINDOW) continue;
                bestProx = prox;
                bestRef = rf;
            }

            if (bestRef == null) return;
            string key = MakeKey(bestRef);
            results.Add(new HitCandidate { UniqueKey = key, HitZ = rayZ - bestProx, Proximity = bestProx });
        }

        private void AddNearestAndVote(ReferenceIntersector intersector, XYZ origin, XYZ direction,
            ElementId ignoreId, double rayZ, double searchCenterZ, Document doc,
            Dictionary<string, VoteStats> votes)
        {
            IList<ReferenceWithContext> allHits = intersector.Find(origin, direction);
            double bestProx = double.MaxValue;
            Reference bestRef = null;

            foreach (var hit in allHits)
            {
                double prox = hit.Proximity;
                if (prox > MAX_SEARCH_DIST || prox >= bestProx) continue;
                Reference rf = hit.GetReference();
                if (rf.ElementId == ignoreId) continue;
                double hitZ = rayZ - prox;
                if (Math.Abs(hitZ - searchCenterZ) > LEVEL_SEARCH_WINDOW) continue;
                bestProx = prox;
                bestRef = rf;
            }

            if (bestRef == null) return;
            string key = MakeKey(bestRef);
            double finalZ = rayZ - bestProx;
            if (!votes.ContainsKey(key))
                votes[key] = new VoteStats { Key = key, HitZ = finalZ, Proximity = bestProx, HitCount = 0 };
            votes[key].HitCount++;
            if (finalZ > votes[key].HitZ)
            {
                votes[key].HitZ = finalZ;
                votes[key].Proximity = bestProx;
            }
        }

        // ═══════════════════════════════════════════
        // HELPERS
        // ═══════════════════════════════════════════
        private static string MakeKey(Reference rf)
        {
            return rf.LinkedElementId == ElementId.InvalidElementId
                ? rf.ElementId.ToString()
                : $"{rf.ElementId}:{rf.LinkedElementId}";
        }

        private int GetCategoryId(Document doc, Reference rf, string key)
        {
            if (!_elemCache.ContainsKey(key))
            {
                Element e;
                if (rf.LinkedElementId != ElementId.InvalidElementId)
                {
                    var link = doc.GetElement(rf.ElementId) as RevitLinkInstance;
                    e = link?.GetLinkDocument()?.GetElement(rf.LinkedElementId);
                }
                else
                {
                    e = doc.GetElement(rf.ElementId);
                }
                _elemCache[key] = e;
            }
            return _elemCache[key]?.Category?.Id.IntegerValue ?? 0;
        }

        private string ResolveName(HitCandidate c, Document doc)
        {
            if (_elemCache != null && _elemCache.TryGetValue(c.UniqueKey, out Element e) && e != null)
                return $"{e.Category?.Name}: {e.Name}";
            return c.UniqueKey;
        }

        private static HitCandidate MakeCandidate(VoteStats v)
        {
            return new HitCandidate { UniqueKey = v.Key, HitZ = v.HitZ, Proximity = v.Proximity };
        }

        /// <summary>
        /// Weighted scoring cho TOP: Score = 0.6×Z + 0.4×Vote
        /// Áp dụng chung cho cả Sàn vs Sàn và Sàn vs Dầm.
        /// </summary>
        private static VoteStats SelectTopWinner(Dictionary<string, VoteStats> votes)
        {
            var candidates = votes.Values.ToList();
            if (candidates.Count == 1) return candidates[0];

            int maxVote = candidates.Max(c => c.HitCount);
            double maxZ = candidates.Max(c => c.HitZ);
            double minZ = candidates.Min(c => c.HitZ);
            double zRange = maxZ - minZ;

            // Cùng Z → fallback vote count
            if (zRange < 0.01)
            {
                return candidates.OrderByDescending(c => c.HitCount)
                    .ThenBy(c => c.Proximity).First();
            }

            VoteStats best = null;
            double bestScore = -1;
            foreach (var c in candidates)
            {
                double normVote = maxVote > 0 ? (double)c.HitCount / maxVote : 0;
                double normZ = (c.HitZ - minZ) / zRange;
                double score = W_ELEVATION * normZ + W_VOTE * normVote;
                if (score > bestScore) { bestScore = score; best = c; }
            }
            return best;
        }

        private double? GetSearchCenterZ(Wall wall, Document doc, bool isTop)
        {
            if (!isTop)
            {
                Parameter pBase = wall.get_Parameter(BuiltInParameter.WALL_BASE_CONSTRAINT);
                if (pBase != null && pBase.AsElementId() != ElementId.InvalidElementId)
                {
                    Level l = doc.GetElement(pBase.AsElementId()) as Level;
                    if (l != null) return l.Elevation;
                }
            }
            else
            {
                Parameter pTop = wall.get_Parameter(BuiltInParameter.WALL_HEIGHT_TYPE);
                if (pTop != null && pTop.AsElementId() != ElementId.InvalidElementId)
                {
                    Level l = doc.GetElement(pTop.AsElementId()) as Level;
                    if (l != null) return l.Elevation;
                }
                BoundingBoxXYZ bb = wall.get_BoundingBox(null);
                if (bb != null) return bb.Max.Z;
            }
            return null;
        }

        // --- Inner Classes ---
        private class ScoutResult { public bool IsUnanimous; public HitCandidate Winner; }
        private class HitCandidate { public string UniqueKey; public double HitZ; public double Proximity; }
        private class VoteStats { public string Key; public double HitZ; public double Proximity; public int CatId; public int HitCount; }
    }

    public class RayTraceResult
    {
        public double TargetElevation { get; set; }
        public string ScanMode { get; set; }
        public string TargetName { get; set; }
    }
}