using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace RBC.Core.Mvvm
{
    // Class cha cho tất cả ViewModel, xử lý việc thông báo thay đổi dữ liệu lên giao diện
    public class BaseViewModel : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        protected bool SetProperty<T>(ref T storage, T value, [CallerMemberName] string propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(storage, value))
                return false;

            storage = value;
            OnPropertyChanged(propertyName);
            return true;
        }
    }
}