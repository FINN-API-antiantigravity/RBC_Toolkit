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
            RbcWindow.ApplyVersion(this);
            DataContext = viewModel;

            // Khi SelectedResult thay d?i (Locate) ? scroll DataGrid t?i d�ng d�
            viewModel.PropertyChanged += ViewModel_PropertyChanged;
        }

        private void ViewModel_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(AuditorViewModel.SelectedResult))
            {
                var vm = DataContext as AuditorViewModel;
                if (vm?.SelectedResult != null)
                {
                    // Dispatch d? d?m b?o DataGrid d� c?p nh?t xong
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, new System.Action(() =>
                    {
                        ReportGrid.ScrollIntoView(vm.SelectedResult);
                        ReportGrid.UpdateLayout();

                        // Focus v�o row d? highlight xanh gi?ng click th? c�ng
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
            RbcWindow.ApplyVersion(this);
        }
    }
}