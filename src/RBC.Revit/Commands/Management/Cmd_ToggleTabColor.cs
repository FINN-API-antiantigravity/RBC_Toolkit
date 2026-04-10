using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Text;
using System.Collections.Generic;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RBC.Revit.Services;
using RBC.Revit.Utils;

namespace RBC.Revit.Commands.Management
{
    [Transaction(TransactionMode.Manual)]
    public class Cmd_ToggleTabColor : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                var service = TabColoringService.Instance;
                if (service == null)
                {
                    RbcDialog.ShowError("Tab Color", "TabColoringService chưa khởi tạo. Khởi động lại Revit.");
                    return Result.Failed;
                }

                service.Toggle();

                string status = service.IsActive ? "BẬT ✅" : "TẮT ❌";

                // SSV diagnostic: kiểm tra MainWindow access
                var report = new StringBuilder();
                report.AppendLine($"Tab Coloring: {status}");
                report.AppendLine();

                // Check MainWindow access
                IntPtr hwnd = Process.GetCurrentProcess().MainWindowHandle;
                report.AppendLine($"Process.MainWindowHandle: 0x{hwnd.ToString("X")} {(hwnd != IntPtr.Zero ? "✅" : "❌")}");

                if (hwnd != IntPtr.Zero)
                {
                    var hwndSource = HwndSource.FromHwnd(hwnd);
                    report.AppendLine($"HwndSource: {(hwndSource != null ? "✅" : "❌")}");
                    if (hwndSource?.RootVisual != null)
                    {
                        report.AppendLine($"RootVisual: {hwndSource.RootVisual.GetType().FullName}");

                        // Count tab-like types in visual tree
                        var tabTypes = new HashSet<string>();
                        int total = 0;
                        ScanForTabTypes(hwndSource.RootVisual as DependencyObject, tabTypes, ref total, 0, 25);
                        report.AppendLine($"Visual tree: {total} elements scanned");
                        report.AppendLine();
                        report.AppendLine("Tab/Document/Layout types found:");
                        foreach (var t in tabTypes)
                            report.AppendLine($"  • {t}");
                        if (tabTypes.Count == 0)
                            report.AppendLine("  (none found)");
                    }
                    else
                    {
                        report.AppendLine("RootVisual: NULL ❌");
                    }
                }

                report.AppendLine();
                report.AppendLine("Mỗi project sẽ có màu tab riêng biệt.");
                report.AppendLine("Màu được gán tự động theo bảng chữ cái.");

                RbcDialog.Show("Tab Color", report.ToString());
            }
            catch (Exception ex)
            {
                RbcDialog.ShowError("Tab Color", $"Lỗi: {ex.Message}");
            }

            return Result.Succeeded;
        }

        private void ScanForTabTypes(DependencyObject parent, HashSet<string> tabTypes, ref int total, int depth, int maxDepth)
        {
            if (parent == null || depth > maxDepth) return;
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                total++;
                string name = child.GetType().Name;
                if (name.IndexOf("Tab", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Document", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Layout", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Pane", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Dock", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    tabTypes.Add($"{child.GetType().FullName} [d={depth}]");
                }
                ScanForTabTypes(child, tabTypes, ref total, depth + 1, maxDepth);
            }
        }
    }
}
