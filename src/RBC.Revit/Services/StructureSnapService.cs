using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace RBC.Revit.Services
{
    /// <summary>
    /// Service thực hiện snap biên dạng lỗ mở vào cấu kiện kết cấu
    /// Snap tolerance: 20mm
    /// Target: Dầm, Cột, Vách trong host file
    /// </summary>
    public class StructureSnapService
    {
        private readonly Document _doc;
        private readonly View3D _view3D;
        
        // Snap tolerance: 20mm = ~0.0656 feet
        private const double SNAP_TOLERANCE = 0.0656;
        
        // Angle tolerance để kiểm tra song song (5 độ)
        private const double PARALLEL_ANGLE_TOLERANCE = 5.0 * Math.PI / 180.0;

        public StructureSnapService(Document doc, View3D view3D = null)
        {
            _doc = doc;
            _view3D = view3D ?? Get3DView();
        }

        #region Public Methods

        /// <summary>
        /// Snap CurveLoop vào các cấu kiện kết cấu gần đó
        /// </summary>
        /// <param name="originalLoop">CurveLoop gốc từ CAD</param>
        /// <returns>CurveLoop đã được snap hoặc null nếu lỗi</returns>
        public CurveLoop SnapToStructure(CurveLoop originalLoop)
        {
            if (originalLoop == null) return null;

            // Chuyển CurveLoop thành list các cạnh
            var edges = new List<EdgeInfo>();
            foreach (Curve curve in originalLoop)
            {
                if (curve is Line line)
                {
                    edges.Add(new EdgeInfo
                    {
                        StartPoint = line.GetEndPoint(0),
                        EndPoint = line.GetEndPoint(1),
                        Direction = (line.GetEndPoint(1) - line.GetEndPoint(0)).Normalize(),
                        OriginalCurve = line
                    });
                }
            }

            if (edges.Count < 3) return originalLoop;

            // Snap từng cạnh
            for (int i = 0; i < edges.Count; i++)
            {
                TrySnapEdge(edges[i]);
            }

            // Tính lại các góc sau khi snap
            RecalculateCorners(edges);

            // Tạo CurveLoop mới
            return CreateCurveLoopFromEdges(edges);
        }

        #endregion

        #region Edge Snapping

        /// <summary>
        /// Thử snap một cạnh vào cấu kiện kết cấu
        /// </summary>
        private void TrySnapEdge(EdgeInfo edge)
        {
            // Tính trung điểm và pháp tuyến
            XYZ midPoint = (edge.StartPoint + edge.EndPoint) / 2.0;
            XYZ edgeDir = edge.Direction;
            
            // Pháp tuyến trong mặt phẳng XY (vuông góc với cạnh)
            XYZ normal1 = new XYZ(-edgeDir.Y, edgeDir.X, 0).Normalize();
            XYZ normal2 = new XYZ(edgeDir.Y, -edgeDir.X, 0).Normalize();

            // Thử snap theo cả 2 hướng pháp tuyến
            var snap1 = FindSnapTarget(midPoint, normal1);
            var snap2 = FindSnapTarget(midPoint, normal2);

            // Chọn snap gần nhất
            SnapResult bestSnap = null;
            if (snap1 != null && snap2 != null)
            {
                bestSnap = snap1.Distance < snap2.Distance ? snap1 : snap2;
            }
            else
            {
                bestSnap = snap1 ?? snap2;
            }

            if (bestSnap != null && bestSnap.Distance <= SNAP_TOLERANCE)
            {
                // Kiểm tra mặt kết cấu có song song với cạnh không
                if (IsParallel(edge.Direction, bestSnap.FaceNormal))
                {
                    // Dời cạnh
                    edge.SnapOffset = bestSnap.SnapVector;
                    edge.WasSnapped = true;
                }
            }
        }

        /// <summary>
        /// Tìm mặt kết cấu để snap theo hướng cho trước
        /// </summary>
        private SnapResult FindSnapTarget(XYZ origin, XYZ direction)
        {
            if (_view3D == null) return null;

            try
            {
                // Tạo filter cho các cấu kiện kết cấu (trong host file, không phải link)
                var categoryFilter = new ElementMulticategoryFilter(new List<BuiltInCategory>
                {
                    BuiltInCategory.OST_StructuralFraming,  // Dầm
                    BuiltInCategory.OST_StructuralColumns,  // Cột
                    BuiltInCategory.OST_Walls               // Vách
                });

                var refIntersector = new ReferenceIntersector(
                    categoryFilter,
                    FindReferenceTarget.Face,
                    _view3D);
                
                // Không tìm trong Revit Links
                refIntersector.FindReferencesInRevitLinks = false;

                var result = refIntersector.FindNearest(origin, direction);
                if (result == null) return null;

                var reference = result.GetReference();
                if (reference == null) return null;

                // Lấy thông tin mặt
                var element = _doc.GetElement(reference.ElementId);
                if (element == null) return null;

                var geo = element.GetGeometryObjectFromReference(reference);
                XYZ faceNormal = XYZ.BasisZ;

                if (geo is Face face && face is PlanarFace planarFace)
                {
                    faceNormal = planarFace.FaceNormal;
                }

                XYZ hitPoint = result.GetReference().GlobalPoint;
                double distance = origin.DistanceTo(hitPoint);
                XYZ snapVector = hitPoint - origin;

                return new SnapResult
                {
                    Distance = distance,
                    HitPoint = hitPoint,
                    SnapVector = snapVector,
                    FaceNormal = faceNormal,
                    TargetElement = element
                };
            }
            catch
            {
                return null;
            }
        }

        #endregion

        #region Corner Recalculation

        /// <summary>
        /// Tính lại các góc sau khi snap các cạnh
        /// </summary>
        private void RecalculateCorners(List<EdgeInfo> edges)
        {
            for (int i = 0; i < edges.Count; i++)
            {
                var current = edges[i];
                var next = edges[(i + 1) % edges.Count];

                // Áp dụng snap offset nếu có
                if (current.WasSnapped)
                {
                    current.StartPoint = current.StartPoint + current.SnapOffset;
                    current.EndPoint = current.EndPoint + current.SnapOffset;
                }
            }

            // Tính giao điểm mới cho các cạnh liền kề
            for (int i = 0; i < edges.Count; i++)
            {
                var current = edges[i];
                var next = edges[(i + 1) % edges.Count];

                // Tính giao điểm của 2 đường thẳng vô hạn
                var intersection = GetLineIntersection(
                    current.StartPoint, current.EndPoint,
                    next.StartPoint, next.EndPoint);

                if (intersection != null)
                {
                    current.EndPoint = intersection;
                    next.StartPoint = intersection;
                }
            }
        }

        /// <summary>
        /// Tính giao điểm của 2 đường thẳng (trong mặt phẳng XY)
        /// </summary>
        private XYZ GetLineIntersection(XYZ p1, XYZ p2, XYZ p3, XYZ p4)
        {
            double d1x = p2.X - p1.X;
            double d1y = p2.Y - p1.Y;
            double d2x = p4.X - p3.X;
            double d2y = p4.Y - p3.Y;

            double cross = d1x * d2y - d1y * d2x;
            if (Math.Abs(cross) < 1e-10) return null; // Song song

            double t = ((p3.X - p1.X) * d2y - (p3.Y - p1.Y) * d2x) / cross;

            double x = p1.X + t * d1x;
            double y = p1.Y + t * d1y;
            double z = (p1.Z + p2.Z + p3.Z + p4.Z) / 4.0;

            return new XYZ(x, y, z);
        }

        #endregion

        #region Utility Methods

        /// <summary>
        /// Kiểm tra 2 vector có song song không (bỏ qua thành phần Z)
        /// </summary>
        private bool IsParallel(XYZ edgeDir, XYZ faceNormal)
        {
            // Edge song song với face khi edgeDir vuông góc với faceNormal
            // trong mặt phẳng XY
            XYZ edge2D = new XYZ(edgeDir.X, edgeDir.Y, 0).Normalize();
            XYZ normal2D = new XYZ(faceNormal.X, faceNormal.Y, 0);
            
            if (normal2D.GetLength() < 0.01) return true; // Face nằm ngang

            normal2D = normal2D.Normalize();
            double dot = Math.Abs(edge2D.DotProduct(normal2D));
            double angle = Math.Acos(Math.Min(1.0, dot));

            // Song song nếu dot product gần 0 (vuông góc)
            return angle > (Math.PI / 2 - PARALLEL_ANGLE_TOLERANCE);
        }

        /// <summary>
        /// Tạo CurveLoop từ danh sách edges
        /// </summary>
        private CurveLoop CreateCurveLoopFromEdges(List<EdgeInfo> edges)
        {
            try
            {
                var curves = new List<Curve>();
                foreach (var edge in edges)
                {
                    if (!edge.StartPoint.IsAlmostEqualTo(edge.EndPoint, 0.001))
                    {
                        curves.Add(Line.CreateBound(edge.StartPoint, edge.EndPoint));
                    }
                }

                if (curves.Count < 3) return null;
                return CurveLoop.Create(curves);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Lấy 3D View để sử dụng ReferenceIntersector
        /// </summary>
        private View3D Get3DView()
        {
            return new FilteredElementCollector(_doc)
                .OfClass(typeof(View3D))
                .Cast<View3D>()
                .FirstOrDefault(v => !v.IsTemplate && v.Name.Contains("{3D}"));
        }

        #endregion

        #region Helper Classes

        private class EdgeInfo
        {
            public XYZ StartPoint { get; set; }
            public XYZ EndPoint { get; set; }
            public XYZ Direction { get; set; }
            public Curve OriginalCurve { get; set; }
            public XYZ SnapOffset { get; set; } = XYZ.Zero;
            public bool WasSnapped { get; set; }
        }

        private class SnapResult
        {
            public double Distance { get; set; }
            public XYZ HitPoint { get; set; }
            public XYZ SnapVector { get; set; }
            public XYZ FaceNormal { get; set; }
            public Element TargetElement { get; set; }
        }

        #endregion
    }
}
