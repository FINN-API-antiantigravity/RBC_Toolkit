using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace RBC.Revit.Services
{
    /// <summary>
    /// V9 — Multi-Pass: closed PolyLine boundary → global edge pairing → centerline.
    /// Lặp pairing cho đến khi hết cặp mới (max 10 passes).
    /// </summary>
    public class CadWallExtractorService
    {
        private readonly Document _doc;
        private Action _pumpEvents;
        private Func<bool> _isCancelled;

        private const double THICKNESS_TOLERANCE_MM = 5.0;
        private const double PARALLEL_ANGLE_TOL_DEG = 3.0;
        private const double MIN_EDGE_LENGTH_FEET = 20.0 / 304.8;
        private const double MIN_OVERLAP_RATIO = 0.05;
        private const int PUMP_INTERVAL = 200;
        private const int MAX_PASSES = 10;

        public CadWallExtractorService(Document doc, Action pumpEvents = null, Func<bool> isCancelled = null)
        {
            _doc = doc;
            _pumpEvents = pumpEvents;
            _isCancelled = isCancelled;
        }

        #region Entry Point — Multi-Pass

        /// <summary>
        /// Multi-Pass: extract boundaries → build edges → loop pairing.
        /// </summary>
        public List<CadWallInfo> ExtractWallSegments(
            ImportInstance cadLink, string targetLayer, List<WallType> selectedWallTypes,
            Action<string> onStatus = null)
        {
            onStatus?.Invoke("Đang tìm hatch boundaries...");
            _pumpEvents?.Invoke();

            var boundaries = ExtractClosedBoundaries(cadLink, targetLayer);
            if (boundaries.Count == 0 || Cancelled()) return new List<CadWallInfo>();

            onStatus?.Invoke($"Tìm thấy {boundaries.Count} boundaries. Đang lấy edges...");
            _pumpEvents?.Invoke();

            // Build ALL edges ONCE with stable Index
            var allEdges = new List<PolyEdge>();
            int edgeIdx = 0;
            foreach (var boundary in boundaries)
            {
                for (int i = 0; i < boundary.Count - 1; i++)
                {
                    XYZ s = boundary[i];
                    XYZ e = boundary[i + 1];
                    if (s.DistanceTo(e) >= MIN_EDGE_LENGTH_FEET)
                        allEdges.Add(new PolyEdge { Start = s, End = e, Index = edgeIdx++ });
                }
            }

            if (allEdges.Count == 0 || Cancelled()) return new List<CadWallInfo>();

            // === MULTI-PASS LOOP ===
            var allResults = new List<CadWallInfo>();
            var globalUsed = new HashSet<int>();
            int wallIdx = 0;

            for (int pass = 1; pass <= MAX_PASSES; pass++)
            {
                if (Cancelled()) break;

                var available = allEdges.Where(e => !globalUsed.Contains(e.Index)).ToList();
                if (available.Count < 2) break;

                onStatus?.Invoke($"Pass {pass}: {available.Count} edges còn lại...");
                _pumpEvents?.Invoke();

                var usedThisPass = new HashSet<int>();
                var pairs = FindWallPairsGlobal(available, selectedWallTypes, usedThisPass);

                var matched = pairs.Where(p => p.HasMatch).ToList();
                if (matched.Count == 0) break;

                foreach (var p in matched) p.Index = wallIdx++;
                allResults.AddRange(matched);
                foreach (int idx in usedThisPass) globalUsed.Add(idx);

                onStatus?.Invoke($"Pass {pass}: +{matched.Count} tường (tổng: {allResults.Count})");
                _pumpEvents?.Invoke();
            }

            int totalMatched = allResults.Count(w => w.HasMatch);
            onStatus?.Invoke($"Hoàn tất: {allResults.Count} wall segments ({totalMatched} khớp WallType)");
            return allResults;
        }

        #endregion

        #region Extract Closed Boundaries

        private List<List<XYZ>> ExtractClosedBoundaries(ImportInstance instance, string targetLayer)
        {
            var closedBoundaries = new List<List<XYZ>>();
            var looseLines = new List<Line>();
            string targetLower = targetLayer.ToLower();
            int count = 0;

            try
            {
                var opt = new Options { ComputeReferences = false, IncludeNonVisibleObjects = false };
                var geoElement = instance.get_Geometry(opt);
                if (geoElement == null) return closedBoundaries;

                foreach (GeometryObject geoObj in geoElement)
                {
                    if (Cancelled()) break;
                    if (geoObj is GeometryInstance geoInst)
                    {
                        var instanceGeo = geoInst.GetInstanceGeometry();
                        if (instanceGeo == null) continue;

                        foreach (GeometryObject innerObj in instanceGeo)
                        {
                            if (Cancelled()) break;
                            count++;
                            if (count % PUMP_INTERVAL == 0) _pumpEvents?.Invoke();

                            string layer = GetLayerName(innerObj);
                            if (string.IsNullOrEmpty(layer)) continue;
                            if (!IsLayerMatch(layer.ToLower(), targetLower)) continue;

                            if (innerObj is PolyLine poly)
                            {
                                var coords = poly.GetCoordinates();
                                if (coords.Count >= 4)
                                {
                                    var pts = coords.Select(p => new XYZ(p.X, p.Y, 0)).ToList();
                                    if (pts.First().DistanceTo(pts.Last()) < 5.0 / 304.8)
                                        closedBoundaries.Add(pts);
                                }
                            }
                            else if (innerObj is Line line)
                            {
                                XYZ s = new XYZ(line.GetEndPoint(0).X, line.GetEndPoint(0).Y, 0);
                                XYZ e = new XYZ(line.GetEndPoint(1).X, line.GetEndPoint(1).Y, 0);
                                if (!s.IsAlmostEqualTo(e, 0.001))
                                    looseLines.Add(Line.CreateBound(s, e));
                            }
                        }
                    }
                }
            }
            catch { }

            if (closedBoundaries.Count == 0 && looseLines.Count > 0)
                closedBoundaries.AddRange(BuildClosedLoopsFromLines(looseLines));

            return closedBoundaries;
        }

        private List<List<XYZ>> BuildClosedLoopsFromLines(List<Line> lines)
        {
            var loops = new List<List<XYZ>>();
            var used = new HashSet<int>();
            double tol = 5.0 / 304.8;

            for (int start = 0; start < lines.Count; start++)
            {
                if (used.Contains(start)) continue;
                var chain = new List<XYZ> { lines[start].GetEndPoint(0), lines[start].GetEndPoint(1) };
                var chainUsed = new HashSet<int> { start };
                bool foundNext = true;

                while (foundNext && chain.Count < 200)
                {
                    foundNext = false;
                    XYZ lastPt = chain.Last();

                    if (chain.Count >= 4 && lastPt.DistanceTo(chain[0]) < tol)
                    {
                        foreach (int u in chainUsed) used.Add(u);
                        loops.Add(chain);
                        break;
                    }

                    for (int j = 0; j < lines.Count; j++)
                    {
                        if (chainUsed.Contains(j) || used.Contains(j)) continue;
                        XYZ js = lines[j].GetEndPoint(0), je = lines[j].GetEndPoint(1);
                        if (lastPt.DistanceTo(js) < tol)
                        { chain.Add(je); chainUsed.Add(j); foundNext = true; break; }
                        else if (lastPt.DistanceTo(je) < tol)
                        { chain.Add(js); chainUsed.Add(j); foundNext = true; break; }
                    }
                }
            }
            return loops;
        }

        private bool IsLayerMatch(string layerLower, string targetLower)
        {
            return layerLower.Equals(targetLower) ||
                   layerLower.Contains(targetLower) ||
                   targetLower.Contains(layerLower);
        }

        #endregion

        #region Find Wall Pairs (V9 + used tracking)

        private List<CadWallInfo> FindWallPairsGlobal(
            List<PolyEdge> allEdges, List<WallType> wallTypes,
            HashSet<int> usedEdgeIndices)
        {
            double minCos = Math.Cos(PARALLEL_ANGLE_TOL_DEG * Math.PI / 180.0);
            var thicknesses = wallTypes.Select(wt => wt.Width * 304.8).ToList();

            var angleBuckets = new Dictionary<int, List<int>>();
            for (int i = 0; i < allEdges.Count; i++)
            {
                XYZ d = allEdges[i].Direction;
                double angle = Math.Atan2(d.Y, d.X) * 180.0 / Math.PI;
                if (angle < 0) angle += 180.0;
                int bk = (int)(angle / PARALLEL_ANGLE_TOL_DEG);
                if (!angleBuckets.ContainsKey(bk)) angleBuckets[bk] = new List<int>();
                angleBuckets[bk].Add(i);
            }

            var result = new List<CadWallInfo>();
            var localUsed = new HashSet<int>();
            int idx = 0;

            var sorted = Enumerable.Range(0, allEdges.Count)
                .OrderByDescending(i => allEdges[i].Length).ToList();

            foreach (int i in sorted)
            {
                if (Cancelled()) break;
                if (localUsed.Contains(i)) continue;

                XYZ dirI = allEdges[i].Direction;
                double angle = Math.Atan2(dirI.Y, dirI.X) * 180.0 / Math.PI;
                if (angle < 0) angle += 180.0;
                int bk = (int)(angle / PARALLEL_ANGLE_TOL_DEG);

                var cands = new List<int>();
                for (int db = -1; db <= 1; db++)
                    if (angleBuckets.ContainsKey(bk + db))
                        cands.AddRange(angleBuckets[bk + db]);

                int bestJ = -1;
                double bestScore = -1;

                foreach (int j in cands)
                {
                    if (j == i || localUsed.Contains(j)) continue;
                    if (Math.Abs(dirI.DotProduct(allEdges[j].Direction)) < minCos) continue;

                    double overlapR = OverlapRatio(allEdges[i], allEdges[j]);
                    if (overlapR < MIN_OVERLAP_RATIO) continue;

                    double dist = PerpDist(allEdges[i], allEdges[j]);
                    double mm = dist * 304.8;
                    if (mm < 50 || mm > 1000) continue;

                    double thickScore = 0.3;
                    foreach (double t in thicknesses)
                    {
                        if (Math.Abs(mm - t) <= THICKNESS_TOLERANCE_MM)
                        { thickScore = 1.0; break; }
                    }
                    double lenRatio = Math.Min(allEdges[i].Length, allEdges[j].Length) /
                                     Math.Max(allEdges[i].Length, allEdges[j].Length);
                    double score = lenRatio * 0.2 + overlapR * 0.3 + thickScore * 0.5;

                    if (score > bestScore) { bestScore = score; bestJ = j; }
                }

                if (bestJ >= 0)
                {
                    Line line1 = Line.CreateBound(allEdges[i].Start, allEdges[i].End);
                    Line line2 = Line.CreateBound(allEdges[bestJ].Start, allEdges[bestJ].End);
                    double tFeet = PerpDist(allEdges[i], allEdges[bestJ]);

                    result.Add(new CadWallInfo
                    {
                        Index = idx++,
                        Line1 = line1,
                        Line2 = line2,
                        ThicknessMm = tFeet * 304.8,
                        MatchedWallType = FindMatch(tFeet * 304.8, wallTypes)
                    });

                    localUsed.Add(i);
                    localUsed.Add(bestJ);
                    usedEdgeIndices.Add(allEdges[i].Index);
                    usedEdgeIndices.Add(allEdges[bestJ].Index);
                }
            }

            return result;
        }

        #endregion

        #region Geometry Helpers

        private double PerpDist(PolyEdge a, PolyEdge b)
        {
            XYZ dir = a.Direction;
            XYZ normal = new XYZ(-dir.Y, dir.X, 0);
            return Math.Abs((b.Start - a.Start).DotProduct(normal));
        }

        private double OverlapRatio(PolyEdge a, PolyEdge b)
        {
            XYZ dir = a.Direction;
            double a0 = a.Start.DotProduct(dir), a1 = a.End.DotProduct(dir);
            if (a0 > a1) { double t = a0; a0 = a1; a1 = t; }
            double b0 = b.Start.DotProduct(dir), b1 = b.End.DotProduct(dir);
            if (b0 > b1) { double t = b0; b0 = b1; b1 = t; }
            double ov = Math.Min(a1, b1) - Math.Max(a0, b0);
            if (ov <= 0) return 0;
            double shorter = Math.Min(a1 - a0, b1 - b0);
            return shorter > 0 ? ov / shorter : 0;
        }

        private WallType FindMatch(double tMm, List<WallType> types)
        {
            foreach (var wt in types)
                if (Math.Abs(wt.Width * 304.8 - tMm) <= THICKNESS_TOLERANCE_MM) return wt;
            return null;
        }

        private class PolyEdge
        {
            public XYZ Start, End;
            public int Index;
            public double Length => Start.DistanceTo(End);
            public XYZ Direction
            {
                get
                {
                    XYZ d = (End - Start).Normalize();
                    if (d.X < -0.001 || (Math.Abs(d.X) < 0.001 && d.Y < 0)) d = -d;
                    return d;
                }
            }
        }

        #endregion

        #region Layer Detection

        public string GetLayerFromPick(Reference pickedRef)
        {
            try
            {
                var inst = _doc.GetElement(pickedRef.ElementId) as ImportInstance;
                if (inst == null) return null;
                XYZ pt = pickedRef.GlobalPoint;
                if (pt == null) return null;

                var opt = new Options { ComputeReferences = true };
                var geo = inst.get_Geometry(opt);
                if (geo == null) return null;

                double minDist = double.MaxValue;
                string closest = null;
                int count = 0;

                foreach (GeometryObject obj in geo)
                {
                    if (obj is GeometryInstance gi)
                    {
                        var instGeo = gi.GetInstanceGeometry();
                        if (instGeo == null) continue;
                        foreach (GeometryObject inner in instGeo)
                        {
                            count++;
                            if (count % 500 == 0) _pumpEvents?.Invoke();
                            if (count > 50000) break;

                            string layer = GetLayerName(inner);
                            if (string.IsNullOrEmpty(layer) || layer.StartsWith("Defpoints")) continue;
                            double d = DistToGeo(inner, pt);
                            if (d < minDist) { minDist = d; closest = layer; }
                        }
                    }
                }
                return minDist < 3.0 ? closest : null;
            }
            catch { return null; }
        }

        public ImportInstance GetPickedCadLink(Reference pickedRef)
            => _doc.GetElement(pickedRef.ElementId) as ImportInstance;

        private double DistToGeo(GeometryObject obj, XYZ pt)
        {
            try
            {
                if (obj is Line l) return DistPtSeg(pt, l.GetEndPoint(0), l.GetEndPoint(1));
                if (obj is PolyLine pl)
                {
                    var c = pl.GetCoordinates();
                    double min = double.MaxValue;
                    for (int i = 0; i < c.Count - 1; i++)
                        min = Math.Min(min, DistPtSeg(pt, c[i], c[i + 1]));
                    return min;
                }
                if (obj is Curve cv && cv.IsBound)
                    return DistPtSeg(pt, cv.GetEndPoint(0), cv.GetEndPoint(1));
            }
            catch { }
            return double.MaxValue;
        }

        private double DistPtSeg(XYZ p, XYZ a, XYZ b)
        {
            XYZ v = b - a, w = p - a;
            double c1 = w.DotProduct(v);
            if (c1 <= 0) return p.DistanceTo(a);
            double c2 = v.DotProduct(v);
            if (c2 <= c1) return p.DistanceTo(b);
            return p.DistanceTo(a + (c1 / c2) * v);
        }

        private string GetLayerName(GeometryObject obj)
        {
            try
            {
                if (obj.GraphicsStyleId != ElementId.InvalidElementId)
                    return (_doc.GetElement(obj.GraphicsStyleId) as GraphicsStyle)?.GraphicsStyleCategory?.Name;
            }
            catch { }
            return null;
        }

        public List<string> GetAllLayers(List<ImportInstance> cadLinks)
        {
            var layers = new HashSet<string>();
            foreach (var inst in cadLinks)
            {
                try
                {
                    var geo = inst.get_Geometry(new Options());
                    if (geo != null) CollectLayers(geo, layers);
                }
                catch { }
            }
            return layers.Where(l => !string.IsNullOrEmpty(l) && !l.StartsWith("Defpoints"))
                         .OrderBy(l => l).ToList();
        }

        private void CollectLayers(GeometryElement geo, HashSet<string> layers)
        {
            foreach (GeometryObject obj in geo)
            {
                if (obj is GeometryInstance gi)
                {
                    var sym = gi.GetSymbolGeometry();
                    if (sym != null) CollectLayers(sym, layers);
                }
                else
                {
                    string l = GetLayerName(obj);
                    if (!string.IsNullOrEmpty(l)) layers.Add(l);
                }
            }
        }

        #endregion

        private bool Cancelled() => _isCancelled?.Invoke() ?? false;

        #region Types

        public class CadWallInfo
        {
            public int Index { get; set; }
            public Line Line1 { get; set; }
            public Line Line2 { get; set; }
            public double ThicknessMm { get; set; }
            public WallType MatchedWallType { get; set; }
            public bool HasMatch => MatchedWallType != null;

            public Line CenterLine
            {
                get
                {
                    try
                    {
                        XYZ dir1 = (Line1.GetEndPoint(1) - Line1.GetEndPoint(0)).Normalize();
                        if (dir1.X < -0.001 || (Math.Abs(dir1.X) < 0.001 && dir1.Y < 0)) dir1 = -dir1;

                        XYZ origin = Line1.GetEndPoint(0);
                        double l1s = 0;
                        double l1e = (Line1.GetEndPoint(1) - origin).DotProduct(dir1);
                        double l2s = (Line2.GetEndPoint(0) - origin).DotProduct(dir1);
                        double l2e = (Line2.GetEndPoint(1) - origin).DotProduct(dir1);

                        double min1 = Math.Min(l1s, l1e), max1 = Math.Max(l1s, l1e);
                        double min2 = Math.Min(l2s, l2e), max2 = Math.Max(l2s, l2e);

                        double overlapStart = Math.Max(min1, min2);
                        double overlapEnd = Math.Min(max1, max2);
                        if (overlapEnd - overlapStart < 0.001) return null;

                        XYZ normal = new XYZ(-dir1.Y, dir1.X, 0);
                        XYZ diff = Line2.GetEndPoint(0) - Line1.GetEndPoint(0);
                        double perpDist = diff.DotProduct(normal);
                        XYZ halfOffset = normal * (perpDist / 2.0);

                        XYZ cs = origin + dir1 * overlapStart + halfOffset;
                        XYZ ce = origin + dir1 * overlapEnd + halfOffset;

                        if (cs.IsAlmostEqualTo(ce, 0.001)) return null;
                        return Line.CreateBound(new XYZ(cs.X, cs.Y, 0), new XYZ(ce.X, ce.Y, 0));
                    }
                    catch { return null; }
                }
            }
        }

        #endregion
    }
}
