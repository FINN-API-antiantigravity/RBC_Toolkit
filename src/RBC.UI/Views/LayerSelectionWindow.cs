using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RBC.UI.Views
{
    /// <summary>
    /// WPF Window cho phép chọn layer từ danh sách đầy đủ với filter.
    /// Tạo hoàn toàn bằng code (KHÔNG dùng XAML) để tránh lỗi BAML resource
    /// khi load qua Revit Add-In Manager.
    /// </summary>
    public class LayerSelectionWindow : Window
    {
        private readonly List<string> _allLayers;
        private ListBox _layerListBox;
        private TextBox _searchBox;
        private TextBlock _infoText;
        private Button _okButton;

        public string SelectedLayerResult { get; private set; }

        public LayerSelectionWindow(List<string> layers, string debugInfo = null)
        {
            _allLayers = layers ?? new List<string>();

            // Window settings
            Title = "RBC Toolkit - Chọn Layer Dấu X";
            Width = 420;
            Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            Background = new SolidColorBrush(Color.FromRgb(0xF5, 0xF5, 0xF5));

            BuildUI(debugInfo);
            PopulateList(_allLayers);
        }

        private void BuildUI(string debugInfo)
        {
            var mainGrid = new Grid { Margin = new Thickness(15) };
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Search
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // List
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Info
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Buttons

            // Row 0: Header
            var header = new TextBlock
            {
                Text = "Chọn layer từ danh sách bên dưới:",
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33)),
                Margin = new Thickness(0, 0, 0, 8)
            };
            Grid.SetRow(header, 0);
            mainGrid.Children.Add(header);

            // Row 1: Search box
            _searchBox = new TextBox
            {
                Height = 30,
                Padding = new Thickness(8, 4, 8, 4),
                FontSize = 13,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 0, 8)
            };
            _searchBox.TextChanged += SearchBox_TextChanged;

            // Placeholder text using GotFocus/LostFocus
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
            Grid.SetRow(_searchBox, 1);
            mainGrid.Children.Add(_searchBox);

            // Row 2: Layer ListBox
            _layerListBox = new ListBox
            {
                FontSize = 13,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)),
                BorderThickness = new Thickness(1)
            };
            _layerListBox.MouseDoubleClick += LayerListBox_MouseDoubleClick;
            _layerListBox.SelectionChanged += (s, e) =>
            {
                _okButton.IsEnabled = _layerListBox.SelectedItem != null;
            };
            Grid.SetRow(_layerListBox, 2);
            mainGrid.Children.Add(_layerListBox);

            // Row 3: Info text
            string infoStr = $"Tổng: {_allLayers.Count} layers";
            if (!string.IsNullOrEmpty(debugInfo)) infoStr += $" | {debugInfo}";
            _infoText = new TextBlock
            {
                Text = infoStr,
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)),
                FontStyle = FontStyles.Italic,
                Margin = new Thickness(0, 6, 0, 0)
            };
            Grid.SetRow(_infoText, 3);
            mainGrid.Children.Add(_infoText);

            // Row 4: Buttons
            var buttonPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 10, 0, 0)
            };

            var cancelBtn = new Button
            {
                Content = "Cancel",
                Width = 80,
                Height = 30,
                Margin = new Thickness(0, 0, 8, 0),
                Cursor = Cursors.Hand
            };
            cancelBtn.Click += (s, e) =>
            {
                SelectedLayerResult = null;
                DialogResult = false;
                Close();
            };
            buttonPanel.Children.Add(cancelBtn);

            _okButton = new Button
            {
                Content = "Chọn Layer",
                Width = 100,
                Height = 30,
                FontWeight = FontWeights.Bold,
                Cursor = Cursors.Hand,
                IsEnabled = false
            };
            _okButton.Click += OkButton_Click;
            buttonPanel.Children.Add(_okButton);

            Grid.SetRow(buttonPanel, 4);
            mainGrid.Children.Add(buttonPanel);

            Content = mainGrid;
        }

        private void PopulateList(IEnumerable<string> layers)
        {
            _layerListBox.Items.Clear();
            foreach (var layer in layers)
            {
                _layerListBox.Items.Add(new ListBoxItem
                {
                    Content = $"→ {layer}",
                    Tag = layer,
                    Padding = new Thickness(4, 4, 4, 4),
                    Cursor = Cursors.Hand
                });
            }
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_searchBox.Tag?.ToString() == "placeholder") return;

            string filter = _searchBox.Text?.Trim().ToLower() ?? "";
            var filtered = string.IsNullOrEmpty(filter)
                ? _allLayers
                : _allLayers.Where(l => l.ToLower().Contains(filter)).ToList();

            PopulateList(filtered);
            _infoText.Text = $"Hiển thị: {filtered.Count}/{_allLayers.Count} layers";
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            var selected = _layerListBox.SelectedItem as ListBoxItem;
            if (selected != null)
            {
                SelectedLayerResult = selected.Tag?.ToString();
                DialogResult = true;
                Close();
            }
        }

        private void LayerListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            var selected = _layerListBox.SelectedItem as ListBoxItem;
            if (selected != null)
            {
                SelectedLayerResult = selected.Tag?.ToString();
                DialogResult = true;
                Close();
            }
        }
    }
}
