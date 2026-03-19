using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RBC.UI.Views
{
    /// <summary>
    /// WPF Window cho phép chọn NHIỀU layers từ CAD với CheckBox.
    /// Pure code (không XAML) — tương thích Add-In Manager.
    /// </summary>
    public class MultiLayerPickerWindow : Window
    {
        private readonly List<LayerInfo> _allLayers;
        private StackPanel _checkBoxPanel;
        private TextBox _searchBox;
        private TextBlock _statusText;
        private Button _okButton;

        /// <summary>Danh sách layers đã chọn (output)</summary>
        public List<string> SelectedLayers { get; private set; } = new List<string>();

        public class LayerInfo
        {
            public string Name { get; set; }
            public int ObjectCount { get; set; }
        }

        public MultiLayerPickerWindow(List<LayerInfo> layers)
        {
            _allLayers = layers ?? new List<LayerInfo>();

            Title = "Auto Wall — Chọn Layers";
            Width = 440;
            Height = 460;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            Background = new SolidColorBrush(Color.FromRgb(0xF5, 0xF5, 0xF5));

            BuildUI();
        }

        private void BuildUI()
        {
            var mainGrid = new Grid { Margin = new Thickness(15) };
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Search
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Select All/None
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // List
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Status
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Buttons

            // Row 0: Header
            var header = new TextBlock
            {
                Text = "Chọn layers chứa hatch tường:",
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33)),
                Margin = new Thickness(0, 0, 0, 8)
            };
            Grid.SetRow(header, 0);
            mainGrid.Children.Add(header);

            // Row 1: Search
            _searchBox = new TextBox
            {
                Height = 30,
                Padding = new Thickness(8, 4, 8, 4),
                FontSize = 13,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 0, 6)
            };
            _searchBox.Tag = "placeholder";
            _searchBox.Text = "🔍 Tìm layer...";
            _searchBox.Foreground = new SolidColorBrush(Color.FromRgb(0xAA, 0xAA, 0xAA));
            _searchBox.GotFocus += (s, e) =>
            {
                if (_searchBox.Tag?.ToString() == "placeholder")
                {
                    _searchBox.Text = "";
                    _searchBox.Foreground = Brushes.Black;
                    _searchBox.Tag = "";
                }
            };
            _searchBox.LostFocus += (s, e) =>
            {
                if (string.IsNullOrEmpty(_searchBox.Text))
                {
                    _searchBox.Tag = "placeholder";
                    _searchBox.Text = "🔍 Tìm layer...";
                    _searchBox.Foreground = new SolidColorBrush(Color.FromRgb(0xAA, 0xAA, 0xAA));
                }
            };
            _searchBox.TextChanged += (s, e) =>
            {
                if (_searchBox.Tag?.ToString() == "placeholder") return;
                RebuildCheckBoxes();
            };
            Grid.SetRow(_searchBox, 1);
            mainGrid.Children.Add(_searchBox);

            // Row 2: Select All / None buttons
            var selectPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 0, 6)
            };
            var selectAllBtn = new Button
            {
                Content = "Chọn tất cả",
                Width = 90, Height = 24,
                Margin = new Thickness(0, 0, 6, 0),
                Cursor = Cursors.Hand
            };
            selectAllBtn.Click += (s, e) => SetAllChecked(true);
            selectPanel.Children.Add(selectAllBtn);

            var selectNoneBtn = new Button
            {
                Content = "Bỏ chọn",
                Width = 70, Height = 24,
                Cursor = Cursors.Hand
            };
            selectNoneBtn.Click += (s, e) => SetAllChecked(false);
            selectPanel.Children.Add(selectNoneBtn);

            Grid.SetRow(selectPanel, 2);
            mainGrid.Children.Add(selectPanel);

            // Row 3: ScrollViewer with CheckBox list
            _checkBoxPanel = new StackPanel();
            var scrollViewer = new ScrollViewer
            {
                Content = _checkBoxPanel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)),
                BorderThickness = new Thickness(1),
                Background = Brushes.White,
                Padding = new Thickness(4)
            };
            Grid.SetRow(scrollViewer, 3);
            mainGrid.Children.Add(scrollViewer);

            // Row 4: Status text
            _statusText = new TextBlock
            {
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(0x00, 0x78, 0xD4)),
                FontStyle = FontStyles.Italic,
                Margin = new Thickness(0, 6, 0, 0)
            };
            Grid.SetRow(_statusText, 4);
            mainGrid.Children.Add(_statusText);

            // Row 5: Buttons
            var buttonPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 10, 0, 0)
            };
            var cancelBtn = new Button
            {
                Content = "Cancel",
                Width = 80, Height = 30,
                Margin = new Thickness(0, 0, 8, 0),
                Cursor = Cursors.Hand
            };
            cancelBtn.Click += (s, e) => { DialogResult = false; Close(); };
            buttonPanel.Children.Add(cancelBtn);

            _okButton = new Button
            {
                Content = "Tiến hành ▶",
                Width = 110, Height = 30,
                FontWeight = FontWeights.Bold,
                Cursor = Cursors.Hand,
                IsEnabled = false,
                Background = new SolidColorBrush(Color.FromRgb(0x00, 0x78, 0xD4)),
                Foreground = Brushes.White
            };
            _okButton.Click += OkButton_Click;
            buttonPanel.Children.Add(_okButton);

            Grid.SetRow(buttonPanel, 5);
            mainGrid.Children.Add(buttonPanel);

            Content = mainGrid;
            RebuildCheckBoxes();
        }

        private void RebuildCheckBoxes()
        {
            _checkBoxPanel.Children.Clear();
            string filter = (_searchBox?.Tag?.ToString() == "placeholder" ? "" : _searchBox?.Text ?? "").Trim().ToLower();

            var filtered = string.IsNullOrEmpty(filter)
                ? _allLayers
                : _allLayers.Where(l => l.Name.ToLower().Contains(filter)).ToList();

            foreach (var layer in filtered)
            {
                var cb = new CheckBox
                {
                    Content = $"  {layer.Name}   ({layer.ObjectCount} objects)",
                    Tag = layer.Name,
                    FontSize = 13,
                    Margin = new Thickness(4, 4, 4, 4),
                    Cursor = Cursors.Hand,
                    IsChecked = SelectedLayers.Contains(layer.Name)
                };
                cb.Checked += CheckBox_Changed;
                cb.Unchecked += CheckBox_Changed;
                _checkBoxPanel.Children.Add(cb);
            }
            UpdateStatus();
        }

        private void CheckBox_Changed(object sender, RoutedEventArgs e)
        {
            // Sync SelectedLayers from checkboxes
            SelectedLayers.Clear();
            foreach (CheckBox cb in _checkBoxPanel.Children)
            {
                if (cb.IsChecked == true)
                    SelectedLayers.Add(cb.Tag?.ToString());
            }
            UpdateStatus();
        }

        private void UpdateStatus()
        {
            int count = SelectedLayers.Count;
            int totalObjects = _allLayers.Where(l => SelectedLayers.Contains(l.Name)).Sum(l => l.ObjectCount);
            _statusText.Text = count == 0
                ? "Chưa chọn layer nào"
                : $"✅ Đã chọn {count} layer(s) — ~{totalObjects} objects";
            _okButton.IsEnabled = count > 0;
        }

        private void SetAllChecked(bool isChecked)
        {
            foreach (CheckBox cb in _checkBoxPanel.Children)
                cb.IsChecked = isChecked;
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedLayers.Count > 0)
            {
                DialogResult = true;
                Close();
            }
        }
    }
}
