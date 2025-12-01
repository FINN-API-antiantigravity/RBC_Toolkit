using System.Collections.Generic;
using Autodesk.Revit.DB;

namespace RBC.Revit.Services
{
    public enum ScoutDecision { FastPath, SlowPath, Ignore, Error }
    public class ScoutResult
    {
        public ScoutDecision Decision { get; set; }
        public double AverageElevation { get; set; }
        public List<Reference> Candidates { get; set; } = new List<Reference>();
        public double MaxDistance { get; set; }
        public string Message { get; set; }
    }
}