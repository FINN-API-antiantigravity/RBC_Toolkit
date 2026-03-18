using System.Collections.ObjectModel;
using System.Windows.Input;
using RBC.Core.Mvvm;

namespace RBC.UI.ViewModels
{
    /// <summary>
    /// ViewModel cho dialog Pick Face Waterproofing
    /// </summary>
    public class PickFaceWaterproofingViewModel : BaseViewModel
    {
        // Danh sách WallTypes
        public ObservableCollection<WallTypeItem> WallTypes { get; set; }

        private WallTypeItem _selectedWallType;
        public WallTypeItem SelectedWallType
        {
            get => _selectedWallType;
            set => SetProperty(ref _selectedWallType, value);
        }

        // Chiều cao mặc định (mm)
        private double _defaultHeight = 1000;
        public double DefaultHeight
        {
            get => _defaultHeight;
            set => SetProperty(ref _defaultHeight, value);
        }

        // Sử dụng chiều cao của mặt được chọn
        private bool _useSelectedFaceHeight = true;
        public bool UseSelectedFaceHeight
        {
            get => _useSelectedFaceHeight;
            set => SetProperty(ref _useSelectedFaceHeight, value);
        }

        // Dialog result
        public bool IsConfirmed { get; private set; }

        // Commands
        public ICommand StartCommand { get; }
        public ICommand CancelCommand { get; }

        // Action để đóng window
        private readonly System.Action _closeAction;

        public PickFaceWaterproofingViewModel(System.Action closeAction)
        {
            _closeAction = closeAction;
            WallTypes = new ObservableCollection<WallTypeItem>();

            StartCommand = new RelayCommand<object>(p => SelectedWallType != null, p => Start());
            CancelCommand = new RelayCommand<object>(p => true, p => Cancel());
        }

        /// <summary>
        /// Thêm WallType vào danh sách
        /// </summary>
        public void AddWallType(string id, string name)
        {
            WallTypes.Add(new WallTypeItem { Id = id, Name = name });
        }

        /// <summary>
        /// Chọn WallType theo tên
        /// </summary>
        public void SelectWallTypeByName(string name)
        {
            foreach (var wt in WallTypes)
            {
                if (wt.Name == name)
                {
                    SelectedWallType = wt;
                    return;
                }
            }
            // Chọn cái đầu tiên nếu không tìm thấy
            if (WallTypes.Count > 0)
                SelectedWallType = WallTypes[0];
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

    /// <summary>
    /// Model cho WallType item
    /// </summary>
    public class WallTypeItem
    {
        public string Id { get; set; }
        public string Name { get; set; }
    }
}
