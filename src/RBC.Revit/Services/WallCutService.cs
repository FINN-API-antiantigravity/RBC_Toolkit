using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace RBC.Revit.Services
{
    /// <summary>
    /// V24.0 — Phase 3: Cắt tường tại giao với linked KC elements (dầm, sàn).
    /// Port từ MyAddin SmartWallCutLogic + SmartWallCutService.
    /// </summary>
    public class WallCutService
    {
        /// <summary>
        /// Collect linked KC elements near the given walls' Z range.
        /// wallsOutline = combined BoundingBox of ALL walls being processed.
        /// </summary>
        public List<LinkSolid> CollectLinkSolids(Document doc, Outline wallsOutline)
        {
            var result = new List<LinkSolid>();
            var cats = new List<BuiltInCategory>
            {
                BuiltInCategory.OST_StructuralFraming,
                BuiltInCategory.OST_Floors,
                BuiltInCategory.OST_Walls,
                BuiltInCategory.OST_StructuralFoundation
            };

            var links = new FilteredElementCollector(doc)
                .OfClass(typeof(RevitLinkInstance))
                .Cast<RevitLinkInstance>()
                .ToList();

            foreach (var link in links)
            {
                Document linkDoc = link.GetLinkDocument();
                if (linkDoc == null) continue;

                Transform transform = link.GetTotalTransform();
                var filter = new ElementMulticategoryFilter(cats);
                var elements = new FilteredElementCollector(linkDoc)
                    .WherePasses(filter)
                    .WhereElementIsNotElementType()
                    .ToElements();

                foreach (Element elem in elements)
                {
                    // Quick BBox check in link coords first
                    BoundingBoxXYZ elemBB = elem.get_BoundingBox(null);
                    if (elemBB == null) continue;

                    // Transform BB to host coords
                    XYZ bbMin = transform.OfPoint(elemBB.Min);
                    XYZ bbMax = transform.OfPoint(elemBB.Max);
                    XYZ realMin = new XYZ(Math.Min(bbMin.X, bbMax.X), Math.Min(bbMin.Y, bbMax.Y), Math.Min(bbMin.Z, bbMax.Z));
                    XYZ realMax = new XYZ(Math.Max(bbMin.X, bbMax.X), Math.Max(bbMin.Y, bbMax.Y), Math.Max(bbMin.Z, bbMax.Z));

                    Outline elemOutline = new Outline(realMin, realMax);
                    if (!wallsOutline.Intersects(elemOutline, 1.0)) continue; // 1ft tolerance

                    Solid solid = GetSolidFromElement(elem);
                    if (solid == null || solid.Volume <= 0) continue;

                    Solid transformed = SolidUtils.CreateTransformed(solid, transform);
                    BoundingBoxXYZ tBB = transformed.GetBoundingBox();

                    result.Add(new LinkSolid
                    {
                        Solid = transformed,
                        Outline = new Outline(tBB.Min, tBB.Max),
                        CategoryName = elem.Category?.Name ?? "?"
                    });
                }
            }
            return result;
        }

        /// <summary>
        /// Cắt 1 tường: Boolean Difference với tất cả linked solids giao.
        /// Trả về true nếu đã cắt thành công.
        /// FLOW: PrepareWall → GetSolid → BooleanDiff → ExtractProfile → UpdateSketch
        /// </summary>
        public bool CutSingleWall(Document doc, Wall wall, List<LinkSolid> linkSolids)
        {
            int wallIdVal = wall.Id.IntegerValue;
            bool isDebugWall = (wallIdVal == 1853421);

            // ═══ STEP 1: Prepare wall FIRST — detach constraints, zero offsets ═══
            PrepareWallForSketching(doc, wall);

            // ═══ STEP 2: Get FRESH wall solid (after prepare) ═══
            Solid wallSolid = GetSolidFromElement(wall);
            if (wallSolid == null || wallSolid.Volume <= 0) return false;

            BoundingBoxXYZ wallBB = wallSolid.GetBoundingBox();
            Outline wallOutline = new Outline(wallBB.Min, wallBB.Max);

            // ═══ STEP 3: Boolean Difference với tất cả linked elements giao ═══
            bool isCut = false;
            Solid workingSolid = wallSolid;
            int intersectCount = 0;
            double originalVol = wallSolid.Volume;

            foreach (var link in linkSolids)
            {
                if (!wallOutline.Intersects(link.Outline, 0)) continue;

                try
                {
                    Solid resultSolid = BooleanOperationsUtils.ExecuteBooleanOperation(
                        workingSolid, link.Solid, BooleanOperationsType.Difference);

                    if (resultSolid != null && resultSolid.Volume < workingSolid.Volume - 0.0001)
                    {
                        workingSolid = resultSolid;
                        isCut = true;
                        intersectCount++;
                    }
                }
                catch { continue; }
            }

            if (!isCut)
            {
                if (isDebugWall)
                    Autodesk.Revit.UI.TaskDialog.Show("SSV CUT", $"Wall {wallIdVal}: No intersection found.\nOriginalVol={originalVol:F4}\nLinkSolids checked: {linkSolids.Count}");
                return false;
            }

            // ═══ STEP 4: Extract profile từ solid đã cắt ═══
            List<CurveLoop> profile = ExtractProfileFromSolid(workingSolid, wall);
            if (profile == null || profile.Count == 0)
            {
                if (isDebugWall)
                    Autodesk.Revit.UI.TaskDialog.Show("SSV CUT", $"Wall {wallIdVal}: ExtractProfile FAILED.\nIntersections: {intersectCount}\nCutVol: {workingSolid.Volume:F4}");
                return false;
            }

            if (isDebugWall)
            {
                // Detailed face analysis
                var faceDump = new System.Text.StringBuilder();
                faceDump.AppendLine($"Wall {wallIdVal}: Vol {originalVol:F2}→{workingSolid.Volume:F2}");
                faceDump.AppendLine($"Intersections: {intersectCount}");
                faceDump.AppendLine($"--- FACE DUMP ---");
                int faceIdx = 0;
                foreach (Face face in workingSolid.Faces)
                {
                    if (face is PlanarFace pf)
                    {
                        double dot = Math.Abs(pf.FaceNormal.DotProduct(wall.Orientation));
                        if (dot > 0.5) // Show all somewhat-aligned faces
                        {
                            faceDump.AppendLine($"F{faceIdx}: Area={pf.Area:F4} Dot={dot:F3} N=({pf.FaceNormal.X:F2},{pf.FaceNormal.Y:F2},{pf.FaceNormal.Z:F2})");
                        }
                    }
                    faceIdx++;
                }
                faceDump.AppendLine($"--- PROFILE LOOPS: {profile.Count} ---");
                for (int li = 0; li < profile.Count; li++)
                {
                    faceDump.AppendLine($"Loop[{li}]: {profile[li].NumberOfCurves()} curves");
                    int ci = 0;
                    foreach (Curve c in profile[li])
                    {
                        XYZ s = c.GetEndPoint(0);
                        XYZ e = c.GetEndPoint(1);
                        faceDump.AppendLine($"  C{ci}: ({s.X*304.8:F0},{s.Y*304.8:F0},{s.Z*304.8:F0})→({e.X*304.8:F0},{e.Y*304.8:F0},{e.Z*304.8:F0})");
                        ci++;
                    }
                }
                Autodesk.Revit.UI.TaskDialog.Show("SSV CUT PROFILE", faceDump.ToString());
            }

            // ═══ STEP 5: Ensure wall has sketch ═══
            if (!EnsureWallHasSketch(doc, wall)) return false;

            // ═══ STEP 6: Update sketch with cut profile ═══
            return UpdateWallSketch(doc, wall.SketchId, profile);
        }

        /// <summary>
        /// Detach wall top constraint + zero offsets — REQUIRED before SketchEditScope.
        /// Port từ MyAddin SmartWallCutService.PrepareWallForSketching.
        /// </summary>
        private void PrepareWallForSketching(Document doc, Wall wall)
        {
            using (Transaction t = new Transaction(doc, "RBC Prepare Wall"))
            {
                t.Start();
                t.SetFailureHandlingOptions(t.GetFailureHandlingOptions()
                    .SetFailuresPreprocessor(new CutFailureHandler()));
                try
                {
                    // Detach top constraint
                    Parameter topConst = wall.get_Parameter(BuiltInParameter.WALL_HEIGHT_TYPE);
                    if (topConst != null && !topConst.IsReadOnly && topConst.AsElementId() != ElementId.InvalidElementId)
                    {
                        double currentHeight = wall.get_Parameter(BuiltInParameter.WALL_USER_HEIGHT_PARAM).AsDouble();
                        if (currentHeight < 0.1) currentHeight = 10.0;
                        topConst.Set(ElementId.InvalidElementId);
                        wall.get_Parameter(BuiltInParameter.WALL_USER_HEIGHT_PARAM).Set(currentHeight);
                    }
                    // Zero offsets
                    wall.get_Parameter(BuiltInParameter.WALL_TOP_OFFSET)?.Set(0);
                    wall.get_Parameter(BuiltInParameter.WALL_BASE_OFFSET)?.Set(0);

                    // Unjoin geometry to avoid conflicts
                    WallUtils.DisallowWallJoinAtEnd(wall, 0);
                    WallUtils.DisallowWallJoinAtEnd(wall, 1);
                    var joinedElements = JoinGeometryUtils.GetJoinedElements(doc, wall);
                    foreach (var id in joinedElements)
                    {
                        Element neighbor = doc.GetElement(id);
                        if (neighbor != null && JoinGeometryUtils.AreElementsJoined(doc, wall, neighbor))
                            try { JoinGeometryUtils.UnjoinGeometry(doc, wall, neighbor); } catch { }
                    }

                    t.Commit();
                }
                catch
                {
                    if (t.GetStatus() == TransactionStatus.Started) t.RollBack();
                }
            }
        }

        // ═══════════════════════════════════════════
        // PROFILE EXTRACTION
        // ═══════════════════════════════════════════

        private List<CurveLoop> ExtractProfileFromSolid(Solid solid, Wall wall)
        {
            XYZ wallOrientation = wall.Orientation;
            PlanarFace maxFace = null;
            double maxArea = 0;

            foreach (Face face in solid.Faces)
            {
                if (face is PlanarFace pf)
                {
                    double dot = Math.Abs(pf.FaceNormal.DotProduct(wallOrientation));
                    if (dot > 0.99 && pf.Area > maxArea)
                    {
                        maxArea = pf.Area;
                        maxFace = pf;
                    }
                }
            }

            return maxFace?.GetEdgesAsCurveLoops().ToList();
        }

        // ═══════════════════════════════════════════
        // SKETCH UPDATE (via SketchEditScope)
        // ═══════════════════════════════════════════

        private bool UpdateWallSketch(Document doc, ElementId sketchId, List<CurveLoop> newProfile)
        {
            var dbg = new System.Text.StringBuilder();
            bool isDebug = true; // Always trace for now

            using (SketchEditScope scope = new SketchEditScope(doc, "RBC Cut Wall Profile"))
            {
                try
                {
                    scope.Start(sketchId);
                    if (isDebug) dbg.AppendLine("scope.Start OK");

                    using (Transaction t = new Transaction(doc, "Modify Wall Sketch"))
                    {
                        t.Start();
                        t.SetFailureHandlingOptions(t.GetFailureHandlingOptions()
                            .SetFailuresPreprocessor(new CutFailureHandler()));

                        try
                        {
                            Sketch sketch = doc.GetElement(sketchId) as Sketch;
                            Plane sketchPlane = sketch.SketchPlane.GetPlane();
                            XYZ planeNormal = sketchPlane.Normal.Normalize();
                            if (isDebug) dbg.AppendLine($"SketchPlane: O=({sketchPlane.Origin.X*304.8:F0},{sketchPlane.Origin.Y*304.8:F0},{sketchPlane.Origin.Z*304.8:F0}) N=({planeNormal.X:F2},{planeNormal.Y:F2},{planeNormal.Z:F2})");

                            // Delete existing curves
                            IList<ElementId> allIds = sketch.GetAllElements();
                            List<ElementId> toDelete = new List<ElementId>();
                            foreach (ElementId id in allIds)
                            {
                                Element e = doc.GetElement(id);
                                if (e is ModelCurve || e is Dimension) toDelete.Add(id);
                            }
                            if (isDebug) dbg.AppendLine($"Delete: {toDelete.Count} old curves");
                            if (toDelete.Count > 0) doc.Delete(toDelete);

                            // Process loops
                            List<List<Curve>> validLoops = new List<List<Curve>>();
                            List<double> areas = new List<double>();

                            foreach (CurveLoop loop in newProfile)
                            {
                                List<Curve> flat = new List<Curve>();
                                foreach (Curve c in loop)
                                {
                                    XYZ p0 = ProjectPoint(c.GetEndPoint(0), sketchPlane);
                                    XYZ p1 = ProjectPoint(c.GetEndPoint(1), sketchPlane);
                                    if (p0.DistanceTo(p1) < (1.0 / 304.8)) continue;
                                    flat.Add(Line.CreateBound(p0, p1));
                                }
                                if (isDebug) dbg.AppendLine($"Flat: {flat.Count} curves");

                                if (flat.Count < 3) { if (isDebug) dbg.AppendLine("SKIP: flat<3"); continue; }
                                List<Curve> healed = HealAndSortCurves(flat);
                                if (isDebug) dbg.AppendLine($"Healed: {healed.Count} curves");
                                if (healed.Count < 3) { if (isDebug) dbg.AppendLine("SKIP: healed<3"); continue; }

                                double area = ComputeArea(healed);
                                validLoops.Add(healed);
                                areas.Add(Math.Abs(area));
                                if (isDebug) dbg.AppendLine($"Area: {area:F4}");
                            }

                            if (validLoops.Count == 0) { if (isDebug) Autodesk.Revit.UI.TaskDialog.Show("SSV SKETCH", dbg.ToString() + "\nFAIL: no validLoops"); return false; }

                            int maxIndex = areas.IndexOf(areas.Max());
                            int createdCount = 0;

                            for (int i = 0; i < validLoops.Count; i++)
                            {
                                List<Curve> loopCurves = validLoops[i];
                                bool isOuter = (i == maxIndex);

                                XYZ loopNormal = CalculateLoopNormal(loopCurves);
                                double dot = loopNormal.DotProduct(planeNormal);

                                bool needReverse = false;
                                if (isOuter && dot < -0.01) needReverse = true;
                                if (!isOuter && dot > 0.01) needReverse = true;

                                if (needReverse)
                                {
                                    loopCurves.Reverse();
                                    for (int k = 0; k < loopCurves.Count; k++)
                                        loopCurves[k] = loopCurves[k].CreateReversed();
                                }

                                if (isDebug) dbg.AppendLine($"Loop[{i}]: outer={isOuter} reverse={needReverse} dot={dot:F3}");

                                foreach (Curve c in loopCurves)
                                {
                                    try
                                    {
                                        doc.Create.NewModelCurve(c, sketch.SketchPlane);
                                        createdCount++;
                                    }
                                    catch (Exception ex)
                                    {
                                        if (isDebug) dbg.AppendLine($"  NewModelCurve FAIL: {ex.Message}");
                                    }
                                }
                            }
                            if (isDebug) dbg.AppendLine($"Created: {createdCount} ModelCurves");
                            doc.Regenerate();
                            t.Commit();
                            if (isDebug) dbg.AppendLine($"t.Commit OK status={t.GetStatus()}");
                        }
                        catch (Exception ex)
                        {
                            if (isDebug) dbg.AppendLine($"INNER CATCH: {ex.Message}");
                            if (t.GetStatus() == TransactionStatus.Started) t.RollBack();
                            if (isDebug) Autodesk.Revit.UI.TaskDialog.Show("SSV SKETCH", dbg.ToString());
                            return false;
                        }
                    }
                    scope.Commit(new CutFailureHandler());
                    if (isDebug) dbg.AppendLine("scope.Commit OK");
                    if (isDebug) Autodesk.Revit.UI.TaskDialog.Show("SSV SKETCH", dbg.ToString());
                    return true;
                }
                catch (Exception ex)
                {
                    if (isDebug) Autodesk.Revit.UI.TaskDialog.Show("SSV SKETCH", dbg.ToString() + $"\nOUTER CATCH: {ex.Message}");
                    return false;
                }
            }
        }

        private bool EnsureWallHasSketch(Document doc, Wall wall)
        {
            if (wall.SketchId != ElementId.InvalidElementId) return true;
            if (!wall.CanHaveProfileSketch()) return false;
            using (Transaction t = new Transaction(doc, "Create Profile Sketch"))
            {
                t.Start();
                try { wall.CreateProfileSketch(); t.Commit(); }
                catch { t.RollBack(); return false; }
            }
            return wall.SketchId != ElementId.InvalidElementId;
        }

        // ═══════════════════════════════════════════
        // GEOMETRY HELPERS
        // ═══════════════════════════════════════════

        private Solid GetSolidFromElement(Element elem)
        {
            Options opt = new Options { DetailLevel = ViewDetailLevel.Fine, ComputeReferences = false };
            GeometryElement geoElem = elem.get_Geometry(opt);
            if (geoElem == null) return null;

            foreach (GeometryObject obj in geoElem)
            {
                if (obj is Solid solid && solid.Volume > 0) return solid;
                if (obj is GeometryInstance geoInst)
                {
                    foreach (GeometryObject instObj in geoInst.SymbolGeometry)
                    {
                        if (instObj is Solid instSolid && instSolid.Volume > 0)
                            return instSolid;
                    }
                }
            }
            return null;
        }

        private List<Curve> HealAndSortCurves(List<Curve> rawCurves)
        {
            List<Curve> pool = new List<Curve>(rawCurves);
            List<Curve> healed = new List<Curve>();
            if (pool.Count == 0) return healed;

            Curve current = pool[0]; pool.RemoveAt(0); healed.Add(current);
            int max = rawCurves.Count * 2; int count = 0;

            while (pool.Count > 0 && count < max)
            {
                count++;
                XYZ endPoint = current.GetEndPoint(1);
                int bestIndex = -1; double minDist = double.MaxValue;
                for (int i = 0; i < pool.Count; i++)
                {
                    double d1 = pool[i].GetEndPoint(0).DistanceTo(endPoint);
                    double d2 = pool[i].GetEndPoint(1).DistanceTo(endPoint);
                    double dist = Math.Min(d1, d2);
                    if (dist < minDist) { minDist = dist; bestIndex = i; }
                }
                if (bestIndex != -1)
                {
                    Curve next = pool[bestIndex];
                    if (next.GetEndPoint(1).DistanceTo(endPoint) < next.GetEndPoint(0).DistanceTo(endPoint))
                        next = next.CreateReversed();
                    XYZ nextStart = next.GetEndPoint(0);
                    if (!nextStart.IsAlmostEqualTo(endPoint))
                    {
                        if (minDist < 0.1) try { healed.Add(Line.CreateBound(endPoint, nextStart)); } catch { }
                    }
                    current = next; healed.Add(current); pool.RemoveAt(bestIndex);
                }
                else if (pool.Count > 0) { current = pool[0]; healed.Add(current); pool.RemoveAt(0); }
            }

            XYZ finalEnd = healed.Last().GetEndPoint(1);
            XYZ firstStart = healed.First().GetEndPoint(0);
            if (!finalEnd.IsAlmostEqualTo(firstStart))
                try { healed.Add(Line.CreateBound(finalEnd, firstStart)); } catch { }

            return healed;
        }

        private double ComputeArea(List<Curve> curves)
        {
            XYZ origin = curves[0].GetEndPoint(0);
            XYZ sum = XYZ.Zero;
            foreach (Curve c in curves)
                sum += (c.GetEndPoint(0) - origin).CrossProduct(c.GetEndPoint(1) - origin);
            return 0.5 * sum.GetLength();
        }

        private XYZ CalculateLoopNormal(List<Curve> curves)
        {
            if (curves.Count < 2) return XYZ.BasisZ;
            XYZ p0 = curves[0].GetEndPoint(0);
            XYZ p1 = curves[0].GetEndPoint(1);
            XYZ v1 = (p1 - p0).Normalize();
            for (int i = 1; i < curves.Count; i++)
            {
                XYZ pNext = curves[i].GetEndPoint(1);
                XYZ v2 = (pNext - p0).Normalize();
                if (!v1.IsAlmostEqualTo(v2) && !v1.IsAlmostEqualTo(-v2))
                    return v1.CrossProduct(v2).Normalize();
            }
            return XYZ.BasisZ;
        }

        private XYZ ProjectPoint(XYZ point, Plane plane)
        {
            return point - (point - plane.Origin).DotProduct(plane.Normal) * plane.Normal;
        }

        // ═══════════════════════════════════════════
        // INNER CLASSES
        // ═══════════════════════════════════════════

        public class LinkSolid
        {
            public Solid Solid;
            public Outline Outline;
            public string CategoryName;
        }

        private class CutFailureHandler : IFailuresPreprocessor
        {
            public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
            {
                IList<FailureMessageAccessor> failures = failuresAccessor.GetFailureMessages();
                foreach (FailureMessageAccessor f in failures)
                {
                    if (f.GetSeverity() == FailureSeverity.Warning)
                        failuresAccessor.DeleteWarning(f);
                    else
                    {
                        try { failuresAccessor.ResolveFailure(f); }
                        catch { failuresAccessor.DeleteWarning(f); }
                    }
                }
                return FailureProcessingResult.ProceedWithCommit;
            }
        }
    }
}
