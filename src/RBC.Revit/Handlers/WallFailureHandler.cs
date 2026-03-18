using System.Collections.Generic;
using Autodesk.Revit.DB;

namespace RBC.Revit.Handlers
{
    public class WallFailureHandler : IFailuresPreprocessor
    {
        // Danh sách lưu lại các Element bị ảnh hưởng bởi Warning (ví dụ bị Unjoin)
        public List<ElementId> WarningElementIds { get; private set; } = new List<ElementId>();
        public List<string> FailureMessages { get; private set; } = new List<string>();

        public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
        {
            IList<FailureMessageAccessor> failures = failuresAccessor.GetFailureMessages();
            if (failures.Count == 0) return FailureProcessingResult.Continue;

            foreach (FailureMessageAccessor fma in failures)
            {
                FailureSeverity severity = fma.GetSeverity();

                // 1. XỬ LÝ WARNING (Bao gồm cả Unjoin Elements)
                if (severity == FailureSeverity.Warning)
                {
                    // Ghi lại ID của đối tượng bị cảnh báo
                    ICollection<ElementId> ids = fma.GetFailingElementIds();
                    foreach (var id in ids)
                    {
                        if (!WarningElementIds.Contains(id))
                        {
                            WarningElementIds.Add(id);
                        }
                    }

                    // Ghi lại nội dung lỗi
                    string desc = fma.GetDescriptionText();
                    if (!FailureMessages.Contains(desc)) FailureMessages.Add(desc);

                    // QUAN TRỌNG: Xóa Warning để Revit không hiện bảng và tiếp tục chạy Transaction
                    failuresAccessor.DeleteWarning(fma);
                }
                // 2. XỬ LÝ ERROR (Lỗi nghiêm trọng không thể bỏ qua)
                else if (severity == FailureSeverity.Error)
                {
                    // Với lỗi Error thực sự, ta buộc phải Rollback
                    return FailureProcessingResult.ProceedWithRollBack;
                }
            }

            return FailureProcessingResult.Continue;
        }
    }
}