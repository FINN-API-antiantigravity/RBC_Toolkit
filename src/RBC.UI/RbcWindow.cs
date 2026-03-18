using System.Windows;
using RBC.Core;

namespace RBC.UI
{
    /// <summary>
    /// Base Window cho tất cả Views trong RBC Toolkit.
    /// Tự động gắn version vào Title khi Window hiển thị.
    /// 
    /// Cách dùng cho View MỚI: kế thừa RbcWindow thay vì Window.
    /// Cách dùng cho View CŨ: gọi RbcWindow.ApplyVersion(this) trong constructor.
    /// </summary>
    public class RbcWindow : Window
    {
        public RbcWindow()
        {
            Loaded += (s, e) => ApplyVersion(this);
        }

        /// <summary>
        /// Gắn version vào Title của bất kỳ Window nào.
        /// Gọi sau InitializeComponent() trong constructor.
        /// VD: "Auto Wall from CAD" → "Auto Wall from CAD — RBC Toolkit v1.0.0"
        /// </summary>
        public static void ApplyVersion(Window window)
        {
            if (window.Title != null && !window.Title.Contains(AppVersion.Name))
            {
                window.Title = AppVersion.WindowTitle(window.Title);
            }
        }
    }
}
