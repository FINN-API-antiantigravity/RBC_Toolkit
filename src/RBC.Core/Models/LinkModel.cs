using RBC.Core.Mvvm;

namespace RBC.Core.Models
{
    /// <summary>
    /// Loại liên kết trong Revit
    /// </summary>
    public enum LinkType
    {
        Revit,
        CAD,
        IFC
    }

    /// <summary>
    /// Trạng thái tải của liên kết (từ Revit API LinkedFileStatus)
    /// </summary>
    public enum LinkLoadStatus
    {
        Loaded,
        Unloaded,
        NotFound,
        LocallyUnloaded,
        InClosedWorkset,
        Unknown
    }

    /// <summary>
    /// Kết quả của thao tác Reload
    /// </summary>
    public enum OperationResult
    {
        Pending,
        Success,
        Failed,
        Skipped
    }

    /// <summary>
    /// Model đại diện cho một liên kết (RevitLinkType hoặc CADLinkType) trong dự án.
    /// Sử dụng cho binding với WPF DataGrid và theo dõi trạng thái reload.
    /// </summary>
    public class LinkModel : BaseViewModel
    {
        // --- Thông tin định danh ---
        
        /// <summary>
        /// ElementId của liên kết trong Revit (dùng để truy xuất lại trong Transaction)
        /// </summary>
        public int ElementId { get; set; }

        /// <summary>
        /// Tên hiển thị của liên kết
        /// </summary>
        public string LinkName { get; set; }

        /// <summary>
        /// Loại liên kết: Revit, CAD, hoặc IFC
        /// </summary>
        public LinkType Type { get; set; }

        // --- Thông tin đường dẫn ---

        /// <summary>
        /// Đường dẫn được lưu trong Revit (có thể là tương đối)
        /// </summary>
        public string SavedPath { get; set; }

        /// <summary>
        /// Đường dẫn thực tế trên đĩa (sau khi giải quyết đường dẫn tương đối)
        /// </summary>
        public string ResolvedPath { get; set; }

        // --- Trạng thái ---

        /// <summary>
        /// Trạng thái tải ban đầu của liên kết
        /// </summary>
        public LinkLoadStatus CurrentStatus { get; set; }

        private OperationResult _operationStatus = OperationResult.Pending;
        /// <summary>
        /// Kết quả của thao tác Reload (Pending, Success, Failed, Skipped)
        /// </summary>
        public OperationResult OperationStatus
        {
            get => _operationStatus;
            set => SetProperty(ref _operationStatus, value);
        }

        private string _message;
        /// <summary>
        /// Thông báo chi tiết (lỗi hoặc thành công)
        /// </summary>
        public string Message
        {
            get => _message;
            set => SetProperty(ref _message, value);
        }

        // --- Cờ kiểm tra ---

        /// <summary>
        /// True nếu file đang bị khóa bởi tiến trình khác
        /// </summary>
        public bool IsFileLocked { get; set; }

        /// <summary>
        /// True nếu là Link thực sự (có ExternalFileReference), False nếu là Import
        /// </summary>
        public bool IsExternalReference { get; set; }

        private bool _isSelected = true;
        /// <summary>
        /// Cho phép người dùng chọn/bỏ chọn để reload
        /// </summary>
        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }

        // --- Hiển thị cho UI ---

        /// <summary>
        /// Icon type cho hiển thị (RVT, DWG, IFC)
        /// </summary>
        public string TypeDisplay => Type switch
        {
            LinkType.Revit => "RVT",
            LinkType.CAD => "CAD",
            LinkType.IFC => "IFC",
            _ => "?"
        };

        /// <summary>
        /// Màu hiển thị dựa trên kết quả
        /// </summary>
        public string StatusColor => OperationStatus switch
        {
            OperationResult.Success => "#27AE60",  // Xanh lá
            OperationResult.Failed => "#E74C3C",   // Đỏ
            OperationResult.Skipped => "#F39C12",  // Vàng cam
            _ => "#7F8C8D"                         // Xám (Pending)
        };
    }
}
