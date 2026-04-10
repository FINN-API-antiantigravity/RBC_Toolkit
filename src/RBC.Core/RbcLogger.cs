using System;
using System.IO;
using System.Text;

namespace RBC.Core
{
    /// <summary>
    /// Logger tập trung cho RBC Toolkit.
    /// Ghi runtime log ra file RBC_Runtime_Log.txt để AI đọc được.
    /// 
    /// Usage:
    ///   RbcLogger.Info("ShaftFromCad", "Detected 264 boundaries");
    ///   RbcLogger.Ok("ShaftFromCad", $"Element {id} — Shaft created");
    ///   RbcLogger.Fail("ShaftFromCad", "PROFILE<3: only 2 curves");
    ///   RbcLogger.Error("ShaftFromCad", ex);
    /// </summary>
    public static class RbcLogger
    {
        private static readonly object _lock = new object();
        private static string _logFilePath;
        private static string _sessionId;

        /// <summary>
        /// Đường dẫn file log — mặc định: RBC_Runtime_Log.txt cùng thư mục với DLL
        /// Có thể override bằng SetLogPath()
        /// </summary>
        public static string LogFilePath
        {
            get
            {
                if (string.IsNullOrEmpty(_logFilePath))
                {
                    // Tìm workspace root: thư mục chứa Capture_Revit_Context.ps1
                    string dllDir = Path.GetDirectoryName(typeof(RbcLogger).Assembly.Location);
                    
                    // Thử tìm workspace root (nơi có Capture_Revit_Context.ps1)
                    string workspaceRoot = FindWorkspaceRoot(dllDir);
                    
                    _logFilePath = Path.Combine(
                        !string.IsNullOrEmpty(workspaceRoot) ? workspaceRoot : dllDir,
                        "RBC_Runtime_Log.txt");
                }
                return _logFilePath;
            }
        }

        /// <summary>
        /// Đường dẫn file element dump
        /// </summary>
        public static string ElementDumpPath
        {
            get
            {
                string dir = Path.GetDirectoryName(LogFilePath);
                return Path.Combine(dir, "RBC_Element_Dump.txt");
            }
        }

        /// <summary>
        /// Override đường dẫn log (gọi 1 lần khi khởi động addin)
        /// </summary>
        public static void SetLogPath(string path)
        {
            _logFilePath = path;
        }

        /// <summary>
        /// Bắt đầu session mới — xóa log cũ, ghi header
        /// Gọi khi Revit khởi động hoặc reload addin
        /// </summary>
        public static void StartSession()
        {
            _sessionId = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            lock (_lock)
            {
                try
                {
                    File.WriteAllText(LogFilePath,
                        $"=== RBC RUNTIME LOG ==={Environment.NewLine}" +
                        $"Session: {DateTime.Now:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}" +
                        $"Version: {AppVersion.Current}{Environment.NewLine}" +
                        $"========================================{Environment.NewLine}",
                        Encoding.UTF8);
                }
                catch { }
            }
        }

        // ─── Log methods ──────────────────────────────────────

        /// <summary>Log thông tin chung</summary>
        public static void Info(string tool, string message)
            => Write("INFO", tool, message);

        /// <summary>Log thành công (element tạo/sửa OK)</summary>
        public static void Ok(string tool, string message)
            => Write("OK  ", tool, message);

        /// <summary>Log thất bại (element không tạo được)</summary>
        public static void Fail(string tool, string message)
            => Write("FAIL", tool, message);

        /// <summary>Log cảnh báo</summary>
        public static void Warn(string tool, string message)
            => Write("WARN", tool, message);

        /// <summary>Log exception</summary>
        public static void Error(string tool, Exception ex)
            => Write("ERR ", tool, $"{ex.GetType().Name}: {ex.Message}");

        /// <summary>Log section marker (bắt đầu/kết thúc tool)</summary>
        public static void Section(string tool, string message)
        {
            lock (_lock)
            {
                try
                {
                    string line = $"{Environment.NewLine}▶ [{DateTime.Now:HH:mm:ss}] [{tool}] {message}{Environment.NewLine}";
                    File.AppendAllText(LogFilePath, line, Encoding.UTF8);
                }
                catch { }
            }
        }

        /// <summary>
        /// Log chi tiết element — ghi ID, category, type, params
        /// Dùng khi tool xử lý từng element
        /// </summary>
        public static void Element(string tool, long elementId, string category, string status, string detail = "")
        {
            string msg = $"Element #{elementId} [{category}] → {status}";
            if (!string.IsNullOrEmpty(detail))
                msg += $" | {detail}";
            Write(status == "OK" ? "OK  " : "FAIL", tool, msg);
        }

        /// <summary>
        /// Ghi element dump ra file riêng (RBC_Element_Dump.txt)
        /// Dùng bởi Cmd_DebugElementInfo
        /// </summary>
        public static void DumpElement(string content)
        {
            lock (_lock)
            {
                try
                {
                    File.WriteAllText(ElementDumpPath, content, Encoding.UTF8);
                }
                catch { }
            }
        }

        // ─── Private ──────────────────────────────────────────

        private static void Write(string level, string tool, string message)
        {
            lock (_lock)
            {
                try
                {
                    // Tự khởi tạo session nếu chưa có
                    if (!File.Exists(LogFilePath))
                        StartSession();

                    string line = $"[{DateTime.Now:HH:mm:ss}] [{level}] [{tool}] {message}{Environment.NewLine}";
                    File.AppendAllText(LogFilePath, line, Encoding.UTF8);
                }
                catch { }
            }
        }

        /// <summary>
        /// Tìm workspace root bằng cách đi lên từ DLL dir tìm file đánh dấu
        /// </summary>
        private static string FindWorkspaceRoot(string startDir)
        {
            try
            {
                string dir = startDir;
                for (int i = 0; i < 10; i++)
                {
                    if (string.IsNullOrEmpty(dir)) break;
                    
                    if (File.Exists(Path.Combine(dir, "Capture_Revit_Context.ps1")) ||
                        File.Exists(Path.Combine(dir, "install.ps1")) ||
                        Directory.Exists(Path.Combine(dir, ".agents")))
                    {
                        return dir;
                    }
                    
                    dir = Path.GetDirectoryName(dir);
                }
            }
            catch { }
            return null;
        }
    }
}
