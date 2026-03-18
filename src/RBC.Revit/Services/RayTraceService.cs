using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace RBC.Revit.Services
{
    public class RayTraceService
    {
        private const double MAX_SEARCH_DISTANCE_FEET = 10.0; // Tầm quét 3m
        private const double EDGE_TOLERANCE = 0.00328; // 1mm thụt lề bề rộng
        private const double END_OFFSET = 0.32; // 100mm thụt đầu/đuôi tường

        private GeometryAnalyzer _analyzer;

        public RayTraceService()
        {
            _analyzer = new GeometryAnalyzer();
        }

        // [OPTIMIZATION] Hàm dọn dẹp Cache sau khi chạy xong 1 batch
        public void ClearCache() => _analyzer.ClearCache();

        public ReferenceIntersector CreateIntersector(View3D view3D)
        {
            // Lọc rộng để không bỏ sót bất cứ thứ gì có thể là Sàn/Dầm
            List<BuiltInCategory> cats = new List<BuiltInCategory>
            {
                BuiltInCategory.OST_Floors,
                BuiltInCategory.OST_StructuralFraming,
                BuiltInCategory.OST_Walls, // Cần Wall để detect chính nó
                BuiltInCategory.OST_GenericModel,
                // [FIX LỖI] Đổi OST_Foundation -> OST_StructuralFoundation
                BuiltInCategory.OST_StructuralFoundation
            };
            ElementMulticategoryFilter filter = new ElementMulticategoryFilter(cats);

            ReferenceIntersector intersector = new ReferenceIntersector(filter, FindReferenceTarget.Element, view3D);
            intersector.FindReferencesInRevitLinks = true;
            return intersector;
        }

        public double? FindTarget(Document doc, ReferenceIntersector intersector, Wall wall)
        {
            LocationCurve loc = wall.Location as LocationCurve;
            if (loc == null) return null;

            BoundingBoxXYZ box = wall.get_BoundingBox(null);
            if (box == null) return null;

            // 1. GENERATE 9 POINTS (LƯỚI 3x3)
            // Bắn từ bên trong chân tường 1 chút để tránh mặt phẳng trùng
            double startZ = box.Min.Z + 0.5;
            List<XYZ> points = Generate9GridPoints(loc.Curve, wall.Width, startZ);

            // 2. SCOUTING (Thu thập ứng viên)
            // Dùng HashSet để loại bỏ trùng lặp ngay từ đầu (Tăng tốc)
            HashSet<string> uniqueRefIds = new HashSet<string>();
            List<Reference> candidates = new List<Reference>();

            foreach (XYZ pt in points)
            {
                // Bắn tia xuống
                IList<ReferenceWithContext> hits = intersector.Find(pt, XYZ.BasisZ.Negate());

                // Duyệt qua các vật cản gần nhất
                foreach (var hit in hits.OrderBy(x => x.Proximity))
                {
                    if (hit.Proximity > MAX_SEARCH_DISTANCE_FEET) break;

                    Reference r = hit.GetReference();

                    // Bỏ qua chính bản thân tường đang xét (Self-Hit)
                    if (r.ElementId == wall.Id) continue;

                    // Tạo Key duy nhất (ID + LinkID)
                    string key = $"{r.ElementId}_{r.LinkedElementId}";

                    if (!uniqueRefIds.Contains(key))
                    {
                        // Kiểm tra sơ bộ xem có phải Sàn/Dầm không
                        if (IsValidCategory(doc, r))
                        {
                            uniqueRefIds.Add(key);
                            candidates.Add(r);
                        }
                    }
                    // Nếu gặp vật cản cứng (Sàn/Dầm) thì tia này dừng lại, không xuyên tiếp
                    // Trừ khi vật cản đó là Wall khác thì có thể xuyên qua
                    if (IsValidCategory(doc, r)) break;
                }
            }

            // 3. ANALYZE (Phân xử bằng hình học)
            if (candidates.Count == 0) return null;

            // Gọi GeometryAnalyzer để tính Volume và chọn Winner
            return _analyzer.FindBestTargetElevation(doc, wall, candidates, MAX_SEARCH_DISTANCE_FEET);
        }

        // --- HELPERS ---

        private List<XYZ> Generate9GridPoints(Curve curve, double width, double z)
        {
            List<XYZ> results = new List<XYZ>();

            XYZ start = curve.GetEndPoint(0);
            XYZ end = curve.GetEndPoint(1);
            XYZ dir = (end - start).Normalize();
            XYZ right = dir.CrossProduct(XYZ.BasisZ).Normalize();

            // 3 Điểm dọc trục (Thụt vào END_OFFSET để tránh đầu mút)
            XYZ pStart = start + dir * END_OFFSET;
            XYZ pEnd = end - dir * END_OFFSET;
            XYZ pMid = curve.Evaluate(0.5, true);

            // Nếu tường quá ngắn (< 600mm), chỉ lấy 1 điểm giữa
            if (start.DistanceTo(end) < END_OFFSET * 2.5)
            {
                pStart = pMid;
                pEnd = pMid;
            }

            List<XYZ> longitudinal = new List<XYZ> { pStart, pMid, pEnd };

            // Offset bề ngang
            double offset = (width / 2.0) - EDGE_TOLERANCE;

            foreach (XYZ pt in longitudinal)
            {
                XYZ center = new XYZ(pt.X, pt.Y, z);
                results.Add(center); // Tim
                results.Add(center + right * offset); // Phải
                results.Add(center - right * offset); // Trái
            }

            // Distinct lại đề phòng tường ngắn quá các điểm trùng nhau
            return results.Distinct().ToList();
        }

        private bool IsValidCategory(Document doc, Reference r)
        {
            Element e = null;
            if (r.LinkedElementId != ElementId.InvalidElementId)
            {
                RevitLinkInstance link = doc.GetElement(r.ElementId) as RevitLinkInstance;
                if (link != null)
                {
                    Document linkDoc = link.GetLinkDocument();
                    if (linkDoc != null) e = linkDoc.GetElement(r.LinkedElementId);
                }
            }
            else
            {
                e = doc.GetElement(r.ElementId);
            }

            if (e == null) return false;

            // Tắt cảnh báo Obsolete cho Revit 2024+
#pragma warning disable CS0618
            BuiltInCategory bic = (BuiltInCategory)e.Category.Id.IntegerValue;
#pragma warning restore CS0618

            return bic == BuiltInCategory.OST_Floors ||
                   bic == BuiltInCategory.OST_StructuralFraming ||
                   bic == BuiltInCategory.OST_GenericModel ||
                   // [FIX LỖI] Đổi OST_Foundation -> OST_StructuralFoundation
                   bic == BuiltInCategory.OST_StructuralFoundation;
        }
    }
}