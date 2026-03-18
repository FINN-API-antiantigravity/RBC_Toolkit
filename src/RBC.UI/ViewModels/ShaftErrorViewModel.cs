using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using RBC.Core.Models;
using RBC.Core.Mvvm;

namespace RBC.UI.ViewModels
{
    public class ShaftErrorViewModel : ViewModelBase
    {
        private ShaftErrorInfo _selectedError;
        private readonly Action<List<long>> _zoomAction;

        public string Summary { get; set; }
        public ObservableCollection<ShaftErrorInfo> Errors { get; set; }
        public ICommand CloseCommand { get; }

        public ShaftErrorInfo SelectedError
        {
            get => _selectedError;
            set
            {
                _selectedError = value;
                OnPropertyChanged();
                if (_selectedError != null && _zoomAction != null && _selectedError.FailingElementIds.Count > 0)
                {
                    _zoomAction.Invoke(_selectedError.FailingElementIds);
                }
            }
        }

        public ShaftErrorViewModel(List<ShaftErrorInfo> errors, Action<List<long>> zoomAction, Action closeAction)
        {
            _zoomAction = zoomAction;
            Errors = new ObservableCollection<ShaftErrorInfo>(errors);
            Summary = $"Phát hiện {errors.Count} lỗi khi tạo Shaft Opening. Click vào dòng để zoom tới element lỗi.";
            CloseCommand = new RelayCommand<object>(p => true, p => closeAction?.Invoke());
        }
    }
}
