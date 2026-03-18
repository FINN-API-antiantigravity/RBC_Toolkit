using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Input;
using RBC.Core.Models;
using RBC.Core.Mvvm;

namespace RBC.UI.ViewModels
{
    /// <summary>
    /// ViewModel cho giao diện Batch Reload.
    /// Quản lý danh sách links và các commands.
    /// </summary>
    public class BatchReloadViewModel : BaseViewModel
    {
        // Action để trigger External Event
        private readonly Action<bool> _raiseReloadEvent; // bool = ReloadSelectedOnly

        /// <summary>
        /// Danh sách tất cả các links
        /// </summary>
        public ObservableCollection<LinkModel> Links { get; set; }

        #region Statistics Properties

        public int TotalCount => Links?.Count ?? 0;
        public int RevitCount => Links?.Count(l => l.Type == LinkType.Revit) ?? 0;
        public int CADCount => Links?.Count(l => l.Type == LinkType.CAD) ?? 0;
        public int SelectedCount => Links?.Count(l => l.IsSelected) ?? 0;
        public int SuccessCount => Links?.Count(l => l.OperationStatus == OperationResult.Success) ?? 0;
        public int FailedCount => Links?.Count(l => l.OperationStatus == OperationResult.Failed) ?? 0;
        public int PendingCount => Links?.Count(l => l.OperationStatus == OperationResult.Pending) ?? 0;

        #endregion

        #region Filter Properties

        private bool _showRevitLinks = true;
        public bool ShowRevitLinks
        {
            get => _showRevitLinks;
            set
            {
                if (SetProperty(ref _showRevitLinks, value))
                    OnPropertyChanged(nameof(FilteredLinks));
            }
        }

        private bool _showCADLinks = true;
        public bool ShowCADLinks
        {
            get => _showCADLinks;
            set
            {
                if (SetProperty(ref _showCADLinks, value))
                    OnPropertyChanged(nameof(FilteredLinks));
            }
        }

        /// <summary>
        /// Danh sách links đã được lọc theo loại - trả về mảng (DataGrid có thể edit)
        /// </summary>
        public List<LinkModel> FilteredLinks
        {
            get
            {
                if (Links == null) return new List<LinkModel>();

                return Links.Where(l =>
                    (ShowRevitLinks && l.Type == LinkType.Revit) ||
                    (ShowCADLinks && l.Type == LinkType.CAD) ||
                    l.Type == LinkType.IFC).ToList();
            }
        }

        #endregion

        #region Commands

        public ICommand ReloadAllCommand { get; }
        public ICommand ReloadSelectedCommand { get; }
        public ICommand SelectAllCommand { get; }
        public ICommand DeselectAllCommand { get; }
        public ICommand ExportLogCommand { get; }
        public ICommand RefreshCommand { get; }

        #endregion

        #region Status

        private bool _isProcessing;
        public bool IsProcessing
        {
            get => _isProcessing;
            set
            {
                SetProperty(ref _isProcessing, value);
                OnPropertyChanged(nameof(CanReload));
            }
        }

        public bool CanReload => !IsProcessing && TotalCount > 0;

        private string _statusMessage = "Sẵn sàng";
        public string StatusMessage
        {
            get => _statusMessage;
            set => SetProperty(ref _statusMessage, value);
        }

        #endregion

        // Action để đóng window
        private readonly Action _closeAction;

        // Action để refresh data
        private Action _refreshAction;

        public BatchReloadViewModel(Action<bool> raiseReloadEvent, Action closeAction = null)
        {
            _raiseReloadEvent = raiseReloadEvent;
            _closeAction = closeAction;
            Links = new ObservableCollection<LinkModel>();

            // Khởi tạo Commands
            ReloadAllCommand = new RelayCommand<object>(
                p => CanReload,
                p => ExecuteReloadAll()
            );

            ReloadSelectedCommand = new RelayCommand<object>(
                p => CanReload && SelectedCount > 0,
                p => ExecuteReloadSelected()
            );

            SelectAllCommand = new RelayCommand<object>(
                p => TotalCount > 0,
                p => SelectAll()
            );

            DeselectAllCommand = new RelayCommand<object>(
                p => TotalCount > 0,
                p => DeselectAll()
            );

            ExportLogCommand = new RelayCommand<object>(
                p => TotalCount > 0,
                p => ExportLog()
            );

            RefreshCommand = new RelayCommand<object>(
                p => !IsProcessing,
                p => _refreshAction?.Invoke()
            );
        }

        /// <summary>
        /// Thiết lập action để refresh dữ liệu
        /// </summary>
        public void SetRefreshAction(Action refreshAction)
        {
            _refreshAction = refreshAction;
        }

        /// <summary>
        /// Load danh sách links vào ViewModel
        /// </summary>
        public void LoadLinks(List<LinkModel> links)
        {
            Links.Clear();
            foreach (var link in links)
            {
                Links.Add(link);
            }
            RefreshStatistics();
            StatusMessage = $"Đã tải {TotalCount} links ({RevitCount} Revit, {CADCount} CAD)";
        }

        /// <summary>
        /// Cập nhật thống kê sau khi reload
        /// </summary>
        public void RefreshStatistics()
        {
            OnPropertyChanged(nameof(TotalCount));
            OnPropertyChanged(nameof(RevitCount));
            OnPropertyChanged(nameof(CADCount));
            OnPropertyChanged(nameof(SelectedCount));
            OnPropertyChanged(nameof(SuccessCount));
            OnPropertyChanged(nameof(FailedCount));
            OnPropertyChanged(nameof(PendingCount));
            OnPropertyChanged(nameof(FilteredLinks));
            OnPropertyChanged(nameof(CanReload));
        }

        /// <summary>
        /// Reset trạng thái tất cả links về Pending
        /// </summary>
        public void ResetAllStatus()
        {
            foreach (var link in Links)
            {
                link.OperationStatus = OperationResult.Pending;
                link.Message = string.Empty;
            }
            RefreshStatistics();
        }

        #region Command Implementations

        private void ExecuteReloadAll()
        {
            IsProcessing = true;
            StatusMessage = "Đang reload tất cả links...";
            ResetAllStatus();
            _raiseReloadEvent?.Invoke(false); // false = reload all
        }

        private void ExecuteReloadSelected()
        {
            IsProcessing = true;
            StatusMessage = $"Đang reload {SelectedCount} links đã chọn...";
            
            // Reset chỉ các link được chọn
            foreach (var link in Links.Where(l => l.IsSelected))
            {
                link.OperationStatus = OperationResult.Pending;
                link.Message = string.Empty;
            }
            
            _raiseReloadEvent?.Invoke(true); // true = reload selected only
        }

        private void SelectAll()
        {
            foreach (var link in FilteredLinks)
            {
                link.IsSelected = true;
            }
            OnPropertyChanged(nameof(SelectedCount));
        }

        private void DeselectAll()
        {
            foreach (var link in FilteredLinks)
            {
                link.IsSelected = false;
            }
            OnPropertyChanged(nameof(SelectedCount));
        }

        /// <summary>
        /// Callback khi reload hoàn tất
        /// </summary>
        public void OnReloadFinished()
        {
            IsProcessing = false;
            RefreshStatistics();
            StatusMessage = $"Hoàn tất: {SuccessCount} thành công, {FailedCount} thất bại";
        }

        private void ExportLog()
        {
            try
            {
                string fileName = $"RBC_LinkReload_{DateTime.Now:yyyyMMdd_HHmmss}.csv";
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), fileName);

                using (StreamWriter sw = new StreamWriter(path, false, Encoding.UTF8))
                {
                    // Header
                    sw.WriteLine("Loại,Tên,Đường dẫn,Trạng thái ban đầu,Kết quả,Ghi chú");

                    // Data
                    foreach (var link in Links)
                    {
                        sw.WriteLine($"{link.TypeDisplay},\"{link.LinkName}\",\"{link.SavedPath}\",{link.CurrentStatus},{link.OperationStatus},\"{link.Message}\"");
                    }
                }

                // Mở file vừa tạo
                System.Diagnostics.Process.Start(path);
                StatusMessage = $"Đã xuất báo cáo: {fileName}";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Lỗi xuất báo cáo: {ex.Message}";
            }
        }

        #endregion
    }
}
