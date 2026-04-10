using Autodesk.Revit.DB;

namespace RBC.Revit.Helpers
{
    /// <summary>
    /// Helper class xử lý tương thích ElementId giữa Revit 2023 và 2024+.
    /// </summary>
    public static class ElementIdHelper
    {
        public static long GetIdValue(ElementId id)
        {
#pragma warning disable CS0618
            return id.IntegerValue;
#pragma warning restore CS0618
        }

        public static ElementId CreateId(long id)
        {
            return new ElementId((int)id);
        }
    }
}
