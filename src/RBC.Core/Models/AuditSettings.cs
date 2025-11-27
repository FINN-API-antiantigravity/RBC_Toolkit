using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace RBC.Core.Models
{
    // Class lưu trữ thông tin dung sai (Ví dụ: 5mm, 10mm)
    public class ToleranceSetting : INotifyPropertyChanged
    {
        public string DisplayName { get; set; } // Tên hiển thị (ví dụ: "5 mm")
        public double ValueInFeet { get; set; } // Giá trị quy đổi ra Feet để Revit hiểu

        // Phần này giúp giao diện tự cập nhật khi bạn chọn số khác
        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}