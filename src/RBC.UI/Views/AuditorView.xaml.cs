using System.Windows;
using RBC.UI.ViewModels;

namespace RBC.UI.Views
{
    public partial class AuditorView : Window
    {
        // Property để truy cập ViewModel từ bên ngoài
        public AuditorViewModel ViewModel { get; }

        public AuditorView(AuditorViewModel viewModel)
        {
            InitializeComponent();
            ViewModel = viewModel;
            DataContext = ViewModel;

            // Đăng ký hành động đóng cửa sổ
            ViewModel.RequestClose = () => this.Close();
        }
    }
}