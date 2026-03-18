using System;
using System.Collections.Generic;

namespace RBC.Core.Models
{
    /// <summary>
    /// Model chứa thông tin về clash giữa sàn và obstacle (cột/dầm)
    /// </summary>
    public class FloorClashInfo
    {
        /// <summary>
        /// ID của sàn bị clash
        /// </summary>
        public int FloorId { get; set; }

        /// <summary>
        /// Tên/Mark của sàn
        /// </summary>
        public string FloorName { get; set; }

        /// <summary>
        /// ID của obstacle (cột/dầm)
        /// </summary>
        public int ObstacleId { get; set; }

        /// <summary>
        /// Loại obstacle: "Column" hoặc "Beam"
        /// </summary>
        public string ObstacleType { get; set; }

        /// <summary>
        /// Tên/Family của obstacle
        /// </summary>
        public string ObstacleName { get; set; }

        /// <summary>
        /// Được chọn để xử lý
        /// </summary>
        public bool IsSelected { get; set; } = true;

        /// <summary>
        /// Tầng chứa clash
        /// </summary>
        public string LevelName { get; set; }
    }

    /// <summary>
    /// Kết quả xử lý Floor Void Cutter
    /// </summary>
    public class FloorVoidCutterResult
    {
        /// <summary>
        /// Thành công hay không
        /// </summary>
        public bool Success { get; set; }

        /// <summary>
        /// Thông báo kết quả
        /// </summary>
        public string Message { get; set; }

        /// <summary>
        /// Số sàn đã xử lý
        /// </summary>
        public int FloorsProcessed { get; set; }

        /// <summary>
        /// Số void đã tạo
        /// </summary>
        public int VoidsCreated { get; set; }

        /// <summary>
        /// Số clash đã cắt thành công
        /// </summary>
        public int ClashesCut { get; set; }

        /// <summary>
        /// Số clash bị lỗi
        /// </summary>
        public int FailedClashes { get; set; }

        /// <summary>
        /// Danh sách lỗi chi tiết
        /// </summary>
        public List<string> Errors { get; set; } = new List<string>();

        /// <summary>
        /// ID của Family void đã tạo (để dễ quản lý/xoá sau này)
        /// </summary>
        public List<int> VoidFamilyIds { get; set; } = new List<int>();
    }
}
