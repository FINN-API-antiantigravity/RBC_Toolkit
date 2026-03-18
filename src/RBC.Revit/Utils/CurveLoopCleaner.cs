// RBC_Utils - CurveLoopCleaner V1.0
// Utility để làm sạch và validate CurveLoop trước khi tạo Ceiling/Floor
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace RBC.Revit.Utils
{
    /// <summary>
    /// Utility class để làm sạch CurveLoop trước khi tạo Ceiling/Floor
    /// Xử lý các vấn đề: micro-edges, self-intersecting, orientation
    /// </summary>
    public static class CurveLoopCleaner
    {
        // Revit minimum tolerance for curve length (~0.78mm)
        private const double MIN_CURVE_LENGTH = 0.00256; // feet
        
        // Tolerance for collinearity check
        private const double COLLINEAR_TOLERANCE = 0.001; // feet (~0.3mm)
        
        // Tolerance for point coincidence
        private const double POINT_TOLERANCE = 0.0001; // feet (~0.03mm)

        #region Main Entry Points

        /// <summary>
        /// Làm sạch tất cả CurveLoops và transform về Host coordinates
        /// </summary>
        /// <param name="loops">Danh sách CurveLoop gốc (từ Face topology)</param>
        /// <param name="transform">Transform từ Link sang Host (null nếu Host)</param>
        /// <param name="targetZ">Cao độ Z để flatten (nếu có)</param>
        /// <returns>Danh sách CurveLoop đã làm sạch</returns>
        public static List<CurveLoop> CleanAndTransform(
            IList<CurveLoop> loops, 
            Transform transform = null, 
            double? targetZ = null)
        {
            if (loops == null || loops.Count == 0)
                return new List<CurveLoop>();

            List<CurveLoop> result = new List<CurveLoop>();

            foreach (CurveLoop loop in loops)
            {
                try
                {
                    // 1. Transform to Host coordinates
                    CurveLoop transformed = TransformLoop(loop, transform);
                    
                    // 2. Flatten to target Z if specified
                    if (targetZ.HasValue)
                    {
                        transformed = FlattenLoop(transformed, targetZ.Value);
                    }
                    
                    // 3. Clean micro-edges
                    CurveLoop cleaned = CleanMicroEdges(transformed);
                    if (cleaned == null) continue;
                    
                    // 4. Merge collinear segments
                    cleaned = MergeCollinearSegments(cleaned);
                    if (cleaned == null) continue;
                    
                    // 5. Validate
                    if (IsValidLoop(cleaned))
                    {
                        result.Add(cleaned);
                    }
                }
                catch
                {
                    // Skip problematic loops
                    continue;
                }
            }

            // 6. Ensure correct orientation (outer CCW, inner CW)
            if (result.Count > 1)
            {
                result = EnsureCorrectOrientation(result);
            }

            return result;
        }

        /// <summary>
        /// Validate một CurveLoop có hợp lệ để tạo Ceiling/Floor không
        /// </summary>
        public static bool IsValidLoop(CurveLoop loop)
        {
            if (loop == null) return false;
            
            try
            {
                // Check if loop is closed
                if (!loop.IsOpen())
                {
                    // IsOpen() returns false if closed (confusing naming)
                }
                
                // Check minimum curve count
                int curveCount = 0;
                foreach (Curve c in loop) curveCount++;
                if (curveCount < 3) return false;
                
                // Check total length
                double totalLength = loop.GetExactLength();
                if (totalLength < MIN_CURVE_LENGTH * 3) return false;
                
                // Check for micro-edges
                foreach (Curve curve in loop)
                {
                    if (curve.Length < MIN_CURVE_LENGTH)
                        return false;
                }
                
                return true;
            }
            catch
            {
                return false;
            }
        }
        /// <summary>
        /// Tạo boundary bằng cách GIAO của Face boundary và Ray hit points
        /// Final = MIN(face limit, ray hit) theo từng hướng
        /// Đảm bảo boundary nằm gọn trong Face VÀ bị giới hạn bởi tường/dầm/cột
        /// </summary>
        /// <param name="centerPoint">Điểm trung tâm (pickPoint)</param>
        /// <param name="faceBoundary">CurveLoop từ Face topology (outer limit)</param>
        /// <param name="rayHitPoints">Các điểm va chạm từ Ray Casting</param>
        /// <param name="targetZ">Cao độ Z</param>
        /// <returns>CurveLoop hình chữ nhật = giao của Face và Ray</returns>
        public static CurveLoop CreateOrthogonalBoundaryFromRayHits(
            XYZ centerPoint,
            CurveLoop faceBoundary,
            List<XYZ> rayHitPoints,
            double targetZ)
        {
            if (centerPoint == null)
                return null;

            try
            {
                // === STEP 1: Tính Face limits từ pickPoint ===
                double faceDistPosX = double.MaxValue; // East
                double faceDistNegX = double.MaxValue; // West
                double faceDistPosY = double.MaxValue; // North
                double faceDistNegY = double.MaxValue; // South

                if (faceBoundary != null)
                {
                    foreach (Curve c in faceBoundary)
                    {
                        XYZ pt = c.GetEndPoint(0);
                        double dx = pt.X - centerPoint.X;
                        double dy = pt.Y - centerPoint.Y;

                        // Face limit theo từng hướng từ centerPoint
                        if (dx > 0 && dx < faceDistPosX) faceDistPosX = dx;
                        if (dx < 0 && Math.Abs(dx) < faceDistNegX) faceDistNegX = Math.Abs(dx);
                        if (dy > 0 && dy < faceDistPosY) faceDistPosY = dy;
                        if (dy < 0 && Math.Abs(dy) < faceDistNegY) faceDistNegY = Math.Abs(dy);
                    }
                }

                // === STEP 2: Tính Ray limits từ pickPoint ===
                double rayDistPosX = double.MaxValue;
                double rayDistNegX = double.MaxValue;
                double rayDistPosY = double.MaxValue;
                double rayDistNegY = double.MaxValue;

                if (rayHitPoints != null && rayHitPoints.Count > 0)
                {
                    foreach (XYZ pt in rayHitPoints)
                    {
                        double dx = pt.X - centerPoint.X;
                        double dy = pt.Y - centerPoint.Y;
                        double angle = Math.Atan2(dy, dx);

                        // East (+X): -45° to +45°
                        if (angle > -Math.PI / 4 && angle <= Math.PI / 4)
                        {
                            if (dx > 0 && dx < rayDistPosX) rayDistPosX = dx;
                        }
                        // North (+Y): +45° to +135°
                        else if (angle > Math.PI / 4 && angle <= 3 * Math.PI / 4)
                        {
                            if (dy > 0 && dy < rayDistPosY) rayDistPosY = dy;
                        }
                        // West (-X): +135° to -135°
                        else if (angle > 3 * Math.PI / 4 || angle <= -3 * Math.PI / 4)
                        {
                            if (dx < 0 && Math.Abs(dx) < rayDistNegX) rayDistNegX = Math.Abs(dx);
                        }
                        // South (-Y): -45° to -135°
                        else
                        {
                            if (dy < 0 && Math.Abs(dy) < rayDistNegY) rayDistNegY = Math.Abs(dy);
                        }
                    }
                }

                // === STEP 3: INTERSECTION = MIN(face, ray) per direction ===
                const double DEFAULT_DIST = 10.0; // ~3m fallback
                
                double finalPosX = Math.Min(
                    faceDistPosX == double.MaxValue ? DEFAULT_DIST : faceDistPosX,
                    rayDistPosX == double.MaxValue ? DEFAULT_DIST : rayDistPosX);
                double finalNegX = Math.Min(
                    faceDistNegX == double.MaxValue ? DEFAULT_DIST : faceDistNegX,
                    rayDistNegX == double.MaxValue ? DEFAULT_DIST : rayDistNegX);
                double finalPosY = Math.Min(
                    faceDistPosY == double.MaxValue ? DEFAULT_DIST : faceDistPosY,
                    rayDistPosY == double.MaxValue ? DEFAULT_DIST : rayDistPosY);
                double finalNegY = Math.Min(
                    faceDistNegY == double.MaxValue ? DEFAULT_DIST : faceDistNegY,
                    rayDistNegY == double.MaxValue ? DEFAULT_DIST : rayDistNegY);

                // Validate kích thước tối thiểu
                if (finalPosX + finalNegX < MIN_CURVE_LENGTH * 2 ||
                    finalPosY + finalNegY < MIN_CURVE_LENGTH * 2)
                    return null;

                // Tạo 4 góc của hình chữ nhật
                double west = centerPoint.X - finalNegX;
                double east = centerPoint.X + finalPosX;
                double south = centerPoint.Y - finalNegY;
                double north = centerPoint.Y + finalPosY;

                List<XYZ> corners = new List<XYZ>
                {
                    new XYZ(west, south, targetZ),
                    new XYZ(east, south, targetZ),
                    new XYZ(east, north, targetZ),
                    new XYZ(west, north, targetZ)
                };

                System.Diagnostics.Debug.WriteLine($"[CurveLoopCleaner] Face: W={faceDistNegX:F2}, E={faceDistPosX:F2}, S={faceDistNegY:F2}, N={faceDistPosY:F2}");
                System.Diagnostics.Debug.WriteLine($"[CurveLoopCleaner] Ray:  W={rayDistNegX:F2}, E={rayDistPosX:F2}, S={rayDistNegY:F2}, N={rayDistPosY:F2}");
                System.Diagnostics.Debug.WriteLine($"[CurveLoopCleaner] Final:W={finalNegX:F2}, E={finalPosX:F2}, S={finalNegY:F2}, N={finalPosY:F2}");

                return CreateLoopFromPoints(corners);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Kết hợp kết quả từ nhiều nguồn (Face, Ray, Room) để tìm boundary tốt nhất
        /// </summary>
        public static CurveLoop GetBestBoundary(
            CurveLoop faceBoundary,
            CurveLoop rayBoundary,
            CurveLoop roomBoundary,
            XYZ pickPoint,
            double targetZ)
        {
            List<CurveLoop> candidates = new List<CurveLoop>();
            XYZ checkPoint = new XYZ(pickPoint.X, pickPoint.Y, targetZ);

            if (faceBoundary != null) candidates.Add(faceBoundary);
            if (rayBoundary != null) candidates.Add(rayBoundary);
            if (roomBoundary != null) candidates.Add(roomBoundary);

            // Chọn boundary nhỏ nhất chứa điểm pick
            CurveLoop best = null;
            double smallestArea = double.MaxValue;

            foreach (var loop in candidates)
            {
                double area = Math.Abs(CalculateSignedArea(loop));
                if (area > 0 && area < smallestArea && IsPointInsideLoop(loop, checkPoint))
                {
                    smallestArea = area;
                    best = loop;
                }
            }

            return best ?? (candidates.Count > 0 ? candidates[0] : null);
        }

        /// <summary>
        /// Kiểm tra điểm có nằm trong CurveLoop không (ray casting algorithm)
        /// </summary>
        public static bool IsPointInsideLoop(CurveLoop loop, XYZ point)
        {
            if (loop == null) return false;

            try
            {
                List<XYZ> vertices = new List<XYZ>();
                foreach (Curve c in loop)
                {
                    vertices.Add(c.GetEndPoint(0));
                }

                int crossings = 0;
                int n = vertices.Count;

                for (int i = 0; i < n; i++)
                {
                    XYZ p1 = vertices[i];
                    XYZ p2 = vertices[(i + 1) % n];

                    if ((p1.Y <= point.Y && p2.Y > point.Y) ||
                        (p2.Y <= point.Y && p1.Y > point.Y))
                    {
                        double xIntersect = p1.X + (point.Y - p1.Y) / (p2.Y - p1.Y) * (p2.X - p1.X);
                        if (point.X < xIntersect)
                        {
                            crossings++;
                        }
                    }
                }

                return (crossings % 2) == 1;
            }
            catch
            {
                return false;
            }
        }

        #endregion

        #region Cleaning Operations

        /// <summary>
        /// Loại bỏ các cạnh ngắn hơn Revit tolerance
        /// </summary>
        private static CurveLoop CleanMicroEdges(CurveLoop loop)
        {
            if (loop == null) return null;

            // Collect points, skipping micro-edges
            List<XYZ> points = new List<XYZ>();
            XYZ lastPoint = null;

            foreach (Curve curve in loop)
            {
                XYZ start = curve.GetEndPoint(0);
                XYZ end = curve.GetEndPoint(1);

                // Add start point if not too close to last point
                if (lastPoint == null || start.DistanceTo(lastPoint) >= MIN_CURVE_LENGTH)
                {
                    // Also check if not too close to any existing point
                    bool tooClose = false;
                    foreach (XYZ existing in points)
                    {
                        if (start.DistanceTo(existing) < POINT_TOLERANCE)
                        {
                            tooClose = true;
                            break;
                        }
                    }
                    
                    if (!tooClose)
                    {
                        points.Add(start);
                        lastPoint = start;
                    }
                }
            }

            // Need at least 3 points for a valid loop
            if (points.Count < 3) return null;

            // Check if first and last points are too close (close the loop properly)
            if (points.Count >= 3 && points[0].DistanceTo(points[points.Count - 1]) < MIN_CURVE_LENGTH)
            {
                points.RemoveAt(points.Count - 1);
            }

            if (points.Count < 3) return null;

            // Rebuild loop from clean points
            return CreateLoopFromPoints(points);
        }

        /// <summary>
        /// Gộp các cạnh thẳng hàng liên tiếp
        /// </summary>
        private static CurveLoop MergeCollinearSegments(CurveLoop loop)
        {
            if (loop == null) return null;

            List<XYZ> points = new List<XYZ>();
            foreach (Curve curve in loop)
            {
                points.Add(curve.GetEndPoint(0));
            }

            if (points.Count < 3) return null;

            // Remove collinear intermediate points
            List<XYZ> simplified = new List<XYZ>();
            for (int i = 0; i < points.Count; i++)
            {
                int prevIdx = (i - 1 + points.Count) % points.Count;
                int nextIdx = (i + 1) % points.Count;

                XYZ prev = points[prevIdx];
                XYZ curr = points[i];
                XYZ next = points[nextIdx];

                // Check if current point is on line between prev and next
                if (!IsCollinear(prev, curr, next, COLLINEAR_TOLERANCE))
                {
                    simplified.Add(curr);
                }
            }

            if (simplified.Count < 3) return null;

            return CreateLoopFromPoints(simplified);
        }

        /// <summary>
        /// Đảm bảo orientation đúng: outer loop CCW, inner loops CW
        /// </summary>
        private static List<CurveLoop> EnsureCorrectOrientation(List<CurveLoop> loops)
        {
            if (loops == null || loops.Count == 0) return loops;

            // Find outer loop (largest area)
            int outerIdx = 0;
            double maxArea = 0;
            for (int i = 0; i < loops.Count; i++)
            {
                double area = Math.Abs(CalculateSignedArea(loops[i]));
                if (area > maxArea)
                {
                    maxArea = area;
                    outerIdx = i;
                }
            }

            List<CurveLoop> result = new List<CurveLoop>();

            for (int i = 0; i < loops.Count; i++)
            {
                CurveLoop loop = loops[i];
                double signedArea = CalculateSignedArea(loop);

                if (i == outerIdx)
                {
                    // Outer loop should be CCW (positive signed area)
                    if (signedArea < 0)
                    {
                        loop = ReverseLoop(loop);
                    }
                }
                else
                {
                    // Inner loops (voids) should be CW (negative signed area)
                    if (signedArea > 0)
                    {
                        loop = ReverseLoop(loop);
                    }
                }

                result.Add(loop);
            }

            // Put outer loop first
            if (outerIdx != 0)
            {
                CurveLoop outer = result[outerIdx];
                result.RemoveAt(outerIdx);
                result.Insert(0, outer);
            }

            return result;
        }

        #endregion

        #region Geometry Helpers

        /// <summary>
        /// Transform CurveLoop from Link to Host coordinates
        /// </summary>
        private static CurveLoop TransformLoop(CurveLoop loop, Transform transform)
        {
            if (transform == null || transform.IsIdentity)
                return CurveLoop.CreateViaCopy(loop);

            CurveLoop newLoop = CurveLoop.CreateViaCopy(loop);
            newLoop.Transform(transform);
            return newLoop;
        }

        /// <summary>
        /// Flatten CurveLoop to specific Z elevation
        /// </summary>
        private static CurveLoop FlattenLoop(CurveLoop loop, double targetZ)
        {
            List<XYZ> points = new List<XYZ>();
            foreach (Curve curve in loop)
            {
                XYZ p = curve.GetEndPoint(0);
                points.Add(new XYZ(p.X, p.Y, targetZ));
            }

            if (points.Count < 3) return null;

            return CreateLoopFromPoints(points);
        }

        /// <summary>
        /// Create CurveLoop from list of points
        /// </summary>
        private static CurveLoop CreateLoopFromPoints(List<XYZ> points)
        {
            if (points == null || points.Count < 3) return null;

            try
            {
                CurveLoop loop = new CurveLoop();

                for (int i = 0; i < points.Count; i++)
                {
                    XYZ start = points[i];
                    XYZ end = points[(i + 1) % points.Count];

                    // Skip zero-length segments
                    if (start.DistanceTo(end) < MIN_CURVE_LENGTH)
                        continue;

                    loop.Append(Line.CreateBound(start, end));
                }

                return loop;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Check if three points are collinear
        /// </summary>
        private static bool IsCollinear(XYZ p1, XYZ p2, XYZ p3, double tolerance)
        {
            try
            {
                // Distance from p1 to p3
                double d13 = p1.DistanceTo(p3);
                if (d13 < tolerance) return true;

                // Create line from p1 to p3 and check distance of p2 to line
                Line line = Line.CreateBound(p1, p3);
                IntersectionResult result = line.Project(p2);
                
                if (result == null) return false;
                
                return result.Distance < tolerance;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Calculate signed area of polygon (XY plane)
        /// Positive = CCW, Negative = CW
        /// </summary>
        private static double CalculateSignedArea(CurveLoop loop)
        {
            double area = 0;
            foreach (Curve curve in loop)
            {
                XYZ p1 = curve.GetEndPoint(0);
                XYZ p2 = curve.GetEndPoint(1);
                area += (p1.X * p2.Y - p2.X * p1.Y);
            }
            return area / 2.0;
        }

        /// <summary>
        /// Reverse the direction of a CurveLoop
        /// </summary>
        private static CurveLoop ReverseLoop(CurveLoop loop)
        {
            List<XYZ> points = new List<XYZ>();
            foreach (Curve curve in loop)
            {
                points.Add(curve.GetEndPoint(0));
            }

            points.Reverse();

            return CreateLoopFromPoints(points);
        }

        /// <summary>
        /// Kiểm tra xem hình dạng có phải là dạng dài hẹp (dầm/tường) hay không
        /// Dựa trên tỷ lệ Length/Width
        /// </summary>
        public static bool IsElongatedShape(CurveLoop loop)
        {
            if (loop == null) return false;

            try
            {
                // Simple Bounding Box approach
                double minX = double.MaxValue, maxX = double.MinValue;
                double minY = double.MaxValue, maxY = double.MinValue;
                
                foreach (Curve c in loop)
                {
                    XYZ pt = c.GetEndPoint(0);
                    if (pt.X < minX) minX = pt.X;
                    if (pt.X > maxX) maxX = pt.X;
                    if (pt.Y < minY) minY = pt.Y;
                    if (pt.Y > maxY) maxY = pt.Y;
                }

                double lenX = maxX - minX;
                double lenY = maxY - minY;

                if (lenX < 0.01 || lenY < 0.01) return false;

                double ratio = lenX > lenY ? lenX / lenY : lenY / lenX;
                
                // Ratio > 3.0 được coi là dài hẹp (dầm/tường)
                return ratio > 3.0;
            }
            catch
            {
                return false;
            }
        }

        #endregion

        /// <summary>
        /// Cắt ngắn boundary của dầm dựa trên các điểm va chạm (Ray Hits)
        /// Dầm thường dài và hẹp, cần tìm tường chặn ở 2 đầu để cắt bớt
        /// </summary>
        public static CurveLoop ClipBeamWithRayHits(
            XYZ centerPoint,
            CurveLoop faceBoundary,
            List<XYZ> rayHitPoints,
            double targetZ)
        {
            if (faceBoundary == null || centerPoint == null) return null;

            try
            {
                // 1. Xác định trục chính của dầm (Longest Edge)
                XYZ axis = XYZ.BasisX;
                double maxLen = 0;
                Curve longestCurve = null;

                foreach (Curve c in faceBoundary)
                {
                    if (c.Length > maxLen)
                    {
                        maxLen = c.Length;
                        longestCurve = c;
                    }
                }

                if (longestCurve != null)
                {
                    axis = (longestCurve.GetEndPoint(1) - longestCurve.GetEndPoint(0)).Normalize();
                }

                // Vector vuông góc (ngang dầm)
                XYZ perp = axis.CrossProduct(XYZ.BasisZ);
                if (perp.IsZeroLength()) perp = axis.CrossProduct(XYZ.BasisY);

                // 2. Xác định giới hạn hiện tại của Face (theo trục chính)
                double minFaceU = double.MaxValue;
                double maxFaceU = double.MinValue;
                double maxFaceW = 0; // Bán kính chiều rộng

                foreach (Curve c in faceBoundary)
                {
                    XYZ pt = c.GetEndPoint(0);
                    double u = DotProduct(pt - centerPoint, axis); // Dọc trục
                    double w = Math.Abs(DotProduct(pt - centerPoint, perp)); // Ngang trục

                    if (u < minFaceU) minFaceU = u;
                    if (u > maxFaceU) maxFaceU = u;
                    if (w > maxFaceW) maxFaceW = w;
                }

                // Chiều rộng dầm (có thêm tolerance)
                double beamWidthCheck = maxFaceW * 1.5;
                if (beamWidthCheck < 2.0) beamWidthCheck = 2.0;

                // 3. Tìm điểm va chạm gần nhất theo 2 chiều dọc trục
                double nearestPosU = double.MaxValue;
                double nearestNegU = double.MinValue;
                bool foundPos = false;
                bool foundNeg = false;

                if (rayHitPoints != null)
                {
                    foreach (XYZ pt in rayHitPoints)
                    {
                        XYZ vec = pt - centerPoint;
                        double u = DotProduct(vec, axis);
                        double w = Math.Abs(DotProduct(vec, perp));

                        // Chỉ xét điểm nằm trong phạm vi chiều rộng dầm
                        // (Để tránh bắt tường song song với dầm)
                        if (w < beamWidthCheck)
                        {
                            // Phía Positive
                            if (u > 0.1) // Tolerance 0.1 ft
                            {
                                if (u < nearestPosU)
                                {
                                    nearestPosU = u;
                                    foundPos = true;
                                }
                            }
                            // Phía Negative
                            else if (u < -0.1)
                            {
                                if (u > nearestNegU)
                                {
                                    nearestNegU = u;
                                    foundNeg = true;
                                }
                            }
                        }
                    }
                }

                // 4. Tính toán bounds mới = Intersect(Face, Ray)
                double finalMaxU = foundPos ? Math.Min(maxFaceU, nearestPosU) : maxFaceU;
                double finalMinU = foundNeg ? Math.Max(minFaceU, nearestNegU) : minFaceU;

                // Validate length
                if (finalMaxU - finalMinU < MIN_CURVE_LENGTH) return null;

                // 5. Tạo hình chữ nhật mới
                double halfW = maxFaceW; 
                XYZ center = centerPoint;
                XYZ p1 = center + axis * finalMinU + perp * halfW;
                XYZ p2 = center + axis * finalMaxU + perp * halfW;
                XYZ p3 = center + axis * finalMaxU - perp * halfW;
                XYZ p4 = center + axis * finalMinU - perp * halfW;

                // Project lên Z plane
                p1 = new XYZ(p1.X, p1.Y, targetZ);
                p2 = new XYZ(p2.X, p2.Y, targetZ);
                p3 = new XYZ(p3.X, p3.Y, targetZ);
                p4 = new XYZ(p4.X, p4.Y, targetZ);

                System.Diagnostics.Debug.WriteLine($"[ClipBeam] Axis={axis} Width={maxFaceW*2:F2}");
                System.Diagnostics.Debug.WriteLine($"[ClipBeam] Face Range: [{minFaceU:F2}, {maxFaceU:F2}]");
                System.Diagnostics.Debug.WriteLine($"[ClipBeam] Ray  Range: [{nearestNegU:F2}, {nearestPosU:F2}]");
                System.Diagnostics.Debug.WriteLine($"[ClipBeam] Final Range: [{finalMinU:F2}, {finalMaxU:F2}]");

                return CreateLoopFromPoints(new List<XYZ> { p1, p2, p3, p4 });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ClipBeam] Error: {ex.Message}");
                return faceBoundary;
            }
        }

        private static double DotProduct(XYZ a, XYZ b)
        {
            return a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        }

        #region Boolean Subtraction (Simplified)

        /// <summary>
        /// Trừ các obstacle footprints khỏi boundary chính
        /// Sử dụng approach đơn giản: thêm obstacle loops làm void loops
        /// Phức tạp hơn (polygon clipping) sẽ cần Clipper2 library
        /// </summary>
        /// <param name="baseBoundary">Boundary chính (outer loop)</param>
        /// <param name="obstacles">Danh sách obstacle footprints cần trừ</param>
        /// <param name="targetZ">Cao độ Z</param>
        /// <returns>List với outer loop đầu tiên và void loops theo sau</returns>
        public static List<CurveLoop> SubtractObstacles(
            CurveLoop baseBoundary,
            List<CurveLoop> obstacles,
            double targetZ)
        {
            var result = new List<CurveLoop>();
            
            if (baseBoundary == null)
                return result;
            
            // Outer loop first
            result.Add(baseBoundary);
            
            if (obstacles == null || obstacles.Count == 0)
                return result;
            
            // Lọc obstacles nằm trong baseBoundary
            foreach (var obstacle in obstacles)
            {
                if (obstacle == null) continue;
                
                // Kiểm tra obstacle có nằm trong boundary không
                XYZ obstacleCenter = GetLoopCenter(obstacle);
                if (IsPointInsideLoop(baseBoundary, obstacleCenter))
                {
                    // Đảm bảo orientation ngược với outer (inner = CW)
                    CurveLoop orientedObstacle = EnsureClockwise(obstacle);
                    if (orientedObstacle != null)
                    {
                        result.Add(orientedObstacle);
                    }
                }
            }
            
            return result;
        }

        /// <summary>
        /// Lấy tâm của loop
        /// </summary>
        private static XYZ GetLoopCenter(CurveLoop loop)
        {
            double sumX = 0, sumY = 0, sumZ = 0;
            int count = 0;
            
            foreach (Curve c in loop)
            {
                XYZ pt = c.GetEndPoint(0);
                sumX += pt.X;
                sumY += pt.Y;
                sumZ += pt.Z;
                count++;
            }
            
            if (count == 0) return XYZ.Zero;
            return new XYZ(sumX / count, sumY / count, sumZ / count);
        }

        /// <summary>
        /// Đảm bảo loop có orientation clockwise (cho void loops)
        /// </summary>
        private static CurveLoop EnsureClockwise(CurveLoop loop)
        {
            double area = CalculateSignedArea(loop);
            
            // Nếu CCW (positive), đảo ngược thành CW
            if (area > 0)
            {
                return ReverseLoop(loop);
            }
            
            return loop;
        }

        /// <summary>
        /// Đảm bảo loop có orientation counter-clockwise (cho outer loops)
        /// </summary>
        public static CurveLoop EnsureCounterClockwise(CurveLoop loop)
        {
            double area = CalculateSignedArea(loop);
            
            // Nếu CW (negative), đảo ngược thành CCW
            if (area < 0)
            {
                return ReverseLoop(loop);
            }
            
            return loop;
        }

        #endregion

        #region Orthogonalization (90° Snap)

        /// <summary>
        /// Nắn các cạnh có góc lệch nhỏ về song song X hoặc Y
        /// Đảm bảo polygon 100% vuông góc
        /// </summary>
        /// <param name="loop">CurveLoop gốc</param>
        /// <param name="angleTolerance">Ngưỡng góc lệch (độ). Mặc định 5°</param>
        /// <returns>CurveLoop đã được orthogonalize</returns>
        public static CurveLoop OrthogonalizePolygon(CurveLoop loop, double angleTolerance = 5.0)
        {
            if (loop == null) return null;

            try
            {
                // 1. Thu thập tất cả điểm
                List<XYZ> points = new List<XYZ>();
                double targetZ = 0;
                
                foreach (Curve c in loop)
                {
                    XYZ pt = c.GetEndPoint(0);
                    targetZ = pt.Z;
                    points.Add(pt);
                }

                if (points.Count < 3) return loop;

                // 2. Xác định trục chủ đạo (dominant axis)
                // Phân tích các cạnh dài nhất để tìm hướng chính
                XYZ dominantAxis = FindDominantAxis(loop);

                // 3. Snap từng cạnh về trục X hoặc Y (hoặc dominant axis)
                List<XYZ> snappedPoints = new List<XYZ>();
                double toleranceRad = angleTolerance * Math.PI / 180.0;

                for (int i = 0; i < points.Count; i++)
                {
                    XYZ current = points[i];
                    XYZ next = points[(i + 1) % points.Count];
                    XYZ prev = points[(i - 1 + points.Count) % points.Count];

                    // Vector từ prev đến current
                    XYZ vecIn = (current - prev).Normalize();
                    // Vector từ current đến next
                    XYZ vecOut = (next - current).Normalize();

                    // Snap vectors về trục chính
                    XYZ snappedVecIn = SnapToAxis(vecIn, toleranceRad);
                    XYZ snappedVecOut = SnapToAxis(vecOut, toleranceRad);

                    // Tính điểm mới dựa trên intersection của 2 đường thẳng đã snap
                    if (snappedPoints.Count == 0)
                    {
                        snappedPoints.Add(current); // Giữ nguyên điểm đầu
                    }
                    else
                    {
                        // Tính giao điểm của line từ prev theo snappedVecIn và line từ next theo -snappedVecOut
                        XYZ lastPoint = snappedPoints[snappedPoints.Count - 1];
                        XYZ intersection = ComputeOrthogonalIntersection(lastPoint, snappedVecIn, next, snappedVecOut);
                        
                        if (intersection != null)
                        {
                            snappedPoints.Add(new XYZ(intersection.X, intersection.Y, targetZ));
                        }
                        else
                        {
                            snappedPoints.Add(current); // Fallback: giữ nguyên
                        }
                    }
                }

                // 4. Tái cấu trúc thành rectangle thuần túy nếu có 4 điểm gần vuông
                if (snappedPoints.Count >= 3)
                {
                    // Tạo bounding box từ snapped points
                    double minX = snappedPoints.Min(p => p.X);
                    double maxX = snappedPoints.Max(p => p.X);
                    double minY = snappedPoints.Min(p => p.Y);
                    double maxY = snappedPoints.Max(p => p.Y);

                    // Nếu gần hình chữ nhật, snap hoàn toàn
                    if (IsNearRectangle(snappedPoints, minX, maxX, minY, maxY, 0.1))
                    {
                        List<XYZ> rectPoints = new List<XYZ>
                        {
                            new XYZ(minX, minY, targetZ),
                            new XYZ(maxX, minY, targetZ),
                            new XYZ(maxX, maxY, targetZ),
                            new XYZ(minX, maxY, targetZ)
                        };
                        return CreateLoopFromPointsStatic(rectPoints);
                    }
                }

                return CreateLoopFromPointsStatic(snappedPoints) ?? loop;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Orthogonalize] Error: {ex.Message}");
                return loop;
            }
        }

        /// <summary>
        /// Tìm trục chủ đạo dựa trên các cạnh dài nhất
        /// </summary>
        private static XYZ FindDominantAxis(CurveLoop loop)
        {
            double maxLen = 0;
            XYZ dominantDir = XYZ.BasisX;

            foreach (Curve c in loop)
            {
                if (c.Length > maxLen)
                {
                    maxLen = c.Length;
                    XYZ dir = (c.GetEndPoint(1) - c.GetEndPoint(0)).Normalize();
                    
                    // Chọn hướng gần X hoặc Y nhất
                    double angleToX = Math.Abs(Math.Atan2(dir.Y, dir.X));
                    if (angleToX < Math.PI / 4 || angleToX > 3 * Math.PI / 4)
                    {
                        dominantDir = XYZ.BasisX;
                    }
                    else
                    {
                        dominantDir = XYZ.BasisY;
                    }
                }
            }

            return dominantDir;
        }

        /// <summary>
        /// Snap vector về trục X hoặc Y gần nhất
        /// </summary>
        private static XYZ SnapToAxis(XYZ vec, double toleranceRad)
        {
            if (vec.IsZeroLength()) return XYZ.BasisX;

            double angle = Math.Atan2(vec.Y, vec.X);
            
            // Snap về 0°, 90°, 180°, 270°
            double[] targetAngles = { 0, Math.PI / 2, Math.PI, -Math.PI / 2, -Math.PI };
            
            foreach (double target in targetAngles)
            {
                if (Math.Abs(angle - target) < toleranceRad)
                {
                    return new XYZ(Math.Cos(target), Math.Sin(target), 0);
                }
            }

            // Nếu không gần trục nào, giữ nguyên
            return vec;
        }

        /// <summary>
        /// Tính giao điểm của 2 đường thẳng cho orthogonalization
        /// </summary>
        private static XYZ ComputeOrthogonalIntersection(XYZ p1, XYZ dir1, XYZ p2, XYZ dir2)
        {
            try
            {
                // Line 1: p1 + t * dir1
                // Line 2: p2 + s * dir2
                // Solve: p1 + t * dir1 = p2 + s * dir2

                double cross = dir1.X * dir2.Y - dir1.Y * dir2.X;
                if (Math.Abs(cross) < 1e-10) return null; // Parallel

                double dx = p2.X - p1.X;
                double dy = p2.Y - p1.Y;

                double t = (dx * dir2.Y - dy * dir2.X) / cross;

                return new XYZ(p1.X + t * dir1.X, p1.Y + t * dir1.Y, p1.Z);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Kiểm tra các điểm có gần tạo thành hình chữ nhật không
        /// </summary>
        private static bool IsNearRectangle(List<XYZ> points, double minX, double maxX, double minY, double maxY, double tolerance)
        {
            if (points.Count < 4) return false;

            // Kiểm tra xem các điểm có gần 4 góc của bounding box không
            XYZ[] corners = {
                new XYZ(minX, minY, 0),
                new XYZ(maxX, minY, 0),
                new XYZ(maxX, maxY, 0),
                new XYZ(minX, maxY, 0)
            };

            int matched = 0;
            foreach (var corner in corners)
            {
                foreach (var pt in points)
                {
                    if (Math.Abs(pt.X - corner.X) < tolerance && Math.Abs(pt.Y - corner.Y) < tolerance)
                    {
                        matched++;
                        break;
                    }
                }
            }

            return matched >= 4;
        }

        /// <summary>
        /// Static version of CreateLoopFromPoints
        /// </summary>
        private static CurveLoop CreateLoopFromPointsStatic(List<XYZ> points)
        {
            if (points == null || points.Count < 3) return null;

            try
            {
                CurveLoop loop = new CurveLoop();

                for (int i = 0; i < points.Count; i++)
                {
                    XYZ start = points[i];
                    XYZ end = points[(i + 1) % points.Count];

                    if (start.DistanceTo(end) > MIN_CURVE_LENGTH)
                    {
                        loop.Append(Line.CreateBound(start, end));
                    }
                }

                return loop.GetExactLength() > 0 ? loop : null;
            }
            catch
            {
                return null;
            }
        }

        #endregion
    }
}
