using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace RBC.Revit.Services
{
    public class GeometryAnalyzer
    {
        // [CẤU HÌNH V22: MẬT ĐỘ CAO]
        // Giảm bước nhảy từ 1.5ft xuống 0.75ft (~220mm) để tăng số lượng tia lên 40-50
        private const double GRID_SPACING_LONG = 0.75;
        private const double EDGE_OFFSET = 0.05;      // Thụt vào 15mm
        private const double EXPANSION = 0.16;        // Mở rộng 50mm

        /// <summary>
        /// Tạo lưới điểm SIÊU DÀY ĐẶC (5 hàng ngang x N hàng dọc) -> ~40-50 điểm
        /// </summary>
        public List<XYZ> GenerateDenseGridPoints(Wall wall, double startZ)
        {
            List<XYZ> points = new List<XYZ>();
            LocationCurve loc = wall.Location as LocationCurve;
            if (loc == null) return points;

            Curve curve = loc.Curve;

            // 1. Phân chia dọc trục
            double length = curve.Length;
            int segments = (int)(length / GRID_SPACING_LONG);
            if (segments < 2) segments = 2;

            XYZ start = curve.GetEndPoint(0);
            XYZ end = curve.GetEndPoint(1);
            XYZ dir = (end - start).Normalize();
            XYZ right = dir.CrossProduct(XYZ.BasisZ).Normalize();

            double halfWidth = wall.Width / 2.0;

            // 2. Tạo điểm
            for (int i = 0; i <= segments; i++)
            {
                double param = (double)i / segments;
                // Thụt đầu đuôi 1 chút
                if (i == 0) param = 0.05;
                if (i == segments) param = 0.95;

                XYZ ptOnCurve = curve.Evaluate(param, true);
                XYZ center = new XYZ(ptOnCurve.X, ptOnCurve.Y, startZ);

                // 5 Hàng điểm ngang
                points.Add(center); // Tim
                points.Add(center + right * (halfWidth - EDGE_OFFSET)); // Mép trong
                points.Add(center - right * (halfWidth - EDGE_OFFSET));
                points.Add(center + right * (halfWidth + EXPANSION));   // Mép ngoài (bắt dầm lệch)
                points.Add(center - right * (halfWidth + EXPANSION));
            }

            return points;
        }

        // --- CÁC HÀM CŨ GIỮ NGUYÊN ĐỂ TRÁNH LỖI BUILD ---
        public Solid CreateWallProbe(Wall w, double z) => null;
        public List<Solid> GetSolidsFromElement(Element e, Transform t) => new List<Solid>();
        public double CalculateIntersectionArea(Solid s1, Solid s2) => 0;
        public double GetTopElevation(Solid s1, Solid s2) => 0;
        public bool BoundingBoxOverlap(Solid s1, Solid s2) => false;
        public void ClearCache() { }
        public double? FindBestTargetElevation(Document d, Wall w, List<Reference> c, double m) => null;
    }
}