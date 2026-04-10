using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

namespace RBC.Revit.Services
{
    /// <summary>
    /// Service tô màu document tabs trong Revit theo project.
    /// 
    /// PERFORMANCE OPTIMIZATIONS:
    /// 1. Debounce: Gom nhiều events liên tiếp → chỉ chạy 1 lần sau 200ms
    /// 2. Cached brushes: Frozen SolidColorBrush tạo 1 lần, không GC
    /// 3. Dirty-check: Chỉ set background khi thực sự thay đổi
    /// 4. Lazy visual tree: Chỉ traverse khi cần, cache tab references
    /// </summary>
    public sealed class TabColoringService : IDisposable
    {
        private UIApplication _uiApp;
        private DispatcherTimer _debounceTimer;
        private bool _isActive;
        private bool _disposed;

        // Cache: tab title → last assigned brush, để skip nếu unchanged
        private readonly Dictionary<string, SolidColorBrush> _lastAssigned
            = new Dictionary<string, SolidColorBrush>(StringComparer.OrdinalIgnoreCase);

        // Singleton-style access
        public static TabColoringService Instance { get; private set; }
        public bool IsActive => _isActive;

        /// <summary>
        /// Khởi tạo service và bắt đầu colorizing ngay.
        /// Gọi trong App.OnStartup().
        /// </summary>
        public static void Initialize(UIControlledApplication app)
        {
            if (Instance != null) return;
            Instance = new TabColoringService();

            // Subscribe vào ControlledApplication events (available at startup)
            app.ViewActivated += Instance.OnViewActivated;
            app.ControlledApplication.DocumentOpened += Instance.OnDocumentChanged;
            app.ControlledApplication.DocumentClosed += Instance.OnDocumentClosed;

            Instance._isActive = false; // Không tự bật — user bật thủ công qua nút Tab Color

            Debug.WriteLine("[TabColoring] Initialized — auto-start OFF (user toggle via Ribbon)");
        }

        /// <summary>
        /// Gọi trong App.OnShutdown() để cleanup.
        /// </summary>
        public static void Shutdown(UIControlledApplication app)
        {
            if (Instance == null) return;

            app.ViewActivated -= Instance.OnViewActivated;
            app.ControlledApplication.DocumentOpened -= Instance.OnDocumentChanged;
            app.ControlledApplication.DocumentClosed -= Instance.OnDocumentClosed;

            Instance.Dispose();
            Instance = null;

            Debug.WriteLine("[TabColoring] Shutdown");
        }

        /// <summary>Toggle on/off</summary>
        public void Toggle()
        {
            _isActive = !_isActive;
            if (_isActive)
            {
                ScheduleColorize();
            }
            else
            {
                ResetAllTabs();
            }
            Debug.WriteLine($"[TabColoring] Toggled → {(_isActive ? "ON" : "OFF")}");
        }

        private TabColoringService()
        {
            // Debounce timer: chờ 200ms sau event cuối cùng rồi mới chạy
            _debounceTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(200)
            };
            _debounceTimer.Tick += (s, e) =>
            {
                _debounceTimer.Stop();
                ColorizeAllTabs();
            };
        }

        // ══════════════════════ EVENT HANDLERS ══════════════════════

        private void OnViewActivated(object sender, ViewActivatedEventArgs e)
        {
            if (!_isActive) return;
            // Cache UIApplication reference from sender
            if (_uiApp == null && sender is UIApplication app)
                _uiApp = app;
            ScheduleColorize();
        }

        private void OnDocumentChanged(object sender, DocumentOpenedEventArgs e)
        {
            if (!_isActive) return;
            ScheduleColorize();
        }

        private void OnDocumentClosed(object sender, DocumentClosedEventArgs e)
        {
            if (!_isActive) return;
            // Clear cache khi document đóng
            _lastAssigned.Clear();
            ScheduleColorize();
        }

        // ══════════════════════ DEBOUNCE ══════════════════════

        /// <summary>
        /// Schedule colorize sau 200ms (debounce).
        /// Nếu có event mới trong 200ms → reset timer → chỉ chạy 1 lần.
        /// </summary>
        private void ScheduleColorize()
        {
            // Use DispatcherTimer's own dispatcher (always valid, no Application.Current needed)
            var dispatcher = _debounceTimer?.Dispatcher;
            if (dispatcher == null) return;

            if (!dispatcher.CheckAccess())
            {
                dispatcher.BeginInvoke(
                    DispatcherPriority.Background,
                    new Action(ScheduleColorize));
                return;
            }

            _debounceTimer.Stop();
            _debounceTimer.Start();
        }

        // ══════════════════════ CORE LOGIC ══════════════════════

        /// <summary>
        /// Tìm tất cả document tabs → gán màu theo project.
        /// Optimized: chỉ set khi thay đổi, brushes frozen/cached.
        /// </summary>
        private void ColorizeAllTabs()
        {
            try
            {
                var mainWindow = GetRevitMainWindow();
                if (mainWindow == null) return;

                // Tìm tất cả LayoutDocumentTabItem trong visual tree
                var tabItems = new List<FrameworkElement>();
                FindTabItems(mainWindow, tabItems);

                if (tabItems.Count == 0) return;

                // Thu thập unique project names từ open documents
                var projectNames = GetOpenProjectNames();
                if (projectNames.Count == 0) return;

                // Sort alphabetically → deterministic color assignment
                var sortedNames = projectNames.Distinct().OrderBy(n => n).ToList();

                // Gán màu cho từng tab
                foreach (var tabItem in tabItems)
                {
                    // Extract project name from LayoutDocument DataContext
                    string projectName = GetProjectFromTab(tabItem, sortedNames);
                    if (projectName == null) continue;

                    int colorIndex = sortedNames.IndexOf(projectName);
                    if (colorIndex < 0) continue;

                    var brush = ProjectColorPalette.GetBrush(colorIndex);

                    // Dirty-check: dùng tab + project name làm key
                    string tabTitle = GetTabTitle(tabItem) ?? tabItem.GetHashCode().ToString();
                    string cacheKey = $"{projectName}|{tabTitle}";
                    if (_lastAssigned.TryGetValue(cacheKey, out var lastBrush) && lastBrush == brush)
                        continue;

                    // Áp dụng dải màu bên trái tab
                    ApplyColorToTab(tabItem, brush, colorIndex);
                    _lastAssigned[cacheKey] = brush;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[TabColoring] Error: {ex.Message}");
            }
        }

        /// <summary>
        /// Lấy project name từ LayoutDocument DataContext.
        /// Thử nhiều cách: Description (chứa file path), ContentId, Title matching.
        /// </summary>
        private string GetProjectFromTab(FrameworkElement tabItem, List<string> projectNames)
        {
            try
            {
                var dc = tabItem.DataContext;
                if (dc == null) return projectNames.FirstOrDefault();

                // Cách 1: Description thường chứa file path hoặc project info
                var descProp = dc.GetType().GetProperty("Description");
                if (descProp != null)
                {
                    string desc = descProp.GetValue(dc) as string;
                    if (!string.IsNullOrEmpty(desc))
                    {
                        foreach (var name in projectNames)
                        {
                            if (desc.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                                return name;
                        }
                    }
                }

                // Cách 2: ContentId thường = "document-N" hoặc chứa doc reference
                var cidProp = dc.GetType().GetProperty("ContentId");
                if (cidProp != null)
                {
                    string cid = cidProp.GetValue(dc) as string;
                    if (!string.IsNullOrEmpty(cid))
                    {
                        foreach (var name in projectNames)
                        {
                            if (cid.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                                return name;
                        }
                    }
                }

                // Cách 3: Title matching (view name might contain project name)
                var titleProp = dc.GetType().GetProperty("Title");
                if (titleProp != null)
                {
                    string title = titleProp.GetValue(dc) as string;
                    if (!string.IsNullOrEmpty(title))
                    {
                        foreach (var name in projectNames)
                        {
                            if (title.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                                return name;
                        }
                    }
                }

                // Cách 4: Map view title → project qua Revit API
                if (_uiApp != null)
                {
                    string viewTitle = GetTabTitle(tabItem);
                    if (!string.IsNullOrEmpty(viewTitle))
                    {
                        try
                        {
                            foreach (Document doc in _uiApp.Application.Documents)
                            {
                                if (doc.IsFamilyDocument) continue;
                                // Check if this view belongs to this document
                                string docTitle = doc.Title;
                                int dashIdx = docTitle.LastIndexOf(" -");
                                if (dashIdx > 0 && dashIdx > docTitle.Length / 2)
                                    docTitle = docTitle.Substring(0, dashIdx);

                                // Find matching project name
                                string matchedName = projectNames.FirstOrDefault(n =>
                                    n.Equals(docTitle, StringComparison.OrdinalIgnoreCase));
                                if (matchedName != null)
                                {
                                    // Check all views in this doc
                                    using (var collector = new FilteredElementCollector(doc)
                                        .OfClass(typeof(Autodesk.Revit.DB.View)))
                                    {
                                        foreach (var v in collector)
                                        {
                                            if (v.Name == viewTitle)
                                                return matchedName;
                                        }
                                    }
                                }
                            }
                        }
                        catch { /* Graceful fail */ }
                    }
                }

                // Fallback: first project
                return projectNames.FirstOrDefault();
            }
            catch
            {
                return projectNames?.Count > 0 ? projectNames[0] : null;
            }
        }

        /// <summary>
        /// Tìm LayoutDocumentTabItem controls trong visual tree.
        /// Trả về trực tiếp FrameworkElement (LayoutDocumentTabItem).
        /// </summary>
        private void FindTabItems(DependencyObject parent, List<FrameworkElement> results)
        {
            if (parent == null) return;

            int childCount = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < childCount; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                string typeName = child.GetType().Name;

                // Xceed AvalonDock tab items
                if (typeName == "LayoutDocumentTabItem" && child is FrameworkElement fe)
                {
                    results.Add(fe);
                }
                else
                {
                    // Recurse — nhưng skip collapsed elements để tối ưu
                    if (child is UIElement uie && uie.Visibility != System.Windows.Visibility.Visible)
                        continue;

                    FindTabItems(child, results);
                }
            }
        }

        /// <summary>Extract title text từ tab item (LayoutDocumentTabItem)</summary>
        private string GetTabTitle(FrameworkElement tabItem)
        {
            try
            {
                // AvalonDock LayoutDocumentTabItem DataContext = LayoutDocument
                var dc = tabItem.DataContext;
                if (dc != null)
                {
                    // LayoutDocument có property Title = view name (e.g. "TẦNG 5-WC")
                    var titleProp = dc.GetType().GetProperty("Title");
                    if (titleProp != null)
                    {
                        var title = titleProp.GetValue(dc) as string;
                        if (!string.IsNullOrEmpty(title))
                            return title;
                    }
                }

                // Fallback: tìm TextBlock con
                var tb = FindVisualChild<TextBlock>(tabItem);
                if (tb != null)
                    return tb.Text;
            }
            catch { /* Graceful fail */ }

            return null;
        }

        /// <summary>
        /// Match tab title với project name.
        /// Tab title trong Revit thường = "ProjectName - ViewName" hoặc chỉ "ProjectName".
        /// </summary>
        private string FindMatchingProject(string tabTitle, List<string> projectNames)
        {
            // Exact match trước
            foreach (var name in projectNames)
            {
                if (tabTitle.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                    return name;
            }

            // Fuzzy match: chứa project name
            foreach (var name in projectNames)
            {
                if (tabTitle.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                    return name;
            }

            // Nếu không match → dùng project name đầu tiên (tab thuộc project hiện tại)
            return projectNames.FirstOrDefault();
        }

        /// <summary>
        /// Áp dụng dải màu bên TRÁI tab (border stripe 4px).
        /// Không tô full background — chỉ 1 dải nhỏ bên trái để dễ phân biệt.
        /// </summary>
        private void ApplyColorToTab(FrameworkElement tabElement, SolidColorBrush brush, int colorIndex)
        {
            try
            {
                if (tabElement is System.Windows.Controls.Control ctrl)
                {
                    // Dải màu bên trái — 4px (dễ nhìn, không chiếm nhiều không gian)
                    ctrl.BorderBrush = brush;
                    ctrl.BorderThickness = new Thickness(4, 0, 0, 0);
                    // Giữ padding để text không bị dịch
                    ctrl.Padding = new Thickness(4, ctrl.Padding.Top, ctrl.Padding.Right, ctrl.Padding.Bottom);
                }
                else
                {
                    // Fallback: thử set BorderBrush via reflection
                    var borderProp = tabElement.GetType().GetProperty("BorderBrush");
                    var thickProp = tabElement.GetType().GetProperty("BorderThickness");
                    if (borderProp != null && borderProp.CanWrite)
                    {
                        borderProp.SetValue(tabElement, brush);
                        if (thickProp != null && thickProp.CanWrite)
                            thickProp.SetValue(tabElement, new Thickness(4, 0, 0, 0));
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[TabColoring] ApplyColor error: {ex.Message}");
            }
        }

        /// <summary>
        /// Lấy danh sách unique project names từ open documents.
        /// Dùng Document.Title (tên file không có extension).
        /// </summary>
        private List<string> GetOpenProjectNames()
        {
            var names = new List<string>();
            try
            {
                // Cách 1: Từ UIApplication (nếu có reference)
                if (_uiApp != null)
                {
                    var app = _uiApp.Application;
                    foreach (Document doc in app.Documents)
                    {
                        if (doc.IsFamilyDocument) continue;
                        string name = doc.Title;
                        // Clean up title: remove " - Central", " - Local" suffixes
                        int dashIdx = name.LastIndexOf(" -");
                        if (dashIdx > 0 && dashIdx > name.Length / 2)
                            name = name.Substring(0, dashIdx);
                        if (!names.Contains(name))
                            names.Add(name);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[TabColoring] GetOpenProjectNames error: {ex.Message}");
            }
            return names;
        }

        // ══════════════════════ RESET ══════════════════════

        /// <summary>Reset tất cả tabs về default</summary>
        private void ResetAllTabs()
        {
            try
            {
                var mainWindow = GetRevitMainWindow();
                if (mainWindow == null) return;

                var tabItems = new List<FrameworkElement>();
                FindTabItems(mainWindow, tabItems);

                foreach (var tabItem in tabItems)
                {
                    if (tabItem is System.Windows.Controls.Control ctrl)
                    {
                        ctrl.ClearValue(System.Windows.Controls.Control.BorderBrushProperty);
                        ctrl.ClearValue(System.Windows.Controls.Control.BorderThicknessProperty);
                        ctrl.ClearValue(System.Windows.Controls.Control.PaddingProperty);
                    }
                }

                _lastAssigned.Clear();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[TabColoring] Reset error: {ex.Message}");
            }
        }

        // ══════════════════════ HELPERS ══════════════════════

        /// <summary>
        /// Lấy Revit main window qua Process handle + HwndSource.
        /// Application.Current.MainWindow = NULL trong Revit 2023!
        /// </summary>
        private static DependencyObject GetRevitMainWindow()
        {
            try
            {
                IntPtr hwnd = Process.GetCurrentProcess().MainWindowHandle;
                if (hwnd == IntPtr.Zero) return null;

                var hwndSource = HwndSource.FromHwnd(hwnd);
                return hwndSource?.RootVisual as DependencyObject;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Tìm visual child đầu tiên có type T</summary>
        private static T FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null) return null;
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T result) return result;
                var found = FindVisualChild<T>(child);
                if (found != null) return found;
            }
            return null;
        }

        // ══════════════════════ DISPOSE ══════════════════════

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            _debounceTimer?.Stop();
            _debounceTimer = null;

            ResetAllTabs();
            _lastAssigned.Clear();
        }
    }
}
