using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace RBC.UI.Views
{
    /// <summary>
    /// Floating window nhỏ gọn để Reset Placement
    /// Sử dụng multi-layer input injection để hoạt động ngay cả khi Revit bị treo
    /// </summary>
    public partial class ResetPlacementFloatingView : Window
    {
        #region Windows API Declarations

        // === SendInput API (mạnh hơn keybd_event) ===
        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public InputUnion U;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_SCANCODE = 0x0008;
        private const ushort VK_ESCAPE_USHORT = 0x1B;
        private const ushort SCAN_ESCAPE = 0x01; // Scan code for ESC

        // === PostMessage API (gửi trực tiếp vào message queue) ===
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        private const uint WM_KEYDOWN = 0x0100;
        private const uint WM_KEYUP = 0x0101;
        private const int VK_ESCAPE = 0x1B;

        // === keybd_event fallback ===
        [DllImport("user32.dll")]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        private const byte VK_ESCAPE_BYTE = 0x1B;
        private const uint KEYEVENTF_KEYDOWN = 0x0000;
        private const uint KEYEVENTF_KEYUP_OLD = 0x0002;

        // === Window focus and thread attachment ===
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        private const int SW_SHOW = 5;
        private const int SW_RESTORE = 9;

        // === Global Hotkey ===
        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        #endregion

        private const int HOTKEY_ID = 9000;
        private const uint VK_F12 = 0x7B;

        private HwndSource _source;
        private Action _onResetCallback;
        private bool _isResetting = false;

        public ResetPlacementFloatingView(Action onResetCallback = null)
        {
            InitializeComponent();
            RbcWindow.ApplyVersion(this);
            _onResetCallback = onResetCallback;

            // Cho phép kéo thả cửa sổ
            this.MouseLeftButtonDown += (s, e) =>
            {
                if (e.LeftButton == MouseButtonState.Pressed)
                    this.DragMove();
            };
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            // Đăng ký global hotkey F12
            var helper = new WindowInteropHelper(this);
            _source = HwndSource.FromHwnd(helper.Handle);
            _source.AddHook(HwndHook);
            RegisterHotKey(helper.Handle, HOTKEY_ID, 0, VK_F12);
        }

        protected override void OnClosed(EventArgs e)
        {
            _source?.RemoveHook(HwndHook);
            var helper = new WindowInteropHelper(this);
            UnregisterHotKey(helper.Handle, HOTKEY_ID);
            base.OnClosed(e);
        }

        private IntPtr HwndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_HOTKEY = 0x0312;
            if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID)
            {
                PerformResetRobust();
                handled = true;
            }
            return IntPtr.Zero;
        }

        private void BtnReset_Click(object sender, RoutedEventArgs e)
        {
            PerformResetRobust();
        }

        /// <summary>
        /// Multi-layer robust reset - chạy trên background thread
        /// Sử dụng 3 phương pháp để đảm bảo ít nhất 1 hoạt động
        /// </summary>
        private async void PerformResetRobust()
        {
            if (_isResetting) return;
            _isResetting = true;

            try
            {
                // Flash ngay lập tức để user biết đã nhận lệnh
                FlashButtonStart();

                // Chạy trên background thread để không bị block bởi UI thread
                await Task.Run(() =>
                {
                    IntPtr revitHandle = FindRevitWindow();
                    if (revitHandle == IntPtr.Zero)
                    {
                        System.Diagnostics.Debug.WriteLine("[RBC] Cannot find Revit window!");
                        return;
                    }

                    // Attach thread input để có quyền gửi keystroke
                    uint revitThreadId = GetWindowThreadProcessId(revitHandle, out _);
                    uint currentThreadId = GetCurrentThreadId();
                    bool attached = AttachThreadInput(currentThreadId, revitThreadId, true);

                    try
                    {
                        // Force focus vào Revit
                        ForceFocusRevit(revitHandle);

                        // === LAYER 1: SendInput (mạnh nhất) ===
                        for (int i = 0; i < 5; i++)
                        {
                            SendEscapeWithSendInput();
                            System.Threading.Thread.Sleep(30);
                        }

                        System.Threading.Thread.Sleep(50);

                        // === LAYER 2: PostMessage (gửi trực tiếp vào queue) ===
                        for (int i = 0; i < 5; i++)
                        {
                            SendEscapeWithPostMessage(revitHandle);
                            System.Threading.Thread.Sleep(30);
                        }

                        System.Threading.Thread.Sleep(50);

                        // === LAYER 3: keybd_event fallback ===
                        for (int i = 0; i < 5; i++)
                        {
                            SendEscapeWithKeyBdEvent();
                            System.Threading.Thread.Sleep(30);
                        }
                    }
                    finally
                    {
                        // Detach thread input
                        if (attached)
                        {
                            AttachThreadInput(currentThreadId, revitThreadId, false);
                        }
                    }
                });

                // Callback
                _onResetCallback?.Invoke();

                // Flash hoàn thành
                await FlashButtonComplete();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[RBC] Reset failed: {ex.Message}");
            }
            finally
            {
                _isResetting = false;
            }
        }

        #region Input Methods

        /// <summary>
        /// SendInput - Low-level input injection, bypasses nhiều input filtering
        /// </summary>
        private void SendEscapeWithSendInput()
        {
            INPUT[] inputs = new INPUT[2];

            // Key down
            inputs[0] = new INPUT
            {
                type = INPUT_KEYBOARD,
                U = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = VK_ESCAPE_USHORT,
                        wScan = SCAN_ESCAPE,
                        dwFlags = KEYEVENTF_SCANCODE,
                        time = 0,
                        dwExtraInfo = IntPtr.Zero
                    }
                }
            };

            // Key up
            inputs[1] = new INPUT
            {
                type = INPUT_KEYBOARD,
                U = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = VK_ESCAPE_USHORT,
                        wScan = SCAN_ESCAPE,
                        dwFlags = KEYEVENTF_SCANCODE | KEYEVENTF_KEYUP,
                        time = 0,
                        dwExtraInfo = IntPtr.Zero
                    }
                }
            };

            SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        /// <summary>
        /// PostMessage - Gửi trực tiếp WM_KEYDOWN/WM_KEYUP vào Revit window queue
        /// </summary>
        private void SendEscapeWithPostMessage(IntPtr hWnd)
        {
            // lParam encoding: repeat count (1) | scan code (1) | extended (0) | context (0) | previous state (0) | transition (0)
            IntPtr lParamDown = (IntPtr)((SCAN_ESCAPE << 16) | 1);
            IntPtr lParamUp = (IntPtr)((SCAN_ESCAPE << 16) | 1 | (1 << 30) | (1 << 31));

            PostMessage(hWnd, WM_KEYDOWN, (IntPtr)VK_ESCAPE, lParamDown);
            System.Threading.Thread.Sleep(10);
            PostMessage(hWnd, WM_KEYUP, (IntPtr)VK_ESCAPE, lParamUp);
        }

        /// <summary>
        /// keybd_event - Fallback method
        /// </summary>
        private void SendEscapeWithKeyBdEvent()
        {
            keybd_event(VK_ESCAPE_BYTE, 0x01, KEYEVENTF_KEYDOWN, UIntPtr.Zero);
            System.Threading.Thread.Sleep(10);
            keybd_event(VK_ESCAPE_BYTE, 0x01, KEYEVENTF_KEYUP_OLD, UIntPtr.Zero);
        }

        #endregion

        #region Helper Methods

        private void ForceFocusRevit(IntPtr hWnd)
        {
            ShowWindow(hWnd, SW_RESTORE);
            ShowWindow(hWnd, SW_SHOW);
            BringWindowToTop(hWnd);
            SetForegroundWindow(hWnd);
            System.Threading.Thread.Sleep(30);
        }

        private IntPtr FindRevitWindow()
        {
            // Tìm theo process name
            foreach (var proc in System.Diagnostics.Process.GetProcessesByName("Revit"))
            {
                if (proc.MainWindowHandle != IntPtr.Zero)
                    return proc.MainWindowHandle;
            }

            // Fallback: tìm theo window title
            IntPtr handle = FindWindow(null, "Autodesk Revit 2023");
            if (handle != IntPtr.Zero) return handle;

            handle = FindWindow(null, "Autodesk Revit 2024");
            if (handle != IntPtr.Zero) return handle;

            handle = FindWindow(null, "Autodesk Revit 2025");
            return handle;
        }

        private void FlashButtonStart()
        {
            Dispatcher.Invoke(() =>
            {
                btnReset.Background = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(255, 165, 0)); // Orange - đang xử lý
            });
        }

        private async Task FlashButtonComplete()
        {
            await Dispatcher.InvokeAsync(() =>
            {
                btnReset.Background = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Colors.LimeGreen); // Green - hoàn thành
            });

            await Task.Delay(300);

            await Dispatcher.InvokeAsync(() =>
            {
                btnReset.Background = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(0, 122, 204)); // Original blue
            });
        }

        #endregion
    }
}
