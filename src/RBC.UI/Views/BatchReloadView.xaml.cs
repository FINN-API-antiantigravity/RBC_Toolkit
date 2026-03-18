using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RBC.Core.Models;
using RBC.UI.ViewModels;

namespace RBC.UI.Views
{
    /// <summary>
    /// Interaction logic for BatchReloadView.xaml
    /// Hỗ trợ chọn hàng loạt bằng Shift/Ctrl
    /// </summary>
    public partial class BatchReloadView : Window
    {
        private int _lastSelectedIndex = -1;

        public BatchReloadView()
        {
            InitializeComponent();
            RbcWindow.ApplyVersion(this);
        }

        /// <summary>
        /// Xử lý click vào row để toggle IsSelected với hỗ trợ Shift/Ctrl
        /// </summary>
        private void DataGrid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var dataGrid = sender as DataGrid;
            if (dataGrid == null) return;

            // Tìm row được click
            var element = e.OriginalSource as FrameworkElement;
            while (element != null && !(element is DataGridRow))
            {
                element = element.Parent as FrameworkElement;
            }

            if (element is DataGridRow row && row.Item is LinkModel clickedItem)
            {
                var viewModel = DataContext as BatchReloadViewModel;
                if (viewModel == null) return;

                var items = viewModel.FilteredLinks;
                int currentIndex = items.IndexOf(clickedItem);

                // Shift+Click: chọn range
                if (Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift))
                {
                    if (_lastSelectedIndex >= 0 && _lastSelectedIndex < items.Count)
                    {
                        int start = System.Math.Min(_lastSelectedIndex, currentIndex);
                        int end = System.Math.Max(_lastSelectedIndex, currentIndex);

                        for (int i = start; i <= end; i++)
                        {
                            items[i].IsSelected = true;
                        }
                    }
                    else
                    {
                        clickedItem.IsSelected = !clickedItem.IsSelected;
                    }
                }
                // Ctrl+Click: toggle single
                else if (Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl))
                {
                    clickedItem.IsSelected = !clickedItem.IsSelected;
                }
                // Click thường: chỉ toggle item được click
                else
                {
                    clickedItem.IsSelected = !clickedItem.IsSelected;
                }

                _lastSelectedIndex = currentIndex;
                viewModel.RefreshStatistics();
            }
        }

        /// <summary>
        /// Phím tắt
        /// </summary>
        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            var viewModel = DataContext as BatchReloadViewModel;
            if (viewModel == null) return;

            // Ctrl+A: Chọn tất cả
            if (e.Key == Key.A && (Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl)))
            {
                foreach (var link in viewModel.FilteredLinks)
                {
                    link.IsSelected = true;
                }
                viewModel.RefreshStatistics();
                e.Handled = true;
            }
            // Escape: Bỏ chọn tất cả
            else if (e.Key == Key.Escape)
            {
                foreach (var link in viewModel.FilteredLinks)
                {
                    link.IsSelected = false;
                }
                viewModel.RefreshStatistics();
                e.Handled = true;
            }
        }
    }
}
