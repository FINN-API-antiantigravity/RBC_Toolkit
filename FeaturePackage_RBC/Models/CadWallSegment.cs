namespace RBC.Core.Models
{
    /// <summary>
    /// Một đoạn tường nhận diện từ hatch CAD
    /// Chứa 2 đường song song (exterior/interior) + bề dày đo được
    /// </summary>
    public class CadWallSegment
    {
        /// <summary>Số thứ tự</summary>
        public int Index { get; set; }

        /// <summary>Bề dày đo được (mm)</summary>
        public double ThicknessMm { get; set; }

        // === Tọa độ các đường (XYZ stored as double arrays để Core không cần reference Revit API) ===

        /// <summary>Exterior line - Start point (X, Y, Z)</summary>
        public double[] ExteriorStart { get; set; }

        /// <summary>Exterior line - End point (X, Y, Z)</summary>
        public double[] ExteriorEnd { get; set; }

        /// <summary>Interior line - Start point (X, Y, Z)</summary>
        public double[] InteriorStart { get; set; }

        /// <summary>Interior line - End point (X, Y, Z)</summary>
        public double[] InteriorEnd { get; set; }

        /// <summary>Tên Wall Type đã khớp (null = chưa khớp)</summary>
        public string MatchedWallTypeName { get; set; }

        /// <summary>Wall Type Id đã khớp (-1 = chưa khớp)</summary>
        public int MatchedWallTypeId { get; set; } = -1;

        /// <summary>Đã vẽ tường chưa</summary>
        public bool IsProcessed { get; set; }

        /// <summary>Lỗi khi vẽ (nếu có)</summary>
        public string ErrorMessage { get; set; }
    }
}
