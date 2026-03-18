using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace RBC.Revit.Services
{
    public class CadFloorExtractorService
    {
        private Document _doc;
        private const double TOLERANCE_FT = 5.0 / 304.8; // ~5mm

        public CadFloorExtractorService(Document doc)
        {
            _doc = doc;
        }

        public string GetLayerFromPick(Reference pickedRef)
        {
            try
            {
                var inst = _doc.GetElement(pickedRef.ElementId) as ImportInstance;
                if (inst == null) return null;
                XYZ pt = pickedRef.GlobalPoint;
                if (pt == null) return null;

                var opt = new Options { ComputeReferences = true };
                var geo = inst.get_Geometry(opt);
                if (geo == null) return null;

                double minDist = double.MaxValue;
                string closest = null;
                int count = 0;

                SearchLayerRecursive(geo, pt, ref minDist, ref closest, ref count);

                return minDist < 3.0 ? closest : null;
            }
            catch { return null; }
        }

        private void SearchLayerRecursive(GeometryElement geo, XYZ pt, ref double minDist, ref string closest, ref int count)
        {
            if (geo == null || count > 50000) return;
            foreach (GeometryObject obj in geo)
            {
                if (count > 50000) return;

                if (obj is GeometryInstance gi)
                {
                    var instGeo = gi.GetInstanceGeometry();
                    if (instGeo != null)
                        SearchLayerRecursive(instGeo, pt, ref minDist, ref closest, ref count);
                }
                else
                {
                    count++;
                    string layer = GetLayerName(obj);
                    if (string.IsNullOrEmpty(layer) || layer.StartsWith("Defpoints")) continue;
                    
                    double d = DistToGeo(obj, pt);
                    if (d < minDist) { minDist = d; closest = layer; }
                }
            }
        }

        private double DistToGeo(GeometryObject obj, XYZ pt)
        {
            try
            {
                if (obj is Line l) return DistPtSeg(pt, l.GetEndPoint(0), l.GetEndPoint(1));
                if (obj is PolyLine pl)
                {
                    var c = pl.GetCoordinates();
                    double min = double.MaxValue;
                    for (int i = 0; i < c.Count - 1; i++)
                        min = Math.Min(min, DistPtSeg(pt, c[i], c[i + 1]));
                    return min;
                }
                if (obj is Curve cv && cv.IsBound)
                    return DistPtSeg(pt, cv.GetEndPoint(0), cv.GetEndPoint(1));
            }
            catch { }
            return double.MaxValue;
        }

        private double DistPtSeg(XYZ p, XYZ a, XYZ b)
        {
            XYZ v = b - a, w = p - a;
            double c1 = w.DotProduct(v);
            if (c1 <= 0) return p.DistanceTo(a);
            double c2 = v.DotProduct(v);
            if (c2 <= c1) return p.DistanceTo(b);
            return p.DistanceTo(a + (c1 / c2) * v);
        }

        public string GetLayerName(GeometryObject obj)
        {
            try
            {
                if (obj.GraphicsStyleId != ElementId.InvalidElementId)
                    return (_doc.GetElement(obj.GraphicsStyleId) as GraphicsStyle)?.GraphicsStyleCategory?.Name;
            }
            catch { }
            return null;
        }

        public List<CurveLoop> GetHatchBoundariesFromCadLink(ImportInstance instance, string targetLayer)
        {
            var result = new List<CurveLoop>();
            if (instance == null || string.IsNullOrEmpty(targetLayer)) return result;

            string targetLower = targetLayer.ToLower();
            var looseLines = new List<Line>();

            try
            {
                var opt = new Options { ComputeReferences = false, IncludeNonVisibleObjects = false };
                var geoElement = instance.get_Geometry(opt);
                if (geoElement != null)
                {
                    CollectHatchRecursive(geoElement, targetLower, result, looseLines);
                }
            }
            catch { }

            // Nếu có nét rời rạc, gom chúng lại
            if (looseLines.Count > 0)
            {
                var looseLoops = BuildContiguousLoops(RemoveDuplicates(looseLines.Cast<Curve>().ToList()));
                result.AddRange(looseLoops);
            }

            return result;
        }

        private void CollectHatchRecursive(GeometryElement geo, string targetLower, List<CurveLoop> result, List<Line> looseLines)
        {
            if (geo == null) return;
            foreach (GeometryObject obj in geo)
            {
                if (obj is GeometryInstance gi)
                {
                    var instGeo = gi.GetInstanceGeometry();
                    if (instGeo != null) CollectHatchRecursive(instGeo, targetLower, result, looseLines);
                }
                else
                {
                    string layer = GetLayerName(obj);
                    if (string.IsNullOrEmpty(layer)) continue;
                    
                    if (layer.ToLower().Equals(targetLower) || layer.ToLower().Contains(targetLower) || targetLower.Contains(layer.ToLower()))
                    {
                        if (obj is PolyLine poly)
                        {
                            var coords = poly.GetCoordinates();
                            if (coords.Count >= 4)
                            {
                                var pts = coords.Select(p => new XYZ(p.X, p.Y, 0)).ToList();
                                if (pts.First().DistanceTo(pts.Last()) < 5.0 / 304.8)
                                {
                                    CurveLoop loop = new CurveLoop();
                                    for (int i = 0; i < pts.Count - 1; i++)
                                    {
                                        loop.Append(Line.CreateBound(pts[i], pts[i + 1]));
                                    }
                                    result.Add(loop);
                                }
                            }
                        }
                        else if (obj is Line line)
                        {
                            XYZ s = new XYZ(line.GetEndPoint(0).X, line.GetEndPoint(0).Y, 0);
                            XYZ e = new XYZ(line.GetEndPoint(1).X, line.GetEndPoint(1).Y, 0);
                            if (s.DistanceTo(e) > 0.005)
                            {
                                looseLines.Add(Line.CreateBound(s, e));
                            }
                        }
                        else if (obj is Arc arc)
                        {
                            XYZ s = new XYZ(arc.GetEndPoint(0).X, arc.GetEndPoint(0).Y, 0);
                            XYZ e = new XYZ(arc.GetEndPoint(1).X, arc.GetEndPoint(1).Y, 0);
                            XYZ m = new XYZ(arc.Evaluate(0.5, true).X, arc.Evaluate(0.5, true).Y, 0);
                            if (s.DistanceTo(e) > 0.005)
                            {
                                try { looseLines.Add(Line.CreateBound(s, e)); } catch { }
                            }
                        }
                    }
                }
            }
        }

        public List<Floor> CreateFloorFromHatchLoops(List<CurveLoop> rawLoops, ElementId floorTypeId, ElementId levelId, double offsetFromLevel)
        {
            if (rawLoops == null || rawLoops.Count == 0)
                throw new Exception("Không có boundary hợp lệ.");

            // 1. Lọc nhiễu / rác diện tích cực nhỏ và ép CurveLoop về CCW chuẩn
            List<CurveLoop> validLoops = OrientLoopsForRevit(rawLoops);

            if (validLoops.Count == 0)
                throw new Exception("Không có vòng biên dạng hợp lệ (các vòng tìm được có diện tích quá nhỏ).");

            // 5. Tạo Sàn
            List<Floor> createdFloors = new List<Floor>();
            using (Transaction t = new Transaction(_doc, "Create Floor from CAD"))
            {
                t.Start();
                try
                {
                    // Lần thử 1: Tạo khối Sàn TỔNG (thất bại nếu các mặt bằng sàn dẫm chân / giao cắt nhau)
#if REVIT2022_OR_GREATER
                    Floor floor = Floor.Create(_doc, validLoops, floorTypeId, levelId);
#else
                    Floor floor = Floor.Create(_doc, validLoops, floorTypeId, levelId);
#endif
                    SetOffset(floor, offsetFromLevel);
                    createdFloors.Add(floor);
                }
                catch
                {
                    // Lần thử 2: Nếu lỗi, tách ra tạo RIÊNG TỪNG SÀN cho từng CurveLoop (Cứu cánh tuyệt đối)
                    foreach (var loop in validLoops)
                    {
                        try
                        {
                            var f = Floor.Create(_doc, new List<CurveLoop> { loop }, floorTypeId, levelId);
                            SetOffset(f, offsetFromLevel);
                            createdFloors.Add(f);
                        }
                        catch { /* Bỏ qua vòng bị lỗi self-interection nội tại */ }
                    }
                }

                if (createdFloors.Count == 0)
                {
                    t.RollBack();
                    throw new Exception("Revit từ chối tạo sàn.\nNguyên nhân thường gặp: Biên dạng trong CAD bị chéo nét (hình số 8), dư thừa mẩu nét vụn bên trong, hoặc vát góc lỗi.");
                }

                t.Commit();
            }

            return createdFloors;
        }

        private void SetOffset(Floor floor, double offset)
        {
            if (floor != null && floor.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM) is Parameter p && !p.IsReadOnly)
            {
                p.Set(offset);
            }
        }

        private List<Curve> RemoveDuplicates(List<Curve> curves)
        {
            var unique = new List<Curve>();
            foreach (var c in curves)
            {
                bool isDup = false;
                XYZ s1 = c.GetEndPoint(0);
                XYZ e1 = c.GetEndPoint(1);
                
                foreach (var u in unique)
                {
                    XYZ s2 = u.GetEndPoint(0);
                    XYZ e2 = u.GetEndPoint(1);
                    
                    // Đo khoảng cách tuyệt đối ở cả 2 đầu. Tránh cắt nhầm nét giao nhau
                    if ((s1.DistanceTo(s2) < 0.005 && e1.DistanceTo(e2) < 0.005) ||
                        (s1.DistanceTo(e2) < 0.005 && e1.DistanceTo(s2) < 0.005))
                    {
                        isDup = true; 
                        break;
                    }
                }
                if (!isDup) unique.Add(c);
            }
            return unique;
        }

        private List<CurveLoop> BuildContiguousLoops(List<Curve> curves)
        {
            List<CurveLoop> loops = new List<CurveLoop>();
            List<Curve> remaining = new List<Curve>(curves);

            while (remaining.Count > 0)
            {
                Curve curr = remaining[0];
                remaining.RemoveAt(0);

                CurveLoop loop = new CurveLoop();
                loop.Append(curr);

                bool loopClosed = false;
                while (!loopClosed)
                {
                    XYZ endPt = curr.GetEndPoint(1);
                    Curve next = null;
                    bool reverseNext = false;
                    int nextIndex = -1;
                    double bestDist = double.MaxValue;

                    for (int i = 0; i < remaining.Count; i++)
                    {
                        var candidate = remaining[i];
                        double d0 = candidate.GetEndPoint(0).DistanceTo(endPt);
                        double d1 = candidate.GetEndPoint(1).DistanceTo(endPt);

                        if (d0 <= TOLERANCE_FT && d0 < bestDist)
                        {
                            next = candidate;
                            reverseNext = false;
                            nextIndex = i;
                            bestDist = d0;
                        }
                        if (d1 <= TOLERANCE_FT && d1 < bestDist)
                        {
                            next = candidate;
                            reverseNext = true;
                            nextIndex = i;
                            bestDist = d1;
                        }
                    }

                    if (nextIndex != -1 && next != null)
                    {
                        remaining.RemoveAt(nextIndex);
                        if (reverseNext) next = next.CreateReversed();
                        
                        // SNAP điểm Start của next trùng Khít 100% với điểm End của curr để CurveLoop.Append không throw Exception
                        next = RebaseCurve(next, endPt, next.GetEndPoint(1));

                        try
                        {
                            loop.Append(next);
                            curr = next;

                            // Kiểm tra đã khép vòng chưa (so sánh điểm cuối của curve mới thêm với điểm đầu của vòng)
                            if (curr.GetEndPoint(1).DistanceTo(loop.First().GetEndPoint(0)) <= TOLERANCE_FT)
                            {
                                loopClosed = true;
                            }
                        }
                        catch
                        {
                            break; // Lỗi đoạn nào gãy luôn loop đó
                        }
                    }
                    else
                    {
                        break; // Bị hở, không tìm thấy nét nối
                    }
                }

                if (loopClosed)
                {
                    // Snap điểm cuối của nét cuối cùng với điểm đầu tiên của vòng
                    XYZ exactStart = loop.First().GetEndPoint(0);
                    Curve lastCurve = loop.Last();
                    
                    if (!lastCurve.GetEndPoint(1).IsAlmostEqualTo(exactStart))
                    {
                        Curve fixedLast = RebaseCurve(lastCurve, lastCurve.GetEndPoint(0), exactStart);
                        
                        // Phải tạo loop mới vì không thể Replace curve trong CurveLoop
                        CurveLoop closedLoop = new CurveLoop();
                        int idx = 0;
                        int count = loop.Count();
                        foreach(Curve c in loop)
                        {
                            idx++;
                            if (idx == count) closedLoop.Append(fixedLast);
                            else closedLoop.Append(c);
                        }
                        loop = closedLoop;
                    }

                    if (!loop.IsOpen() && loop.Count() >= 3 && loop.HasPlane())
                    {
                        loops.Add(loop);
                    }
                }
            }

            return loops;
        }

        private Curve RebaseCurve(Curve c, XYZ newStart, XYZ newEnd)
        {
            if (c is Arc arc)
            {
                try 
                {
                    XYZ mid = arc.Evaluate(0.5, true);
                    return Arc.Create(newStart, newEnd, mid);
                }
                catch { return Line.CreateBound(newStart, newEnd); }
            }
            return Line.CreateBound(newStart, newEnd);
        }

        #region Orient Loops (CCW Outer Only)

        private List<CurveLoop> OrientLoopsForRevit(List<CurveLoop> loops)
        {
            List<CurveLoop> result = new List<CurveLoop>();
            
            // Tính diện tích và Bounding Box
            var loopData = loops.Select(l => new LoopNode { 
                Loop = l, 
                Area = Math.Abs(GetSignedArea(l)),
                BB = GetBoundingBox(l)
            }).Where(n => n.Area > 0.1) // Lọc rác CAD cực nhỏ (diện tích < ~0.01 m2)
            .OrderByDescending(n => n.Area).ToList();

            // Xây dựng cây chứa lồng nhau (Parent - Child)
            foreach (var node in loopData)
            {
                LoopNode parent = null;
                foreach (var pot in loopData)
                {
                    if (pot == node) continue;
                    if (pot.Area < node.Area) continue; // Cha phải to hơn

                    if (IsInside(node.Loop, pot.Loop, pot.BB))
                    {
                        if (parent == null || pot.Area < parent.Area) // Tìm Parent nhỏ nhất chứa node này
                        {
                            parent = pot;
                        }
                    }
                }

                if (parent != null)
                {
                    parent.Children.Add(node);
                    node.Parent = parent;
                }
            }

            // CHỈ LẤY VÒNG NGOÀI CÙNG (Depth 0 = Parent = null) THEO YÊU CẦU CỦA USER
            // Dọn dẹp hết các lỗ thủng bên trong (Children)
            foreach (var root in loopData.Where(n => n.Parent == null))
            {
                // Ép vòng ngoài cùng thành CCW (ngược chiều kim đồng hồ)
                result.Add(GetOrientedLoop(root.Loop, true));
            }

            return result;
        }

        private CurveLoop GetOrientedLoop(CurveLoop loop, bool wantCCW)
        {
            double area = GetSignedArea(loop);
            bool isCCW = area > 0;
            if (isCCW == wantCCW)
                return loop;

            // Không đúng chiều thì đảo ngược
            CurveLoop rev = new CurveLoop();
            foreach (Curve c in loop.Reverse())
            {
                rev.Append(c.CreateReversed());
            }
            return rev;
        }

        private double GetSignedArea(CurveLoop loop)
        {
            double area = 0;
            foreach (Curve c in loop)
            {
                XYZ p1 = c.GetEndPoint(0);
                XYZ p2 = c.GetEndPoint(1);
                area += (p1.X * p2.Y - p2.X * p1.Y);
            }
            return area * 0.5;
        }

        private BoundingBoxXYZ GetBoundingBox(CurveLoop loop)
        {
            double minX = double.MaxValue, minY = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue;
            foreach (Curve c in loop)
            {
                XYZ p = c.GetEndPoint(0);
                if (p.X < minX) minX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.X > maxX) maxX = p.X;
                if (p.Y > maxY) maxY = p.Y;
            }
            return new BoundingBoxXYZ { Min = new XYZ(minX, minY, 0), Max = new XYZ(maxX, maxY, 0) };
        }

        private bool IsInside(CurveLoop inner, CurveLoop outer, BoundingBoxXYZ outerBB)
        {
            XYZ p = inner.First().GetEndPoint(0);
            if (p.X <= outerBB.Min.X || p.X >= outerBB.Max.X || p.Y <= outerBB.Min.Y || p.Y >= outerBB.Max.Y)
                return false;

            int intersections = 0;
            foreach (Curve c in outer)
            {
                XYZ v1 = c.GetEndPoint(0);
                XYZ v2 = c.GetEndPoint(1);

                if ((v1.Y <= p.Y && v2.Y > p.Y) || (v2.Y <= p.Y && v1.Y > p.Y))
                {
                    double xInt = v1.X + (p.Y - v1.Y) / (v2.Y - v1.Y) * (v2.X - v1.X);
                    if (p.X < xInt) intersections++;
                }
            }
            return (intersections % 2) == 1;
        }

        class LoopNode
        {
            public CurveLoop Loop;
            public double Area;
            public BoundingBoxXYZ BB;
            public LoopNode Parent;
            public List<LoopNode> Children = new List<LoopNode>();
        }

        #endregion
    }
}
