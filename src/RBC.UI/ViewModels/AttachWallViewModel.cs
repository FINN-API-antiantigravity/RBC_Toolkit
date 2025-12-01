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
        private string _searchText;
        private bool _isLoading;
        private readonly Action<List<WallTypeItemViewModel>> _runAction;

        // Action để đóng cửa sổ (View sẽ gán hàm Close vào đây)
        public Action CloseAction { get; set; }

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

        public AttachWallViewModel(List<WallTypeItemViewModel> initialData, Action<List<WallTypeItemViewModel>> onRun)
        {
            _runAction = onRun;
            WallGroups = new ObservableCollection<WallTypeItemViewModel>(initialData);
            WallGroupsView = CollectionViewSource.GetDefaultView(WallGroups);
            WallGroupsView.Filter = FilterWalls;
            RunCommand = new LocalRelayCommand<object>(ExecuteRun, CanExecuteRun);
        }

        private void ExecuteRun(object obj)
        {
            var selectedItems = WallGroups.Where(x => x.IsSelected).ToList();

            if (selectedItems.Any())
            {
                IsLoading = true;

                // Chạy logic Revit
                _runAction?.Invoke(selectedItems);

                IsLoading = false;

                // --- TỰ ĐỘNG ĐÓNG UI SAU KHI CHẠY XONG ---
                CloseAction?.Invoke();
            }
        }

        private bool CanExecuteRun(object obj) => !IsLoading;

        private bool FilterWalls(object item)
        {
            if (string.IsNullOrEmpty(SearchText)) return true;
            return item is WallTypeItemViewModel wall && wall.TypeName != null &&
                   wall.TypeName.IndexOf(SearchText, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    public class LocalRelayCommand<T> : ICommand
    {
        private readonly Action<T> _execute;
        private readonly Predicate<T> _canExecute;
        public LocalRelayCommand(Action<T> execute, Predicate<T> canExecute = null)
        {
            _execute = execute;
            _canExecute = canExecute;
        }
        public bool CanExecute(object parameter) => _canExecute == null || _canExecute((T)parameter);
        public void Execute(object parameter) => _execute((T)parameter);
        public event EventHandler CanExecuteChanged
        {
            add { CommandManager.RequerySuggested += value; }
            remove { CommandManager.RequerySuggested -= value; }
        }
    }
}