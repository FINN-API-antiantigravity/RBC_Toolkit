using System.Windows;
namespace RBC.UI.Views
{
    public partial class AttachWallReportView : Window
    {
        public AttachWallReportView()
        {
            InitializeComponent();
            RbcWindow.ApplyVersion(this);
        }
    }
}