using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using RBC.Core.Models;

namespace RBC.Revit.Services
{
    public class RayTraceService
    {
        private const double MAX_SEARCH_DISTANCE_FEET = 5.0; // ~1.5m
        private const double EDGE_TOLERANCE_FEET = 0.00328; // ~1mm

        public double? FindBestTargetElevation(Document hostDoc, Wall wall, View3D view3D)
        {
            LocationCurve locCurve = wall.Location as LocationCurve;
            if (locCurve == null) return null;

            Curve curve = locCurve.Curve;
            double wallWidth = wall.Width;

            // 1. Tính toán tâm hình học và vector
            XYZ midPoint = curve.Evaluate(0.5, true);
            XYZ wallDirection = (curve.GetEndPoint(1) - curve.GetEndPoint(0)).Normalize();
            XYZ rightVector = wallDirection.CrossProduct(XYZ.BasisZ).Normalize();

            List<XYZ> rayPoints = new List<XYZ>
            {
                midPoint,
                midPoint + rightVector * (wallWidth / 2.0 - EDGE_TOLERANCE_FEET),
                midPoint - rightVector * (wallWidth / 2.0 - EDGE_TOLERANCE_FEET)
            };

            // 2. Cấu hình Filter
            ElementClassFilter framFilter = new ElementClassFilter(typeof(FamilyInstance));
            ElementCategoryFilter floorFilter = new ElementCategoryFilter(BuiltInCategory.OST_Floors);
            LogicalOrFilter targetFilter = new LogicalOrFilter(framFilter, floorFilter);

            ReferenceIntersector intersector = new ReferenceIntersector(targetFilter, FindReferenceTarget.All, view3D);
            intersector.FindReferencesInRevitLinks = true; // Bắn xuyên Link

            List<double> hitElevations = new List<double>();

            // Lấy cao độ Level chân tường để làm mốc bắn tia (tránh bắn từ đỉnh quá cao)
            double baseLevelZ = midPoint.Z;
            if (hostDoc.GetElement(wall.LevelId) is Level l)
            {
                baseLevelZ = l.Elevation;
            }

            foreach (XYZ pt in rayPoints)
            {
                // Bắn từ cao hơn chân tường 0.5 feet
                XYZ startPoint = new XYZ(pt.X, pt.Y, baseLevelZ + 0.5);

                ReferenceWithContext context = intersector.FindNearest(startPoint, new XYZ(0, 0, -1));

                if (context != null)
                {
                    Reference refHit = context.GetReference();
                    // FIX LỖI: Kiểm tra LinkedElementId bằng ElementId.InvalidElementId
                    if (refHit.LinkedElementId != ElementId.InvalidElementId)
                    {
                        if (context.Proximity <= MAX_SEARCH_DISTANCE_FEET)
                        {
                            double hitZ = startPoint.Z - context.Proximity;
                            hitElevations.Add(hitZ);
                        }
                    }
                }
            }

            if (hitElevations.Count == 0) return null;

            // 3. Logic Majority Rule (Đa số thắng)
            var groupedHits = hitElevations
                .GroupBy(z => Math.Round(z, 3))
                .Select(g => new { Elevation = g.Key, Count = g.Count() })
                .OrderBy(g => g.Elevation) // Thấp lên cao
                .ToList();

            var lowest = groupedHits.First();

            if (groupedHits.Count == 1)
            {
                return lowest.Elevation;
            }
            else
            {
                if (lowest.Count >= 2) return lowest.Elevation;
                return groupedHits[1].Elevation; // Lấy cái cao hơn nếu cái thấp không đủ độ phủ
            }
        }
    }
}