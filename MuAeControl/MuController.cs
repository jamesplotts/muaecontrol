using System.Collections.Generic;
using Game.Messages;
using Game.State;
using Model;
using Model.AI;
using UnityEngine;

namespace MuAeControl
{
    /// <summary>
    /// Host-side coordinator for Diesel MU control:
    /// - Fast throttle/reverser sync from Master to Slaves (including DPU).
    /// - Auto-slaves newly coupled Diesels when joining a consist that has a Master.
    /// - Resolves dual-Master merges cleanly if two Master consists are coupled together.
    /// - Safely resets orphaned Slaves to Disabled / Idle / Neutral / Brake Applied when uncoupled.
    /// </summary>
    internal sealed class MuController : MonoBehaviour
    {
        private const float SyncIntervalSeconds = 0.2f;
        private const float WorldSettleDelaySeconds = 1.5f;

        private static readonly HashSet<DieselLocomotive> PendingAutoSlave = new HashSet<DieselLocomotive>();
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
            // any Disabled diesels in it are candidates to auto-slave if they just joined a Master consist.
            bool hadMaster = MuState.FindMasterInConsist(car) != null;
            if (!hadMaster)
            {
                foreach (DieselLocomotive d in MuState.GetCoupledDiesels(car))
                {
                    if (MuState.GetRole(d) == MuRole.Disabled)
                        PendingAutoSlave.Add(d);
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
                    RefreshAllDieselCaches();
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
                SyncAllDiesels();
            }
        }

        private static void RefreshAllDieselCaches()
        {
            if (TrainController.Shared == null)
                return;

            foreach (Car car in TrainController.Shared.Cars)
            {
                if (car is DieselLocomotive diesel)
                {
                    MuState.UpdateAirMuState(diesel, MuState.GetRole(diesel) == MuRole.Slave);
                }
            }
        }

        private static void ProcessCouplingChanges()
        {
            var carsToCheck = new List<Car>(PendingCoupledChecks);
            PendingCoupledChecks.Clear();

            var autoSlaveCandidates = new List<DieselLocomotive>(PendingAutoSlave);
            PendingAutoSlave.Clear();

            // 1. Resolve any dual-Master consists created by coupling two Master consists together.
            var visitedMasters = new HashSet<DieselLocomotive>();
            foreach (Car car in carsToCheck)
            {
                if (car == null || car.set == null)
                    continue;

                var masters = new List<DieselLocomotive>();
                foreach (DieselLocomotive d in MuState.GetCoupledDiesels(car))
                {
                    if (MuState.GetRole(d) == MuRole.Master)
                        masters.Add(d);
                }

                if (masters.Count > 1)
                {
                    DieselLocomotive winner = PickWinningMaster(masters);
                    if (visitedMasters.Add(winner))
                    {
                        foreach (DieselLocomotive other in masters)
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

            // 2. Auto-slave newly coupled Disabled diesels that joined a consist with a Master.
            foreach (DieselLocomotive candidate in autoSlaveCandidates)
            {
                if (candidate == null || candidate.set == null)
                    continue;
                if (MuState.GetRole(candidate) != MuRole.Disabled)
                    continue;

                DieselLocomotive master = MuState.FindMasterInConsist(candidate, exclude: candidate);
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

                foreach (DieselLocomotive d in MuState.GetCoupledDiesels(car))
                {
                    if (MuState.GetRole(d) == MuRole.Slave && MuState.FindMasterInConsist(d, exclude: d) == null)
                    {
                        MuState.ResetOrphanedSlave(d);
                    }
                }
                MuState.RefreshConsistCaches(car);
            }
        }

        private static DieselLocomotive PickWinningMaster(List<DieselLocomotive> masters)
        {
            // Prefer a Master that has active Auto Engineer orders.
            foreach (DieselLocomotive m in masters)
            {
                var persistence = new AutoEngineerPersistence(m.KeyValueObject);
                if (persistence.Orders.Enabled)
                    return m;
            }
            // Next prefer one that is moving.
            foreach (DieselLocomotive m in masters)
            {
                if (Mathf.Abs(m.velocity) > 0.05f)
                    return m;
            }
            return masters[0];
        }

        private static void SyncAllDiesels()
        {
            if (TrainController.Shared == null)
                return;

            foreach (Car car in TrainController.Shared.Cars)
            {
                if (!(car is DieselLocomotive diesel) || diesel.ghost)
                    continue;

                MuRole role = MuState.GetRole(diesel);
                if (role == MuRole.Slave)
                {
                    DieselLocomotive master = MuState.FindMasterInConsist(diesel, exclude: diesel);
                    if (master == null)
                    {
                        MuState.ResetOrphanedSlave(diesel);
                        continue;
                    }

                    // Keep Slave cut out, MU enabled, and clear of AE orders.
                    if (!diesel.ControlProperties[PropertyChange.Control.CutOut].BoolValue)
                        diesel.ControlProperties[PropertyChange.Control.CutOut] = true;
                    if (!diesel.ControlProperties[PropertyChange.Control.Mu].BoolValue)
                        diesel.ControlProperties[PropertyChange.Control.Mu] = true;

                    MuState.UpdateAirMuState(diesel, isMuEnabled: true);
                    MuState.ClearAutoEngineerOrders(diesel);
                    MuState.SyncControlsFromMaster(diesel, master);
                }
                else if (role == MuRole.Master)
                {
                    if (diesel.ControlProperties[PropertyChange.Control.Mu].BoolValue)
                        diesel.ControlProperties[PropertyChange.Control.Mu] = false;
                    MuState.UpdateAirMuState(diesel, isMuEnabled: false);
                }
                else
                {
                    if (diesel.ControlProperties[PropertyChange.Control.Mu].BoolValue)
                        diesel.ControlProperties[PropertyChange.Control.Mu] = false;
                    MuState.UpdateAirMuState(diesel, isMuEnabled: false);
                }
            }
        }
    }
}
