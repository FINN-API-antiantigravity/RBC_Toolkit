using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace RBC.Revit.Services
{
    /// <summary>
    /// Service kiểm tra trùng lặp lỗ mở
    /// Nhận diện sàn đã đục lỗ qua 3 phương pháp:
    /// 1. Shaft Opening
    /// 2. Vertical/Floor Opening  
    /// 3. Floor profile có lỗ (edit boundary)
    /// </summary>
    public class OpeningDuplicateChecker
    {
        private readonly Document _doc;
        
        // Tolerance cho việc kiểm tra overlap (5mm)
        private const double OVERLAP_TOLERANCE = 0.0164;

        public OpeningDuplicateChecker(Document doc)
        {
            _doc = doc;
        }

        #region Public Methods

        /// <summary>
        /// Kiểm tra xem vị trí mới đã có lỗ mở chưa
        /// </summary>
        /// <param name="centerPoint">Tâm lỗ mở mới</param>
        /// <param name="newBoundary">Biên dạng lỗ mở mới</param>
        /// <returns>True nếu đã tồn tại lỗ mở tại vị trí này</returns>
        public bool HasExistingOpening(XYZ centerPoint, CurveLoop newBoundary)
        {
            // Tạo BoundingBox từ CurveLoop
            var bbox = GetBoundingBoxFromLoop(newBoundary);
            if (bbox == null) return false;

            // 1. Check Shaft Openings
            if (HasOverlappingShaft(bbox, newBoundary)) return true;

            // 2. Check Vertical/Floor Openings
            if (HasOverlappingFloorOpening(bbox, newBoundary)) return true;

            // 3. Check Floor profile holes
            if (HasFloorProfileHole(centerPoint, newBoundary)) return true;

            return false;
        }

        /// <summary>
        /// Tìm sàn chứa vị trí lỗ mở
        /// </summary>
        public Floor FindFloorAtPosition(XYZ point, double searchRadius = 1.0)
        {
            var floors = new FilteredElementCollector(_doc)
                .OfCategory(BuiltInCategory.OST_Floors)
                .WhereElementIsNotElementType()
                .OfType<Floor>()
                .ToList();

            foreach (var floor in floors)
            {
                var bbox = floor.get_BoundingBox(null);
                if (bbox == null) continue;

                // Kiểm tra điểm nằm trong BoundingBox của sàn (với tolerance)
                if (point.X >= bbox.Min.X - searchRadius && point.X <= bbox.Max.X + searchRadius &&
                    point.Y >= bbox.Min.Y - searchRadius && point.Y <= bbox.Max.Y + searchRadius &&
                    point.Z >= bbox.Min.Z - searchRadius && point.Z <= bbox.Max.Z + searchRadius)
                {
                    return floor;
                }
            }

            return null;
        }

        #endregion

        #region Shaft Opening Check

        /// <summary>
        /// Kiểm tra có Shaft Opening overlap không
        /// </summary>
        private bool HasOverlappingShaft(BoundingBoxXYZ bbox, CurveLoop newBoundary)
        {
            var shafts = new FilteredElementCollector(_doc)
                .OfCategory(BuiltInCategory.OST_ShaftOpening)
                .WhereElementIsNotElementType()
                .ToList();

            foreach (var shaft in shafts)
            {
                var shaftBbox = shaft.get_BoundingBox(null);
                if (shaftBbox == null) continue;

                if (BoundingBoxesOverlap(bbox, shaftBbox))
                {
                    // Kiểm tra chi tiết bằng profile
                    var shaftProfile = GetShaftProfile(shaft);
                    if (shaftProfile != null && LoopsOverlap(newBoundary, shaftProfile))
                        return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Lấy profile của Shaft Opening
        /// </summary>
        private CurveLoop GetShaftProfile(Element shaft)
        {
            try
            {
                Options opt = new Options();
                var geo = shaft.get_Geometry(opt);
                if (geo == null) return null;

                foreach (var geoObj in geo)
                {
                    if (geoObj is Solid solid && solid.Volume > 0)
                    {
                        // Tìm face ngang (bottom)
                        foreach (Face face in solid.Faces)
                        {
                            if (face is PlanarFace planar && IsHorizontal(planar.FaceNormal))
                            {
                                var loops = face.GetEdgesAsCurveLoops();
                                if (loops.Count > 0) return loops[0];
                            }
                        }
                    }
                }
            }
            catch { }

            return null;
        }

        #endregion

        #region Floor Opening Check

        /// <summary>
        /// Kiểm tra có Vertical/Floor Opening overlap không
        /// </summary>
        private bool HasOverlappingFloorOpening(BoundingBoxXYZ bbox, CurveLoop newBoundary)
        {
            // Lấy tất cả sàn trong vùng
            var floors = new FilteredElementCollector(_doc)
                .OfCategory(BuiltInCategory.OST_Floors)
                .WhereElementIsNotElementType()
                .OfType<Floor>()
                .ToList();

            foreach (var floor in floors)
            {
                var floorBbox = floor.get_BoundingBox(null);
                if (floorBbox == null) continue;

                if (!BoundingBoxesOverlap(bbox, floorBbox)) continue;

                // Lấy các Opening trên sàn này
                var openingFilter = new ElementCategoryFilter(BuiltInCategory.OST_FloorOpening);
                var dependentIds = floor.GetDependentElements(openingFilter);

                foreach (var id in dependentIds)
                {
                    var opening = _doc.GetElement(id);
                    if (opening == null) continue;

                    var openingBbox = opening.get_BoundingBox(null);
                    if (openingBbox != null && BoundingBoxesOverlap(bbox, openingBbox))
                        return true;
                }
            }

            return false;
        }

        #endregion

        #region Floor Profile Hole Check

        /// <summary>
        /// Kiểm tra sàn có lỗ trong profile không (edit boundary)
        /// </summary>
        private bool HasFloorProfileHole(XYZ centerPoint, CurveLoop newBoundary)
        {
            var floor = FindFloorAtPosition(centerPoint);
            if (floor == null) return false;

            try
            {
                // Lấy Sketch của sàn
                var sketchId = floor.SketchId;
                if (sketchId == ElementId.InvalidElementId) return false;

                var sketch = _doc.GetElement(sketchId) as Sketch;
                if (sketch == null) return false;

                var profiles = sketch.Profile;
                if (profiles.Size <= 1) return false; // Chỉ có outer boundary

                // Duyệt qua các inner profiles (lỗ)
                for (int i = 1; i < profiles.Size; i++)
                {
                    var holeProfile = profiles.get_Item(i);
                    var holeCurveLoop = CurveArrayToCurveLoop(holeProfile);
                    
                    if (holeCurveLoop != null && LoopsOverlap(newBoundary, holeCurveLoop))
                        return true;
                }
            }
            catch { }

            return false;
        }

        #endregion

        #region Geometry Helpers

        /// <summary>
        /// Tạo BoundingBox từ CurveLoop
        /// </summary>
        private BoundingBoxXYZ GetBoundingBoxFromLoop(CurveLoop loop)
        {
            double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;

            foreach (Curve curve in loop)
            {
                for (int i = 0; i <= 1; i++)
                {
                    XYZ pt = curve.GetEndPoint(i);
                    minX = Math.Min(minX, pt.X);
                    minY = Math.Min(minY, pt.Y);
                    minZ = Math.Min(minZ, pt.Z);
                    maxX = Math.Max(maxX, pt.X);
                    maxY = Math.Max(maxY, pt.Y);
                    maxZ = Math.Max(maxZ, pt.Z);
                }
            }

            return new BoundingBoxXYZ
            {
                Min = new XYZ(minX, minY, minZ),
                Max = new XYZ(maxX, maxY, maxZ)
            };
        }

        /// <summary>
        /// Kiểm tra 2 BoundingBox có overlap không (trong mặt phẳng XY)
        /// </summary>
        private bool BoundingBoxesOverlap(BoundingBoxXYZ a, BoundingBoxXYZ b)
        {
            return !(a.Max.X < b.Min.X - OVERLAP_TOLERANCE ||
                     a.Min.X > b.Max.X + OVERLAP_TOLERANCE ||
                     a.Max.Y < b.Min.Y - OVERLAP_TOLERANCE ||
                     a.Min.Y > b.Max.Y + OVERLAP_TOLERANCE);
        }

        /// <summary>
        /// Kiểm tra 2 CurveLoop có overlap không
        /// </summary>
        private bool LoopsOverlap(CurveLoop loop1, CurveLoop loop2)
        {
            // Phương pháp đơn giản: kiểm tra tâm của loop1 có nằm trong loop2 không và ngược lại
            var center1 = GetLoopCenter(loop1);
            var center2 = GetLoopCenter(loop2);

            // Nếu tâm của loop này nằm trong loop kia hoặc ngược lại
            if (IsPointInLoop(center1, loop2) || IsPointInLoop(center2, loop1))
                return true;

            // Kiểm tra các cạnh có giao nhau không
            return LoopsIntersect(loop1, loop2);
        }

        /// <summary>
        /// Lấy tâm của CurveLoop
        /// </summary>
        private XYZ GetLoopCenter(CurveLoop loop)
        {
            double x = 0, y = 0, z = 0;
            int count = 0;

            foreach (Curve curve in loop)
            {
                XYZ pt = curve.GetEndPoint(0);
                x += pt.X;
                y += pt.Y;
                z += pt.Z;
                count++;
            }

            return new XYZ(x / count, y / count, z / count);
        }

        /// <summary>
        /// Kiểm tra điểm có nằm trong CurveLoop không (Ray Casting)
        /// </summary>
        private bool IsPointInLoop(XYZ point, CurveLoop loop)
        {
            var points = new List<XYZ>();
            foreach (Curve curve in loop)
                points.Add(curve.GetEndPoint(0));

            if (points.Count < 3) return false;

            int count = 0;
            int n = points.Count;

            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                XYZ pi = points[i];
                XYZ pj = points[j];

                if (((pi.Y > point.Y) != (pj.Y > point.Y)) &&
                    (point.X < (pj.X - pi.X) * (point.Y - pi.Y) / (pj.Y - pi.Y) + pi.X))
                {
                    count++;
                }
            }

            return (count % 2) == 1;
        }

        /// <summary>
        /// Kiểm tra 2 loops có cạnh giao nhau không
        /// </summary>
        private bool LoopsIntersect(CurveLoop loop1, CurveLoop loop2)
        {
            foreach (Curve curve1 in loop1)
            {
                foreach (Curve curve2 in loop2)
                {
                    var result = curve1.Intersect(curve2);
                    if (result == SetComparisonResult.Overlap ||
                        result == SetComparisonResult.Subset ||
                        result == SetComparisonResult.Superset ||
                        result == SetComparisonResult.Equal)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Kiểm tra vector có gần như nằm ngang không
        /// </summary>
        private bool IsHorizontal(XYZ normal)
        {
            return Math.Abs(Math.Abs(normal.Z) - 1.0) < 0.01;
        }

        /// <summary>
        /// Chuyển CurveArray thành CurveLoop
        /// </summary>
        private CurveLoop CurveArrayToCurveLoop(CurveArray array)
        {
            try
            {
                var curves = new List<Curve>();
                foreach (Curve curve in array)
                    curves.Add(curve);
                return CurveLoop.Create(curves);
            }
            catch
            {
                return null;
            }
        }

        #endregion
    }
}
