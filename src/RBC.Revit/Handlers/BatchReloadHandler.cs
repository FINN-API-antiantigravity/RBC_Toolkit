using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RBC.Core.Models;
using RBC.Revit.Services;
using RBC.UI.ViewModels;

namespace RBC.Revit.Handlers
{
    /// <summary>
    /// External Event Handler cho phép gọi Revit API từ ViewModel.
    /// FIXED: Reload links KHÔNG cần Transaction - API đặc biệt của Revit
    /// </summary>
    public class BatchReloadHandler : IExternalEventHandler
    {
        public BatchReloadViewModel ViewModel { get; set; }
        public Action OnReloadComplete { get; set; }
        public bool ReloadSelectedOnly { get; set; }

        public void Execute(UIApplication app)
        {
            if (ViewModel == null || ViewModel.Links == null || ViewModel.Links.Count == 0)
            {
                OnReloadComplete?.Invoke();
                return;
            }

            Document doc = app.ActiveUIDocument?.Document;
            if (doc == null)
            {
                OnReloadComplete?.Invoke();
                return;
            }

            // Lấy danh sách links cần reload
            var linksToReload = ReloadSelectedOnly
                ? ViewModel.Links.Where(l => l.IsSelected && l.OperationStatus == OperationResult.Pending).ToList()
                : ViewModel.Links.Where(l => l.OperationStatus == OperationResult.Pending).ToList();

            if (linksToReload.Count == 0)
            {
                OnReloadComplete?.Invoke();
                return;
            }

            int successCount = 0;
            int failCount = 0;

            // KHÔNG dùng Transaction cho Reload - API đặc biệt
            foreach (var link in linksToReload)
            {
                try
                {
                    ElementId linkId = new ElementId(link.ElementId);

                    if (link.Type == LinkType.Revit)
                    {
                        ReloadRevitLink(doc, linkId, link);
                    }
                    else if (link.Type == LinkType.CAD)
                    {
                        ReloadCADLink(doc, linkId, link);
                    }
                    else
                    {
                        link.OperationStatus = OperationResult.Skipped;
                        link.Message = "Loại không hỗ trợ";
                    }

                    if (link.OperationStatus == OperationResult.Success)
                        successCount++;
                    else if (link.OperationStatus == OperationResult.Failed)
                        failCount++;
                }
                catch (Exception ex)
                {
                    link.OperationStatus = OperationResult.Failed;
                    link.Message = ex.Message;
                    failCount++;
                }
            }

            // Callback để cập nhật UI
            OnReloadComplete?.Invoke();
        }

        private void ReloadRevitLink(Document doc, ElementId linkId, LinkModel linkModel)
        {
            var linkType = doc.GetElement(linkId) as RevitLinkType;
            if (linkType == null)
            {
                linkModel.OperationStatus = OperationResult.Failed;
                linkModel.Message = "Không tìm thấy";
                return;
            }

            try
            {
                var result = linkType.Reload();
                
                if (result.LoadResult == LinkLoadResultType.LinkLoaded)
                {
                    linkModel.OperationStatus = OperationResult.Success;
                    linkModel.Message = "Thành công";
                }
                else
                {
                    linkModel.OperationStatus = OperationResult.Failed;
                    linkModel.Message = result.LoadResult.ToString();
                }
            }
            catch (Exception ex)
            {
                linkModel.OperationStatus = OperationResult.Failed;
                linkModel.Message = ex.Message;
            }
        }

        private void ReloadCADLink(Document doc, ElementId linkId, LinkModel linkModel)
        {
            var linkType = doc.GetElement(linkId) as CADLinkType;
            if (linkType == null)
            {
                linkModel.OperationStatus = OperationResult.Failed;
                linkModel.Message = "Không tìm thấy";
                return;
            }

            try
            {
                linkType.Reload();
                linkModel.OperationStatus = OperationResult.Success;
                linkModel.Message = "Thành công";
            }
            catch (Exception ex)
            {
                linkModel.OperationStatus = OperationResult.Failed;
                linkModel.Message = ex.Message;
            }
        }

        public string GetName() => "RBC Batch Reload Handler";
    }
}
