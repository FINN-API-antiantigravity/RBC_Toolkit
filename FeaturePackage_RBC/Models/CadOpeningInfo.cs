using System;
using System.Collections.Generic;

namespace RBC.Core.Models
{
    /// <summary>
    /// Data model lưu thông tin lỗ mở từ CAD link
    /// </summary>
    public class CadOpeningInfo
    {
        /// <summary>
        /// Danh sách các điểm tạo thành đường bao khép kín (theo thứ tự)
        /// </summary>
        public List<Tuple<double, double, double>> BoundaryPoints { get; set; } = new List<Tuple<double, double, double>>();

        /// <summary>
        /// Tâm lỗ mở (từ dấu X)
        /// </summary>
        public Tuple<double, double, double> CenterPoint { get; set; }

        /// <summary>
        /// Element ID của sàn chứa lỗ mở này
        /// </summary>
        public int FloorId { get; set; }

        /// <summary>
        /// Đã có lỗ mở tại vị trí này chưa
        /// </summary>
        public bool HasExistingOpening { get; set; }

        /// <summary>
        /// Lỗ mở hợp lệ (có boundary + marker)
        /// </summary>
        public bool IsValid { get; set; }

        /// <summary>
        /// Thông báo lỗi nếu có
        /// </summary>
        public string ErrorMessage { get; set; }

        /// <summary>
        /// Diện tích lỗ mở (sq feet)
        /// </summary>
        public double Area { get; set; }
    }
}
