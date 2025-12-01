using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace RBC.Revit.Services
{
    public class RayTraceScout
    {
        private const double EDGE_TOLERANCE_FEET = 0.00328;
        private const double MAX_SEARCH_DISTANCE = 6.5;
        private const double FLAT_TOLERANCE = 0.005;

        public ScoutResult Scout(Document hostDoc, Wall wall, View3D analyticView)
        {
            var result = new ScoutResult { Decision = ScoutDecision.Error };
            LocationCurve locCurve = wall.Location as LocationCurve;
            if (locCurve == null) return new ScoutResult { Decision = ScoutDecision.Ignore, Message = "Không phải Wall thẳng." };

            Curve curve = locCurve.Curve;
            BoundingBoxXYZ box = wall.get_BoundingBox(null);
            double currentBottomZ = (box != null) ? box.Min.Z : 0;
            double startRayZ = currentBottomZ + 0.32;

            List<XYZ> points = Generate9GridPoints(curve, wall.Width, startRayZ);
            ReferenceIntersector intersector = new ReferenceIntersector(new ElementMulticategoryFilter(new List<BuiltInCategory> { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Floors }), FindReferenceTarget.Element, analyticView);
            intersector.FindReferencesInRevitLinks = true;

            List<double> hitElevations = new List<double>();
            List<Reference> validCandidates = new List<Reference>();
            double maxDistFound = 0;

            // CHIẾN THUẬT A: RAY TRACE
            foreach (XYZ pt in points)
            {
                IList<ReferenceWithContext> hits = intersector.Find(pt, XYZ.BasisZ.Negate());
                var bestHit = hits.Where(x => x.Proximity <= MAX_SEARCH_DISTANCE && x.GetReference().LinkedElementId != ElementId.InvalidElementId).OrderBy(x => x.Proximity).FirstOrDefault();
                if (bestHit != null)
                {
                    hitElevations.Add(pt.Z - bestHit.Proximity);
                    validCandidates.Add(bestHit.GetReference());
                    if (bestHit.Proximity > maxDistFound) maxDistFound = bestHit.Proximity;
                }
            }

            // CHIẾN THUẬT B: BACKUP SCANNER
            if (hitElevations.Count == 0)
            {
                RunBackupScan(hostDoc, wall, currentBottomZ, ref hitElevations, ref validCandidates);
                if (hitElevations.Count > 0) maxDistFound = MAX_SEARCH_DISTANCE;
            }

            if (hitElevations.Count == 0) return new ScoutResult { Decision = ScoutDecision.Ignore, Message = "Không tìm thấy mục tiêu." };

            var groups = hitElevations.GroupBy(z => Math.Round(z, 3)).Select(g => g.Key).OrderBy(x => x).ToList();
            int distinctLevels = 1;
            if (groups.Count > 0)
            {
                double currentLevel = groups[0];
                for (int i = 1; i < groups.Count; i++) if (Math.Abs(groups[i] - currentLevel) > FLAT_TOLERANCE) { distinctLevels++; currentLevel = groups[i]; }
            }

            if (distinctLevels == 1) { result.Decision = ScoutDecision.FastPath; result.AverageElevation = hitElevations.Average(); }
            else { result.Decision = ScoutDecision.SlowPath; result.Candidates = validCandidates.Distinct(new ReferenceEqualityComparer()).ToList(); result.MaxDistance = maxDistFound; }
            return result;
        }

        private void RunBackupScan(Document doc, Wall wall, double wallBottomZ, ref List<double> hits, ref List<Reference> candidates)
        {
            BoundingBoxXYZ wBox = wall.get_BoundingBox(null);
            if (wBox == null) return;
            XYZ minPt = new XYZ(wBox.Min.X, wBox.Min.Y, wallBottomZ - MAX_SEARCH_DISTANCE);
            XYZ maxPt = new XYZ(wBox.Max.X, wBox.Max.Y, wallBottomZ + 0.1);

            var links = new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>();
            foreach (var link in links)
            {
                Document linkDoc = link.GetLinkDocument();
                if (linkDoc == null) continue;
                Transform tf = link.GetTotalTransform();
                var structures = new FilteredElementCollector(linkDoc).OfClass(typeof(FamilyInstance)).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType();
                foreach (Element beam in structures)
                {
                    BoundingBoxXYZ bBox = beam.get_BoundingBox(null);
                    if (bBox == null) continue;
                    XYZ beamMin = tf.OfPoint(bBox.Min);
                    XYZ beamMax = tf.OfPoint(bBox.Max);
                    bool overlapX = (minPt.X <= beamMax.X && maxPt.X >= beamMin.X);
                    bool overlapY = (minPt.Y <= beamMax.Y && maxPt.Y >= beamMin.Y);
                    if (overlapX && overlapY)
                    {
                        double beamTop = Math.Max(beamMin.Z, beamMax.Z);
                        if (beamTop <= wallBottomZ + 0.5 && beamTop >= wallBottomZ - MAX_SEARCH_DISTANCE) hits.Add(beamTop);
                    }
                }
            }
        }

        private List<XYZ> Generate9GridPoints(Curve curve, double width, double z)
        {
            List<XYZ> p = new List<XYZ>();
            XYZ start = curve.GetEndPoint(0); XYZ end = curve.GetEndPoint(1); XYZ mid = curve.Evaluate(0.5, true);
            List<XYZ> longitudinal = new List<XYZ> { start, mid, end };
            XYZ dir = (end - start).Normalize(); XYZ right = dir.CrossProduct(XYZ.BasisZ).Normalize();
            double offset = width / 2.0 - EDGE_TOLERANCE_FEET;
            foreach (XYZ pt in longitudinal) { XYZ c = new XYZ(pt.X, pt.Y, z); p.Add(c); p.Add(c + right * offset); p.Add(c - right * offset); }
            return p;
        }

        class ReferenceEqualityComparer : IEqualityComparer<Reference> { public bool Equals(Reference x, Reference y) => x?.LinkedElementId == y?.LinkedElementId && x?.ElementId == y?.ElementId; public int GetHashCode(Reference obj) => obj.LinkedElementId.GetHashCode(); }
    }
}