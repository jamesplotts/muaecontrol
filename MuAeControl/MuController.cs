using System.Collections.Generic;
using Game.Messages;
using Game.State;
using Model;
using Model.AI;
using UnityEngine;

namespace MuAeControl
{
    /// <summary>
    /// Host-side coordinator for locomotive MU control (Diesel and Steam):
    /// - Fast throttle/reverser sync from Master to Slaves (including DPU and steam cutoff).
    /// - Auto-slaves newly coupled locomotives when joining a consist that has a Master.
    /// - Resolves dual-Master merges cleanly if two Master consists are coupled together.
    /// - Safely resets orphaned Slaves to Disabled / Idle / Neutral / Brake Applied when uncoupled.
    /// </summary>
    internal sealed class MuController : MonoBehaviour
    {
        private const float SyncIntervalSeconds = 0.2f;
        private const float WorldSettleDelaySeconds = 1.5f;

        private static readonly HashSet<BaseLocomotive> PendingAutoSlave = new HashSet<BaseLocomotive>();
        private static readonly HashSet<Car> PendingCoupledChecks = new HashSet<Car>();
        private static bool _worldReady;

        private float _worldLoadedAt;
        private float _nextSyncTime;

        internal static bool IsWorldReady => _worldReady;

        internal static void ResetStaticState()
        {
            _worldReady = false;
            PendingAutoSlave.Clear();
            PendingCoupledChecks.Clear();
        }

        internal static void NotifyPreCouple(Car car)
        {
            if (!_worldReady || !StateManager.IsHost || car == null || car.ghost)
                return;

            // If this car's pre-coupling consist does NOT already have a Master,
            // any Disabled locomotives in it are candidates to auto-slave if they just joined a Master consist.
            bool hadMaster = MuState.FindMasterInConsist(car) != null;
            if (!hadMaster)
            {
                foreach (BaseLocomotive loco in MuState.GetCoupledLocomotives(car))
                {
                    if (MuState.GetRole(loco) == MuRole.Disabled)
                        PendingAutoSlave.Add(loco);
                }
            }

            PendingCoupledChecks.Add(car);
        }

        internal static void NotifyPostUncouple(Car car)
        {
            if (!_worldReady || !StateManager.IsHost || car == null || car.ghost)
                return;

            PendingCoupledChecks.Add(car);
        }

        private void OnEnable()
        {
            _worldLoadedAt = Time.unscaledTime;
            _worldReady = false;
            _nextSyncTime = 0f;
        }

        private void OnDisable()
        {
            ResetStaticState();
        }

        private void Update()
        {
            if (!StateManager.IsHost)
                return;

            if (!_worldReady)
            {
                if (Time.unscaledTime - _worldLoadedAt >= WorldSettleDelaySeconds && TrainController.Shared != null)
                {
                    _worldReady = true;
                    RefreshAllLocomotiveCaches();
                }
                return;
            }

            if (PendingCoupledChecks.Count > 0 || PendingAutoSlave.Count > 0)
            {
                ProcessCouplingChanges();
            }

            if (Time.time >= _nextSyncTime)
            {
                _nextSyncTime = Time.time + SyncIntervalSeconds;
                SyncAllLocomotives();
            }
        }

        private static void RefreshAllLocomotiveCaches()
        {
            if (TrainController.Shared == null)
                return;

            foreach (Car car in TrainController.Shared.Cars)
            {
                if (car is BaseLocomotive loco)
                {
                    MuState.UpdateAirMuState(loco, MuState.GetRole(loco) == MuRole.Slave);
                }
            }
        }

        private static void ProcessCouplingChanges()
        {
            var carsToCheck = new List<Car>(PendingCoupledChecks);
            PendingCoupledChecks.Clear();

            var autoSlaveCandidates = new List<BaseLocomotive>(PendingAutoSlave);
            PendingAutoSlave.Clear();

            // 1. Resolve any dual-Master consists created by coupling two Master consists together.
            var visitedMasters = new HashSet<BaseLocomotive>();
            foreach (Car car in carsToCheck)
            {
                if (car == null || car.set == null)
                    continue;

                var masters = new List<BaseLocomotive>();
                foreach (BaseLocomotive loco in MuState.GetCoupledLocomotives(car))
                {
                    if (MuState.GetRole(loco) == MuRole.Master)
                        masters.Add(loco);
                }

                if (masters.Count > 1)
                {
                    BaseLocomotive winner = PickWinningMaster(masters);
                    if (visitedMasters.Add(winner))
                    {
                        foreach (BaseLocomotive other in masters)
                        {
                            if (other != winner)
                            {
                                MuState.ConfigureAsSlave(other, winner);
                                ModEntry.Log?.Info($"MU: Coupled two Master consists — {other.DisplayName} switched to Slave under {winner.DisplayName}.");
                            }
                        }
                        MuState.RefreshConsistCaches(winner);
                    }
                }
            }

            // 2. Auto-slave newly coupled Disabled locomotives that joined a consist with a Master.
            foreach (BaseLocomotive candidate in autoSlaveCandidates)
            {
                if (candidate == null || candidate.set == null)
                    continue;
                if (MuState.GetRole(candidate) != MuRole.Disabled)
                    continue;

                BaseLocomotive master = MuState.FindMasterInConsist(candidate, exclude: candidate);
                if (master != null)
                {
                    MuState.ConfigureAsSlave(candidate, master);
                    MuState.RefreshConsistCaches(candidate);
                    ModEntry.Log?.Info($"MU: Auto-slaved newly coupled {candidate.DisplayName} to Master {master.DisplayName}.");
                    global::Console.Log($"MU: {candidate.DisplayName} coupled to {master.DisplayName} — switched to Slave mode.");
                }
            }

            // 3. Check for any orphaned Slaves in the affected consists (uncoupled from Master).
            foreach (Car car in carsToCheck)
            {
                if (car == null)
                    continue;

                foreach (BaseLocomotive loco in MuState.GetCoupledLocomotives(car))
                {
                    if (MuState.GetRole(loco) == MuRole.Slave && MuState.FindMasterInConsist(loco, exclude: loco) == null)
                    {
                        MuState.ResetOrphanedSlave(loco);
                    }
                }
                MuState.RefreshConsistCaches(car);
            }
        }

        private static BaseLocomotive PickWinningMaster(List<BaseLocomotive> masters)
        {
            // Prefer a Master that has active Auto Engineer orders.
            foreach (BaseLocomotive m in masters)
            {
                var persistence = new AutoEngineerPersistence(m.KeyValueObject);
                if (persistence.Orders.Enabled)
                    return m;
            }
            // Next prefer one that is moving.
            foreach (BaseLocomotive m in masters)
            {
                if (Mathf.Abs(m.velocity) > 0.05f)
                    return m;
            }
            return masters[0];
        }

        private static void SyncAllLocomotives()
        {
            if (TrainController.Shared == null)
                return;

            foreach (Car car in TrainController.Shared.Cars)
            {
                if (!(car is BaseLocomotive loco) || loco.ghost)
                    continue;

                MuRole role = MuState.GetRole(loco);
                if (role == MuRole.Slave)
                {
                    BaseLocomotive master = MuState.FindMasterInConsist(loco, exclude: loco);
                    if (master == null)
                    {
                        MuState.ResetOrphanedSlave(loco);
                        continue;
                    }

                    // Keep Slave cut out, MU enabled, and clear of AE orders.
                    if (!loco.ControlProperties[PropertyChange.Control.CutOut].BoolValue)
                        loco.ControlProperties[PropertyChange.Control.CutOut] = true;
                    if (!loco.ControlProperties[PropertyChange.Control.Mu].BoolValue)
                        loco.ControlProperties[PropertyChange.Control.Mu] = true;

                    MuState.UpdateAirMuState(loco, isMuEnabled: true);
                    MuState.ClearAutoEngineerOrders(loco);
                    MuState.SyncControlsFromMaster(loco, master);
                }
                else
                {
                    if (loco.ControlProperties[PropertyChange.Control.Mu].BoolValue)
                        loco.ControlProperties[PropertyChange.Control.Mu] = false;
                    MuState.UpdateAirMuState(loco, isMuEnabled: false);
                }
            }
        }
    }
}
