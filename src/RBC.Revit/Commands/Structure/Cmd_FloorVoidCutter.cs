using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using RBC.Revit.Services;
using RBC.Core.Models;
using RBC.UI.Views;
using RBC.UI.ViewModels;

namespace RBC.Revit.Commands.Structure
{
    /// <summary>
    /// Lệnh cắt sàn clash với cột/dầm bằng Opening - Single Pick Mode
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class Cmd_FloorVoidCutter : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            Stopwatch totalStopwatch = Stopwatch.StartNew();

            try
            {
                var service = new FloorVoidCutterService(uidoc);

                // Chọn Sàn
                Floor floor = null;
                try
                {
                    Reference floorRef = uidoc.Selection.PickObject(
                        ObjectType.Element, 
                        new FloorSelectionFilter(),
                        "Chọn SÀN cần cắt");
                    floor = doc.GetElement(floorRef) as Floor;
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    return Result.Cancelled;
                }

                if (floor == null)
                {
                    TaskDialog.Show("Lỗi", "Không thể lấy đối tượng sàn.");
                    return Result.Failed;
                }

                // Chọn Obstacle
                Element obstacle = null;
                try
                {
                    Reference obstacleRef = uidoc.Selection.PickObject(
                        ObjectType.Element,
                        new ColumnBeamSelectionFilter(),
                        "Chọn CỘT hoặc DẦM giao cắt với sàn");
                    obstacle = doc.GetElement(obstacleRef);
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    return Result.Cancelled;
                }

                if (obstacle == null)
                {
                    TaskDialog.Show("Lỗi", "Không thể lấy đối tượng cột/dầm.");
                    return Result.Failed;
                }

                string obstacleType = GetObstacleType(obstacle);

                Stopwatch processStopwatch = Stopwatch.StartNew();
                FloorVoidCutterResult result = service.ProcessSingleClash(floor, obstacle);
                processStopwatch.Stop();
                totalStopwatch.Stop();

                if (!result.Success)
                {
                    TaskDialog.Show("Lỗi", result.Message);
                    return Result.Failed;
                }

                string timeInfo = $"⏱ Thời gian xử lý: {FormatTime(processStopwatch.ElapsedMilliseconds)}\n" +
                                  $"⏱ Tổng thời gian: {FormatTime(totalStopwatch.ElapsedMilliseconds)}";

                TaskDialog.Show("Hoàn thành", 
                    $"✅ Đã tạo Opening cắt sàn thành công!\n\n" +
                    $"Sàn: {floor.Name}\n" +
                    $"{obstacleType}: {obstacle.Name}\n" +
                    $"Opening ID: {string.Join(", ", result.VoidFamilyIds)}\n\n" +
                    timeInfo);

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                totalStopwatch.Stop();
                message = ex.Message;
                TaskDialog.Show("Lỗi", $"Đã xảy ra lỗi: {ex.Message}");
                return Result.Failed;
            }
        }

        /// <summary>
        /// Format thời gian: giây nếu < 60s, phút:giây nếu >= 60s
        /// </summary>
        public static string FormatTime(long milliseconds)
        {
            double seconds = milliseconds / 1000.0;
            
            if (seconds < 60)
                return $"{seconds:F2} giây";
            
            int minutes = (int)(seconds / 60);
            double remainingSeconds = seconds % 60;
            return $"{minutes} phút {remainingSeconds:F1} giây";
        }

        private string GetObstacleType(Element obstacle)
        {
            if (obstacle.Category == null) return "Unknown";
            
            var catId = obstacle.Category.Id.IntegerValue;
            if (catId == (int)BuiltInCategory.OST_StructuralColumns)
                return "Cột";
            if (catId == (int)BuiltInCategory.OST_StructuralFraming)
                return "Dầm";
            return "Unknown";
        }
    }

    /// <summary>
    /// Lệnh cắt sàn HÀNG LOẠT - Tự động phát hiện clash và hiển thị UI
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class Cmd_FloorVoidCutterBatch : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            Stopwatch totalStopwatch = Stopwatch.StartNew();

            try
            {
                var service = new FloorVoidCutterService(uidoc);

                // BƯỚC 1: Phát hiện tất cả clash trong view hiện tại
                List<FloorClashInfo> allClashes = service.DetectAllClashes();

                if (allClashes == null || allClashes.Count == 0)
                {
                    TaskDialog.Show("Thông báo", 
                        "Không tìm thấy clash nào giữa sàn và cột/dầm trong view hiện tại.\n\n" +
                        "Hãy đảm bảo:\n" +
                        "• View có chứa cả sàn và cột/dầm\n" +
                        "• Các đối tượng thực sự giao cắt nhau");
                    return Result.Cancelled;
                }

                // BƯỚC 2: Hiển thị dialog để user chọn clash cần xử lý
                FloorVoidCutterView view = null;
                FloorVoidCutterViewModel viewModel = null;

                view = new FloorVoidCutterView();
                viewModel = new FloorVoidCutterViewModel(allClashes, () => view.Close());
                view.DataContext = viewModel;
                view.ShowDialog();

                // Kiểm tra user có xác nhận không
                if (!viewModel.IsConfirmed)
                {
                    return Result.Cancelled;
                }

                // Lấy danh sách clash đã chọn
                var selectedClashes = viewModel.GetSelectedClashes();
                if (selectedClashes.Count == 0)
                {
                    TaskDialog.Show("Thông báo", "Không có clash nào được chọn.");
                    return Result.Cancelled;
                }

                // BƯỚC 3: Xử lý các clash đã chọn
                Stopwatch processStopwatch = Stopwatch.StartNew();

                int successCount = 0;
                int failCount = 0;
                var openingIds = new List<int>();

                // Dùng một transaction duy nhất cho tất cả - PERFORMANCE
                using (Transaction t = new Transaction(doc, "RBC: Cắt Sàn Hàng Loạt"))
                {
                    // Thêm FailureHandler để tự động bỏ qua các cảnh báo
                    FailureHandlingOptions failOpt = t.GetFailureHandlingOptions();
                    failOpt.SetFailuresPreprocessor(new FloorOpeningFailureHandler());
                    t.SetFailureHandlingOptions(failOpt);

                    t.Start();

                    foreach (var clash in selectedClashes)
                    {
                        try
                        {
                            // Lấy floor và obstacle từ ID
                            Floor floor = doc.GetElement(new ElementId(clash.FloorId)) as Floor;
                            Element obstacle = doc.GetElement(new ElementId(clash.ObstacleId));

                            if (floor == null || obstacle == null)
                            {
                                failCount++;
                                continue;
                            }

                            var result = service.ProcessSingleClashNoTransaction(floor, obstacle);
                            if (result.Success)
                            {
                                successCount++;
                                openingIds.AddRange(result.VoidFamilyIds);
                            }
                            else
                            {
                                failCount++;
                            }
                        }
                        catch
                        {
                            failCount++;
                        }
                    }

                    t.Commit();
                }

                processStopwatch.Stop();
                totalStopwatch.Stop();

                // BƯỚC 4: Hiển thị kết quả
                string timeInfo = $"⏱ Thời gian xử lý: {Cmd_FloorVoidCutter.FormatTime(processStopwatch.ElapsedMilliseconds)}\n" +
                                  $"⏱ Tổng thời gian: {Cmd_FloorVoidCutter.FormatTime(totalStopwatch.ElapsedMilliseconds)}\n" +
                                  $"⏱ Trung bình: {Cmd_FloorVoidCutter.FormatTime(processStopwatch.ElapsedMilliseconds / Math.Max(1, selectedClashes.Count))}/opening";

                string resultMessage = successCount > 0
                    ? $"✅ Thành công: {successCount} opening\n" +
                      (failCount > 0 ? $"❌ Thất bại: {failCount}\n" : "") +
                      $"\n{timeInfo}"
                    : $"❌ Không tạo được opening nào.\n{timeInfo}";

                TaskDialog.Show("Kết quả cắt sàn hàng loạt", resultMessage);

                return successCount > 0 ? Result.Succeeded : Result.Failed;
            }
            catch (Exception ex)
            {
                totalStopwatch.Stop();
                message = ex.Message;
                TaskDialog.Show("Lỗi", $"Đã xảy ra lỗi: {ex.Message}");
                return Result.Failed;
            }
        }
    }

    /// <summary>
    /// Lệnh cắt sàn CHO MỘT SÀN CHỌN - Chọn 1 sàn, cắt tất cả cột/dầm va chạm
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class Cmd_FloorVoidCutterForSelectedFloor : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            Stopwatch totalStopwatch = Stopwatch.StartNew();

            try
            {
                var service = new FloorVoidCutterService(uidoc);

                // BƯỚC 1: Cho user chọn 1 sàn
                Floor selectedFloor = null;
                try
                {
                    Reference floorRef = uidoc.Selection.PickObject(
                        ObjectType.Element,
                        new FloorSelectionFilter(),
                        "Chọn SÀN cần cắt hàng loạt");
                    selectedFloor = doc.GetElement(floorRef) as Floor;
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    return Result.Cancelled;
                }

                if (selectedFloor == null)
                {
                    TaskDialog.Show("Lỗi", "Không thể lấy đối tượng sàn.");
                    return Result.Failed;
                }

                // BƯỚC 2: Phát hiện tất cả clash cho sàn này
                List<FloorClashInfo> allClashes = service.DetectClashesForFloor(selectedFloor);

                if (allClashes == null || allClashes.Count == 0)
                {
                    TaskDialog.Show("Thông báo",
                        $"Không tìm thấy clash nào giữa sàn '{selectedFloor.Name}' và cột/dầm.\n\n" +
                        "Hãy đảm bảo có cột hoặc dầm giao cắt với sàn đã chọn.");
                    return Result.Cancelled;
                }

                // BƯỚC 3: Hiển thị dialog để user chọn clash cần xử lý
                FloorVoidCutterView view = new FloorVoidCutterView();
                view.Title = $"RBC Floor Void Cutter - Sàn: {selectedFloor.Name}";
                FloorVoidCutterViewModel viewModel = new FloorVoidCutterViewModel(allClashes, () => view.Close());
                view.DataContext = viewModel;
                view.ShowDialog();

                // Kiểm tra user có xác nhận không
                if (!viewModel.IsConfirmed)
                {
                    return Result.Cancelled;
                }

                // Lấy danh sách clash đã chọn
                var selectedClashes = viewModel.GetSelectedClashes();
                if (selectedClashes.Count == 0)
                {
                    TaskDialog.Show("Thông báo", "Không có clash nào được chọn.");
                    return Result.Cancelled;
                }

                // BƯỚC 4: Xử lý các clash đã chọn
                Stopwatch processStopwatch = Stopwatch.StartNew();

                int successCount = 0;
                int failCount = 0;
                var openingIds = new List<int>();

                // Transaction RIÊNG cho mỗi opening để FailureHandler có thể rollback riêng từng cái
                // SubTransaction không hỗ trợ FailureHandler nên không dùng được

                var debugMessages = new List<string>();

                foreach (var clash in selectedClashes)
                {
                    // Transaction riêng cho mỗi opening
                    using (Transaction t = new Transaction(doc, $"RBC: OpeningCut_{clash.ObstacleId}"))
                    {
                        // Thêm FailureHandler để tự động rollback khi có error
                        var failureHandler = new FloorOpeningFailureHandler();
                        FailureHandlingOptions failOpt = t.GetFailureHandlingOptions();
                        failOpt.SetFailuresPreprocessor(failureHandler);
                        failOpt.SetClearAfterRollback(true);
                        t.SetFailureHandlingOptions(failOpt);

                        t.Start();

                        try
                        {
                            // Lấy obstacle từ ID
                            Element obstacle = doc.GetElement(new ElementId(clash.ObstacleId));

                            if (obstacle == null)
                            {
                                t.RollBack();
                                failCount++;
                                debugMessages.Add($"❌ {clash.ObstacleName}: Không tìm thấy element");
                                continue;
                            }

                            var result = service.ProcessSingleClashNoTransaction(selectedFloor, obstacle);
                            
                            if (result.Success)
                            {
                                // Thử commit - FailureHandler sẽ rollback nếu có error
                                var commitStatus = t.Commit();
                                
                                if (commitStatus == TransactionStatus.Committed)
                                {
                                    successCount++;
                                    openingIds.AddRange(result.VoidFamilyIds);
                                }
                                else
                                {
                                    // Transaction bị rollback bởi FailureHandler
                                    failCount++;
                                    debugMessages.Add($"❌ {clash.ObstacleName}: Transaction rollback - {failureHandler.ErrorMessage}");
                                }
                            }
                            else
                            {
                                t.RollBack();
                                failCount++;
                                debugMessages.Add($"❌ {clash.ObstacleName}: {result.Message}");
                            }
                        }
                        catch (Exception ex)
                        {
                            if (t.HasStarted() && t.GetStatus() == TransactionStatus.Started)
                                t.RollBack();
                            failCount++;
                            debugMessages.Add($"❌ {clash.ObstacleName}: Exception - {ex.Message}");
                        }
                    }
                }

                // Hiển thị debug nếu có lỗi
                if (debugMessages.Count > 0 && failCount > 0)
                {
                    string debugInfo = string.Join("\n", debugMessages.Take(15));
                    if (debugMessages.Count > 15)
                        debugInfo += $"\n... và {debugMessages.Count - 15} lỗi khác";
                    
                    TaskDialog.Show("Debug - Chi tiết lỗi", debugInfo);
                }

                processStopwatch.Stop();
                totalStopwatch.Stop();

                // BƯỚC 5: Hiển thị kết quả
                string timeInfo = $"⏱ Thời gian xử lý: {Cmd_FloorVoidCutter.FormatTime(processStopwatch.ElapsedMilliseconds)}\n" +
                                  $"⏱ Tổng thời gian: {Cmd_FloorVoidCutter.FormatTime(totalStopwatch.ElapsedMilliseconds)}\n" +
                                  $"⏱ Trung bình: {Cmd_FloorVoidCutter.FormatTime(processStopwatch.ElapsedMilliseconds / Math.Max(1, selectedClashes.Count))}/opening";

                string resultMessage = successCount > 0
                    ? $"✅ Thành công: {successCount} opening cho sàn '{selectedFloor.Name}'\n" +
                      (failCount > 0 ? $"❌ Thất bại: {failCount}\n" : "") +
                      $"\n{timeInfo}"
                    : $"❌ Không tạo được opening nào.\n{timeInfo}";

                TaskDialog.Show("Kết quả cắt sàn", resultMessage);

                return successCount > 0 ? Result.Succeeded : Result.Failed;
            }
            catch (Exception ex)
            {
                totalStopwatch.Stop();
                message = ex.Message;
                TaskDialog.Show("Lỗi", $"Đã xảy ra lỗi: {ex.Message}");
                return Result.Failed;
            }
        }
    }

    public class FloorSelectionFilter : ISelectionFilter
    {
        public bool AllowElement(Element elem) => elem is Floor;
        public bool AllowReference(Reference reference, XYZ position) => false;
    }

    public class ColumnBeamSelectionFilter : ISelectionFilter
    {
        public bool AllowElement(Element elem)
        {
            if (elem.Category == null) return false;
            var catId = elem.Category.Id.IntegerValue;
            return catId == (int)BuiltInCategory.OST_StructuralColumns 
                || catId == (int)BuiltInCategory.OST_StructuralFraming;
        }
        public bool AllowReference(Reference reference, XYZ position) => false;
    }
}
