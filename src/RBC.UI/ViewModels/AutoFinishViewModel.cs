// RBC_AutoFinish - ViewModel V1.0
using System;
using System.Collections.ObjectModel;
using System.Windows.Input;
using RBC.Core.Mvvm;

namespace RBC.UI.ViewModels
{
    /// <summary>
    /// ViewModel cho dialog Auto-Finish
    /// Hỗ trợ tạo Ceiling, Wall, Floor hoàn thiện từ Pick Face
    /// </summary>
    public class AutoFinishViewModel : BaseViewModel
    {
        #region Enums

        /// <summary>
        /// Mode chính: Loại cấu kiện cần tạo
        /// </summary>
        public enum FinishMode
        {
            Ceiling,
            Wall,
            Floor
        }

        /// <summary>
        /// Sub-mode cho Ceiling
        /// </summary>
        public enum CeilingMode
        {
            AlignToFace,    // Trần trát (align trực tiếp vào face)
            LevelBased      // Trần thạch cao (Level + Offset)
        }

        #endregion

        #region Collections

        public ObservableCollection<TypeItem> CeilingTypes { get; set; }
        public ObservableCollection<TypeItem> WallTypes { get; set; }
        public ObservableCollection<TypeItem> FloorTypes { get; set; }
        public ObservableCollection<LevelItem> Levels { get; set; }

        #endregion

        #region Selected Items

        private TypeItem _selectedCeilingType;
        public TypeItem SelectedCeilingType
        {
            get => _selectedCeilingType;
            set => SetProperty(ref _selectedCeilingType, value);
        }

        private TypeItem _selectedWallType;
        public TypeItem SelectedWallType
        {
            get => _selectedWallType;
            set => SetProperty(ref _selectedWallType, value);
        }

        private TypeItem _selectedFloorType;
        public TypeItem SelectedFloorType
        {
            get => _selectedFloorType;
            set => SetProperty(ref _selectedFloorType, value);
        }

        private LevelItem _selectedLevel;
        public LevelItem SelectedLevel
        {
            get => _selectedLevel;
            set => SetProperty(ref _selectedLevel, value);
        }

        #endregion

        #region Mode Selection

        private FinishMode _selectedMode = FinishMode.Ceiling;
        public FinishMode SelectedMode
        {
            get => _selectedMode;
            set
            {
                if (SetProperty(ref _selectedMode, value))
                {
                    OnPropertyChanged(nameof(IsCeilingMode));
                    OnPropertyChanged(nameof(IsWallMode));
                    OnPropertyChanged(nameof(IsFloorMode));
                }
            }
        }

        private CeilingMode _selectedCeilingMode = CeilingMode.AlignToFace;
        public CeilingMode SelectedCeilingMode
        {
            get => _selectedCeilingMode;
            set
            {
                if (SetProperty(ref _selectedCeilingMode, value))
                {
                    OnPropertyChanged(nameof(IsAlignToFaceMode));
                    OnPropertyChanged(nameof(IsLevelBasedMode));
                }
            }
        }

        // Mode visibility helpers
        public bool IsCeilingMode => SelectedMode == FinishMode.Ceiling;
        public bool IsWallMode => SelectedMode == FinishMode.Wall;
        public bool IsFloorMode => SelectedMode == FinishMode.Floor;
        public bool IsAlignToFaceMode => SelectedCeilingMode == CeilingMode.AlignToFace;
        public bool IsLevelBasedMode => SelectedCeilingMode == CeilingMode.LevelBased;

        #endregion

        #region Settings

        private double _offsetFromLevel = 2700;
        public double OffsetFromLevel
        {
            get => _offsetFromLevel;
            set => SetProperty(ref _offsetFromLevel, value);
        }

        private bool _showDebugRays = false;
        public bool ShowDebugRays
        {
            get => _showDebugRays;
            set => SetProperty(ref _showDebugRays, value);
        }

        #endregion

        #region RBC Parameters

        private string _hamDeThap = "";
        public string HamDeThap
        {
            get => _hamDeThap;
            set => SetProperty(ref _hamDeThap, value);
        }

        private string _khuVuc = "";
        public string KhuVuc
        {
            get => _khuVuc;
            set => SetProperty(ref _khuVuc, value);
        }

        private string _viTri = "";
        public string ViTri
        {
            get => _viTri;
            set => SetProperty(ref _viTri, value);
        }

        private string _loaiPhong = "";
        public string LoaiPhong
        {
            get => _loaiPhong;
            set => SetProperty(ref _loaiPhong, value);
        }

        #endregion

        #region Dialog Result

        public bool IsConfirmed { get; private set; }

        #endregion

        #region Commands

        public ICommand StartCommand { get; }
        public ICommand CancelCommand { get; }
        public ICommand SetCeilingModeCommand { get; }
        public ICommand SetWallModeCommand { get; }
        public ICommand SetFloorModeCommand { get; }
        public ICommand SetAlignToFaceModeCommand { get; }
        public ICommand SetLevelBasedModeCommand { get; }

        #endregion

        private readonly Action _closeAction;

        public AutoFinishViewModel(Action closeAction)
        {
            _closeAction = closeAction;

            CeilingTypes = new ObservableCollection<TypeItem>();
            WallTypes = new ObservableCollection<TypeItem>();
            FloorTypes = new ObservableCollection<TypeItem>();
            Levels = new ObservableCollection<LevelItem>();

            StartCommand = new RelayCommand<object>(p => CanStart(), p => Start());
            CancelCommand = new RelayCommand<object>(p => true, p => Cancel());
            SetCeilingModeCommand = new RelayCommand<object>(p => true, p => SelectedMode = FinishMode.Ceiling);
            SetWallModeCommand = new RelayCommand<object>(p => true, p => SelectedMode = FinishMode.Wall);
            SetFloorModeCommand = new RelayCommand<object>(p => true, p => SelectedMode = FinishMode.Floor);
            SetAlignToFaceModeCommand = new RelayCommand<object>(p => true, p => SelectedCeilingMode = CeilingMode.AlignToFace);
            SetLevelBasedModeCommand = new RelayCommand<object>(p => true, p => SelectedCeilingMode = CeilingMode.LevelBased);
        }

        #region Add Methods

        public void AddCeilingType(string id, string name)
        {
            CeilingTypes.Add(new TypeItem { Id = id, Name = name });
        }

        public void AddWallType(string id, string name)
        {
            WallTypes.Add(new TypeItem { Id = id, Name = name });
        }

        public void AddFloorType(string id, string name)
        {
            FloorTypes.Add(new TypeItem { Id = id, Name = name });
        }

        public void AddLevel(string id, string name, double elevation)
        {
            Levels.Add(new LevelItem { Id = id, Name = name, Elevation = elevation });
        }

        #endregion

        #region Private Methods

        private bool CanStart()
        {
            switch (SelectedMode)
            {
                case FinishMode.Ceiling:
                    return SelectedCeilingType != null;
                case FinishMode.Wall:
                    return SelectedWallType != null && SelectedLevel != null;
                case FinishMode.Floor:
                    return SelectedFloorType != null && SelectedLevel != null;
                default:
                    return false;
            }
        }

        private void Start()
        {
            IsConfirmed = true;
            _closeAction?.Invoke();
        }

        private void Cancel()
        {
            IsConfirmed = false;
            _closeAction?.Invoke();
        }

        #endregion
    }

    #region Item Classes

    /// <summary>
    /// Item cho Type selection (Ceiling, Wall, Floor)
    /// </summary>
    public class TypeItem
    {
        public string Id { get; set; }
        public string Name { get; set; }
    }

    /// <summary>
    /// Item cho Level selection với Elevation
    /// </summary>
    public class LevelItem
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public double Elevation { get; set; }
    }

    #endregion
}
