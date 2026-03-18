using System.Windows;

namespace RBC.UI.Views
{
    public partial class AdvancedSelectionView : Window
    {
        public AdvancedSelectionView()
        {
            InitializeComponent();
            RbcWindow.ApplyVersion(this);
        }
    }
}
