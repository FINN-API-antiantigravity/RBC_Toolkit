using System.Collections.ObjectModel;
using System.Windows.Input;
using RBC.Core.Mvvm;

namespace RBC.UI.ViewModels
{
    public class FloorFromCadViewModel : BaseViewModel
    {
        // === Floor Types ===
        public ObservableCollection<FloorTypeItem> FloorTypes { get; set; }
        private FloorTypeItem _selectedFloorType;
        public FloorTypeItem SelectedFloorType
        {
            get => _selectedFloorType;
            set => SetProperty(ref _selectedFloorType, value);
        }

        // === Levels ===
        public ObservableCollection<FloorLevelItem> Levels { get; set; }
        private FloorLevelItem _selectedLevel;
        public FloorLevelItem SelectedLevel
        {
            get => _selectedLevel;
            set => SetProperty(ref _selectedLevel, value);
        }

        // === Properties ===
        private double _heightOffsetMm = 0;
        public double HeightOffsetMm
        {
            get => _heightOffsetMm;
            set => SetProperty(ref _heightOffsetMm, value);
        }

        public bool IsConfirmed { get; private set; }

        public ICommand StartCommand { get; }
        public ICommand CancelCommand { get; }

        private readonly System.Action _closeAction;

        public FloorFromCadViewModel(System.Action closeAction)
        {
            _closeAction = closeAction;
            FloorTypes = new ObservableCollection<FloorTypeItem>();
            Levels = new ObservableCollection<FloorLevelItem>();

            StartCommand = new RelayCommand<object>(p => SelectedFloorType != null && SelectedLevel != null, p => Start());
            CancelCommand = new RelayCommand<object>(p => true, p => Cancel());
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
    }

    public class FloorTypeItem
    {
        public int Id { get; set; }
        public string Name { get; set; }
    }

    public class FloorLevelItem
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public double Elevation { get; set; }
    }
}
