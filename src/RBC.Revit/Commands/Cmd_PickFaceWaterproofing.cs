using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RBC.Revit.Services;
using RBC.UI.Views;
using RBC.UI.ViewModels;

namespace RBC.Revit.Commands
{
    /// <summary>
    /// Lệnh tạo chống thấm mặt đứng bằng pick face liên tục
    /// Cho phép chọn WallType và chiều cao mặc định
    /// Lần pick đầu tiên sẽ định nghĩa chiều cao chuẩn cho các lần pick sau
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class Cmd_PickFaceWaterproofing : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            try
            {
                // 1. Lấy danh sách WallTypes
                var wallTypes = new FilteredElementCollector(doc)
                    .OfClass(typeof(WallType))
                    .Cast<WallType>()
                    .Where(wt => wt.Kind == WallKind.Basic)
                    .OrderBy(wt => wt.Name)
                    .ToList();

                if (wallTypes.Count == 0)
                {
                    TaskDialog.Show("Lỗi", "Không tìm thấy WallType nào trong project.");
                    return Result.Failed;
                }

                // 2. Hiển thị dialog cài đặt
                var viewModel = new PickFaceWaterproofingViewModel(null);
                var dialog = new PickFaceWaterproofingView();
                
                viewModel = new PickFaceWaterproofingViewModel(() => dialog.Close());
                
                foreach (var wt in wallTypes)
                {
                    viewModel.AddWallType(wt.Id.ToString(), wt.Name);
                }
                
                viewModel.SelectWallTypeByName("RBC_Chống thấm 10mm");
                
                dialog.DataContext = viewModel;
                dialog.ShowDialog();

                if (!viewModel.IsConfirmed)
                {
                    return Result.Cancelled;
                }

                // 3. Lấy thông số từ dialog
                string selectedWallTypeName = viewModel.SelectedWallType?.Name;
                WallType selectedWallType = wallTypes.FirstOrDefault(wt => wt.Name == selectedWallTypeName);
                
                if (selectedWallType == null)
                {
                    TaskDialog.Show("Lỗi", "Không tìm thấy WallType đã chọn.");
                    return Result.Failed;
                }

                double defaultHeightMm = viewModel.DefaultHeight;
                bool useSelectedFaceHeight = viewModel.UseSelectedFaceHeight;

                // 4. Khởi tạo Service
                var service = new WaterproofingService(uidoc);

                // 5. Biến lưu thông số chuẩn từ lần pick đầu tiên
                bool isFirstPick = true;
                double referenceHeightFeet = 0;      // Chiều cao chuẩn (internal units)
                double referenceBaseZ = 0;            // Cao độ đáy chuẩn (internal units)

                int wallsCreated = 0;
                double totalArea = 0;

                while (true)
                {
                    try
                    {
                        Reference faceRef = service.PickPlanarFace();
                        if (faceRef == null)
                        {
                            break;
                        }

                        Element hostElement = doc.GetElement(faceRef);
                        GeometryObject geoObj = hostElement.GetGeometryObjectFromReference(faceRef);

                        if (!(geoObj is PlanarFace face))
                        {
                            continue;
                        }

                        XYZ normal = face.FaceNormal;
                        bool isVertical = Math.Abs(normal.Z) < 0.1;

                        if (!isVertical)
                        {
                            TaskDialog.Show("Thông báo", "Vui lòng chọn mặt ĐỨNG. Mặt ngang sẽ bị bỏ qua.");
                            continue;
                        }

                        // Lấy thông số của mặt hiện tại
                        var faceParams = GetFaceParameters(face);
                        double currentMinZ = faceParams.minZ;
                        double currentHeight = faceParams.height;

                        // LẦN PICK ĐẦU TIÊN: Lưu thông số làm chuẩn
                        if (isFirstPick)
                        {
                            if (useSelectedFaceHeight)
                            {
                                // Dùng chiều cao và cao độ từ mặt đầu tiên
                                referenceHeightFeet = currentHeight;
                                referenceBaseZ = currentMinZ;
                            }
                            else
                            {
                                // Dùng chiều cao setup + cao độ từ mặt đầu tiên
                                referenceHeightFeet = UnitUtils.ConvertToInternalUnits(defaultHeightMm, UnitTypeId.Millimeters);
                                referenceBaseZ = currentMinZ;
                            }
                            isFirstPick = false;
                        }

                        // Tạo wall với thông số chuẩn
                        using (Transaction t = new Transaction(doc, "RBC: Tạo Chống Thấm Pick Face"))
                        {
                            t.Start();
                            
                            var result = service.CreateWaterproofingWallWithFixedParams(
                                face, 
                                hostElement, 
                                selectedWallType.Id,
                                referenceHeightFeet,
                                referenceBaseZ
                            );

                            if (result.Success)
                            {
                                wallsCreated++;
                                totalArea += result.AreaSquareMeters;
                                t.Commit();
                            }
                            else
                            {
                                t.RollBack();
                                // Hiển thị lỗi để debug
                                TaskDialog.Show("Lỗi tạo tường", result.Message);
                            }
                        }
                    }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                    {
                        break;
                    }
                }

                // 6. Hiển thị kết quả
                if (wallsCreated > 0)
                {
                    double heightMm = UnitUtils.ConvertFromInternalUnits(referenceHeightFeet, UnitTypeId.Millimeters);
                    TaskDialog.Show("Hoàn thành", 
                        $"Đã tạo {wallsCreated} tường chống thấm\n" +
                        $"Chiều cao chuẩn: {heightMm:F0} mm\n" +
                        $"Tổng diện tích: {totalArea:F2} m²");
                }
                else
                {
                    TaskDialog.Show("Thông báo", "Không có tường nào được tạo.");
                }

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show("Lỗi", $"Đã xảy ra lỗi: {ex.Message}");
                return Result.Failed;
            }
        }

        /// <summary>
        /// Lấy thông số minZ và height từ face
        /// </summary>
        private (double minZ, double height) GetFaceParameters(PlanarFace face)
        {
            IList<CurveLoop> loops = face.GetEdgesAsCurveLoops();
            double minZ = double.MaxValue;
            double maxZ = double.MinValue;

            foreach (CurveLoop loop in loops)
            {
                foreach (Curve curve in loop)
                {
                    XYZ start = curve.GetEndPoint(0);
                    XYZ end = curve.GetEndPoint(1);
                    minZ = Math.Min(minZ, Math.Min(start.Z, end.Z));
                    maxZ = Math.Max(maxZ, Math.Max(start.Z, end.Z));
                }
            }

            return (minZ, maxZ - minZ);
        }
    }
}
