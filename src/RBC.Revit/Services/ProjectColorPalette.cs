using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;

namespace RBC.Revit.Services
{
    /// <summary>
    /// Bảng màu deterministic cho Tab Coloring.
    /// 12 màu Material Design - high contrast, dễ phân biệt.
    /// Gán màu theo alphabet order → cùng project luôn cùng màu.
    /// </summary>
    public static class ProjectColorPalette
    {
        /// <summary>Cached brushes — tạo 1 lần, frozen, dùng mãi</summary>
        private static readonly SolidColorBrush[] _brushes;
        private static readonly SolidColorBrush[] _foregrounds;

        // Palette: 12 màu Material Design 600-700, curated for max distinction
        private static readonly string[] _hexColors = new[]
        {
            "#00897B", // Teal
            "#E64A19", // Deep Orange
            "#3949AB", // Indigo
            "#FFB300", // Amber
            "#8E24AA", // Purple
            "#7CB342", // Light Green
            "#D81B60", // Pink
            "#00ACC1", // Cyan
            "#6D4C41", // Brown
            "#1E88E5", // Blue
            "#E53935", // Red
            "#43A047", // Green
        };

        static ProjectColorPalette()
        {
            _brushes = new SolidColorBrush[_hexColors.Length];
            _foregrounds = new SolidColorBrush[_hexColors.Length];

            for (int i = 0; i < _hexColors.Length; i++)
            {
                var color = (Color)ColorConverter.ConvertFromString(_hexColors[i]);
                var bg = new SolidColorBrush(color);
                bg.Freeze(); // Frozen = thread-safe + performance
                _brushes[i] = bg;

                // Foreground: trắng nếu nền tối, đen nếu nền sáng
                var fg = new SolidColorBrush(GetContrastColor(color));
                fg.Freeze();
                _foregrounds[i] = fg;
            }
        }

        /// <summary>Tổng số màu trong palette</summary>
        public static int Count => _brushes.Length;

        /// <summary>
        /// Lấy brush background cho project theo index trong danh sách sorted.
        /// </summary>
        public static SolidColorBrush GetBrush(int projectIndex)
        {
            return _brushes[projectIndex % _brushes.Length];
        }

        /// <summary>
        /// Lấy foreground contrast cho project theo index.
        /// </summary>
        public static SolidColorBrush GetForeground(int projectIndex)
        {
            return _foregrounds[projectIndex % _foregrounds.Length];
        }

        /// <summary>
        /// Tính index cho project name từ danh sách sorted unique names.
        /// Sort alphabetically → cùng project luôn cùng index → cùng màu.
        /// </summary>
        public static int GetProjectIndex(string projectName, IList<string> sortedUniqueNames)
        {
            int idx = sortedUniqueNames.IndexOf(projectName);
            return idx >= 0 ? idx : 0;
        }

        /// <summary>
        /// Trả về White nếu background tối, Black nếu background sáng.
        /// Dùng relative luminance formula (W3C).
        /// </summary>
        private static Color GetContrastColor(Color bg)
        {
            // Relative luminance: 0.299*R + 0.587*G + 0.114*B
            double luminance = (0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B) / 255.0;
            return luminance > 0.5 ? Colors.Black : Colors.White;
        }
    }
}
