using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using RBC.Revit.Services;
using RBC.UI.ViewModels;
using RBC.UI.Views;

namespace RBC.Revit.Commands
{
    [Transaction(TransactionMode.Manual)]
    public class Cmd_FloorFromCad : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var uiapp = commandData.Application;
            var uidoc = uiapp.ActiveUIDocument;
            var doc = uidoc.Document;

            try
            {
                // 1. Gather data for UI
                var floorTypes = new FilteredElementCollector(doc)
                    .OfClass(typeof(FloorType))
                    .Cast<FloorType>()
                    .OrderBy(ft => ft.Name)
                    .ToList();

                var levels = new FilteredElementCollector(doc)
                    .OfClass(typeof(Level))
                    .Cast<Level>()
                    .OrderBy(l => l.Elevation)
                    .ToList();

                if (floorTypes.Count == 0 || levels.Count == 0)
                {
                    TaskDialog.Show("Lỗi", "Không tìm thấy Floor Type hoặc Level trong dự án.");
                    return Result.Failed;
                }

                // Get current view's level if possible
                Level defaultLevel = levels.FirstOrDefault();
                if (doc.ActiveView.GenLevel != null)
                {
                    defaultLevel = levels.FirstOrDefault(l => l.Id == doc.ActiveView.GenLevel.Id) ?? defaultLevel;
                }

                // 2. Show UI
                var view = new FloorFromCadView();
                var vm = new FloorFromCadViewModel(view.Close);

                foreach (var ft in floorTypes)
                {
                    vm.FloorTypes.Add(new FloorTypeItem { Id = ft.Id.IntegerValue, Name = ft.Name });
                }
                
                foreach (var lvl in levels)
                {
                    vm.Levels.Add(new FloorLevelItem { Id = lvl.Id.IntegerValue, Name = lvl.Name, Elevation = lvl.Elevation });
                }

                vm.SelectedFloorType = vm.FloorTypes.FirstOrDefault();
                vm.SelectedLevel = vm.Levels.FirstOrDefault(l => l.Id == defaultLevel.Id.IntegerValue) ?? vm.Levels.FirstOrDefault();

                view.DataContext = vm;
                view.ShowDialog();

                if (!vm.IsConfirmed)
                {
                    return Result.Cancelled;
                }

                // 3. User confirmed, prompt to select a point on CAD link
                ElementId selectedFloorTypeId = new ElementId(vm.SelectedFloorType.Id);
                ElementId selectedLevelId = new ElementId(vm.SelectedLevel.Id);
                double offsetFromLevelFt = vm.HeightOffsetMm / 304.8; // mm to feet

                Reference pickedRef = null;
                try
                {
                    pickedRef = uidoc.Selection.PickObject(
                        ObjectType.PointOnElement,
                        new CadElementFilter(doc),
                        "Click vào nét bao sàn trên file CAD Link (không cần X khối/Explode)");
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    return Result.Cancelled; // User pressed ESC
                }

                if (pickedRef == null) return Result.Cancelled;

                ImportInstance pickedCadLink = doc.GetElement(pickedRef.ElementId) as ImportInstance;
                if (pickedCadLink == null)
                {
                    TaskDialog.Show("Lỗi", "Phần tử được chọn không phải là CAD Link hợp lệ.");
                    return Result.Failed;
                }

                // 4. Execute Service
                var service = new CadFloorExtractorService(doc);
                string selectedLayer = service.GetLayerFromPick(pickedRef);

                if (string.IsNullOrEmpty(selectedLayer))
                {
                    TaskDialog.Show("Lỗi", "Không phát hiện được Layer từ vị trí bạn đã Click. Vui lòng zoom sát vào mí nét và thử lại.");
                    return Result.Failed;
                }

                List<CurveLoop> extractedLoops = service.GetHatchBoundariesFromCadLink(pickedCadLink, selectedLayer);

                if (extractedLoops.Count == 0)
                {
                    TaskDialog.Show("Cảnh báo", $"Không tìm thấy Hatch viền hoặc đường nét khép kín nào hợp lệ thuộc Layer '{selectedLayer}'.");
                    return Result.Failed;
                }

                List<Floor> createdFloors = service.CreateFloorFromHatchLoops(extractedLoops, selectedFloorTypeId, selectedLevelId, offsetFromLevelFt);

                if (createdFloors != null && createdFloors.Count > 0)
                {
                    TaskDialog.Show("Thành công", $"Đã tạo thành công {createdFloors.Count} khối Sàn từ {extractedLoops.Count} biên dạng thuộc Layer '{selectedLayer}'.");
                }

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                TaskDialog.Show("Lỗi", "Đã xảy ra lỗi: " + ex.Message);
                return Result.Failed;
            }
        }
    }

    public class CadElementFilter : ISelectionFilter
    {
        private readonly Document _doc;
        public CadElementFilter(Document doc) { _doc = doc; }
        public bool AllowElement(Element elem) => elem is ImportInstance;
        public bool AllowReference(Reference reference, XYZ position) => true;
    }
}
