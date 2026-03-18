// RBC_AutoFinish - Version: V1.0
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.IFC;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using RBC.Revit.Services;
using RBC.Revit.Utils;
using RBC.UI.Views;
using RBC.UI.ViewModels;

namespace RBC.Revit.Commands
{
    /// <summary>
    /// Lệnh Auto-Finish: Tự động tạo cấu kiện hoàn thiện từ Pick Face
    /// Hỗ trợ 3 mode: Ceiling (2 sub-modes), Wall, Floor
    /// Hỗ trợ pick từ cả Host và Link files
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class Cmd_AutoFinish : IExternalCommand
    {
        // STATIC PERSISTENCE FIELDS (Remember selection across sessions)
        private static AutoFinishViewModel.FinishMode _lastMode = AutoFinishViewModel.FinishMode.Ceiling;
        private static AutoFinishViewModel.CeilingMode _lastCeilingMode = AutoFinishViewModel.CeilingMode.AlignToFace;
        private static string _lastCeilingTypeId;
        private static string _lastWallTypeId;
        private static string _lastFloorTypeId;
        private static string _lastLevelId;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            try
            {
                // 1. Prepare Data Lists (Cache once to improve performance in loop)
                var allCeilingTypes = new FilteredElementCollector(doc).OfClass(typeof(CeilingType)).Cast<CeilingType>()
                    .OrderByDescending(ct => ct.Name.StartsWith("01.")).ThenBy(ct => ct.Name).ToList();
                var allWallTypes = new FilteredElementCollector(doc).OfClass(typeof(WallType)).Cast<WallType>()
                    .Where(wt => wt.Kind == WallKind.Basic).OrderByDescending(wt => wt.Name.StartsWith("01.")).ThenBy(wt => wt.Name).ToList();
                var allFloorTypes = new FilteredElementCollector(doc).OfClass(typeof(FloorType)).Cast<FloorType>()
                    .OrderByDescending(ft => ft.Name.StartsWith("01.")).ThenBy(ft => ft.Name).ToList();
                var allLevels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).ToList();

                // 2. Init Persistence State (from Static Fields)
                // If static fields are null (first run), initialize with defaults
                if (_lastCeilingTypeId == null) _lastCeilingTypeId = allCeilingTypes.FirstOrDefault()?.Id.ToString();
                if (_lastWallTypeId == null) _lastWallTypeId = allWallTypes.FirstOrDefault()?.Id.ToString();
                if (_lastFloorTypeId == null) _lastFloorTypeId = allFloorTypes.FirstOrDefault()?.Id.ToString();
                if (_lastLevelId == null) _lastLevelId = allLevels.FirstOrDefault()?.Id.ToString(); 
                
                // Get View Direction for Foreground Picking
                XYZ viewDirection = uidoc.ActiveView.ViewDirection; 
                
                // LOOP: Dialog -> Pick -> Dialog
                while (true)
                {
                    // Create new Dialog & VM every loop (Revit Dialogs are singular use)
                    var dialog = new AutoFinishView();
                    var vm = new AutoFinishViewModel(() => dialog.Close());

                    // Populate VM from Cache
                    foreach (var x in allCeilingTypes) vm.AddCeilingType(x.Id.ToString(), x.Name);
                    foreach (var x in allWallTypes) vm.AddWallType(x.Id.ToString(), x.Name);
                    foreach (var x in allFloorTypes) vm.AddFloorType(x.Id.ToString(), x.Name);
                    foreach (var x in allLevels) {
                        double elevMm = UnitUtils.ConvertFromInternalUnits(x.Elevation, UnitTypeId.Millimeters);
                        vm.AddLevel(x.Id.ToString(), $"{x.Name} ({elevMm:F0}mm)", x.Elevation);
                    }

                    // Restore Selection (Mode + Types)
                    vm.SelectedMode = _lastMode;
                    vm.SelectedCeilingMode = _lastCeilingMode;
                    if (_lastCeilingTypeId != null) vm.SelectedCeilingType = vm.CeilingTypes.FirstOrDefault(x => x.Id == _lastCeilingTypeId);
                    if (_lastWallTypeId != null) vm.SelectedWallType = vm.WallTypes.FirstOrDefault(x => x.Id == _lastWallTypeId);
                    if (_lastFloorTypeId != null) vm.SelectedFloorType = vm.FloorTypes.FirstOrDefault(x => x.Id == _lastFloorTypeId);
                    if (_lastLevelId != null) vm.SelectedLevel = vm.Levels.FirstOrDefault(x => x.Id == _lastLevelId);

                    dialog.DataContext = vm;
                    dialog.ShowDialog();

                    if (!vm.IsConfirmed) return Result.Succeeded;

                    // Update Persistence (Mode + Types)
                    _lastMode = vm.SelectedMode;
                    _lastCeilingMode = vm.SelectedCeilingMode;
                    if (vm.SelectedCeilingType != null) _lastCeilingTypeId = vm.SelectedCeilingType.Id;
                    if (vm.SelectedWallType != null) _lastWallTypeId = vm.SelectedWallType.Id;
                    if (vm.SelectedFloorType != null) _lastFloorTypeId = vm.SelectedFloorType.Id;
                    if (vm.SelectedLevel != null) _lastLevelId = vm.SelectedLevel.Id;

                    // Extract Settings
                    var settings = ExtractSettings(vm);
                    var finishCreator = new FinishCreatorService(doc); // Re-init service

                    try
                    {
                        while (true)
                        {
                            Reference pickedRef;
                            string prompt = GetPickPrompt(vm.SelectedMode);
                            
                            // UNIFIED SELECTION: Luôn dùng PointOnElement + Unified Filter
                            // Cho phép pick cả Link và Host mà không cần chuyển mode
                            pickedRef = uidoc.Selection.PickObject(ObjectType.PointOnElement,
                                new UnifiedFaceSelectionFilter(), prompt);
                            
                            if (pickedRef == null) break; 
                            
                            var result = ProcessPickedFace(doc, uidoc, pickedRef, settings, vm, viewDirection);
                            
                            if (result.Success)
                            {
                                doc.Application.WriteJournalComment($"Created {result.CreatedElementId} Area: {result.AreaSquareMeters}", true);
                            }
                            else
                            {
                                TaskDialog.Show("Warning", result.Message);
                            }
                        }
                    }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                    {
                        // User ESC -> Re-show Dialog
                        continue;
                    }
                }
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show("Lỗi", $"Đã xảy ra lỗi: {ex.Message}\n\n{ex.StackTrace}");
                return Result.Failed;
            }
        }

        /// <summary>
        /// Xử lý face đã pick và tạo element (Unified for Host & Link)
        /// </summary>
        /// <summary>
        /// Xử lý face đã pick và tạo element (Unified for Host & Link)
        /// </summary>
        private FinishResult ProcessPickedFace(Document doc, UIDocument uidoc, Reference faceRef, 
            FinishSettings settings, AutoFinishViewModel viewModel, XYZ viewDirection)
        {
            Element element = doc.GetElement(faceRef);
            RevitLinkInstance linkInstance = null;
            Document sourceDoc = doc;
            Element sourceElement = element;
            Face face = null;
            Transform linkTransform = Transform.Identity;

            // 1. Determine Source Element & Document
            if (element is RevitLinkInstance link)
            {
                // CASE A: LINK ELEMENT
                linkInstance = link;
                sourceDoc = link.GetLinkDocument();
                linkTransform = link.GetTotalTransform();
                
                if (sourceDoc == null) return new FinishResult { Message = "Không thể truy cập Link document." };
                
                ElementId linkedId = faceRef.LinkedElementId;
                sourceElement = sourceDoc.GetElement(linkedId);
            }
            else
            {
                 // CASE B: HOST ELEMENT
                 // sourceElement is already set to element
                 // sourceDoc is doc
                 // linkTransform is Identity
            }

            if (sourceElement == null) return new FinishResult { Message = "Không tìm thấy element đích." };

            // 2. Resolve Face using Pick Point (Unified Logic)
            // Với PointOnElement, ta luôn có GlobalPoint. Ta dùng nó để tìm Face gần nhất.
            XYZ globalPoint = faceRef.GlobalPoint;
            
            if (globalPoint != null)
            {
                // Convert Global Point -> Local Point
                // (Với Host, Local = Global vì Transform là Identity)
                XYZ localPoint = linkTransform.Inverse.OfPoint(globalPoint);
                
                // Transform View Direction to Local (Inverse transform rotation only)
                // ViewDirection is a vector, so only rotation applies (not translation)
                XYZ localViewDirection = viewDirection;
                if (linkInstance != null)
                {
                    // Use Inverse transform for vector to map from Global to Local
                    localViewDirection = linkTransform.Inverse.OfVector(viewDirection);
                }

                // Tìm kiếm Face hình học gần nhất theo Mode (Ceiling/Wall/Floor prioritization)
                face = FindNearestFace(sourceElement, localPoint, viewModel.SelectedMode, localViewDirection);
            }
            else
            {
                // Should not happen with PointOnElement, but fallback just in case
                return new FinishResult { Message = "Không xác định được điểm pick (GlobalPoint null)." };
            }

            if (face == null)
            {
                return new FinishResult { Message = "Không tìm thấy bề mặt phù hợp tại điểm pick. Hãy thử lại." };
            }

            // 3. Prepare Pick Point for processing
            XYZ pickPoint = globalPoint; // Use global point for processing logic
            
            double faceElevation = pickPoint.Z;
            
            // LOG DEBUG
            System.Diagnostics.Debug.WriteLine($"[RBC-DEBUG] Reference: {faceRef.ConvertToStableRepresentation(doc)}");
            System.Diagnostics.Debug.WriteLine($"[RBC-DEBUG] Pick Point: {pickPoint}");
            System.Diagnostics.Debug.WriteLine($"[RBC-DEBUG] Face Elevation: {faceElevation}");
            if (linkInstance != null)
            {
                System.Diagnostics.Debug.WriteLine($"[RBC-DEBUG] Link Transform Origin: {linkTransform.Origin}");
            }

            // Xử lý theo mode
            using (Transaction t = new Transaction(doc, "RBC: Auto-Finish"))
            {
                t.Start();

                try
                {
                    FinishResult result = new FinishResult();
                    var finishCreator = new FinishCreatorService(doc);
                    var boundaryScout = new BoundaryScoutService(doc, linkInstance);

                    switch (viewModel.SelectedMode)
                    {
                        case AutoFinishViewModel.FinishMode.Ceiling:
                            result = CreateCeiling(doc, face, pickPoint, faceElevation, linkInstance, 
                                boundaryScout, finishCreator, settings, viewModel);
                            break;

                        case AutoFinishViewModel.FinishMode.Wall:
                            result = CreateWall(doc, face, pickPoint, linkInstance, finishCreator, settings);
                            break;

                        case AutoFinishViewModel.FinishMode.Floor:
                            result = CreateFloor(doc, face, pickPoint, faceElevation, linkInstance,
                                boundaryScout, finishCreator, settings);
                            break;
                    }

                    if (result.Success)
                    {
                        // Gán tham số RBC
                        if (result.CreatedElementId != null)
                        {
                            Element createdElement = doc.GetElement(result.CreatedElementId);
                            finishCreator.SetRbcParameters(createdElement, new RbcFinishParameters
                            {
                                HamDeThap = viewModel.HamDeThap,
                                KhuVuc = viewModel.KhuVuc,
                                ViTri = viewModel.ViTri,
                                LoaiPhong = viewModel.LoaiPhong
                            });
                        }
                        
                        t.Commit();
                    }
                    else
                    {
                        t.RollBack();
                    }

                    return result;
                }
                catch (Exception ex)
                {
                    t.RollBack();
                    return new FinishResult { Message = $"Lỗi: {ex.Message}" };
                }
            }
        }

        /// <summary>
        /// Tạo Ceiling theo mode đã chọn
        /// </summary>
        private FinishResult CreateCeiling(Document doc, Face face, XYZ pickPoint, double faceElevation,
            RevitLinkInstance linkInstance, BoundaryScoutService boundaryScout, 
            FinishCreatorService finishCreator, FinishSettings settings, AutoFinishViewModel viewModel)
        {
            // =========================================================================================
            // ENHANCED ALGORITHM (Deep Research V2):
            // 1. Get Face boundary (outer limit - biên dạng sàn/dầm đã pick)
            // 2. Get Ray hits (tường/dầm/cột từ Host + Link)
            // 3. Compute INTERSECTION = Face ∩ Ray
            // 4. [NEW] Collect obstacle solids (columns, walls, beams)
            // 5. [NEW] Boolean Subtract obstacles from boundary
            // 6. [NEW] Orthogonalize to 90°
            // 7. Create ceiling
            // =========================================================================================
            System.Diagnostics.Debug.WriteLine($"[AutoFinish] === ENHANCED ALGORITHM (V2) ===");
            System.Diagnostics.Debug.WriteLine($"[AutoFinish] PickPoint: X={pickPoint.X:F2}, Y={pickPoint.Y:F2}, Z={pickPoint.Z:F2}");

            CurveLoop finalBoundary = null;
            BoundaryResult bestResult = new BoundaryResult { Success = false };
            List<CurveLoop> voidLoops = new List<CurveLoop>();

            // --- STEP 1: Get Face boundary CHỨA pickPoint (key fix!) ---
            CurveLoop faceBoundary = null;
            if (face is PlanarFace pf)
            {
                // Dùng method mới để tìm loop chứa pickPoint thay vì loop đầu tiên
                var topoResult = boundaryScout.GetBoundaryFromFaceTopologyAtPoint(pf, faceElevation, pickPoint);
                if (topoResult.Success && topoResult.OuterLoops.Count > 0)
                {
                    faceBoundary = topoResult.OuterLoops[0];
                    voidLoops.AddRange(topoResult.VoidLoops);
                    System.Diagnostics.Debug.WriteLine($"[AutoFinish] Face boundary at pickPoint: {GetLoopArea(faceBoundary):F2} sqft");
                }
            }

            // --- STEP 2: Get Ray hits (walls/beams/columns from Host + Link) ---
            List<XYZ> rayHitPoints = null;
            View3D view3D = Get3DViewForRayTrace(doc);
            if (view3D != null)
            {
                System.Diagnostics.Debug.WriteLine($"[AutoFinish] Shooting 72 rays from pick point...");
                var rayResult = boundaryScout.GetBoundaryFromRayCast(view3D, pickPoint, 72);
                
                if (rayResult.DebugPoints != null && rayResult.DebugPoints.Count > 0)
                {
                    rayHitPoints = rayResult.DebugPoints.ToList();
                    bestResult.DebugLines = rayResult.DebugLines;
                    bestResult.DebugPoints = rayResult.DebugPoints;
                    System.Diagnostics.Debug.WriteLine($"[AutoFinish] Ray hits: {rayHitPoints.Count} points");
                }
            }

            // --- STEP 3: Compute INTERSECTION ---
            if (faceBoundary != null || (rayHitPoints != null && rayHitPoints.Count >= 4))
            {
                // Check shape Aspect Ratio (Dài / Rộng)
                bool isElongated = Utils.CurveLoopCleaner.IsElongatedShape(faceBoundary);
                
                if (isElongated)
                {
                    System.Diagnostics.Debug.WriteLine($"[AutoFinish] Detected Elongated Shape (Beam/Wall) -> Using Clip logic");
                    finalBoundary = Utils.CurveLoopCleaner.ClipBeamWithRayHits(
                        pickPoint, 
                        faceBoundary, 
                        rayHitPoints, 
                        faceElevation);
                }
                else
                {
                    System.Diagnostics.Debug.WriteLine($"[AutoFinish] Detected Regular Shape (Room/Slab) -> Using Orthogonal logic");
                    finalBoundary = Utils.CurveLoopCleaner.CreateOrthogonalBoundaryFromRayHits(
                        pickPoint, 
                        faceBoundary,
                        rayHitPoints, 
                        faceElevation);
                }
                
                if (finalBoundary != null)
                {
                    double area = GetLoopArea(finalBoundary);
                    System.Diagnostics.Debug.WriteLine($"[AutoFinish] Intersection: {area:F2} sqft");
                    
                    // Validate area (allow smaller areas for beams)
                    if (area > 10000 || area < 2) 
                    {
                        System.Diagnostics.Debug.WriteLine($"[AutoFinish] Area too extreme, discarding");
                        finalBoundary = null;
                    }
                }
            }

            // --- FALLBACK 1: Room boundary ---
            if (finalBoundary == null)
            {
                System.Diagnostics.Debug.WriteLine($"[AutoFinish] Intersection failed, trying Room...");
                var roomResult = boundaryScout.GetBoundaryFromTemporaryRoom(pickPoint, faceElevation);
                if (roomResult.Success && roomResult.OuterLoops.Count > 0)
                {
                    finalBoundary = roomResult.OuterLoops[0];
                    voidLoops.AddRange(roomResult.VoidLoops);
                    System.Diagnostics.Debug.WriteLine($"[AutoFinish] Room: {GetLoopArea(finalBoundary):F2} sqft");
                }
            }

            // --- FALLBACK 2: Use Face boundary directly ---
            if (finalBoundary == null && faceBoundary != null)
            {
                finalBoundary = faceBoundary;
                System.Diagnostics.Debug.WriteLine($"[AutoFinish] Using Face boundary directly");
            }

            // --- FINAL FALLBACK: Simple Box ---
            if (finalBoundary == null)
            {
                System.Diagnostics.Debug.WriteLine($"[AutoFinish] All failed, using Simple Box...");
                finalBoundary = CreateSimpleBox(pickPoint, faceElevation, 1.0);
            }

            // Validate: check if pick point is inside boundary
            if (!IsPointInsideLoop(finalBoundary, new XYZ(pickPoint.X, pickPoint.Y, faceElevation)))
            {
                System.Diagnostics.Debug.WriteLine($"[AutoFinish] WARNING: PickPoint NOT inside boundary!");
            }

            // Save original boundary for fallback
            CurveLoop originalBoundary = finalBoundary;

            // ============================================================
            // [TEMPORARILY DISABLED] - Debug mode: use original algorithm
            // TODO: Fix obstacle/orthogonalization issues before re-enabling
            // ============================================================
            bool enableEnhancedFeatures = false; // Set to true to enable new features

            if (enableEnhancedFeatures)
            {
                // === STEP 4: Collect Obstacle Solids (NEW) ===
                try
                {
                    System.Diagnostics.Debug.WriteLine($"[AutoFinish] Collecting obstacles...");
                    var obstacles = boundaryScout.GetObstacleSolidsAtElevation(pickPoint, 30.0, faceElevation);
                    System.Diagnostics.Debug.WriteLine($"[AutoFinish] Found {obstacles.Count} obstacles");

                    // === STEP 5: Boolean Subtract Obstacles (NEW) ===
                    if (obstacles.Count > 0)
                    {
                        var obstacleFootprints = obstacles
                            .Where(o => o.FootPrint != null && Utils.CurveLoopCleaner.IsValidLoop(o.FootPrint))
                            .Select(o => o.FootPrint)
                            .ToList();

                        if (obstacleFootprints.Count > 0)
                        {
                            System.Diagnostics.Debug.WriteLine($"[AutoFinish] Subtracting {obstacleFootprints.Count} obstacle footprints...");
                            var subtractedLoops = Utils.CurveLoopCleaner.SubtractObstacles(
                                finalBoundary, 
                                obstacleFootprints, 
                                faceElevation);

                            // Validate each loop before adding
                            if (subtractedLoops.Count > 0 && Utils.CurveLoopCleaner.IsValidLoop(subtractedLoops[0]))
                            {
                                finalBoundary = subtractedLoops[0];
                                
                                // Only add valid void loops
                                for (int i = 1; i < subtractedLoops.Count; i++)
                                {
                                    if (Utils.CurveLoopCleaner.IsValidLoop(subtractedLoops[i]))
                                    {
                                        voidLoops.Add(subtractedLoops[i]);
                                    }
                                }
                                System.Diagnostics.Debug.WriteLine($"[AutoFinish] After subtraction: {voidLoops.Count} valid voids");
                            }
                            else
                            {
                                System.Diagnostics.Debug.WriteLine($"[AutoFinish] Subtraction result invalid, using original");
                                finalBoundary = originalBoundary;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[AutoFinish] Obstacle subtraction failed: {ex.Message}");
                    finalBoundary = originalBoundary;
                    voidLoops.Clear();
                }

                // === STEP 6: Orthogonalize to 90° (NEW) ===
                try
                {
                    System.Diagnostics.Debug.WriteLine($"[AutoFinish] Orthogonalizing boundary (5° tolerance)...");
                    CurveLoop orthoBoundary = Utils.CurveLoopCleaner.OrthogonalizePolygon(finalBoundary, 5.0);
                    if (orthoBoundary != null && Utils.CurveLoopCleaner.IsValidLoop(orthoBoundary))
                    {
                        // Also verify the orthogonalized loop is reasonable
                        double orthoArea = GetLoopArea(orthoBoundary);
                        double origArea = GetLoopArea(finalBoundary);
                        
                        // Only use if area is within 50% of original
                        if (orthoArea > origArea * 0.5 && orthoArea < origArea * 1.5)
                        {
                            finalBoundary = orthoBoundary;
                            System.Diagnostics.Debug.WriteLine($"[AutoFinish] Orthogonalized: {origArea:F2} -> {orthoArea:F2} sqft");
                        }
                        else
                        {
                            System.Diagnostics.Debug.WriteLine($"[AutoFinish] Orthogonalization skipped (area mismatch: {origArea:F2} vs {orthoArea:F2})");
                        }
                    }
                    else
                    {
                        System.Diagnostics.Debug.WriteLine($"[AutoFinish] Orthogonalization skipped (invalid result)");
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[AutoFinish] Orthogonalization failed: {ex.Message}");
                }

                // Final validation - if boundary is invalid, fall back to original
                if (!Utils.CurveLoopCleaner.IsValidLoop(finalBoundary))
                {
                    System.Diagnostics.Debug.WriteLine($"[AutoFinish] Final boundary invalid, using original");
                    finalBoundary = originalBoundary;
                    voidLoops.Clear();
                }
            }
            else
            {
                System.Diagnostics.Debug.WriteLine($"[AutoFinish] Enhanced features DISABLED - using original Face ∩ Ray algorithm");
                // Clear any voidLoops that may cause issues
                voidLoops.Clear();
            }

            // Build result
            bestResult.OuterLoops = new List<CurveLoop> { finalBoundary };
            bestResult.VoidLoops = voidLoops;
            bestResult.Success = true;
            bestResult.Elevation = faceElevation;
            bestResult.Message = enableEnhancedFeatures ? "Enhanced Algorithm V2" : "Face ∩ Ray";

            System.Diagnostics.Debug.WriteLine($"[AutoFinish] FINAL: {GetLoopArea(finalBoundary):F2} sqft, {voidLoops.Count} voids");

            // VISUALIZATION: Vẽ đường boundary + Debug Rays (nếu bật mode)
            VisualizeBoundary(doc, bestResult.GetAllLoopsForCeiling(), pickPoint, 
                viewModel.ShowDebugRays ? bestResult.DebugLines : null);

            List<CurveLoop> allLoops = bestResult.GetAllLoopsForCeiling();

            // Tạo ceiling theo sub-mode
            if (viewModel.SelectedCeilingMode == AutoFinishViewModel.CeilingMode.AlignToFace)
            {
                // Mode 1: Align to Face
                return finishCreator.CreateCeilingAlignToFace(
                     allLoops,
                     settings.CeilingTypeId,
                     faceElevation);
            }
            else
            {
                // Mode 2: Level-Based
                return finishCreator.CreateCeilingWithLevelOffset(
                    allLoops,
                    settings.CeilingTypeId,
                    settings.LevelId,
                    settings.OffsetFromLevelMm);
            }
        }

        /// <summary>
        /// Tạo Wall finish
        /// </summary>
        private FinishResult CreateWall(Document doc, Face face, XYZ pickPoint, RevitLinkInstance linkInstance,
            FinishCreatorService finishCreator, FinishSettings settings)
        {
            if (!(face is PlanarFace planarFace))
            {
                return new FinishResult { Message = "Chỉ hỗ trợ mặt phẳng cho tường." };
            }

            // Kiểm tra mặt đứng
            XYZ normal = planarFace.FaceNormal;
            if (Math.Abs(normal.Z) > 0.1)
            {
                return new FinishResult { Message = "Vui lòng chọn mặt ĐỨNG cho tường hoàn thiện." };
            }

            // Lấy View3D để ray-trace phát hiện vật cản
            View3D view3D = Get3DViewForRayTrace(doc);

            return finishCreator.CreateFinishWall(planarFace, settings.WallTypeId, settings.LevelId, pickPoint, linkInstance, view3D);
        }

        /// <summary>
        /// Lấy View3D phù hợp để ray-trace (ưu tiên {3D} view hoặc view đầu tiên)
        /// </summary>
        private View3D Get3DViewForRayTrace(Document doc)
        {
            // Ưu tiên view {3D} mặc định
            View3D defaultView = new FilteredElementCollector(doc)
                .OfClass(typeof(View3D))
                .Cast<View3D>()
                .FirstOrDefault(v => !v.IsTemplate && v.Name == "{3D}");
            
            if (defaultView != null) return defaultView;

            // Fallback: lấy bất kỳ 3D view nào không bị template
            return new FilteredElementCollector(doc)
                .OfClass(typeof(View3D))
                .Cast<View3D>()
                .FirstOrDefault(v => !v.IsTemplate);
        }

        /// <summary>
        /// Tạo Floor finish
        /// </summary>
        private FinishResult CreateFloor(Document doc, Face face, XYZ pickPoint, double faceElevation,
            RevitLinkInstance linkInstance, BoundaryScoutService boundaryScout,
            FinishCreatorService finishCreator, FinishSettings settings)
        {
            // =========================================================================================
            // =========================================================================================
            // FACE ∩ RAY STRATEGY (same as Ceiling)
            // =========================================================================================
            System.Diagnostics.Debug.WriteLine($"[AutoFinish] Floor: === FACE ∩ RAY STRATEGY ===");

            CurveLoop finalBoundary = null;

            // --- STEP 1: Get Face boundary CHỨA pickPoint (key fix!) ---
            CurveLoop faceBoundary = null;
            if (face is PlanarFace pf)
            {
                // Dùng method mới để tìm loop chứa pickPoint thay vì loop đầu tiên
                var topoResult = boundaryScout.GetBoundaryFromFaceTopologyAtPoint(pf, faceElevation, pickPoint);
                if (topoResult.Success && topoResult.OuterLoops.Count > 0)
                {
                    faceBoundary = topoResult.OuterLoops[0];
                }
            }

            // --- STEP 2: Get Ray hits ---
            List<XYZ> rayHitPoints = null;
            View3D view3D = Get3DViewForRayTrace(doc);
            if (view3D != null)
            {
                var rayResult = boundaryScout.GetBoundaryFromRayCast(view3D, pickPoint, 72);
                if (rayResult.DebugPoints != null && rayResult.DebugPoints.Count > 0)
                {
                    rayHitPoints = rayResult.DebugPoints.ToList();
                }
            }

            // --- STEP 3: Compute INTERSECTION = MIN(face, ray) ---
            if (faceBoundary != null || (rayHitPoints != null && rayHitPoints.Count >= 4))
            {
                finalBoundary = Utils.CurveLoopCleaner.CreateOrthogonalBoundaryFromRayHits(
                    pickPoint, 
                    faceBoundary,
                    rayHitPoints, 
                    faceElevation);
                
                if (finalBoundary != null)
                {
                    double area = GetLoopArea(finalBoundary);
                    if (area > 10000 || area < 10)
                    {
                        finalBoundary = null;
                    }
                }
            }

            // --- FALLBACK 1: Room boundary ---
            if (finalBoundary == null)
            {
                var roomResult = boundaryScout.GetBoundaryFromTemporaryRoom(pickPoint, faceElevation);
                if (roomResult.Success && roomResult.OuterLoops.Count > 0)
                {
                    finalBoundary = roomResult.OuterLoops[0];
                }
            }

            // --- FALLBACK 2: Face boundary ---
            if (finalBoundary == null && faceBoundary != null)
            {
                finalBoundary = faceBoundary;
            }

            if (finalBoundary == null)
            {
                return new FinishResult { Message = "Không thể xác định biên dạng. Kiểm tra tường bao quanh vị trí pick." };
            }

            return finishCreator.CreateFinishFloor(
                new List<CurveLoop> { finalBoundary },
                settings.FloorTypeId,
                settings.LevelId);
        }

        /// <summary>
        /// Trích xuất settings từ ViewModel
        /// </summary>
        private FinishSettings ExtractSettings(AutoFinishViewModel vm)
        {
            var settings = new FinishSettings();

            if (vm.SelectedCeilingType != null)
                settings.CeilingTypeId = new ElementId(int.Parse(vm.SelectedCeilingType.Id));
            
            if (vm.SelectedWallType != null)
                settings.WallTypeId = new ElementId(int.Parse(vm.SelectedWallType.Id));
            
            if (vm.SelectedFloorType != null)
                settings.FloorTypeId = new ElementId(int.Parse(vm.SelectedFloorType.Id));
            
            if (vm.SelectedLevel != null)
                settings.LevelId = new ElementId(int.Parse(vm.SelectedLevel.Id));

            settings.OffsetFromLevelMm = vm.OffsetFromLevel;
            settings.ShowDebugRays = vm.ShowDebugRays;

            return settings;
        }

        /// <summary>
        /// Tìm Face từ GeometryElement (dùng cho Link files)
        /// </summary>
        private Face FindFaceFromReference(GeometryElement geoElem, Reference faceRef)
        {
            foreach (GeometryObject geoObj in geoElem)
            {
                if (geoObj is Solid solid)
                {
                    foreach (Face face in solid.Faces)
                    {
                        // So sánh stable representation để tìm face đúng
                        if (face is PlanarFace planarFace)
                        {
                            return planarFace; // Tạm thời trả về face đầu tiên tìm thấy
                        }
                    }
                    
                    // Nếu không có planar face, trả về face đầu tiên
                    if (solid.Faces.Size > 0)
                    {
                        foreach (Face face in solid.Faces)
                        {
                            return face;
                        }
                    }
                }
                else if (geoObj is GeometryInstance geoInst)
                {
                    Face foundFace = FindFaceFromReference(geoInst.GetInstanceGeometry(), faceRef);
                    if (foundFace != null) return foundFace;
                }
            }
            return null;
        }

        /// <summary>
        /// Tìm Face gần nhất với điểm đã cho (dùng cho Link files với PointOnElement)
        /// [V2] Sử dụng logic Revit Align: signed distance dọc theo viewDirection
        ///      Mặt gần camera nhất (signed distance nhỏ nhất) = foreground
        /// </summary>
        private Face FindNearestFace(Element elem, XYZ point, AutoFinishViewModel.FinishMode mode, XYZ viewDirection)
        {
            if (elem == null) return null;

            Options geoOpt = new Options
            {
                ComputeReferences = true,
                IncludeNonVisibleObjects = false
            };

            GeometryElement geoElem = elem.get_Geometry(geoOpt);
            if (geoElem == null) return null;

            Face nearestFace = null;
            double minSignedDistance = double.MaxValue; // Signed distance: negative = closer to camera

            foreach (GeometryObject gObj in geoElem)
            {
                ProcessGeometryForNearestFace(gObj, point, ref nearestFace, ref minSignedDistance, mode, viewDirection);
            }

            return nearestFace;
        }

        /// <summary>
        /// [V2] Logic Revit Align: Sử dụng signed distance dọc theo viewDirection
        /// ViewDirection từ Revit chỉ từ Target -> Eye (hướng về phía người nhìn)
        /// Signed distance âm = mặt gần camera hơn = foreground
        /// </summary>
        private void ProcessGeometryForNearestFace(GeometryObject gObj, XYZ point, ref Face nearestFace, ref double minSignedDistance, AutoFinishViewModel.FinishMode mode, XYZ viewDirection)
        {
            if (gObj is Solid solid && solid.Faces.Size > 0)
            {
                foreach (Face face in solid.Faces)
                {
                    try
                    {
                        if (face is PlanarFace pf)
                        {
                            XYZ normal = pf.FaceNormal;
                            if (face.Area < 0.5) continue; // Skip too small faces
                            
                            // FILTER: Chỉ xét face phù hợp với MODE
                            bool isFaceValid = false;
                            if (mode == AutoFinishViewModel.FinishMode.Ceiling || mode == AutoFinishViewModel.FinishMode.Floor)
                            {
                                // Ceiling/Floor: Chỉ xét mặt nằm ngang (normal gần như song song Z)
                                // Ưu tiên mặt đáy (hướng xuống) cho Ceiling
                                if (Math.Abs(normal.Z) > 0.9)
                                {
                                    // Với Ceiling: chỉ lấy mặt hướng xuống (normal.Z < 0)
                                    // Với Floor: lấy cả hai chiều
                                    if (mode == AutoFinishViewModel.FinishMode.Ceiling)
                                        isFaceValid = normal.Z < -0.9;
                                    else
                                        isFaceValid = true;
                                }
                            }
                            else if (mode == AutoFinishViewModel.FinishMode.Wall)
                            {
                                // Wall: Chỉ xét mặt đứng (normal gần như vuông góc Z)
                                isFaceValid = Math.Abs(normal.Z) < 0.2;
                            }
                            
                            if (!isFaceValid) continue;
                            
                            // PROJECT pickPoint lên face
                            IntersectionResult result = face.Project(point);
                            if (result == null) continue;
                            
                            // ========================================
                            // REVIT ALIGN LOGIC: Signed Distance
                            // ========================================
                            // Tính vector từ pickPoint đến điểm projection trên face
                            XYZ toFacePoint = result.XYZPoint - point;
                            
                            // Signed distance dọc theo viewDirection
                            // viewDirection chỉ từ Target -> Eye (về phía camera)
                            // Nếu dotProduct < 0 => face nằm TRƯỚC pickPoint (gần camera hơn) = Foreground
                            // Nếu dotProduct > 0 => face nằm SAU pickPoint (xa camera hơn) = Background
                            double signedDist = toFacePoint.DotProduct(viewDirection);
                            
                            // Thêm small penalty cho khoảng cách thực (để phân biệt các face cùng hướng)
                            double euclideanPenalty = result.Distance * 0.01;
                            double finalScore = signedDist + euclideanPenalty;
                            
                            // Điều kiện bổ sung: Face normal phải hướng về phía camera
                            // (đảm bảo chọn mặt foreground, không phải mặt background của cùng object)
                            double facingScore = normal.DotProduct(viewDirection);
                            if (facingScore < 0)
                            {
                                // Face hướng ra xa camera (backface) - thêm penalty lớn
                                finalScore += 1000;
                            }
                            
                            if (finalScore < minSignedDistance)
                            {
                                minSignedDistance = finalScore;
                                nearestFace = face;
                            }
                        }
                    }
                    catch { }
                }
            }
            else if (gObj is GeometryInstance gi)
            {
                foreach (var subObj in gi.GetInstanceGeometry())
                {
                    ProcessGeometryForNearestFace(subObj, point, ref nearestFace, ref minSignedDistance, mode, viewDirection);
                }
            }
        }

        /// <summary>
        /// Kiểm tra điểm có nằm trong loop không (ray casting algorithm, XY plane)
        /// </summary>
        /// <summary>
        /// Kiểm tra điểm có nằm trong loop không (Ray Crossing Algorithm)
        /// </summary>
        private bool IsPointInsideLoop(CurveLoop loop, XYZ point)
        {
            // 1. Kiểm tra Bounding Box trước (nhanh)
            double minX = double.MaxValue, minY = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue;
            
            foreach (Curve curve in loop)
            {
                XYZ p = curve.GetEndPoint(0);
                if (p.X < minX) minX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.X > maxX) maxX = p.X;
                if (p.Y > maxY) maxY = p.Y;
                
                // Check end point too (though usually covered by next curve start)
                p = curve.GetEndPoint(1);
                if (p.X < minX) minX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.X > maxX) maxX = p.X;
                if (p.Y > maxY) maxY = p.Y;
            }

            if (point.X < minX || point.X > maxX || 
                point.Y < minY || point.Y > maxY)
            {
                return false;
            }
            
            // 2. Ray Crossing Algorithm (Horizontal Ray)
            int intersections = 0;
            foreach (Curve curve in loop)
            {
                // Chỉ xét 2D (X, Y)
                XYZ p1 = curve.GetEndPoint(0);
                XYZ p2 = curve.GetEndPoint(1);
                
                // Kiểm tra xem đoạn thẳng có cắt tia nằm ngang m(point.Y) không
                // Điều kiện: một đầu nằm dưới, một đầu nằm trên (hoặc bằng) Y của điểm
                bool isYInBetween = (p1.Y > point.Y) != (p2.Y > point.Y);
                
                if (isYInBetween)
                {
                    // Tính hoành độ giao điểm
                    double rotateX = (p2.X - p1.X) * (point.Y - p1.Y) / (p2.Y - p1.Y) + p1.X;
                    
                    // Nếu giao điểm nằm bên phải điểm xét -> tính là 1 giao cắt
                    if (point.X < rotateX)
                    {
                        intersections++;
                    }
                }
            }
            
            // Số giao điểm lẻ -> Nằm trong
            return (intersections % 2 != 0);
        }

        /// <summary>
        /// Tính diện tích của loop (shoelace formula cho XY plane)
        /// </summary>
        private double GetLoopArea(CurveLoop loop)
        {
            List<XYZ> points = new List<XYZ>();
            foreach (Curve curve in loop)
            {
                points.Add(curve.GetEndPoint(0));
            }
            
            if (points.Count < 3) return 0;
            
            double area = 0;
            for (int i = 0; i < points.Count; i++)
            {
                int j = (i + 1) % points.Count;
                area += points[i].X * points[j].Y;
                area -= points[j].X * points[i].Y;
            }
            
            return area / 2.0;
        }

        /// <summary>
        /// Tạo CurveLoop hình chữ nhật từ bounding box của loop gốc
        /// </summary>
        private CurveLoop CreateBoundingBoxLoop(CurveLoop originalLoop)
        {
            double minX = double.MaxValue, minY = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue;
            double z = 0;
            
            foreach (Curve curve in originalLoop)
            {
                XYZ start = curve.GetEndPoint(0);
                XYZ end = curve.GetEndPoint(1);
                
                z = start.Z; // Lấy Z từ curve đầu tiên
                
                minX = Math.Min(minX, Math.Min(start.X, end.X));
                minY = Math.Min(minY, Math.Min(start.Y, end.Y));
                maxX = Math.Max(maxX, Math.Max(start.X, end.X));
                maxY = Math.Max(maxY, Math.Max(start.Y, end.Y));
            }
            
            // Tạo 4 góc của hình chữ nhật
            XYZ p1 = new XYZ(minX, minY, z);
            XYZ p2 = new XYZ(maxX, minY, z);
            XYZ p3 = new XYZ(maxX, maxY, z);
            XYZ p4 = new XYZ(minX, maxY, z);
            
            CurveLoop rectLoop = new CurveLoop();
            rectLoop.Append(Line.CreateBound(p1, p2));
            rectLoop.Append(Line.CreateBound(p2, p3));
            rectLoop.Append(Line.CreateBound(p3, p4));
            rectLoop.Append(Line.CreateBound(p4, p1));
            
            return rectLoop;
        }

        private bool HasShortCurves(Document doc, CurveLoop loop)
        {
            double tolerance = doc.Application.ShortCurveTolerance;
            foreach (Curve c in loop)
            {
                if (c.Length < tolerance) return true;
            }
            return false;
        }

        private CurveLoop CreateSimpleBox(XYZ center, double z, double size)
        {
            double half = size / 2.0;
            XYZ p1 = new XYZ(center.X - half, center.Y - half, z);
            XYZ p2 = new XYZ(center.X + half, center.Y - half, z);
            XYZ p3 = new XYZ(center.X + half, center.Y + half, z);
            XYZ p4 = new XYZ(center.X - half, center.Y + half, z);
            
            CurveLoop loop = new CurveLoop();
            loop.Append(Line.CreateBound(p1, p2));
            loop.Append(Line.CreateBound(p2, p3));
            loop.Append(Line.CreateBound(p3, p4));
            loop.Append(Line.CreateBound(p4, p1));
            return loop;
        }

        private void VisualizeBoundary(Document doc, IList<CurveLoop> loops, XYZ pickPoint = null, List<Line> debugLines = null)
        {
            // Disabled as per user request (No Model Lines)
        }

        /// <summary>
        /// Lấy prompt cho pick mode
        /// </summary>
        /// <summary>
        /// Lấy prompt cho pick mode
        /// </summary>
        private string GetPickPrompt(AutoFinishViewModel.FinishMode mode)
        {
            switch (mode)
            {
                case AutoFinishViewModel.FinishMode.Ceiling:
                    return $"Chọn mặt đáy SÀN hoặc DẦM để tạo trần (ESC để cài đặt lại)";
                case AutoFinishViewModel.FinishMode.Wall:
                    return $"Chọn mặt tường để tạo lớp hoàn thiện (ESC để kết thúc)";
                case AutoFinishViewModel.FinishMode.Floor:
                    return $"Chọn mặt sàn để tạo lớp hoàn thiện (ESC để kết thúc)";
                default:
                    return $"Chọn bề mặt (ESC để cài đặt lại)";
            }
        }
    }

    /// <summary>
    /// Settings cho tạo finish elements
    /// </summary>
    public class FinishSettings
    {
        public ElementId CeilingTypeId { get; set; }
        public ElementId WallTypeId { get; set; }
        public ElementId FloorTypeId { get; set; }
        public ElementId LevelId { get; set; }
        public double OffsetFromLevelMm { get; set; }
        public bool ShowDebugRays { get; set; }
    }



    /// <summary>
    /// Filter cho phép chọn cả Host Elements và Link Instance
    /// Hỗ trợ thống nhất quy trình Pick
    /// </summary>
    public class UnifiedFaceSelectionFilter : ISelectionFilter
    {
        private readonly List<BuiltInCategory> _allowedHostCategories = new List<BuiltInCategory>
        {
            BuiltInCategory.OST_Floors,
            BuiltInCategory.OST_StructuralFraming,
            BuiltInCategory.OST_Walls,
            BuiltInCategory.OST_Ceilings,
            BuiltInCategory.OST_Roofs,
            BuiltInCategory.OST_StructuralColumns,
            BuiltInCategory.OST_Columns,
            BuiltInCategory.OST_StructuralFoundation
        };

        public bool AllowElement(Element elem)
        {
            if (elem == null) return false;
            
            // 1. Cho phép RevitLinkInstance
            if (elem is RevitLinkInstance) return true;
            
            // 2. Cho phép Host Elements theo Category
            if (elem.Category == null) return false;
            
            BuiltInCategory elemCategory = (BuiltInCategory)elem.Category.Id.IntegerValue;
            return _allowedHostCategories.Contains(elemCategory);
        }

        public bool AllowReference(Reference reference, XYZ position)
        {
            return true;
        }
    }
}

