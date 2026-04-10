using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using RBC.Core.ViewModels;
using System.Collections.Generic;
using System.Linq;

namespace RBC.Revit.Services
{
    public class SelectionService
    {
        public List<WallTypeItemViewModel> GetGroupedWalls(Document doc, ICollection<ElementId> selectedIds = null)
        {
            List<Wall> walls;
            if (selectedIds != null && selectedIds.Count > 0)
                walls = selectedIds.Select(id => doc.GetElement(id)).OfType<Wall>().ToList();
            else
            {
                var vt = doc.ActiveView.ViewType;
                if (vt != ViewType.FloorPlan && vt != ViewType.CeilingPlan &&
                    vt != ViewType.EngineeringPlan && vt != ViewType.ThreeD &&
                    vt != ViewType.Section && vt != ViewType.Elevation)
                    return new List<WallTypeItemViewModel>();
                walls = new FilteredElementCollector(doc, doc.ActiveView.Id).OfClass(typeof(Wall)).WhereElementIsNotElementType().Cast<Wall>().ToList();
            }

            return walls.GroupBy(w => w.GetTypeId()).Select(g =>
            {
                var type = doc.GetElement(g.Key) as WallType;
                bool isStruct = g.Any(w => w.StructuralUsage != StructuralWallUsage.NonBearing);
                return new WallTypeItemViewModel
                {
                    TypeName = type != null ? type.Name : "Unknown",
                    Count = g.Count(),
                    IsStructural = isStruct,
                    IsSelected = false,
#pragma warning disable CS0618 
                    WallIds = g.Select(w => (long)w.Id.IntegerValue).ToList()
#pragma warning restore CS0618
                };
            }).OrderBy(x => x.TypeName).ToList();
        }
    }
}