namespace RBC.Core
{
    /// <summary>
    /// Quản lý phiên bản tập trung cho toàn bộ RBC Toolkit.
    /// Cập nhật const Current mỗi khi thêm feature hoặc fix bug.
    /// </summary>
    public static class AppVersion
    {
        /// <summary>Phiên bản hiện tại (Semantic Versioning: MAJOR.MINOR.PATCH)</summary>
        public const string Current = "1.1.3";

        /// <summary>Tên sản phẩm</summary>
        public const string Name = "RBC Toolkit";

        /// <summary>Tên đầy đủ kèm version — dùng cho Title Window và TaskDialog</summary>
        public static string FullName => $"{Name} v{Current}";

        /// <summary>Định dạng title cho Window: "Tên Tool — RBC Toolkit v1.0.0"</summary>
        public static string WindowTitle(string toolName) => $"{toolName} — {FullName}";
    }
}
