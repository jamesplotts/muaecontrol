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

        internal static MuRole GetRole(DieselLocomotive diesel)
        {
            if (diesel == null || diesel.KeyValueObject == null)
                return MuRole.Disabled;

            var props = new KeyValueProperties(diesel.KeyValueObject, PropsPrefix);
            string raw = props[RoleKey].StringValue;
            if (raw == RoleMaster)
                return MuRole.Master;
            if (raw == RoleSlave)
                return MuRole.Slave;
            return MuRole.Disabled;
        }

        private static void WriteRole(DieselLocomotive diesel, MuRole role)
        {
            if (diesel == null || diesel.KeyValueObject == null)
                return;

            string encoded = role == MuRole.Master
                ? RoleMaster
                : role == MuRole.Slave ? RoleSlave : RoleDisabled;

            var props = new KeyValueProperties(diesel.KeyValueObject, PropsPrefix);
            if (props[RoleKey].StringValue != encoded)
                props[RoleKey] = Value.String(encoded);
        }

        internal static List<DieselLocomotive> GetCoupledDiesels(Car car)
        {
            var result = new List<DieselLocomotive>();
            if (car == null || car.set == null)
            {
                if (car is DieselLocomotive single)
                    result.Add(single);
                return result;
            }

            foreach (Car c in car.EnumerateCoupled())
            {
                if (c is DieselLocomotive d)
                    result.Add(d);
            }
            return result;
        }

        internal static DieselLocomotive FindMasterInConsist(Car car, DieselLocomotive exclude = null)
        {
            if (car == null)
                return null;

            foreach (DieselLocomotive d in GetCoupledDiesels(car))
            {
                if (d == exclude)
                    continue;
                if (GetRole(d) == MuRole.Master)
                    return d;
            }
            return null;
        }

        internal static List<DieselLocomotive> FindSlavesInConsist(Car car)
        {
            var slaves = new List<DieselLocomotive>();
            if (car == null)
                return slaves;

            foreach (DieselLocomotive d in GetCoupledDiesels(car))
            {
                if (GetRole(d) == MuRole.Slave)
                    slaves.Add(d);
            }
            return slaves;
        }

        /// <summary>
        /// Applies a user-requested role transition, enforcing all MU rules:
        /// - A Master cannot be set directly to Slave.
        /// - Slave is only valid when another Diesel in the consist is Master.
        /// - Setting a different Diesel to Master demotes the existing Master to Slave.
        /// - Disabling the Master resets any Slaves in the consist to Disabled.
        /// </summary>
        internal static bool SetRole(DieselLocomotive diesel, MuRole requested)
        {
            if (diesel == null)
                return false;

            MuRole current = GetRole(diesel);
            if (current == requested)
                return true;

            if (requested == MuRole.Slave)
            {
                // Cannot set a Master to Slave.
                if (current == MuRole.Master)
                    return false;

                DieselLocomotive master = FindMasterInConsist(diesel, exclude: diesel);
                if (master == null)
                    return false;

                ConfigureAsSlave(diesel, master);
                RefreshConsistCaches(diesel);
                ModEntry.Log?.Info($"MU: {diesel.DisplayName} set to Slave (Master: {master.DisplayName}).");
                return true;
            }

            if (requested == MuRole.Master)
            {
                List<DieselLocomotive> coupled = GetCoupledDiesels(diesel);
                var previousMasters = new List<DieselLocomotive>();
                foreach (DieselLocomotive other in coupled)
                {
                    if (other != diesel && GetRole(other) == MuRole.Master)
                        previousMasters.Add(other);
                }

                ConfigureAsMaster(diesel);

                foreach (DieselLocomotive oldMaster in previousMasters)
                {
                    ConfigureAsSlave(oldMaster, diesel);
                    ModEntry.Log?.Info($"MU: {oldMaster.DisplayName} switched from Master to Slave.");
                }

                RefreshConsistCaches(diesel);
                ModEntry.Log?.Info($"MU: {diesel.DisplayName} set to Master.");
                return true;
            }

            // requested == MuRole.Disabled
            if (current == MuRole.Master)
            {
                ConfigureAsDisabled(diesel, applySafeBrake: false, zeroControls: false);
                foreach (DieselLocomotive other in GetCoupledDiesels(diesel))
                {
                    if (other != diesel && GetRole(other) == MuRole.Slave)
                    {
                        ConfigureAsDisabled(other, applySafeBrake: false, zeroControls: true);
                        ModEntry.Log?.Info($"MU: {other.DisplayName} disabled (Master was disabled).");
                    }
                }
            }
            else
            {
                ConfigureAsDisabled(diesel, applySafeBrake: false, zeroControls: true);
            }

            RefreshConsistCaches(diesel);
            ModEntry.Log?.Info($"MU: {diesel.DisplayName} set to MU Control Disabled.");
            return true;
        }

        internal static void ConfigureAsMaster(DieselLocomotive diesel)
        {
            WriteRole(diesel, MuRole.Master);
            SetControlBool(diesel, PropertyChange.Control.Mu, false);
            SetControlBool(diesel, PropertyChange.Control.CutOut, false);
            UpdateAirMuState(diesel, isMuEnabled: false);
        }

        internal static void ConfigureAsSlave(DieselLocomotive slave, DieselLocomotive master)
        {
            WriteRole(slave, MuRole.Slave);
            ClearAutoEngineerOrders(slave);
            SetControlBool(slave, PropertyChange.Control.CutOut, true);
            SetControlBool(slave, PropertyChange.Control.Mu, true);
            UpdateAirMuState(slave, isMuEnabled: true);

            if (master != null && StateManager.IsHost)
                SyncControlsFromMaster(slave, master);
        }

        internal static void ConfigureAsDisabled(DieselLocomotive diesel, bool applySafeBrake, bool zeroControls)
        {
            WriteRole(diesel, MuRole.Disabled);
            SetControlBool(diesel, PropertyChange.Control.Mu, false);
            SetControlBool(diesel, PropertyChange.Control.CutOut, false);
            UpdateAirMuState(diesel, isMuEnabled: false);

            if (StateManager.IsHost)
            {
                if (zeroControls)
                {
                    diesel.SendPropertyChange(PropertyChange.Control.Throttle, 0f);
                    diesel.SendPropertyChange(PropertyChange.Control.Reverser, 0f);
                }
                if (applySafeBrake)
                {
                    diesel.SendPropertyChange(PropertyChange.Control.LocomotiveBrake, 1f);
                }
            }
        }

        /// <summary>
        /// Called when a Slave is uncoupled from its Master: resets to Disabled, Idle, Neutral,
        /// cuts brakes back in, and applies the locomotive brake so it stops safely.
        /// </summary>
        internal static void ResetOrphanedSlave(DieselLocomotive slave)
        {
            if (slave == null)
                return;

            ConfigureAsDisabled(slave, applySafeBrake: true, zeroControls: true);
            RefreshConsistCaches(slave);
            ModEntry.Log?.Info($"MU: {slave.DisplayName} uncoupled from Master — reset to Disabled, Idle, Neutral, brake applied.");
            global::Console.Log($"MU: {slave.DisplayName} uncoupled from Master — reset to idle with brakes applied.");
        }

        internal static void SyncControlsFromMaster(DieselLocomotive slave, DieselLocomotive master)
        {
            if (slave == null || master == null || slave.locomotiveControl == null || master.locomotiveControl == null)
                return;

            float targetThrottle = master.locomotiveControl.AbstractThrottle;
            float masterRev = master.locomotiveControl.AbstractReverser;
            float targetRev = Mathf.Abs(masterRev) < 0.01f
                ? 0f
                : (slave.FrontIsA == master.FrontIsA ? 1f : -1f) * Mathf.Sign(masterRev);

            if (Mathf.Abs(slave.locomotiveControl.AbstractThrottle - targetThrottle) > 0.005f)
                slave.SendPropertyChange(PropertyChange.Control.Throttle, targetThrottle);

            if (Mathf.Abs(slave.locomotiveControl.AbstractReverser - targetRev) > 0.005f)
                slave.SendPropertyChange(PropertyChange.Control.Reverser, targetRev);
        }

        internal static void ClearAutoEngineerOrders(DieselLocomotive diesel)
        {
            if (diesel == null || diesel.KeyValueObject == null)
                return;

            var persistence = new AutoEngineerPersistence(diesel.KeyValueObject);
            if (persistence.Orders.Enabled)
                persistence.ClearOrders();
        }

        internal static void UpdateAirMuState(DieselLocomotive diesel, bool isMuEnabled)
        {
            if (diesel != null && diesel.air is LocomotiveAirSystem locoAir)
            {
                locoAir.IsMuEnabled = isMuEnabled;
                UpdateDeferredAirMethod?.Invoke(locoAir, null);
            }
        }

        internal static void RefreshConsistCaches(Car car)
        {
            foreach (DieselLocomotive d in GetCoupledDiesels(car))
            {
                UpdateAirMuState(d, GetRole(d) == MuRole.Slave);
                AutoEngineer ae = d.GetComponent<AutoEngineer>();
                if (ae != null)
                    InvalidateCachedCarsMethod?.Invoke(ae, null);
            }
        }

        private static void SetControlBool(DieselLocomotive diesel, PropertyChange.Control control, bool value)
        {
            if (diesel.ControlProperties[control].BoolValue != value)
                diesel.ControlProperties[control] = value;
        }
    }
}
