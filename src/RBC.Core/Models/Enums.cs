namespace RBC.Core.Models
{
    // Trạng thái kiểm tra dầm (Màu sắc hiển thị)
    public enum BeamAuditStatus
    {
        Pending,                // Chưa chạy
        WrongSize_Red,          // Sai kích thước (Màu Đỏ)
        Passed_To_Phase2,       // Đúng size, chờ check vị trí
        CorrectPosition_Blue,   // Đúng vị trí (Màu Xanh dương)
        WrongPosition_Yellow,   // Sai vị trí/Lệch tim (Màu Vàng)
        MissingLine_Cyan        // Dư dầm/Không thấy nét CAD (Màu Xanh lơ)
    }

    // Chế độ chọn đối tượng
    public enum PickMode
    {
        None,
        Line,   // Chọn Line CAD
        Text    // Chọn Text CAD
    }

    // Hướng của dầm (Ngang/Dọc/Xiên)
    public enum BeamVectorOrientation
    {
        Horizontal, // Ngang
        Vertical,   // Dọc
        Angled,     // Xiên
        Unknown     // Không rõ
    }
}