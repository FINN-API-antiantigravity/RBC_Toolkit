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
        }

        // --- FIX LỖI CS1061: Đã bổ sung hàm xử lý sự kiện Click ---
        private void OnSmartCheckBoxClick(object sender, RoutedEventArgs e)
        {
            var checkBox = sender as CheckBox;
            if (checkBox == null) return;

            // 1. Lấy dòng dữ liệu hiện tại (ViewModel của dòng đó)
            var currentItem = checkBox.DataContext as WallTypeItemViewModel;

            // 2. Kiểm tra xem dòng này có nằm trong danh sách đang Highlight (Shift/Ctrl select) hay không
            // MainGrid là tên x:Name="MainGrid" ta đã đặt bên XAML
            if (MainGrid.SelectedItems.Contains(currentItem) && MainGrid.SelectedItems.Count > 1)
            {
                bool isChecked = checkBox.IsChecked == true;

                // 3. Áp dụng trạng thái tick cho tất cả các dòng đang được bôi xanh (Highlight)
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