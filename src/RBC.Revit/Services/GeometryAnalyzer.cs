using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace RBC.Revit.Services
{
    public class GeometryAnalyzer
    {
        private Dictionary<string, List<Solid>> _solidCache = new Dictionary<string, List<Solid>>();

        // [OPTIMIZATION] Hàm dọn dẹp RAM
        public void ClearCache()
        {
            _solidCache.Clear();
        }

        public double? AnalyzeContactArea(Document hostDoc, Wall wall, List<Reference> candidates, double maxDist)
        {
            if (candidates == null || candidates.Count == 0) return null;

            double probeDepth = maxDist + 0.65;
            double expansion = 0.065;
            Solid probeSolid = CreateExpandedProbe(wall, probeDepth, expansion);

            if (probeSolid == null || probeSolid.Volume <= 0.0001) return null;

            double maxContactVolume = -1;
            double bestElevation = -10000;
            bool foundWinner = false;

            foreach (Reference r in candidates)
            {
                string cacheKey = $"{r.ElementId}_{r.LinkedElementId}";
                List<Solid> targetSolids;

                if (_solidCache.ContainsKey(cacheKey))
                {
                    targetSolids = _solidCache[cacheKey];
                }
                else
                {
                    targetSolids = ExtractSolidsFromLink(hostDoc, r);
                    if (!_solidCache.ContainsKey(cacheKey)) _solidCache.Add(cacheKey, targetSolids);
                }

                if (targetSolids == null || targetSolids.Count == 0) continue;

                double totalIntersectVol = 0;
                double currentTopZ = -10000;
                bool intersects = false;

                foreach (Solid s in targetSolids)
                {
                    if (!BoundingBoxOverlap(probeSolid, s)) continue;
                    try
                    {
                        Solid intersect = BooleanOperationsUtils.ExecuteBooleanOperation(probeSolid, s, BooleanOperationsType.Intersect);
                        if (intersect != null && intersect.Volume > 0.00001)
                        {
                            totalIntersectVol += intersect.Volume;
                            double z = GetTopFaceZ(intersect);
                            if (z > currentTopZ) currentTopZ = z;
                            intersects = true;
                        }
                    }
                    catch { }
                }

                if (intersects && totalIntersectVol > maxContactVolume)
                {
                    maxContactVolume = totalIntersectVol;
                    bestElevation = currentTopZ;
                    foundWinner = true;
                }
            }

            if (foundWinner) return bestElevation;
            return null;
        }

        // --- Helpers ---
        private Solid CreateExpandedProbe(Wall wall, double depth, double expansion)
        {
            LocationCurve loc = wall.Location as LocationCurve;
            if (loc == null) return null;
            Curve curve = loc.Curve;
            double width = wall.Width;
            XYZ start = curve.GetEndPoint(0);
            XYZ end = curve.GetEndPoint(1);
            XYZ dir = (end - start).Normalize();
            XYZ right = dir.CrossProduct(XYZ.BasisZ).Normalize();
            double offsetDist = (width / 2.0) + expansion;
            XYZ p1 = start + right * offsetDist - dir * expansion;
            XYZ p2 = end + right * offsetDist + dir * expansion;
            XYZ p3 = end - right * offsetDist + dir * expansion;
            XYZ p4 = start - right * offsetDist - dir * expansion;
            List<Curve> loopCurves = new List<Curve> { Line.CreateBound(p1, p2), Line.CreateBound(p2, p3), Line.CreateBound(p3, p4), Line.CreateBound(p4, p1) };
            try { return GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { CurveLoop.Create(loopCurves) }, XYZ.BasisZ.Negate(), depth); } catch { return null; }
        }

        private List<Solid> ExtractSolidsFromLink(Document hostDoc, Reference r)
        {
            RevitLinkInstance linkInst = hostDoc.GetElement(r.ElementId) as RevitLinkInstance;
            if (linkInst == null) return new List<Solid>();
            Document linkDoc = linkInst.GetLinkDocument();
            if (linkDoc == null) return new List<Solid>();
            Element targetEl = linkDoc.GetElement(r.LinkedElementId);
            if (targetEl == null) return new List<Solid>();
            Transform linkTf = linkInst.GetTotalTransform();
            return GetTransformedSolids(targetEl, linkTf);
        }

        private List<Solid> GetTransformedSolids(Element elem, Transform tf)
        {
            List<Solid> solids = new List<Solid>();
            Options opt = new Options { DetailLevel = ViewDetailLevel.Fine };
            GeometryElement geoElem = elem.get_Geometry(opt);
            if (geoElem == null) return solids;
            foreach (GeometryObject obj in geoElem)
            {
                if (obj is Solid s && s.Volume > 0) try { solids.Add(SolidUtils.CreateTransformed(s, tf)); } catch { }
                else if (obj is GeometryInstance inst) foreach (GeometryObject obj2 in inst.GetSymbolGeometry()) if (obj2 is Solid s2 && s2.Volume > 0) try { solids.Add(SolidUtils.CreateTransformed(s2, tf.Multiply(inst.Transform))); } catch { }
            }
            return solids;
        }

        private bool BoundingBoxOverlap(Solid s1, Solid s2)
        {
            BoundingBoxXYZ b1 = s1.GetBoundingBox();
            BoundingBoxXYZ b2 = s2.GetBoundingBox();
            return b1.Min.X <= b2.Max.X && b1.Max.X >= b2.Min.X && b1.Min.Y <= b2.Max.Y && b1.Max.Y >= b2.Min.Y && b1.Min.Z <= b2.Max.Z && b1.Max.Z >= b2.Min.Z;
        }

        private double GetTopFaceZ(Solid solid)
        {
            double maxZ = -10000;
            foreach (Face f in solid.Faces) { BoundingBoxUV bbox = f.GetBoundingBox(); XYZ center = f.Evaluate(bbox.Min + (bbox.Max - bbox.Min) / 2); if (center.Z > maxZ) maxZ = center.Z; }
            return maxZ;
        }
    }
}