// RBC_ResetPlacement - External Event Handler
// Chức năng: Hủy placement mode thông qua ExternalEvent với multi-layer input injection
// Tương thích: Revit 2023, 2024, 2025
using System;
using System.Runtime.InteropServices;
using Autodesk.Revit.UI;

namespace RBC.Revit.Handlers
{
    /// <summary>
    /// Handler để hủy placement mode thông qua ExternalEvent
    /// Sử dụng multi-layer input injection để đảm bảo hoạt động trong mọi trạng thái
    /// </summary>
    public class ResetPlacementHandler : IExternalEventHandler
    {
        #region Windows API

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
            [FieldOffset(0)] public KEYBDINPUT ki;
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

        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_SCANCODE = 0x0008;
        private const ushort SCAN_ESCAPE = 0x01;

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        private const uint WM_KEYDOWN = 0x0100;
        private const uint WM_KEYUP = 0x0101;
        private const int VK_ESCAPE = 0x1B;

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        #endregion

        public void Execute(UIApplication app)
        {
            try
            {
                IntPtr revitHandle = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;

                // Attach thread input
                uint revitThreadId = GetWindowThreadProcessId(revitHandle, out _);
                uint currentThreadId = GetCurrentThreadId();
                bool attached = AttachThreadInput(currentThreadId, revitThreadId, true);

                try
                {
                    SetForegroundWindow(revitHandle);
                    System.Threading.Thread.Sleep(30);

                    // Layer 1: SendInput
                    for (int i = 0; i < 5; i++)
                    {
                        SendEscapeWithSendInput();
                        System.Threading.Thread.Sleep(30);
                    }

                    // Layer 2: PostMessage
                    for (int i = 0; i < 5; i++)
                    {
                        SendEscapeWithPostMessage(revitHandle);
                        System.Threading.Thread.Sleep(30);
                    }
                }
                finally
                {
                    if (attached)
                        AttachThreadInput(currentThreadId, revitThreadId, false);
                }

                // Refresh UI
                try
                {
                    app.ActiveUIDocument?.Selection.SetElementIds(
                        new System.Collections.Generic.List<Autodesk.Revit.DB.ElementId>());
                    app.ActiveUIDocument?.RefreshActiveView();
                }
                catch { }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[RBC] ResetPlacement failed: {ex.Message}");
            }
        }

        private void SendEscapeWithSendInput()
        {
            INPUT[] inputs = new INPUT[2];

            inputs[0] = new INPUT
            {
                type = INPUT_KEYBOARD,
                U = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = VK_ESCAPE,
                        wScan = SCAN_ESCAPE,
                        dwFlags = KEYEVENTF_SCANCODE,
                        time = 0,
                        dwExtraInfo = IntPtr.Zero
                    }
                }
            };

            inputs[1] = new INPUT
            {
                type = INPUT_KEYBOARD,
                U = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = VK_ESCAPE,
                        wScan = SCAN_ESCAPE,
                        dwFlags = KEYEVENTF_SCANCODE | KEYEVENTF_KEYUP,
                        time = 0,
                        dwExtraInfo = IntPtr.Zero
                    }
                }
            };

            SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        private void SendEscapeWithPostMessage(IntPtr hWnd)
        {
            IntPtr lParamDown = (IntPtr)((SCAN_ESCAPE << 16) | 1);
            IntPtr lParamUp = (IntPtr)((SCAN_ESCAPE << 16) | 1 | (1 << 30) | (1 << 31));

            PostMessage(hWnd, WM_KEYDOWN, (IntPtr)VK_ESCAPE, lParamDown);
            System.Threading.Thread.Sleep(10);
            PostMessage(hWnd, WM_KEYUP, (IntPtr)VK_ESCAPE, lParamUp);
        }

        public string GetName() => "RBC Reset Placement Handler";
    }

    /// <summary>
    /// Singleton để quản lý ExternalEvent cho Reset Placement
    /// </summary>
    public static class ResetPlacementEventManager
    {
        private static ExternalEvent _externalEvent;
        private static ResetPlacementHandler _handler;

        public static void Initialize(UIControlledApplication app)
        {
            _handler = new ResetPlacementHandler();
            _externalEvent = ExternalEvent.Create(_handler);
        }

        public static void Initialize()
        {
            if (_handler == null)
            {
                _handler = new ResetPlacementHandler();
                _externalEvent = ExternalEvent.Create(_handler);
            }
        }

        public static void Raise()
        {
            _externalEvent?.Raise();
        }

        public static bool IsInitialized => _externalEvent != null;
    }
}
