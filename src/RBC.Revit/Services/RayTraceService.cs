using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace RBC.Revit.Services
{
    public class RayTraceService
    {
        private const double MAX_SEARCH_DISTANCE_FEET = 6.5;
        private const double EDGE_TOLERANCE_FEET = 0.00328;

        // [OPTIMIZATION] Hàm tạo Intersector để dùng lại (Re-use)
        public ReferenceIntersector CreateIntersector(View3D view3D)
        {
            List<BuiltInCategory> cats = new List<BuiltInCategory>
            {
                BuiltInCategory.OST_StructuralFraming,
                BuiltInCategory.OST_Floors
            };
            ElementMulticategoryFilter targetFilter = new ElementMulticategoryFilter(cats);

            ReferenceIntersector intersector = new ReferenceIntersector(targetFilter, FindReferenceTarget.All, view3D);
            intersector.FindReferencesInRevitLinks = true;
            return intersector;
        }

        // [OPTIMIZATION] Hàm bắn tia sử dụng Intersector có sẵn
        public double? FindTargetWithIntersector(ReferenceIntersector intersector, Wall wall)
        {
            LocationCurve locCurve = wall.Location as LocationCurve;
            if (locCurve == null) return null;
            Curve curve = locCurve.Curve;

            BoundingBoxXYZ wallBox = wall.get_BoundingBox(null);
            if (wallBox == null) return null;

            double startZ = wallBox.Min.Z + 0.32;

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

            List<double> hitElevations = new List<double>();

            foreach (XYZ pt in rayPoints)
            {
                // Bắn tia bằng Intersector truyền vào
                IList<ReferenceWithContext> hits = intersector.Find(pt, new XYZ(0, 0, -1));

                var validHit = hits
                    .Where(x => x.Proximity <= MAX_SEARCH_DISTANCE_FEET)
                    .Where(x => x.GetReference().LinkedElementId != ElementId.InvalidElementId)
                    .OrderBy(x => x.Proximity)
                    .FirstOrDefault();

                if (validHit != null)
                {
                    hitElevations.Add(pt.Z - validHit.Proximity);
                }
            }

            if (hitElevations.Count == 0) return null;

            var groupedHits = hitElevations
                .GroupBy(z => Math.Round(z, 3))
                .Select(g => new { Elevation = g.Key, Count = g.Count() })
                .OrderBy(g => g.Elevation)
                .ToList();

            var lowest = groupedHits.First();
            if (groupedHits.Count == 1) return lowest.Elevation;
            if (lowest.Count >= 2) return lowest.Elevation;

            return groupedHits[1].Elevation;
        }

        // Backup
        public double? FindBestTargetElevation(Document doc, Wall wall, View3D view3D)
        {
            using (var intersector = CreateIntersector(view3D))
            {
                return FindTargetWithIntersector(intersector, wall);
            }
        }
    }
}