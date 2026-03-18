using System.Collections.Generic;
using Autodesk.Revit.DB;

namespace RBC.Revit.Handlers
{
    /// <summary>
    /// Xử lý cảnh báo khi reload liên kết.
    /// Tự động xóa các Warning để quy trình không bị gián đoạn.
    /// Ghi lại các cảnh báo đã được suppress để báo cáo sau.
    /// </summary>
    public class LinkFailureHandler : IFailuresPreprocessor
    {
        /// <summary>
        /// Danh sách các cảnh báo đã được ẩn (để báo cáo sau)
        /// </summary>
        public List<string> SuppressedWarnings { get; } = new List<string>();

        /// <summary>
        /// Số lượng warning đã xử lý
        /// </summary>
        public int WarningCount { get; private set; }

        /// <summary>
        /// Số lượng error đã gặp
        /// </summary>
        public int ErrorCount { get; private set; }

        public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
        {
            IList<FailureMessageAccessor> failures = failuresAccessor.GetFailureMessages();
            
            if (failures.Count == 0)
                return FailureProcessingResult.Continue;

            foreach (FailureMessageAccessor fma in failures)
            {
                FailureSeverity severity = fma.GetSeverity();

                // 1. XỬ LÝ WARNING
                if (severity == FailureSeverity.Warning)
                {
                    // Ghi lại nội dung cảnh báo
                    string description = fma.GetDescriptionText();
                    if (!string.IsNullOrEmpty(description) && !SuppressedWarnings.Contains(description))
                    {
                        SuppressedWarnings.Add(description);
                    }

                    WarningCount++;

                    // Xóa Warning để Revit không hiện bảng và tiếp tục chạy Transaction
                    failuresAccessor.DeleteWarning(fma);
                }
                // 2. XỬ LÝ ERROR
                else if (severity == FailureSeverity.Error)
                {
                    ErrorCount++;

                    // Thử giải quyết lỗi nếu có thể
                    if (fma.HasResolutions())
                    {
                        try
                        {
                            // Thử resolve với resolution mặc định
                            failuresAccessor.ResolveFailure(fma);
                            continue;
                        }
                        catch
                        {
                            // Không giải quyết được, tiếp tục với RollBack
                        }
                    }

                    // Với lỗi Error không thể giải quyết, rollback
                    return FailureProcessingResult.ProceedWithRollBack;
                }
            }

            return FailureProcessingResult.Continue;
        }

        /// <summary>
        /// Reset trạng thái handler (dùng khi bắt đầu batch mới)
        /// </summary>
        public void Reset()
        {
            SuppressedWarnings.Clear();
            WarningCount = 0;
            ErrorCount = 0;
        }
    }
}
