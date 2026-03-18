using System.Windows;

namespace RBC.UI.Views
{
    public partial class FloorFromCadView : Window
    {
        public FloorFromCadView()
        {
            InitializeComponent();
            RbcWindow.ApplyVersion(this);
        }
    }
}
