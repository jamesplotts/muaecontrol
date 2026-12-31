using System.Collections.Generic;
using System.Reflection;
using Game.Messages;
using Game.State;
using HarmonyLib;
using Helpers;
using KeyValue.Runtime;
using Model;
using Model.AI;
using Model.Physics;
using UnityEngine;

namespace MuAeControl
{
    internal enum MuRole
    {
        Disabled = 0,
        Master = 1,
        Slave = 2
    }

    internal static class MuState
    {
        internal const string PropsPrefix = "muae";
        internal const string RoleKey = "role";

        private const string RoleDisabled = "disabled";
        private const string RoleMaster = "master";
        private const string RoleSlave = "slave";

        private static readonly MethodInfo InvalidateCachedCarsMethod =
            AccessTools.Method(typeof(AutoEngineer), "InvalidateCachedCars");

        private static readonly MethodInfo UpdateDeferredAirMethod =
            AccessTools.Method(typeof(LocomotiveAirSystem), "UpdateCachedShouldDeferToLocomotiveAir");

        internal static MuRole GetRole(BaseLocomotive loco)
        {
            if (loco == null || loco.KeyValueObject == null)
                return MuRole.Disabled;

            var props = new KeyValueProperties(loco.KeyValueObject, PropsPrefix);
            string raw = props[RoleKey].StringValue;
            if (raw == RoleMaster)
                return MuRole.Master;
            if (raw == RoleSlave)
                return MuRole.Slave;
            return MuRole.Disabled;
        }

        private static void WriteRole(BaseLocomotive loco, MuRole role)
        {
            if (loco == null || loco.KeyValueObject == null)
                return;

            string encoded = role == MuRole.Master
                ? RoleMaster
                : role == MuRole.Slave ? RoleSlave : RoleDisabled;

            var props = new KeyValueProperties(loco.KeyValueObject, PropsPrefix);
            if (props[RoleKey].StringValue != encoded)
                props[RoleKey] = Value.String(encoded);
        }

        internal static List<BaseLocomotive> GetCoupledLocomotives(Car car)
        {
            var result = new List<BaseLocomotive>();
            if (car == null || car.set == null)
            {
                if (car is BaseLocomotive single)
                    result.Add(single);
                return result;
            }

            foreach (Car c in car.EnumerateCoupled())
            {
                if (c is BaseLocomotive loco)
                    result.Add(loco);
            }
            return result;
        }

        internal static BaseLocomotive FindMasterInConsist(Car car, BaseLocomotive exclude = null)
        {
            if (car == null)
                return null;

            foreach (BaseLocomotive loco in GetCoupledLocomotives(car))
            {
                if (loco == exclude)
                    continue;
                if (GetRole(loco) == MuRole.Master)
                    return loco;
            }
            return null;
        }

        internal static List<BaseLocomotive> FindSlavesInConsist(Car car)
        {
            var slaves = new List<BaseLocomotive>();
            if (car == null)
                return slaves;

            foreach (BaseLocomotive loco in GetCoupledLocomotives(car))
            {
                if (GetRole(loco) == MuRole.Slave)
                    slaves.Add(loco);
            }
            return slaves;
        }

        /// <summary>
        /// Applies a user-requested role transition, enforcing all MU rules:
        /// - A Master cannot be set directly to Slave.
        /// - Slave is only valid when another locomotive in the consist is Master.
        /// - Setting a different locomotive to Master demotes the existing Master to Slave.
        /// - Disabling the Master resets any Slaves in the consist to Disabled.
        /// </summary>
        internal static bool SetRole(BaseLocomotive loco, MuRole requested)
        {
            if (loco == null)
                return false;

            MuRole current = GetRole(loco);
            if (current == requested)
                return true;

            if (requested == MuRole.Slave)
            {
                // Cannot set a Master to Slave.
                if (current == MuRole.Master)
                    return false;

                BaseLocomotive master = FindMasterInConsist(loco, exclude: loco);
                if (master == null)
                    return false;

                ConfigureAsSlave(loco, master);
                RefreshConsistCaches(loco);
                ModEntry.Log?.Info($"MU: {loco.DisplayName} set to Slave (Master: {master.DisplayName}).");
                return true;
            }

            if (requested == MuRole.Master)
            {
                List<BaseLocomotive> coupled = GetCoupledLocomotives(loco);
                var previousMasters = new List<BaseLocomotive>();
                foreach (BaseLocomotive other in coupled)
                {
                    if (other != loco && GetRole(other) == MuRole.Master)
                        previousMasters.Add(other);
                }

                ConfigureAsMaster(loco);

                foreach (BaseLocomotive oldMaster in previousMasters)
                {
                    ConfigureAsSlave(oldMaster, loco);
                    ModEntry.Log?.Info($"MU: {oldMaster.DisplayName} switched from Master to Slave.");
                }

                RefreshConsistCaches(loco);
                ModEntry.Log?.Info($"MU: {loco.DisplayName} set to Master.");
                return true;
            }

            // requested == MuRole.Disabled
            if (current == MuRole.Master)
            {
                ConfigureAsDisabled(loco, applySafeBrake: false, zeroControls: false);
                foreach (BaseLocomotive other in GetCoupledLocomotives(loco))
                {
                    if (other != loco && GetRole(other) == MuRole.Slave)
                    {
                        ConfigureAsDisabled(other, applySafeBrake: false, zeroControls: true);
                        ModEntry.Log?.Info($"MU: {other.DisplayName} disabled (Master was disabled).");
                    }
                }
            }
            else
            {
                ConfigureAsDisabled(loco, applySafeBrake: false, zeroControls: true);
            }

            RefreshConsistCaches(loco);
            ModEntry.Log?.Info($"MU: {loco.DisplayName} set to MU Control Disabled.");
            return true;
        }

        internal static void ConfigureAsMaster(BaseLocomotive loco)
        {
            WriteRole(loco, MuRole.Master);
            SetControlBool(loco, PropertyChange.Control.Mu, false);
            SetControlBool(loco, PropertyChange.Control.CutOut, false);
            UpdateAirMuState(loco, isMuEnabled: false);
        }

        internal static void ConfigureAsSlave(BaseLocomotive slave, BaseLocomotive master)
        {
            WriteRole(slave, MuRole.Slave);
            ClearAutoEngineerOrders(slave);
            SetControlBool(slave, PropertyChange.Control.CutOut, true);
            SetControlBool(slave, PropertyChange.Control.Mu, true);
            UpdateAirMuState(slave, isMuEnabled: true);

            if (master != null && StateManager.IsHost)
                SyncControlsFromMaster(slave, master);
        }

        internal static void ConfigureAsDisabled(BaseLocomotive loco, bool applySafeBrake, bool zeroControls)
        {
            WriteRole(loco, MuRole.Disabled);
            SetControlBool(loco, PropertyChange.Control.Mu, false);
            SetControlBool(loco, PropertyChange.Control.CutOut, false);
            UpdateAirMuState(loco, isMuEnabled: false);

            if (StateManager.IsHost)
            {
                if (zeroControls)
                {
                    loco.SendPropertyChange(PropertyChange.Control.Throttle, 0f);
                    loco.SendPropertyChange(PropertyChange.Control.Reverser, 0f);
                }
                if (applySafeBrake)
                {
                    loco.SendPropertyChange(PropertyChange.Control.LocomotiveBrake, 1f);
                }
            }
        }

        /// <summary>
        /// Called when a Slave is uncoupled from its Master: resets to Disabled, Idle, Neutral,
        /// cuts brakes back in, and applies the locomotive brake so it stops safely.
        /// </summary>
        internal static void ResetOrphanedSlave(BaseLocomotive slave)
        {
            if (slave == null)
                return;

            ConfigureAsDisabled(slave, applySafeBrake: true, zeroControls: true);
            RefreshConsistCaches(slave);
            ModEntry.Log?.Info($"MU: {slave.DisplayName} uncoupled from Master — reset to Disabled, Idle, Neutral, brake applied.");
            global::Console.Log($"MU: {slave.DisplayName} uncoupled from Master — reset to idle with brakes applied.");
        }

        internal static void SyncControlsFromMaster(BaseLocomotive slave, BaseLocomotive master)
        {
            if (slave == null || master == null || slave.locomotiveControl == null || master.locomotiveControl == null)
                return;

            float targetThrottle = master.locomotiveControl.AbstractThrottle;
            float masterRev = master.locomotiveControl.AbstractReverser;
            float targetRev;
            if (Mathf.Abs(masterRev) < 0.01f)
            {
                targetRev = 0f;
            }
            else
            {
                // CutoffSettingForVelocity returns 1f for diesels and balanced cutoff for steam.
                float cutoff = slave.CutoffSettingForVelocity(slave.velocity);
                cutoff *= (slave.FrontIsA == master.FrontIsA ? 1f : -1f) * Mathf.Sign(masterRev);
                targetRev = Mathf.Round(cutoff * 20f) / 20f;
            }

            if (Mathf.Abs(slave.locomotiveControl.AbstractThrottle - targetThrottle) > 0.005f)
                slave.SendPropertyChange(PropertyChange.Control.Throttle, targetThrottle);

            if (Mathf.Abs(slave.locomotiveControl.AbstractReverser - targetRev) > 0.005f)
                slave.SendPropertyChange(PropertyChange.Control.Reverser, targetRev);
        }

        internal static void ClearAutoEngineerOrders(BaseLocomotive loco)
        {
            if (loco == null || loco.KeyValueObject == null)
                return;

            var persistence = new AutoEngineerPersistence(loco.KeyValueObject);
            if (persistence.Orders.Enabled)
                persistence.ClearOrders();
        }

        internal static void UpdateAirMuState(BaseLocomotive loco, bool isMuEnabled)
        {
            if (loco != null && loco.air is LocomotiveAirSystem locoAir)
            {
                locoAir.IsMuEnabled = isMuEnabled;
                UpdateDeferredAirMethod?.Invoke(locoAir, null);
            }
        }

        internal static void RefreshConsistCaches(Car car)
        {
            foreach (BaseLocomotive loco in GetCoupledLocomotives(car))
            {
                UpdateAirMuState(loco, GetRole(loco) == MuRole.Slave);
                AutoEngineer ae = loco.GetComponent<AutoEngineer>();
                if (ae != null)
                    InvalidateCachedCarsMethod?.Invoke(ae, null);
            }
            MuHudPanel.RefreshAllAdapters();
        }

        private static void SetControlBool(BaseLocomotive loco, PropertyChange.Control control, bool value)
        {
            if (loco.ControlProperties[control].BoolValue != value)
                loco.ControlProperties[control] = value;
        }
    }
}
