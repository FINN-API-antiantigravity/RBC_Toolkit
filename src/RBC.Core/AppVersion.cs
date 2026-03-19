using System.Reflection;

namespace RBC.Core
{
    /// <summary>
    /// Quản lý phiên bản tập trung cho toàn bộ RBC Toolkit.
    /// Version được đọc từ AssemblyFileVersion tại RUNTIME 
    /// → Add-In Manager reload luôn nhận đúng phiên bản.
    /// </summary>
    public static class AppVersion
    {
        /// <summary>Phiên bản hiện tại (đọc từ assembly tại runtime)</summary>
        public static readonly string Current = GetVersionFromAssembly();

        /// <summary>Tên sản phẩm</summary>
        public const string Name = "RBC Toolkit";

        /// <summary>Tên đầy đủ kèm version — dùng cho Title Window và TaskDialog</summary>
        public static string FullName => $"{Name} v{Current}";

        /// <summary>Định dạng title cho Window: "Tên Tool — RBC Toolkit v1.0.0"</summary>
        public static string WindowTitle(string toolName) => $"{toolName} — {FullName}";

        private static string GetVersionFromAssembly()
        {
            try
            {
                // Đọc FileVersion từ assembly đang chạy (RBC.Core.dll)
                var asm = Assembly.GetExecutingAssembly();
                var attr = asm.GetCustomAttribute<AssemblyFileVersionAttribute>();
                if (attr != null) return attr.Version;
                // Fallback: AssemblyVersion
                return asm.GetName().Version?.ToString(3) ?? "1.5.2";
            }
            catch
            {
                return "1.5.2";
            }
        }
    }
}
