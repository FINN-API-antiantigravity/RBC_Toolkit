namespace RBC.Core.Models
{
    /// <summary>
    /// DTO chứa thông tin text trích xuất từ file CAD (DWG/DXF).
    /// Tọa độ lưu dưới dạng double[] để Core không phụ thuộc Revit API.
    /// </summary>
    public class CadTextInfo
    {
        /// <summary>Nội dung text thuần (đã strip MText formatting codes)</summary>
        public string Content { get; set; }

        /// <summary>Tên layer CAD chứa text</summary>
        public string LayerName { get; set; }

        /// <summary>Tọa độ điểm chèn trong không gian Revit (feet) — {X, Y, Z}</summary>
        public double[] Position { get; set; }

        /// <summary>Góc xoay (radians)</summary>
        public double Rotation { get; set; }

        /// <summary>Chiều cao text (feet)</summary>
        public double Height { get; set; }

        /// <summary>Loại entity gốc: "TEXT" / "MTEXT" / "ATTRIB"</summary>
        public string EntityType { get; set; }

        /// <summary>Tên font chữ gốc trong CAD (dùng để detect encoding TCVN3/VNI)</summary>
        public string FontName { get; set; }

        public override string ToString()
            => $"[{EntityType}] \"{Content}\" @ Layer:{LayerName}";
    }
}
