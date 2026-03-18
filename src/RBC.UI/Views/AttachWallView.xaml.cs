using RBC.Core.ViewModels;
using RBC.UI.ViewModels;
using System.Windows;
using System.Windows.Controls;

namespace RBC.UI.Views
{
    public partial class AttachWallView : Window
    {
        public AttachWallView()
        {
            InitializeComponent();
            RbcWindow.ApplyVersion(this);
        }

        // --- FIX L?I CS1061: �� b? sung h�m x? l� s? ki?n Click ---
        private void OnSmartCheckBoxClick(object sender, RoutedEventArgs e)
        {
            var checkBox = sender as CheckBox;
            if (checkBox == null) return;

            // 1. L?y d�ng d? li?u hi?n t?i (ViewModel c?a d�ng d�)
            var currentItem = checkBox.DataContext as WallTypeItemViewModel;

            // 2. Ki?m tra xem d�ng n�y c� n?m trong danh s�ch dang Highlight (Shift/Ctrl select) hay kh�ng
            // MainGrid l� t�n x:Name="MainGrid" ta d� d?t b�n XAML
            if (MainGrid.SelectedItems.Contains(currentItem) && MainGrid.SelectedItems.Count > 1)
            {
                bool isChecked = checkBox.IsChecked == true;

                // 3. �p d?ng tr?ng th�i tick cho t?t c? c�c d�ng dang du?c b�i xanh (Highlight)
                foreach (var item in MainGrid.SelectedItems)
                {
                    if (item is WallTypeItemViewModel wallItem)
                    {
                        // Update Checkbox
                        wallItem.IsSelected = isChecked;
                    }
                }
            }
        }
    }
}