using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace RBC.Revit.Services
{
    /// <summary>
    /// Service tạo Shaft Opening từ CurveLoop
    /// Level logic: sàn thấp nhất/cao nhất với offset ±500mm
    /// </summary>
    public class ShaftOpeningCreatorService
    {
        private readonly Document _doc;
        
        // Offset ±500mm = ~1.64 feet
        private const double LEVEL_OFFSET = 1.64;

        public ShaftOpeningCreatorService(Document doc)
        {
            _doc = doc;
        }

        #region Public Methods

        /// <summary>
        /// Tạo Shaft Opening từ CurveLoop
        /// </summary>
        /// <param name="profile">Biên dạng lỗ mở</param>
        /// <param name="baseLevel">Level đáy (null = tự động tìm)</param>
        /// <param name="topLevel">Level đỉnh (null = tự động tìm)</param>
        /// <returns>Opening đã tạo hoặc null nếu thất bại</returns>
        public Opening CreateShaftOpening(CurveLoop profile, Level baseLevel = null, Level topLevel = null)
        {
            if (profile == null) return null;

            try
            {
                // Tự động xác định levels nếu không được chỉ định
                if (baseLevel == null || topLevel == null)
                {
                    var (autoBaseLevel, autoTopLevel) = GetFloorLevelRange();
                    baseLevel = baseLevel ?? autoBaseLevel;
                    topLevel = topLevel ?? autoTopLevel;
                }

                if (baseLevel == null || topLevel == null) return null;

                // Chuyển CurveLoop thành CurveArray
                CurveArray curveArray = ConvertToCurveArray(profile);
                if (curveArray == null || curveArray.Size == 0) return null;

                // Tạo Shaft Opening
                Opening opening = _doc.Create.NewOpening(baseLevel, topLevel, curveArray);

                if (opening != null)
                {
                    // Thiết lập offset
                    SetOpeningOffset(opening, -LEVEL_OFFSET, LEVEL_OFFSET);
                }

                return opening;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error creating Shaft Opening: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Tạo nhiều Shaft Openings trong một transaction
        /// </summary>
        public List<Opening> CreateShaftOpenings(List<CurveLoop> profiles)
        {
            var result = new List<Opening>();
            
            var (baseLevel, topLevel) = GetFloorLevelRange();
            if (baseLevel == null || topLevel == null) return result;

            foreach (var profile in profiles)
            {
                var opening = CreateShaftOpening(profile, baseLevel, topLevel);
                if (opening != null)
                    result.Add(opening);
            }

            return result;
        }

        #endregion

        #region Level Management

        /// <summary>
        /// Lấy phạm vi Level từ sàn thấp nhất đến cao nhất
        /// </summary>
        public (Level BaseLevel, Level TopLevel) GetFloorLevelRange()
        {
            var floors = new FilteredElementCollector(_doc)
                .OfCategory(BuiltInCategory.OST_Floors)
                .WhereElementIsNotElementType()
                .OfType<Floor>()
                .ToList();

            if (floors.Count == 0) return (null, null);

            // Tìm elevation thấp nhất và cao nhất của sàn
            double minElevation = double.MaxValue;
            double maxElevation = double.MinValue;

            foreach (var floor in floors)
            {
                var bbox = floor.get_BoundingBox(null);
                if (bbox == null) continue;

                if (bbox.Min.Z < minElevation) minElevation = bbox.Min.Z;
                if (bbox.Max.Z > maxElevation) maxElevation = bbox.Max.Z;
            }

            if (minElevation == double.MaxValue || maxElevation == double.MinValue)
                return (null, null);

            // Tìm Level gần nhất với các elevation
            Level baseLevel = FindNearestLevel(minElevation);
            Level topLevel = FindNearestLevel(maxElevation);

            // Đảm bảo base < top
            if (baseLevel != null && topLevel != null)
            {
                double baseElev = baseLevel.ProjectElevation;
                double topElev = topLevel.ProjectElevation;
                
                if (baseElev > topElev)
                {
                    var temp = baseLevel;
                    baseLevel = topLevel;
                    topLevel = temp;
                }
            }

            return (baseLevel, topLevel);
        }

        /// <summary>
        /// Tìm Level gần nhất với elevation cho trước
        /// </summary>
        private Level FindNearestLevel(double elevation)
        {
            var levels = new FilteredElementCollector(_doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => l.ProjectElevation)
                .ToList();

            if (levels.Count == 0) return null;

            Level nearest = levels[0];
            double minDist = Math.Abs(levels[0].ProjectElevation - elevation);

            foreach (var level in levels)
            {
                double dist = Math.Abs(level.ProjectElevation - elevation);
                if (dist < minDist)
                {
                    minDist = dist;
                    nearest = level;
                }
            }

            return nearest;
        }

        #endregion

        #region Utility Methods

        /// <summary>
        /// Chuyển CurveLoop thành CurveArray
        /// </summary>
        private CurveArray ConvertToCurveArray(CurveLoop loop)
        {
            CurveArray array = new CurveArray();
            foreach (Curve curve in loop)
            {
                array.Append(curve);
            }
            return array;
        }

        /// <summary>
        /// Thiết lập offset cho Opening
        /// </summary>
        private void SetOpeningOffset(Opening opening, double baseOffset, double topOffset)
        {
            try
            {
                // Base Offset
                var baseOffsetParam = opening.get_Parameter(BuiltInParameter.WALL_BASE_OFFSET);
                if (baseOffsetParam != null && !baseOffsetParam.IsReadOnly)
                {
                    baseOffsetParam.Set(baseOffset);
                }

                // Top Offset
                var topOffsetParam = opening.get_Parameter(BuiltInParameter.WALL_TOP_OFFSET);
                if (topOffsetParam != null && !topOffsetParam.IsReadOnly)
                {
                    topOffsetParam.Set(topOffset);
                }
            }
            catch { }
        }

        #endregion
    }
}
