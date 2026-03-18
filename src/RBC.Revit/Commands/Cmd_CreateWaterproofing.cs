using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RBC.Revit.Services;

namespace RBC.Revit.Commands
{
    /// <summary>
    /// Lệnh tạo lớp chống thấm từ bề mặt được chọn
    /// Phiên bản 2: Sử dụng Wall/Floor hệ thống
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class Cmd_CreateWaterproofing : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            try
            {
                // 1. Khởi tạo Service
                var service = new WaterproofingService(uidoc);

                // 2. Cho phép người dùng chọn bề mặt
                Reference faceRef = service.PickPlanarFace();
                if (faceRef == null)
                {
                    return Result.Cancelled;
                }

                // 3. Tạo lớp chống thấm trong Transaction
                WaterproofingResult result;
                using (Transaction t = new Transaction(doc, "RBC: Tạo Lớp Chống Thấm"))
                {
                    t.Start();
                    result = service.CreateWaterproofingLayer(faceRef);
                    
                    if (!result.Success)
                    {
                        t.RollBack();
                        TaskDialog.Show("Lỗi", result.Message);
                        return Result.Failed;
                    }
                    
                    t.Commit();
                }

                // Không hiển thị dialog để tiết kiệm thời gian
                // Người dùng có thể tiếp tục pick face ngay

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show("Lỗi", $"Đã xảy ra lỗi: {ex.Message}");
                return Result.Failed;
            }
        }
    }
}
