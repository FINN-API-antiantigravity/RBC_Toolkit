using System.Windows;

namespace RBC.UI.Views
{
    public partial class AutoWallProgressView : Window
    {
        /// <summary>Flag cancel — command sẽ check flag này</summary>
        public bool IsCancelled { get; private set; }

        public AutoWallProgressView()
        {
            InitializeComponent();
            RbcWindow.ApplyVersion(this);
        }

        /// <summary>Cập nhật giai đoạn</summary>
        public void SetStage(string stage)
        {
            StageText.Text = stage;
            DoEvents();
        }

        /// <summary>Cập nhật progress bar (0-100)</summary>
        public void SetProgress(double percent, string detail = null)
        {
            ProgressBar.Value = percent;
            if (detail != null) DetailText.Text = detail;
            DoEvents();
        }

        /// <summary>Cập nhật progress theo index/total</summary>
        public void SetProgress(int current, int total, string detail = null)
        {
            double pct = total > 0 ? (double)current / total * 100.0 : 0;
            ProgressBar.Value = pct;
            if (detail != null)
                DetailText.Text = detail;
            else
                DetailText.Text = $"{current}/{total}";
            DoEvents();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            IsCancelled = true;
            CancelButton.IsEnabled = false;
            CancelButton.Content = "Đang dừng...";
            StageText.Text = "Đang dừng — giữ tường đã tạo...";
            DoEvents();
        }

        /// <summary>Pump WPF message queue để UI responsive</summary>
        private void DoEvents()
        {
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
                System.Windows.Threading.DispatcherPriority.Background,
                new System.Action(delegate { }));
        }
    }
}
