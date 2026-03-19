using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace RBC.Core.Mvvm
{
    // Class cha, giúp các biến tự động báo tin cho giao diện khi thay đổi giá trị
    public class ViewModelBase : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}