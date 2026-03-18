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
            
            // Lọc lines theo chiều dài hợp lệ cho dấu X
            // < 30mm (0.098 ft): noise/annotation lines → phantom shafts
            // > 3000mm (9.84 ft): structural lines, không phải dấu X
            const double MIN_X_LINE_LENGTH = 0.098; // ~30mm
            const double MAX_X_LINE_LENGTH = 9.84;  // ~3000mm
            var validLines = lines.Where(l => l.Length >= MIN_X_LINE_LENGTH && l.Length <= MAX_X_LINE_LENGTH).ToList();
            int filteredCount = lines.Count - validLines.Count;
            if (filteredCount > 0)
                DebugRejections.Add($"LENGTH_FILTER: {filteredCount} lines bị loại (< 30mm hoặc > 3000mm)");

            // Khử duplicate lines (cùng start+end hoặc ngược lại)
            var uniqueLines = DeduplicateLines(validLines);
            DebugUniqueLineCount = uniqueLines.Count;

            var lineGroups = GroupLinesByProximity(uniqueLines, 5.0); // ~150cm — mở rộng để bắt dấu X lớn
            DebugGroupCount = lineGroups.Count;

            foreach (var group in lineGroups)
            {
                if (group.Count >= 2)
                {
                    // Tìm TẤT CẢ cặp lines hợp lệ trong group (không chỉ best)
                    var candidates = new List<(XMarkerInfo marker, double score, int lineIdx1, int lineIdx2)>();

                    for (int i = 0; i < group.Count - 1 && markers.Count < 500; i++)
                    {
                        for (int j = i + 1; j < group.Count && markers.Count < 500; j++)
                        {
                            var result = ValidateXMarkerPair(group[i], group[j]);
                            if (result != null)
                            {
                                double lengthRatio = Math.Min(group[i].Length, group[j].Length) / 
                                                    Math.Max(group[i].Length, group[j].Length);
                                double score = (1.0 - lengthRatio) + 
                                              Math.Abs(result.T - 0.5) + 
                                              Math.Abs(result.S - 0.5);

                                var endpoints = new List<XYZ>
                                {
                                    group[i].GetEndPoint(0),
                                    group[i].GetEndPoint(1),
                                    group[j].GetEndPoint(0),
                                    group[j].GetEndPoint(1)
                                };

                                var marker = new XMarkerInfo
                                {
                                    Center = result.Intersection,
                                    Endpoints = endpoints,
                                    Line1 = group[i],
                                    Line2 = group[j]
                                };

                                candidates.Add((marker, score, i, j));
                            }
                        }
                    }

                    // Sắp xếp theo score (tốt nhất trước) và greedy assign
                    var usedLineIndices = new HashSet<int>();
                    foreach (var (marker, score, idx1, idx2) in candidates.OrderBy(c => c.score))
                    {
                        // Mỗi line chỉ dùng 1 lần (tránh 1 line tạo nhiều X giả)
                        if (usedLineIndices.Contains(idx1) || usedLineIndices.Contains(idx2))
                            continue;

                        bool isDuplicate = markers.Any(m => m.Center.DistanceTo(marker.Center) < X_MARKER_TOLERANCE * 3);
                        if (!isDuplicate)
                        {
                            markers.Add(marker);
                            usedLineIndices.Add(idx1);
                            usedLineIndices.Add(idx2);
                        }
                    }
                }
            }

            return markers;
        }

        /// <summary>
        /// Tìm rectangles từ cặp nét SONG SONG chỉ khi có nét CẮT NGANG chứng minh thuộc dấu X.
        /// An toàn: không match nhầm nét cấu kiện khác trùng layer.
        /// </summary>
        public List<List<XYZ>> FindParallelPairRectangles(List<Line> lines, List<XMarkerInfo> existingMarkers)
        {
            var rectangles = new List<List<XYZ>>();
            
            const double MIN_LEN = 0.098; // ~30mm
            const double MAX_LEN = 9.84;  // ~3000mm
            var validLines = lines.Where(l => l.Length >= MIN_LEN && l.Length <= MAX_LEN).ToList();

            var usedIndices = new HashSet<int>();

            for (int i = 0; i < validLines.Count && rectangles.Count < 500; i++)
            {
                if (usedIndices.Contains(i)) continue;

                Line l1 = validLines[i];
                XYZ d1 = (l1.GetEndPoint(1) - l1.GetEndPoint(0)).Normalize();

                for (int j = i + 1; j < validLines.Count; j++)
                {
                    if (usedIndices.Contains(j)) continue;

                    Line l2 = validLines[j];
                    XYZ d2 = (l2.GetEndPoint(1) - l2.GetEndPoint(0)).Normalize();

                    // Check 1: Song song (cross product ≈ 0)
                    double cross = Math.Abs(d1.X * d2.Y - d1.Y * d2.X);
                    if (cross > 0.15) continue;

                    // Check 2: Chiều dài tương đương
                    double lenRatio = Math.Min(l1.Length, l2.Length) / Math.Max(l1.Length, l2.Length);
                    if (lenRatio < 0.5) continue;

                    // Check 3: Khoảng cách hợp lý
                    XYZ mid1 = (l1.GetEndPoint(0) + l1.GetEndPoint(1)) / 2.0;
                    XYZ mid2 = (l2.GetEndPoint(0) + l2.GetEndPoint(1)) / 2.0;
                    double midDist = mid1.DistanceTo(mid2);
                    double maxLinLen = Math.Max(l1.Length, l2.Length);
                    if (midDist < 0.033 || midDist > maxLinLen * 2.0) continue;

                    // Check 4: Không trùng X marker đã tìm
                    XYZ center = (mid1 + mid2) / 2.0;
                    bool alreadyFound = existingMarkers.Any(m => m.Center.DistanceTo(center) < 0.5);
                    if (alreadyFound) continue;

                    // ★ CHECK AN TOÀN: Phải có nét CẮT NGANG cả 2 nét song song
                    bool hasCrossingEvidence = HasCrossingLineBetween(l1, l2, validLines, i, j);
                    if (!hasCrossingEvidence) continue;

                    // Tạo rectangle từ 4 endpoints
                    var endpoints = new List<XYZ>
                    {
                        l1.GetEndPoint(0), l1.GetEndPoint(1),
                        l2.GetEndPoint(0), l2.GetEndPoint(1)
                    };

                    double minX = endpoints.Min(p => p.X);
                    double maxX = endpoints.Max(p => p.X);
                    double minY = endpoints.Min(p => p.Y);
                    double maxY = endpoints.Max(p => p.Y);

                    if (maxX - minX < 0.01 || maxY - minY < 0.01) continue;

                    var rect = new List<XYZ>
                    {
                        new XYZ(minX, minY, 0), new XYZ(maxX, minY, 0),
                        new XYZ(maxX, maxY, 0), new XYZ(minX, maxY, 0)
                    };

                    // Kiểm tra trùng
                    bool isDup = rectangles.Any(r =>
                    {
                        XYZ rc = new XYZ(r.Average(p => p.X), r.Average(p => p.Y), 0);
                        return rc.DistanceTo(center) < 0.3;
                    });
                    if (isDup) continue;

                    rectangles.Add(rect);
                    usedIndices.Add(i);
                    usedIndices.Add(j);
                    break;
                }
            }

            return rectangles;
        }

        /// <summary>
        /// Kiểm tra có nét cắt ngang cả 2 nét song song (chứng minh thuộc dấu X)
        /// </summary>
        private bool HasCrossingLineBetween(Line l1, Line l2, List<Line> allLines, int skipI, int skipJ)
        {
            XYZ mid1 = (l1.GetEndPoint(0) + l1.GetEndPoint(1)) / 2.0;
            XYZ mid2 = (l2.GetEndPoint(0) + l2.GetEndPoint(1)) / 2.0;
            XYZ center = (mid1 + mid2) / 2.0;
            double searchRadius = Math.Max(l1.Length, l2.Length) * 1.5;

            XYZ d1 = (l1.GetEndPoint(1) - l1.GetEndPoint(0)).Normalize();

            for (int k = 0; k < allLines.Count; k++)
            {
                if (k == skipI || k == skipJ) continue;

                Line candidate = allLines[k];
                XYZ midC = (candidate.GetEndPoint(0) + candidate.GetEndPoint(1)) / 2.0;
                
                // Nét phải gần vùng cặp song song
                if (midC.DistanceTo(center) > searchRadius) continue;

                // Nét phải KHÔNG song song với cặp (phải cắt ngang)
                XYZ dC = (candidate.GetEndPoint(1) - candidate.GetEndPoint(0)).Normalize();
                double crossAngle = Math.Abs(d1.X * dC.Y - d1.Y * dC.X);
                if (crossAngle < 0.15) continue; // Song song → skip

                // Nét cắt ngang tồn tại → cặp song song thuộc dấu X
                return true;
            }

            return false;
        }

        /// <summary>
        /// Mở rộng rectangles từ X markers ra nét song song bao ngoài (nếu có).
        /// Trả về rectangles mới (đã expand) thay thế rectangles gốc.
        /// </summary>
        public List<List<XYZ>> ExpandRectsWithParallelLines(
            List<List<XYZ>> xRects, List<XMarkerInfo> xMarkers, List<Line> allLines)
        {
            var result = new List<List<XYZ>>();

            for (int r = 0; r < xRects.Count; r++)
            {
                var rect = xRects[r];
                if (r >= xMarkers.Count)
                {
                    result.Add(rect);
                    continue;
                }

                var marker = xMarkers[r];
                XYZ xCenter = marker.Center;
                double xSize = Math.Max(
                    marker.Endpoints.Max(p => p.X) - marker.Endpoints.Min(p => p.X),
                    marker.Endpoints.Max(p => p.Y) - marker.Endpoints.Min(p => p.Y));
                double searchRadius = xSize * 2.0; // Tìm trong vùng 2x kích thước X

                // Tìm tất cả nét song song gần X marker
                var nearbyParallels = new List<Line>();
                foreach (var line in allLines)
                {
                    XYZ lineMid = (line.GetEndPoint(0) + line.GetEndPoint(1)) / 2.0;
                    if (lineMid.DistanceTo(xCenter) > searchRadius) continue;

                    // Kiểm tra nét có cùng layer/hướng với cạnh X không
                    // Nét phải song song với 1 trong 2 nét X
                    XYZ lineDir = (line.GetEndPoint(1) - line.GetEndPoint(0)).Normalize();
                    XYZ xDir1 = (marker.Line1.GetEndPoint(1) - marker.Line1.GetEndPoint(0)).Normalize();
                    XYZ xDir2 = (marker.Line2.GetEndPoint(1) - marker.Line2.GetEndPoint(0)).Normalize();

                    double cross1 = Math.Abs(lineDir.X * xDir1.Y - lineDir.Y * xDir1.X);
                    double cross2 = Math.Abs(lineDir.X * xDir2.Y - lineDir.Y * xDir2.X);

                    // Nét KHÔNG song song với cả 2 nét X → có thể là boundary
                    // Nét VUÔNG GÓC hoặc gần vuông góc → boundary rõ ràng
                    bool isPerp1 = cross1 > 0.7; // >~45° so với line1
                    bool isPerp2 = cross2 > 0.7;
                    if (!isPerp1 && !isPerp2) continue;

                    nearbyParallels.Add(line);
                }

                if (nearbyParallels.Count >= 2)
                {
                    // Expand rect bằng cách kết hợp endpoints nét // + nét X
                    var allEndpoints = new List<XYZ>();
                    allEndpoints.AddRange(marker.Endpoints);
                    foreach (var pl in nearbyParallels)
                    {
                        allEndpoints.Add(pl.GetEndPoint(0));
                        allEndpoints.Add(pl.GetEndPoint(1));
                    }

                    double minX = allEndpoints.Min(p => p.X);
                    double maxX = allEndpoints.Max(p => p.X);
                    double minY = allEndpoints.Min(p => p.Y);
                    double maxY = allEndpoints.Max(p => p.Y);

                    result.Add(new List<XYZ>
                    {
                        new XYZ(minX, minY, 0), new XYZ(maxX, minY, 0),
                        new XYZ(maxX, maxY, 0), new XYZ(minX, maxY, 0)
                    });
                }
                else
                {
                    // Không có nét // → giữ rect gốc
                    result.Add(rect);
                }
            }

            return result;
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
                return null;

            // === Tính giao điểm ===
            double t = ((p3.X - p1.X) * d2y - (p3.Y - p1.Y) * d2x) / cross;
            double s = ((p3.X - p1.X) * d1y - (p3.Y - p1.Y) * d1x) / cross;

            // === Kiểm tra 2: Giao điểm nằm trên/gần đoạn thẳng ===
            // Nới lỏng: cho phép nét ngắn hơn hoặc dài hơn 1 chút
            if (t < -0.15 || t > 1.15 || s < -0.15 || s > 1.15)
                return null;

            // === Kiểm tra 3: Tỷ lệ chiều dài ===
            // Cho phép lỗ cực dẹt (needle-shaped X marks)
            double len1 = line1.Length;
            double len2 = line2.Length;
            double lengthRatio = Math.Min(len1, len2) / Math.Max(len1, len2);
            if (lengthRatio < 0.15)
                return null;

            // === Kiểm tra 4: Góc giữa 2 nét ===
            XYZ dir1 = new XYZ(d1x, d1y, 0).Normalize();
            XYZ dir2 = new XYZ(d2x, d2y, 0).Normalize();
            double dotProduct = Math.Abs(dir1.DotProduct(dir2));
            double angleDeg = Math.Acos(Math.Min(1.0, dotProduct)) * 180.0 / Math.PI;
            
            // 🔥 Hạ giới hạn góc xuống 1.0° để bắt X siêu hẹp (pattern │╳│)
            if (angleDeg < 1.0 || angleDeg > 95.0)
                return null;

            // === Kiểm tra 5: Symmetry (đối xứng) ===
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
            // Cho phép X rất lệch (1 cạnh rất ngắn so với cạnh kia)
            if (maxDist == 0 || (minDist / maxDist) < 0.05)
                return null;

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
        /// Khử các lines trùng lặp — O(n) bằng HashSet với rounded coordinates
        /// </summary>
        private List<Line> DeduplicateLines(List<Line> lines)
        {
            var unique = new List<Line>();
            var seen = new HashSet<long>();
            const int ROUND = 3; // round to 3 decimals ≈ 0.3mm precision

            foreach (var line in lines)
            {
                var s = line.GetEndPoint(0);
                var e = line.GetEndPoint(1);

                // Hash cả 2 chiều (forward + reverse)
                long h1 = HashLine(s.X, s.Y, e.X, e.Y, ROUND);
                long h2 = HashLine(e.X, e.Y, s.X, s.Y, ROUND);
                long key = Math.Min(h1, h2); // canonical form

                if (seen.Add(key))
                    unique.Add(line);
            }

            return unique;
        }

        private static long HashLine(double x1, double y1, double x2, double y2, int decimals)
        {
            long a = (long)(Math.Round(x1, decimals) * 10000);
            long b = (long)(Math.Round(y1, decimals) * 10000);
            long c = (long)(Math.Round(x2, decimals) * 10000);
            long d = (long)(Math.Round(y2, decimals) * 10000);
            // Combine with prime multipliers
            return a * 1000003L + b * 1000033L + c * 1000037L + d * 1000039L;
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

        /// <summary>
        /// Tạo hộp chữ nhật định hướng (OBB) bằng cách "Neo tâm" tại dấu X và "Hút biên" vào các nét bao ngoài.
        /// Giải quyết Vấn đề #5 mà KHÔNG gây lỗi Giant Shaft.
        /// Tự động sinh các nét ngang/dọc bị thiếu dựa trên giới hạn của nét song song.
        /// </summary>
        public List<XYZ> CreateSmartRectanglePoints(XMarkerInfo marker, List<Line> allLines)
        {
            if (marker == null) return null;

            XYZ center = marker.Center;
            XYZ p1 = marker.Line1.GetEndPoint(0), p2 = marker.Line1.GetEndPoint(1);
            XYZ p3 = marker.Line2.GetEndPoint(0), p4 = marker.Line2.GetEndPoint(1);

            // 1. Dựng Trục tọa độ cục bộ (OBB) dựa trên đường phân giác chữ X
            XYZ v1 = (p2 - p1).Normalize();
            XYZ v2 = (p4 - p3).Normalize();
            if (v1.DotProduct(v2) < 0) v2 = -v2;

            XYZ axisY = (v1 + v2).Normalize();
            XYZ axisX = new XYZ(-axisY.Y, axisY.X, 0).Normalize();

            // 2. Gom các nét lân cận (bán kính hẹp = nửa độ dài X + ~500mm)
            double searchRadius = Math.Max(marker.Line1.Length, marker.Line2.Length) / 2.0 + 1.64;
            var localLines = allLines.Where(l =>
                l.GetEndPoint(0).DistanceTo(center) < searchRadius ||
                l.GetEndPoint(1).DistanceTo(center) < searchRadius).ToList();

            // Sửa trục trinh sát bằng nét biên rõ rệt nhất (nếu có)
            XYZ dirY = axisY, dirX = axisX;
            var bounds = localLines
                .Where(l => l != marker.Line1 && l != marker.Line2)
                .OrderByDescending(l => l.Length).ToList();
            foreach (var l in bounds)
            {
                XYZ dir = (l.GetEndPoint(1) - l.GetEndPoint(0)).Normalize();
                if (Math.Abs(dir.DotProduct(axisY)) > 0.96) { dirY = dir; dirX = new XYZ(-dir.Y, dir.X, 0).Normalize(); break; }
                if (Math.Abs(dir.DotProduct(axisX)) > 0.96) { dirX = dir; dirY = new XYZ(-dir.X, dir.Y, 0).Normalize(); break; }
            }

            // 3. Hình bao cơ sở từ dấu X
            double oMinX = double.MaxValue, oMaxX = double.MinValue;
            double oMinY = double.MaxValue, oMaxY = double.MinValue;
            foreach (var p in new[] { p1, p2, p3, p4 })
            {
                double px = (p - center).DotProduct(dirX);
                double py = (p - center).DotProduct(dirY);
                if (px < oMinX) oMinX = px; if (px > oMaxX) oMaxX = px;
                if (py < oMinY) oMinY = py; if (py > oMaxY) oMaxY = py;
            }

            // 4. SMART SNAP: Hút biên vào nét song song lân cận (tầm 300mm → tránh Giant Shaft)
            double snapTol = 0.98; // ~300mm

            foreach (var line in localLines)
            {
                if (line == marker.Line1 || line == marker.Line2) continue;

                XYZ lp1 = line.GetEndPoint(0), lp2 = line.GetEndPoint(1);
                XYZ lDir = (lp2 - lp1).Normalize();

                // Nét SONG SONG TRỤC DỌC → hút 2 bên sườn
                if (Math.Abs(lDir.DotProduct(dirY)) > 0.98)
                {
                    double cx = ((lp1 + lp2) / 2.0 - center).DotProduct(dirX);
                    double py1 = (lp1 - center).DotProduct(dirY);
                    double py2 = (lp2 - center).DotProduct(dirY);

                    if (Math.Max(py1, py2) < oMinY - snapTol || Math.Min(py1, py2) > oMaxY + snapTol) continue;

                    if (cx < 0 && Math.Abs(cx - oMinX) < snapTol)
                    {
                        oMinX = cx;
                        oMinY = Math.Min(oMinY, Math.Min(py1, py2));
                        oMaxY = Math.Max(oMaxY, Math.Max(py1, py2));
                    }
                    if (cx > 0 && Math.Abs(cx - oMaxX) < snapTol)
                    {
                        oMaxX = cx;
                        oMinY = Math.Min(oMinY, Math.Min(py1, py2));
                        oMaxY = Math.Max(oMaxY, Math.Max(py1, py2));
                    }
                }

                // Nét SONG SONG TRỤC NGANG → hút nắp trên/dưới
                if (Math.Abs(lDir.DotProduct(dirX)) > 0.98)
                {
                    double cy = ((lp1 + lp2) / 2.0 - center).DotProduct(dirY);
                    double px1 = (lp1 - center).DotProduct(dirX);
                    double px2 = (lp2 - center).DotProduct(dirX);

                    if (Math.Max(px1, px2) < oMinX - snapTol || Math.Min(px1, px2) > oMaxX + snapTol) continue;

                    if (cy < 0 && Math.Abs(cy - oMinY) < snapTol)
                    {
                        oMinY = cy;
                        oMinX = Math.Min(oMinX, Math.Min(px1, px2));
                        oMaxX = Math.Max(oMaxX, Math.Max(px1, px2));
                    }
                    if (cy > 0 && Math.Abs(cy - oMaxY) < snapTol)
                    {
                        oMaxY = cy;
                        oMinX = Math.Min(oMinX, Math.Min(px1, px2));
                        oMaxX = Math.Max(oMaxX, Math.Max(px1, px2));
                    }
                }
            }

            // 5. Kết xuất 4 góc đóng kín
            XYZ c1 = center + dirX * oMinX + dirY * oMinY;
            XYZ c2 = center + dirX * oMaxX + dirY * oMinY;
            XYZ c3 = center + dirX * oMaxX + dirY * oMaxY;
            XYZ c4 = center + dirX * oMinX + dirY * oMaxY;

            // Kiểm tra kích thước hợp lệ
            if (c1.DistanceTo(c2) < 0.01 || c1.DistanceTo(c4) < 0.01) return null;

            return new List<XYZ> { c1, c2, c3, c4 };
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

        /// <summary>
        /// Group lines bằng spatial grid — O(n) thay vì O(n²)
        /// </summary>
        private List<List<Line>> GroupLinesByProximity(List<Line> lines, double tolerance)
        {
            // Spatial grid: mỗi cell = tolerance x tolerance
            var grid = new Dictionary<long, List<int>>();
            var midpoints = new XYZ[lines.Count];

            for (int i = 0; i < lines.Count; i++)
            {
                midpoints[i] = (lines[i].GetEndPoint(0) + lines[i].GetEndPoint(1)) / 2.0;
                long key = GridKey(midpoints[i].X, midpoints[i].Y, tolerance);
                if (!grid.ContainsKey(key))
                    grid[key] = new List<int>();
                grid[key].Add(i);
            }

            var groups = new List<List<Line>>();
            var used = new bool[lines.Count];

            for (int i = 0; i < lines.Count; i++)
            {
                if (used[i]) continue;

                var group = new List<Line> { lines[i] };
                used[i] = true;

                // Kiểm tra 9 cells lân cận (3x3)
                long cx = (long)Math.Floor(midpoints[i].X / tolerance);
                long cy = (long)Math.Floor(midpoints[i].Y / tolerance);

                for (long dx = -1; dx <= 1; dx++)
                {
                    for (long dy = -1; dy <= 1; dy++)
                    {
                        long neighborKey = (cx + dx) * 1000003L + (cy + dy);
                        if (!grid.ContainsKey(neighborKey)) continue;

                        foreach (int j in grid[neighborKey])
                        {
                            if (used[j] || j == i) continue;
                            if (midpoints[i].DistanceTo(midpoints[j]) < tolerance)
                            {
                                group.Add(lines[j]);
                                used[j] = true;
                            }
                        }
                    }
                }

                groups.Add(group);
            }

            return groups;
        }

        private static long GridKey(double x, double y, double cellSize)
        {
            return (long)Math.Floor(x / cellSize) * 1000003L + (long)Math.Floor(y / cellSize);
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
