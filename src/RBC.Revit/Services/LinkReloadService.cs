using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using RBC.Core.Models;

namespace RBC.Revit.Services
{
    /// <summary>
    /// Service chứa toàn bộ logic nghiệp vụ cho việc thu thập và reload liên kết.
    /// </summary>
    public class LinkReloadService
    {
        private readonly Document _doc;

        public LinkReloadService(Document doc)
        {
            _doc = doc;
        }

        #region Thu thập Links

        /// <summary>
        /// Thu thập tất cả RevitLinkType và CADLinkType trong document.
        /// Loại bỏ CAD Import (chỉ giữ lại Link thực sự).
        /// </summary>
        public List<LinkModel> CollectAllLinks()
        {
            var links = new List<LinkModel>();

            // 1. Thu thập Revit Links
            var revitLinks = new FilteredElementCollector(_doc)
                .OfClass(typeof(RevitLinkType))
                .WhereElementIsElementType()
                .Cast<RevitLinkType>()
                .ToList();

            foreach (var rvtLink in revitLinks)
            {
                var linkModel = CreateLinkModelFromRevitLink(rvtLink);
                if (linkModel != null)
                    links.Add(linkModel);
            }

            // 2. Thu thập CAD Links (loại bỏ Import)
            var cadLinks = new FilteredElementCollector(_doc)
                .OfClass(typeof(CADLinkType))
                .WhereElementIsElementType()
                .Cast<CADLinkType>()
                .ToList();

            foreach (var cadLink in cadLinks)
            {
                var linkModel = CreateLinkModelFromCADLink(cadLink);
                if (linkModel != null && linkModel.IsExternalReference)
                    links.Add(linkModel);
            }

            // File lock check đã được bỏ - Revit tự xử lý khi Reload()
            return links;
        }

        /// <summary>
        /// Tạo LinkModel từ RevitLinkType
        /// </summary>
        private LinkModel CreateLinkModelFromRevitLink(RevitLinkType linkType)
        {
            try
            {
                var externalRef = linkType.GetExternalFileReference();
                if (externalRef == null) return null;

                string savedPath = ModelPathUtils.ConvertModelPathToUserVisiblePath(externalRef.GetPath());
                string resolvedPath = ResolveAbsolutePath(savedPath);

                return new LinkModel
                {
                    ElementId = linkType.Id.IntegerValue,
                    LinkName = linkType.Name,
                    Type = LinkType.Revit,
                    SavedPath = savedPath,
                    ResolvedPath = resolvedPath,
                    CurrentStatus = ConvertToLinkLoadStatus(externalRef.GetLinkedFileStatus()),
                    IsExternalReference = true
                };
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Tạo LinkModel từ CADLinkType (chỉ Link, không phải Import)
        /// </summary>
        private LinkModel CreateLinkModelFromCADLink(CADLinkType linkType)
        {
            try
            {
                var externalRef = linkType.GetExternalFileReference();
                
                // Kiểm tra xem có phải là External Reference không (loại bỏ Import)
                bool isExternal = externalRef != null && 
                                  externalRef.GetLinkedFileStatus() != LinkedFileStatus.Invalid;

                if (!isExternal) 
                {
                    return new LinkModel
                    {
                        ElementId = linkType.Id.IntegerValue,
                        LinkName = linkType.Name,
                        Type = LinkType.CAD,
                        IsExternalReference = false // Đây là Import, sẽ bị lọc bỏ
                    };
                }

                string savedPath = ModelPathUtils.ConvertModelPathToUserVisiblePath(externalRef.GetPath());
                string resolvedPath = ResolveAbsolutePath(savedPath);

                return new LinkModel
                {
                    ElementId = linkType.Id.IntegerValue,
                    LinkName = linkType.Name,
                    Type = LinkType.CAD,
                    SavedPath = savedPath,
                    ResolvedPath = resolvedPath,
                    CurrentStatus = ConvertToLinkLoadStatus(externalRef.GetLinkedFileStatus()),
                    IsExternalReference = true
                };
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Chuyển đổi LinkedFileStatus của Revit API sang enum LinkLoadStatus
        /// </summary>
        private LinkLoadStatus ConvertToLinkLoadStatus(LinkedFileStatus status)
        {
            return status switch
            {
                LinkedFileStatus.Loaded => LinkLoadStatus.Loaded,
                LinkedFileStatus.Unloaded => LinkLoadStatus.Unloaded,
                LinkedFileStatus.NotFound => LinkLoadStatus.NotFound,
                LinkedFileStatus.LocallyUnloaded => LinkLoadStatus.LocallyUnloaded,
                LinkedFileStatus.InClosedWorkset => LinkLoadStatus.InClosedWorkset,
                _ => LinkLoadStatus.Unknown
            };
        }

        /// <summary>
        /// Giải quyết đường dẫn tương đối thành đường dẫn tuyệt đối
        /// </summary>
        private string ResolveAbsolutePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;

            // Nếu đã là đường dẫn tuyệt đối
            if (Path.IsPathRooted(path)) return path;

            // Giải quyết đường dẫn tương đối dựa trên vị trí file chủ
            try
            {
                string hostPath = _doc.PathName;
                if (!string.IsNullOrEmpty(hostPath))
                {
                    string hostDir = Path.GetDirectoryName(hostPath);
                    return Path.GetFullPath(Path.Combine(hostDir, path));
                }
            }
            catch { }

            return path;
        }

        #endregion

        #region Kiểm tra File Lock

        /// <summary>
        /// Kiểm tra xem file có đang bị khóa bởi tiến trình khác không.
        /// </summary>
        public bool IsFileLocked(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                return false;

            try
            {
                // Thử mở file với quyền Read và chia sẻ quyền ReadWrite
                // Nếu file bị khóa độc quyền bởi tiến trình khác, sẽ throw IOException
                using (FileStream stream = File.Open(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    return false;
                }
            }
            catch (IOException)
            {
                return true;
            }
            catch
            {
                return false;
            }
        }

        #endregion

        #region Reload Links

        /// <summary>
        /// Reload một RevitLinkType cụ thể
        /// </summary>
        public void ReloadRevitLink(Document doc, ElementId linkId, LinkModel linkModel)
        {
            var linkType = doc.GetElement(linkId) as RevitLinkType;
            if (linkType == null)
            {
                linkModel.OperationStatus = OperationResult.Failed;
                linkModel.Message = "Không tìm thấy element";
                return;
            }

            try
            {
                // Kiểm tra file có tồn tại không
                if (!string.IsNullOrEmpty(linkModel.ResolvedPath) && !File.Exists(linkModel.ResolvedPath))
                {
                    linkModel.OperationStatus = OperationResult.Failed;
                    linkModel.Message = "File không tồn tại";
                    return;
                }

                // Kiểm tra file lock
                if (linkModel.IsFileLocked)
                {
                    linkModel.OperationStatus = OperationResult.Failed;
                    linkModel.Message = "File đang bị khóa";
                    return;
                }

                // Thử Reload
                var result = linkType.Reload();
                
                if (result.LoadResult == LinkLoadResultType.LinkLoaded)
                {
                    linkModel.OperationStatus = OperationResult.Success;
                    linkModel.Message = "Đã reload thành công";
                }
                else
                {
                    // Thử LoadFrom nếu Reload thất bại
                    if (!string.IsNullOrEmpty(linkModel.ResolvedPath) && File.Exists(linkModel.ResolvedPath))
                    {
                        var modelPath = ModelPathUtils.ConvertUserVisiblePathToModelPath(linkModel.ResolvedPath);
                        result = linkType.LoadFrom(modelPath, new WorksetConfiguration());
                        
                        if (result.LoadResult == LinkLoadResultType.LinkLoaded)
                        {
                            linkModel.OperationStatus = OperationResult.Success;
                            linkModel.Message = "Đã reload từ đường dẫn mới";
                        }
                        else
                        {
                            linkModel.OperationStatus = OperationResult.Failed;
                            linkModel.Message = $"Lỗi: {result.LoadResult}";
                        }
                    }
                    else
                    {
                        linkModel.OperationStatus = OperationResult.Failed;
                        linkModel.Message = $"Lỗi: {result.LoadResult}";
                    }
                }
            }
            catch (Exception ex)
            {
                linkModel.OperationStatus = OperationResult.Failed;
                linkModel.Message = $"Exception: {ex.Message}";
            }
        }

        /// <summary>
        /// Reload một CADLinkType cụ thể
        /// </summary>
        public void ReloadCADLink(Document doc, ElementId linkId, LinkModel linkModel)
        {
            var linkType = doc.GetElement(linkId) as CADLinkType;
            if (linkType == null)
            {
                linkModel.OperationStatus = OperationResult.Failed;
                linkModel.Message = "Không tìm thấy element";
                return;
            }

            try
            {
                // Kiểm tra file có tồn tại không
                if (!string.IsNullOrEmpty(linkModel.ResolvedPath) && !File.Exists(linkModel.ResolvedPath))
                {
                    linkModel.OperationStatus = OperationResult.Failed;
                    linkModel.Message = "File không tồn tại";
                    return;
                }

                // Kiểm tra file lock
                if (linkModel.IsFileLocked)
                {
                    linkModel.OperationStatus = OperationResult.Failed;
                    linkModel.Message = "File đang bị khóa";
                    return;
                }

                // Reload CAD Link - Sử dụng Reload() method
                var externalRef = linkType.GetExternalFileReference();
                if (externalRef != null && externalRef.GetLinkedFileStatus() != LinkedFileStatus.Invalid)
                {
                    // CADLinkType sử dụng Reload() không tham số
                    linkType.Reload();
                    
                    linkModel.OperationStatus = OperationResult.Success;
                    linkModel.Message = "Đã reload thành công";
                }
                else
                {
                    linkModel.OperationStatus = OperationResult.Failed;
                    linkModel.Message = "Không có External Reference hợp lệ";
                }
            }
            catch (Exception ex)
            {
                linkModel.OperationStatus = OperationResult.Failed;
                linkModel.Message = $"Exception: {ex.Message}";
            }
        }

        #endregion
    }
}
