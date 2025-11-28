using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using RBC.Core.Models;
using RBC.Core.Mvvm;

namespace RBC.UI.ViewModels
{
    public class AuditorViewModel : ViewModelBase
    {
        // Các biến lưu trữ dữ liệu
        public ObservableCollection<LayerItem> BeamLayers { get; set; }
        public ObservableCollection<LayerItem> TextLayers { get; set; }
        public ObservableCollection<ToleranceSetting> ToleranceOptions { get; set; }
        public ObservableCollection<AuditResultItem> ErrorReport { get; set; }

        private ToleranceSetting _selectedTolerance;
        public ToleranceSetting SelectedTolerance
        {
            get => _selectedTolerance;
            set { _selectedTolerance = value; OnPropertyChanged(); }
        }

        private bool _canFixErrors;
        public bool CanFixErrors
        {
            get => _canFixErrors;
            set { _canFixErrors = value; OnPropertyChanged(); }
        }

        // Các lệnh (Command) để nút bấm gọi tới
        public ICommand RunAuditCommand { get; }
        public ICommand FixErrorsCommand { get; }
        public ICommand PickLineLayerCommand { get; }
        public ICommand PickTextLayerCommand { get; }
        public ICommand ExportCommand { get; } // Tạm thời để trống logic export

        // Biến cờ để báo cho Revit biết người dùng muốn làm gì
        public bool WasRunClicked { get; private set; }
        public PickMode PickModeToRun { get; set; }
        public Action RequestClose { get; set; } // Hàm đóng cửa sổ

        // Constructor (Khởi tạo)
        public AuditorViewModel()
        {
            BeamLayers = new ObservableCollection<LayerItem>();
            TextLayers = new ObservableCollection<LayerItem>();
            ErrorReport = new ObservableCollection<AuditResultItem>();
            ToleranceOptions = new ObservableCollection<ToleranceSetting>();

            PopulateToleranceOptions();

            // Khởi tạo các lệnh
            RunAuditCommand = new RelayCommand<object>(_ => CanRunAudit(), _ => RunAudit());
            PickLineLayerCommand = new RelayCommand<object>(_ => true, _ => SetPickMode(PickMode.Line));
            PickTextLayerCommand = new RelayCommand<object>(_ => true, _ => SetPickMode(PickMode.Text));
            FixErrorsCommand = new RelayCommand<object>(_ => CanFixErrors, _ => FixErrors());
        }

        // Các hàm xử lý logic
        private void PopulateToleranceOptions()
        {
            ToleranceOptions.Add(new ToleranceSetting { DisplayName = "10 mm", ValueInFeet = 10.0 / 304.8 });
            ToleranceOptions.Add(new ToleranceSetting { DisplayName = "5 mm", ValueInFeet = 5.0 / 304.8 });
            ToleranceOptions.Add(new ToleranceSetting { DisplayName = "3 mm", ValueInFeet = 3.0 / 304.8 });
            ToleranceOptions.Add(new ToleranceSetting { DisplayName = "1 mm", ValueInFeet = 1.0 / 304.8 });
            ToleranceOptions.Add(new ToleranceSetting { DisplayName = "0 mm (Exact)", ValueInFeet = 0.0 });
            SelectedTolerance = ToleranceOptions.FirstOrDefault(t => t.DisplayName.StartsWith("5"));
        }

        private bool CanRunAudit()
        {
            return BeamLayers.Any(l => l.IsSelected) && TextLayers.Any(l => l.IsSelected);
        }

        private void RunAudit()
        {
            WasRunClicked = true;
            PickModeToRun = PickMode.None;
            RequestClose?.Invoke();
        }

        private void SetPickMode(PickMode mode)
        {
            WasRunClicked = false;
            PickModeToRun = mode;
            RequestClose?.Invoke();
        }

        private void FixErrors()
        {
            // Logic gọi External Event sửa lỗi sẽ được kích hoạt từ bên Revit
            // Ở đây chỉ cần đóng window và báo hiệu
            // (Sẽ bổ sung logic kích hoạt Event sau)
        }
    }

    // Class phụ cho Layer (để hiển thị Checkbox)
    public class LayerItem : ViewModelBase
    {
        public string Name { get; set; }
        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set { _isSelected = value; OnPropertyChanged(); }
        }
    }
}