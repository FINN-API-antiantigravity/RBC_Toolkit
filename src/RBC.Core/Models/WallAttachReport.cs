using System;

namespace RBC.Core.Models
{
    public enum AttachStatus
    {
        Success,
        NoTargetFound,
        ComplexConflict,
        Error
    }

    public class WallAttachReport
    {
        public string WallId { get; set; }
        public string WallType { get; set; }

        // Base
        public double OldOffset { get; set; }
        public double NewOffset { get; set; }
        public string BaseNote { get; set; }

        // Top (V23.0)
        public double TopOldOffset { get; set; }
        public double TopNewOffset { get; set; }
        public string TopNote { get; set; }

        public AttachStatus Status { get; set; }
        public string Note { get; set; }

        public bool HasChanged => Math.Abs(OldOffset - NewOffset) > 0.001 || Math.Abs(TopOldOffset - TopNewOffset) > 0.001;
    }
}