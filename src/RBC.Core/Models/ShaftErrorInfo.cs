namespace RBC.Core.Models
{
    /// <summary>
    /// Thông tin lỗi khi tạo Shaft Opening
    /// </summary>
    public class ShaftErrorInfo
    {
        /// <summary>Số thứ tự lỗi</summary>
        public int Index { get; set; }

        /// <summary>Nội dung lỗi (ví dụ: "Can't make cut-out")</summary>
        public string ErrorMessage { get; set; }

        /// <summary>Danh sách ID element liên quan (Floor, Sketch, Shaft Opening)</summary>
        public System.Collections.Generic.List<long> FailingElementIds { get; set; }

        /// <summary>Text mô tả các element liên quan</summary>
        public string ElementInfo { get; set; }

        public ShaftErrorInfo()
        {
            FailingElementIds = new System.Collections.Generic.List<long>();
        }
    }
}
