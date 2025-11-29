using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RBC.Revit.Commands
{
    [Transaction(TransactionMode.Manual)]
    public class DebugRayCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            // 1. Chọn tường
            Reference r;
            try { r = uidoc.Selection.PickObject(Autodesk.Revit.UI.Selection.ObjectType.Element, "CHỌN TƯỜNG ĐỂ KHÁM NGHIỆM"); }
            catch { return Result.Cancelled; }

            Wall wall = doc.GetElement(r) as Wall;
            View3D view3D = doc.ActiveView as View3D;

            if (view3D == null)
            {
                TaskDialog.Show("Lỗi", "Vui lòng chạy trên View 3D!");
                return Result.Failed;
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"--- BÁO CÁO ĐIỀU TRA ---");
            sb.AppendLine($"Wall ID: {wall.Id}");

            // 2. PHÂN TÍCH HÌNH HỌC (GEOMETRY) - QUAN TRỌNG
            // Lấy BoundingBox thực tế để biết tường đang nằm ở cao độ nào (bỏ qua Level)
            BoundingBoxXYZ wallBox = wall.get_BoundingBox(null);
            if (wallBox == null)
            {
                TaskDialog.Show("Lỗi", "Tường không có BoundingBox (Hình học bị lỗi).");
                return Result.Failed;
            }

            double wallBottomZ = wallBox.Min.Z; // Cao độ đáy thực tế của tường
            sb.AppendLine($"Cao độ đáy tường (Geometry Z): {wallBottomZ:F4} feet (~{wallBottomZ * 304.8:F0} mm)");

            // Lấy tâm tường
            LocationCurve loc = wall.Location as LocationCurve;
            XYZ midPoint = loc.Curve.Evaluate(0.5, true);

            // 3. TÍNH ĐIỂM BẮN (SỬA LẠI LOGIC)
            // Bắt đầu từ đáy tường + 100mm (để chắc chắn nằm trong tường)
            XYZ startPoint = new XYZ(midPoint.X, midPoint.Y, wallBottomZ + 0.5);
            sb.AppendLine($"Điểm bắn tia (Start Point): {startPoint}");

            // 4. KIỂM TRA 1: DÙNG TIA (RAYTRACE)
            sb.AppendLine($"\n[TEST 1] BẮN TIA (ReferenceIntersector)");

            ReferenceIntersector intersector = new ReferenceIntersector(view3D);
            intersector.FindReferencesInRevitLinks = true;
            intersector.TargetType = FindReferenceTarget.All;

            XYZ direction = new XYZ(0, 0, -1);
            var context = intersector.FindNearest(startPoint, direction);

            // Vẽ tia để check visual
            using (Transaction t = new Transaction(doc, "Draw Debug Ray"))
            {
                t.Start();
                try
                {
                    // Vẽ tia dài 10m xuống dưới
                    XYZ endPoint = startPoint + (direction * 30);
                    Line line = Line.CreateBound(startPoint, endPoint);
                    Plane plane = Plane.CreateByNormalAndOrigin(XYZ.BasisX, startPoint);
                    SketchPlane sk = SketchPlane.Create(doc, plane);
                    doc.Create.NewModelCurve(line, sk);
                    sb.AppendLine("-> Đã vẽ tia ModelLine màu đỏ.");
                }
                catch { }
                t.Commit();
            }

            if (context != null)
            {
                double distMm = context.Proximity * 304.8;
                sb.AppendLine($"-> KẾT QUẢ: TRÚNG MỤC TIÊU! Cách {distMm:F1} mm");
                Reference hitRef = context.GetReference();

                if (hitRef.LinkedElementId != ElementId.InvalidElementId)
                {
                    sb.AppendLine($"-> LOẠI: ĐỐI TƯỢNG LINKED (ID: {hitRef.LinkedElementId})");
                }
                else
                {
                    Element localHit = doc.GetElement(hitRef.ElementId);
                    sb.AppendLine($"-> LOẠI: FILE LOCAL - {localHit.Category.Name}");
                }
            }
            else
            {
                sb.AppendLine("-> KẾT QUẢ: KHÔNG TRÚNG GÌ (NULL)");
                sb.AppendLine("-> NHẬN ĐỊNH: View 3D không nhìn thấy dầm, hoặc dầm nằm lệch vị trí tia.");
            }

            // 5. KIỂM TRA 2: QUÉT VẬT LÝ (BRUTE FORCE SCAN) - MẠNH MẼ HƠN
            // Phần này không dùng tia, mà dùng toán học để tìm xem có cái dầm nào nằm dưới chân tường không
            sb.AppendLine($"\n[TEST 2] QUÉT VẬT LÝ (Deep Scan)");

            // Tạo một hộp tìm kiếm nhỏ dưới chân tường
            XYZ minPt = new XYZ(midPoint.X - 0.5, midPoint.Y - 0.5, wallBottomZ - 5.0); // Tìm sâu xuống 5 feet
            XYZ maxPt = new XYZ(midPoint.X + 0.5, midPoint.Y + 0.5, wallBottomZ);
            Outline searchBox = new Outline(minPt, maxPt);

            // Lấy tất cả Revit Link
            var links = new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>();
            int foundInLinks = 0;

            foreach (var link in links)
            {
                Document linkDoc = link.GetLinkDocument();
                if (linkDoc == null) continue;

                // Biến đổi hộp tìm kiếm sang tọa độ của Link
                Transform tf = link.GetTotalTransform();
                Transform invTf = tf.Inverse;

                // Vì Outline không transform được, ta dùng BoundingBoxIntersectsFilter nôm na
                // Cách tốt nhất: Lấy dầm trong Link, biến đổi về Host và check

                var structuralElements = new FilteredElementCollector(linkDoc)
                    .OfClass(typeof(FamilyInstance)) // Dầm
                    .OfCategory(BuiltInCategory.OST_StructuralFraming)
                    .WhereElementIsNotElementType();

                foreach (Element elem in structuralElements)
                {
                    // Lấy BBox của dầm trong không gian Host
                    BoundingBoxXYZ elemBox = elem.get_BoundingBox(null);
                    if (elemBox == null) continue;

                    // Transform BBox này về toạ độ Host
                    XYZ minInHost = tf.OfPoint(elemBox.Min);
                    XYZ maxInHost = tf.OfPoint(elemBox.Max);

                    // Kiểm tra xem điểm bắn (startPoint) có nằm trên mặt phẳng XY của dầm không
                    // Logic đơn giản: X_Start nằm giữa X_Min/Max và Y_Start nằm giữa Y_Min/Max
                    bool isUnderX = (startPoint.X >= Math.Min(minInHost.X, maxInHost.X)) && (startPoint.X <= Math.Max(minInHost.X, maxInHost.X));
                    bool isUnderY = (startPoint.Y >= Math.Min(minInHost.Y, maxInHost.Y)) && (startPoint.Y <= Math.Max(minInHost.Y, maxInHost.Y));

                    if (isUnderX && isUnderY)
                    {
                        // Kiểm tra Z: Dầm phải nằm dưới tường
                        double beamTopZ = Math.Max(minInHost.Z, maxInHost.Z);
                        if (beamTopZ <= wallBottomZ + 0.1) // Sai số tí
                        {
                            sb.AppendLine($"-> TÌM THẤY DẦM TIỀM NĂNG TRONG LINK: {link.Name}");
                            sb.AppendLine($"   ID Dầm: {elem.Id}");
                            sb.AppendLine($"   Cao độ mặt dầm (Host Z): {beamTopZ:F4}");
                            sb.AppendLine($"   Khoảng hở với tường: {(wallBottomZ - beamTopZ) * 304.8:F1} mm");
                            foundInLinks++;
                        }
                    }
                }
            }

            if (foundInLinks == 0)
            {
                sb.AppendLine("-> KHÔNG TÌM THẤY Dầm nào nằm thẳng hàng dưới chân tường (kể cả quét ẩn).");
                sb.AppendLine("-> NGHI VẤN: Tường và Dầm bị lệch vị trí trên mặt bằng (X,Y)?");
            }

            TaskDialog.Show("Kết quả Điều tra", sb.ToString());
            return Result.Succeeded;
        }
    }
}