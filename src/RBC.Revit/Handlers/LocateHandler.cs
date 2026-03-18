using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Autodesk.Revit.UI;
using RBC.Core.Features.Auditor.Models;
using RBC.UI.ViewModels;

namespace RBC.Revit.Handlers
{
    public class LocateHandler : IExternalEventHandler
    {
        private AuditorViewModel _viewModel;
        private DataGrid _reportGrid;

        public void Setup(AuditorViewModel vm, DataGrid grid)
        {
            _viewModel = vm;
            _reportGrid = grid;
        }

        public void Execute(UIApplication app)
        {
            if (_viewModel == null || _reportGrid == null) return;

            var uidoc = app.ActiveUIDocument;
            if (uidoc == null) return;

            var selectedIds = uidoc.Selection.GetElementIds();
            if (selectedIds.Count == 0)
            {
                MessageBox.Show("Vui lòng chọn 1 dầm trên View trước khi nhấn Locate.", "RBC Auditor");
                return;
            }

            string targetId = selectedIds.First().ToString();

            // Tìm dòng khớp trong ErrorReport
            var match = _viewModel.ErrorReport.FirstOrDefault(x => x.ElementId == targetId);
            if (match == null)
            {
                MessageBox.Show($"Dầm ID={targetId} không có trong bảng kết quả.\nHãy chạy Kiểm tra trước.", "RBC Auditor");
                return;
            }

            // "Click" vào dòng: scroll + select + highlight
            _reportGrid.SelectedItem = match;
            _reportGrid.ScrollIntoView(match);
            _reportGrid.UpdateLayout();

            // Focus vào row để highlight xanh
            int index = _reportGrid.Items.IndexOf(match);
            if (index >= 0)
            {
                var row = _reportGrid.ItemContainerGenerator.ContainerFromIndex(index) as DataGridRow;
                if (row != null)
                {
                    row.IsSelected = true;
                    row.MoveFocus(new System.Windows.Input.TraversalRequest(
                        System.Windows.Input.FocusNavigationDirection.Next));
                }
            }
            _reportGrid.Focus();
        }

        public string GetName() => "RBC Locate Handler";
    }
}
