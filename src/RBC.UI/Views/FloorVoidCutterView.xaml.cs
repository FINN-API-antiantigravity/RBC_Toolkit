using System.Windows;
using RBC.UI.ViewModels;

namespace RBC.UI.Views
{
    /// <summary>
    /// Interaction logic for FloorVoidCutterView.xaml
    /// </summary>
    public partial class FloorVoidCutterView : Window
    {
        public FloorVoidCutterView()
        {
            InitializeComponent();
            RbcWindow.ApplyVersion(this);
        }

        private void SelectAll_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is FloorVoidCutterViewModel vm)
            {
                vm.SelectAll();
                ClashDataGrid.Items.Refresh();
            }
        }

        private void DeselectAll_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is FloorVoidCutterViewModel vm)
            {
                vm.DeselectAll();
                ClashDataGrid.Items.Refresh();
            }
        }

        private void SelectColumns_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is FloorVoidCutterViewModel vm)
            {
                vm.SelectColumnsOnly();
                ClashDataGrid.Items.Refresh();
            }
        }

        private void SelectBeams_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is FloorVoidCutterViewModel vm)
            {
                vm.SelectBeamsOnly();
                ClashDataGrid.Items.Refresh();
            }
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is FloorVoidCutterViewModel vm)
            {
                vm.RefreshCounts();
                ClashDataGrid.Items.Refresh();
            }
        }

        private void Confirm_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is FloorVoidCutterViewModel vm)
            {
                vm.Confirm();
            }
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is FloorVoidCutterViewModel vm)
            {
                vm.Cancel();
            }
        }
    }
}
