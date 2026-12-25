using System;
using System.Collections.Generic;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace UltraGen
{
    /// <summary>All Harmony patches for the UltraGen full-controller mode.</summary>
    public static class Patches
    {
        private static readonly System.Reflection.FieldInfo FiCampfireSkipMorale =
            typeof(Campfire).GetField("skipMoraleBoost", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        private static readonly System.Reflection.FieldInfo FiCampfireFireStarted =
            typeof(Campfire).GetField("fireHasStarted", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        private static readonly System.Reflection.MethodInfo MiCampfireUpdateLit =
            typeof(Campfire).GetMethod("UpdateLit", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        public static void HandleCampfireLight(Campfire c, bool updateSegment, float burningFor)
        {
            if (c == null) return;
            try
            {
                c.state = Campfire.FireState.Lit;
                c.beenBurningFor = burningFor;
                try { Shader.SetGlobalFloat("FakeMountainEnabled", c.disableFogFakeMountain ? 0f : 1f); } catch { }
                try { MiCampfireUpdateLit?.Invoke(c, null); } catch { }
                try { if (c.smokeParticlesOff != null) c.smokeParticlesOff.Stop(); } catch { }
                try { if (c.smokeParticlesLit != null) c.smokeParticlesLit.Play(); } catch { }
                try { if (GUIManager.instance != null) GUIManager.instance.RefreshInteractablePrompt(); } catch { }
                // Never spawn vanilla morale boost objects / play progression effects; just let
                // Campfire.Update run its one-time fire-start visuals (we already marked skipMorale).
                try { FiCampfireSkipMorale?.SetValue(c, true); } catch { }
                var ctl = UltraRunController.Instance;
                if (ctl != null) ctl.OnCampfireLit(c, updateSegment);
            }
            catch (Exception e)
            {
                Plugin.Log?.LogError("[UltraGen] HandleCampfireLight: " + e);
            }
        }

        public static void ResetCampfireState(Campfire c)
        {
            if (c == null) return;
            try
            {
                c.state = Campfire.FireState.Off;
                c.beenBurningFor = 0f;
                c.forceLit = false;
                c.burnsFor = 999999f;
                FiCampfireSkipMorale?.SetValue(c, true);
                FiCampfireFireStarted?.SetValue(c, false);
                if (c.logRoot != null)
                    foreach (Transform log in c.logRoot) if (log != null) log.gameObject.SetActive(true);
                if (c.fireParticles != null) c.fireParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                if (c.smokeParticlesLit != null) c.smokeParticlesLit.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                if (c.smokeParticlesOff != null) c.smokeParticlesOff.Play();
                MiCampfireUpdateLit?.Invoke(c, null);
                if (c.loop != null) c.loop.volume = 0f;
            }
            catch { }
        }
    }

    // ------------------------------------------------------------------ MapHandler
    [HarmonyPatch(typeof(MapHandler), nameof(MapHandler.InitializeMap))]
    public static class Patch_MapHandler_InitializeMap
    {
        static bool Prefix()
        {
            if (!UltraRunController.IsActive) return true;
            UltraRunController.ForceMapInitialized();
            return false;
        }
    }

    [HarmonyPatch(typeof(MapHandler), "Update")]
    public static class Patch_MapHandler_Update
    {
        static bool Prefix() => !UltraRunController.IsActive;
    }

    [HarmonyPatch(typeof(MapHandler), nameof(MapHandler.JumpToSegment))]
    public static class Patch_MapHandler_JumpToSegment
    {
        static bool Prefix() => !UltraRunController.IsActive;
    }

    [HarmonyPatch(typeof(MapHandler), "JumpToSegmentLogic")]
    public static class Patch_MapHandler_JumpToSegmentLogic
    {
        static bool Prefix() => !UltraRunController.IsActive;
    }

    // ------------------------------------------------------------------ Campfire
    [HarmonyPatch(typeof(Campfire), "Light_Rpc")]
    public static class Patch_Campfire_LightRpc
    {
        static bool Prefix(Campfire __instance, bool updateSegment, float burningFor)
        {
            if (!UltraRunController.IsActive) return true;
            Patches.HandleCampfireLight(__instance, updateSegment, burningFor);
            return false;
        }
    }

    [HarmonyPatch(typeof(Campfire), "ApplyCampfireProtection")]
    public static class Patch_Campfire_ApplyProtection
    {
        static bool Prefix()
        {
            if (UltraRunController.IsActive && Character.localCharacter == null) return false;
            return true;
        }
    }

    // ------------------------------------------------------------------ Character
    [HarmonyPatch(typeof(Character), "RPCEndGame")]
    public static class Patch_Character_RPCEndGame
    {
        static bool Prefix()
        {
            if (!UltraRunController.IsActive) return true;
            try
            {
                var ctl = UltraRunController.Instance;
                if (ctl != null) ctl.HandleEndGame();
            }
            catch (Exception e) { Plugin.Log?.LogError("[UltraGen] RPCEndGame prefix: " + e); }
            return false;
        }
    }

    [HarmonyPatch(typeof(Character), "StartPassedOutOnTheBeach")]
    public static class Patch_Character_StartPassedOut
    {
        static bool Prefix() => !UltraRunController.IsActive;
    }

    // ------------------------------------------------------------------ Airport run start
    [HarmonyPatch(typeof(AirportCheckInKiosk), nameof(AirportCheckInKiosk.StartGame))]
    public static class Patch_Kiosk_StartGame
    {
        static void Prefix()
        {
            try
            {
                if (RunSettings.initialized)
                {
                    Plugin.EnsureCustomSetting();
                    RunSettings.SetValue(RunSettings.SETTINGTYPE.MiniRun, 0);
                }
            }
            catch (Exception e) { Plugin.Log?.LogWarning("[UltraGen] StartGame prefix: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(AirportCheckInKiosk), nameof(AirportCheckInKiosk.LoadIslandMaster))]
    public static class Patch_Kiosk_LoadIslandMaster
    {
        static void Prefix(int ascent, byte[] serializedRunSettings)
        {
            try
            {
                Plugin.OnHostLoadIslandMaster(serializedRunSettings);
            }
            catch (Exception e) { Plugin.Log?.LogError("[UltraGen] LoadIslandMaster prefix: " + e); }
        }
    }

    [HarmonyPatch(typeof(AirportCheckInKiosk), nameof(AirportCheckInKiosk.BeginIslandLoadRPC))]
    public static class Patch_Kiosk_BeginIslandLoad
    {
        static void Postfix()
        {
            try
            {
                if (RunSettings.initialized)
                {
                    Plugin.EnsureCustomSetting();
                    RunSettings.SetValue(RunSettings.SETTINGTYPE.MiniRun, 0);
                }
            }
            catch (Exception e) { Plugin.Log?.LogWarning("[UltraGen] BeginIslandLoadRPC postfix: " + e.Message); }
        }
    }

    // ------------------------------------------------------------------ Vanilla systems suppression
    [HarmonyPatch(typeof(OrbFogHandler), "Start")]
    public static class Patch_OrbFog_Start
    {
        static bool Prefix() => !UltraRunController.IsActive;
    }

    [HarmonyPatch(typeof(OrbFogHandler), "Update")]
    public static class Patch_OrbFog_Update
    {
        static bool Prefix() => !UltraRunController.IsActive;
    }

    [HarmonyPatch(typeof(OrbFogHandler), nameof(OrbFogHandler.SetFogOrigin))]
    public static class Patch_OrbFog_SetFogOrigin
    {
        static bool Prefix() => !UltraRunController.IsActive;
    }

    [HarmonyPatch(typeof(LavaRising), "Update")]
    public static class Patch_LavaRising_Update
    {
        static bool Prefix() => !UltraRunController.IsActive;
    }

    [HarmonyPatch(typeof(MountainProgressHandler), "Update")]
    public static class Patch_MountainProgress_Update
    {
        static bool Prefix() => !UltraRunController.IsActive;
    }

    [HarmonyPatch(typeof(MountainProgressHandler), nameof(MountainProgressHandler.CheckProgress))]
    public static class Patch_MountainProgress_CheckProgress
    {
        static bool Prefix() => !UltraRunController.IsActive;
    }

    [HarmonyPatch(typeof(DayNightManager), "Update")]
    public static class Patch_DayNight_Update
    {
        static bool Prefix() => !UltraRunController.IsActive;
    }

    [HarmonyPatch(typeof(AmbienceManager), "Update")]
    public static class Patch_Ambience_Update
    {
        static bool Prefix() => !UltraRunController.IsActive;
    }

    [HarmonyPatch(typeof(SpecialDayManager), "Update")]
    public static class Patch_SpecialDay_Update
    {
        static bool Prefix() => !UltraRunController.IsActive;
    }

    [HarmonyPatch(typeof(FogCutoutHandler), "Update")]
    public static class Patch_FogCutout_Update
    {
        static bool Prefix()
        {
            if (!UltraRunController.IsActive) return true;
            try { Shader.SetGlobalFloat("FogCutoutAmount", 0f); } catch { }
            return false;
        }
    }


    // ------------------------------------------------------------------ achievements in Single mode
    [HarmonyPatch(typeof(AchievementManager), "ThrowAchievement")]
    public static class Patch_Achievements_Throw
    {
        static bool Prefix()
        {
            try
            {
                var ctl = UltraRunController.Instance;
                if (ctl != null && ctl.Active && ctl.Plan != null && ctl.Plan.Mode == RunMode.Single) return false;
            }
            catch { }
            return true;
        }
    }

    [HarmonyPatch(typeof(AchievementManager), nameof(AchievementManager.SetSteamStat))]
    public static class Patch_Achievements_SetStat
    {
        static bool Prefix()
        {
            try
            {
                var ctl = UltraRunController.Instance;
                if (ctl != null && ctl.Active && ctl.Plan != null && ctl.Plan.Mode == RunMode.Single) return false;
            }
            catch { }
            return true;
        }
    }

    [HarmonyPatch(typeof(AchievementManager), nameof(AchievementManager.IncrementSteamStat))]
    public static class Patch_Achievements_IncrementStat
    {
        static bool Prefix()
        {
            try
            {
                var ctl = UltraRunController.Instance;
                if (ctl != null && ctl.Active && ctl.Plan != null && ctl.Plan.Mode == RunMode.Single) return false;
            }
            catch { }
            return true;
        }
    }

    // ------------------------------------------------------------------ RunSettings custom option
    [HarmonyPatch(typeof(RunSettings), nameof(RunSettings.Init))]
    public static class Patch_RunSettings_Init
    {
        static void Postfix()
        {
            try { Plugin.EnsureCustomSetting(); } catch (Exception e) { Plugin.Log?.LogWarning("[UltraGen] RunSettings.Init postfix: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(CharacterMovement), "CheckFallDamage")]
    public static class Patch_CharacterMovement_CheckFallDamage
    {
        static bool Prefix()
        {
            var ctl = UltraRunController.Instance;
            if (ctl != null && ctl.IsMinecraftParkourStage) return false;
            return true;
        }
    }

    [HarmonyPatch(typeof(Item), nameof(Item.GetName))]
    public static class Patch_Item_GetName_PortableRadio
    {
        static void Postfix(Item __instance, ref string __result)
        {
            try
            {
                if (__instance != null && __instance.itemID == UltraPortableRadio.ItemId)
                {
                    __result = "Портативное радио";
                }
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(RespawnChest), nameof(RespawnChest.SpawnItems))]
    public static class Patch_RespawnChest_SpawnItems
    {
        public static readonly System.Collections.Generic.HashSet<int> DroppedIds = new System.Collections.Generic.HashSet<int>();

        public static GameObject SpawnVanillaStatueLoot(RespawnChest chest, Vector3 dropPos)
        {
            if (chest == null) return null;
            if (Photon.Pun.PhotonNetwork.InRoom && !Photon.Pun.PhotonNetwork.OfflineMode && !Photon.Pun.PhotonNetwork.IsMasterClient)
                return null;

            Quaternion dropRot = Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f);
            GameObject prefab = null;
            string usedPool = "none";
            try
            {
                if (chest.spawnPool != SpawnPool.None)
                {
                    prefab = LootData.GetRandomItem(chest.spawnPool, false);
                    if (prefab != null) usedPool = chest.spawnPool.ToString();
                }
                if (prefab == null)
                {
                    prefab = LootData.GetRandomItem(SpawnPool.RespawnCoffin, false);
                    if (prefab != null) usedPool = "RespawnCoffin";
                }
                if (prefab == null)
                {
                    prefab = LootData.GetRandomItem(SpawnPool.LuggageAncient, false);
                    if (prefab != null) usedPool = "LuggageAncient";
                }
            }
            catch (Exception poolEx)
            {
                Plugin.Log?.LogWarning("[RespawnChest] LootData.GetRandomItem failed: " + poolEx.Message);
            }

            if (prefab == null)
            {
                var db = Zorro.Core.SingletonAsset<ItemDatabase>.Instance;
                if (db != null && db.itemLookup != null)
                {
                    var mythics = new System.Collections.Generic.List<Item>();
                    foreach (var kv in db.itemLookup)
                    {
                        var it = kv.Value;
                        if (it == null || it.gameObject == null) continue;
                        var ld = it.GetComponent<LootData>();
                        if (ld != null && ld.Rarity == Rarity.Mythic) mythics.Add(it);
                    }
                    if (mythics.Count > 0)
                    {
                        prefab = mythics[UnityEngine.Random.Range(0, mythics.Count)].gameObject;
                        usedPool = "MythicFallback";
                    }
                }
            }

            if (prefab == null)
            {
                Plugin.Log?.LogWarning("[RespawnChest] Nobody dead — no vanilla item found in RespawnCoffin/LuggageAncient/Mythic");
                return null;
            }

            Vector3 safePos = dropPos;
            if (Physics.Raycast(dropPos + Vector3.up * 1.2f, Vector3.down, out RaycastHit gh, 4f, 1 << Kit.MapLayer, QueryTriggerInteraction.Ignore))
                safePos = gh.point + Vector3.up * 0.25f;
            var go = Photon.Pun.PhotonNetwork.InstantiateItemRoom(prefab.name, safePos, dropRot);
            if (go != null)
            {
                // Prevent fragile Breakable items (e.g. CureAll/Panacea) from shattering on spawn impact
                var brk = go.GetComponent<Breakable>();
                if (brk != null && brk.breakOnCollision)
                {
                    var guard = go.AddComponent<UltraSpawnBreakableGuard>();
                    guard.Arm(brk, 2.5f);
                }
                var rig = go.GetComponent<Rigidbody>();
                if (rig != null)
                {
                    rig.linearVelocity = Vector3.zero;
                    rig.angularVelocity = Vector3.zero;
                }
                DroppedIds.Add(chest.GetInstanceID());
                Plugin.Log?.LogInfo($"[RespawnChest] Nobody dead — dropped '{prefab.name}' from vanilla pool '{usedPool}' at {safePos}");
            }
            return go;
        }
        static bool Prefix(RespawnChest __instance, System.Collections.Generic.List<Transform> spawnSpots, ref System.Collections.Generic.List<Photon.Pun.PhotonView> __result)
        {
            try
            {
                // When someone IS dead/downed and revives are enabled, let 100% vanilla RespawnChest run untouched.
                if (Ascents.canReviveDead && Character.PlayerIsDeadOrDown()) return true;

                __result = new System.Collections.Generic.List<Photon.Pun.PhotonView>();
                if (Photon.Pun.PhotonNetwork.InRoom && !Photon.Pun.PhotonNetwork.OfflineMode && !Photon.Pun.PhotonNetwork.IsMasterClient)
                    return false;

                Vector3 dropPos = (spawnSpots != null && spawnSpots.Count > 0 && spawnSpots[0] != null)
                    ? spawnSpots[0].position
                    : __instance.transform.position + Vector3.up * 0.9f;
                Quaternion dropRot = Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f);

                // Strictly use the statue's vanilla SpawnPool / LootData (RespawnCoffin -> LuggageAncient -> Mythic items)
                GameObject prefab = null;
                string usedPool = "none";
                try
                {
                    if (__instance.spawnPool != SpawnPool.None)
                    {
                        prefab = LootData.GetRandomItem(__instance.spawnPool, false);
                        if (prefab != null) usedPool = __instance.spawnPool.ToString();
                    }
                    if (prefab == null)
                    {
                        prefab = LootData.GetRandomItem(SpawnPool.RespawnCoffin, false);
                        if (prefab != null) usedPool = "RespawnCoffin";
                    }
                    if (prefab == null)
                    {
                        prefab = LootData.GetRandomItem(SpawnPool.LuggageAncient, false);
                        if (prefab != null) usedPool = "LuggageAncient";
                    }
                }
                catch (Exception poolEx)
                {
                    Plugin.Log?.LogWarning("[RespawnChest] LootData.GetRandomItem failed: " + poolEx.Message);
                }

                // Final safety: pick a random Mythic item from ItemDatabase if all pools returned null
                if (prefab == null)
                {
                    var db = Zorro.Core.SingletonAsset<ItemDatabase>.Instance;
                    if (db != null && db.itemLookup != null)
                    {
                        var mythics = new System.Collections.Generic.List<Item>();
                        foreach (var kv in db.itemLookup)
                        {
                            var it = kv.Value;
                            if (it == null || it.gameObject == null) continue;
                            var ld = it.GetComponent<LootData>();
                            if (ld != null && ld.Rarity == Rarity.Mythic) mythics.Add(it);
                        }
                        if (mythics.Count > 0)
                        {
                            prefab = mythics[UnityEngine.Random.Range(0, mythics.Count)].gameObject;
                            usedPool = "MythicFallback";
                        }
                    }
                }

                if (prefab != null)
                {
                    var go = Photon.Pun.PhotonNetwork.InstantiateItemRoom(prefab.name, dropPos, dropRot);
                    if (go != null)
                    {
                        var pv = go.GetComponent<Photon.Pun.PhotonView>();
                        if (pv != null) __result.Add(pv);
                        if (__instance.HasSpawnTracking(out var tracker) && tracker != null && __result.Count > 0)
                        {
                            try { tracker.TrackSpawnedItems(__result); } catch { }
                        }
                        Plugin.Log?.LogInfo($"[RespawnChest] Nobody dead — dropped '{prefab.name}' from vanilla pool '{usedPool}' at {dropPos}");
                    }
                }
                else
                {
                    Plugin.Log?.LogWarning("[RespawnChest] Nobody dead — no vanilla item found in RespawnCoffin/LuggageAncient/Mythic");
                }
                return false;
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning("[RespawnChest] SpawnItems prefix error: " + e.Message);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(RespawnChest), nameof(RespawnChest.Interact_CastFinished))]
    public static class Patch_RespawnChest_Interact_CastFinished
    {
        static void Postfix(RespawnChest __instance, Character interactor)
        {
            try
            {
                if (__instance == null) return;
                if (Ascents.canReviveDead && Character.PlayerIsDeadOrDown()) return;
                if (Photon.Pun.PhotonNetwork.InRoom && !Photon.Pun.PhotonNetwork.OfflineMode && !Photon.Pun.PhotonNetwork.IsMasterClient) return;
                int id = __instance.GetInstanceID();
                Patch_RespawnChest_SpawnItems.DroppedIds.Remove(id);
                __instance.StartCoroutine(EnsureStatueDrop(__instance, id));
            }
            catch { }
        }

        static System.Collections.IEnumerator EnsureStatueDrop(RespawnChest chest, int id)
        {
            yield return new WaitForSeconds(0.45f);
            if (chest == null) yield break;
            if (Patch_RespawnChest_SpawnItems.DroppedIds.Contains(id)) yield break;
            Vector3 dropPos = chest.transform.position + Vector3.up * 1.15f + chest.transform.forward * 0.65f;
            var go = Patch_RespawnChest_SpawnItems.SpawnVanillaStatueLoot(chest, dropPos);
            if (go != null)
                Plugin.Log?.LogInfo($"[RespawnChest] Fallback after Interact_CastFinished spawned '{go.name}' at {dropPos}");
        }
    }

    /// <summary>Temporarily disables Breakable.breakOnCollision after statue spawn so Panacea/CureAll cannot shatter on impact.</summary>
    public class UltraSpawnBreakableGuard : MonoBehaviour
    {
        private Breakable _brk;
        private float _restoreAt;
        private bool _armed;

        public void Arm(Breakable brk, float seconds)
        {
            _brk = brk;
            if (_brk == null) { Destroy(this); return; }
            _brk.breakOnCollision = false;
            _restoreAt = Time.unscaledTime + Mathf.Max(0.5f, seconds);
            _armed = true;
        }

        private void Update()
        {
            if (!_armed) return;
            if (Time.unscaledTime >= _restoreAt)
            {
                if (_brk != null) _brk.breakOnCollision = true;
                _armed = false;
                Destroy(this);
            }
        }
    }
}
