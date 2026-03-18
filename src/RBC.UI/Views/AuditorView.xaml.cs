using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using RBC.UI.ViewModels;

namespace RBC.UI.Views
{
    public partial class AuditorView : Window
    {
        public AuditorView(AuditorViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;

            // Khi SelectedResult thay đổi (Locate) → scroll DataGrid tới dòng đó
            viewModel.PropertyChanged += ViewModel_PropertyChanged;
        }

        private void ViewModel_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(AuditorViewModel.SelectedResult))
            {
                var vm = DataContext as AuditorViewModel;
                if (vm?.SelectedResult != null)
                {
                    // Dispatch để đảm bảo DataGrid đã cập nhật xong
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, new System.Action(() =>
                    {
                        ReportGrid.ScrollIntoView(vm.SelectedResult);
                        ReportGrid.UpdateLayout();

                        // Focus vào row để highlight xanh giống click thủ công
                        int index = ReportGrid.Items.IndexOf(vm.SelectedResult);
                        if (index >= 0)
                        {
                            var row = ReportGrid.ItemContainerGenerator.ContainerFromIndex(index) as System.Windows.Controls.DataGridRow;
                            if (row != null)
                            {
                                row.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next));
                                row.IsSelected = true;
                            }
                        }
                        ReportGrid.Focus();
                    }));
                }
            }
        }

        public AuditorView()
        {
            InitializeComponent();
        }
    }
}