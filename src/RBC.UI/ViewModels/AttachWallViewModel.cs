using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows.Data;
using System.Windows.Input;
using RBC.Core.ViewModels;

namespace RBC.UI.ViewModels
{
    public class AttachWallViewModel : ViewModelBase
    {
        // Data Sources
        private List<WallTypeItemViewModel> _allData;
        private List<WallTypeItemViewModel> _selectionData;

        private string _searchText;
        private bool _isLoading;
        private int _currentProgress;
        private int _maxProgress = 100;
        private string _statusMessage;

        // Scope Control
        private bool _isScopeEntireView;
        private bool _isScopeSelection;
        private bool _hasSelection;

        private readonly Action<List<WallTypeItemViewModel>> _runAction;

        public Action CloseAction { get; set; }
        public ObservableCollection<WallTypeItemViewModel> WallGroups { get; set; }
        public ICollectionView WallGroupsView { get; private set; }

        // --- PROPERTIES ---
        public bool IsScopeEntireView
        {
            get => _isScopeEntireView;
            set
            {
                if (_isScopeEntireView != value)
                {
                    _isScopeEntireView = value;
                    OnPropertyChanged();
                    if (value) RefreshData(_allData);
                }
            }
        }

        public bool IsScopeSelection
        {
            get => _isScopeSelection;
            set
            {
                if (_isScopeSelection != value)
                {
                    _isScopeSelection = value;
                    OnPropertyChanged();
                    if (value) RefreshData(_selectionData);
                }
            }
        }

        // Biến này quyết định nút "Current Selection" có sáng hay không
        public bool HasSelection
        {
            get => _hasSelection;
            set { _hasSelection = value; OnPropertyChanged(); }
        }

        public string SearchText
        {
            get => _searchText;
            set
            {
                if (_searchText != value)
                {
                    _searchText = value;
                    OnPropertyChanged();
                    WallGroupsView.Refresh();
                }
            }
        }

        public bool IsLoading
        {
            get => _isLoading;
            set { if (_isLoading != value) { _isLoading = value; OnPropertyChanged(); CommandManager.InvalidateRequerySuggested(); } }
        }

        public string StatusMessage
        {
            get => _statusMessage;
            set { _statusMessage = value; OnPropertyChanged(); }
        }

        public int CurrentProgress
        {
            get => _currentProgress;
            set { _currentProgress = value; OnPropertyChanged(); OnPropertyChanged(nameof(ProgressText)); }
        }

        public int MaxProgress
        {
            get => _maxProgress;
            set { _maxProgress = value; OnPropertyChanged(); OnPropertyChanged(nameof(ProgressText)); }
        }

        public string ProgressText => MaxProgress > 0 ? $"{CurrentProgress}/{MaxProgress} tường" : "";

        public ICommand RunCommand { get; }
        public ICommand SelectAllCommand { get; }
        public ICommand SelectNoneCommand { get; }

        // --- CONSTRUCTOR ---
        public AttachWallViewModel(List<WallTypeItemViewModel> allData, List<WallTypeItemViewModel> selectionData, Action<List<WallTypeItemViewModel>> onRun)
        {
            _runAction = onRun;
            _allData = allData;
            _selectionData = selectionData;

            // Kiểm tra Selection đầu vào
            HasSelection = (_selectionData != null && _selectionData.Count > 0);

            WallGroups = new ObservableCollection<WallTypeItemViewModel>();
            WallGroupsView = CollectionViewSource.GetDefaultView(WallGroups);
            WallGroupsView.Filter = FilterWalls;

            // Logic mặc định: Có chọn trước thì ưu tiên Selection, không thì chọn View
            if (HasSelection)
            {
                IsScopeSelection = true;
                IsScopeEntireView = false;
                RefreshData(_selectionData);
            }
            else
            {
                IsScopeSelection = false;
                IsScopeEntireView = true;
                RefreshData(_allData);
            }

            // Commands
            RunCommand = new LocalRelayCommand<object>(ExecuteRun, CanExecuteRun);

            // [NEW] Logic cho nút All / None
            SelectAllCommand = new LocalRelayCommand<object>(p => SetSelection(true));
            SelectNoneCommand = new LocalRelayCommand<object>(p => SetSelection(false));
        }

        private void RefreshData(List<WallTypeItemViewModel> source)
        {
            WallGroups.Clear();
            if (source != null)
            {
                foreach (var item in source) WallGroups.Add(item);
            }
            StatusMessage = $"Hiển thị {WallGroups.Count} nhóm tường.";
        }

        private void SetSelection(bool isSelected)
        {
            foreach (var item in WallGroups) item.IsSelected = isSelected;
        }

        public void UpdateProgress(int current, int total)
        {
            CurrentProgress = current;
            MaxProgress = total;
            StatusMessage = $"Đang xử lý: {current}/{total} tường...";
        }

        private void ExecuteRun(object obj)
        {
            var selectedItems = WallGroups.Where(x => x.IsSelected).ToList();
            if (!selectedItems.Any())
            {
                StatusMessage = "Chưa chọn loại tường nào!";
                return;
            }
            IsLoading = true;
            StatusMessage = "Đang xử lý...";
            _runAction?.Invoke(selectedItems);
        }

        private bool CanExecuteRun(object obj) => !IsLoading;

        private bool FilterWalls(object item)
        {
            if (string.IsNullOrEmpty(SearchText)) return true;
            return item is WallTypeItemViewModel wall && wall.TypeName != null &&
                   wall.TypeName.IndexOf(SearchText, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    // Class Helper (để chạy Command)
    public class LocalRelayCommand<T> : ICommand
    {
        private readonly Action<T> _execute;
        private readonly Predicate<T> _canExecute;
        public LocalRelayCommand(Action<T> execute, Predicate<T> canExecute = null) { _execute = execute; _canExecute = canExecute; }
        public bool CanExecute(object parameter) => _canExecute == null || _canExecute((T)parameter);
        public void Execute(object parameter) => _execute((T)parameter);
        public event EventHandler CanExecuteChanged { add { CommandManager.RequerySuggested += value; } remove { CommandManager.RequerySuggested -= value; } }
    }
}