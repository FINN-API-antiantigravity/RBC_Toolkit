using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using System.Windows.Input;

namespace RBC.UI.ViewModels
{
    public class AdvancedSelectionViewModel : INotifyPropertyChanged
    {
        private readonly Action _closeAction;
        
        // Data Holders
        public class CategoryInfo
        {
            public string Name { get; set; } // Category Name
            public int Id { get; set; } // BuiltInCategory or Category Id
            public int Count { get; set; }
            public List<TypeInfo> Types { get; set; } = new List<TypeInfo>();
            public string DisplayName => $"{Name} ({Count})";
        }

        public class TypeInfo : INotifyPropertyChanged
        {
            public string Name { get; set; }
            public string Id { get; set; } // UniqueId or Id.ToString()
            public int Count { get; set; }
            public object ElementTypeId { get; set; } // ElementId object

            private bool _isChecked;
            public bool IsChecked
            {
                get => _isChecked;
                set { _isChecked = value; OnPropertyChanged(); }
            }
            
            public string DisplayName => $"{Name} ({Count})";

            public event PropertyChangedEventHandler PropertyChanged;
            protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
                => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        // Properties
        public ObservableCollection<CategoryInfo> Categories { get; set; } = new ObservableCollection<CategoryInfo>();
        
        private CategoryInfo _selectedCategory;
        public CategoryInfo SelectedCategory
        {
            get => _selectedCategory;
            set
            {
                _selectedCategory = value;
                OnPropertyChanged();
                UpdateTypeList();
            }
        }

        public ObservableCollection<TypeInfo> VisibleTypes { get; set; } = new ObservableCollection<TypeInfo>();

        // Result
        public bool IsConfirmed { get; private set; } = false;
        public List<object> SelectedTypeIds => VisibleTypes.Where(t => t.IsChecked).Select(t => t.ElementTypeId).ToList();

        // Commands
        public ICommand ConfirmCommand { get; }
        public ICommand CancelCommand { get; }
        public ICommand SelectAllTypesCommand { get; }
        public ICommand DeselectAllTypesCommand { get; }

        public AdvancedSelectionViewModel(Action closeAction)
        {
            _closeAction = closeAction;
            ConfirmCommand = new RelayCommand(ExecuteConfirm);
            CancelCommand = new RelayCommand(ExecuteCancel);
            SelectAllTypesCommand = new RelayCommand(() => SetAllTypes(true));
            DeselectAllTypesCommand = new RelayCommand(() => SetAllTypes(false));
        }

        public void LoadData(List<CategoryInfo> data)
        {
            Categories.Clear();
            foreach (var cat in data.OrderBy(c => c.Name))
            {
                Categories.Add(cat);
            }

            if (Categories.Count > 0)
            {
                SelectedCategory = Categories[0];
            }
        }

        private void UpdateTypeList()
        {
            VisibleTypes.Clear();
            if (SelectedCategory != null)
            {
                foreach (var t in SelectedCategory.Types.OrderBy(x => x.Name))
                {
                    VisibleTypes.Add(t);
                }
            }
        }

        private void SetAllTypes(bool check)
        {
            foreach (var t in VisibleTypes)
            {
                t.IsChecked = check;
            }
        }

        private void ExecuteConfirm()
        {
            if (SelectedCategory == null) return;
            IsConfirmed = true;
            _closeAction?.Invoke();
        }

        private void ExecuteCancel()
        {
            IsConfirmed = false;
            _closeAction?.Invoke();
        }

        // INotifyPropertyChanged
        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    public class RelayCommand : ICommand
    {
        private readonly Action _execute;
        private readonly Func<bool> _canExecute;

        public RelayCommand(Action execute, Func<bool> canExecute = null)
        {
            _execute = execute;
            _canExecute = canExecute;
        }

        public bool CanExecute(object parameter) => _canExecute == null || _canExecute();
        public void Execute(object parameter) => _execute();
        public event EventHandler CanExecuteChanged
        {
            add { CommandManager.RequerySuggested += value; }
            remove { CommandManager.RequerySuggested -= value; }
        }
    }
}
