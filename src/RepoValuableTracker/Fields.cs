using System.Reflection;
using HarmonyLib;

namespace RepoValuableTracker
{
    /// <summary>Доступ к internal-полям игры через reflection (только чтение, без патчей).</summary>
    internal static class ValuableFields
    {
        private static readonly FieldInfo FCurrent = AccessTools.Field(typeof(ValuableObject), "dollarValueCurrent");
        private static readonly FieldInfo FOriginal = AccessTools.Field(typeof(ValuableObject), "dollarValueOriginal");
        private static readonly FieldInfo FCommitted = AccessTools.Field(typeof(ValuableObject), "committedToExtraction");

        public static float GetCurrent(ValuableObject v)
        {
            if (v == null || FCurrent == null) return 0f;
            return (float)FCurrent.GetValue(v);
        }

        public static float GetOriginal(ValuableObject v)
        {
            if (v == null || FOriginal == null) return 0f;
            return (float)FOriginal.GetValue(v);
        }

        public static bool GetCommitted(ValuableObject v)
        {
            if (v == null || FCommitted == null) return false;
            return (bool)FCommitted.GetValue(v);
        }

        public static bool Ok => FCurrent != null && FOriginal != null && FCommitted != null;
    }
}
