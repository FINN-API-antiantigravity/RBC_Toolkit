// RBC_LinkToHostConverter UI - ViewModel V1.0
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace RBC.UI.ViewModels
{
    public class LinkToHostConverterViewModel : INotifyPropertyChanged
    {
        private readonly Action _closeAction;

        #region Enums

        public enum ConvertMode
        {
            WindowSelection,  // Quét chọn
            ActiveView,       // Tất cả trong View
            AllWithCategory   // Tất cả + lọc Category
        }

        #endregion

        #region Data Classes

        public class LinkInfo
        {
            public string Name { get; set; }
            public string Id { get; set; }
            public string DisplayName => Name;
        }

        public class CategoryItem : INotifyPropertyChanged
        {
            public string Name { get; set; }
            public int Count { get; set; }
            public object CategoryIdObj { get; set; }

            private bool _isChecked = true;
            public bool IsChecked
            {
                get => _isChecked;
                set { _isChecked = value; OnPropertyChanged(); }
            }

            public string DisplayName => $"{Name} ({Count})";

            public event PropertyChangedEventHandler PropertyChanged;
            protected void OnPropertyChanged([CallerMemberName] string name = null)
                => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        #endregion

        #region Properties

        private ConvertMode _selectedMode = ConvertMode.WindowSelection;
        public ConvertMode SelectedMode
        {
            get => _selectedMode;
            set
            {
                _selectedMode = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsWindowSelection));
                OnPropertyChanged(nameof(IsActiveView));
                OnPropertyChanged(nameof(IsAllWithCategory));
                OnPropertyChanged(nameof(IsCategoryListVisible));
            }
        }

        public bool IsWindowSelection
        {
            get => _selectedMode == ConvertMode.WindowSelection;
            set { if (value) SelectedMode = ConvertMode.WindowSelection; }
        }

        public bool IsActiveView
        {
            get => _selectedMode == ConvertMode.ActiveView;
            set { if (value) SelectedMode = ConvertMode.ActiveView; }
        }

        public bool IsAllWithCategory
        {
            get => _selectedMode == ConvertMode.AllWithCategory;
            set { if (value) SelectedMode = ConvertMode.AllWithCategory; }
        }

        public bool IsCategoryListVisible => _selectedMode == ConvertMode.AllWithCategory;

        // Link selection
        public ObservableCollection<LinkInfo> AvailableLinks { get; set; } = new ObservableCollection<LinkInfo>();

        private LinkInfo _selectedLink;
        public LinkInfo SelectedLink
        {
            get => _selectedLink;
            set { _selectedLink = value; OnPropertyChanged(); }
        }

        // Category list (Mode 3)
        public ObservableCollection<CategoryItem> Categories { get; set; } = new ObservableCollection<CategoryItem>();

        private string _statusText = "Sẵn sàng";
        public string StatusText
        {
            get => _statusText;
            set { _statusText = value; OnPropertyChanged(); }
        }

        // Result
        public bool IsConfirmed { get; private set; } = false;

        public List<object> SelectedCategoryIds =>
            Categories.Where(c => c.IsChecked).Select(c => c.CategoryIdObj).ToList();

        #endregion

        #region Commands

        public ICommand ConfirmCommand { get; }
        public ICommand CancelCommand { get; }
        public ICommand SelectAllCommand { get; }
        public ICommand DeselectAllCommand { get; }
        public ICommand LoadCategoriesCommand { get; }

        #endregion

        #region Constructor

        public LinkToHostConverterViewModel(Action closeAction)
        {
            _closeAction = closeAction;
            ConfirmCommand = new RelayCommand(ExecuteConfirm, CanExecuteConfirm);
            CancelCommand = new RelayCommand(ExecuteCancel);
            SelectAllCommand = new RelayCommand(() => SetAllCategories(true));
            DeselectAllCommand = new RelayCommand(() => SetAllCategories(false));
        }

        #endregion

        #region Methods

        public void AddLink(string id, string name)
        {
            AvailableLinks.Add(new LinkInfo { Id = id, Name = name });
        }

        public void LoadCategories(List<Tuple<string, object, int>> categoryData)
        {
            Categories.Clear();
            foreach (var item in categoryData.OrderBy(c => c.Item1))
            {
                Categories.Add(new CategoryItem
                {
                    Name = item.Item1,
                    CategoryIdObj = item.Item2,
                    Count = item.Item3,
                    IsChecked = true
                });
            }
            StatusText = $"Tìm thấy {Categories.Count} category ({Categories.Sum(c => c.Count)} đối tượng)";
        }

        private void SetAllCategories(bool check)
        {
            foreach (var cat in Categories)
                cat.IsChecked = check;
        }

        private bool CanExecuteConfirm()
        {
            return SelectedLink != null;
        }

        private void ExecuteConfirm()
        {
            if (SelectedLink == null) return;
            IsConfirmed = true;
            _closeAction?.Invoke();
        }

        private void ExecuteCancel()
        {
            IsConfirmed = false;
            _closeAction?.Invoke();
        }

        #endregion

        #region INotifyPropertyChanged

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        #endregion
    }
}
