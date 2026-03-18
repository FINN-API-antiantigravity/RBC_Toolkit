// RBC_Utils - CoordinateTransformer V1.0
using System.Collections.Generic;
using Autodesk.Revit.DB;

namespace RBC.Revit.Utils
{
    /// <summary>
    /// Utility class để transform tọa độ giữa Host Document và Link Documents
    /// </summary>
    public static class CoordinateTransformer
    {
        /// <summary>
        /// Lấy Total Transform của RevitLinkInstance
        /// Trả về Identity nếu linkInstance là null
        /// </summary>
        public static Transform GetLinkTransform(RevitLinkInstance linkInstance)
        {
            if (linkInstance == null)
                return Transform.Identity;
            
            return linkInstance.GetTotalTransform();
        }

        /// <summary>
        /// Transform danh sách CurveLoops từ Link Coordinate Space sang Host Coordinate Space
        /// </summary>
        public static IList<CurveLoop> TransformCurveLoops(IList<CurveLoop> loops, Transform transform)
        {
            if (loops == null || transform == null)
                return loops;

            List<CurveLoop> result = new List<CurveLoop>();
            
            foreach (CurveLoop loop in loops)
            {
                CurveLoop newLoop = CurveLoop.CreateViaCopy(loop);
                newLoop.Transform(transform);
                result.Add(newLoop);
            }
            
            return result;
        }

        /// <summary>
        /// Transform một điểm từ Link Coordinate Space sang Host Coordinate Space
        /// </summary>
        public static XYZ TransformPoint(XYZ point, Transform transform)
        {
            if (point == null || transform == null)
                return point;
            
            return transform.OfPoint(point);
        }

        /// <summary>
        /// Transform một điểm từ Host Coordinate Space sang Link Coordinate Space (Inverse)
        /// </summary>
        public static XYZ InverseTransformPoint(XYZ point, Transform transform)
        {
            if (point == null || transform == null)
                return point;
            
            return transform.Inverse.OfPoint(point);
        }

        /// <summary>
        /// Transform một Vector từ Link Coordinate Space sang Host Coordinate Space
        /// </summary>
        public static XYZ TransformVector(XYZ vector, Transform transform)
        {
            if (vector == null || transform == null)
                return vector;
            
            return transform.OfVector(vector);
        }

        /// <summary>
        /// Transform một Line từ Link sang Host
        /// </summary>
        public static Line TransformLine(Line line, Transform transform)
        {
            if (line == null || transform == null)
                return line;

            XYZ start = transform.OfPoint(line.GetEndPoint(0));
            XYZ end = transform.OfPoint(line.GetEndPoint(1));
            
            return Line.CreateBound(start, end);
        }

        /// <summary>
        /// Transform một Solid từ Link Coordinate Space sang Host Coordinate Space
        /// Sử dụng SolidUtils.CreateTransformed — bảo toàn toàn bộ topology (vertices, faces, edges)
        /// </summary>
        public static Solid TransformSolid(Solid solid, Transform transform)
        {
            if (solid == null || transform == null || transform.IsIdentity)
                return solid;
            
            return SolidUtils.CreateTransformed(solid, transform);
        }
    }
}
