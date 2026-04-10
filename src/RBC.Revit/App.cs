using System;
using System.Reflection;
using Autodesk.Revit.UI;
using RBC.Core;
using RBC.Revit.Handlers;
using RBC.Revit.Services;

namespace RBC.Revit
{
    public class App : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication a)
        {
            string tabName = "RBC TOOLKIT";
            string assemblyPath = Assembly.GetExecutingAssembly().Location;
            try { a.CreateRibbonTab(tabName); } catch { }

            // Khởi tạo Logger — ghi runtime log cho AI đọc
            RbcLogger.StartSession();

            // Khởi tạo ExternalEvent cho Reset Placement (cần khởi tạo sớm)
            ResetPlacementEventManager.Initialize();

            // Tab Coloring — KHÔNG tự bật, user bật thủ công qua nút Tab Color trên Ribbon
            try { TabColoringService.Initialize(a); }
            catch (System.Exception ex) { System.Diagnostics.Debug.WriteLine($"[TabColoring] Init failed: {ex.Message}"); }

            RibbonPanel panelWall = null;
            try { panelWall = a.CreateRibbonPanel(tabName, "Architecture"); }
            catch { foreach (RibbonPanel p in a.GetRibbonPanels(tabName)) if (p.Name == "Architecture") panelWall = p; }

            if (panelWall != null)
            {
                PushButtonData btnData = new PushButtonData("cmdAttachBaseWall", "Attach\nBase Wall", assemblyPath, "RBC.Revit.Commands.AttachWallCommand");
                btnData.ToolTip = "Attach chân tường xuống dầm/sàn Link (Hybrid V2).";
                panelWall.AddItem(btnData);

                PushButtonData autoFinishBtn = new PushButtonData("cmdAutoFinish", "Auto-\nFinish", assemblyPath, "RBC.Revit.Commands.Cmd_AutoFinish");
                autoFinishBtn.ToolTip = "Tạo lớp hoàn thiện (trần, tường, sàn) từ Pick Face - hỗ trợ Host và Link";
                panelWall.AddItem(autoFinishBtn);

                // Nút tạo sàn từ CAD
                PushButtonData floorFromCadBtn = new PushButtonData("cmdFloorFromCad", "Floor from\nCAD", assemblyPath, "RBC.Revit.Commands.Cmd_FloorFromCad");
                floorFromCadBtn.ToolTip = "Tự động tạo 1 sàn duy nhất từ các đường nét CAD explode có chứa vòng khép kín";
                panelWall.AddItem(floorFromCadBtn);
            }

            // Panel Structure - Chống thấm
            RibbonPanel panelStructure = null;
            try { panelStructure = a.CreateRibbonPanel(tabName, "Structure"); }
            catch { foreach (RibbonPanel p in a.GetRibbonPanels(tabName)) if (p.Name == "Structure") panelStructure = p; }

            if (panelStructure != null)
            {
                PushButtonData wpBtn = new PushButtonData("cmdWaterproofing", "Tạo Chống\nThấm", assemblyPath, "RBC.Revit.Commands.Cmd_CreateWaterproofing");
                wpBtn.ToolTip = "Tạo lớp chống thấm từ bề mặt được chọn với thống kê diện tích (m²)";
                panelStructure.AddItem(wpBtn);

                PushButtonData batchBtn = new PushButtonData("cmdBatchWaterproofing", "Chống Thấm\nHàng Loạt", assemblyPath, "RBC.Revit.Commands.Cmd_BatchWaterproofing");
                batchBtn.ToolTip = "Tạo chống thấm mặt bên cho nhiều đối tượng (móng, cột, dầm...)";
                panelStructure.AddItem(batchBtn);

                PushButtonData pickFaceBtn = new PushButtonData("cmdPickFaceWaterproofing", "Pick Face\nChống Thấm", assemblyPath, "RBC.Revit.Commands.Cmd_PickFaceWaterproofing");
                pickFaceBtn.ToolTip = "Pick mặt đứng liên tục để tạo chống thấm với tùy chọn WallType và chiều cao";
                panelStructure.AddItem(pickFaceBtn);

                // Thêm separator
                panelStructure.AddSeparator();

                // Nút cắt sàn đơn - chọn từng cặp
                PushButtonData floorCutSingleBtn = new PushButtonData("cmdFloorVoidCutter", "Cắt Sàn\nBắt Cặp", assemblyPath, "RBC.Revit.Commands.Structure.Cmd_FloorVoidCutter");
                floorCutSingleBtn.ToolTip = "Chọn 1 sàn + 1 cột/dầm để tạo Opening cắt sàn";
                panelStructure.AddItem(floorCutSingleBtn);

                // Nút cắt sàn hàng loạt - auto detect
                PushButtonData floorCutBatchBtn = new PushButtonData("cmdFloorVoidCutterBatch", "Cắt Sàn\nHàng Loạt", assemblyPath, "RBC.Revit.Commands.Structure.Cmd_FloorVoidCutterBatch");
                floorCutBatchBtn.ToolTip = "Tự động phát hiện các clash sàn-cột/dầm và hiển thị danh sách để chọn xử lý";
                panelStructure.AddItem(floorCutBatchBtn);

                // Nút cắt sàn cho 1 sàn chọn
                PushButtonData floorCutSelectedBtn = new PushButtonData("cmdFloorVoidCutterForSelectedFloor", "Cắt 1 Sàn\nChọn Sàn", assemblyPath, "RBC.Revit.Commands.Structure.Cmd_FloorVoidCutterForSelectedFloor");
                floorCutSelectedBtn.ToolTip = "Chọn 1 sàn và cắt tất cả cột/dầm va chạm với sàn đã chọn";
                panelStructure.AddItem(floorCutSelectedBtn);

                // Thêm separator
                panelStructure.AddSeparator();

                // Nút tạo Shaft Opening từ CAD
                PushButtonData shaftCadBtn = new PushButtonData("cmdShaftFromCad", "Shaft từ\nCAD", assemblyPath, "RBC.Revit.Commands.Structure.Cmd_ShaftFromCad");
                shaftCadBtn.ToolTip = "Tự động tạo Shaft Opening từ file CAD link (đường bao + dấu X)";
                panelStructure.AddItem(shaftCadBtn);

                // Nút đánh dấu vị trí X từ CAD
                PushButtonData markXBtn = new PushButtonData("cmdMarkXPositions", "Đồ Layer\nCAD", assemblyPath, "RBC.Revit.Commands.Structure.Cmd_MarkXPositions");
                markXBtn.ToolTip = "Đồ lại tất cả nét từ layer CAD link bằng Detail Lines - kích thước chính xác";
                panelStructure.AddItem(markXBtn);

                // Thêm separator
                panelStructure.AddSeparator();

                // Nút Beam Auditor - So khớp dầm Revit vs CAD
                PushButtonData beamAuditBtn = new PushButtonData("cmdBeamAuditor", "Beam\nAuditor", assemblyPath, "RBC.Revit.Commands.Structure.Cmd_BeamAuditor");
                beamAuditBtn.ToolTip = "So khớp kích thước và vị trí dầm Revit với bản vẽ CAD (exploded lines & text)";
                panelStructure.AddItem(beamAuditBtn);

                // Thêm separator
                panelStructure.AddSeparator();

                // Nút tự động vẽ tường kết cấu từ CAD
                PushButtonData autoWallBtn = new PushButtonData("cmdAutoWallFromCad", "Auto Wall\nfrom CAD", assemblyPath, "RBC.Revit.Commands.Structure.Cmd_AutoWallFromCad");
                autoWallBtn.ToolTip = "Tự động nhận diện hatch tường từ CAD link và vẽ tường kết cấu theo Wall Type đã chọn";
                panelStructure.AddItem(autoWallBtn);

                // Nút đọc Text từ CAD Link (không cần Explode)
                PushButtonData readCadTextBtn = new PushButtonData("cmdReadCadText", "Read CAD\nText", assemblyPath, "RBC.Revit.Commands.Structure.Cmd_ReadCadText");
                readCadTextBtn.ToolTip = "Đọc tất cả text từ CAD link (DWG) trực tiếp bằng ACadSharp — không cần Explode";
                panelStructure.AddItem(readCadTextBtn);
            }

            // Panel Management - Quản lý liên kết
            RibbonPanel panelManagement = null;
            try { panelManagement = a.CreateRibbonPanel(tabName, "Management"); }
            catch { foreach (RibbonPanel p in a.GetRibbonPanels(tabName)) if (p.Name == "Management") panelManagement = p; }

            if (panelManagement != null)
            {
                PushButtonData reloadBtn = new PushButtonData("cmdBatchReload", "Batch\nReload", assemblyPath, "RBC.Revit.Commands.Cmd_BatchReload");
                reloadBtn.ToolTip = "Reload tất cả các liên kết Revit và CAD trong dự án một cách an toàn";
                panelManagement.AddItem(reloadBtn);

                PushButtonData toggleLinksBtn = new PushButtonData("cmdToggleRevitLinks", "Toggle\nLinks", assemblyPath, "RBC.Revit.Commands.Management.Cmd_ToggleRevitLinks");
                toggleLinksBtn.ToolTip = "Ẩn/Hiện tất cả Revit Links trong view hiện tại (nhấn lần 1: ẩn, lần 2: hiện)";
                panelManagement.AddItem(toggleLinksBtn);

                PushButtonData toggleCadBtn = new PushButtonData("cmdToggleCadLinks", "Isolate\nCAD", assemblyPath, "RBC.Revit.Commands.Management.Cmd_ToggleCadLinks");
                toggleCadBtn.ToolTip = "Toggle Isolate/Reset tất cả CAD Links trong view (nhấn lần 1: isolate, lần 2: reset) — Gán phím tắt IC để thao tác nhanh";
                panelManagement.AddItem(toggleCadBtn);

                PushButtonData isolateEditedBtn = new PushButtonData("cmdIsolateEditedWalls", "Isolate\nEdited Walls", assemblyPath, "RBC.Revit.Commands.Management.Cmd_IsolateEditedWalls");
                isolateEditedBtn.ToolTip = "Cô lập các tường đã bị Edit Profile trong View hiện tại (3D, Plan, Section)";
                panelManagement.AddItem(isolateEditedBtn);

                PushButtonData advSelBtn = new PushButtonData("cmdAdvancedSelection", "Advanced\nSelection", assemblyPath, "RBC.Revit.Commands.Management.Cmd_AdvancedSelection");
                advSelBtn.ToolTip = "Lọc đối tượng nâng cao theo Category và Type (Quick Select UI)";
                panelManagement.AddItem(advSelBtn);

                PushButtonData linkToHostBtn = new PushButtonData("cmdLinkToHost", "Link to\nHost", assemblyPath, "RBC.Revit.Commands.Management.Cmd_LinkToHost");
                linkToHostBtn.ToolTip = "Chuyển đối tượng từ Revit Link thành Generic Model trong file Host (bảo toàn vị trí, hình dạng)";
                panelManagement.AddItem(linkToHostBtn);

                // Thêm separator
                panelManagement.AddSeparator();

                // Nút Reset Placement - Hủy trạng thái đặt Family bị treo
                PushButtonData resetBtn = new PushButtonData("cmdResetPlacement", "Reset\nPlacement", assemblyPath, "RBC.Revit.Commands.Management.Cmd_ResetPlacement");
                resetBtn.ToolTip = "Hủy trạng thái đặt Family/Door bị treo, reset Revit về trạng thái bình thường (ESC)";
                panelManagement.AddItem(resetBtn);

                // Nút Toggle Tab Color - Bật/Tắt tô màu tab theo project
                PushButtonData tabColorBtn = new PushButtonData("cmdToggleTabColor", "Tab\nColor", assemblyPath, "RBC.Revit.Commands.Management.Cmd_ToggleTabColor");
                tabColorBtn.ToolTip = "Bật/Tắt tô màu tab document theo dự án (luôn bật mặc định)";
                panelManagement.AddItem(tabColorBtn);

                // Nút tô màu sàn theo cao độ
                PushButtonData floorElevBtn = new PushButtonData("cmdColorizeFloorsByElevation", "Floor\nElevation", assemblyPath, "RBC.Revit.Commands.Cmd_ColorizeFloorsByElevation");
                floorElevBtn.ToolTip = "Tô màu sàn theo cao độ (Heatmap: Xanh=Thấp → Đỏ=Cao) — hỗ trợ Host + Link";
                panelManagement.AddItem(floorElevBtn);
            }

            return Result.Succeeded;
        }
        public Result OnShutdown(UIControlledApplication a)
        {
            TabColoringService.Shutdown(a);
            return Result.Succeeded;
        }
    }
}