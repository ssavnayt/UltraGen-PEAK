using System;
using System.Collections;
using System.Collections.Generic;
using Peak;
using Photon.Pun;
using UnityEngine;
using Zorro.Core;
using Zorro.Core.Serizalization;

namespace UltraGen
{
    public static class LastStandingItemKit
    {
        private static Item _cachedDagger;
        private static Item _cachedBlowgun;
        private static Item _cachedBackpack;
        private static bool _scanned;

        private static void EnsureScanned()
        {
            if (_scanned) return;
            _scanned = true;
            try
            {
                _cachedDagger = FindByNames("RitualDagger", "Ritual Dagger", "AncientDagger", "Dagger", "Shank");
                _cachedBlowgun = FindByNames("Blowgun", "BlowGun", "BlowDart", "Blowdart", "SleepDart", "DartGun", "Sleep Blowgun");
                _cachedBackpack = FindByNames("Backpack");

                var db = SingletonAsset<ItemDatabase>.Instance;
                if (db != null && db.itemLookup != null)
                {
                    foreach (var kv in db.itemLookup)
                    {
                        var it = kv.Value;
                        if (it == null) continue;
                        string low = (it.name ?? "").ToLowerInvariant();
                        if (_cachedDagger == null)
                        {
                            if (it.GetComponentInChildren<RitualDaggerFeedBehavior>(true) != null ||
                                it.GetComponentInChildren<Action_SacrificeFriend>(true) != null ||
                                low.Contains("dagger") || low.Contains("shank"))
                            {
                                _cachedDagger = it;
                            }
                        }
                        if (_cachedBlowgun == null)
                        {
                            if (it.GetComponentInChildren<Action_RaycastDart>(true) != null ||
                                low.Contains("blowgun") || low.Contains("blowdart") ||
                                (low.Contains("dart") && !low.Contains("board")))
                            {
                                _cachedBlowgun = it;
                            }
                        }
                        if (_cachedBackpack == null && it is Backpack && low.Contains("backpack"))
                        {
                            _cachedBackpack = it;
                        }
                    }
                }
                Plugin.Log?.LogInfo($"[LastStanding] resolved items: dagger={(_cachedDagger != null ? _cachedDagger.name : "NULL")} blowgun={(_cachedBlowgun != null ? _cachedBlowgun.name : "NULL")} backpack={(_cachedBackpack != null ? _cachedBackpack.name : "NULL")}");
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning("[LastStanding] item scan failed: " + e.Message);
            }
        }

        private static Item FindByNames(params string[] names)
        {
            foreach (var n in names)
            {
                try
                {
                    if (ItemDatabase.TryGetItem(n, out var it) && it != null) return it;
                }
                catch { }
            }
            return null;
        }

        private static ItemInstanceData NewData()
        {
            var data = new ItemInstanceData(Guid.NewGuid());
            try { ItemInstanceDataHandler.AddInstanceData(data); } catch { }
            return data;
        }

        public static void EquipPvpLoadoutHost(Character c)
        {
            if (c == null || c.player == null) return;
            EnsureScanned();
            var player = c.player;
            try
            {
                // Clear existing main slots
                if (player.itemSlots != null)
                {
                    for (int i = 0; i < player.itemSlots.Length; i++)
                    {
                        if (player.itemSlots[i] != null) player.itemSlots[i].EmptyOut();
                    }
                }

                // Main slots: 2 daggers + 1 sleep blowgun
                if (player.itemSlots != null && player.itemSlots.Length >= 3)
                {
                    if (_cachedDagger != null)
                    {
                        player.itemSlots[0].SetItem(_cachedDagger, NewData());
                        player.itemSlots[1].SetItem(_cachedDagger, NewData());
                    }
                    if (_cachedBlowgun != null)
                    {
                        player.itemSlots[2].SetItem(_cachedBlowgun, NewData());
                    }
                }

                // Backpack: 2 daggers + 2 sleep blowguns
                if (player.backpackSlot != null && _cachedBackpack != null)
                {
                    player.backpackSlot.EmptyOut();
                    var bpInstData = NewData();
                    var bpData = new BackpackData();
                    bpData.Init();
                    if (_cachedDagger != null)
                    {
                        bpData.itemSlots[0].SetItem(_cachedDagger, NewData());
                        bpData.itemSlots[1].SetItem(_cachedDagger, NewData());
                    }
                    if (_cachedBlowgun != null)
                    {
                        bpData.itemSlots[2].SetItem(_cachedBlowgun, NewData());
                        bpData.itemSlots[3].SetItem(_cachedBlowgun, NewData());
                    }
                    Plugin.Log?.LogInfo($"[LastStanding] backpack filled: count={bpData.FilledSlotCount()}/4 dagger={(_cachedDagger != null ? _cachedDagger.name : "NULL")} blowgun={(_cachedBlowgun != null ? _cachedBlowgun.name : "NULL")}");
                    bpInstData.data[DataEntryKey.BackpackData] = bpData;
                    player.backpackSlot.backpackType = BackpackSlot.BackpackType.Backpack;
                    player.backpackSlot.SetItem(_cachedBackpack, bpInstData);
                    try { ItemInstanceDataHandler.AddInstanceData(bpInstData); } catch { }
                    try { c.refs?.backpackHandler?.activeBackpackVisuals?.RefreshPocketBehaviors(player); } catch { }
                }

                // Sync to remote clients if in multiplayer room
                var pView = player.GetComponent<PhotonView>();
                if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && PhotonNetwork.IsMasterClient && pView != null)
                {
                    var sync = new InventorySyncData(player.itemSlots, player.backpackSlot, player.tempFullSlot);
                    byte[] payload = IBinarySerializable.ToManagedArray(sync);
                    pView.RPC("SyncInventoryRPC", RpcTarget.Others, payload, true);
                }

                try { player.itemsChangedAction?.Invoke(player.itemSlots); } catch { }
                try { c.refs?.items?.RefreshAllCharacterCarryWeightRPC(); } catch { }
                try
                {
                    if (c.IsLocal && c.refs?.items != null && player.itemSlots != null && player.itemSlots.Length > 0 && !player.itemSlots[0].IsEmpty())
                        c.refs.items.EquipSlot(Optionable<byte>.Some(0));
                }
                catch { }
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning("[LastStanding] EquipPvpLoadoutHost: " + e.Message);
            }
        }
    }

    public class LastStandingPvpRuntime : MonoBehaviour
    {
        public static LastStandingPvpRuntime Current;

        public Vector3 arenaOrigin = new Vector3(0f, 1800f, 0f);
        public Vector3[] spawnPoints = new Vector3[0];
        public bool active;
        public bool finished;
        public string winnerName = "";
        public int aliveCount;
        public int initialCount;

        private UltraRunController _ctl;
        private float _nextScanAt;
        private float _returnLobbyAt = -1f;
        private bool _returnTriggered;
        private bool _armed;

        public void Begin(UltraRunController ctl, Vector3 origin, Vector3[] spawns, bool isHost)
        {
            Current = this;
            _ctl = ctl;
            arenaOrigin = origin;
            spawnPoints = spawns ?? new Vector3[0];
            active = true;
            finished = false;
            winnerName = "";
            _returnLobbyAt = -1f;
            _returnTriggered = false;
            _armed = false;
            StartCoroutine(StartSequence(isHost));
        }

        private IEnumerator StartSequence(bool isHost)
        {
            // Give clients a moment to finish building the arena floor before warping
            yield return new WaitForSeconds(0.55f);

            if (isHost)
            {
                var all = new List<Character>();
                if (Character.AllCharacters != null)
                {
                    for (int i = 0; i < Character.AllCharacters.Count; i++)
                    {
                        var c = Character.AllCharacters[i];
                        if (HazardUtil.IsRealPlayer(c)) all.Add(c);
                    }
                }
                initialCount = all.Count;
                aliveCount = all.Count;

                for (int i = 0; i < all.Count; i++)
                {
                    var c = all[i];
                    Vector3 sp = spawnPoints.Length > 0 ? spawnPoints[i % spawnPoints.Length] : arenaOrigin + Vector3.up * 0.5f;
                    try
                    {
                        if (c.photonView != null && PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode)
                            c.photonView.RPC("RPCA_ReviveAtPosition", RpcTarget.All, sp, true, -1);
                        else
                        {
                            if (c.data != null)
                            {
                                c.data.dead = false;
                                c.data.passedOut = false;
                                c.data.fullyPassedOut = false;
                            }
                        }
                    }
                    catch { }
                    try { c.refs?.afflictions?.ClearAllStatus(); } catch { }
                    try { c.gameOver = false; } catch { }

                    if (_ctl != null) _ctl.NetworkWarpCharacter(c, sp, true);
                    LastStandingItemKit.EquipPvpLoadoutHost(c);
                }
            }

            yield return new WaitForSeconds(0.9f);
            _armed = true;
            _nextScanAt = Time.time + 0.25f;
            if (_ctl != null) _ctl.Toast(Loc.T("ls.toast.start"), new Color(1f, 0.78f, 0.32f));
        }

        public void OnWinnerBroadcast(string name)
        {
            if (finished) return;
            finished = true;
            winnerName = string.IsNullOrEmpty(name) ? Loc.T("ls.winner.none") : name;
            _returnLobbyAt = Time.time + 5.0f;
            try { AssetLib.Play2D("sfx_roblox_win.wav", 0.65f, 1.0f); } catch { }
            if (_ctl != null) _ctl.Toast(Loc.F("ls.toast.winner", winnerName), new Color(0.55f, 1f, 0.62f));
        }

        public string GetHudTitle()
        {
            if (finished) return Loc.F("ls.hud.winner", winnerName);
            return Loc.T("ls.hud.title");
        }

        public string GetHudStatus()
        {
            if (finished) return Loc.T("ls.hud.returning");
            return Loc.F("ls.hud.alive", aliveCount);
        }

        public Color GetHudAccent()
        {
            return finished ? new Color(0.45f, 1f, 0.58f, 1f) : new Color(1f, 0.34f, 0.28f, 1f);
        }

        private void Update()
        {
            if (!active) return;

            if (finished)
            {
                if (!_returnTriggered && _returnLobbyAt > 0f && Time.time >= _returnLobbyAt)
                {
                    _returnTriggered = true;
                    if (_ctl != null) _ctl.ReturnAllToLobbyFromLastStanding();
                }
                return;
            }

            if (Time.time < _nextScanAt) return;
            _nextScanAt = Time.time + 0.25f;

            var alive = new List<Character>();
            if (Character.AllCharacters != null)
            {
                for (int i = 0; i < Character.AllCharacters.Count; i++)
                {
                    var c = Character.AllCharacters[i];
                    if (HazardUtil.IsRealPlayer(c) && c.data != null && !c.data.dead)
                        alive.Add(c);
                }
            }
            aliveCount = alive.Count;

            if (!_armed || !Plugin.IsHostOrOffline()) return;

            bool roundOver = (initialCount >= 2 && aliveCount <= 1) || (initialCount == 1 && aliveCount == 0);
            if (!roundOver) return;

            string win = Loc.T("ls.winner.none");
            if (alive.Count == 1)
            {
                var w = alive[0];
                try
                {
                    if (w.photonView != null && w.photonView.Owner != null && !string.IsNullOrEmpty(w.photonView.Owner.NickName))
                        win = w.photonView.Owner.NickName;
                    else if (w.player != null)
                        win = w.player.name;
                }
                catch { }
            }
            OnWinnerBroadcast(win);
            Plugin.BroadcastLastStandingWin(win);
        }

        private void OnDestroy()
        {
            if (Current == this) Current = null;
        }
    }

    public static class LastStandingPvpArena
    {
        public static readonly Vector3 ArenaOrigin = new Vector3(0f, 1800f, 0f);
        private const float HalfSize = 18f;
        private const float WallH = 4.6f;

        public static (GameObject root, Vector3[] spawns, StageEnv env) Build(Transform parent, int seed)
        {
            var go = new GameObject("UltraLastStandingPvpArena");
            go.transform.SetParent(parent, false);
            var root = go.transform;

            var floorMat = Kit.Lit("ls_floor", Color.white, Kit.TexChecker(StageEnv.Hex("#4a423a"), StageEnv.Hex("#312c27"), 12), 0.14f, 0f, null, new Vector2(9f, 9f));
            var wallMat = Kit.Solid("ls_wall", "#8a705b", 0.14f, 0f);
            var trimMat = Kit.Solid("ls_trim", "#d9822b", 0.25f, 0.2f);
            var glowMat = Kit.Emissive("ls_glow", new Color(1f, 0.48f, 0.18f), 2.2f);

            // Arena floor slab
            Kit.Box(root, "ArenaFloor", ArenaOrigin + new Vector3(0f, -0.5f, 0f), new Vector3(HalfSize * 2f + 2f, 1f, HalfSize * 2f + 2f), floorMat);

            // Perimeter walls (non-climbable)
            foreach (float sx in new[] { -HalfSize, HalfSize })
                Kit.NoClimb(Kit.Box(root, "WallX", ArenaOrigin + new Vector3(sx, WallH * 0.5f, 0f), new Vector3(1.2f, WallH, HalfSize * 2f + 1.2f), wallMat));
            foreach (float sz in new[] { -HalfSize, HalfSize })
                Kit.NoClimb(Kit.Box(root, "WallZ", ArenaOrigin + new Vector3(0f, WallH * 0.5f, sz), new Vector3(HalfSize * 2f + 1.2f, WallH, 1.2f), wallMat));

            // Glowing arena rim trim
            foreach (float sx in new[] { -HalfSize + 0.65f, HalfSize - 0.65f })
                Kit.Box(root, "TrimX", ArenaOrigin + new Vector3(sx, 0.22f, 0f), new Vector3(0.22f, 0.44f, HalfSize * 2f - 1.2f), trimMat, null, false);
            foreach (float sz in new[] { -HalfSize + 0.65f, HalfSize - 0.65f })
                Kit.Box(root, "TrimZ", ArenaOrigin + new Vector3(0f, 0.22f, sz), new Vector3(HalfSize * 2f - 1.2f, 0.44f, 0.22f), trimMat, null, false);

            // Central cover pedestal
            Kit.Box(root, "CenterBase", ArenaOrigin + new Vector3(0f, 0.6f, 0f), new Vector3(3.4f, 1.2f, 3.4f), wallMat);
            Kit.Box(root, "CenterCap", ArenaOrigin + new Vector3(0f, 1.25f, 0f), new Vector3(3.7f, 0.14f, 3.7f), trimMat, null, false);

            // 4 symmetric cover pillars + corner braziers
            float cp = 8.0f;
            foreach (float sx in new[] { -1f, 1f })
            foreach (float sz in new[] { -1f, 1f })
            {
                Kit.NoClimb(Kit.Box(root, "CoverPillar", ArenaOrigin + new Vector3(sx * cp, 1.5f, sz * cp), new Vector3(2.4f, 3.0f, 2.4f), wallMat));
                Kit.Box(root, "CoverCap", ArenaOrigin + new Vector3(sx * cp, 3.08f, sz * cp), new Vector3(2.65f, 0.16f, 2.65f), trimMat, null, false);

                Vector3 brPos = ArenaOrigin + new Vector3(sx * (HalfSize - 2.0f), 1.0f, sz * (HalfSize - 2.0f));
                Kit.Cylinder(root, "Brazier", brPos, 0.5f, 2.0f, wallMat, null, false);
                Kit.Sphere(root, "Flame", brPos + Vector3.up * 1.15f, 0.36f, glowMat, null, false);
                Kit.PointLight(root, brPos + Vector3.up * 2.0f, new Color(1f, 0.58f, 0.26f), 2.2f, 22f, "BrazierLight");
            }

            // Title sign
            Kit.Sign(root, "ArenaSign", ArenaOrigin + new Vector3(0f, 5.8f, HalfSize - 0.8f), 180f, 10f, 1.4f,
                Kit.Solid("ls_sign_bg", "#1a1412", 0.3f), "THE LAST STANDING", new Color(1f, 0.42f, 0.28f), 0.11f, 0.2f);

            // 12 evenly spaced ring spawns facing inward
            var spawns = new Vector3[12];
            for (int i = 0; i < spawns.Length; i++)
            {
                float a = (i / (float)spawns.Length) * Mathf.PI * 2f;
                spawns[i] = ArenaOrigin + new Vector3(Mathf.Cos(a) * 12.0f, 0.35f, Mathf.Sin(a) * 12.0f);
            }

            var env = StageEnv.Day("#ff9c5e", "#3b2330", "#1e1620", new Color(0.55f, 0.38f, 0.32f), 1.05f);
            env.fogStart = 45f;
            env.fogEnd = 180f;
            env.timeOfDay = 20.5f;

            return (go, spawns, env);
        }
    }
}
