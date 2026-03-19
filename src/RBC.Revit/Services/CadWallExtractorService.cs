using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace RBC.Revit.Services
{
    /// <summary>
    /// V12 — Sniper & Smart Corner Engine.
    /// Fix: ghost walls (Point-In-Polygon), centerline shift (True-Midpoint),
    /// missing L-shape corners (Smart Corner Extension).
    /// </summary>
    public class CadWallExtractorService
    {
        private readonly Document _doc;
        private Action _pumpEvents;
        private Func<bool> _isCancelled;

        private const double THICKNESS_TOLERANCE_MM = 15.0;
        private const double PARALLEL_ANGLE_TOL_DEG = 3.0;
        private const double MIN_EDGE_LENGTH_FEET = 10.0 / 304.8;   // 10mm
        private const double MIN_OVERLAP_FEET = 3.0 / 304.8;       // V11: 10→3mm (bắt junction walls)
        private const double MIN_PERP_DIST_MM = 30.0;
        private const double MAX_PERP_DIST_MM = 1500.0;
        private const double COLLINEAR_LATERAL_TOL_FEET = 10.0 / 304.8; // V11: Siết 15→10mm
        private const double MERGE_GAP_FEET = 5.0 / 304.8;          // V11: Siết 50→5mm (chấm dứt trám khe)
        private const double MIN_WALL_LENGTH_FEET = 10.0 / 304.8;   // V11: Hạ 20→10mm (giữ tường ngắn)
        private const int PUMP_INTERVAL = 200;

        public CadWallExtractorService(Document doc, Action pumpEvents = null, Func<bool> isCancelled = null)
        {
            _doc = doc;
            _pumpEvents = pumpEvents;
            _isCancelled = isCancelled;
        }

        #region Entry Point — V10 Omni-Projection

        /// <summary>
        /// V10: Extract boundaries → build edges → omni-projection → collinear merge.
        /// </summary>
        public List<CadWallInfo> ExtractWallSegments(
            ImportInstance cadLink, string targetLayer, List<WallType> selectedWallTypes,
            Action<string> onStatus = null)
        {
            // === DEBUG LOG ===
            var dbg = new List<string>();
            dbg.Add($"=== V10 DEBUG LOG === {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            dbg.Add($"Layer: {targetLayer}");
            dbg.Add($"WallTypes: {string.Join(", ", selectedWallTypes.Select(wt => $"{wt.Name}({Math.Round(wt.Width * 304.8)}mm)"))}");
            dbg.Add($"MIN_EDGE_LENGTH: {MIN_EDGE_LENGTH_FEET * 304.8:F1}mm");
            dbg.Add($"PERP_DIST: {MIN_PERP_DIST_MM}-{MAX_PERP_DIST_MM}mm");
            dbg.Add($"MERGE_GAP: {MERGE_GAP_FEET * 304.8:F1}mm");
            dbg.Add("");

            onStatus?.Invoke("Đang tìm hatch boundaries...");
            _pumpEvents?.Invoke();

            var boundaries = ExtractClosedBoundaries(cadLink, targetLayer);
            if (boundaries.Count == 0 || Cancelled()) return new List<CadWallInfo>();

            // DEBUG: Boundary stats
            int totalPts = boundaries.Sum(b => b.Count);
            dbg.Add($"[STAGE 1] BOUNDARIES: {boundaries.Count} boundaries, {totalPts} points total");
            var sizeGroups = boundaries.GroupBy(b => b.Count < 6 ? "tiny(<6pts)" : b.Count < 10 ? "small(6-9)" : "normal(10+)");
            foreach (var g in sizeGroups) dbg.Add($"  {g.Key}: {g.Count()} boundaries");
            dbg.Add("");

            onStatus?.Invoke($"Tìm thấy {boundaries.Count} boundaries ({totalPts} points). Đang phân rã thành edges...");
            _pumpEvents?.Invoke();

            // V11: Build edges with BoundaryIndex
            var allEdges = new List<PolyEdge>();
            int edgeIdx = 0;
            int filteredShort = 0;
            int totalRawEdges = 0;
            var filteredLengths = new List<double>();
            int bIdx = 0;
            foreach (var boundary in boundaries)
            {
                for (int i = 0; i < boundary.Count - 1; i++)
                {
                    XYZ s = boundary[i];
                    XYZ e = boundary[i + 1];
                    totalRawEdges++;
                    double len = s.DistanceTo(e);
                    if (len >= MIN_EDGE_LENGTH_FEET)
                        allEdges.Add(new PolyEdge { Start = s, End = e, Index = edgeIdx++, BoundaryIndex = bIdx });
                    else
                    {
                        filteredShort++;
                        filteredLengths.Add(len * 304.8);
                    }
                }
                bIdx++;
            }

            // DEBUG: Edge stats
            dbg.Add($"[STAGE 2] EDGES: {totalRawEdges} raw → {allEdges.Count} kept, {filteredShort} filtered (<{MIN_EDGE_LENGTH_FEET * 304.8:F1}mm)");
            if (filteredLengths.Count > 0)
            {
                dbg.Add($"  Filtered edge lengths: min={filteredLengths.Min():F1}mm, max={filteredLengths.Max():F1}mm, avg={filteredLengths.Average():F1}mm");
            }
            var edgeLenBuckets = allEdges.GroupBy(e => e.Length * 304.8 < 50 ? "<50mm" : e.Length * 304.8 < 200 ? "50-200mm" : e.Length * 304.8 < 1000 ? "200-1000mm" : ">1000mm");
            foreach (var g in edgeLenBuckets.OrderBy(g => g.Key)) dbg.Add($"  Kept edges {g.Key}: {g.Count()}");
            dbg.Add("");

            if (allEdges.Count == 0 || Cancelled()) return new List<CadWallInfo>();

            onStatus?.Invoke($"Quét rọi đa điểm (Omni-Projection) trên {allEdges.Count} edges...");
            _pumpEvents?.Invoke();

            var rawCenterlines = GenerateRawCenterlines(allEdges, selectedWallTypes, boundaries, onStatus, dbg);
            if (Cancelled()) return new List<CadWallInfo>();

            // DEBUG: Raw centerlines
            dbg.Add($"[STAGE 3] RAW CENTERLINES: {rawCenterlines.Count}");
            var typeGroups = rawCenterlines.GroupBy(r => r.MatchedWallType.Name);
            foreach (var g in typeGroups) dbg.Add($"  {g.Key}: {g.Count()} raw segments");
            dbg.Add("");

            onStatus?.Invoke($"Nung chảy {rawCenterlines.Count} đoạn thô (Collinear Merge)...");
            _pumpEvents?.Invoke();

            var mergedWalls = MergeCollinearWalls(rawCenterlines);

            for (int i = 0; i < mergedWalls.Count; i++) mergedWalls[i].Index = i;

            int totalMatched = mergedWalls.Count(w => w.HasMatch);

            // DEBUG: Merge stats
            dbg.Add($"[STAGE 4] AFTER MERGE: {mergedWalls.Count} wall segments ({totalMatched} matched)");
            dbg.Add($"  Merge ratio: {rawCenterlines.Count} → {mergedWalls.Count} ({rawCenterlines.Count - mergedWalls.Count} merged away)");
            var mergedTypeGroups = mergedWalls.GroupBy(w => w.MatchedWallType?.Name ?? "none");
            foreach (var g in mergedTypeGroups) dbg.Add($"  {g.Key}: {g.Count()} final walls");
            dbg.Add("");
            dbg.Add($"=== SUMMARY: {boundaries.Count} boundaries → {allEdges.Count} edges → {rawCenterlines.Count} raw → {mergedWalls.Count} final ===");

            // Write debug log
            try
            {
                string logPath = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    "V10_Debug_Log.txt");
                System.IO.File.WriteAllText(logPath, string.Join(Environment.NewLine, dbg));
            }
            catch { }

            onStatus?.Invoke($"Hoàn tất V10: {mergedWalls.Count} wall segments ({totalMatched} khớp WallType)");
            return mergedWalls;
        }

        #endregion

        #region Extract Closed Boundaries

        private List<List<XYZ>> ExtractClosedBoundaries(ImportInstance instance, string targetLayer)
        {
            var closedBoundaries = new List<List<XYZ>>();
            var looseLines = new List<Line>();
            string targetLower = targetLayer.ToLower();
            int count = 0;

            // V11 DIAGNOSTIC: Scan toàn bộ geometry
            var diag = new List<string>();
            diag.Add($"=== CAD GEOMETRY DIAGNOSTIC === {DateTime.Now:HH:mm:ss}");
            diag.Add($"Target layer: {targetLayer}");
            diag.Add("");

            int totalGeoObjects = 0;
            int matchedLayer = 0;
            int polyLineClosed = 0, polyLineOpen = 0, polyLineSmall = 0;
            int lineCount = 0, curveCount = 0, solidCount = 0, otherCount = 0;
            int solidFacesExtracted = 0;
            var layerCounts = new Dictionary<string, int>();
            var geoTypeCounts = new Dictionary<string, int>();

            try
            {
                var opt = new Options { ComputeReferences = false, IncludeNonVisibleObjects = false };
                var geoElement = instance.get_Geometry(opt);
                if (geoElement == null) return closedBoundaries;

                // Diagnostic scan + extraction in one pass
                ProcessGeometryElementWithDiag(geoElement, targetLower, closedBoundaries, looseLines,
                    ref count, ref totalGeoObjects, ref matchedLayer,
                    ref polyLineClosed, ref polyLineOpen, ref polyLineSmall,
                    ref lineCount, ref curveCount, ref solidCount, ref solidFacesExtracted, ref otherCount,
                    layerCounts, geoTypeCounts);
            }
            catch (Exception ex) { diag.Add($"ERROR: {ex.Message}"); }

            // Fix #1: LUÔN process loose Lines
            int loopsBefore = closedBoundaries.Count;
            if (looseLines.Count > 0)
                closedBoundaries.AddRange(BuildClosedLoopsFromLines(looseLines));
            int loopsFromLines = closedBoundaries.Count - loopsBefore;

            // Write diagnostic
            diag.Add($"[GEOMETRY SCAN]");
            diag.Add($"  Total geometry objects scanned: {totalGeoObjects}");
            diag.Add($"  Objects on target layer: {matchedLayer}");
            diag.Add("");
            diag.Add($"[GEOMETRY TYPES ON TARGET LAYER]");
            diag.Add($"  PolyLine (closed, >=4pts): {polyLineClosed} → became boundaries");
            diag.Add($"  PolyLine (open / not closed): {polyLineOpen}");
            diag.Add($"  PolyLine (too small, <4pts): {polyLineSmall}");
            diag.Add($"  Line: {lineCount} → went to looseLines");
            diag.Add($"  Curve/Arc: {curveCount} → tessellated to looseLines");
            diag.Add($"  Solid: {solidCount} (faces extracted: {solidFacesExtracted})");
            diag.Add($"  Other types: {otherCount}");
            diag.Add("");
            diag.Add($"[BOUNDARY RESULTS]");
            diag.Add($"  From PolyLine: {polyLineClosed}");
            diag.Add($"  From Solid faces: {solidFacesExtracted}");
            diag.Add($"  From loose Lines chaining: {loopsFromLines} (from {looseLines.Count} loose lines)");
            diag.Add($"  TOTAL BOUNDARIES: {closedBoundaries.Count}");
            diag.Add("");

            // Top 20 layers
            diag.Add($"[ALL LAYERS FOUND] ({layerCounts.Count} unique layers)");
            foreach (var kv in layerCounts.OrderByDescending(x => x.Value).Take(20))
                diag.Add($"  {(kv.Key.ToLower().Contains(targetLower) ? "✅" : "  ")} \"{kv.Key}\": {kv.Value} objects");
            diag.Add("");

            // All geometry types
            diag.Add($"[ALL GEOMETRY TYPES]");
            foreach (var kv in geoTypeCounts.OrderByDescending(x => x.Value))
                diag.Add($"  {kv.Key}: {kv.Value}");
            diag.Add("");

            // Sample boundaries (first 5)
            diag.Add($"[SAMPLE BOUNDARIES] (first 5 of {closedBoundaries.Count})");
            for (int b = 0; b < Math.Min(5, closedBoundaries.Count); b++)
            {
                var bnd = closedBoundaries[b];
                double minX = bnd.Min(p => p.X) * 304.8, maxX = bnd.Max(p => p.X) * 304.8;
                double minY = bnd.Min(p => p.Y) * 304.8, maxY = bnd.Max(p => p.Y) * 304.8;
                diag.Add($"  Boundary[{b}]: {bnd.Count} pts, bbox={maxX - minX:F0}x{maxY - minY:F0}mm");
            }

            try
            {
                string diagPath = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    "V11_CAD_Diagnostic.txt");
                System.IO.File.WriteAllText(diagPath, string.Join(Environment.NewLine, diag));
            }
            catch { }

            return closedBoundaries;
        }

        /// <summary>
        /// Combined extraction + diagnostic scan — single pass over all geometry.
        /// </summary>
        private void ProcessGeometryElementWithDiag(GeometryElement geoElement, string targetLower,
            List<List<XYZ>> closedBoundaries, List<Line> looseLines,
            ref int count, ref int totalGeo, ref int matched,
            ref int plClosed, ref int plOpen, ref int plSmall,
            ref int lnCount, ref int cvCount, ref int sdCount, ref int sdFaces, ref int otherCount,
            Dictionary<string, int> layerCounts, Dictionary<string, int> typeCounts, int depth = 0)
        {
            if (depth > 5) return;

            foreach (GeometryObject geoObj in geoElement)
            {
                if (Cancelled()) break;

                if (geoObj is GeometryInstance geoInst)
                {
                    var instanceGeo = geoInst.GetInstanceGeometry();
                    if (instanceGeo == null) continue;
                    ProcessGeometryElementWithDiag(instanceGeo, targetLower, closedBoundaries, looseLines,
                        ref count, ref totalGeo, ref matched,
                        ref plClosed, ref plOpen, ref plSmall,
                        ref lnCount, ref cvCount, ref sdCount, ref sdFaces, ref otherCount,
                        layerCounts, typeCounts, depth + 1);
                }
                else
                {
                    totalGeo++;
                    count++;
                    if (count % PUMP_INTERVAL == 0) _pumpEvents?.Invoke();

                    // Track geometry type
                    string typeName = geoObj.GetType().Name;
                    if (!typeCounts.ContainsKey(typeName)) typeCounts[typeName] = 0;
                    typeCounts[typeName]++;

                    // Track layer
                    string layer = GetLayerName(geoObj);
                    if (!string.IsNullOrEmpty(layer))
                    {
                        if (!layerCounts.ContainsKey(layer)) layerCounts[layer] = 0;
                        layerCounts[layer]++;
                    }

                    if (string.IsNullOrEmpty(layer)) continue;
                    if (!IsLayerMatch(layer.ToLower(), targetLower)) continue;
                    matched++;

                    if (geoObj is PolyLine poly)
                    {
                        var coords = poly.GetCoordinates();
                        if (coords.Count >= 4)
                        {
                            var pts = coords.Select(p => new XYZ(p.X, p.Y, 0)).ToList();
                            if (pts.First().DistanceTo(pts.Last()) < 5.0 / 304.8)
                            {
                                closedBoundaries.Add(pts);
                                plClosed++;
                            }
                            else
                                plOpen++;
                        }
                        else
                            plSmall++;
                    }
                    else if (geoObj is Line line)
                    {
                        lnCount++;
                        XYZ s = new XYZ(line.GetEndPoint(0).X, line.GetEndPoint(0).Y, 0);
                        XYZ e = new XYZ(line.GetEndPoint(1).X, line.GetEndPoint(1).Y, 0);
                        if (!s.IsAlmostEqualTo(e, 0.001))
                            looseLines.Add(Line.CreateBound(s, e));
                    }
                    else if (geoObj is Curve curve && curve.IsBound)
                    {
                        cvCount++;
                        try
                        {
                            var pts = curve.Tessellate();
                            for (int i = 0; i < pts.Count - 1; i++)
                            {
                                XYZ s = new XYZ(pts[i].X, pts[i].Y, 0);
                                XYZ e = new XYZ(pts[i + 1].X, pts[i + 1].Y, 0);
                                if (!s.IsAlmostEqualTo(e, 0.001))
                                    looseLines.Add(Line.CreateBound(s, e));
                            }
                        }
                        catch { }
                    }
                    else if (geoObj is Solid solid && solid.Faces.Size > 0)
                    {
                        sdCount++;
                        try
                        {
                            foreach (Face face in solid.Faces)
                            {
                                if (face is PlanarFace pf && Math.Abs(pf.FaceNormal.Z) > 0.9)
                                {
                                    foreach (EdgeArray edgeLoop in face.EdgeLoops)
                                    {
                                        var pts = new List<XYZ>();
                                        foreach (Edge edge in edgeLoop)
                                        {
                                            var curvePts = edge.Tessellate();
                                            for (int i = 0; i < curvePts.Count - 1; i++)
                                            {
                                                XYZ pt = new XYZ(curvePts[i].X, curvePts[i].Y, 0);
                                                if (pts.Count == 0 || !pts.Last().IsAlmostEqualTo(pt, 0.001))
                                                    pts.Add(pt);
                                            }
                                        }
                                        if (pts.Count >= 3)
                                        {
                                            if (!pts.First().IsAlmostEqualTo(pts.Last(), 0.001))
                                                pts.Add(pts.First());
                                            closedBoundaries.Add(pts);
                                            sdFaces++;
                                        }
                                    }
                                }
                            }
                        }
                        catch { }
                    }
                    else
                    {
                        otherCount++;
                    }
                }
            }
        }

        /// <summary>
        /// Fix #2: Recursive traversal — xử lý nested GeometryInstance (block-trong-block).
        /// </summary>
        private void ProcessGeometryElement(GeometryElement geoElement, string targetLower,
            List<List<XYZ>> closedBoundaries, List<Line> looseLines, ref int count, int depth = 0)
        {
            if (depth > 5) return; // Safety: tránh infinite recursion

            foreach (GeometryObject geoObj in geoElement)
            {
                if (Cancelled()) break;

                if (geoObj is GeometryInstance geoInst)
                {
                    var instanceGeo = geoInst.GetInstanceGeometry();
                    if (instanceGeo == null) continue;

                    // Recursive: nếu bên trong còn GeometryInstance, đào sâu tiếp
                    ProcessGeometryElement(instanceGeo, targetLower, closedBoundaries, looseLines, ref count, depth + 1);
                }
                else
                {
                    count++;
                    if (count % PUMP_INTERVAL == 0) _pumpEvents?.Invoke();

                    string layer = GetLayerName(geoObj);
                    if (string.IsNullOrEmpty(layer)) continue;
                    if (!IsLayerMatch(layer.ToLower(), targetLower)) continue;

                    if (geoObj is PolyLine poly)
                    {
                        var coords = poly.GetCoordinates();
                        if (coords.Count >= 4)
                        {
                            var pts = coords.Select(p => new XYZ(p.X, p.Y, 0)).ToList();
                            if (pts.First().DistanceTo(pts.Last()) < 5.0 / 304.8)
                                closedBoundaries.Add(pts);
                        }
                    }
                    else if (geoObj is Line line)
                    {
                        XYZ s = new XYZ(line.GetEndPoint(0).X, line.GetEndPoint(0).Y, 0);
                        XYZ e = new XYZ(line.GetEndPoint(1).X, line.GetEndPoint(1).Y, 0);
                        if (!s.IsAlmostEqualTo(e, 0.001))
                            looseLines.Add(Line.CreateBound(s, e));
                    }
                    else if (geoObj is Curve curve && curve.IsBound)
                    {
                        try
                        {
                            var pts = curve.Tessellate();
                            for (int i = 0; i < pts.Count - 1; i++)
                            {
                                XYZ s = new XYZ(pts[i].X, pts[i].Y, 0);
                                XYZ e = new XYZ(pts[i + 1].X, pts[i + 1].Y, 0);
                                if (!s.IsAlmostEqualTo(e, 0.001))
                                    looseLines.Add(Line.CreateBound(s, e));
                            }
                        }
                        catch { }
                    }
                    // V11: Đọc Hatch dạng Solid (Filled Region trong CAD)
                    else if (geoObj is Solid solid && solid.Faces.Size > 0)
                    {
                        try
                        {
                            foreach (Face face in solid.Faces)
                            {
                                if (face is PlanarFace pf && Math.Abs(pf.FaceNormal.Z) > 0.9)
                                {
                                    foreach (EdgeArray edgeLoop in face.EdgeLoops)
                                    {
                                        var pts = new List<XYZ>();
                                        foreach (Edge edge in edgeLoop)
                                        {
                                            var curvePts = edge.Tessellate();
                                            for (int i = 0; i < curvePts.Count - 1; i++)
                                            {
                                                XYZ pt = new XYZ(curvePts[i].X, curvePts[i].Y, 0);
                                                if (pts.Count == 0 || !pts.Last().IsAlmostEqualTo(pt, 0.001))
                                                    pts.Add(pt);
                                            }
                                        }
                                        if (pts.Count >= 3)
                                        {
                                            if (!pts.First().IsAlmostEqualTo(pts.Last(), 0.001))
                                                pts.Add(pts.First());
                                            closedBoundaries.Add(pts);
                                        }
                                    }
                                }
                            }
                        }
                        catch { }
                    }
                }
            }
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

        #region V10: Omni-Projection — Rọi đa điểm

        /// <summary>
        /// Mỗi edge rọi sang TẤT CẢ edge song song đối diện (không khóa 1-to-1).
        /// </summary>
        private List<CadWallInfo> GenerateRawCenterlines(
            List<PolyEdge> allEdges, List<WallType> wallTypes, List<List<XYZ>> boundaries,
            Action<string> onStatus = null, List<string> dbg = null)
        {
            var rawResults = new List<CadWallInfo>();
            double minCos = Math.Cos(PARALLEL_ANGLE_TOL_DEG * Math.PI / 180.0);

            // DEBUG: rejection counters
            int rejParallel = 0, rejPerpDist = 0, rejNoType = 0, rejOverlap = 0, totalPairs = 0;

            // Angle bucketing để tối ưu O(N*k)
            int numBuckets = (int)(180.0 / PARALLEL_ANGLE_TOL_DEG) + 1;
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

            // DEBUG: track perpDist distribution of rejected pairs
            var unmatchedDists = new List<double>();

            for (int i = 0; i < allEdges.Count; i++)
            {
                if (Cancelled()) break;
                if (i % PUMP_INTERVAL == 0)
                {
                    onStatus?.Invoke($"Omni-Projection: edge {i + 1}/{allEdges.Count} ({rawResults.Count} raw pairs)...");
                    _pumpEvents?.Invoke();
                }

                PolyEdge edgeI = allEdges[i];
                double angleI = Math.Atan2(edgeI.Direction.Y, edgeI.Direction.X) * 180.0 / Math.PI;
                if (angleI < 0) angleI += 180.0;
                int bk = (int)(angleI / PARALLEL_ANGLE_TOL_DEG);

                var cands = new List<int>();
                for (int db = -1; db <= 1; db++)
                {
                    int targetBk = bk + db;
                    if (targetBk < 0) targetBk += numBuckets;
                    else if (targetBk >= numBuckets) targetBk -= numBuckets;
                    if (angleBuckets.ContainsKey(targetBk))
                        cands.AddRange(angleBuckets[targetBk]);
                }

                foreach (int j in cands)
                {
                    if (j <= i) continue;
                    PolyEdge edgeJ = allEdges[j];

                    totalPairs++;

                    if (Math.Abs(edgeI.Direction.DotProduct(edgeJ.Direction)) < minCos) { rejParallel++; continue; }

                    double distFeet = PerpDist(edgeI, edgeJ);
                    double mm = distFeet * 304.8;
                    if (mm < MIN_PERP_DIST_MM || mm > MAX_PERP_DIST_MM) { rejPerpDist++; continue; }

                    WallType matchedType = FindMatch(mm, wallTypes);
                    if (matchedType == null) { rejNoType++; unmatchedDists.Add(mm); continue; }

                    Line overlapLine = GetOverlapCenterline(edgeI, edgeJ, mm, boundaries);
                    if (overlapLine == null) { rejOverlap++; continue; }

                    rawResults.Add(new CadWallInfo
                    {
                        CenterLine = overlapLine,
                        ThicknessMm = mm,
                        MatchedWallType = matchedType
                    });
                }
            }

            // DEBUG: Omni-Projection stats
            if (dbg != null)
            {
                dbg.Add($"[STAGE 3 DETAIL] Omni-Projection rejection breakdown:");
                dbg.Add($"  Total candidate pairs checked: {totalPairs}");
                dbg.Add($"  ✅ Accepted (raw pairs): {rawResults.Count}");
                dbg.Add($"  ❌ Rejected not-parallel: {rejParallel}");
                dbg.Add($"  ❌ Rejected perpDist out-of-range: {rejPerpDist}");
                dbg.Add($"  ❌ Rejected no WallType match: {rejNoType}");
                dbg.Add($"  ❌ Rejected no/short overlap: {rejOverlap}");
                if (unmatchedDists.Count > 0)
                {
                    var distBuckets = unmatchedDists.GroupBy(d => d < 50 ? "<50mm" : d < 100 ? "50-100" : d < 200 ? "100-200" : d < 500 ? "200-500" : ">500mm");
                    dbg.Add($"  Unmatched perpDist distribution ({unmatchedDists.Count} pairs):");
                    foreach (var g in distBuckets.OrderBy(g => g.Key))
                        dbg.Add($"    {g.Key}: {g.Count()} pairs");
                }
                dbg.Add("");
            }

            return rawResults;
        }

        /// <summary>
        /// V12: True-Centerline + Smart Corner Extension + Ghost Wall filter.
        /// Uses absolute midpoint math (projects onto both edges), extends at L-corners,
        /// and rejects ghost walls via Point-In-Polygon ray-cast.
        /// </summary>
        private Line GetOverlapCenterline(PolyEdge a, PolyEdge b, double thicknessMm, List<List<XYZ>> boundaries)
        {
            try
            {
                XYZ dirA = a.Direction;
                XYZ originA = a.Start;

                // 1. OVERLAP — use DotProduct+swap (safe with canonical direction)
                double a0 = 0;
                double a1 = (a.End - originA).DotProduct(dirA);
                if (a0 > a1) { double tmp = a0; a0 = a1; a1 = tmp; }

                double b0 = (b.Start - originA).DotProduct(dirA);
                double b1 = (b.End - originA).DotProduct(dirA);
                double bMin = Math.Min(b0, b1), bMax = Math.Max(b0, b1);

                double overlapStart = Math.Max(a0, bMin);
                double overlapEnd = Math.Min(a1, bMax);

                if (overlapEnd - overlapStart < MIN_OVERLAP_FEET) return null;

                // 2. TRUE MIDPOINT (fix shifted walls)
                // Project overlap endpoints onto BOTH edges, then average
                XYZ pA_start = originA + dirA * overlapStart;
                XYZ pA_end = originA + dirA * overlapEnd;

                XYZ dirB = b.Direction;
                XYZ pB_start = b.Start + dirB * (pA_start - b.Start).DotProduct(dirB);
                XYZ pB_end = b.Start + dirB * (pA_end - b.Start).DotProduct(dirB);

                XYZ cStart = (pA_start + pB_start) / 2.0;
                XYZ cEnd = (pA_end + pB_end) / 2.0;

                cStart = new XYZ(cStart.X, cStart.Y, 0);
                cEnd = new XYZ(cEnd.X, cEnd.Y, 0);

                // 3. SMART CORNER EXTENSION (fix missing L-shape corners)
                // V12.1: thickness/4 (không thickness/2) — tránh double wall tại góc L
                double cLen = cStart.DistanceTo(cEnd);
                if (cLen < 1e-9) return null;
                XYZ cDir = (cEnd - cStart) / cLen;
                double extDist = (thicknessMm / 4.0) / 304.8;

                XYZ testStart = cStart - cDir * extDist;
                if (IsPointInsideAnyBoundary(testStart, boundaries, 5.0 / 304.8))
                    cStart = testStart;

                XYZ testEnd = cEnd + cDir * extDist;
                if (IsPointInsideAnyBoundary(testEnd, boundaries, 5.0 / 304.8))
                    cEnd = testEnd;

                if (cStart.DistanceTo(cEnd) < MIN_WALL_LENGTH_FEET) return null;
                Line finalLine = Line.CreateBound(cStart, cEnd);

                // 4. GHOST WALL FILTER (Point-In-Polygon)
                if (!IsCenterlineValid(finalLine, boundaries)) return null;

                return finalLine;
            }
            catch { return null; }
        }

        #endregion

        #region V10: Collinear Merge — Nung chảy 1D

        /// <summary>
        /// Gom các raw centerlines thẳng hàng → nung chảy thành tường liền mạch.
        /// </summary>
        private List<CadWallInfo> MergeCollinearWalls(List<CadWallInfo> rawWalls)
        {
            if (rawWalls.Count == 0) return new List<CadWallInfo>();

            var merged = new List<CadWallInfo>();
            var byType = rawWalls.GroupBy(w => w.MatchedWallType.Id.IntegerValue);
            int processCount = 0;

            foreach (var typeGroup in byType)
            {
                if (Cancelled()) break;

                var groupedLines = new List<List<CadWallInfo>>();

                foreach (var rw in typeGroup)
                {
                    processCount++;
                    if (processCount % PUMP_INTERVAL == 0) _pumpEvents?.Invoke();

                    bool added = false;
                    XYZ dirRw = (rw.CenterLine.GetEndPoint(1) - rw.CenterLine.GetEndPoint(0)).Normalize();

                    foreach (var group in groupedLines)
                    {
                        var rep = group[0];
                        XYZ dirRep = (rep.CenterLine.GetEndPoint(1) - rep.CenterLine.GetEndPoint(0)).Normalize();

                        if (Math.Abs(dirRw.DotProduct(dirRep)) > 0.99)
                        {
                            XYZ diff = rw.CenterLine.GetEndPoint(0) - rep.CenterLine.GetEndPoint(0);
                            XYZ normal = new XYZ(-dirRep.Y, dirRep.X, 0);
                            if (Math.Abs(diff.DotProduct(normal)) < COLLINEAR_LATERAL_TOL_FEET)
                            {
                                group.Add(rw);
                                added = true;
                                break;
                            }
                        }
                    }
                    if (!added) groupedLines.Add(new List<CadWallInfo> { rw });
                }

                foreach (var group in groupedLines)
                {
                    if (Cancelled()) break;

                    var rep = group[0];
                    XYZ origin = rep.CenterLine.GetEndPoint(0);
                    XYZ dir = (rep.CenterLine.GetEndPoint(1) - rep.CenterLine.GetEndPoint(0)).Normalize();

                    var intervals = new List<Tuple<double, double>>();
                    foreach (var w in group)
                    {
                        double d1 = (w.CenterLine.GetEndPoint(0) - origin).DotProduct(dir);
                        double d2 = (w.CenterLine.GetEndPoint(1) - origin).DotProduct(dir);
                        intervals.Add(Tuple.Create(Math.Min(d1, d2), Math.Max(d1, d2)));
                    }

                    intervals = intervals.OrderBy(x => x.Item1).ToList();
                    var mergedIntervals = new List<Tuple<double, double>>();
                    var current = intervals[0];

                    for (int i = 1; i < intervals.Count; i++)
                    {
                        var next = intervals[i];
                        if (next.Item1 <= current.Item2 + MERGE_GAP_FEET)
                        {
                            current = Tuple.Create(current.Item1, Math.Max(current.Item2, next.Item2));
                        }
                        else
                        {
                            mergedIntervals.Add(current);
                            current = next;
                        }
                    }
                    mergedIntervals.Add(current);

                    foreach (var iv in mergedIntervals)
                    {
                        XYZ pStart = origin + dir * iv.Item1;
                        XYZ pEnd = origin + dir * iv.Item2;
                        if (pStart.DistanceTo(pEnd) > MIN_WALL_LENGTH_FEET)
                        {
                            merged.Add(new CadWallInfo
                            {
                                MatchedWallType = rep.MatchedWallType,
                                ThicknessMm = rep.ThicknessMm,
                                CenterLine = Line.CreateBound(
                                    new XYZ(pStart.X, pStart.Y, 0),
                                    new XYZ(pEnd.X, pEnd.Y, 0))
                            });
                        }
                    }
                }
            }
            return merged;
        }

        #endregion

        #region Geometry Helpers

        private double PerpDist(PolyEdge a, PolyEdge b)
        {
            XYZ dir = a.Direction;
            XYZ normal = new XYZ(-dir.Y, dir.X, 0);
            return Math.Abs((b.Start - a.Start).DotProduct(normal));
        }

        /// <summary>
        /// V10.3: Best-Fit — chọn WallType gần nhất (không phải first-match).
        /// Cap: nếu khoảng cách > THICKNESS_TOLERANCE_MM → reject.
        /// </summary>
        private WallType FindMatch(double tMm, List<WallType> types)
        {
            WallType best = null;
            double bestDist = double.MaxValue;
            foreach (var wt in types)
            {
                double dist = Math.Abs(wt.Width * 304.8 - tMm);
                if (dist <= THICKNESS_TOLERANCE_MM && dist < bestDist)
                { best = wt; bestDist = dist; }
            }
            return best;
        }

        // V12: Point-In-Polygon Ray-Casting (Ghost Wall Sniper)
        private bool IsPointInsideAnyBoundary(XYZ pt, List<List<XYZ>> boundaries, double toleranceFeet = 2.0 / 304.8)
        {
            foreach (var boundary in boundaries)
            {
                if (boundary == null || boundary.Count < 3) continue;
                double minX = boundary.Min(p => p.X), maxX = boundary.Max(p => p.X);
                double minY = boundary.Min(p => p.Y), maxY = boundary.Max(p => p.Y);
                if (pt.X < minX - toleranceFeet || pt.X > maxX + toleranceFeet ||
                    pt.Y < minY - toleranceFeet || pt.Y > maxY + toleranceFeet)
                    continue;
                bool inside = false;
                for (int i = 0, j = boundary.Count - 1; i < boundary.Count; j = i++)
                {
                    XYZ pi = boundary[i], pj = boundary[j];
                    if (((pi.Y > pt.Y) != (pj.Y > pt.Y)) &&
                        (pt.X < (pj.X - pi.X) * (pt.Y - pi.Y) / (pj.Y - pi.Y) + pi.X))
                        inside = !inside;
                }
                if (inside) return true;
            }
            return false;
        }

        private bool IsCenterlineValid(Line centerline, List<List<XYZ>> boundaries)
        {
            if (centerline == null) return false;
            XYZ midPoint = centerline.Evaluate(0.5, true);
            return IsPointInsideAnyBoundary(midPoint, boundaries);
        }

        private class PolyEdge
        {
            public XYZ Start, End;
            public int Index;
            public int BoundaryIndex;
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

        /// <summary>
        /// Trả về tất cả layers kèm số lượng objects (cho picker dialog).
        /// </summary>
        public Dictionary<string, int> GetAllLayersWithCounts(List<ImportInstance> cadLinks)
        {
            var counts = new Dictionary<string, int>();
            foreach (var inst in cadLinks)
            {
                try
                {
                    var geo = inst.get_Geometry(new Options());
                    if (geo != null) CollectLayerCounts(geo, counts);
                }
                catch { }
            }
            // Remove empty/Defpoints
            return counts.Where(kv => !string.IsNullOrEmpty(kv.Key) && !kv.Key.StartsWith("Defpoints"))
                         .OrderBy(kv => kv.Key)
                         .ToDictionary(kv => kv.Key, kv => kv.Value);
        }

        private void CollectLayerCounts(GeometryElement geo, Dictionary<string, int> counts)
        {
            foreach (GeometryObject obj in geo)
            {
                if (obj is GeometryInstance gi)
                {
                    var sym = gi.GetInstanceGeometry();
                    if (sym != null) CollectLayerCounts(sym, counts);
                }
                else
                {
                    string l = GetLayerName(obj);
                    if (!string.IsNullOrEmpty(l))
                    {
                        if (!counts.ContainsKey(l)) counts[l] = 0;
                        counts[l]++;
                    }
                }
            }
        }

        #endregion

        private bool Cancelled() => _isCancelled?.Invoke() ?? false;

        #region Types

        public class CadWallInfo
        {
            public int Index { get; set; }
            public Line CenterLine { get; set; }
            public double ThicknessMm { get; set; }
            public WallType MatchedWallType { get; set; }
            public bool HasMatch => MatchedWallType != null;
        }

        #endregion
    }
}
