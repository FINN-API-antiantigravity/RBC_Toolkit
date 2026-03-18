using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI.Selection;

namespace RBC.Revit.Utils
{
    /// <summary>
    /// Filter to select elements matching a specific Category AND Element Type
    /// </summary>
    public class CategoryAndTypeSelectionFilter : ISelectionFilter
    {
        private readonly BuiltInCategory _targetCategory;
        private readonly ElementId _targetTypeId;
        private readonly bool _allowReference;

        public CategoryAndTypeSelectionFilter(BuiltInCategory targetCategory, ElementId targetTypeId, bool allowReference = true)
        {
            _targetCategory = targetCategory;
            _targetTypeId = targetTypeId;
            _allowReference = allowReference;
        }

        public bool AllowElement(Element elem)
        {
            if (elem == null || elem.Category == null) return false;

#pragma warning disable CS0618 // Type or member is obsolete
            if (elem.Category.Id.IntegerValue != (int)_targetCategory) return false;
#pragma warning restore CS0618

            // Check if Type ID matches
            return elem.GetTypeId() == _targetTypeId;
        }

        public bool AllowReference(Reference reference, XYZ position)
        {
            return _allowReference;
        }
    }

    /// <summary>
    /// Filter to select elements matching a specific Category only
    /// </summary>
    public class CategorySelectionFilter : ISelectionFilter
    {
        private readonly BuiltInCategory _targetCategory;

        public CategorySelectionFilter(BuiltInCategory targetCategory)
        {
            _targetCategory = targetCategory;
        }

        public bool AllowElement(Element elem)
        {
#pragma warning disable CS0618
            return elem != null && elem.Category != null && elem.Category.Id.IntegerValue == (int)_targetCategory;
#pragma warning restore CS0618
        }

        public bool AllowReference(Reference reference, XYZ position) => false;
    }

    /// <summary>
    /// Filter to select elements matching a specific Type ID only
    /// </summary>
    public class SpecificTypeSelectionFilter : ISelectionFilter
    {
        private readonly ElementId _targetTypeId;

        public SpecificTypeSelectionFilter(ElementId targetTypeId)
        {
            _targetTypeId = targetTypeId;
        }

        public bool AllowElement(Element elem)
        {
            return elem != null && elem.GetTypeId() == _targetTypeId;
        }

        public bool AllowReference(Reference reference, XYZ position) => false;
    }
}
