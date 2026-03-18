using System.Windows;

namespace RBC.UI.Views
{
    public partial class AutoWallFromCadView : Window
    {
        public AutoWallFromCadView()
        {
            InitializeComponent();
            RbcWindow.ApplyVersion(this);
        }

        /// <summary>Kết quả: true = user bấm Pick Hatch & Run</summary>
        public bool IsConfirmed { get; private set; }

        private void PickHatchAndRun_Click(object sender, RoutedEventArgs e)
        {
            IsConfirmed = true;
            this.Hide(); // Hide (không Close) để command tiếp tục pick
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            IsConfirmed = false;
            this.Close();
        }

        private void SelectAll_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.AutoWallFromCadViewModel vm)
                vm.SelectAll();
        }

        private void DeselectAll_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.AutoWallFromCadViewModel vm)
                vm.DeselectAll();
        }
    }
}
