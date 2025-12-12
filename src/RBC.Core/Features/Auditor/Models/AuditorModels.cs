using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace RBC.Core.Features.Auditor.Models
{
    // Class đại diện cho Layer CAD (Line Style hoặc Text Type) hiển thị lên UI
    public class LayerItem : INotifyPropertyChanged
    {
        public string Name { get; set; }

        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set { _isSelected = value; OnPropertyChanged(); }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string p = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
    }

    // [QUAN TRỌNG]: Tên class chuẩn là BeamAuditResult
    public class BeamAuditResult
    {
        public string Status { get; set; }
        public string ElementId { get; set; }
        public string CadInfo { get; set; }
        public string RevitInfo { get; set; }
    }
}