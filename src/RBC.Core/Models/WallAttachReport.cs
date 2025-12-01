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
        public double OldOffset { get; set; }
        public double NewOffset { get; set; }
        public AttachStatus Status { get; set; }
        public string Note { get; set; }

        public bool HasChanged => Math.Abs(OldOffset - NewOffset) > 0.001;
    }
}