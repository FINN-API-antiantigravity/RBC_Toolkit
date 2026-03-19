namespace RBC.Core.Models
{
    /// <summary>
    /// Thông số tường người dùng nhập từ UI (đơn vị mm, convert feet khi cần)
    /// </summary>
    public class AutoWallSettings
    {
        /// <summary>Base Constraint Level Id</summary>
        public int BaseLevelId { get; set; }

        /// <summary>Base Offset (mm)</summary>
        public double BaseOffsetMm { get; set; }

        /// <summary>Top Constraint Level Id (-1 = Unconnected)</summary>
        public int TopLevelId { get; set; } = -1;

        /// <summary>Top Offset (mm)</summary>
        public double TopOffsetMm { get; set; }

        /// <summary>Unconnected Height (mm)</summary>
        public double UnconnectedHeightMm { get; set; } = 3000;

        /// <summary>Convert mm → feet</summary>
        public double BaseOffsetFeet => BaseOffsetMm / 304.8;
        public double TopOffsetFeet => TopOffsetMm / 304.8;
        public double UnconnectedHeightFeet => UnconnectedHeightMm / 304.8;
    }
}
