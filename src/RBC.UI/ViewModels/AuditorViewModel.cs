using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using System.Windows;
using System.IO;
using System.Text;
using RBC.Core.Interfaces;
using RBC.Core.Features.Auditor.Models;
using RBC.Core.Mvvm;

namespace RBC.UI.ViewModels
{
    public class AuditorViewModel : BaseViewModel
    {
        private readonly IAuditorService _service;

        // Delegate để gọi các hành động bên Revit
        private readonly Action<string> _zoomAction;
        private readonly Action _runAuditAction;
        private readonly Action _runFixAction;
        private readonly Action _locateAction;
        private bool _skipZoom; // Tránh zoom khi Locate từ Revit

        // --- PROPERTIES (Khai báo đầy đủ để tránh lỗi) ---
        public ObservableCollection<LayerItem> BeamLayers { get; set; }
        public ObservableCollection<LayerItem> TextLayers { get; set; }

        // [QUAN TRỌNG] Biến này thiếu sẽ gây lỗi build
        public ObservableCollection<BeamAuditResult> ErrorReport { get; set; }

        public ObservableCollection<ToleranceSetting> ToleranceOptions { get; set; }
        public ObservableCollection<CadUnitSetting> CadUnitOptions { get; set; }

        private ToleranceSetting _selectedTolerance;
        public ToleranceSetting SelectedTolerance
        {
            get => _selectedTolerance;
            set { _selectedTolerance = value; OnPropertyChanged(); }
        }

        private CadUnitSetting _selectedCadUnit;
        public CadUnitSetting SelectedCadUnit
        {
            get => _selectedCadUnit;
            set { _selectedCadUnit = value; OnPropertyChanged(); }
        }

        private BeamAuditResult _selectedResult;
        public BeamAuditResult SelectedResult
        {
            get => _selectedResult;
            set
            {
                _selectedResult = value;
                OnPropertyChanged();
                // Kích hoạt Zoom khi chọn dòng (trừ khi đang Locate)
                if (_selectedResult != null && !_skipZoom) _zoomAction?.Invoke(_selectedResult.ElementId);
                _skipZoom = false;
            }
        }

        // --- SUMMARY COUNTS (Hiển thị trực tiếp trên UI) ---
        private int _totalCount;
        public int TotalCount { get => _totalCount; set { _totalCount = value; OnPropertyChanged(); } }

        private int _passCount;
        public int PassCount { get => _passCount; set { _passCount = value; OnPropertyChanged(); } }

        private int _failSizeCount;
        public int FailSizeCount { get => _failSizeCount; set { _failSizeCount = value; OnPropertyChanged(); } }

        private int _failPosCount;
        public int FailPosCount { get => _failPosCount; set { _failPosCount = value; OnPropertyChanged(); } }

        private int _noDataCount;
        public int NoDataCount { get => _noDataCount; set { _noDataCount = value; OnPropertyChanged(); } }

        public ICommand RunAuditCommand { get; }
        public ICommand FixErrorsCommand { get; }
        public ICommand ResetCommand { get; }
        public ICommand LocateCommand { get; }

        // --- CONSTRUCTOR ---
        public AuditorViewModel(IAuditorService service, Action<string> zoomAction, Action runAuditAction, Action runFixAction, Action locateAction)
        {
            _service = service;
            _zoomAction = zoomAction;
            _runAuditAction = runAuditAction;
            _runFixAction = runFixAction;
            _locateAction = locateAction;

            // Khởi tạo các list
            BeamLayers = new ObservableCollection<LayerItem>();
            TextLayers = new ObservableCollection<LayerItem>();
            ErrorReport = new ObservableCollection<BeamAuditResult>();

            ToleranceOptions = new ObservableCollection<ToleranceSetting>
            {
                new ToleranceSetting { DisplayName = "5 mm (Default)", ValueInFeet = 5.0 / 304.8 },
                new ToleranceSetting { DisplayName = "10 mm", ValueInFeet = 10.0 / 304.8 },
                new ToleranceSetting { DisplayName = "Exact (0 mm)", ValueInFeet = 0 }
            };
            SelectedTolerance = ToleranceOptions[0];

            // Khởi tạo options đơn vị CAD
            CadUnitOptions = new ObservableCollection<CadUnitSetting>
            {
                new CadUnitSetting { DisplayName = "mm (Mặc định)", Multiplier = 1.0 },
                new CadUnitSetting { DisplayName = "cm", Multiplier = 10.0 },
                new CadUnitSetting { DisplayName = "m", Multiplier = 1000.0 }
            };
            SelectedCadUnit = CadUnitOptions[0];

            LoadData();

            // Gán Command
            RunAuditCommand = new RelayCommand<object>(p => true, p => _runAuditAction?.Invoke());
            FixErrorsCommand = new RelayCommand<object>(p => true, p => _runFixAction?.Invoke());
            ResetCommand = new RelayCommand<object>(p => true, p => _runAuditAction?.Invoke());
            LocateCommand = new RelayCommand<object>(p => true, p => _locateAction?.Invoke());
        }

        // --- HELPER METHODS ---
        private void LoadData()
        {
            var lines = _service.GetExplodedLineStyles();
            var texts = _service.GetVisibleTextTypes();

            BeamLayers.Clear();
            foreach (var n in lines) BeamLayers.Add(new LayerItem { Name = n, IsSelected = false });

            TextLayers.Clear();
            foreach (var n in texts) TextLayers.Add(new LayerItem { Name = n, IsSelected = false });
        }

        // Các hàm getter để Handler lấy dữ liệu
        public List<string> GetSelectedLines() => BeamLayers.Where(x => x.IsSelected).Select(x => x.Name).ToList();
        public List<string> GetSelectedTexts() => TextLayers.Where(x => x.IsSelected).Select(x => x.Name).ToList();
        public double GetTolerance() => SelectedTolerance.ValueInFeet;
        public double GetCadUnitMultiplier() => SelectedCadUnit.Multiplier;

        /// <summary>
        /// Tìm dầm theo ElementId trong bảng kết quả và scroll tới đó.
        /// Gọi từ LocateHandler khi user chọn dầm trên Revit.
        /// </summary>
        public void LocateElement(string elementId)
        {
            var match = ErrorReport.FirstOrDefault(x => x.ElementId == elementId);
            if (match != null)
            {
                _skipZoom = true;
                SelectedResult = match;
            }
            else
            {
                MessageBox.Show($"Dầm {elementId} không có trong bảng kết quả.\nHãy chạy Kiểm tra trước.", "RBC Auditor");
            }
        }

        public void UpdateSummary()
        {
            TotalCount = ErrorReport.Count;
            PassCount = ErrorReport.Count(x => x.Status == "Blue");
            FailSizeCount = ErrorReport.Count(x => x.Status == "Red");
            FailPosCount = ErrorReport.Count(x => x.Status == "Yellow");
            NoDataCount = ErrorReport.Count(x => x.Status == "Cyan");
        }

        public void ExportReport(List<BeamAuditResult> results)
        {
            try
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), $"RBC_Report_{DateTime.Now:yyyyMMddHHmmss}.csv");
                using (StreamWriter sw = new StreamWriter(path, false, Encoding.UTF8))
                {
                    sw.WriteLine("ID,Trang Thai,CAD,Revit");
                    foreach (var r in results)
                        sw.WriteLine($"{r.ElementId},{r.Status},\"{r.CadInfo}\",\"{r.RevitInfo}\"");
                }
                System.Diagnostics.Process.Start(path);
            }
            catch { }
        }
    }

    public class ToleranceSetting
    {
        public string DisplayName { get; set; }
        public double ValueInFeet { get; set; }
    }

    public class CadUnitSetting
    {
        public string DisplayName { get; set; }
        public double Multiplier { get; set; } // Hệ số nhân để quy về mm
    }
}