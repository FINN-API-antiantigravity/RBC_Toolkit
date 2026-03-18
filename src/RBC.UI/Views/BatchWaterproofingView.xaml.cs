using System.Windows;

namespace RBC.UI.Views
{
    /// <summary>
    /// Code-behind cho BatchWaterproofingView.xaml
    /// </summary>
    public partial class BatchWaterproofingView : Window
    {
        public BatchWaterproofingView()
        {
            InitializeComponent();
            RbcWindow.ApplyVersion(this);
        }
    }
}
