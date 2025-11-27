using System;
using System.Windows.Input;

namespace RBC.Core.Mvvm
{
    // Class chuyên xử lý sự kiện Click nút bấm cho WPF
    public class RelayCommand<T> : ICommand
    {
        private readonly Predicate<T> _canExecute;
        private readonly Action<T> _execute;

        public RelayCommand(Predicate<T> canExecute, Action<T> execute)
        {
            _canExecute = canExecute;
            _execute = execute;
        }

        public event EventHandler CanExecuteChanged
        {
            add { CommandManager.RequerySuggested += value; }
            remove { CommandManager.RequerySuggested -= value; }
        }

        public bool CanExecute(object parameter) => _canExecute == null || _canExecute((T)parameter);
        public void Execute(object parameter) => _execute((T)parameter);
    }

    // Helper giả lập CommandManager (vì Core không có thư viện đồ họa)
    internal static class CommandManager
    {
        public static event EventHandler RequerySuggested;
        internal static void InvalidateRequerySuggested() => RequerySuggested?.Invoke(null, EventArgs.Empty);
    }
}