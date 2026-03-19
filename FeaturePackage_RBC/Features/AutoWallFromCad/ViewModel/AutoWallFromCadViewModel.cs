using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using RBC.Core.Models;

namespace RBC.UI.ViewModels
{
    public class AutoWallFromCadViewModel : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        private string _selectedBaseLevel;
        private double _baseOffsetMm;
        private string _selectedTopConstraint;
        private double _topOffsetMm;
        private double _unconnectedHeightMm = 3000;

        // === Level Options ===
        public ObservableCollection<string> LevelNames { get; set; }
        public ObservableCollection<string> TopConstraintOptions { get; set; }

        // === Properties ===
        public string SelectedBaseLevel
        {
            get => _selectedBaseLevel;
            set { _selectedBaseLevel = value; OnPropertyChanged(); }
        }

        public double BaseOffsetMm
        {
            get => _baseOffsetMm;
            set { _baseOffsetMm = value; OnPropertyChanged(); }
        }

        public string SelectedTopConstraint
        {
            get => _selectedTopConstraint;
            set { _selectedTopConstraint = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsUnconnected)); }
        }

        public double TopOffsetMm
        {
            get => _topOffsetMm;
            set { _topOffsetMm = value; OnPropertyChanged(); }
        }

        public double UnconnectedHeightMm
        {
            get => _unconnectedHeightMm;
            set { _unconnectedHeightMm = value; OnPropertyChanged(); }
        }

        public bool IsUnconnected => SelectedTopConstraint == "Unconnected";

        // === Wall Types ===
        public ObservableCollection<WallTypeOption> WallTypes { get; set; }

        public string SelectedCountText =>
            $"Đã chọn {WallTypes?.Count(w => w.IsSelected) ?? 0}/{WallTypes?.Count ?? 0} Wall Types";

        // === Shared Parameters ===
        public ObservableCollection<SharedParamEntry> SharedParameters { get; set; }
        public bool HasSharedParams => SharedParameters != null && SharedParameters.Count > 0;

        // === Constructor ===
        public AutoWallFromCadViewModel(
            List<string> levelNames,
            List<WallTypeOption> wallTypes,
            string defaultLevel,
            List<string> sharedParamNames = null)
        {
            LevelNames = new ObservableCollection<string>(levelNames ?? new List<string>());
            _selectedBaseLevel = defaultLevel ?? LevelNames.FirstOrDefault();

            var topOpts = new List<string> { "Unconnected" };
            topOpts.AddRange(levelNames ?? new List<string>());
            TopConstraintOptions = new ObservableCollection<string>(topOpts);
            _selectedTopConstraint = "Unconnected";

            WallTypes = new ObservableCollection<WallTypeOption>(wallTypes ?? new List<WallTypeOption>());

            // Shared parameters
            SharedParameters = new ObservableCollection<SharedParamEntry>();
            if (sharedParamNames != null)
            {
                foreach (var name in sharedParamNames)
                    SharedParameters.Add(new SharedParamEntry { ParamName = name, ParamValue = "" });
            }
        }

        // === Actions ===
        public void SelectAll()
        {
            foreach (var wt in WallTypes) wt.IsSelected = true;
            OnPropertyChanged(nameof(SelectedCountText));
        }

        public void DeselectAll()
        {
            foreach (var wt in WallTypes) wt.IsSelected = false;
            OnPropertyChanged(nameof(SelectedCountText));
        }

        public AutoWallSettings GetSettings(Dictionary<string, int> levelIdMap)
        {
            var s = new AutoWallSettings
            {
                BaseOffsetMm = BaseOffsetMm,
                TopOffsetMm = TopOffsetMm,
                UnconnectedHeightMm = UnconnectedHeightMm,
                TopLevelId = -1
            };

            if (levelIdMap.ContainsKey(SelectedBaseLevel))
                s.BaseLevelId = levelIdMap[SelectedBaseLevel];

            if (SelectedTopConstraint != "Unconnected" && levelIdMap.ContainsKey(SelectedTopConstraint))
                s.TopLevelId = levelIdMap[SelectedTopConstraint];

            return s;
        }

        public List<int> GetSelectedWallTypeIds()
        {
            return WallTypes.Where(w => w.IsSelected).Select(w => w.WallTypeId).ToList();
        }

        /// <summary>
        /// Lấy danh sách shared params có nhập value
        /// </summary>
        public Dictionary<string, string> GetSharedParamValues()
        {
            var result = new Dictionary<string, string>();
            if (SharedParameters != null)
            {
                foreach (var p in SharedParameters)
                {
                    if (!string.IsNullOrWhiteSpace(p.ParamValue))
                        result[p.ParamName] = p.ParamValue;
                }
            }
            return result;
        }

        protected void OnPropertyChanged([CallerMemberName] string name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    public class WallTypeOption : INotifyPropertyChanged
    {
        private bool _isSelected;
        public string TypeName { get; set; }
        public double WidthMm { get; set; }
        public int WallTypeId { get; set; }

        public bool IsSelected
        {
            get => _isSelected;
            set { if (_isSelected != value) { _isSelected = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected))); } }
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }

    /// <summary>
    /// Shared parameter name-value pair cho UI
    /// </summary>
    public class SharedParamEntry : INotifyPropertyChanged
    {
        private string _paramValue = "";
        public string ParamName { get; set; }

        public string ParamValue
        {
            get => _paramValue;
            set { _paramValue = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ParamValue))); }
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }
}
