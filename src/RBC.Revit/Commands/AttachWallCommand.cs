using System;
using System.Collections.Generic;
using System.IO;            // Thêm namespace IO
using System.Linq;
using System.Reflection;    // Thêm namespace Reflection
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RBC.Core.Models;
using RBC.Core.ViewModels;
using RBC.Revit.Services;
using RBC.UI.ViewModels;
using RBC.UI;               // Namespace chứa AttachWallView

namespace RBC.Revit.Commands
{
    [Transaction(TransactionMode.Manual)]
    public class AttachWallCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            // --- [FIX LOADER] ÉP BUỘC NẠP ĐÚNG DLL RBC.UI ---
            // Đoạn này khắc phục triệt để lỗi TypeLoadException
            try
            {
                // Lấy đường dẫn thư mục chứa file RBC.Revit.dll hiện tại
                string assemblyFolder = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                // Trỏ đích danh vào file RBC.UI.dll nằm cùng thư mục
                string uiPath = Path.Combine(assemblyFolder, "RBC.UI.dll");

                if (File.Exists(uiPath))
                {
                    // Nạp thủ công file DLL này vào bộ nhớ
                    Assembly.LoadFrom(uiPath);
                }
            }
            catch
            {
                // Nếu đã nạp rồi hoặc lỗi quyền truy cập thì bỏ qua, để Revit tự xử lý
            }
            // ----------------------------------------------------

            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            // 1. Khởi tạo Services
            var selectionService = new SelectionService();
            var scoutService = new RayTraceScout();
            var analyzerService = new GeometryAnalyzer();

            // 2. Lấy dữ liệu đầu vào
            List<WallTypeItemViewModel> data;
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

            // 3. Action Run (Logic chính - Hybrid V2)
            Action<List<WallTypeItemViewModel>> onRunAction = (selectedGroups) =>
            {
                // Gom ID tường
                List<ElementId> wallIdsToProcess = new List<ElementId>();
                foreach (var group in selectedGroups)
                {
#if REVIT2024_OR_GREATER
                    wallIdsToProcess.AddRange(group.WallIds.Select(id => new ElementId(id)));
#else
#pragma warning disable CS0618
                    wallIdsToProcess.AddRange(group.WallIds.Select(id => new ElementId((long)id)));
#pragma warning restore CS0618
#endif
                }

                List<WallAttachReport> reports = new List<WallAttachReport>();
                Dictionary<ElementId, double> calculatedOffsets = new Dictionary<ElementId, double>();

                // --- PHASE 1: TÍNH TOÁN (READ-ONLY / ROLLBACK) ---
                using (TransactionGroup tg = new TransactionGroup(doc, "RBC: Calculation Phase"))
                {
                    tg.Start();

                    // A. Tạo View Bóng Ma
                    View3D tempView = null;
                    using (Transaction tView = new Transaction(doc, "Create Temp View"))
                    {
                        tView.Start();
                        tempView = CreateTransientView(doc, doc.ActiveView);
                        tView.Commit();
                    }

                    if (tempView == null)
                    {
                        TaskDialog.Show("Lỗi", "Không tạo được View phân tích.");
                        tg.RollBack();
                        return;
                    }

                    // B. Chạy vòng lặp tính toán
                    foreach (ElementId wId in wallIdsToProcess)
                    {
                        Wall wall = doc.GetElement(wId) as Wall;
                        if (wall == null) continue;

                        double currentOffset = wall.get_Parameter(BuiltInParameter.WALL_BASE_OFFSET).AsDouble();

                        var report = new WallAttachReport
                        {
                            WallId = wall.Id.ToString(),
                            WallType = wall.Name,
                            OldOffset = currentOffset
                        };

                        // Guard 1: Group & Level
                        if (wall.GroupId != ElementId.InvalidElementId)
                        {
                            report.Status = AttachStatus.Error;
                            report.Note = "Tường trong Group. Vui lòng Ungroup.";
                            reports.Add(report);
                            continue;
                        }

                        // Lấy đáy tường thực tế (Fix lỗi 22800)
                        BoundingBoxXYZ box = wall.get_BoundingBox(null);
                        if (box == null)
                        {
                            report.Status = AttachStatus.Error;
                            report.Note = "Lỗi Geometry (BoundingBox null).";
                            reports.Add(report);
                            continue;
                        }
                        double currentBottomZ = box.Min.Z;

                        try
                        {
                            // BƯỚC 1: TRINH SÁT (SCOUT)
                            ScoutResult scout = scoutService.Scout(doc, wall, tempView);
                            double finalTargetZ = -99999;
                            bool success = false;

                            if (scout.Decision == ScoutDecision.FastPath)
                            {
                                // Fast Path: Lấy luôn cao độ trung bình
                                finalTargetZ = scout.AverageElevation;
                                success = true;
                                report.Note = "Fast Path (Sàn phẳng)";
                            }
                            else if (scout.Decision == ScoutDecision.SlowPath)
                            {
                                // Slow Path: Chạy Boolean
                                double? booleanZ = analyzerService.AnalyzeContactArea(doc, wall, scout.Candidates, scout.MaxDistance);

                                if (booleanZ.HasValue)
                                {
                                    finalTargetZ = booleanZ.Value;
                                    success = true;
                                    report.Note = "Slow Path (Diện tích)";
                                }
                                else
                                {
                                    report.Note = "Slow Path thất bại.";
                                }
                            }
                            else
                            {
                                report.Note = scout.Message;
                            }

                            if (success)
                            {
                                // --- CÔNG THỨC MỚI: TÍNH DELTA ---
                                double delta = finalTargetZ - currentBottomZ;
                                double newOffset = currentOffset + delta;

                                calculatedOffsets.Add(wId, newOffset);
                                report.NewOffset = newOffset;
                                report.Status = AttachStatus.Success;
                            }
                            else
                            {
                                calculatedOffsets.Add(wId, currentOffset);
                                report.NewOffset = currentOffset;
                                report.Status = AttachStatus.NoTargetFound;
                            }
                        }
                        catch (Exception ex)
                        {
                            report.Status = AttachStatus.Error;
                            report.Note = "Lỗi tính toán: " + ex.Message;
                        }

                        reports.Add(report);
                    }

                    // C. HỦY VIEW (ROLLBACK)
                    tg.RollBack();
                }

                // --- PHASE 2: THI HÀNH (EXECUTION) ---
                int successCount = 0;
                using (Transaction t = new Transaction(doc, "RBC: Attach Base Wall"))
                {
                    t.Start();

                    foreach (var kvp in calculatedOffsets)
                    {
                        ElementId wId = kvp.Key;
                        double offset = kvp.Value;

                        Wall wall = doc.GetElement(wId) as Wall;
                        if (wall == null) continue;

                        // Guard 2: Safety Offset Limit (> 2m)
                        if (Math.Abs(offset) > (2000.0 / 304.8))
                        {
                            var r = reports.FirstOrDefault(x => x.WallId == wall.Id.ToString());
                            if (r != null)
                            {
                                r.Status = AttachStatus.ComplexConflict;
                                r.Note += " -> CẢNH BÁO: Offset > 2m. Đã hủy.";
                            }
                            continue;
                        }

                        // Apply
                        // Chỉ set nếu thay đổi > 1mm
                        double current = wall.get_Parameter(BuiltInParameter.WALL_BASE_OFFSET).AsDouble();
                        if (Math.Abs(current - offset) > 0.003)
                        {
                            wall.get_Parameter(BuiltInParameter.WALL_BASE_OFFSET).Set(offset);
                            successCount++;
                        }
                    }

                    t.Commit();
                }

                TaskDialog.Show("Kết quả", $"Đã xử lý {wallIdsToProcess.Count} tường.\nThành công: {successCount}");

                if (reports.Any(r => r.Status != AttachStatus.Success || r.Note.Contains("CẢNH BÁO")))
                {
                    ReportService.ExportToCsv(reports, "BaseWall_Hybrid");
                }
            };

            var viewModel = new AttachWallViewModel(data, onRunAction);
            var view = new AttachWallView { DataContext = viewModel };
            view.ShowDialog();

            return Result.Succeeded;
        }

        // Tạo View Bóng Ma
        private View3D CreateTransientView(Document doc, View activeView)
        {
            var viewFamilyType = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewFamilyType))
                .Cast<ViewFamilyType>()
                .FirstOrDefault(x => x.ViewFamily == ViewFamily.ThreeDimensional);

            View3D view = View3D.CreateIsometric(doc, viewFamilyType.Id);
            view.Name = "RBC_Temp_" + Guid.NewGuid().ToString();

            view.DetailLevel = ViewDetailLevel.Fine;
            view.Discipline = ViewDiscipline.Coordination;

            // Đồng bộ Phase
            try
            {
                Parameter paramPhase = view.get_Parameter(BuiltInParameter.VIEW_PHASE);
                Parameter activePhase = activeView.get_Parameter(BuiltInParameter.VIEW_PHASE);
                if (paramPhase != null && activePhase != null)
                {
                    paramPhase.Set(activePhase.AsElementId());
                }
            }
            catch { }

            return view;
        }
    }
}