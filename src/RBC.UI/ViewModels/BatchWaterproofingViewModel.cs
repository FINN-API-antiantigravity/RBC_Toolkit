using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using RBC.Core.Mvvm;

namespace RBC.UI.ViewModels
{
    /// <summary>
    /// ViewModel cho dialog chọn Category để vẽ chống thấm hàng loạt
    /// </summary>
    public class BatchWaterproofingViewModel : BaseViewModel
    {
        // Danh sách Category với checkbox
        public ObservableCollection<CategoryItem> Categories { get; set; }

        // Options
        private bool _createSideWaterproofing = true;
        public bool CreateSideWaterproofing
        {
            get => _createSideWaterproofing;
            set => SetProperty(ref _createSideWaterproofing, value);
        }

        private bool _createBottomWaterproofing = true;
        public bool CreateBottomWaterproofing
        {
            get => _createBottomWaterproofing;
            set => SetProperty(ref _createBottomWaterproofing, value);
        }

        // Dialog result
        public bool IsConfirmed { get; private set; }

        // Commands
        public ICommand ConfirmCommand { get; }
        public ICommand CancelCommand { get; }
        public ICommand SelectAllCommand { get; }
        public ICommand DeselectAllCommand { get; }

        // Action để đóng window
        private readonly System.Action _closeAction;

        public BatchWaterproofingViewModel(System.Action closeAction)
        {
            _closeAction = closeAction;
            Categories = new ObservableCollection<CategoryItem>();

            ConfirmCommand = new RelayCommand<object>(p => CanConfirm(), p => Confirm());
            CancelCommand = new RelayCommand<object>(p => true, p => Cancel());
            SelectAllCommand = new RelayCommand<object>(p => true, p => SelectAll());
            DeselectAllCommand = new RelayCommand<object>(p => true, p => DeselectAll());
        }

        /// <summary>
        /// Thêm danh sách categories từ elements đã chọn
        /// </summary>
        public void LoadCategories(System.Collections.Generic.Dictionary<string, int> categoryCount)
        {
            Categories.Clear();
            foreach (var kvp in categoryCount.OrderByDescending(x => x.Value))
            {
                Categories.Add(new CategoryItem
                {
                    CategoryName = kvp.Key,
                    ElementCount = kvp.Value,
                    IsSelected = true
                });
            }
        }

        /// <summary>
        /// Lấy danh sách category names được chọn
        /// </summary>
        public System.Collections.Generic.List<string> GetSelectedCategories()
        {
            return Categories.Where(c => c.IsSelected).Select(c => c.CategoryName).ToList();
        }

        private bool CanConfirm()
        {
            return Categories.Any(c => c.IsSelected) && 
                   (CreateSideWaterproofing || CreateBottomWaterproofing);
        }

        private void Confirm()
        {
            IsConfirmed = true;
            _closeAction?.Invoke();
        }

        private void Cancel()
        {
            IsConfirmed = false;
            _closeAction?.Invoke();
        }

        private void SelectAll()
        {
            foreach (var cat in Categories)
                cat.IsSelected = true;
        }

        private void DeselectAll()
        {
            foreach (var cat in Categories)
                cat.IsSelected = false;
        }
    }

    /// <summary>
    /// Model cho mỗi Category item trong danh sách
    /// </summary>
    public class CategoryItem : BaseViewModel
    {
        public string CategoryName { get; set; }
        public int ElementCount { get; set; }

        private bool _isSelected = true;
        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }

        // Hiển thị cho UI
        public string DisplayText => $"{CategoryName} ({ElementCount})";
    }
}
