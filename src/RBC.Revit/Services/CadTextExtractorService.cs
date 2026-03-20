using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using RBC.Core.Models;

namespace RBC.Revit.Services
{
    /// <summary>
    /// V1.0 — Dịch vụ đọc text từ file DWG/DXF trực tiếp bằng ACadSharp.
    /// Bypass hoàn toàn Revit API (không cần Explode).
    /// Xử lý 4 Blind Spots: File Lock, Transform, Nested Block, MText Regex.
    /// </summary>
    public class CadTextExtractorService
    {
        // Regex biên dịch sẵn để strip MText formatting codes
        // Xử lý: \A1; \H0.7x; \f...; \P (xuống dòng); {...} (nhóm format)
        private static readonly Regex MTextFormatRegex = new Regex(
            @"\\[A-Za-z][^;]*;|\{|\}",
            RegexOptions.Compiled);

        // Hằng số chuyển đổi đơn vị
        private const double MM_TO_FEET = 1.0 / 304.8;

        #region Public API

        /// <summary>
        /// Đọc tất cả text entities từ file DWG/DXF.
        /// Tọa độ trả về ở hệ CAD gốc (chưa transform sang Revit).
        /// </summary>
        public List<CadTextInfo> ExtractAllTexts(string filePath)
        {
            return ExtractTextsInternal(filePath, layerFilter: null);
        }

        /// <summary>
        /// Đọc text entities từ layer chỉ định.
        /// </summary>
        public List<CadTextInfo> ExtractTextsByLayer(string filePath, string layerName)
        {
            return ExtractTextsInternal(filePath, layerFilter: layerName);
        }

        /// <summary>
        /// Đọc text + transform sang hệ tọa độ Revit.
        /// transformValues: mảng 12 số [BasisX(3), BasisY(3), BasisZ(3), Origin(3)]
        /// từ ImportInstance.GetTotalTransform()
        /// </summary>
        public List<CadTextInfo> ExtractTextsWithTransform(
            string filePath, double[] transformValues, double cadUnitToMm = 1.0)
        {
            var texts = ExtractTextsInternal(filePath, layerFilter: null);

            foreach (var t in texts)
            {
                // 1. Convert CAD units → mm → feet
                double x = t.Position[0] * cadUnitToMm * MM_TO_FEET;
                double y = t.Position[1] * cadUnitToMm * MM_TO_FEET;
                double z = t.Position[2] * cadUnitToMm * MM_TO_FEET;

                // 2. Apply Revit transform matrix (Affine: M * P + Origin)
                if (transformValues != null && transformValues.Length >= 12)
                {
                    double bx0 = transformValues[0], bx1 = transformValues[1], bx2 = transformValues[2];
                    double by0 = transformValues[3], by1 = transformValues[4], by2 = transformValues[5];
                    double bz0 = transformValues[6], bz1 = transformValues[7], bz2 = transformValues[8];
                    double ox = transformValues[9], oy = transformValues[10], oz = transformValues[11];

                    double rx = bx0 * x + by0 * y + bz0 * z + ox;
                    double ry = bx1 * x + by1 * y + bz1 * z + oy;
                    double rz = bx2 * x + by2 * y + bz2 * z + oz;

                    t.Position = new[] { rx, ry, rz };
                }
                else
                {
                    t.Position = new[] { x, y, z };
                }

                // 3. Convert text height
                t.Height = t.Height * cadUnitToMm * MM_TO_FEET;
            }

            return texts;
        }

        /// <summary>
        /// Tìm text nằm gần một điểm (trong bán kính, đơn vị feet).
        /// </summary>
        public List<CadTextInfo> FindTextsNearPoint(
            List<CadTextInfo> allTexts, double[] point, double radiusFeet)
        {
            double r2 = radiusFeet * radiusFeet;
            return allTexts.Where(t =>
            {
                double dx = t.Position[0] - point[0];
                double dy = t.Position[1] - point[1];
                return (dx * dx + dy * dy) <= r2;
            }).ToList();
        }

        /// <summary>
        /// Lấy danh sách tất cả layers có chứa text.
        /// </summary>
        public List<string> GetTextLayers(string filePath)
        {
            var texts = ExtractAllTexts(filePath);
            return texts.Select(t => t.LayerName)
                        .Where(l => !string.IsNullOrEmpty(l))
                        .Distinct()
                        .OrderBy(l => l)
                        .ToList();
        }

        #endregion

        #region Internal — ACadSharp Parser

        private List<CadTextInfo> ExtractTextsInternal(string filePath, string layerFilter)
        {
            var results = new List<CadTextInfo>();

            // Blind Spot #1: FileShare.ReadWrite — bypass Revit file lock
            CadDocument cadDoc;
            using (var stream = new FileStream(filePath, FileMode.Open,
                FileAccess.Read, FileShare.ReadWrite))
            {
                string ext = Path.GetExtension(filePath).ToLowerInvariant();
                if (ext == ".dxf")
                {
                    using (var reader = new DxfReader(stream))
                        cadDoc = reader.Read();
                }
                else // .dwg mặc định
                {
                    using (var reader = new DwgReader(stream))
                        cadDoc = reader.Read();
                }
            }

            // Quét Model Space entities
            if (cadDoc.Entities != null)
            {
                foreach (var entity in cadDoc.Entities)
                {
                    ProcessEntity(entity, layerFilter, results);
                }
            }

            return results;
        }

        /// <summary>
        /// Xử lý 1 entity — hỗ trợ recursive cho Insert (Block Reference).
        /// Blind Spot #3: Nested Block Recursion
        /// </summary>
        private void ProcessEntity(Entity entity, string layerFilter,
            List<CadTextInfo> results, int depth = 0)
        {
            if (depth > 10) return; // Safety: tránh infinite recursion

            // TEXT entity (DTEXT — single line)
            if (entity is TextEntity text)
            {
                string layer = text.Layer?.Name ?? "";
                if (!IsLayerMatch(layer, layerFilter))
                    return;

                results.Add(new CadTextInfo
                {
                    Content = text.Value ?? "",
                    LayerName = layer,
                    Position = new[] { text.InsertPoint.X, text.InsertPoint.Y, text.InsertPoint.Z },
                    Rotation = text.Rotation,
                    Height = text.Height,
                    EntityType = "TEXT",
                    FontName = text.Style?.Name ?? ""
                });
            }
            // MTEXT entity (multi-line text)
            else if (entity is MText mtext)
            {
                string layer = mtext.Layer?.Name ?? "";
                if (!IsLayerMatch(layer, layerFilter))
                    return;

                results.Add(new CadTextInfo
                {
                    Content = StripMTextFormatting(mtext.Value ?? ""),
                    LayerName = layer,
                    Position = new[] { mtext.InsertPoint.X, mtext.InsertPoint.Y, mtext.InsertPoint.Z },
                    Rotation = mtext.Rotation,
                    Height = mtext.Height,
                    EntityType = "MTEXT",
                    FontName = mtext.Style?.Name ?? ""
                });
            }
            // INSERT entity (Block Reference) — Blind Spot #3
            else if (entity is Insert insert)
            {
                // Luồng 1: Đọc Attributes (giá trị thực từ user nhập)
                if (insert.Attributes != null)
                {
                    foreach (var attrib in insert.Attributes)
                    {
                        string layer = attrib.Layer?.Name ?? insert.Layer?.Name ?? "";
                        if (!IsLayerMatch(layer, layerFilter))
                            continue;

                        // Tính tọa độ attribute trong WCS
                        // (attribute position đã ở WCS nếu lấy từ Insert.Attributes)
                        results.Add(new CadTextInfo
                        {
                            Content = attrib.Value ?? "",
                            LayerName = layer,
                            Position = new[] { attrib.InsertPoint.X, attrib.InsertPoint.Y, attrib.InsertPoint.Z },
                            Rotation = attrib.Rotation,
                            Height = attrib.Height,
                            EntityType = "ATTRIB",
                            FontName = attrib.Style?.Name ?? ""
                        });
                    }
                }

                // Luồng 2: Đọc text cứng bên trong Block Definition
                if (insert.Block?.Entities != null)
                {
                    foreach (var blockEntity in insert.Block.Entities)
                    {
                        ProcessEntity(blockEntity, layerFilter, results, depth + 1);
                    }
                }
            }
        }

        #endregion

        #region Helpers

        /// <summary>
        /// Strip MText formatting codes → plain text.
        /// Blind Spot #3: MText Formatting Stripping Engine.
        /// Ví dụ: "\A1;{\H0.7x;\S1/9;}Hello\PWorld" → "Hello\nWorld"
        /// </summary>
        private string StripMTextFormatting(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";

            // Thay \P bằng newline trước khi strip
            string result = raw.Replace("\\P", "\n").Replace("\\p", "\n");

            // Strip tất cả format codes
            result = MTextFormatRegex.Replace(result, "");

            // Clean up spaces thừa
            result = result.Trim();

            return result;
        }

        /// <summary>
        /// Kiểm tra layer có khớp filter không (null = all layers).
        /// </summary>
        private bool IsLayerMatch(string layer, string filter)
        {
            if (string.IsNullOrEmpty(filter)) return true;
            return string.Equals(layer, filter, StringComparison.OrdinalIgnoreCase);
        }

        #endregion
    }
}
