using System.Windows;
using RBC.UI.ViewModels;

namespace RBC.UI.Views
{
    // Namespace RBC.UI.Views khớp với x:Class trong XAML
    public partial class AuditorView : Window
    {
        // Constructor dùng cho Revit Command (Injection ViewModel)
        public AuditorView(AuditorViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
        }

        // Constructor mặc định (Bắt buộc cho WPF Designer)
        public AuditorView()
        {
            InitializeComponent();
        }
    }
}