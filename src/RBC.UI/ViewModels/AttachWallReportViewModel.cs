using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using RBC.Core.Models;
using RBC.Core.Mvvm;

namespace RBC.UI.ViewModels
{
    public class AttachWallReportViewModel : ViewModelBase
    {
        private WallAttachReport _selectedReport;
        private readonly Action<string> _zoomAction;

        // [NEW] Biến tiêu đề cửa sổ
        private string _windowTitle;
        public string WindowTitle
        {
            get => _windowTitle;
            set { _windowTitle = value; OnPropertyChanged(); }
        }

        public ObservableCollection<WallAttachReport> Reports { get; set; }
        public string Summary { get; set; }

        public WallAttachReport SelectedReport
        {
            get => _selectedReport;
            set
            {
                _selectedReport = value;
                OnPropertyChanged();
                if (_selectedReport != null && _zoomAction != null)
                {
                    _zoomAction.Invoke(_selectedReport.WallId);
                }
            }
        }

        public ICommand CloseCommand { get; }

        // [UPDATE] Constructor nhận thêm tham số 'version'
        public AttachWallReportViewModel(List<WallAttachReport> reports, Action<string> zoomAction, Action closeAction, string version)
        {
            _zoomAction = zoomAction;

            // Set tiêu đề kèm Version
            WindowTitle = $"RBC Report - Kết quả Attach [{version}]";

            Reports = new ObservableCollection<WallAttachReport>(reports);

            int success = reports.Count(x => x.Status == AttachStatus.Success);
            int error = reports.Count(x => x.Status == AttachStatus.Error || x.Status == AttachStatus.ComplexConflict);
            int skip = reports.Count(x => x.Status == AttachStatus.NoTargetFound);

            Summary = $"KẾT QUẢ: Thành công {success} | Lỗi {error} | Bỏ qua {skip}";

            CloseCommand = new RelayCommand<object>(p => true, p => closeAction?.Invoke());
        }
    }
}