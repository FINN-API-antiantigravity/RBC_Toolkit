using System.Windows;

namespace RBC.UI.Views
{
    /// <summary>
    /// Interaction logic for AutoFinishView.xaml
    /// </summary>
    public partial class AutoFinishView : Window
    {
        public AutoFinishView()
        {
            InitializeComponent();
            RbcWindow.ApplyVersion(this);
        }
    }
}
