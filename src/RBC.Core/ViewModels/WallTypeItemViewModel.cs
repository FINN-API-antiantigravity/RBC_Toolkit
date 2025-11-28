using System.Collections.Generic;
using RBC.Core.Mvvm; // <--- QUAN TRỌNG: Thêm dòng này để dùng ViewModelBase gốc

namespace RBC.Core.ViewModels
{
    public class WallTypeItemViewModel : ViewModelBase
    {
        private bool _isSelected;

        public string TypeName { get; set; }
        public int Count { get; set; }
        public bool IsStructural { get; set; }

        public List<long> WallIds { get; set; }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    OnPropertyChanged();
                }
            }
        }
    }
}