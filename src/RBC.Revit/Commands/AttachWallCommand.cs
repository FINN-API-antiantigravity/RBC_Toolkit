using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RBC.Core.Models;
using RBC.Core.ViewModels;
using RBC.Revit.Services;
using RBC.UI.ViewModels;
using RBC.UI.Views;

namespace RBC.Revit.Commands
{
    [Transaction(TransactionMode.Manual)]
    public class AttachWallCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            // 1. Khởi tạo Services
            var selectionService = new SelectionService();
            var rayTraceService = new RayTraceService();

            // 2. Lấy dữ liệu đầu vào
            List<WallTypeItemViewModel> data;

            // Logic lấy tường như cũ
            if (uidoc.ActiveView.ViewType == ViewType.ThreeD)
            {
                try
                {
                    var selection = uidoc.Selection.PickObjects(Autodesk.Revit.UI.Selection.ObjectType.Element, "Quét chọn tường cần Attach");
                    var ids = selection.Select(r => r.ElementId).ToList();
                    data = selectionService.GetGroupedWalls(doc, ids);
                }
                catch { return Result.Cancelled; }
            }
            else
            {
                data = selectionService.GetGroupedWalls(doc);
            }

            if (data == null || data.Count == 0)
            {
                TaskDialog.Show("RBC Toolkit", "Không tìm thấy tường nào phù hợp.");
                return Result.Succeeded;
            }

            // 3. Chuẩn bị View 3D cho Raytrace (Bắt buộc)
            // Nếu Active View không phải 3D, tìm cái 3D default
            View3D view3D = null;
            if (doc.ActiveView is View3D v3d && !v3d.IsTemplate)
            {
                view3D = v3d;
            }
            else
            {
                // Tìm View 3D tên "{3D}" hoặc cái đầu tiên tìm thấy
                view3D = new FilteredElementCollector(doc)
                    .OfClass(typeof(View3D))
                    .Cast<View3D>()
                    .FirstOrDefault(v => !v.IsTemplate && !v.IsAssemblyView);
            }

            if (view3D == null)
            {
                TaskDialog.Show("Lỗi", "Không tìm thấy View 3D nào trong dự án để thực hiện dò tia.\nHãy tạo một View 3D trước.");
                return Result.Failed;
            }

            // 4. Định nghĩa hành động RUN
            Action<List<WallTypeItemViewModel>> onRunAction = (selectedGroups) =>
            {
                // Gom tất cả ID tường cần làm
                List<ElementId> wallIdsToProcess = new List<ElementId>();
                foreach (var group in selectedGroups)
                {
#if REVIT2024_OR_GREATER
                    wallIdsToProcess.AddRange(group.WallIds.Select(id => new ElementId(id)));
#else
                    wallIdsToProcess.AddRange(group.WallIds.Select(id => new ElementId((int)id)));
#endif
                }

                // List báo cáo
                List<WallAttachReport> reports = new List<WallAttachReport>();
                int successCount = 0;

                // MỞ TRANSACTION
                using (Transaction t = new Transaction(doc, "RBC: Attach Base Wall"))
                {
                    t.Start();

                    // Thanh tiến trình (dưới góc trái Revit)
                    // (Đơn giản hóa bằng loop, có thể nâng cấp ProgressBar sau)

                    foreach (ElementId wId in wallIdsToProcess)
                    {
                        Wall wall = doc.GetElement(wId) as Wall;
                        if (wall == null) continue;

                        var report = new WallAttachReport
                        {
                            WallId = wall.Id.ToString(),
                            WallType = wall.Name,
                            OldOffset = wall.get_Parameter(BuiltInParameter.WALL_BASE_OFFSET).AsDouble()
                        };

                        try
                        {
                            // A. Bắn tia tìm cao độ
                            double? hitElevation = rayTraceService.FindBestTargetElevation(doc, wall, view3D);

                            if (hitElevation.HasValue)
                            {
                                // B. Tính Offset
                                // Offset = Cao độ trúng - Cao độ Level chân tường
                                Level baseLevel = doc.GetElement(wall.LevelId) as Level;
                                double levelZ = baseLevel != null ? baseLevel.Elevation : 0;

                                double newOffset = hitElevation.Value - levelZ;

                                // C. Set Parameter
                                Parameter param = wall.get_Parameter(BuiltInParameter.WALL_BASE_OFFSET);
                                param.Set(newOffset);

                                report.NewOffset = newOffset;
                                report.Status = AttachStatus.Success;
                                successCount++;
                            }
                            else
                            {
                                // Không tìm thấy -> Reset về 0
                                Parameter param = wall.get_Parameter(BuiltInParameter.WALL_BASE_OFFSET);
                                param.Set(0);

                                report.NewOffset = 0;
                                report.Status = AttachStatus.NoTargetFound;
                                report.Note = "Không tìm thấy Sàn/Dầm bên dưới (trong khoảng tìm kiếm).";
                            }
                        }
                        catch (Exception ex)
                        {
                            report.Status = AttachStatus.Error;
                            report.Note = ex.Message;
                        }

                        reports.Add(report);
                    }

                    t.Commit();
                }

                // 5. Kết thúc & Báo cáo
                TaskDialog.Show("Hoàn tất", $"Đã xử lý {wallIdsToProcess.Count} tường.\nThành công: {successCount}");

                // Xuất CSV nếu có lỗi hoặc thay đổi
                if (reports.Any(r => r.Status != AttachStatus.Success))
                {
                    ReportService.ExportToCsv(reports, "BaseWall");
                }
            };

            // 5. Hiển thị UI
            var viewModel = new AttachWallViewModel(data, onRunAction);
            var view = new AttachWallView { DataContext = viewModel };
            view.ShowDialog();

            return Result.Succeeded;
        }
    }
}