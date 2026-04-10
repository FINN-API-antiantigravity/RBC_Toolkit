using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using RBC.Core;

namespace RBC.Revit.Commands
{
    /// <summary>
    /// Debug command: Dump TẤT CẢ thông tin của element ra file + TaskDialog.
    /// Output: RBC_Element_Dump.txt (AI đọc được qua /readrevit)
    /// 
    /// Hỗ trợ: FamilyInstance, Wall, Floor, Ceiling, TextNote, CurveElement,
    ///          Opening, Group, và tất cả element khác (dump ALL parameters).
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class Cmd_DebugElementInfo : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            try
            {
                // Pick element
                Reference refElem = uidoc.Selection.PickObject(
                    ObjectType.Element,
                    "Chọn cấu kiện để kiểm tra TOÀN BỘ thông tin");
                Element elem = doc.GetElement(refElem);

                if (elem == null) return Result.Failed;

                // Build full dump
                string dump = BuildFullElementDump(doc, elem);

                // Ghi ra file cho AI đọc
                RbcLogger.DumpElement(dump);
                RbcLogger.Info("DebugElementInfo", $"Dumped Element #{elem.Id} ({elem.Category?.Name}) → RBC_Element_Dump.txt");

                // Hiện TaskDialog (trích tóm tắt)
                string summary = BuildSummary(elem);
                var td = new TaskDialog($"Element Info | {AppVersion.FullName}")
                {
                    MainContent = summary,
                    FooterText = $"Chi tiết đầy đủ đã ghi vào RBC_Element_Dump.txt"
                };
                td.Show();

                return Result.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return Result.Cancelled;
            }
            catch (Exception ex)
            {
                RbcLogger.Error("DebugElementInfo", ex);
                message = ex.Message;
                return Result.Failed;
            }
        }

        /// <summary>
        /// Build FULL dump — TẤT CẢ thông tin, không bỏ sót
        /// </summary>
        private string BuildFullElementDump(Document doc, Element elem)
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== RBC ELEMENT DUMP ===");
            sb.AppendLine($"Dumped at: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"RBC Toolkit: {AppVersion.Current}");
            sb.AppendLine();

            // ── BASIC INFO ──
            sb.AppendLine("--- BASIC INFO ---");
            sb.AppendLine($"ID: {elem.Id}");
            sb.AppendLine($"UniqueId: {elem.UniqueId}");
            sb.AppendLine($"Name: {elem.Name}");
            sb.AppendLine($"Category: {elem.Category?.Name ?? "NULL"}");
            sb.AppendLine($"Class: {elem.GetType().Name}");
            sb.AppendLine($"IsValidObject: {elem.IsValidObject}");
            sb.AppendLine($"Pinned: {elem.Pinned}");
            sb.AppendLine($"DesignOption: {elem.DesignOption?.Name ?? "None"}");
            sb.AppendLine($"Level: {GetElementLevel(doc, elem)}");
            sb.AppendLine($"Workset: {GetWorksetName(doc, elem)}");
            sb.AppendLine();

            // ── TYPE INFO ──
            sb.AppendLine("--- TYPE INFO ---");
            var typeId = elem.GetTypeId();
            if (typeId != ElementId.InvalidElementId)
            {
                var type = doc.GetElement(typeId);
                sb.AppendLine($"Type ID: {typeId}");
                sb.AppendLine($"Type Name: {type?.Name ?? "NULL"}");

                if (type is FamilySymbol fs)
                {
                    sb.AppendLine($"Family: {fs.Family.Name}");
                    sb.AppendLine($"FamilyCategory: {fs.Family.FamilyCategory?.Name}");
                }
            }
            else
            {
                sb.AppendLine("(No type)");
            }
            sb.AppendLine();

            // ── BOUNDING BOX ──
            sb.AppendLine("--- BOUNDING BOX ---");
            var bbox = elem.get_BoundingBox(null);
            if (bbox != null)
            {
                sb.AppendLine($"Min: ({bbox.Min.X * 304.8:F1}, {bbox.Min.Y * 304.8:F1}, {bbox.Min.Z * 304.8:F1}) mm");
                sb.AppendLine($"Max: ({bbox.Max.X * 304.8:F1}, {bbox.Max.Y * 304.8:F1}, {bbox.Max.Z * 304.8:F1}) mm");
                double w = (bbox.Max.X - bbox.Min.X) * 304.8;
                double d = (bbox.Max.Y - bbox.Min.Y) * 304.8;
                double h = (bbox.Max.Z - bbox.Min.Z) * 304.8;
                sb.AppendLine($"Size: {w:F1} x {d:F1} x {h:F1} mm (W x D x H)");
            }
            else sb.AppendLine("(No BoundingBox)");
            sb.AppendLine();

            // ── LOCATION ──
            sb.AppendLine("--- LOCATION ---");
            if (elem.Location is LocationPoint lp)
            {
                sb.AppendLine($"Type: Point");
                sb.AppendLine($"Point: ({lp.Point.X * 304.8:F1}, {lp.Point.Y * 304.8:F1}, {lp.Point.Z * 304.8:F1}) mm");
                sb.AppendLine($"Rotation: {lp.Rotation * 180 / Math.PI:F2}°");
            }
            else if (elem.Location is LocationCurve lc)
            {
                sb.AppendLine($"Type: Curve");
                sb.AppendLine($"Start: ({lc.Curve.GetEndPoint(0).X * 304.8:F1}, {lc.Curve.GetEndPoint(0).Y * 304.8:F1}) mm");
                sb.AppendLine($"End: ({lc.Curve.GetEndPoint(1).X * 304.8:F1}, {lc.Curve.GetEndPoint(1).Y * 304.8:F1}) mm");
                sb.AppendLine($"Length: {lc.Curve.Length * 304.8:F1} mm");
            }
            else sb.AppendLine("(No location)");
            sb.AppendLine();

            // ── SPECIFIC TYPE INFO ──
            if (elem is FamilyInstance fi)
            {
                sb.AppendLine("--- FAMILY INSTANCE ---");
                sb.AppendLine($"Facing: {fi.FacingOrientation}");
                sb.AppendLine($"Hand: {fi.HandOrientation}");
                sb.AppendLine($"Host: {fi.Host?.Name ?? "None"} (ID: {fi.Host?.Id})");
                sb.AppendLine($"Mirrored: {fi.Mirrored}");
                sb.AppendLine($"StructuralType: {fi.StructuralType}");
                sb.AppendLine();
            }
            else if (elem is Wall wall)
            {
                sb.AppendLine("--- WALL ---");
                sb.AppendLine($"WallType: {wall.WallType.Name}");
                sb.AppendLine($"Width: {wall.WallType.Width * 304.8:F1} mm");
                sb.AppendLine($"Structural: {wall.StructuralUsage}");
                sb.AppendLine($"Flipped: {wall.Flipped}");
                sb.AppendLine();
            }
            else if (elem is Floor floor)
            {
                sb.AppendLine("--- FLOOR ---");
                sb.AppendLine($"FloorType: {floor.FloorType.Name}");
                sb.AppendLine();
            }

            // ── ALL INSTANCE PARAMETERS ──
            sb.AppendLine("--- ALL INSTANCE PARAMETERS ---");
            DumpAllParameters(sb, elem);
            sb.AppendLine();

            // ── ALL TYPE PARAMETERS ──
            if (typeId != ElementId.InvalidElementId)
            {
                var typeElem = doc.GetElement(typeId);
                if (typeElem != null)
                {
                    sb.AppendLine("--- ALL TYPE PARAMETERS ---");
                    DumpAllParameters(sb, typeElem);
                    sb.AppendLine();
                }
            }

            sb.AppendLine("=== END ELEMENT DUMP ===");
            return sb.ToString();
        }

        /// <summary>
        /// Dump TẤT CẢ parameters của element — không bỏ sót
        /// </summary>
        private void DumpAllParameters(StringBuilder sb, Element elem)
        {
            var parameters = elem.Parameters;
            var sortedParams = new List<Parameter>();
            foreach (Parameter p in parameters)
                sortedParams.Add(p);

            sortedParams = sortedParams
                .OrderBy(p => p.Definition?.ParameterGroup.ToString() ?? "ZZZ")
                .ThenBy(p => p.Definition?.Name ?? "")
                .ToList();

            string lastGroup = "";
            foreach (var p in sortedParams)
            {
                try
                {
                    string group = p.Definition?.ParameterGroup.ToString() ?? "Unknown";
                    if (group != lastGroup)
                    {
                        sb.AppendLine($"  [{group}]");
                        lastGroup = group;
                    }

                    string name = p.Definition?.Name ?? "(unnamed)";
                    string value = GetParamValue(p);
                    string readOnly = p.IsReadOnly ? " [RO]" : "";
                    string shared = p.IsShared ? " [Shared]" : "";

                    sb.AppendLine($"    {name}: {value}{readOnly}{shared}");
                }
                catch { }
            }
        }

        private string GetParamValue(Parameter p)
        {
            if (!p.HasValue) return "(no value)";

            switch (p.StorageType)
            {
                case StorageType.Double:
                    double rawVal = p.AsDouble();
                    string displayVal = p.AsValueString() ?? "";
                    return $"{rawVal:F6} (internal) = {displayVal}";
                case StorageType.Integer:
                    return $"{p.AsInteger()} = {p.AsValueString() ?? ""}";
                case StorageType.String:
                    return $"\"{p.AsString() ?? ""}\"";
                case StorageType.ElementId:
                    var id = p.AsElementId();
                    return $"ElementId({id}) = {p.AsValueString() ?? ""}";
                default:
                    return "(unknown type)";
            }
        }

        private string BuildSummary(Element elem)
        {
            return $"ID: {elem.Id}\n" +
                   $"Name: {elem.Name}\n" +
                   $"Category: {elem.Category?.Name}\n" +
                   $"Class: {elem.GetType().Name}\n\n" +
                   $"Chi tiết ĐẦY ĐỦ đã ghi vào:\n" +
                   $"📄 RBC_Element_Dump.txt\n\n" +
                   $"AI có thể đọc file này qua /readrevit";
        }

        private string GetElementLevel(Document doc, Element elem)
        {
            var levelId = elem.LevelId;
            if (levelId != null && levelId != ElementId.InvalidElementId)
            {
                var level = doc.GetElement(levelId) as Level;
                return $"{level?.Name} (Elev: {level?.ProjectElevation * 304.8:F1}mm)";
            }
            return "None";
        }

        private string GetWorksetName(Document doc, Element elem)
        {
            try
            {
                if (doc.IsWorkshared)
                {
                    var wsParam = elem.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM);
                    return wsParam?.AsValueString() ?? "N/A";
                }
            }
            catch { }
            return "N/A (not workshared)";
        }
    }
}