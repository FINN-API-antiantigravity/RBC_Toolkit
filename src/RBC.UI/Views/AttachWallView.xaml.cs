using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RBC.UI.ViewModels;
using RBC.Core.ViewModels;

namespace RBC.UI
{
    public partial class AttachWallView : Window
    {
        public AttachWallView()
        {
            InitializeComponent();
            this.Loaded += AttachWallView_Loaded;
        }

        private void AttachWallView_Loaded(object sender, RoutedEventArgs e)
        {
            if (this.DataContext is AttachWallViewModel vm)
            {
                vm.CloseAction = new Action(this.Close);
            }
        }

        // --- 1. XỬ LÝ PHÍM SPACE (Giống Revit V/G) ---
        private void DataGrid_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Space)
            {
                // Ngăn phím Space cuộn trang xuống
                e.Handled = true;

                var grid = sender as DataGrid;
                if (grid == null || grid.SelectedItems.Count == 0) return;

                // Logic Revit:
                // Nếu có ít nhất 1 cái chưa tick -> Tick tất cả.
                // Nếu tất cả đã tick -> Bỏ tick tất cả.
                bool anyUnchecked = false;
                foreach (var item in grid.SelectedItems)
                {
                    if (item is WallTypeItemViewModel wall && !wall.IsSelected)
                    {
                        anyUnchecked = true;
                        break;
                    }
                }

                bool newValue = anyUnchecked; // True nếu có cái chưa tick, False nếu full tick

                foreach (var item in grid.SelectedItems)
                {
                    if (item is WallTypeItemViewModel wall)
                    {
                        wall.IsSelected = newValue;
                    }
                }
            }
        }

        // --- 2. XỬ LÝ NÚT ALL ---
        private void BtnAll_Click(object sender, RoutedEventArgs e)
        {
            if (this.DataContext is AttachWallViewModel vm)
            {
                foreach (var wall in vm.WallGroups) wall.IsSelected = true;
            }
        }

        // --- 3. XỬ LÝ NÚT NONE ---
        private void BtnNone_Click(object sender, RoutedEventArgs e)
        {
            if (this.DataContext is AttachWallViewModel vm)
            {
                foreach (var wall in vm.WallGroups) wall.IsSelected = false;
            }
        }

        // --- 4. XỬ LÝ NÚT INVERT ---
        private void BtnInvert_Click(object sender, RoutedEventArgs e)
        {
            if (this.DataContext is AttachWallViewModel vm)
            {
                foreach (var wall in vm.WallGroups) wall.IsSelected = !wall.IsSelected;
            }
        }
    }
}