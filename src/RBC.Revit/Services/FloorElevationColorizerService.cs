using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;

namespace RBC.Revit.Services
{
    /// <summary>
    /// Service tô màu sàn theo cao độ (Heatmap: Blue → Green → Red).
    /// Host floors: SetElementOverrides (per-element).
    /// Link floors: DirectShape overlays (temporary colored geometry in host).
    /// Revit 2023 API has NO way to directly color linked elements.
    /// </summary>
    public class FloorElevationColorizerService
    {
        private readonly Document _doc;
        private readonly Autodesk.Revit.DB.View _view;

        /// <summary>Tên DirectShape để nhận diện khi cleanup</summary>
        private const string OverlayPrefix = "RBC_FloorElevOverlay";

        public FloorElevationColorizerService(Document doc, Autodesk.Revit.DB.View activeView)
        {
            _doc = doc ?? throw new ArgumentNullException(nameof(doc));
            _view = activeView ?? throw new ArgumentNullException(nameof(activeView));
        }

        // ============================================================
        // Public API
        // ============================================================

        /// <summary>
        /// Check toggle: có DirectShape overlay nào đang tồn tại không?
        /// </summary>
        public bool HasExistingOverrides()
        {
            return new FilteredElementCollector(_doc)
                .OfClass(typeof(DirectShape))
                .Any(ds => ds.Name.StartsWith(OverlayPrefix));
        }

        public List<FloorElevationEntry> CollectHostFloors()
        {
            var results = new List<FloorElevationEntry>();

            var collector = new FilteredElementCollector(_doc, _view.Id)
                .OfCategory(BuiltInCategory.OST_Floors)
                .WhereElementIsNotElementType();

            foreach (var elem in collector)
            {
                if (!(elem is Floor floor)) continue;

                var info = GetFloorElevationInfo(floor, _doc);
                results.Add(new FloorElevationEntry
                {
                    ElementId = floor.Id,
                    AbsoluteElevationFt = info.elevation,
                    IsFromLink = false,
                    SourceName = "Host",
                    LevelName = info.levelName
                });
            }

            return results;
        }

        public List<FloorElevationEntry> CollectLinkFloors()
        {
            var results = new List<FloorElevationEntry>();

            var linkInstances = new FilteredElementCollector(_doc, _view.Id)
                .OfClass(typeof(RevitLinkInstance))
                .Cast<RevitLinkInstance>();

            foreach (var linkInst in linkInstances)
            {
                Document linkDoc = linkInst.GetLinkDocument();
                if (linkDoc == null) continue;

                Transform transform = linkInst.GetTotalTransform();
                string linkName = linkDoc.Title;

                var linkCollector = new FilteredElementCollector(linkDoc)
                    .OfCategory(BuiltInCategory.OST_Floors)
                    .WhereElementIsNotElementType();

                foreach (var elem in linkCollector)
                {
                    if (!(elem is Floor floorLink)) continue;

                    var info = GetFloorElevationInfo(floorLink, linkDoc);

                    // Transform to Host coordinate space
                    XYZ localPoint = new XYZ(0, 0, info.elevation);
                    XYZ worldPoint = transform.OfPoint(localPoint);

                    // Get BoundingBox in link space, then transform to host
                    BoundingBoxXYZ bb = floorLink.get_BoundingBox(null);

                    results.Add(new FloorElevationEntry
                    {
                        ElementId = floorLink.Id,
                        LinkInstanceId = linkInst.Id,
                        AbsoluteElevationFt = worldPoint.Z,
                        IsFromLink = true,
                        SourceName = linkName,
                        LevelName = info.levelName,
                        BoundingBox = bb,
                        LinkTransform = transform
                    });
                }
            }

            return results;
        }

        /// <summary>
        /// Host: per-element overrides.
        /// Link: DirectShape overlays — colored thin boxes at floor positions.
        /// </summary>
        public string ApplyColorOverrides(List<FloorElevationEntry> allEntries)
        {
            if (allEntries == null || allEntries.Count == 0)
                return "Không tìm thấy sàn nào.";

            double minElev = allEntries.Min(e => e.AbsoluteElevationFt);
            double maxElev = allEntries.Max(e => e.AbsoluteElevationFt);

            ElementId solidFillId = GetSolidFillPatternId();
            if (solidFillId == ElementId.InvalidElementId)
                return "Lỗi: Không tìm thấy Solid Fill Pattern.";

            var hostEntries = allEntries.Where(e => !e.IsFromLink).ToList();
            var linkEntries = allEntries.Where(e => e.IsFromLink).ToList();

            int hostColorized = 0;
            int linkOverlaysCreated = 0;

            using (var trans = new Transaction(_doc, "Colorize Floors by Elevation"))
            {
                trans.Start();

                // ── A. Host floors: per-element overrides ──
                foreach (var entry in hostEntries)
                {
                    Color color = MapElevationToColor(entry.AbsoluteElevationFt, minElev, maxElev);
                    var ogs = CreateOverrideSettings(solidFillId, color);
                    _view.SetElementOverrides(entry.ElementId, ogs);
                    hostColorized++;
                }

                // ── B. Link floors: DirectShape overlays ──
                foreach (var entry in linkEntries)
                {
                    if (entry.BoundingBox == null) continue;

                    Color color = MapElevationToColor(entry.AbsoluteElevationFt, minElev, maxElev);

                    DirectShape overlay = CreateOverlayBox(entry, color, solidFillId);
                    if (overlay != null)
                        linkOverlaysCreated++;
                }

                trans.Commit();
            }

            return BuildReport(hostEntries, linkEntries, minElev, maxElev,
                hostColorized, linkOverlaysCreated);
        }

        /// <summary>
        /// Reset: xóa host overrides + tất cả DirectShape overlays.
        /// </summary>
        public string ClearAllOverrides()
        {
            int hostReset = 0;
            int overlaysDeleted = 0;

            using (var trans = new Transaction(_doc, "Reset Floor Elevation Colors"))
            {
                trans.Start();

                // Reset host floors
                var hostFloors = new FilteredElementCollector(_doc, _view.Id)
                    .OfCategory(BuiltInCategory.OST_Floors)
                    .WhereElementIsNotElementType();

                foreach (var floor in hostFloors)
                {
                    _view.SetElementOverrides(floor.Id, new OverrideGraphicSettings());
                    hostReset++;
                }

                // Delete DirectShape overlays
                var overlays = new FilteredElementCollector(_doc)
                    .OfClass(typeof(DirectShape))
                    .Where(ds => ds.Name.StartsWith(OverlayPrefix))
                    .Select(ds => ds.Id)
                    .ToList();

                foreach (var id in overlays)
                {
                    _doc.Delete(id);
                    overlaysDeleted++;
                }

                trans.Commit();
            }

            return $"Đã reset {hostReset} sàn Host và xóa {overlaysDeleted} overlay DirectShapes.\nNhấn lại để tô màu.";
        }

        // ============================================================
        // DirectShape overlay creation
        // ============================================================

        /// <summary>
        /// Tạo DirectShape box mỏng (10mm) tại vị trí sàn Link, đã transform sang Host space.
        /// Gán màu thông qua MaterialElement + SetElementOverrides.
        /// </summary>
        private DirectShape CreateOverlayBox(FloorElevationEntry entry, Color color, ElementId solidFillId)
        {
            try
            {
                BoundingBoxXYZ bb = entry.BoundingBox;
                Transform transform = entry.LinkTransform;

                // Transform BoundingBox corners to Host space
                XYZ minPt = transform.OfPoint(bb.Min);
                XYZ maxPt = transform.OfPoint(bb.Max);

                // Ensure min < max after transform (rotation can swap them)
                double xMin = Math.Min(minPt.X, maxPt.X);
                double xMax = Math.Max(minPt.X, maxPt.X);
                double yMin = Math.Min(minPt.Y, maxPt.Y);
                double yMax = Math.Max(minPt.Y, maxPt.Y);

                // Z: use the absolute elevation, create a thin slab (10mm = ~0.033 ft)
                double zBase = entry.AbsoluteElevationFt;
                double thickness = 0.033; // ~10mm

                // Skip if box is too small
                if ((xMax - xMin) < 0.1 || (yMax - yMin) < 0.1) return null;

                // Create solid box
                XYZ p0 = new XYZ(xMin, yMin, zBase);
                XYZ p1 = new XYZ(xMax, yMin, zBase);
                XYZ p2 = new XYZ(xMax, yMax, zBase);
                XYZ p3 = new XYZ(xMin, yMax, zBase);

                CurveLoop profile = new CurveLoop();
                profile.Append(Line.CreateBound(p0, p1));
                profile.Append(Line.CreateBound(p1, p2));
                profile.Append(Line.CreateBound(p2, p3));
                profile.Append(Line.CreateBound(p3, p0));

                SolidOptions opts = new SolidOptions(ElementId.InvalidElementId, ElementId.InvalidElementId);
                Solid solid = GeometryCreationUtilities.CreateExtrusionGeometry(
                    new List<CurveLoop> { profile },
                    XYZ.BasisZ,
                    thickness,
                    opts);

                // Create DirectShape in OST_GenericModel category
                DirectShape ds = DirectShape.CreateElement(_doc,
                    new ElementId(BuiltInCategory.OST_GenericModel));

                ds.SetShape(new GeometryObject[] { solid });
                ds.Name = $"{OverlayPrefix}_{entry.SourceName}_{FeetToMeter(zBase):F1}m";

                // Apply color override via view overrides
                var ogs = CreateOverrideSettings(solidFillId, color);
                ogs.SetSurfaceTransparency(30); // Semi-transparent to see through
                _view.SetElementOverrides(ds.Id, ogs);

                return ds;
            }
            catch
            {
                return null; // Skip individual failures silently
            }
        }

        // ============================================================
        // Private helpers
        // ============================================================

        private OverrideGraphicSettings CreateOverrideSettings(ElementId solidFillId, Color color)
        {
            var ogs = new OverrideGraphicSettings();
            ogs.SetSurfaceForegroundPatternId(solidFillId);
            ogs.SetSurfaceForegroundPatternColor(color);
            ogs.SetCutForegroundPatternId(solidFillId);
            ogs.SetCutForegroundPatternColor(color);
            return ogs;
        }

        private (double elevation, string levelName) GetFloorElevationInfo(Floor floor, Document doc)
        {
            ElementId levelId = floor.LevelId;
            Level level = doc.GetElement(levelId) as Level;
            string levelName = level?.Name ?? "Unknown";
            double levelElevation = level?.ProjectElevation ?? 0;

            Parameter offsetParam = floor.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM);
            double offset = (offsetParam != null && offsetParam.HasValue) ? offsetParam.AsDouble() : 0;

            return (levelElevation + offset, levelName);
        }

        private ElementId GetSolidFillPatternId()
        {
            var solidFill = new FilteredElementCollector(_doc)
                .OfClass(typeof(FillPatternElement))
                .Cast<FillPatternElement>()
                .FirstOrDefault(x => x.GetFillPattern().IsSolidFill);

            return solidFill?.Id ?? ElementId.InvalidElementId;
        }

        private Color MapElevationToColor(double current, double min, double max)
        {
            double range = max - min;
            if (range < 0.001) return new Color(0, 200, 0);

            double t = Math.Max(0, Math.Min(1, (current - min) / range));

            byte r = 0, g = 0, b = 0;
            if (t <= 0.5)
            {
                double factor = t * 2;
                b = (byte)(255 * (1 - factor));
                g = (byte)(255 * factor);
            }
            else
            {
                double factor = (t - 0.5) * 2;
                g = (byte)(255 * (1 - factor));
                r = (byte)(255 * factor);
            }

            return new Color(r, g, b);
        }

        private double FeetToMeter(double feet) => feet * 0.3048;

        private string BuildReport(
            List<FloorElevationEntry> hostEntries,
            List<FloorElevationEntry> linkEntries,
            double minElev, double maxElev,
            int hostColorized, int linkOverlaysCreated)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Tô màu hoàn tất!");
            sb.AppendLine();
            sb.AppendLine("Tổng quan:");
            sb.AppendLine($"  Host: {hostEntries.Count} sàn (tô trực tiếp: {hostColorized})");
            sb.AppendLine($"  Link: {linkEntries.Count} sàn (overlay: {linkOverlaysCreated})");
            sb.AppendLine($"  Tổng: {hostEntries.Count + linkEntries.Count}");
            sb.AppendLine();
            sb.AppendLine($"Cao độ: {FeetToMeter(minElev):F3} m  →  {FeetToMeter(maxElev):F3} m");
            sb.AppendLine("Heatmap: Xanh=Thấp | Lục=Giữa | Đỏ=Cao");
            sb.AppendLine();

            // Chi tiết theo cao độ
            var elevGroups = hostEntries.Concat(linkEntries)
                .GroupBy(e => Math.Round(e.AbsoluteElevationFt, 2))
                .OrderBy(g => g.Key);

            sb.AppendLine("Chi tiết theo cao độ:");
            foreach (var group in elevGroups)
            {
                int hc = group.Count(e => !e.IsFromLink);
                int lc = group.Count(e => e.IsFromLink);
                string detail = hc > 0 && lc > 0
                    ? $"{hc}H+{lc}L" : hc > 0 ? $"{hc}H" : $"{lc}L";
                sb.AppendLine($"  {FeetToMeter(group.Key):F3}m : {group.Count()} ({detail})");
            }

            sb.AppendLine();
            sb.AppendLine("Link floors dùng DirectShape overlay (bán trong suốt).");
            sb.AppendLine("Nhấn lại nút để reset (Ctrl+Z cũng hoạt động).");

            return sb.ToString();
        }
    }

    public class FloorElevationEntry
    {
        public ElementId ElementId { get; set; }
        public ElementId LinkInstanceId { get; set; }
        public double AbsoluteElevationFt { get; set; }
        public bool IsFromLink { get; set; }
        public string SourceName { get; set; }
        public string LevelName { get; set; }
        public BoundingBoxXYZ BoundingBox { get; set; }
        public Transform LinkTransform { get; set; }
    }
}
