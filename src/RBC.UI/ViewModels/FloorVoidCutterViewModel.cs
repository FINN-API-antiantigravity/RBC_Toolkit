using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using RBC.Core.Models;

namespace RBC.UI.ViewModels
{
    /// <summary>
    /// ViewModel cho dialog chọn clash để xử lý
    /// </summary>
    public class FloorVoidCutterViewModel : INotifyPropertyChanged
    {
        private readonly Action _closeAction;
        
        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>
        /// Danh sách clash hiển thị
        /// </summary>
        public ObservableCollection<FloorClashInfo> Clashes { get; set; }

        /// <summary>
        /// Số clash được chọn
        /// </summary>
        public int SelectedCount => Clashes?.Count(c => c.IsSelected) ?? 0;

        /// <summary>
        /// Tổng số clash
        /// </summary>
        public int TotalCount => Clashes?.Count ?? 0;

        /// <summary>
        /// Text hiển thị số lượng
        /// </summary>
        public string CountText => $"Đã chọn: {SelectedCount}/{TotalCount}";

        /// <summary>
        /// Số cột clash
        /// </summary>
        public int ColumnCount => Clashes?.Count(c => c.ObstacleType == "Column") ?? 0;

        /// <summary>
        /// Số dầm clash
        /// </summary>
        public int BeamCount => Clashes?.Count(c => c.ObstacleType == "Beam") ?? 0;

        /// <summary>
        /// Text thống kê
        /// </summary>
        public string StatsText => $"Cột: {ColumnCount} | Dầm: {BeamCount}";

        /// <summary>
        /// User đã xác nhận
        /// </summary>
        public bool IsConfirmed { get; private set; }

        public FloorVoidCutterViewModel(List<FloorClashInfo> clashes, Action closeAction)
        {
            _closeAction = closeAction;
            Clashes = new ObservableCollection<FloorClashInfo>(clashes ?? new List<FloorClashInfo>());

            // Đăng ký sự kiện thay đổi selection
            foreach (var clash in Clashes)
            {
                // Sử dụng PropertyChanged nếu FloorClashInfo implement INotifyPropertyChanged
                // Hoặc dùng command binding để update UI
            }
        }

        /// <summary>
        /// Chọn tất cả
        /// </summary>
        public void SelectAll()
        {
            foreach (var clash in Clashes)
            {
                clash.IsSelected = true;
            }
            OnPropertyChanged(nameof(SelectedCount));
            OnPropertyChanged(nameof(CountText));
        }

        /// <summary>
        /// Bỏ chọn tất cả
        /// </summary>
        public void DeselectAll()
        {
            foreach (var clash in Clashes)
            {
                clash.IsSelected = false;
            }
            OnPropertyChanged(nameof(SelectedCount));
            OnPropertyChanged(nameof(CountText));
        }

        /// <summary>
        /// Chỉ chọn cột
        /// </summary>
        public void SelectColumnsOnly()
        {
            foreach (var clash in Clashes)
            {
                clash.IsSelected = clash.ObstacleType == "Column";
            }
            OnPropertyChanged(nameof(SelectedCount));
            OnPropertyChanged(nameof(CountText));
        }

        /// <summary>
        /// Chỉ chọn dầm
        /// </summary>
        public void SelectBeamsOnly()
        {
            foreach (var clash in Clashes)
            {
                clash.IsSelected = clash.ObstacleType == "Beam";
            }
            OnPropertyChanged(nameof(SelectedCount));
            OnPropertyChanged(nameof(CountText));
        }

        /// <summary>
        /// Xác nhận và đóng dialog
        /// </summary>
        public void Confirm()
        {
            IsConfirmed = true;
            _closeAction?.Invoke();
        }

        /// <summary>
        /// Huỷ bỏ
        /// </summary>
        public void Cancel()
        {
            IsConfirmed = false;
            _closeAction?.Invoke();
        }

        /// <summary>
        /// Lấy danh sách clash đã chọn
        /// </summary>
        public List<FloorClashInfo> GetSelectedClashes()
        {
            return Clashes.Where(c => c.IsSelected).ToList();
        }

        /// <summary>
        /// Refresh UI khi selection thay đổi
        /// </summary>
        public void RefreshCounts()
        {
            OnPropertyChanged(nameof(SelectedCount));
            OnPropertyChanged(nameof(CountText));
        }

        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
