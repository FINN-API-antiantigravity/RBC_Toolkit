using System;
using Autodesk.Revit.DB;
using RBC.Core.Models;
using RBC.Core.Features.Auditor.Models; // Thêm dòng này để hiểu BeamAuditResult

namespace RBC.Revit.Models
{
    // Class bọc Dầm Revit để xử lý hình học 2D
    public class BeamV30Data
    {
        public FamilyInstance Beam { get; }
        public ElementId TypeId { get; }
        public BeamVectorOrientation Orientation { get; }
        public Curve FlatCenterLine { get; }
        public XYZ FlatVector { get; }
        public double BValue { get; }

        public BeamV30Data(FamilyInstance beam)
        {
            this.Beam = beam;
            this.TypeId = beam.GetTypeId();
            // Lấy tham số b hoặc Width
            this.BValue = GetParamValue(beam, "b") ?? GetParamValue(beam, "Width") ?? 0;

            LocationCurve loc = beam.Location as LocationCurve;
            if (loc != null && loc.Curve != null)
            {
                XYZ p1 = Flatten(loc.Curve.GetEndPoint(0));
                XYZ p2 = Flatten(loc.Curve.GetEndPoint(1));
                this.FlatCenterLine = Line.CreateBound(p1, p2);
                this.FlatVector = (p2 - p1).Normalize();
                this.Orientation = GetOrientation(this.FlatVector);
            }
            else
            {
                this.Orientation = BeamVectorOrientation.Unknown;
            }
        }

        private double? GetParamValue(Element e, string name)
        {
            Parameter p = e.LookupParameter(name);
            if (p == null && e is FamilyInstance fi) p = fi.Symbol.LookupParameter(name);
            return (p != null && p.StorageType == StorageType.Double) ? p.AsDouble() : (double?)null;
        }

        private XYZ Flatten(XYZ p) => new XYZ(p.X, p.Y, 0);
        private BeamVectorOrientation GetOrientation(XYZ v)
        {
            if (Math.Abs(v.DotProduct(XYZ.BasisX)) > 0.99) return BeamVectorOrientation.Horizontal;
            if (Math.Abs(v.DotProduct(XYZ.BasisY)) > 0.99) return BeamVectorOrientation.Vertical;
            return BeamVectorOrientation.Angled;
        }
    }

    // Class bọc Text CAD
    public class CadTextItem
    {
        public TextElement TextEl { get; set; }
        public string BeamSizeText { get; set; }
        public double WidthMM { get; set; }
        public double HeightMM { get; set; }
        public XYZ FlatCenter { get; set; }
        public XYZ FlatVector { get; set; }
        public bool IsSimpleSize { get; set; } = false;
    }

    // Class tổng hợp để xử lý logic
    public class BeamAuditData
    {
        public BeamV30Data BeamData { get; }
        public CadTextItem MatchedCadText { get; set; }
        public BeamAuditStatus Status { get; set; }

        // [FIX]: Sửa AuditResultItem thành BeamAuditResult
        public BeamAuditResult ErrorResult { get; set; }

        public BeamAuditData(BeamV30Data beam)
        {
            BeamData = beam;
            Status = BeamAuditStatus.Pending;
        }
    }
}