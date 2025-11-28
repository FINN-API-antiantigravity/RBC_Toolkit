using System;

namespace RBC.Core.Models
{
    public enum AttachStatus
    {
        Success,            // Thành công (Offset != 0)
        NoTargetFound,      // Không tìm thấy dầm/sàn -> Reset về 0
        ComplexConflict,    // Có xung đột (giật cấp) nhưng đã xử lý theo luật 50%
        Error               // Lỗi API (Group, Pinned, Read-only...)
    }

    public class WallAttachReport
    {
        public string WallId { get; set; }
        public string WallType { get; set; }
        public string TargetInfo { get; set; } // Tên dầm/sàn hoặc ID
        public double OldOffset { get; set; }
        public double NewOffset { get; set; }
        public AttachStatus Status { get; set; }
        public string Note { get; set; } // Ghi chú chi tiết cho User

        // Helper để check có thay đổi không
        public bool HasChanged => Math.Abs(OldOffset - NewOffset) > 0.001;
    }
}