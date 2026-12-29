using System;
using HarmonyLib;
using Railroader.Modding;
using UnityEngine;

namespace MuAeControl
{
    public sealed class ModEntry : IModEntryPoint, IWorldLifecycle
    {
        internal static IModLogger Log;

        private const string HarmonyId = "jamesplotts.muaecontrol";
        private Harmony _harmony;
        private GameObject _host;

        public void OnModLoad(IModContext context)
        {
            Log = context.Log;
            try
            {
                _harmony = new Harmony(HarmonyId);
                _harmony.PatchAll(typeof(ModEntry).Assembly);
                Log.Info("Multi-Unit AE Control loaded.");
            }
            catch (Exception ex)
            {
                Log.Error("Multi-Unit AE Control failed to patch: " + ex);
            }
        }

        public void OnModUnload()
        {
            OnWorldUnload();
            _harmony?.UnpatchAll(HarmonyId);
            _harmony = null;
            Log = null;
        }

        public void OnWorldLoad()
        {
            if (_host != null)
                return;
            _host = new GameObject("MuAeControl");
            UnityEngine.Object.DontDestroyOnLoad(_host);
            _host.AddComponent<MuController>();
            Log?.Info("Multi-Unit AE Control world host started.");
        }

        public void OnWorldUnload()
        {
            MuController.ResetStaticState();
            if (_host != null)
                UnityEngine.Object.Destroy(_host);
            _host = null;
        }
    }
}
