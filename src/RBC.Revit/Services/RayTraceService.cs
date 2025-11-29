using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace RBC.Revit.Services
{
    public class RayTraceService
    {
        private const double MAX_SEARCH_DISTANCE_FEET = 6.5; // Tìm sâu ~2m
        private const double EDGE_TOLERANCE_FEET = 0.00328; // ~1mm

        public double? FindBestTargetElevation(Document hostDoc, Wall wall, View3D view3D)
        {
            // 1. Phân tích hình học để tìm điểm bắn
            LocationCurve locCurve = wall.Location as LocationCurve;
            if (locCurve == null) return null;

            Curve curve = locCurve.Curve;

            // Lấy BoundingBox thực tế để xác định đáy tường đang ở đâu
            BoundingBoxXYZ wallBox = wall.get_BoundingBox(null);
            double startZ;

            if (wallBox != null)
            {
                // Bắn từ đáy tường hiện tại + 100mm (để chắc chắn điểm bắn nằm trong thịt tường)
                startZ = wallBox.Min.Z + 0.32;
            }
            else
            {
                // Fallback nếu lỗi geometry
                if (hostDoc.GetElement(wall.LevelId) is Level l)
                    startZ = l.Elevation + 0.5;
                else
                    return null;
            }

            // Tính toán 3 điểm bắn (Trái - Giữa - Phải)
            XYZ midPoint = curve.Evaluate(0.5, true);
            XYZ wallDirection = (curve.GetEndPoint(1) - curve.GetEndPoint(0)).Normalize();
            XYZ rightVector = wallDirection.CrossProduct(XYZ.BasisZ).Normalize();
            double wallWidth = wall.Width;

            List<XYZ> rayPoints = new List<XYZ>
            {
                new XYZ(midPoint.X, midPoint.Y, startZ),
                new XYZ(midPoint.X, midPoint.Y, startZ) + rightVector * (wallWidth / 2.0 - EDGE_TOLERANCE_FEET),
                new XYZ(midPoint.X, midPoint.Y, startZ) - rightVector * (wallWidth / 2.0 - EDGE_TOLERANCE_FEET)
            };

            // 2. Cấu hình bộ lọc: Chỉ tìm Dầm & Sàn
            // Dùng ElementMulticategoryFilter gọn hơn
            List<BuiltInCategory> cats = new List<BuiltInCategory>
            {
                BuiltInCategory.OST_StructuralFraming,
                BuiltInCategory.OST_Floors
            };
            ElementMulticategoryFilter targetFilter = new ElementMulticategoryFilter(cats);

            ReferenceIntersector intersector = new ReferenceIntersector(targetFilter, FindReferenceTarget.All, view3D);
            intersector.FindReferencesInRevitLinks = true;

            List<double> hitElevations = new List<double>();

            foreach (XYZ pt in rayPoints)
            {
                // THAY ĐỔI CỐT LÕI: Dùng Find (lấy tất cả) thay vì FindNearest
                IList<ReferenceWithContext> hits = intersector.Find(pt, new XYZ(0, 0, -1));

                // Lọc kết quả: Chỉ lấy đối tượng LINKED và Gần nhất
                var validHit = hits
                    .Where(x => x.Proximity <= MAX_SEARCH_DISTANCE_FEET) // Trong tầm với
                    .Where(x =>
                    {
                        Reference r = x.GetReference();
                        // QUAN TRỌNG: Chỉ chấp nhận va chạm từ Link (Bỏ qua tường Local)
                        return r.LinkedElementId != ElementId.InvalidElementId;
                    })
                    .OrderBy(x => x.Proximity) // Lấy cái gần nhất
                    .FirstOrDefault();

                if (validHit != null)
                {
                    // Tính cao độ tuyệt đối: StartZ - Distance
                    double hitZ = pt.Z - validHit.Proximity;
                    hitElevations.Add(hitZ);
                }
            }

            if (hitElevations.Count == 0) return null;

            // 3. Logic Đa Số (Majority Rule)
            var groupedHits = hitElevations
                .GroupBy(z => Math.Round(z, 3))
                .Select(g => new { Elevation = g.Key, Count = g.Count() })
                .OrderBy(g => g.Elevation)
                .ToList();

            var lowest = groupedHits.First();

            if (groupedHits.Count == 1) return lowest.Elevation;

            // Ưu tiên cái thấp nhất nếu chiếm đa số (>= 2 tia)
            if (lowest.Count >= 2) return lowest.Elevation;

            // Nếu không, lấy cái cao hơn (an toàn)
            return groupedHits[1].Elevation;
        }
    }
}