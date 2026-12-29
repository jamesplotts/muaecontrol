using System;
using System.Reflection;
using HarmonyLib;
using Model;
using Model.AI;
using UI.Builder;
using UI.CarInspector;
using UnityEngine;

namespace MuAeControl
{
    internal static class Patches
    {
        private static readonly FieldInfo CarInspectorCarField =
            AccessTools.Field(typeof(CarInspector), "_car");

        internal static Car GetInspectorCar(CarInspector inspector)
        {
            return inspector != null ? CarInspectorCarField?.GetValue(inspector) as Car : null;
        }

        // 1. Add the "MU Engineer" tab to CarInspector for DieselLocomotive only.
        [HarmonyPatch(typeof(CarInspector), "BuildContent")]
        internal static class CarInspectorBuildContentPatch
        {
            internal static CarInspector ActiveInspector;

            private static void Prefix(CarInspector __instance)
            {
                ActiveInspector = __instance;
            }

            private static void Finalizer()
            {
                ActiveInspector = null;
            }
        }

        [HarmonyPatch(typeof(UIPanelBuilder), nameof(UIPanelBuilder.AddTabbedPanels))]
        internal static class AddTabbedPanelsPatch
        {
            private static void Prefix(ref Action<UITabbedPanelBuilder> builderClosure)
            {
                CarInspector inspector = CarInspectorBuildContentPatch.ActiveInspector;
                if (inspector == null || builderClosure == null)
                    return;

                if (!(GetInspectorCar(inspector) is DieselLocomotive diesel))
                    return;

                Action<UITabbedPanelBuilder> original = builderClosure;
                builderClosure = tabBuilder =>
                {
                    original(tabBuilder);
                    tabBuilder.AddTab("MU Engineer", "mu-engineer", panel => MuInspectorTab.Populate(panel, diesel));
                };
            }
        }

        // 2. Hide the vanilla "MU" checkbox on the Car tab for DieselLocomotive.
        [HarmonyPatch(typeof(CarInspector), "PopulateCarPanel")]
        internal static class PopulateCarPanelPatch
        {
            internal static bool PopulatingDieselCarPanel;

            private static void Prefix(CarInspector __instance)
            {
                PopulatingDieselCarPanel = GetInspectorCar(__instance) is DieselLocomotive;
            }

            private static void Finalizer()
            {
                PopulatingDieselCarPanel = false;
            }
        }

        [HarmonyPatch(typeof(UIPanelBuilder), nameof(UIPanelBuilder.AddField), typeof(string), typeof(RectTransform))]
        internal static class HideVanillaMuCheckboxPatch
        {
            private static void Postfix(string label, IConfigurableElement __result)
            {
                if (!PopulateCarPanelPatch.PopulatingDieselCarPanel)
                    return;

                if (label == "MU" && __result != null && __result.RectTransform != null)
                {
                    GameObject row = __result.RectTransform.gameObject;
                    row.SetActive(false);
                    UnityEngine.Object.Destroy(row);
                }
            }
        }

        // 3. Resolve MU source locomotive across the entire coupled consist (DPU support) for Diesels.
        [HarmonyPatch(typeof(BaseLocomotive), "FindMuSourceLocomotive")]
        internal static class FindMuSourceLocomotivePatch
        {
            private static bool Prefix(BaseLocomotive __instance, ref BaseLocomotive __result)
            {
                if (!(__instance is DieselLocomotive diesel))
                    return true;

                if (MuState.GetRole(diesel) != MuRole.Slave)
                {
                    __result = null;
                    return false;
                }

                __result = MuState.FindMasterInConsist(diesel, exclude: diesel);
                return false;
            }
        }

        // 4. Replace vanilla 1-second PeriodicUpdateForMu on Diesels with MuController's faster, neutral-safe sync.
        [HarmonyPatch(typeof(BaseLocomotive), "PeriodicUpdateForMu")]
        internal static class PeriodicUpdateForMuPatch
        {
            private static bool Prefix(BaseLocomotive __instance)
            {
                // Let MuController handle DieselLocomotive; Steam continues using vanilla.
                return !(__instance is DieselLocomotive);
            }
        }

        // 5. Prevent AutoEngineer.FixMuCutOutIfNeeded from turning off MU on a Diesel Slave.
        [HarmonyPatch(typeof(AutoEngineer), "FixMuCutOutIfNeeded")]
        internal static class FixMuCutOutIfNeededPatch
        {
            private static bool Prefix(AutoEngineer __instance)
            {
                if (__instance != null && __instance.Locomotive is DieselLocomotive diesel && MuState.GetRole(diesel) == MuRole.Slave)
                {
                    MuState.ClearAutoEngineerOrders(diesel);
                    return false;
                }
                return true;
            }
        }

        // 6. Hook coupling & uncoupling to auto-slave newly coupled Diesels and safely reset orphaned Slaves.
        [HarmonyPatch(typeof(Car), nameof(Car.HandleCoupledChange))]
        internal static class HandleCoupledChangePatch
        {
            private static void Prefix(Car __instance, Car.End end, bool isCoupled, out bool __state)
            {
                __state = false;
                if (__instance == null || !MuController.IsWorldReady)
                    return;

                bool wasCoupled = __instance[__instance.EndToLogical(end)].IsCoupled;
                if (wasCoupled == isCoupled)
                    return;

                __state = true;
                if (isCoupled)
                    MuController.NotifyPreCouple(__instance);
            }

            private static void Postfix(Car __instance, bool isCoupled, bool __state)
            {
                if (!__state || __instance == null)
                    return;

                if (!isCoupled)
                    MuController.NotifyPostUncouple(__instance);
            }
        }
    }
}
