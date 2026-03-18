using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RBC.Core.Models;

namespace RBC.Revit.Services
{
    /// <summary>
    /// Service trích xuất và xử lý dữ liệu lỗ mở từ CAD link
    /// FIXED VERSION - xử lý all geometry types
    /// </summary>
    public class CadOpeningExtractorService
    {
        private readonly Document _doc;
        private readonly UIDocument _uidoc;
        
        private const double LINE_JOIN_TOLERANCE = 0.01; // ~3mm - tăng tolerance
        private const double X_MARKER_TOLERANCE = 0.05; // ~15mm

        private string _xMarkerLayerFilter = null;

        // Debug info
        public int DebugTotalLines { get; private set; }
        public int DebugXMarkerLines { get; private set; }
        public int DebugXMarkersFound { get; private set; }
        public int DebugLoopsFound { get; private set; }
        public List<string> DebugLayersFound { get; private set; } = new List<string>();

        public CadOpeningExtractorService(UIDocument uidoc)
        {
            _uidoc = uidoc;
            _doc = uidoc.Document;
        }

        public void SetXMarkerLayerFilter(string layerName)
        {
            _xMarkerLayerFilter = layerName;
        }

        #region Public Methods

        public List<CadOpeningInfo> ExtractAllOpenings()
        {
            var result = new List<CadOpeningInfo>();
            var importInstances = GetImportInstances();

            foreach (var instance in importInstances)
            {
                var openings = ExtractOpeningsFromInstance(instance);
                result.AddRange(openings);
            }

            return result;
        }

        public List<ImportInstance> GetImportInstances()
        {
            return new FilteredElementCollector(_doc)
                .OfClass(typeof(ImportInstance))
                .Cast<ImportInstance>()
                .Where(i => i.IsLinked)
                .ToList();
        }

        /// <summary>
        /// Lấy tất cả lines từ tất cả CAD instances (public để command gọi trực tiếp)
        /// </summary>
        public List<CadLineInfo> GetLinesFromAllInstances()
        {
            var allLines = new List<CadLineInfo>();
            var instances = GetImportInstances();
            foreach (var instance in instances)
            {
                allLines.AddRange(ExtractAllLinesWithLayer(instance));
            }
            return allLines;
        }

        /// <summary>
        /// Kiểm tra layer name có khớp filter không (public wrapper)
        /// </summary>
        public bool IsMatchingLayer(string layerName)
        {
            return MatchesLayerFilter(layerName);
        }

        #endregion

        #region Core Extraction Logic

        private List<CadOpeningInfo> ExtractOpeningsFromInstance(ImportInstance instance)
        {
            var result = new List<CadOpeningInfo>();

            // Reset debug
            DebugTotalLines = 0;
            DebugXMarkerLines = 0;
            DebugXMarkersFound = 0;
            DebugLoopsFound = 0;
            DebugLayersFound.Clear();

            if (string.IsNullOrEmpty(_xMarkerLayerFilter))
                return result;

            // Lấy TẤT CẢ lines từ CAD với layer info
            var allLinesWithLayer = ExtractAllLinesWithLayer(instance);
            DebugTotalLines = allLinesWithLayer.Count;

            // Thu thập tất cả layer names để debug
            DebugLayersFound = allLinesWithLayer
                .Where(l => !string.IsNullOrEmpty(l.LayerName))
                .Select(l => l.LayerName)
                .Distinct()
                .Take(20)
                .ToList();

            if (allLinesWithLayer.Count == 0) return result;

            // Lọc lines theo layer cho X markers
            var xMarkerLines = allLinesWithLayer
                .Where(l => MatchesLayerFilter(l.LayerName))
                .Select(l => l.Line)
                .ToList();
            DebugXMarkerLines = xMarkerLines.Count;

            if (xMarkerLines.Count == 0) return result;

            // Tìm X markers
            var xMarkers = FindXMarkersSimple(xMarkerLines);
            DebugXMarkersFound = xMarkers.Count;

            if (xMarkers.Count == 0) return result;

            // Lấy tất cả lines làm đường bao
            var allLines = allLinesWithLayer.Select(l => l.Line).ToList();

            // Tìm đường bao cho mỗi X marker
            foreach (var marker in xMarkers)
            {
                var loop = FindLoopAroundMarker(allLines, marker);
                if (loop != null && loop.Count >= 3)
                {
                    DebugLoopsFound++;
                    var openingInfo = new CadOpeningInfo
                    {
                        BoundaryPoints = loop.Select(p => Tuple.Create(p.X, p.Y, p.Z)).ToList(),
                        CenterPoint = Tuple.Create(marker.X, marker.Y, marker.Z),
                        IsValid = true,
                        Area = CalculateLoopArea(loop)
                    };
                    result.Add(openingInfo);
                }
            }

            return result;
        }

        private bool MatchesLayerFilter(string layerName)
        {
            if (string.IsNullOrEmpty(layerName)) return false;
            if (string.IsNullOrEmpty(_xMarkerLayerFilter)) return false;

            // Case insensitive comparison
            string filterLower = _xMarkerLayerFilter.ToLower();
            string layerLower = layerName.ToLower();

            return layerLower.Equals(filterLower) ||
                   layerLower.Contains(filterLower) ||
                   filterLower.Contains(layerLower) ||
                   layerLower.EndsWith(filterLower) ||
                   layerLower.StartsWith(filterLower);
        }

        /// <summary>
        /// Trích xuất tất cả lines từ CAD - FIXED để xử lý nhiều loại geometry
        /// </summary>
        private List<CadLineInfo> ExtractAllLinesWithLayer(ImportInstance instance)
        {
            var allLines = new List<CadLineInfo>();
            
            try
            {
                Transform instanceTransform = instance.GetTransform();

                // Thử nhiều Options khác nhau
                var optionsList = new List<Options>
                {
                    new Options { ComputeReferences = false, IncludeNonVisibleObjects = false },
                    new Options { ComputeReferences = true, IncludeNonVisibleObjects = false },
                    new Options { ComputeReferences = false, IncludeNonVisibleObjects = true }
                };

                foreach (var options in optionsList)
                {
                    // Thử TẤT CẢ options để không bỏ sót lines từ nested blocks
                    try
                    {
                        GeometryElement geoElement = instance.get_Geometry(options);
                        if (geoElement == null) continue;

                        ProcessGeometryElement(geoElement, instanceTransform, allLines, 20000);
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"ExtractAllLinesWithLayer error: {ex.Message}");
            }

            return allLines;
        }

        /// <summary>
        /// Xử lý GeometryElement - đệ quy cho tất cả loại geometry
        /// </summary>
        private void ProcessGeometryElement(GeometryElement geoElement, Transform transform, List<CadLineInfo> lines, int maxCount)
        {
            if (geoElement == null) return;

            foreach (GeometryObject geoObj in geoElement)
            {
                if (lines.Count >= maxCount) return;

                try
                {
                    ProcessGeometryObject(geoObj, transform, lines, maxCount);
                }
                catch { }
            }
        }

        /// <summary>
        /// Xử lý từng GeometryObject
        /// </summary>
        private void ProcessGeometryObject(GeometryObject geoObj, Transform transform, List<CadLineInfo> lines, int maxCount)
        {
            if (geoObj == null || lines.Count >= maxCount) return;

            string layerName = GetLayerName(geoObj);

            // Xử lý Line
            if (geoObj is Line line)
            {
                AddLine(line, transform, layerName, lines);
            }
            // Xử lý PolyLine
            else if (geoObj is PolyLine polyline)
            {
                var coords = polyline.GetCoordinates();
                for (int i = 0; i < coords.Count - 1 && lines.Count < maxCount; i++)
                {
                    try
                    {
                        XYZ start = transform.OfPoint(coords[i]);
                        XYZ end = transform.OfPoint(coords[i + 1]);
                        
                        if (!start.IsAlmostEqualTo(end, LINE_JOIN_TOLERANCE))
                        {
                            lines.Add(new CadLineInfo 
                            { 
                                Line = Line.CreateBound(start, end), 
                                LayerName = layerName 
                            });
                        }
                    }
                    catch { }
                }
            }
            // Xử lý Curve (Arc, Ellipse, etc.) - convert to approximated lines
            else if (geoObj is Curve curve && !(geoObj is Line))
            {
                try
                {
                    // Lấy điểm đầu và cuối
                    XYZ start = transform.OfPoint(curve.GetEndPoint(0));
                    XYZ end = transform.OfPoint(curve.GetEndPoint(1));
                    
                    if (!start.IsAlmostEqualTo(end, LINE_JOIN_TOLERANCE))
                    {
                        lines.Add(new CadLineInfo 
                        { 
                            Line = Line.CreateBound(start, end), 
                            LayerName = layerName 
                        });
                    }
                }
                catch { }
            }
            // Xử lý GeometryInstance - đệ quy
            else if (geoObj is GeometryInstance geoInst)
            {
                try
                {
                    // Phương pháp 1: GetSymbolGeometry + compose transforms (tốt cho nested blocks)
                    Transform nestedTransform = transform.Multiply(geoInst.Transform);
                    GeometryElement symbolGeo = geoInst.GetSymbolGeometry();
                    if (symbolGeo != null)
                    {
                        ProcessGeometryElement(symbolGeo, nestedTransform, lines, maxCount);
                    }

                    // Phương pháp 2: GetInstanceGeometry (bổ sung cho các block không trích xuất được bằng PP1)
                    int linesBefore = lines.Count;
                    GeometryElement instanceGeo = geoInst.GetInstanceGeometry();
                    if (instanceGeo != null)
                    {
                        ProcessGeometryElement(instanceGeo, transform, lines, maxCount);
                    }
                }
                catch { }
            }
            // Xử lý Solid - lấy edges
            else if (geoObj is Solid solid)
            {
                try
                {
                    foreach (Edge edge in solid.Edges)
                    {
                        if (lines.Count >= maxCount) break;
                        
                        Curve edgeCurve = edge.AsCurve();
                        if (edgeCurve is Line edgeLine)
                        {
                            AddLine(edgeLine, transform, layerName, lines);
                        }
                    }
                }
                catch { }
            }
        }

        private void AddLine(Line line, Transform transform, string layerName, List<CadLineInfo> lines)
        {
            try
            {
                XYZ start = transform.OfPoint(line.GetEndPoint(0));
                XYZ end = transform.OfPoint(line.GetEndPoint(1));
                
                if (!start.IsAlmostEqualTo(end, LINE_JOIN_TOLERANCE))
                {
                    lines.Add(new CadLineInfo 
                    { 
                        Line = Line.CreateBound(start, end), 
                        LayerName = layerName 
                    });
                }
            }
            catch { }
        }

        private string GetLayerName(GeometryObject geoObj)
        {
            try
            {
                if (geoObj.GraphicsStyleId != null && geoObj.GraphicsStyleId != ElementId.InvalidElementId)
                {
                    GraphicsStyle style = _doc.GetElement(geoObj.GraphicsStyleId) as GraphicsStyle;
                    if (style?.GraphicsStyleCategory?.Name != null)
                    {
                        return style.GraphicsStyleCategory.Name;
                    }
                }
            }
            catch { }
            return "Unknown";
        }

        #endregion

        #region X Marker Detection

        private List<XYZ> FindXMarkersSimple(List<Line> lines)
        {
            var markers = new List<XYZ>();
            
            var lineGroups = GroupLinesByProximity(lines, 2.0); // ~60cm

            foreach (var group in lineGroups)
            {
                if (group.Count >= 2)
                {
                    for (int i = 0; i < group.Count - 1 && markers.Count < 500; i++)
                    {
                        for (int j = i + 1; j < group.Count && markers.Count < 500; j++)
                        {
                            var intersection = GetLineIntersection(group[i], group[j]);
                            if (intersection != null)
                            {
                                bool isDuplicate = markers.Any(m => m.DistanceTo(intersection) < X_MARKER_TOLERANCE * 3);
                                if (!isDuplicate)
                                {
                                    markers.Add(intersection);
                                }
                            }
                        }
                    }
                }
            }

            // Fallback: dùng trung điểm
            if (markers.Count == 0 && lines.Count > 0)
            {
                var centers = lines.Select(l => (l.GetEndPoint(0) + l.GetEndPoint(1)) / 2.0).ToList();
                var centerGroups = GroupPointsByProximity(centers, 1.0);
                foreach (var group in centerGroups)
                {
                    if (group.Count >= 2)
                    {
                        XYZ avg = new XYZ(group.Average(p => p.X), group.Average(p => p.Y), group.Average(p => p.Z));
                        markers.Add(avg);
                    }
                }
            }

            return markers;
        }

        /// <summary>
        /// Tìm X markers VÀ trả về thông tin đầy đủ: center + 4 endpoints + 2 lines
        /// Validation: giao nhau gần tâm, chiều dài gần bằng, góc đối đỉnh hợp lệ
        /// </summary>
        public int DebugUniqueLineCount { get; private set; }
        public int DebugGroupCount { get; private set; }
        public List<string> DebugRejections { get; private set; } = new List<string>();

        public List<XMarkerInfo> FindXMarkersWithEndpoints(List<Line> lines)
        {
            var markers = new List<XMarkerInfo>();
            DebugRejections.Clear();
            
            // Khử duplicate lines (cùng start+end hoặc ngược lại)
            var uniqueLines = DeduplicateLines(lines);
            DebugUniqueLineCount = uniqueLines.Count;

            var lineGroups = GroupLinesByProximity(uniqueLines, 2.0); // ~60cm
            DebugGroupCount = lineGroups.Count;

            foreach (var group in lineGroups)
            {
                if (group.Count >= 2)
                {
                    // Tìm cặp lines tốt nhất trong group (best match)
                    XMarkerInfo bestMarker = null;
                    double bestScore = double.MaxValue;

                    for (int i = 0; i < group.Count - 1 && markers.Count < 500; i++)
                    {
                        for (int j = i + 1; j < group.Count && markers.Count < 500; j++)
                        {
                            var result = ValidateXMarkerPair(group[i], group[j]);
                            if (result != null)
                            {
                                // Score = tổng hợp các chỉ số (càng nhỏ càng tốt)
                                double lengthRatio = Math.Min(group[i].Length, group[j].Length) / 
                                                    Math.Max(group[i].Length, group[j].Length);
                                double score = (1.0 - lengthRatio) + 
                                              Math.Abs(result.T - 0.5) + 
                                              Math.Abs(result.S - 0.5);

                                if (score < bestScore)
                                {
                                    bestScore = score;
                                    var endpoints = new List<XYZ>
                                    {
                                        group[i].GetEndPoint(0),
                                        group[i].GetEndPoint(1),
                                        group[j].GetEndPoint(0),
                                        group[j].GetEndPoint(1)
                                    };

                                    bestMarker = new XMarkerInfo
                                    {
                                        Center = result.Intersection,
                                        Endpoints = endpoints,
                                        Line1 = group[i],
                                        Line2 = group[j]
                                    };
                                }
                            }
                        }
                    }

                    if (bestMarker != null)
                    {
                        bool isDuplicate = markers.Any(m => m.Center.DistanceTo(bestMarker.Center) < X_MARKER_TOLERANCE * 3);
                        if (!isDuplicate)
                        {
                            markers.Add(bestMarker);
                        }
                    }
                }
            }

            return markers;
        }

        /// <summary>
        /// Kiểm tra 2 lines có tạo thành dấu X hợp lệ không
        /// Điều kiện: giao nhau gần tâm + chiều dài gần bằng + góc hợp lệ
        /// </summary>
        private XIntersectionResult ValidateXMarkerPair(Line line1, Line line2)
        {
            XYZ p1 = line1.GetEndPoint(0);
            XYZ p2 = line1.GetEndPoint(1);
            XYZ p3 = line2.GetEndPoint(0);
            XYZ p4 = line2.GetEndPoint(1);

            double d1x = p2.X - p1.X;
            double d1y = p2.Y - p1.Y;
            double d2x = p4.X - p3.X;
            double d2y = p4.Y - p3.Y;

            // === Kiểm tra 1: Không song song ===
            double cross = d1x * d2y - d1y * d2x;
            if (Math.Abs(cross) < 1e-10)
            {
                DebugRejections.Add($"PARALLEL: L={line1.Length * 304.8:F0}mm + L={line2.Length * 304.8:F0}mm");
                return null;
            }

            // === Tính giao điểm ===
            double t = ((p3.X - p1.X) * d2y - (p3.Y - p1.Y) * d2x) / cross;
            double s = ((p3.X - p1.X) * d1y - (p3.Y - p1.Y) * d1x) / cross;

            // === Kiểm tra 2: Giao điểm nằm TRONG cả 2 lines ===
            // t,s ∈ [0.15, 0.85]
            if (t < 0.15 || t > 0.85 || s < 0.15 || s > 0.85)
            {
                DebugRejections.Add($"POSITION: t={t:F2}, s={s:F2}  L={line1.Length * 304.8:F0}+{line2.Length * 304.8:F0}mm");
                return null;
            }

            // === Kiểm tra 3: Chiều dài gần bằng nhau (ratio >= 0.5) ===
            double len1 = line1.Length;
            double len2 = line2.Length;
            double lengthRatio = Math.Min(len1, len2) / Math.Max(len1, len2);
            if (lengthRatio < 0.5)
            {
                DebugRejections.Add($"LENGTH: ratio={lengthRatio:F2}  L={len1 * 304.8:F0}+{len2 * 304.8:F0}mm");
                return null;
            }

            // === Kiểm tra 4: Góc giao nhau hợp lệ (20° - 160°) ===
            XYZ dir1 = new XYZ(d1x, d1y, 0).Normalize();
            XYZ dir2 = new XYZ(d2x, d2y, 0).Normalize();
            double dotProduct = Math.Abs(dir1.DotProduct(dir2));
            double angleDeg = Math.Acos(Math.Min(1.0, dotProduct)) * 180.0 / Math.PI;
            
            // Góc giữa 2 nét: phải nằm trong [5°, 87°]
            if (angleDeg < 5 || angleDeg > 87)
            {
                DebugRejections.Add($"ANGLE: {angleDeg:F1}°  L={len1 * 304.8:F0}+{len2 * 304.8:F0}mm");
                return null;
            }

            // === Kiểm tra 5: 4 đầu mút phải cân đối (symmetry) ===
            // Khoảng cách từ mỗi endpoint đến giao điểm phải gần nhau
            double ix = p1.X + t * d1x;
            double iy = p1.Y + t * d1y;
            XYZ intersection = new XYZ(ix, iy, 0);
            
            var distances = new[]
            {
                new XYZ(p1.X, p1.Y, 0).DistanceTo(intersection),
                new XYZ(p2.X, p2.Y, 0).DistanceTo(intersection),
                new XYZ(p3.X, p3.Y, 0).DistanceTo(intersection),
                new XYZ(p4.X, p4.Y, 0).DistanceTo(intersection)
            };
            double minDist = distances.Min();
            double maxDist = distances.Max();
            double symmetryRatio = minDist / maxDist;
            if (symmetryRatio < 0.25)
            {
                DebugRejections.Add($"SYMMETRY: ratio={symmetryRatio:F2}  dists={string.Join(",", distances.Select(d => (d * 304.8).ToString("F0")))}");
                return null;
            }

            // ✓ Hợp lệ
            double x = p1.X + t * d1x;
            double y = p1.Y + t * d1y;
            double z = (p1.Z + p2.Z + p3.Z + p4.Z) / 4.0;

            return new XIntersectionResult
            {
                Intersection = new XYZ(x, y, z),
                T = t,
                S = s,
                Angle = angleDeg,
                LengthRatio = lengthRatio
            };
        }

        private class XIntersectionResult
        {
            public XYZ Intersection { get; set; }
            public double T { get; set; }
            public double S { get; set; }
            public double Angle { get; set; }
            public double LengthRatio { get; set; }
        }

        /// <summary>
        /// Khử các lines trùng lặp (cùng tọa độ start+end hoặc ngược lại)
        /// </summary>
        private List<Line> DeduplicateLines(List<Line> lines)
        {
            var unique = new List<Line>();
            const double tol = 0.005; // ~1.5mm

            foreach (var line in lines)
            {
                var s = line.GetEndPoint(0);
                var e = line.GetEndPoint(1);
                bool isDuplicate = false;

                foreach (var existing in unique)
                {
                    var es = existing.GetEndPoint(0);
                    var ee = existing.GetEndPoint(1);

                    // Kiểm tra cùng chiều hoặc ngược chiều
                    if ((s.DistanceTo(es) < tol && e.DistanceTo(ee) < tol) ||
                        (s.DistanceTo(ee) < tol && e.DistanceTo(es) < tol))
                    {
                        isDuplicate = true;
                        break;
                    }
                }

                if (!isDuplicate)
                    unique.Add(line);
            }

            return unique;
        }

        /// <summary>
        /// Tạo 4 điểm rectangle từ 4 endpoints của dấu X
        /// Sử dụng Axis-Aligned Bounding Box để các cạnh VUÔNG GÓC
        /// </summary>
        public List<XYZ> CreateRectanglePointsFromXMarker(XMarkerInfo marker)
        {
            if (marker == null || marker.Endpoints == null || marker.Endpoints.Count < 4)
                return null;

            // Tạo bounding box từ 4 endpoints
            double minX = marker.Endpoints.Min(p => p.X);
            double maxX = marker.Endpoints.Max(p => p.X);
            double minY = marker.Endpoints.Min(p => p.Y);
            double maxY = marker.Endpoints.Max(p => p.Y);

            // Kiểm tra kích thước hợp lệ
            if (maxX - minX < 0.01 || maxY - minY < 0.01) // < 3mm
                return null;

            // Trả về 4 góc rectangle theo chiều CW
            return new List<XYZ>
            {
                new XYZ(minX, minY, 0),
                new XYZ(maxX, minY, 0),
                new XYZ(maxX, maxY, 0),
                new XYZ(minX, maxY, 0)
            };
        }

        #region Rectangle Merge (L/U/T shapes)

        /// <summary>
        /// AABB struct cho rectangle
        /// </summary>
        public class RectAABB
        {
            public double MinX, MinY, MaxX, MaxY;
            
            public RectAABB(List<XYZ> points)
            {
                MinX = points.Min(p => p.X);
                MaxX = points.Max(p => p.X);
                MinY = points.Min(p => p.Y);
                MaxY = points.Max(p => p.Y);
            }

            public RectAABB(double minX, double minY, double maxX, double maxY)
            {
                MinX = minX; MinY = minY; MaxX = maxX; MaxY = maxY;
            }
        }

        /// <summary>
        /// Merge rectangles kề nhau → polygons (L, U, T shapes)
        /// Input: danh sách rectangles (mỗi rect = 4 XYZ points)
        /// Output: danh sách polygons (mỗi polygon = list XYZ vertices theo thứ tự)
        /// </summary>
        public List<List<XYZ>> MergeAdjacentRectangles(List<List<XYZ>> rectangles)
        {
            if (rectangles == null || rectangles.Count == 0)
                return new List<List<XYZ>>();

            // Chuyển sang AABB
            var aabbs = rectangles.Select(r => new RectAABB(r)).ToList();

            // Group rectangles kề nhau bằng BFS
            var groups = GroupAdjacentRectangles(aabbs);

            // Mỗi group → compute polygon union
            var result = new List<List<XYZ>>();
            foreach (var group in groups)
            {
                if (group.Count == 1)
                {
                    // Rect đơn lẻ → giữ nguyên
                    var r = group[0];
                    result.Add(new List<XYZ>
                    {
                        new XYZ(r.MinX, r.MinY, 0),
                        new XYZ(r.MaxX, r.MinY, 0),
                        new XYZ(r.MaxX, r.MaxY, 0),
                        new XYZ(r.MinX, r.MaxY, 0)
                    });
                }
                else
                {
                    // Nhiều rect → polygon union
                    var polygon = ComputePolygonUnion(group);
                    if (polygon != null && polygon.Count >= 4)
                        result.Add(polygon);
                }
            }

            return result;
        }

        /// <summary>
        /// Kiểm tra 2 rectangle có kề nhau không (shared edge)
        /// </summary>
        private bool AreRectanglesAdjacent(RectAABB a, RectAABB b, double tol = 0.1)
        {
            // Kề theo chiều X (cạnh dọc chung)
            double overlapY = Math.Min(a.MaxY, b.MaxY) - Math.Max(a.MinY, b.MinY);
            if (overlapY > tol)
            {
                if (Math.Abs(a.MaxX - b.MinX) < tol || Math.Abs(a.MinX - b.MaxX) < tol)
                    return true;
            }

            // Kề theo chiều Y (cạnh ngang chung)
            double overlapX = Math.Min(a.MaxX, b.MaxX) - Math.Max(a.MinX, b.MinX);
            if (overlapX > tol)
            {
                if (Math.Abs(a.MaxY - b.MinY) < tol || Math.Abs(a.MinY - b.MaxY) < tol)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Gom rectangles kề nhau thành groups bằng BFS
        /// </summary>
        private List<List<RectAABB>> GroupAdjacentRectangles(List<RectAABB> rects)
        {
            var groups = new List<List<RectAABB>>();
            var visited = new bool[rects.Count];

            for (int i = 0; i < rects.Count; i++)
            {
                if (visited[i]) continue;

                var group = new List<RectAABB>();
                var queue = new Queue<int>();
                queue.Enqueue(i);
                visited[i] = true;

                while (queue.Count > 0)
                {
                    int idx = queue.Dequeue();
                    group.Add(rects[idx]);

                    for (int j = 0; j < rects.Count; j++)
                    {
                        if (!visited[j] && AreRectanglesAdjacent(rects[idx], rects[j]))
                        {
                            visited[j] = true;
                            queue.Enqueue(j);
                        }
                    }
                }

                groups.Add(group);
            }

            return groups;
        }

        /// <summary>
        /// Tính polygon union từ nhóm rectangles kề nhau
        /// Phương pháp: Grid-based contour tracing
        /// </summary>
        private List<XYZ> ComputePolygonUnion(List<RectAABB> rects)
        {
            // Thu thập tất cả X và Y coordinates duy nhất → tạo grid
            var xCoords = new SortedSet<double>();
            var yCoords = new SortedSet<double>();

            foreach (var r in rects)
            {
                xCoords.Add(Math.Round(r.MinX, 6));
                xCoords.Add(Math.Round(r.MaxX, 6));
                yCoords.Add(Math.Round(r.MinY, 6));
                yCoords.Add(Math.Round(r.MaxY, 6));
            }

            var xs = xCoords.ToList();
            var ys = yCoords.ToList();

            // Tạo grid cells - mỗi cell có thể filled hoặc empty
            int cols = xs.Count - 1;
            int rows = ys.Count - 1;
            if (cols <= 0 || rows <= 0) return null;

            var filled = new bool[cols, rows];

            // Đánh dấu cells nằm trong rectangles
            for (int c = 0; c < cols; c++)
            {
                double cellCenterX = (xs[c] + xs[c + 1]) / 2.0;
                for (int r = 0; r < rows; r++)
                {
                    double cellCenterY = (ys[r] + ys[r + 1]) / 2.0;

                    foreach (var rect in rects)
                    {
                        if (cellCenterX > rect.MinX - 0.001 && cellCenterX < rect.MaxX + 0.001 &&
                            cellCenterY > rect.MinY - 0.001 && cellCenterY < rect.MaxY + 0.001)
                        {
                            filled[c, r] = true;
                            break;
                        }
                    }
                }
            }

            // Truy tìm contour ngoài bằng marching
            // Thu thập tất cả outer edges
            var outerEdges = new List<Tuple<XYZ, XYZ>>();

            for (int c = 0; c < cols; c++)
            {
                for (int r = 0; r < rows; r++)
                {
                    if (!filled[c, r]) continue;

                    // Cạnh trái: nếu bên trái trống hoặc ngoài biên
                    if (c == 0 || !filled[c - 1, r])
                        outerEdges.Add(Tuple.Create(
                            new XYZ(xs[c], ys[r], 0),
                            new XYZ(xs[c], ys[r + 1], 0)));

                    // Cạnh phải
                    if (c == cols - 1 || !filled[c + 1, r])
                        outerEdges.Add(Tuple.Create(
                            new XYZ(xs[c + 1], ys[r + 1], 0),
                            new XYZ(xs[c + 1], ys[r], 0)));

                    // Cạnh dưới
                    if (r == 0 || !filled[c, r - 1])
                        outerEdges.Add(Tuple.Create(
                            new XYZ(xs[c + 1], ys[r], 0),
                            new XYZ(xs[c], ys[r], 0)));

                    // Cạnh trên
                    if (r == rows - 1 || !filled[c, r + 1])
                        outerEdges.Add(Tuple.Create(
                            new XYZ(xs[c], ys[r + 1], 0),
                            new XYZ(xs[c + 1], ys[r + 1], 0)));
                }
            }

            if (outerEdges.Count < 4) return null;

            // Nối edges thành polygon loop (head-to-tail)
            var polygon = new List<XYZ>();
            var remainingEdges = new List<Tuple<XYZ, XYZ>>(outerEdges);

            // Bắt đầu từ edge đầu tiên
            var currentEdge = remainingEdges[0];
            remainingEdges.RemoveAt(0);
            polygon.Add(currentEdge.Item1);

            XYZ currentEnd = currentEdge.Item2;
            int maxIter = outerEdges.Count + 10;

            while (remainingEdges.Count > 0 && maxIter-- > 0)
            {
                // Tìm edge tiếp theo: start = currentEnd
                int nextIdx = -1;
                double minDist = double.MaxValue;

                for (int i = 0; i < remainingEdges.Count; i++)
                {
                    double dist = remainingEdges[i].Item1.DistanceTo(currentEnd);
                    if (dist < minDist)
                    {
                        minDist = dist;
                        nextIdx = i;
                    }
                }

                if (nextIdx < 0 || minDist > 0.01) break; // ~3mm tolerance

                // Kiểm tra nếu edge cùng hướng với edge trước → merge (nối thẳng)
                var nextEdge = remainingEdges[nextIdx];
                remainingEdges.RemoveAt(nextIdx);

                // Thêm vertex khi có đổi hướng (corner)
                if (polygon.Count > 0)
                {
                    XYZ prevPoint = polygon[polygon.Count - 1];
                    XYZ dirPrev = currentEnd - prevPoint;
                    XYZ dirNext = nextEdge.Item2 - nextEdge.Item1;

                    // Cross product 2D → kiểm tra đổi hướng
                    double crossZ = dirPrev.X * dirNext.Y - dirPrev.Y * dirNext.X;
                    bool sameDirection = Math.Abs(crossZ) < 1e-6 &&
                                        dirPrev.DotProduct(dirNext) > 0;

                    if (!sameDirection)
                    {
                        // Có góc → thêm corner vertex
                        polygon.Add(currentEnd);
                    }
                    // Nếu cùng hướng → không thêm vertex (nối thẳng)
                }

                currentEnd = nextEdge.Item2;
            }

            // Kiểm tra khép kín
            if (polygon.Count >= 4)
            {
                return polygon;
            }

            return null;
        }

        #endregion

        private List<List<Line>> GroupLinesByProximity(List<Line> lines, double tolerance)
        {
            var groups = new List<List<Line>>();
            var used = new HashSet<int>();

            for (int i = 0; i < lines.Count; i++)
            {
                if (used.Contains(i)) continue;

                var group = new List<Line> { lines[i] };
                used.Add(i);

                XYZ center1 = (lines[i].GetEndPoint(0) + lines[i].GetEndPoint(1)) / 2.0;

                for (int j = i + 1; j < lines.Count; j++)
                {
                    if (used.Contains(j)) continue;

                    XYZ center2 = (lines[j].GetEndPoint(0) + lines[j].GetEndPoint(1)) / 2.0;
                    if (center1.DistanceTo(center2) < tolerance)
                    {
                        group.Add(lines[j]);
                        used.Add(j);
                    }
                }

                groups.Add(group);
            }

            return groups;
        }

        private List<List<XYZ>> GroupPointsByProximity(List<XYZ> points, double tolerance)
        {
            var groups = new List<List<XYZ>>();
            var used = new HashSet<int>();

            for (int i = 0; i < points.Count; i++)
            {
                if (used.Contains(i)) continue;

                var group = new List<XYZ> { points[i] };
                used.Add(i);

                for (int j = i + 1; j < points.Count; j++)
                {
                    if (used.Contains(j)) continue;
                    if (points[i].DistanceTo(points[j]) < tolerance)
                    {
                        group.Add(points[j]);
                        used.Add(j);
                    }
                }

                groups.Add(group);
            }

            return groups;
        }

        private XYZ GetLineIntersection(Line line1, Line line2)
        {
            XYZ p1 = line1.GetEndPoint(0);
            XYZ p2 = line1.GetEndPoint(1);
            XYZ p3 = line2.GetEndPoint(0);
            XYZ p4 = line2.GetEndPoint(1);

            double d1x = p2.X - p1.X;
            double d1y = p2.Y - p1.Y;
            double d2x = p4.X - p3.X;
            double d2y = p4.Y - p3.Y;

            double cross = d1x * d2y - d1y * d2x;
            if (Math.Abs(cross) < 1e-10) return null;

            double t = ((p3.X - p1.X) * d2y - (p3.Y - p1.Y) * d2x) / cross;
            double s = ((p3.X - p1.X) * d1y - (p3.Y - p1.Y) * d1x) / cross;

            if (t >= -0.2 && t <= 1.2 && s >= -0.2 && s <= 1.2)
            {
                double x = p1.X + t * d1x;
                double y = p1.Y + t * d1y;
                double z = (p1.Z + p2.Z + p3.Z + p4.Z) / 4.0;
                return new XYZ(x, y, z);
            }

            return null;
        }

        #endregion

        #region Loop Detection

        private List<XYZ> FindLoopAroundMarker(List<Line> allLines, XYZ marker)
        {
            double searchRadius = 50.0; // ~15m
            var nearbyLines = allLines
                .Where(line => 
                    line.GetEndPoint(0).DistanceTo(marker) < searchRadius ||
                    line.GetEndPoint(1).DistanceTo(marker) < searchRadius)
                .Take(1000)
                .ToList();

            if (nearbyLines.Count < 3) return null;

            var loops = FindClosedLoops(nearbyLines);
            
            foreach (var loop in loops)
            {
                if (IsPointInPolygon(marker, loop))
                    return loop;
            }

            if (loops.Count > 0)
            {
                double minDist = double.MaxValue;
                List<XYZ> closestLoop = null;

                foreach (var loop in loops)
                {
                    XYZ center = GetLoopCenter(loop);
                    double dist = center.DistanceTo(marker);
                    if (dist < minDist)
                    {
                        minDist = dist;
                        closestLoop = loop;
                    }
                }

                if (minDist < 10.0 && closestLoop != null)
                    return closestLoop;
            }

            return null;
        }

        private XYZ GetLoopCenter(List<XYZ> loop)
        {
            return new XYZ(loop.Average(p => p.X), loop.Average(p => p.Y), loop.Average(p => p.Z));
        }

        private List<List<XYZ>> FindClosedLoops(List<Line> lines)
        {
            var loops = new List<List<XYZ>>();
            var usedLines = new HashSet<int>();

            for (int i = 0; i < lines.Count && loops.Count < 300; i++)
            {
                if (usedLines.Contains(i)) continue;

                var loop = TryBuildLoop(lines, i, usedLines);
                if (loop != null && loop.Count >= 3 && loop.Count <= 50)
                {
                    loops.Add(loop);
                }
            }

            return loops;
        }

        private List<XYZ> TryBuildLoop(List<Line> lines, int startIndex, HashSet<int> usedLines)
        {
            var loop = new List<XYZ>();
            var usedInThisLoop = new HashSet<int>();

            XYZ startPoint = lines[startIndex].GetEndPoint(0);
            XYZ currentEnd = lines[startIndex].GetEndPoint(1);
            
            loop.Add(startPoint);
            loop.Add(currentEnd);
            usedInThisLoop.Add(startIndex);

            int maxIterations = Math.Min(lines.Count, 200);

            for (int iter = 0; iter < maxIterations; iter++)
            {
                if (currentEnd.IsAlmostEqualTo(startPoint, LINE_JOIN_TOLERANCE * 5) && loop.Count >= 4)
                {
                    foreach (int idx in usedInThisLoop)
                        usedLines.Add(idx);
                    
                    if (loop.Count > 1 && loop[loop.Count - 1].IsAlmostEqualTo(loop[0], LINE_JOIN_TOLERANCE * 5))
                        loop.RemoveAt(loop.Count - 1);
                    
                    return loop;
                }

                int nextIndex = FindNextLine(lines, currentEnd, usedInThisLoop);
                if (nextIndex < 0) break;

                Line nextLine = lines[nextIndex];
                XYZ nextStart = nextLine.GetEndPoint(0);
                XYZ nextEnd = nextLine.GetEndPoint(1);

                currentEnd = nextStart.IsAlmostEqualTo(currentEnd, LINE_JOIN_TOLERANCE * 5) ? nextEnd : nextStart;
                loop.Add(currentEnd);
                usedInThisLoop.Add(nextIndex);

                if (loop.Count > 50) break;
            }

            return null;
        }

        private int FindNextLine(List<Line> lines, XYZ currentEnd, HashSet<int> usedIndices)
        {
            double tolerance = LINE_JOIN_TOLERANCE * 5;

            for (int i = 0; i < lines.Count; i++)
            {
                if (usedIndices.Contains(i)) continue;

                if (lines[i].GetEndPoint(0).IsAlmostEqualTo(currentEnd, tolerance) ||
                    lines[i].GetEndPoint(1).IsAlmostEqualTo(currentEnd, tolerance))
                {
                    return i;
                }
            }
            return -1;
        }

        #endregion

        #region Utilities

        private bool IsPointInPolygon(XYZ point, List<XYZ> polygon)
        {
            if (polygon.Count < 3) return false;

            int count = 0;
            int n = polygon.Count;

            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                XYZ pi = polygon[i];
                XYZ pj = polygon[j];

                if (((pi.Y > point.Y) != (pj.Y > point.Y)) &&
                    (point.X < (pj.X - pi.X) * (point.Y - pi.Y) / (pj.Y - pi.Y) + pi.X))
                {
                    count++;
                }
            }

            return (count % 2) == 1;
        }

        private double CalculateLoopArea(List<XYZ> loop)
        {
            if (loop.Count < 3) return 0;

            double area = 0;
            int n = loop.Count;

            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                area += loop[i].X * loop[j].Y;
                area -= loop[j].X * loop[i].Y;
            }

            return Math.Abs(area) / 2.0;
        }

        public CurveLoop CreateCurveLoopFromPoints(List<XYZ> points)
        {
            if (points.Count < 3) return null;

            var curves = new List<Curve>();
            for (int i = 0; i < points.Count; i++)
            {
                int next = (i + 1) % points.Count;
                if (!points[i].IsAlmostEqualTo(points[next], LINE_JOIN_TOLERANCE))
                {
                    curves.Add(Line.CreateBound(points[i], points[next]));
                }
            }

            try { return CurveLoop.Create(curves); }
            catch { return null; }
        }

        public CurveLoop ConvertToCurveLoop(CadOpeningInfo info)
        {
            var points = info.BoundaryPoints.Select(t => new XYZ(t.Item1, t.Item2, t.Item3)).ToList();
            return CreateCurveLoopFromPoints(points);
        }

        #endregion
    }

    public class CadLineInfo
    {
        public Line Line { get; set; }
        public string LayerName { get; set; }
    }

    /// <summary>
    /// Thông tin đầy đủ của một dấu X marker
    /// </summary>
    public class XMarkerInfo
    {
        /// <summary>Giao điểm 2 nét (tâm dấu X)</summary>
        public XYZ Center { get; set; }
        /// <summary>4 đầu mút của 2 nét</summary>
        public List<XYZ> Endpoints { get; set; }
        /// <summary>Nét 1 của dấu X</summary>
        public Line Line1 { get; set; }
        /// <summary>Nét 2 của dấu X</summary>
        public Line Line2 { get; set; }
    }
}
