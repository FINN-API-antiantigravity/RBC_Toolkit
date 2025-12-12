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

        // --- PROPERTIES (Khai báo đầy đủ để tránh lỗi) ---
        public ObservableCollection<LayerItem> BeamLayers { get; set; }
        public ObservableCollection<LayerItem> TextLayers { get; set; }

        // [QUAN TRỌNG] Biến này thiếu sẽ gây lỗi build
        public ObservableCollection<BeamAuditResult> ErrorReport { get; set; }

        public ObservableCollection<ToleranceSetting> ToleranceOptions { get; set; }

        private ToleranceSetting _selectedTolerance;
        public ToleranceSetting SelectedTolerance
        {
            get => _selectedTolerance;
            set { _selectedTolerance = value; OnPropertyChanged(); }
        }

        private BeamAuditResult _selectedResult;
        public BeamAuditResult SelectedResult
        {
            get => _selectedResult;
            set
            {
                _selectedResult = value;
                OnPropertyChanged();
                // Kích hoạt Zoom khi chọn dòng
                if (_selectedResult != null) _zoomAction?.Invoke(_selectedResult.ElementId);
            }
        }

        public ICommand RunAuditCommand { get; }
        public ICommand FixErrorsCommand { get; }

        // --- CONSTRUCTOR ---
        public AuditorViewModel(IAuditorService service, Action<string> zoomAction, Action runAuditAction, Action runFixAction)
        {
            _service = service;
            _zoomAction = zoomAction;
            _runAuditAction = runAuditAction;
            _runFixAction = runFixAction;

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

            LoadData();

            // Gán Command
            RunAuditCommand = new RelayCommand<object>(p => true, p => _runAuditAction?.Invoke());
            FixErrorsCommand = new RelayCommand<object>(p => true, p => _runFixAction?.Invoke());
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
}