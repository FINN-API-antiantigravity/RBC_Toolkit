using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using RBC.Core.ViewModels;
using System.Collections.Generic;
using System.Linq;

namespace RBC.Revit.Services
{
    public class SelectionService
    {
        /// <summary>
        /// Hàm lấy danh sách tường và gom nhóm theo WallType
        /// </summary>
        public List<WallTypeItemViewModel> GetGroupedWalls(Document doc, ICollection<ElementId> selectedIds = null)
        {
            List<Wall> walls;

            // 1. Xác định nguồn lấy tường (Selection hay Active View)
            if (selectedIds != null && selectedIds.Count > 0)
            {
                // Cách 1: Từ danh sách ID được chọn
                walls = selectedIds
                    .Select(id => doc.GetElement(id))
                    .OfType<Wall>()
                    .ToList();
            }
            else
            {
                // Cách 2: Từ Active View (Chỉ hỗ trợ Mặt bằng/Trần)
                if (doc.ActiveView.ViewType != ViewType.FloorPlan && doc.ActiveView.ViewType != ViewType.CeilingPlan)
                {
                    return new List<WallTypeItemViewModel>();
                }

                walls = new FilteredElementCollector(doc, doc.ActiveView.Id)
                    .OfClass(typeof(Wall))
                    .WhereElementIsNotElementType()
                    .Cast<Wall>()
                    .ToList();
            }

            // 2. Logic Gom nhóm và Map sang ViewModel
            var grouped = walls
                .GroupBy(w => w.GetTypeId())
                .Select(g =>
                {
                    var type = doc.GetElement(g.Key) as WallType;
                    // Kiểm tra xem nhóm này có phải tường kết cấu không
                    bool isStruct = g.Any(w => w.StructuralUsage != StructuralWallUsage.NonBearing);

                    return new WallTypeItemViewModel
                    {
                        TypeName = type != null ? type.Name : "Unknown Type",
                        Count = g.Count(),
                        IsStructural = isStruct,
                        IsSelected = false,

                        // Xử lý ID cho tương thích Revit cũ/mới
#pragma warning disable CS0618
                        WallIds = g.Select(w => (long)w.Id.IntegerValue).ToList()
#pragma warning restore CS0618
                    };
                })
                .OrderBy(x => x.TypeName)
                .ToList();

            return grouped;
        }
    }
}