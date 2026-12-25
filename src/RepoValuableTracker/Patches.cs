using HarmonyLib;

namespace RepoValuableTracker
{
    /// <summary>
    /// Точечные Harmony-«маячки»: не меняют логику игры, только сообщают трекеру
    /// причину исчезновения вещи или факт её поглощения коробкой-накопителем.
    /// </summary>
    internal static class Patches
    {
        // Поломка/уничтожение уроном, падением и т.п.: DestroyObject -> dead=true -> (позже) DestroyPhysGrabObject.
        [HarmonyPatch(typeof(PhysGrabObjectImpactDetector), "DestroyObject")]
        internal static class ImpactDestroyObject
        {
            [HarmonyPrefix]
            private static void Prefix(PhysGrabObjectImpactDetector __instance)
            {
                try
                {
                    var va = __instance != null ? __instance.GetComponent<ValuableObject>() : null;
                    if (va != null) TrackerBehaviour.Instance?.NotifyDestroy(va, DestroyKind.Broken);
                }
                catch { /* мод не должен ломать игру */ }
            }
        }

        [HarmonyPatch(typeof(PhysGrabObjectImpactDetector), "DestroyObjectRPC")]
        internal static class ImpactDestroyObjectRpc
        {
            [HarmonyPrefix]
            private static void Prefix(PhysGrabObjectImpactDetector __instance)
            {
                try
                {
                    var va = __instance != null ? __instance.GetComponent<ValuableObject>() : null;
                    if (va != null) TrackerBehaviour.Instance?.NotifyDestroy(va, DestroyKind.Broken);
                }
                catch { /* ignore */ }
            }
        }

        // Урон цене до вычитания: BreakRPC(float valueLost, Vector3 _contactPoint, int breakLevel, bool _loseValue, PhotonMessageInfo _info).
        // Префикс нужен только для отладочного лога «цена до удара».
        [HarmonyPatch(typeof(PhysGrabObjectImpactDetector), "BreakRPC")]
        internal static class ImpactBreakRpc
        {
            [HarmonyPrefix]
            private static void Prefix(PhysGrabObjectImpactDetector __instance, bool __3)
            {
                try
                {
                    if (!__3 || __instance == null) return;
                    var va = __instance.GetComponent<ValuableObject>();
                    if (va != null) TrackerBehaviour.Instance?.NotifyPreBreak(va);
                }
                catch { /* ignore */ }
            }
        }

        // Извлечение/уборка игры: DestroyPhysGrabObject (хост) и его RPC (клиенты).
        // Сюда же приходит уничтожение ценности при поглощении коробкой и уничтожение самой коробки.
        [HarmonyPatch(typeof(PhysGrabObject), "DestroyPhysGrabObject")]
        internal static class PhysDestroyPhysGrabObject
        {
            [HarmonyPrefix]
            private static void Prefix(PhysGrabObject __instance)
            {
                try
                {
                    if (__instance == null) return;
                    var va = __instance.GetComponent<ValuableObject>();
                    if (va != null) TrackerBehaviour.Instance?.NotifyDestroy(va, DestroyKind.Extract);
                    var box = __instance.GetComponent<ItemValuableBox>();
                    if (box != null) TrackerBehaviour.Instance?.NotifyBoxDestroy(box);
                }
                catch { /* ignore */ }
            }
        }

        [HarmonyPatch(typeof(PhysGrabObject), "DestroyPhysGrabObjectRPC")]
        internal static class PhysDestroyPhysGrabObjectRpc
        {
            [HarmonyPrefix]
            private static void Prefix(PhysGrabObject __instance)
            {
                try
                {
                    if (__instance == null) return;
                    var va = __instance.GetComponent<ValuableObject>();
                    if (va != null) TrackerBehaviour.Instance?.NotifyDestroy(va, DestroyKind.Extract);
                    var box = __instance.GetComponent<ItemValuableBox>();
                    if (box != null) TrackerBehaviour.Instance?.NotifyBoxDestroy(box);
                }
                catch { /* ignore */ }
            }
        }

        // Коробка-накопитель поглощает ценность: ценность уничтожается через DestroyPhysGrabObject,
        // но это НЕ продажа — деньги переезжают в CurrentValue коробки. Помечаем до уничтожения.
        [HarmonyPatch(typeof(ItemValuableBox), "StartAbsorbLocal")]
        internal static class BoxStartAbsorbLocal
        {
            [HarmonyPrefix]
            private static void Prefix(ItemValuableBox __instance, PhysGrabObject target)
            {
                try
                {
                    if (__instance == null) return;
                    var va = target != null ? target.GetComponent<ValuableObject>() : null;
                    TrackerBehaviour.Instance?.NotifyAbsorb(__instance, va);
                }
                catch { /* ignore */ }
            }
        }
    }
}
