using System.Collections.Generic;
using RBC.Core.Features.Auditor.Models;

namespace RBC.Core.Interfaces
{
    public interface IAuditorService
    {
        List<string> GetExplodedLineStyles();
        List<string> GetVisibleTextTypes();
        List<BeamAuditResult> RunAudit(List<string> selectedLines, List<string> selectedTexts, double toleranceFeet, double cadUnitMultiplier);

        // [MỚI] Hàm tô màu dầm
        void ColorizeElements(List<BeamAuditResult> results);
    }
}
