using Autodesk.Revit.UI;
using RBC.Core;

namespace RBC.Revit.Utils
{
    /// <summary>
    /// Wrapper cho TaskDialog — tự động gắn version vào tiêu đề.
    /// Sử dụng class này thay vì TaskDialog.Show() trực tiếp.
    /// </summary>
    public static class RbcDialog
    {
        /// <summary>
        /// Hiển thị thông báo với version trong tiêu đề.
        /// VD: "Shaft từ CAD | RBC Toolkit v1.0.0"
        /// </summary>
        public static TaskDialogResult Show(string title, string message)
        {
            return TaskDialog.Show($"{title} | {AppVersion.FullName}", message);
        }

        /// <summary>
        /// Hiển thị thông báo với version, có nút tùy chọn.
        /// </summary>
        public static TaskDialogResult Show(string title, string message,
            TaskDialogCommonButtons buttons)
        {
            var dialog = new TaskDialog($"{title} | {AppVersion.FullName}")
            {
                MainContent = message,
                CommonButtons = buttons
            };
            return dialog.Show();
        }

        /// <summary>
        /// Hiển thị thông báo lỗi (có prefix ❌).
        /// </summary>
        public static void ShowError(string title, string message)
        {
            TaskDialog.Show($"❌ {title} | {AppVersion.FullName}", message);
        }

        /// <summary>
        /// Hiển thị thông báo thành công (có prefix ✅).
        /// </summary>
        public static void ShowSuccess(string title, string message)
        {
            TaskDialog.Show($"✅ {title} | {AppVersion.FullName}", message);
        }
    }
}
