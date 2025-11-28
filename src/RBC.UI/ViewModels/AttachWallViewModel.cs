using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows.Data;
using System.Windows.Input;
using RBC.Core.Mvvm;       // ViewModelBase
using RBC.Core.ViewModels; // WallTypeItemViewModel

namespace RBC.UI.ViewModels
{
    public class AttachWallViewModel : ViewModelBase
    {
        #region Private Fields
        private string _searchText;
        private bool _isLoading;
        private readonly Action<List<WallTypeItemViewModel>> _runAction;
        #endregion

        #region Public Properties
        public ObservableCollection<WallTypeItemViewModel> WallGroups { get; set; }
        public ICollectionView WallGroupsView { get; private set; }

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
            set
            {
                if (_isLoading != value)
                {
                    _isLoading = value;
                    OnPropertyChanged();
                }
            }
        }

        public ICommand RunCommand { get; }
        #endregion

        #region Constructor
        public AttachWallViewModel(List<WallTypeItemViewModel> initialData, Action<List<WallTypeItemViewModel>> onRun)
        {
            _runAction = onRun;
            WallGroups = new ObservableCollection<WallTypeItemViewModel>(initialData);

            // Cấu hình bộ lọc
            WallGroupsView = CollectionViewSource.GetDefaultView(WallGroups);
            WallGroupsView.Filter = FilterWalls;

            // --- GIẢI PHÁP CUỐI CÙNG ---
            // Sử dụng LocalRelayCommand tự định nghĩa bên dưới.
            // Đảm bảo 100% đúng chuẩn (Action trước, Predicate sau).
            RunCommand = new LocalRelayCommand<object>(ExecuteRun, CanExecuteRun);
        }
        #endregion

        #region Methods
        private void ExecuteRun(object obj)
        {
            var selectedItems = WallGroups.Where(x => x.IsSelected).ToList();

            if (selectedItems.Any())
            {
                IsLoading = true;
                _runAction?.Invoke(selectedItems);
                IsLoading = false;
            }
        }

        private bool CanExecuteRun(object obj)
        {
            return !IsLoading;
        }

        private bool FilterWalls(object item)
        {
            if (string.IsNullOrEmpty(SearchText)) return true;

            if (item is WallTypeItemViewModel wall)
            {
                return wall.TypeName != null &&
                       wall.TypeName.IndexOf(SearchText, StringComparison.OrdinalIgnoreCase) >= 0;
            }
            return false;
        }
        #endregion
    }

    // --- CLASS NỘI BỘ ĐỂ TRÁNH XUNG ĐỘT ---
    // Class này thay thế cho RelayCommand cũ, giúp ta kiểm soát hoàn toàn hàm tạo.
    public class LocalRelayCommand<T> : ICommand
    {
        private readonly Action<T> _execute;
        private readonly Predicate<T> _canExecute;

        public LocalRelayCommand(Action<T> execute, Predicate<T> canExecute = null)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute;
        }

        public bool CanExecute(object parameter)
        {
            return _canExecute == null || _canExecute((T)parameter);
        }

        public void Execute(object parameter)
        {
            _execute((T)parameter);
        }

        public event EventHandler CanExecuteChanged
        {
            add { CommandManager.RequerySuggested += value; }
            remove { CommandManager.RequerySuggested -= value; }
        }
    }
}