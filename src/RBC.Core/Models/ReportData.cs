namespace RBC.Core.Models
{
    // Một dòng kết quả trong bảng báo cáo lỗi
    public class AuditResultItem
    {
        public string ErrorType { get; set; }       // Cột "Lỗi"
        public long ElementIdVal { get; set; }      // Cột "ID Dầm"
        public string CadValue { get; set; }        // Cột "Thông tin CAD"
        public string RevitValue { get; set; }      // Cột "Thông tin Revit"

        // Hàm tạo nhanh dữ liệu
        public AuditResultItem(string type, long id, string cad, string rev)
        {
            ErrorType = type;
            ElementIdVal = id;
            CadValue = cad;
            RevitValue = rev;
        }
    }
}