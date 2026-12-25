using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ExitGames.Client.Photon;
using Peak;
using Peak.Network;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;
using UnityEngine.Rendering;
using Zorro.Core;

namespace UltraGen
{
    /// <summary>
    /// Full run controller: replaces vanilla map with procedural UltraGen stages, handles campfires,
    /// transitions, hazards, checkpoints, co-op events and the custom end screen.
    /// </summary>
    public class UltraRunController : MonoBehaviour
    {
        public static UltraRunController Instance;
        public static bool IsActive => Instance != null && Instance._active;

        private bool _active;
        private RunPlan _plan;
        private int _stageIndex;
        private Transform _arenaRoot;
        private StageResult _stage;
        private UltraStageRuntime _runtime;
        private StageEnv _env;

        private Vector3 _checkpoint;
        private float _checkpointYaw;
        private string _checkpointLabel = "";

        private Campfire _campfire;
        private RespawnChest _vanillaRespawnChest;
        private Transform _vanillaRespawnChestTransform;
        private readonly List<SingleItemSpawner> _vanillaCampfireSpawners = new List<SingleItemSpawner>();
        private readonly List<Vector3> _vanillaSpawnerOffsets = new List<Vector3>();
        private Transform _campfireTransform;
        private Campfire _customCampfire;
        private GameObject _spawnLitCampfireGo;
        private Transform _customCampfireTransform;
        private Vector3 _beachCampfireHomePos;
        private Quaternion _beachCampfireHomeRot = Quaternion.identity;
        private Vector3 _beachSpawnPos;
        private Quaternion _beachSpawnRot = Quaternion.identity;
        private bool _campfireIsVanilla;
        private Vector3 _campfirePos;
        private readonly List<GameObject> _spawnedStageBackpacks = new List<GameObject>();

        private void CleanupUnpickedBackpacks()
        {
            if (_spawnedStageBackpacks.Count == 0) return;
            bool isHost = !PhotonNetwork.InRoom || PhotonNetwork.OfflineMode || PhotonNetwork.IsMasterClient;
            for (int i = _spawnedStageBackpacks.Count - 1; i >= 0; i--)
            {
                var go = _spawnedStageBackpacks[i];
                if (go == null) { _spawnedStageBackpacks.RemoveAt(i); continue; }
                try
                {
                    var it = go.GetComponent<Item>();
                    // Only remove backpacks still lying unpicked on the ground
                    if (it == null || it.itemState == ItemState.Ground)
                    {
                        var pv = go.GetComponent<PhotonView>();
                        if (isHost && pv != null && PhotonNetwork.InRoom)
                            PhotonNetwork.Destroy(pv);
                        else if (isHost)
                            Destroy(go);
                    }
                }
                catch { }
                _spawnedStageBackpacks.RemoveAt(i);
            }
        }

        private GameObject _mapRoot;
        private GameObject _miscRoot;
        private GameObject _fogSystemRoot;
        private GameObject _scoutmasterRoot;
        private bool _vanillaStage;
        private int _vanillaSlot;
        private readonly List<GameObject> _vanillaActiveChain = new List<GameObject>();

        private readonly Dictionary<int, UltraMine> _mines = new Dictionary<int, UltraMine>();
        private readonly Dictionary<int, float> _vehicleHitAt = new Dictionary<int, float>();
        private readonly Dictionary<int, float> _vehicleInvulnUntil = new Dictionary<int, float>();
        private readonly Dictionary<int, float> _obstacleWarpAt = new Dictionary<int, float>();
        private readonly Dictionary<int, int> _roadHits = new Dictionary<int, int>();
        private readonly ModAntiCheat _antiCheat = new ModAntiCheat();
        private float _lastLocalHazardAt = -99f;
        private float _lastWarpAt = -99f;
        private float _lastFallWarpAt = -99f;
        private bool _warpRunnerActive;
        private bool _warpHasRequest;
        private Vector3 _warpTarget;
        private bool _warpPoof;

        private float _advanceAt = -1f;
        private float _nextStageSyncAt = -1f;
        private bool _advancing;
        private bool _ending;
        private bool _endHandled;
        private bool _endScreenOpened;
        private bool _airportRequested;
        private bool _lastStandingActive;
        private bool _lastStandingFinished;
        private GameObject _lastStandingRoot;

        private Camera _cam;
        private CameraClearFlags _origCamClear;
        private Color _origCamBg;
        private bool _camCached;

        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static MethodInfo _miWarpPlayer;
        private static MethodInfo _miAddForce;
        private static MethodInfo _miFall;
        private static MethodInfo _miUnFall;
        private static MethodInfo _miMoveRigs;
        private static MethodInfo _miEndGame;
        private static MethodInfo _miRunEndGame;
        private static MethodInfo _miMenuOpen;
        private static MethodInfo _miCampfireUpdateLit;
        private static FieldInfo _fiCampfireSkipMorale;
        private static FieldInfo _fiCampfireFireStarted;
        private static FieldInfo _fiMapCurrentSegment;
        private static FieldInfo _fiMapFinished;
        private static FieldInfo _fiMapEnded;

        // ------------------------------------------------------------------ HUD state (read by Plugin)
        public string HudTitle = "";
        public string HudHint = "";
        public string HudCounter = "";
        public float HudTitleTime = -99f;
        public string HudToast = "";
        public float HudToastTime = -99f;
        public Color HudToastColor = Color.white;
        public int StageIndex => _stageIndex;
        public int StageCount => _plan != null ? _plan.Count : 0;
        public bool Active => _active;
        public Vector3 CheckpointPos => _checkpoint;
        public bool IsVanillaStage => _vanillaStage;
        public bool IsMinecraftParkourStage => _active && !_vanillaStage && _plan != null && _stageIndex >= 0 && _stageIndex < _plan.Count && !_plan.Stages[_stageIndex].Vanilla && _plan.Stages[_stageIndex].Stage == ModStage.MinecraftParkour;
        public bool IsRedLightGreenLightStage => _active && !_vanillaStage && _plan != null && _stageIndex >= 0 && _stageIndex < _plan.Count && !_plan.Stages[_stageIndex].Vanilla && _plan.Stages[_stageIndex].Stage == ModStage.RedLightGreenLight;
        public RunPlan Plan => _plan;
        public bool IsHostAuthority => IsHostNow();

        /// <summary>Used when the host syncs a late-joining client to the current stage.</summary>
        public void SyncToHostStage(RunPlan plan, int stageIdx)
        {
            if (!_active) return;
            bool planChanged = false;
            if (plan != null)
            {
                if (_plan == null || _plan.Seed != plan.Seed || _plan.Mode != plan.Mode || _plan.Count != plan.Count || _plan.Players != plan.Players)
                {
                    planChanged = true;
                }
                else
                {
                    for (int i = 0; i < plan.Count; i++)
                    {
                        var a = _plan.Stages[i];
                        var b = plan.Stages[i];
                        if (a.Vanilla != b.Vanilla || a.VanillaSlot != b.VanillaSlot || a.Stage != b.Stage)
                        {
                            planChanged = true;
                            break;
                        }
                    }
                }
                _plan = plan;
            }
            if (_plan == null || _plan.Count == 0) return;
            stageIdx = Mathf.Clamp(stageIdx, 0, _plan.Count - 1);
            if (!planChanged && stageIdx == _stageIndex && _arenaRoot != null && _stage != null) return;
            if (planChanged)
                Plugin.Log.LogInfo($"[UltraGen] SyncToHostStage: plan changed -> mode={_plan.Mode} seed={_plan.Seed} players={_plan.Players} stage={stageIdx}");
            _ending = false;
            _endHandled = false;
            _endScreenOpened = false;
            _airportRequested = false;
            BuildStage(stageIdx);
        }

        // ------------------------------------------------------------------ reflection helpers
        private static void CacheReflection()
        {
            if (_miWarpPlayer != null) return;
            try
            {
                _miWarpPlayer = typeof(Character).GetMethod("WarpPlayer", AnyInstance, null, new[] { typeof(Vector3), typeof(bool) }, null);
                _miAddForce = typeof(Character).GetMethod("AddForceAtPosition", AnyInstance, null, new[] { typeof(Vector3), typeof(Vector3), typeof(float) }, null);
                _miFall = typeof(Character).GetMethod("Fall", AnyInstance, null, new[] { typeof(float), typeof(float) }, null);
                _miUnFall = typeof(Character).GetMethod("RPCA_UnFall", AnyInstance, null, Type.EmptyTypes, null);
                _miMoveRigs = typeof(CharacterRagdoll).GetMethod("MoveAllRigsInDirection", AnyInstance, null, new[] { typeof(Vector3) }, null);
                _miEndGame = typeof(Character).GetMethod("EndGame", AnyInstance, null, Type.EmptyTypes, null);
                _miRunEndGame = typeof(RunManager).GetMethod("EndGame", AnyInstance, null, Type.EmptyTypes, null);
                _miMenuOpen = typeof(MenuWindow).GetMethod("Open", AnyInstance, null, Type.EmptyTypes, null);
                _miCampfireUpdateLit = typeof(Campfire).GetMethod("UpdateLit", AnyInstance, null, Type.EmptyTypes, null);
                _fiCampfireSkipMorale = typeof(Campfire).GetField("skipMoraleBoost", AnyInstance);
                _fiCampfireFireStarted = typeof(Campfire).GetField("fireHasStarted", AnyInstance);
                _fiMapCurrentSegment = typeof(MapHandler).GetField("currentSegment", AnyInstance);
                _fiMapFinished = typeof(MapHandler).GetField("hasFinishedStartRoutine", AnyInstance);
                _fiMapEnded = typeof(MapHandler).GetField("hasEnded", AnyInstance);
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning("[UltraGen] reflection cache failed: " + e);
            }
        }

        private static void SetMapFlag(string field, object value)
        {
            try
            {
                var mh = Singleton<MapHandler>.Instance;
                if (mh == null) return;
                FieldInfo fi = field == "hasFinishedStartRoutine" ? _fiMapFinished : _fiMapEnded;
                fi?.SetValue(mh, value);
            }
            catch { }
        }

        private static void SetCurrentSegment(int seg)
        {
            try
            {
                var mh = Singleton<MapHandler>.Instance;
                if (mh == null) return;
                _fiMapCurrentSegment?.SetValue(mh, seg);
            }
            catch { }
        }

        public static void ForceMapInitialized()
        {
            CacheReflection();
            SetMapFlag("hasFinishedStartRoutine", true);
            SetMapFlag("hasEnded", false);
        }

        private static bool IsHostNow()
        {
            try
            {
                if (!PhotonNetwork.InRoom) return true;
                if (PhotonNetwork.OfflineMode) return true;
                return PhotonNetwork.IsMasterClient;
            }
            catch { return true; }
        }

        private static bool InRoomNow()
        {
            try { return PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode; } catch { return false; }
        }

        // ------------------------------------------------------------------ init
        public void Init(RunPlan plan, int startStage = 0)
        {
            Instance = this;
            CacheReflection();
            _active = true;
            _plan = plan;
            _stageIndex = 0;
            _ending = false;
            _endHandled = false;
            _endScreenOpened = false;
            _airportRequested = false;
            _advancing = false;

            try { Quicksave.ShouldUseSaveData = false; } catch { }
            try { Kit.Init(null); } catch (Exception e) { Plugin.Log.LogWarning("[UltraGen] Kit.Init: " + e.Message); }

            var scene = gameObject.scene;
            try
            {
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root == null) continue;
                    if (root.name == "Map" && _mapRoot == null) _mapRoot = root;
                    else if (root.name == "Misc" && _miscRoot == null) _miscRoot = root;
                    else if (root.name == "FogSphereSystem" && _fogSystemRoot == null) _fogSystemRoot = root;
                    else if (root.name == "ScoutmasterSpawner" && _scoutmasterRoot == null) _scoutmasterRoot = root;
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[UltraGen] root scan: " + e.Message); }

            // capture the original beach spawn position before we move SpawnPoints around
            try
            {
                var spList = SpawnPoint.allSpawnPoints;
                if (spList != null && spList.Count > 0 && spList[0] != null)
                {
                    _beachSpawnPos = spList[0].transform.position;
                    _beachSpawnRot = spList[0].transform.rotation;
                }
            }
            catch { }

            // extract the vanilla campfire (inner Campfire object, not the whole Beach_Campfire root)
            // and keep it outside of Map so hiding Map does not hide it.
            try
            {
                var mh = Singleton<MapHandler>.Instance;
                if (mh != null && mh.segments != null && mh.segments.Length > 0 && mh.segments[0].segmentCampfire != null)
                {
                    _campfire = mh.segments[0].segmentCampfire.GetComponentInChildren<Campfire>(true);
                    if (_campfire != null)
                    {
                        _campfireTransform = _campfire.transform;
                        _beachCampfireHomePos = _campfireTransform.position;
                        _beachCampfireHomeRot = _campfireTransform.rotation;
                        _campfireTransform.SetParent(transform, true);
                        _campfire.gameObject.SetActive(true);
                        _campfire.burnsFor = 999999f;
                        Plugin.Log.LogInfo("[UltraGen] extracted vanilla beach campfire: " + _campfire.name + " at " + _beachCampfireHomePos.ToString("F1"));
                    }
                }
                if (_campfire == null) Plugin.Log.LogError("[UltraGen] could not find vanilla campfire!");
                else
                {
                    _customCampfire = _campfire;
                    _customCampfireTransform = _campfireTransform;
                    _campfireIsVanilla = false;
                    _campfirePos = _beachCampfireHomePos;
                }
            }
            catch (Exception e) { Plugin.Log.LogError("[UltraGen] campfire extract: " + e); }

            // extract a real vanilla RespawnChest (Ancient Idol) with its native PhotonView intact
            try
            {
                var allChests = Resources.FindObjectsOfTypeAll<RespawnChest>();
                if (allChests != null)
                {
                    for (int i = 0; i < allChests.Length; i++)
                    {
                        var rc = allChests[i];
                        if (rc == null || rc.gameObject == null || !rc.gameObject.scene.IsValid()) continue;
                        if (rc.transform.root != null && rc.transform.root.name.StartsWith("UltraGen")) continue;
                        _vanillaRespawnChest = rc;
                        _vanillaRespawnChestTransform = rc.transform;
                        _vanillaRespawnChestTransform.SetParent(transform, true);
                        _vanillaRespawnChest.gameObject.SetActive(false);
                        Plugin.Log.LogInfo($"[UltraGen] extracted vanilla RespawnChest: {rc.name} viewID={(rc.photonView != null ? rc.photonView.ViewID : -1)}");
                        break;
                    }
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[UltraGen] RespawnChest extract: " + e.Message); }

            // extract vanilla campfire SingleItemSpawners (marshmallows/sausages with native playersInRoomRequirement)
            try
            {
                _vanillaCampfireSpawners.Clear();
                _vanillaSpawnerOffsets.Clear();
                var mhSp = Singleton<MapHandler>.Instance;
                if (mhSp != null && mhSp.segments != null)
                {
                    for (int s = 0; s < mhSp.segments.Length; s++)
                    {
                        var segCf = mhSp.segments[s].segmentCampfire;
                        if (segCf == null) continue;
                        var found = segCf.GetComponentsInChildren<SingleItemSpawner>(true);
                        if (found == null || found.Length == 0) continue;
                        Vector3 refPos = _campfireTransform != null ? _campfireTransform.position : segCf.transform.position;
                        var cfLocal = segCf.GetComponentInChildren<Campfire>(true);
                        if (cfLocal != null) refPos = cfLocal.transform.position;
                        for (int i = 0; i < found.Length; i++)
                        {
                            var sp = found[i];
                            if (sp == null || sp.prefab == null) continue;
                            Vector3 off = sp.transform.position - refPos;
                            // Only keep compact campfire-ring spawners
                            if (new Vector2(off.x, off.z).magnitude > 8f) continue;
                            string pname = sp.prefab.name.ToLowerInvariant();
                            if (pname.Contains("backpack"))
                            {
                                bool alreadyHasBp = false;
                                for (int k = 0; k < _vanillaCampfireSpawners.Count; k++)
                                    if (_vanillaCampfireSpawners[k].prefab != null && _vanillaCampfireSpawners[k].prefab.name.ToLowerInvariant().Contains("backpack"))
                                    { alreadyHasBp = true; break; }
                                if (alreadyHasBp) continue;
                            }
                            sp.transform.SetParent(transform, true);
                            sp.gameObject.SetActive(true);
                            _vanillaCampfireSpawners.Add(sp);
                            _vanillaSpawnerOffsets.Add(off);
                        }
                        if (_vanillaCampfireSpawners.Count > 0)
                        {
                            bool hasFood = false;
                            for (int k = 0; k < _vanillaCampfireSpawners.Count; k++)
                            {
                                var spn = (_vanillaCampfireSpawners[k].prefab != null ? _vanillaCampfireSpawners[k].prefab.name : "").ToLowerInvariant();
                                if (spn.Contains("marshmallow") || spn.Contains("glizzy") || spn.Contains("hotdog") || spn.Contains("sausage"))
                                { hasFood = true; break; }
                            }
                            Plugin.Log.LogInfo($"[UltraGen] segment {s}: extracted {_vanillaCampfireSpawners.Count} vanilla campfire spawners (hasFood={hasFood})");
                            if (hasFood) break;
                        }
                    }
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[UltraGen] campfire spawner extract: " + e.Message); }

            // hide vanilla scene visuals
            try { HideVanilla(); }
            catch (Exception e) { Plugin.Log.LogWarning("[UltraGen] HideVanilla: " + e.Message); }

            // cache camera
            try
            {
                _cam = Camera.main;
                if (_cam == null) _cam = FindFirstObjectByType<Camera>();
                if (_cam != null)
                {
                    _origCamClear = _cam.clearFlags;
                    _origCamBg = _cam.backgroundColor;
                    _camCached = true;
                }
            }
            catch { }

            int clampedStart = (_plan != null && _plan.Count > 0) ? Mathf.Clamp(startStage, 0, _plan.Count - 1) : 0;
            Plugin.Log.LogInfo($"[UltraGen] controller init: mode={_plan.Mode} stages={_plan.Count} seed={_plan.Seed} startStage={clampedStart}");
            BuildStage(clampedStart);
        }

        private void HideVanilla()
        {
            if (_miscRoot != null)
            {
                foreach (Transform ch in _miscRoot.transform)
                {
                    if (ch == null) continue;
                    if (ch.name == "SpawnPoints" || ch.name == "SpawnPoints (1)") continue;
                    ch.gameObject.SetActive(false);
                }
            }
            if (_fogSystemRoot != null) _fogSystemRoot.SetActive(false);
            if (_scoutmasterRoot != null) _scoutmasterRoot.SetActive(false);
            // Keep the Map root itself active: MapHandler (Singleton) lives on it and vanilla checks
            // use MapHandler.Exists / currentSegment. Hide all of its children (biomes, VOID, Global...).
            if (_mapRoot != null)
            {
                foreach (Transform ch in _mapRoot.transform)
                    if (ch != null) ch.gameObject.SetActive(false);
            }
        }

        private void OnDestroy()
        {
            DestroySpawnLitCampfire();
            if (Instance == this) Instance = null;
            _active = false;
            try { if (_arenaRoot != null) Destroy(_arenaRoot.gameObject); } catch { }
        }

        // ------------------------------------------------------------------ stage lifecycle
        private void BuildStage(int idx)
        {
            if (idx < 0 || idx >= _plan.Count) return;
            _advancing = false;
            _advanceAt = -1f;

            // teardown previous arena
            if (_arenaRoot != null)
            {
                try
                {
                    _arenaRoot.gameObject.SetActive(false);
                    Destroy(_arenaRoot.gameObject);
                }
                catch { }
                _arenaRoot = null;
            }
            DeactivateVanillaStage();
            _runtime = null;
            _stage = null;
            _env = null;
            _vanillaStage = false;
            _mines.Clear();
            _vehicleHitAt.Clear();
            _vehicleInvulnUntil.Clear();
            _obstacleWarpAt.Clear();
            _roadHits.Clear();
            UltraOpenCrate.ClearRegistry();
            UltraPushCrate.ClearRegistry();
            UltraCoopPlatform.ClearRegistry();
            UltraVehicle.All.Clear();
            _lastFallWarpAt = -99f;
            _warpHasRequest = false;

            _stageIndex = idx;
            var entry = _plan.Stages[idx];
            try { _antiCheat.ResetStage(Time.time, !entry.Vanilla); } catch { }
            if (!entry.Vanilla)
            {
                try
                {
                    int p = _plan.Players;
                    Plugin.Log.LogInfo($"[UltraGen] anti-cheat armed for modded stage {entry.Stage} (host-only, lobby={p})");
                }
                catch { }
            }

            if (entry.Vanilla) BuildVanillaStage(idx, entry.VanillaSlot);
            else BuildCustomStage(idx, entry.Stage);

            if (IsHostNow() && InRoomNow())
            {
                Plugin.BroadcastSyncStage(_plan, idx);
                _nextStageSyncAt = Time.time + 3.0f;
            }
            ShowStageTitle(idx);
            Plugin.Log.LogInfo($"[UltraGen] stage {idx + 1}/{_plan.Count}: {(entry.Vanilla ? "VANILLA slot " + entry.VanillaSlot : entry.Stage.ToString())} spawn={( _stage != null ? _stage.spawnPoint.ToString("F1") : "?")}");
        }

        private void BuildCustomStage(int idx, ModStage stage)
        {
            var arenaGo = new GameObject("UltraArena_" + stage);
            arenaGo.transform.SetParent(transform, false);
            arenaGo.transform.position = Vector3.zero;
            arenaGo.transform.rotation = Quaternion.identity;
            _arenaRoot = arenaGo.transform;
            _vanillaStage = false;

            StageResult res = null;
            try { res = StageFactory.Build(stage, _arenaRoot, _plan, idx); }
            catch (Exception e) { Plugin.Log.LogError("[UltraGen] build " + stage + " failed: " + e); }
            if (res == null)
            {
                res = new StageResult { env = StageEnv.Day("#3a86dc", "#8cc6f5", "#d9eccf", new Color(0.6f, 0.6f, 0.6f)) };
                Kit.Box(_arenaRoot, "FallbackFloor", new Vector3(0, -0.5f, 0), new Vector3(40, 1, 40), Kit.Solid("fallback_floor", "#808080"));
            }
            if (res.env == null) res.env = StageEnv.Day("#3a86dc", "#8cc6f5", "#d9eccf", new Color(0.6f, 0.6f, 0.6f));
            _stage = res;
            _env = res.env;
            _checkpoint = res.checkpointPoint;
            _checkpointYaw = res.checkpointYaw;
            _checkpointLabel = "Старт";
            _campfirePos = res.campfirePoint;
            _runtime = res.runtime;
            _campfireIsVanilla = false;

            // collect mines for network detonation
            if (stage == ModStage.Minefield)
            {
                try
                {
                    foreach (var m in arenaGo.GetComponentsInChildren<UltraMine>(true))
                        if (m != null) _mines[m.netId] = m;
                }
                catch { }
            }

            // campfire placement/reset
            try
            {
                _campfire = _customCampfire;
                _campfireTransform = _customCampfireTransform;
                if (_customCampfire != null)
                {
                    if (!_customCampfire.gameObject.activeSelf) _customCampfire.gameObject.SetActive(true);
                    _customCampfireTransform.SetParent(transform, true);
                    _customCampfireTransform.position = _campfirePos;
                    ResetCampfire(_customCampfire);
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[UltraGen] campfire place: " + e.Message); }

            // Place the STRICTLY VANILLA RespawnChest (Ancient Idol) grounded on the finish platform beside the campfire
            try
            {
                Physics.SyncTransforms();
                int mapMask = 1 << Kit.MapLayer;
                Vector3[] offsets =
                {
                    new Vector3(-2.6f, 0f, 0f),
                    new Vector3(2.6f, 0f, 0f),
                    new Vector3(0f, 0f, 2.6f),
                    new Vector3(0f, 0f, -2.6f),
                    new Vector3(-2.1f, 0f, 0f),
                    new Vector3(2.1f, 0f, 0f)
                };
                Vector3 idolPos = new Vector3(_campfirePos.x - 2.6f, _campfirePos.y, _campfirePos.z);
                float idolYaw = 90f;
                // First anchor campfire floor Y so idol sits on the exact same deck
                float deckY = _campfirePos.y;
                if (Physics.Raycast(_campfirePos + Vector3.up * 2.0f, Vector3.down, out RaycastHit cfHit, 6f, mapMask, QueryTriggerInteraction.Ignore))
                    deckY = cfHit.point.y;
                idolPos.y = deckY;

                foreach (var off in offsets)
                {
                    Vector3 probe = new Vector3(_campfirePos.x + off.x, deckY, _campfirePos.z + off.z);
                    if (Physics.Raycast(probe + Vector3.up * 2.5f, Vector3.down, out RaycastHit hit, 5f, mapMask, QueryTriggerInteraction.Ignore))
                    {
                        if (Mathf.Abs(hit.point.y - deckY) <= 0.75f && !Physics.CheckSphere(hit.point + Vector3.up * 1.1f, 0.55f, mapMask, QueryTriggerInteraction.Ignore))
                        {
                            idolPos = hit.point;
                            idolYaw = Mathf.Atan2(-off.x, -off.z) * Mathf.Rad2Deg;
                            break;
                        }
                    }
                }

                // Hide any builder-cloned duplicate if we have the real vanilla scene RespawnChest
                if (_vanillaRespawnChest != null && _vanillaRespawnChestTransform != null)
                {
                    if (_arenaRoot != null)
                    {
                        foreach (var oldRc in _arenaRoot.GetComponentsInChildren<RespawnChest>(true))
                            if (oldRc != null && oldRc != _vanillaRespawnChest) oldRc.gameObject.SetActive(false);
                        foreach (var oldFake in _arenaRoot.GetComponentsInChildren<UltraAncientIdol>(true))
                            if (oldFake != null) oldFake.gameObject.SetActive(false);
                    }
                    _vanillaRespawnChestTransform.SetParent(transform, true);
                    _vanillaRespawnChestTransform.position = idolPos;
                    _vanillaRespawnChestTransform.rotation = Quaternion.Euler(0f, idolYaw, 0f);
                    _vanillaRespawnChest.gameObject.SetActive(true);
                    try
                    {
                        var fiState = typeof(Luggage).GetField("state", AnyInstance);
                        if (fiState != null) fiState.SetValue(_vanillaRespawnChest, Luggage.LuggageState.Closed);
                        if (_vanillaRespawnChest.skeleton != null) _vanillaRespawnChest.skeleton.SetActive(true);
                        if (Luggage.ALL_LUGGAGE != null && !Luggage.ALL_LUGGAGE.Contains(_vanillaRespawnChest))
                            Luggage.ALL_LUGGAGE.Add(_vanillaRespawnChest);
                    }
                    catch { }
                    Kit.GroundObjectBottomToY(_vanillaRespawnChest.gameObject, idolPos.y);
                    Plugin.Log.LogInfo($"[UltraGen] placed REAL vanilla RespawnChest at {idolPos} (stage {stage})");
                }
                else if (_arenaRoot != null && _arenaRoot.GetComponentInChildren<RespawnChest>(true) == null)
                {
                    Kit.AncientStatue(_arenaRoot.transform, "CampfireAncientStatue", idolPos, 0.9f, idolYaw);
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[UltraGen] ancient idol place: " + e.Message); }

            // Spawn vanilla marshmallows & sausages beside the campfire (host/offline only; Photon replicates real items)
            if (IsHostNow())
            {
                try { CleanupUnpickedBackpacks(); SpawnCampfireVanillaFood(_campfirePos); }
                catch (Exception e) { Plugin.Log.LogWarning("[UltraGen] campfire food spawn: " + e.Message); }
            }

            try { ApplyEnvNow(); } catch { }
            try
            {
                Color accent = res.env != null ? res.env.skyMid : new Color(0.55f, 0.85f, 1f);
                if (res.env != null && res.env.skyMid.r + res.env.skyMid.g + res.env.skyMid.b < 0.4f) accent = new Color(1f, 0.72f, 0.35f);
                UltraVfx.StageIntroFx(_arenaRoot, res.spawnPoint, res.campfirePoint, accent);
            }
            catch { }

            SpawnLitCampfireNearSpawn(res.spawnPoint, res.spawnYaw);
            RepositionSpawnPoints(res.spawnPoint, res.spawnYaw);
            WarpLocalTo(res.spawnPoint, false);
            try { _runtime?.OnStageStart(this); } catch (Exception e) { Plugin.Log.LogError("[UltraGen] runtime start: " + e); }
        }

        private void SpawnCampfireVanillaFood(Vector3 campfirePos)
        {
            int mapMask = 1 << Kit.MapLayer;
            // Strictly vanilla path: move and invoke PEAK's own SingleItemSpawner.TrySpawnItems()
            bool spawnedFood = false;
            if (_vanillaCampfireSpawners.Count > 0)
            {
                int spawned = 0;
                for (int i = 0; i < _vanillaCampfireSpawners.Count; i++)
                {
                    var sp = _vanillaCampfireSpawners[i];
                    if (sp == null || sp.prefab == null) continue;
                    string pLow = sp.prefab.name.ToLowerInvariant();
                    bool isFood = pLow.Contains("marshmallow") || pLow.Contains("glizzy") || pLow.Contains("hotdog") || pLow.Contains("sausage");
                    Vector3 off = i < _vanillaSpawnerOffsets.Count ? _vanillaSpawnerOffsets[i] : Vector3.zero;
                    Vector3 pos = campfirePos + off;
                    if (Physics.Raycast(pos + Vector3.up * 2.5f, Vector3.down, out RaycastHit hit, 6f, mapMask, QueryTriggerInteraction.Ignore))
                        pos.y = hit.point.y + 0.05f;
                    sp.transform.position = pos;
                    try
                    {
                        if (PhotonNetwork.InRoom)
                        {
                            var res = sp.TrySpawnItems();
                            int cnt = res != null ? res.Count : 0;
                            spawned += cnt;
                            if (isFood && cnt > 0) spawnedFood = true;
                            if (pLow.Contains("backpack") && res != null)
                            {
                                for (int r = 0; r < res.Count; r++)
                                    if (res[r] != null && res[r].gameObject != null) _spawnedStageBackpacks.Add(res[r].gameObject);
                            }
                            Plugin.Log.LogInfo($"[UltraGen] spawner prefab={sp.prefab.name} req={sp.playersInRoomRequirement} spawned={cnt}");
                        }
                        else if (sp.playersInRoomRequirement <= 1)
                        {
                            // In offline/solo, avoid raw Instantiate of backpacks without a valid PhotonView
                            if (pLow.Contains("backpack") && ItemDatabase.TryGetItem(sp.prefab.name, out var bpItem) && bpItem != null)
                            {
                                var bpGo = LootSpawner.SpawnItem(bpItem, pos + Vector3.up * 0.12f, sp.transform.rotation);
                                if (bpGo != null) { spawned++; _spawnedStageBackpacks.Add(bpGo); }
                            }
                            else
                            {
                                Instantiate(sp.prefab, pos + Vector3.up * 0.1f, sp.transform.rotation);
                                spawned++;
                                if (isFood) spawnedFood = true;
                            }
                        }
                    }
                    catch (Exception ex) { Plugin.Log.LogWarning($"[UltraGen] vanilla TrySpawnItems({sp.prefab.name}): {ex.Message}"); }
                }
                Plugin.Log.LogInfo($"[UltraGen] vanilla SingleItemSpawner.TrySpawnItems() spawned {spawned} items at campfire (spawnedFood={spawnedFood})");
                if (spawnedFood) return;
            }

            // Fallback only if no vanilla campfire SingleItemSpawners exist in the scene:
            int playerCount = 1;
            try { if (PhotonNetwork.InRoom && PhotonNetwork.PlayerList != null) playerCount = Mathf.Max(1, PhotonNetwork.PlayerList.Length); } catch { }
            var db = Zorro.Core.SingletonAsset<ItemDatabase>.Instance;
            if (db == null || db.itemLookup == null) return;

            Item marshmallow = null;
            Item sausage = null;
            string[] mNames = { "Marshmallow", "MarshmallowStick", "Marshmallows" };
            string[] sNames = { "Glizzy", "Hotdog", "HotDog", "Sausage", "Weenie", "Wiener" };
            foreach (var n in mNames) if (marshmallow == null && ItemDatabase.TryGetItem(n, out var it) && it != null) marshmallow = it;
            foreach (var n in sNames) if (sausage == null && ItemDatabase.TryGetItem(n, out var it) && it != null) sausage = it;

            if (marshmallow == null || sausage == null)
            {
                foreach (var kv in db.itemLookup)
                {
                    var it = kv.Value;
                    if (it == null || string.IsNullOrEmpty(it.name)) continue;
                    string low = it.name.ToLowerInvariant();
                    if (marshmallow == null && low.Contains("marshmallow")) marshmallow = it;
                    if (sausage == null && (low.Contains("glizzy") || low.Contains("hotdog") || low.Contains("hot dog") || low.Contains("sausage"))) sausage = it;
                }
            }

            var toSpawn = new List<Item>();
            for (int p = 0; p < playerCount; p++)
            {
                if (marshmallow != null) toSpawn.Add(marshmallow);
                else if (sausage != null) toSpawn.Add(sausage);
            }

            if (toSpawn.Count == 0)
            {
                Plugin.Log.LogInfo("[UltraGen] campfire vanilla food: no marshmallow/sausage found in ItemDatabase");
                return;
            }

            for (int i = 0; i < toSpawn.Count; i++)
            {
                var item = toSpawn[i];
                float ang = (i / (float)toSpawn.Count) * Mathf.PI * 2f + 0.6f;
                Vector3 pos = campfirePos + new Vector3(Mathf.Cos(ang) * 1.9f, 0.35f, Mathf.Sin(ang) * 1.9f);
                if (Physics.Raycast(pos + Vector3.up * 2.0f, Vector3.down, out RaycastHit hit, 5f, mapMask, QueryTriggerInteraction.Ignore))
                    pos.y = hit.point.y + 0.25f;

                try
                {
                    if (PhotonNetwork.InRoom)
                        PhotonNetwork.InstantiateItemRoom(item.name, pos, Quaternion.Euler(0f, ang * Mathf.Rad2Deg, 0f));
                    else
                        LootSpawner.SpawnItem(item, pos, Quaternion.Euler(0f, ang * Mathf.Rad2Deg, 0f));
                }
                catch (Exception ex) { Plugin.Log.LogWarning($"[UltraGen] spawn {item.name}: {ex.Message}"); }
            }
            Plugin.Log.LogInfo($"[UltraGen] spawned {toSpawn.Count} vanilla campfire foods (marshmallow={(marshmallow != null ? marshmallow.name : "none")}, sausage={(sausage != null ? sausage.name : "none")})");
        }

        private void BuildVanillaStage(int idx, int slot)
        {
            _vanillaStage = true;
            _vanillaSlot = slot;
            _campfireIsVanilla = true;
            _env = null;
            // Keep MapHandler.currentSegment at 0 (Beach) so late-joiner spawn logic takes the
            // simple "spawn on shore" path and never touches vanilla fog/base-camp systems.
            SetCurrentSegment(0);

            Vector3 spawn = new Vector3(0f, 2f, 0f);
            float yaw = 0f;
            try
            {
                var mh = Singleton<MapHandler>.Instance;
                if (mh != null && mh.segments != null && slot >= 0 && slot < mh.segments.Length)
                {
                    if (slot == 5)
                    {
                        try { mh.ForceEnablePeak(); } catch (Exception e) { Plugin.Log.LogWarning("[UltraGen] ForceEnablePeak: " + e.Message); }
                    }
                    var seg = mh.segments[slot];
                    var segParent = seg.segmentParent;
                    var segCamp = seg.segmentCampfire;

                    // build the activation chain (segment + campfire) under Map
                    var chain = new List<GameObject>();
                    if (_mapRoot != null)
                    {
                        if (segCamp != null)
                        {
                            for (Transform t = segCamp.transform; t != null && t != _mapRoot.transform; t = t.parent)
                                if (!chain.Contains(t.gameObject)) chain.Add(t.gameObject);
                        }
                        if (segParent != null)
                        {
                            for (Transform t = segParent.transform; t != null && t != _mapRoot.transform; t = t.parent)
                                if (!chain.Contains(t.gameObject)) chain.Add(t.gameObject);
                        }

                        // make sure only the needed chain is active
                        foreach (Transform c in _mapRoot.transform)
                            if (c != null && !chain.Contains(c.gameObject)) c.gameObject.SetActive(false);
                        _mapRoot.SetActive(true);
                    }
                    for (int i = chain.Count - 1; i >= 0; i--)
                    {
                        if (chain[i] != null) chain[i].SetActive(true);
                    }
                    // prune siblings at every level of the chain
                    for (int i = 0; i < chain.Count; i++)
                    {
                        var go = chain[i];
                        if (go == null) continue;
                        foreach (Transform ch in go.transform)
                        {
                            if (ch == null) continue;
                            if (!chain.Contains(ch.gameObject))
                            {
                                ch.gameObject.SetActive(false);
                            }
                        }
                    }
                    _vanillaActiveChain.Clear();
                    _vanillaActiveChain.AddRange(chain);

                    // disable fog walls
                    try { if (seg.wallNext != null) seg.wallNext.SetActive(false); } catch { }
                    try { if (seg.wallPrevious != null) seg.wallPrevious.SetActive(false); } catch { }

                    // campfire selection
                    if (slot == 0 && _customCampfire != null)
                    {
                        // The Beach_Campfire root lost its Campfire child during extraction; put the
                        // extracted campfire back at its original world spot for the vanilla beach stage.
                        _campfire = _customCampfire;
                        _campfireTransform = _customCampfireTransform;
                        if (!_customCampfire.gameObject.activeSelf) _customCampfire.gameObject.SetActive(true);
                        _campfireTransform.position = _beachCampfireHomePos;
                        _campfireTransform.rotation = _beachCampfireHomeRot;
                        _campfirePos = _beachCampfireHomePos;
                        try { _campfire.burnsFor = 999999f; } catch { }
                    }
                    else
                    {
                        try { if (_customCampfire != null) _customCampfire.gameObject.SetActive(false); } catch { }
                        if (segCamp != null)
                        {
                            _campfire = segCamp.GetComponentInChildren<Campfire>(true);
                            if (_campfire != null)
                            {
                                _campfireTransform = _campfire.transform;
                                _campfirePos = _campfireTransform.position;
                                try { _campfire.burnsFor = 999999f; } catch { }
                            }
                        }
                        else _campfire = null;
                    }

                    if (slot == 0)
                    {
                        spawn = _beachSpawnPos + new Vector3(0f, 0.25f, 0f);
                        yaw = _beachSpawnRot.eulerAngles.y;
                    }
                    else if (seg.reconnectSpawnPos != null)
                    {
                        spawn = seg.reconnectSpawnPos.position + new Vector3(0f, 0.25f, 0f);
                        yaw = seg.reconnectSpawnPos.eulerAngles.y;
                        Plugin.Log.LogInfo($"[UltraGen] vanilla slot {slot} reconnectSpawnPos={spawn.ToString("F1")}");
                    }
                    else if (slot == 5 && mh.respawnThePeak != null)
                    {
                        spawn = mh.respawnThePeak.position + new Vector3(0f, 0.25f, 0f);
                        yaw = mh.respawnThePeak.eulerAngles.y;
                        Plugin.Log.LogInfo($"[UltraGen] vanilla slot 5 (Peak) respawnThePeak={spawn.ToString("F1")}");
                    }
                    else if (_campfireTransform != null)
                    {
                        spawn = _campfireTransform.position + new Vector3(3.2f, 1.6f, 3.2f);
                        yaw = _campfireTransform.eulerAngles.y;
                        Plugin.Log.LogInfo($"[UltraGen] vanilla slot {slot} no reconnectSpawnPos, using campfire fallback spawn={spawn.ToString("F1")}");
                    }
                    else if (segParent != null)
                    {
                        spawn = segParent.transform.position + new Vector3(0f, 2.5f, 0f);
                    }

                    // Safety fallback for vanilla segments without their own Campfire (e.g. some Kiln/Peak maps)
                    if (_campfire == null && _customCampfire != null)
                    {
                        _campfire = _customCampfire;
                        _campfireTransform = _customCampfireTransform;
                        if (!_customCampfire.gameObject.activeSelf) _customCampfire.gameObject.SetActive(true);
                        Vector3 cfPos = (slot == 5 && mh.respawnThePeak != null)
                            ? mh.respawnThePeak.position + Vector3.forward * 4f
                            : spawn + Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * 6f;
                        _campfireTransform.position = cfPos;
                        _campfireTransform.rotation = Quaternion.Euler(0f, yaw, 0f);
                        _campfirePos = cfPos;
                        try { _campfire.burnsFor = 999999f; } catch { }
                        Plugin.Log.LogInfo($"[UltraGen] vanilla slot {slot} had no campfire; placed fallback campfire at {cfPos.ToString("F1")}");
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("[UltraGen] vanilla stage activation failed: " + e);
            }

            // reset the active campfire now that it is active
            try { ResetCampfire(_campfire); } catch { }

            _stage = new StageResult
            {
                env = null,
                spawnPoint = spawn,
                spawnYaw = yaw,
                checkpointPoint = spawn,
                checkpointYaw = yaw,
                campfirePoint = _campfirePos
            };
            _checkpoint = spawn;
            _checkpointYaw = yaw;
            _checkpointLabel = "Старт";

            try { ApplyVanillaEnvNow(); } catch { }

            SpawnLitCampfireNearSpawn(spawn, yaw);
            RepositionSpawnPoints(spawn, yaw);
            WarpLocalTo(spawn, false);
        }

        private void DeactivateVanillaStage()
        {
            if (!_vanillaStage) return;
            _vanillaStage = false;
            try
            {
                foreach (var go in _vanillaActiveChain)
                    if (go != null) go.SetActive(false);
                _vanillaActiveChain.Clear();
                if (_mapRoot != null)
                {
                    foreach (Transform ch in _mapRoot.transform)
                        if (ch != null) ch.gameObject.SetActive(false);
                }
            }
            catch { }
            SetCurrentSegment(0);
            _campfireIsVanilla = false;
            // restore custom campfire as the active campfire
            try
            {
                if (_customCampfire != null)
                {
                    if (!_customCampfire.gameObject.activeSelf) _customCampfire.gameObject.SetActive(true);
                    _campfire = _customCampfire;
                    _campfireTransform = _customCampfireTransform;
                }
            }
            catch { }
        }

        private void ResetCampfire(Campfire c)
        {
            if (c == null) return;
            Patches.ResetCampfireState(c);
        }

        private void DestroySpawnLitCampfire()
        {
            if (_spawnLitCampfireGo != null)
            {
                try { Destroy(_spawnLitCampfireGo); } catch { }
                _spawnLitCampfireGo = null;
            }
        }

        private void SpawnLitCampfireNearSpawn(Vector3 spawnPos, float spawnYaw)
        {
            DestroySpawnLitCampfire();
            Campfire template = _customCampfire != null ? _customCampfire : _campfire;
            if (template == null) return;
            try
            {
                Physics.SyncTransforms();
                int mapMask = 1 << Kit.MapLayer;
                Quaternion rot = Quaternion.Euler(0f, spawnYaw, 0f);
                Vector3 right = rot * Vector3.right;
                Vector3 forward = rot * Vector3.forward;
                Vector3[] candidates =
                {
                    spawnPos + right * 2.6f,
                    spawnPos - right * 2.6f,
                    spawnPos + forward * 2.8f + right * 1.6f,
                    spawnPos + forward * 2.8f - right * 1.6f,
                    spawnPos - forward * 2.4f
                };

                Vector3 placePos = spawnPos + right * 2.6f;
                for (int i = 0; i < candidates.Length; i++)
                {
                    Vector3 probe = candidates[i];
                    if (Physics.Raycast(probe + Vector3.up * 2.5f, Vector3.down, out RaycastHit hit, 6f, mapMask, QueryTriggerInteraction.Ignore))
                    {
                        if (Mathf.Abs(hit.point.y - spawnPos.y) <= 1.2f)
                        {
                            placePos = hit.point;
                            break;
                        }
                    }
                }

                // Clone inside an inactive holder so Awake/OnEnable never runs before Photon components are stripped
                var holder = new GameObject("UltraSpawnLitCampfire");
                holder.SetActive(false);
                holder.transform.SetParent(transform, true);
                holder.transform.position = placePos;
                holder.transform.rotation = rot;

                var clone = Instantiate(template.gameObject, holder.transform);
                clone.name = "SpawnCookingCampfire";
                clone.transform.localPosition = Vector3.zero;
                clone.transform.localRotation = Quaternion.identity;

                // Strip Photon networking components so the decorative/cooking clone never conflicts with the real end campfire
                foreach (var pv in clone.GetComponentsInChildren<Photon.Pun.PhotonView>(true))
                    if (pv != null) DestroyImmediate(pv);
                foreach (var sp in clone.GetComponentsInChildren<SingleItemSpawner>(true))
                    if (sp != null) DestroyImmediate(sp);
                foreach (var lg in clone.GetComponentsInChildren<Luggage>(true))
                    if (lg != null) DestroyImmediate(lg);

                var cf = clone.GetComponentInChildren<Campfire>(true);
                if (cf != null)
                {
                    cf.state = Campfire.FireState.Lit;
                    cf.beenBurningFor = 0f;
                    cf.forceLit = true;
                    cf.burnsFor = 999999f;
                    _fiCampfireSkipMorale?.SetValue(cf, true);
                    _fiCampfireFireStarted?.SetValue(cf, true);
                    if (cf.logRoot != null)
                        foreach (Transform log in cf.logRoot) if (log != null) log.gameObject.SetActive(true);
                    if (cf.enableWhenLit != null) cf.enableWhenLit.SetActive(true);
                    if (cf.disableWhenLit != null) cf.disableWhenLit.SetActive(false);
                    if (cf.fireParticles != null) cf.fireParticles.Play(true);
                    if (cf.smokeParticlesLit != null) cf.smokeParticlesLit.Play(true);
                    if (cf.smokeParticlesOff != null) cf.smokeParticlesOff.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    _miCampfireUpdateLit?.Invoke(cf, null);
                    if (cf.loop != null) cf.loop.volume = 0.6f;
                }

                clone.SetActive(true);
                holder.SetActive(true);
                if (cf != null)
                {
                    try { _miCampfireUpdateLit?.Invoke(cf, null); } catch { }
                    try { if (cf.fireParticles != null) cf.fireParticles.Play(true); } catch { }
                    try { if (cf.smokeParticlesLit != null) cf.smokeParticlesLit.Play(true); } catch { }
                    try { if (cf.smokeParticlesOff != null) cf.smokeParticlesOff.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear); } catch { }
                }
                _spawnLitCampfireGo = holder;
                Plugin.Log.LogInfo($"[UltraGen] spawned lit cooking campfire near spawn at {placePos.ToString("F1")}");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[UltraGen] SpawnLitCampfireNearSpawn: " + e.Message); }
        }

        private void ShowStageTitle(int idx)
        {
            if (_plan == null) return;
            var entry = _plan.Stages[idx];
            HudCounter = $"Локация {idx + 1}/{_plan.Count}";
            if (entry.Vanilla)
            {
                string nm = null;
                try
                {
                    var mh = Singleton<MapHandler>.Instance;
                    if (mh != null && mh.segments != null && entry.VanillaSlot >= 0 && entry.VanillaSlot < mh.segments.Length)
                    {
                        var b = mh.segments[entry.VanillaSlot].biome;
                        switch (b)
                        {
                            case Biome.BiomeType.Shore: nm = "Пляж (Shore)"; break;
                            case Biome.BiomeType.Tropics: nm = "Тропики (Tropics)"; break;
                            case Biome.BiomeType.Roots: nm = "Корни (Roots)"; break;
                            case Biome.BiomeType.Alpine: nm = "Альпы (Alpine)"; break;
                            case Biome.BiomeType.Mesa: nm = "Меса (Mesa)"; break;
                            case Biome.BiomeType.Volcano: nm = "Кальдера (Caldera)"; break;
                            case Biome.BiomeType.Peak: nm = "Вершина (Peak)"; break;
                        }
                    }
                }
                catch { }
                if (string.IsNullOrEmpty(nm))
                {
                    switch (entry.VanillaSlot)
                    {
                        case 0: nm = "Пляж (Shore)"; break;
                        case 1: nm = "Тропики / Корни"; break;
                        case 2: nm = "Альпы / Меса"; break;
                        case 3: nm = "Кальдера (Caldera)"; break;
                        case 4: nm = "Горнило (The Kiln)"; break;
                        case 5: nm = "Вершина (Peak)"; break;
                        default: nm = "Ванильная локация"; break;
                    }
                }
                HudTitle = nm;
                HudHint = entry.VanillaSlot == 5
                    ? "Финальная локация PEAK — Вершина! Зажгите костёр, чтобы завершить забег."
                    : "Ванильный сегмент PEAK. Зажгите костёр, чтобы продолжить.";
            }
            else
            {
                HudTitle = StageInfo.Name(entry.Stage);
                HudHint = StageInfo.Hint(entry.Stage);
            }
            HudTitleTime = Time.time;
        }

        // ------------------------------------------------------------------ spawn points & warping
        private readonly Vector3[] _spawnOffsets =
        {
            new Vector3(0f, 0f, 0f), new Vector3(1.3f, 0f, 0.9f), new Vector3(-1.3f, 0f, 0.9f), new Vector3(0f, 0f, -1.4f)
        };

        private void RepositionSpawnPoints(Vector3 spawn, float yaw)
        {
            try
            {
                var list = SpawnPoint.allSpawnPoints;
                if (list == null) return;
                if (list.Count == 0)
                {
                    for (int i = 0; i < 4; i++)
                    {
                        var go = new GameObject("UltraSpawnPoint_" + i);
                        go.transform.SetParent(transform, false);
                        var sp = go.AddComponent<SpawnPoint>();
                    }
                }
                Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
                for (int i = 0; i < list.Count; i++)
                {
                    var sp = list[i];
                    if (sp == null) continue;
                    int k = i % 4;
                    sp.index = k + 1;
                    sp.startPassedOut = false;
                    sp.transform.position = spawn + _spawnOffsets[k] + new Vector3(0f, 0.05f, 0f);
                    sp.transform.rotation = rot;
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[UltraGen] RepositionSpawnPoints: " + e.Message); }
        }

        /// <summary>Zeroes all local character motion (ragdoll, held item, accumulated fall state).</summary>
        public void ResetLocalMotion(Character c)
        {
            if (c == null) return;
            try
            {
                if (c.refs != null && c.refs.ragdoll != null)
                {
                    var parts = c.refs.ragdoll.partList;
                    if (parts != null)
                    {
                        for (int i = 0; i < parts.Count; i++)
                        {
                            var part = parts[i];
                            if (part == null) continue;
                            try { part.forcesToAdd = Vector3.zero; } catch { }
                            try
                            {
                                var rb = part.Rig;
                                if (rb != null && !rb.isKinematic)
                                {
                                    rb.linearVelocity = Vector3.zero;
                                    rb.angularVelocity = Vector3.zero;
                                }
                            }
                            catch { }
                        }
                    }
                    try { c.refs.ragdoll.HaltBodyVelocity(); } catch { }
                }
                if (c.data != null)
                {
                    try
                    {
                        var it = c.data.currentItem;
                        if (it != null && it.rig != null)
                        {
                            it.rig.linearVelocity = Vector3.zero;
                            it.rig.angularVelocity = Vector3.zero;
                        }
                    }
                    catch { }
                    try
                    {
                        c.data.avarageVelocity = Vector3.zero;
                        c.data.avarageLastFrameVelocity = Vector3.zero;
                        c.data.fallSeconds = 0f;
                        c.data.sinceGrounded = 0f;
                        c.data.sinceJump = 0f;
                        c.data.isJumping = false;
                        c.data.chargingJump = false;
                        c.data.currentRagdollControll = 0f;
                    }
                    catch { }
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[UltraGen] ResetLocalMotion: " + e.Message); }
        }

        /// <summary>
        /// Zero-desync teleportation adopted from PeakLocations: routes through Photon
        /// WarpPlayerRPC(RpcTarget.All) so every peer warps the character's ragdoll & visuals identically.
        /// </summary>
        public void NetworkWarpCharacter(Character c, Vector3 pos, bool poof = true)
        {
            if (c == null) return;
            try
            {
                int actor = 0;
                if (c.photonView != null && c.photonView.Owner != null) actor = c.photonView.Owner.ActorNumber;
                if (actor > 0) GraceActor(actor, 2.5f);
            }
            catch { }

            try
            {
                if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && c.photonView != null)
                {
                    if (IsHostNow())
                    {
                        c.photonView.RPC("WarpPlayerRPC", RpcTarget.All, pos, poof);
                        _lastWarpAt = Time.time;
                        return;
                    }
                    else
                    {
                        Plugin.RequestHostWarp(pos, poof);
                        _lastWarpAt = Time.time;
                        return;
                    }
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[UltraGen] NetworkWarpCharacter: " + e.Message); }

            // Offline / single-player fallback
            _warpTarget = pos;
            _warpPoof = poof;
            _warpHasRequest = true;
            if (!_warpRunnerActive)
            {
                _warpRunnerActive = true;
                StartCoroutine(WarpRunner());
            }
        }

        private void WarpLocalTo(Vector3 pos, bool poof)
        {
            var c = Character.localCharacter;
            if (c != null)
            {
                NetworkWarpCharacter(c, pos, poof);
                return;
            }
            _warpTarget = pos;
            _warpPoof = poof;
            _warpHasRequest = true;
            if (!_warpRunnerActive)
            {
                _warpRunnerActive = true;
                StartCoroutine(WarpRunner());
            }
        }

        private IEnumerator WarpRunner()
        {
            var waitFixed = new WaitForFixedUpdate();
            try
            {
                while (_warpHasRequest)
                {
                    _warpHasRequest = false;
                    Vector3 target = _warpTarget;
                    bool poof = _warpPoof;
                    var c = Character.localCharacter;
                    if (c == null || c.data == null) continue;
                    // wait out any in-flight warp before starting a new one
                    float t0 = Time.time;
                    while (c != null && c.warping && Time.time - t0 < 4f)
                    {
                        yield return waitFixed;
                        c = Character.localCharacter;
                    }
                    if (c == null || c.data == null) continue;
                    if (c.warping) yield return null;
                    if (c.warping) continue;
                    ResetLocalMotion(c);
                    _lastWarpAt = Time.time;
                    Vector3 dest = target + new Vector3(0f, 1.15f, 0f);
                    try { if (c.photonView != null) GraceActor(c.photonView.OwnerActorNr, 3.5f); } catch { }
                    try { _miUnFall?.Invoke(c, null); } catch { }
                    try
                    {
                        if (c.refs != null && c.refs.ragdoll != null)
                        {
                            c.refs.ragdoll.HaltBodyVelocity();
                            Vector3 delta = dest - c.Center;
                            if (delta.sqrMagnitude > 0.25f)
                                _miMoveRigs?.Invoke(c.refs.ragdoll, new object[] { delta });
                            c.refs.ragdoll.HaltBodyVelocity();
                        }
                    }
                    catch { }
                    try { _miWarpPlayer?.Invoke(c, new object[] { dest, poof }); }
                    catch (Exception e) { Plugin.Log.LogWarning("[UltraGen] WarpLocalTo: " + e.Message); }
                    yield return null;
                    t0 = Time.time;
                    while (c != null && (c.warping || Time.time - t0 < 0.12f) && Time.time - t0 < 4f)
                    {
                        yield return waitFixed;
                        c = Character.localCharacter;
                    }
                    if (c != null)
                    {
                        ResetLocalMotion(c);
                        try { _miUnFall?.Invoke(c, null); } catch { }
                    }
                    c = Character.localCharacter;
                    if (c != null) ResetLocalMotion(c);
                }
            }
            finally { _warpRunnerActive = false; }
        }

        public void SetCheckpoint(Vector3 pos, float yaw, string label)
        {
            if (Vector3.Distance(_checkpoint, pos) < 0.35f && _checkpointLabel == label) return;
            _checkpoint = pos;
            _checkpointYaw = yaw;
            _checkpointLabel = label ?? "Чекпоинт";
            Toast("Чекпоинт: " + _checkpointLabel, new Color(0.55f, 1f, 0.62f));
            try { AssetLib.Play("action_get_up", pos, 0.55f, 1.15f); } catch { }
            try { _runtime?.OnCheckpointReached(_checkpoint, _checkpointLabel); } catch { }
        }

        /// <summary>
        /// Rewards one vanilla Bandage to the touching player, spawned on the ground under their feet.
        /// Clients ask the host via event 9.
        /// </summary>
        public bool GrantBandage(Character c, Vector3 fallbackPos)
        {
            if (!HazardUtil.IsRealPlayer(c) || c.data == null || c.data.dead) return false;
            try
            {
                if (IsHostNow())
                {
                    return LootSpawner.Give(c, LootKind.Bandage, fallbackPos + Vector3.up * 0.2f);
                }
                NetStageEvent(9, c.photonView.OwnerActorNr, 0);
                return true;
            }
            catch (Exception e) { Plugin.Log?.LogWarning("[UltraGen] bandage: " + e.Message); return false; }
        }

        private void GiveBandageHostByActor(int actor)
        {
            try
            {
                for (int i = 0; i < Character.AllCharacters.Count; i++)
                {
                    var c = Character.AllCharacters[i];
                    if (c == null || c.photonView == null) continue;
                    if (c.photonView.OwnerActorNr == actor)
                    {
                        LootSpawner.Give(c, LootKind.Bandage, c.Center);
                        return;
                    }
                }
            }
            catch { }
        }

        public void InteractOpenCrate(UltraOpenCrate crate)
        {
            if (crate == null || crate.opened) return;
            if (IsHostNow())
            {
                crate.OpenHost();
                NetStageEvent(5, crate.netId, 0);
            }
            else
            {
                NetStageEvent(6, crate.netId, 0);
            }
        }

        public void InteractPushCrate(UltraPushCrate crate)
        {
            if (crate == null || crate.pushed) return;
            if (IsHostNow())
            {
                crate.ExecuteHost();
                NetStageEvent(7, crate.netId, 0);
            }
            else
            {
                NetStageEvent(8, crate.netId, 0);
            }
        }

        /// <summary>
        /// Marks an anti-cheat grace window for the affected actor and, on remote clients, forwards it
        /// to the host (event 15) so legitimate knockbacks / respawn warps are not flagged by the host.
        /// </summary>
        public void GraceActor(int actor, float seconds)
        {
            if (actor <= 0 || seconds <= 0f) return;
            try { _antiCheat.MarkGrace(actor, seconds); } catch { }
            if (!IsHostNow())
            {
                try { NetStageEvent(15, actor, Mathf.RoundToInt(Mathf.Min(seconds, 8f) * 100f)); } catch { }
            }
        }

        public void WarpLocalToCheckpoint(string msg)
        {
            var c = Character.localCharacter;
            if (c == null || c.data.dead) return;
            if (!_warpHasRequest && Time.time - _lastWarpAt < 0.35f) return;
            WarpLocalTo(_checkpoint, false);
            if (!string.IsNullOrEmpty(msg)) Toast(msg, new Color(1f, 0.75f, 0.55f));
        }

        public void Toast(string msg, Color color)
        {
            if (string.IsNullOrEmpty(msg)) return;
            HudToast = msg;
            HudToastTime = Time.time;
            HudToastColor = color;
        }

        // ------------------------------------------------------------------ hazards
        public void DamageLocalCharacter(Character c, float amount, string msg)
        {
            if (c == null || c.data == null || c.data.dead) return;
            if (!c.photonView.IsMine) return;
            if (amount <= 0f) return;
            try
            {
                var aff = c.refs.afflictions;
                if (aff == null) return;
                float cur = aff.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Injury);
                float target = Mathf.Clamp01(cur + amount);
                aff.SetStatus(CharacterAfflictions.STATUSTYPE.Injury, target, true);
                float after = aff.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Injury);
                Plugin.Log?.LogInfo($"[UltraGen] DamageLocalCharacter amount={amount:F3} before={cur:F3} after={after:F3} msg={msg}");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[UltraGen] damage: " + e.Message); }
            try { GUIManager.instance.AddStatusFX(CharacterAfflictions.STATUSTYPE.Injury, Mathf.Clamp01(amount)); } catch { }
            _lastLocalHazardAt = Time.time;
            if (!string.IsNullOrEmpty(msg)) Toast(msg, new Color(1f, 0.42f, 0.38f));
            try { AssetLib.Play("impact_explosion_03", c.Center, 0.6f, 1.25f); } catch { }
        }

        /// <summary>Lava tick split: fire (Hot status) 2/3 + direct HP (Injury) 1/3 of the total tick.</summary>
        public void DamageLavaSplit(Character c, float total, string msg)
        {
            if (c == null || c.data == null || c.data.dead) return;
            if (!c.photonView.IsMine) return;
            if (total <= 0f) return;
            float fire = total * (2f / 3f);
            float hp = total - fire;
            try
            {
                var aff = c.refs.afflictions;
                if (aff != null)
                {
                    float curHot = aff.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Hot);
                    float curInj = aff.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Injury);
                    aff.SetStatus(CharacterAfflictions.STATUSTYPE.Hot, Mathf.Clamp01(curHot + fire), true);
                    aff.SetStatus(CharacterAfflictions.STATUSTYPE.Injury, Mathf.Clamp01(curInj + hp), true);
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[UltraGen] lava damage: " + e.Message); }
            _lastLocalHazardAt = Time.time;
            try { GraceActor(c.photonView.OwnerActorNr, 2.2f); } catch { }
            if (!string.IsNullOrEmpty(msg)) Toast(msg, new Color(1f, 0.5f, 0.15f));
        }

        public void OnObstacleKill(Character c, string msg, float damage = 0f)
        {
            if (!HazardUtil.IsRealPlayer(c) || c.data == null || c.data.dead) return;
            if (c.photonView != null && !c.photonView.IsMine) return;
            int key = c.photonView != null ? c.photonView.OwnerActorNr : -1;
            float last;
            if (_obstacleWarpAt.TryGetValue(key, out last) && Time.time - last < 0.8f) return;
            _obstacleWarpAt[key] = Time.time;
            try { GraceActor(key, 3.0f); } catch { }
            if (damage > 0f) DamageLocalCharacter(c, damage, msg);
            WarpLocalTo(_checkpoint, false);
            Toast(string.IsNullOrEmpty(msg) ? "Ай! Возврат к чекпоинту" : msg, new Color(1f, 0.75f, 0.55f));
            try { AssetLib.Play2D("sfx_gd_death.wav", 0.58f, 1.0f); } catch { }
        }

        private static Vector3 _roadDir(UltraVehicle v)
        {
            if (v == null) return Vector3.forward;
            Vector3 d = Vector3.zero;
            try { d[v.axis] = Mathf.Sign(v.speed); } catch { }
            return d.sqrMagnitude > 0.001f ? d : Vector3.forward;
        }

        public void VehicleHit(Character c, UltraVehicle v, Vector3 dir)
        {
            if (!HazardUtil.IsRealPlayer(c) || v == null || c.data == null || c.data.dead) return;
            if (!c.photonView.IsMine) return;
            int actor = c.photonView.OwnerActorNr;
            float inv;
            if (_vehicleInvulnUntil.TryGetValue(actor, out inv) && Time.time < inv) return;
            int id = v.GetInstanceID();
            float last;
            if (_vehicleHitAt.TryGetValue(id, out last) && Time.time - last < Mathf.Max(0.5f, v.hitCooldown)) return;
            _vehicleHitAt[id] = Time.time;
            _vehicleInvulnUntil[actor] = Time.time + 0.9f;
            try { GraceActor(actor, 2.5f); } catch { }
            float dmg = v.damage;
            string hitMsg = v.message;
            DamageLocalCharacter(c, dmg, hitMsg);
            // Crashing into a truck: 33% chance to knock 1-2 bandages loose at the impact point.
            if (v.kind == VehicleKind.Truck)
            {
                try
                {
                    int roll = UnityEngine.Random.Range(0, 100);
                    if (roll < 33)
                    {
                        int count = UnityEngine.Random.Range(1, 3);
                        Vector3 dropPos = c.Center + _roadDir(v) * 1.2f + Vector3.up * 0.1f;
                        for (int i = 0; i < count; i++)
                        {
                            if (IsHostNow())
                                LootSpawner.Spawn(LootKind.Bandage, new System.Random(id * 31 + i * 977 + roll), dropPos + new Vector3(i * 0.55f - 0.25f, 0f, i * 0.35f));
                            else
                                GrantBandage(c, dropPos);
                        }
                        Toast("Из грузовика выпало бинтов: " + count, new Color(0.65f, 1f, 0.72f));
                    }
                }
                catch { }
            }
            try
            {
                Vector3 d = dir.sqrMagnitude > 0.001f ? dir.normalized : Vector3.forward;
                // Vanilla-scale impulse: Scorpion hits with 500 at radius 2, arrows use radius 400;
                // the old ~20 impulse barely nudged the ragdoll. Throw sideways + up and ragdoll.
                float strength = Mathf.Max(280f, v.knockback * 24f);
                Vector3 force = (d * 1.15f + Vector3.up * 0.58f).normalized * strength;
                _miAddForce?.Invoke(c, new object[] { force, c.Center + Vector3.up * 0.1f, 3.4f });
                // actual ragdoll/fall state (replicated via RPCA_Fall)
                _miFall?.Invoke(c, new object[] { 2.6f, 0f });
            }
            catch { }
            // No checkpoint warp on vehicle hits: keep the damage, knockback and ragdoll only.
        }

        /// <summary>Client-side mine trigger request. The host is authoritative and broadcasts the blast (event 3).</summary>
        public bool MineExplode(UltraMine mine, Character c)
        {
            return RequestMineExplode(mine);
        }

        public bool MineExplodeByItem(UltraMine mine)
        {
            return RequestMineExplode(mine);
        }

        private bool RequestMineExplode(UltraMine mine)
        {
            if (mine == null || mine.exploded) return false;
            try
            {
                if (IsHostNow())
                {
                    HostExplodeMine(mine);
                }
                else
                {
                    NetStageEvent(4, mine.netId, 0); // host, please detonate this mine
                }
                return true;
            }
            catch (Exception e) { Plugin.Log.LogWarning("[UltraGen] mine request: " + e.Message); return false; }
        }

        private void HostExplodeMine(UltraMine mine)
        {
            if (mine == null || mine.exploded) return;
            ExplodeMineLocal(mine);
            NetStageEvent(3, mine.netId, 0); // broadcast blast so every client applies it to nearby players
            ApplyMineBlastLocal(mine);
            if (mine.mineType == MineType.Cluster)
            {
                try { StartCoroutine(ClusterSecondaryRoutine(mine)); } catch { }
            }
        }

        private void RemoteMineExploded(int netId)
        {
            UltraMine mine;
            if (!_mines.TryGetValue(netId, out mine) || mine == null || mine.exploded) return;
            ExplodeMineLocal(mine);
            ApplyMineBlastLocal(mine);
        }

        private void ExplodeMineLocal(UltraMine mine)
        {
            if (mine == null || mine.exploded) return;
            mine.exploded = true;
            try
            {
                var col = mine.GetComponent<Collider>();
                if (col != null) col.enabled = false;
                if (mine.visual != null) mine.visual.SetActive(false);
                Vector3 pos = mine.transform.position;
                bool hasVanillaFx = UltraExplosion.HasVanillaPrefab;
                UltraExplosion.Spawn(pos + Vector3.up * 0.4f, mine.blastRadius);
                if (!hasVanillaFx) AssetLib.Play("impact_explosion_03", pos, 1f, 0.9f);
                if (mine.mineType == MineType.Incendiary)
                    UltraVfx.Burst(pos + Vector3.up * 0.6f, new Color(1f, 0.42f, 0.12f), 26, 3.8f, 1.0f);
                else if (mine.mineType == MineType.Concussion)
                    UltraVfx.Burst(pos + Vector3.up * 0.6f, new Color(0.55f, 0.78f, 1f), 22, 4.4f, 0.7f);
                else if (mine.mineType == MineType.Fragmentation)
                    UltraVfx.Burst(pos + Vector3.up * 0.5f, new Color(1f, 0.72f, 0.35f), 30, 5.2f, 1.1f);
            }
            catch (Exception e) { Plugin.Log.LogWarning("[UltraGen] mine fx: " + e.Message); }
        }

        /// <summary>Applies the mine blast to the local player if they are inside its blast radius (all clients run this).</summary>
        private void ApplyMineBlastLocal(UltraMine mine)
        {
            if (mine == null) return;
            var c = Character.localCharacter;
            if (c == null || c.data == null || c.data.dead || (c.photonView != null && !c.photonView.IsMine)) return;
            Vector3 pos = mine.transform.position;
            if (Vector3.Distance(c.Center, pos) > mine.blastRadius + 1.2f) return;
            float dmg = mine.damage;
            string label = "Мина";
            switch (mine.mineType)
            {
                case MineType.Cluster: label = "Кластерная мина"; break;
                case MineType.Incendiary: label = "Зажигательная мина"; break;
                case MineType.Concussion: label = "Контузящая мина"; break;
                case MineType.Fragmentation: label = "Осколочная мина"; break;
            }
            try { GraceActor(c.photonView.OwnerActorNr, 4.5f); } catch { }
            Plugin.Log?.LogInfo($"[Minefield] blast hit local player: type={mine.mineType} dmg={dmg:F2} dist={Vector3.Distance(c.Center, pos):F2}");
            DamageLocalCharacter(c, dmg, label + "! −" + Mathf.RoundToInt(dmg * 100f) + " HP");
            if (mine.mineType == MineType.Incendiary)
            {
                try { float h0 = c.refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Hot); c.refs.afflictions.SetStatus(CharacterAfflictions.STATUSTYPE.Hot, Mathf.Clamp01(h0 + 0.35f), true); } catch { }
                try { GUIManager.instance.AddStatusFX(CharacterAfflictions.STATUSTYPE.Hot, 0.35f); } catch { }
            }
            try
            {
                Vector3 away = c.Center - pos; away.y = 0f;
                Vector3 dir = away.sqrMagnitude > 0.04f ? away.normalized : new Vector3((mine.netId % 2 == 0) ? 1f : -1f, 0f, 0f);
                float kb = mine.knockback;
                Vector3 force = dir * (kb * 0.24f) + Vector3.up * (kb * 1.3f);
                _miAddForce?.Invoke(c, new object[] { force, c.Center, 2.8f });
                float fall = mine.mineType == MineType.Concussion ? 2.5f : (mine.mineType == MineType.Fragmentation ? 1.6f : 1.25f);
                _miFall?.Invoke(c, new object[] { fall, 0f });
            }
            catch { }
        }

        private IEnumerator ClusterSecondaryRoutine(UltraMine mine)
        {
            if (mine == null) yield break;
            yield return new WaitForSeconds(0.28f);
            for (int k = 0; k < 3; k++)
            {
                if (mine == null) yield break;
                // Confirm the mine netId is still mapped; clients resolve the same exploded mine object.
                NetStageEvent(14, mine.netId, k);
                try { ApplyClusterSecondary(mine, k); } catch { }
                yield return new WaitForSeconds(0.24f);
            }
        }

        private void ApplyClusterSecondaryById(int netId, int k)
        {
            UltraMine mine;
            if (!_mines.TryGetValue(netId, out mine) || mine == null) return;
            try { ApplyClusterSecondary(mine, k); } catch { }
        }

        private void ApplyClusterSecondary(UltraMine mine, int k)
        {
            if (mine == null) return;
            Vector3 center = mine.transform.position;
            var rng = new System.Random(mine.netId * 977 + k * 131 + 17);
            float ang = (k / 3f) * Mathf.PI * 2f + (float)rng.NextDouble() * 1.2f;
            float rad = 1.7f + (float)rng.NextDouble() * 1.1f;
            Vector3 pos = center + new Vector3(Mathf.Cos(ang) * rad, 0.22f, Mathf.Sin(ang) * rad);
            const float subRadius = 2.9f;
            const float subDamage = 0.24f;
            try
            {
                bool hasVanillaSubFx = UltraExplosion.HasVanillaPrefab;
                UltraExplosion.Spawn(pos + Vector3.up * 0.25f, subRadius);
                if (!hasVanillaSubFx) AssetLib.Play("impact_explosion_03", pos, 0.75f, 1.25f);
                UltraVfx.Burst(pos + Vector3.up * 0.4f, new Color(1f, 0.62f, 0.25f), 14, 2.4f, 0.75f);
            }
            catch { }
            var c = Character.localCharacter;
            if (c == null || c.data == null || c.data.dead || !c.photonView.IsMine) return;
            if (Vector3.Distance(c.Center, pos) > subRadius + 1.0f) return;
            try { GraceActor(c.photonView.OwnerActorNr, 3.5f); } catch { }
            DamageLocalCharacter(c, subDamage, "Осколок кластерной мины! −" + Mathf.RoundToInt(subDamage * 100f) + " HP");
            try
            {
                Vector3 away = c.Center - pos; away.y = 0f;
                Vector3 dir = away.sqrMagnitude > 0.04f ? away.normalized : Vector3.forward;
                _miAddForce?.Invoke(c, new object[] { dir * 4.2f + Vector3.up * 18f, c.Center, 2.5f });
                _miFall?.Invoke(c, new object[] { 1.05f, 0f });
            }
            catch { }
        }

        public void MineOre(McOreBlock ore, Character interactor)
        {
            if (ore == null || ore.mined) return;
            try
            {
                if (IsHostNow())
                {
                    ore.MineHost();
                    NetStageEvent(17, ore.netId, 1);
                }
                else NetStageEvent(17, ore.netId, 0);
            }
            catch (Exception e) { Plugin.Log?.LogWarning("[UltraGen] MineOre: " + e.Message); }
        }

        public void MonsterCatch(Character c, BackroomsMonster m)
        {
            if (c == null || c.data == null || c.data.dead) return;
            if (!c.photonView.IsMine) return;
            try { GraceActor(c.photonView.OwnerActorNr, 4.0f); } catch { }
            DamageLocalCharacter(c, 0.13f, "Монстр поймал! −13 HP");
            try { m?.Banish(); } catch { }
            WarpLocalToCheckpoint("Монстр! Возврат к чекпоинту");
        }

        public void OnButtonPressed(UltraButton b, Character c)
        {
            if (b == null || b.pressed || b.pending || b.locked) return;
            if (!b.RequestLock()) return;
            try
            {
                if (IsHostNow())
                {
                    if (_runtime != null) _runtime.OnButtonPressed(b, c);
                    else b.ClearPending();
                }
                else
                {
                    // Remote clients only request a press; the host validates the unique correct button.
                    NetStageEvent(16, b.id, 0);
                }
            }
            catch (Exception e)
            {
                b.ClearPending();
                Plugin.Log.LogWarning("[UltraGen] button: " + e.Message);
            }
        }

        // ------------------------------------------------------------------ network stage events
        public void NetStageEvent(byte type, int a, int b)
        {
            if (!InRoomNow()) return;
            try
            {
                byte[] payload = new byte[10];
                payload[0] = (byte)_stageIndex;
                payload[1] = type;
                Array.Copy(BitConverter.GetBytes(a), 0, payload, 2, 4);
                Array.Copy(BitConverter.GetBytes(b), 0, payload, 6, 4);
                bool clientReq = type == 4 || type == 6 || type == 8 || type == 9 || type == 15 || type == 16
                    || (type == 17 && b == 0) || type == 20 || type == 23;
                var receivers = (clientReq && !IsHostNow()) ? ReceiverGroup.MasterClient : ReceiverGroup.Others;
                PhotonNetwork.RaiseEvent(174, payload, new RaiseEventOptions { Receivers = receivers }, SendOptions.SendReliable);
            }
            catch (Exception e) { Plugin.Log.LogWarning("[UltraGen] NetStageEvent: " + e.Message); }
        }

        public void ApplyNetStageEvent(byte type, int a, int b)
        {
            if (!_active) return;
            switch (type)
            {
                case 1:
                    // Button outcome broadcast by the host: a=0 rejected/cancel, a=1 wrong (red), a=2 correct (green + gate).
                    try { _runtime?.OnNetEvent(type, a, b); } catch { }
                    break;
                case 2:
                    // Red Light, Green Light phase sync broadcast by the host: a=phase (0=Green,1=Yellow,2=Red), b=durationMs.
                    try { _runtime?.OnNetEvent(type, a, b); } catch { }
                    break;
                case 3:
                    RemoteMineExploded(a);
                    break;
                case 4:
                    if (IsHostNow())
                    {
                        UltraMine reqMine;
                        if (_mines.TryGetValue(a, out reqMine) && reqMine != null && !reqMine.exploded)
                            HostExplodeMine(reqMine);
                    }
                    break;
                case 5:
                    try { UltraOpenCrate.Find(a)?.ApplyRemoteOpen(); } catch { }
                    break;
                case 6:
                    if (IsHostNow())
                    {
                        var oc = UltraOpenCrate.Find(a);
                        if (oc != null && !oc.opened)
                        {
                            oc.OpenHost();
                            NetStageEvent(5, a, 0);
                        }
                    }
                    break;
                case 7:
                    try { UltraPushCrate.Find(a)?.ApplyRemotePush(); } catch { }
                    break;
                case 8:
                    if (IsHostNow())
                    {
                        var pc = UltraPushCrate.Find(a);
                        if (pc != null && !pc.pushed)
                        {
                            pc.ExecuteHost();
                            NetStageEvent(7, a, 0);
                        }
                    }
                    break;
                case 9:
                    if (IsHostNow()) GiveBandageHostByActor(a);
                    break;
                case 10:
                    try { UltraRadio.Active?.ApplyRemoteState(a != 0, b); } catch { }
                    break;
                case 11:
                    // co-op platform unlocked (host-authoritative)
                    try { UltraCoopPlatform.Find(a)?.ApplyUnlocked(false); } catch { }
                    break;
                case 12:
                    // Backrooms synchronized blackout / runtime state
                    try { _runtime?.OnNetEvent(type, a, b); } catch { }
                    break;
                case 13:
                    // anti-cheat warning/rollback targeted at the offending actor
                    try { _antiCheat?.HandleEvent(this, a, b); } catch { }
                    break;
                case 14:
                    // cluster mine secondary explosion (k = a secondary index)
                    ApplyClusterSecondaryById(a, b);
                    break;
                case 15:
                    // remote client reports a legitimate grace window (knockback / hazard respawn warp)
                    if (IsHostNow() && a > 0)
                    {
                        int localA = -1;
                        try { if (PhotonNetwork.LocalPlayer != null) localA = PhotonNetwork.LocalPlayer.ActorNumber; } catch { }
                        if (a != localA) _antiCheat?.AcceptGraceRequest(a, b / 100f, Time.time);
                    }
                    break;
                case 16:
                    // remote client asks the host to validate a Find The Button press
                    if (IsHostNow())
                    {
                        if (_runtime != null) _runtime.OnButtonRequest(a);
                        else NetStageEvent(1, 0, a);
                    }
                    break;
                case 17:
                    // Minecraft ore block mined: b=1 means broadcast mined visual, b=0 asks host to mine
                    {
                        var ore = McOreBlock.Find(a);
                        if (ore == null) break;
                        if (b == 1) ore.ApplyRemoteMined();
                        else if (IsHostNow() && !ore.mined) { ore.MineHost(); NetStageEvent(17, a, 1); }
                    }
                    break;
                case 19:
                    // Gingerbread house synchronized state (storm, lock, power, pickup claim, reveal)
                    try { _runtime?.OnNetEvent(type, a, b); } catch { }
                    break;
                case 20:
                    // Gingerbread house client requests handled by the host (entrance notify, generator, pickup)
                    if (IsHostNow())
                    {
                        try { _runtime?.OnNetEvent(type, a, b); } catch { }
                    }
                    break;
                case 21:
                case 22:
                    // Backrooms monster position (21) and host-authoritative catch (22): host -> clients
                    try { _runtime?.OnNetEvent(type, a, b); } catch { }
                    break;
                case 23:
                    // Checkpoint gate open request for Minefield / LavaFloor (client -> host)
                    if (IsHostNow())
                    {
                        try { _runtime?.OnNetEvent(type, a, b); } catch { }
                    }
                    break;
            }
        }

        // ------------------------------------------------------------------ campfire / stage advance
        public void OnCampfireLit(Campfire c, bool updateSegment)
        {
            if (!_active || c == null) return;
            if (c != _campfire) return;
            if (!updateSegment) return;
            if (_advancing || _ending) return;
            _advancing = true;
            try { _runtime?.OnStageEnd(); } catch { }
            int idx = _stageIndex;
            bool last = _plan == null || idx >= _plan.Count - 1;
            Toast("Костёр зажжён!", new Color(1f, 0.86f, 0.45f));
            try
            {
                if (_plan != null && idx >= 0 && idx < _plan.Count && !_plan.Stages[idx].Vanilla && _plan.Stages[idx].Stage == ModStage.RobloxParkour)
                    AssetLib.Play2D("sfx_roblox_win.wav", 0.85f, 1.0f);
            }
            catch { }
            if (last)
            {
                _ending = true;
                if (IsHostNow()) StartCoroutine(EndRunSoon());
                else Plugin.Log.LogInfo("[UltraGen] last campfire lit; waiting for host to end run");
            }
            else
            {
                _advanceAt = Time.time + 1.0f;
            }
        }

        private IEnumerator EndRunSoon()
        {
            yield return new WaitForSecondsRealtime(0.8f);
            Character ch = Character.localCharacter;
            if (ch == null && Character.AllCharacters.Count > 0) ch = Character.AllCharacters[0];
            if (ch != null)
            {
                try { _miEndGame?.Invoke(ch, null); }
                catch (Exception e) { Plugin.Log.LogError("[UltraGen] EndGame call failed: " + e); }
            }
            else Plugin.Log.LogError("[UltraGen] cannot end run: no character");
        }

        private void AdvanceStage()
        {
            _advanceAt = -1f;
            int next = _stageIndex + 1;
            if (next < _plan.Count) BuildStage(next);
        }

        // ------------------------------------------------------------------ endgame
        public void StartLastStanding(int seed, bool isHost)
        {
            if (_lastStandingActive) return;
            _lastStandingActive = true;
            _ending = false;
            _endHandled = false;
            _endScreenOpened = false;
            _airportRequested = false;
            _advancing = true;
            _advanceAt = -1f;
            try
            {
                if (_lastStandingRoot != null) Destroy(_lastStandingRoot);
                var built = LastStandingPvpArena.Build(transform, seed);
                _lastStandingRoot = built.root;
                _env = built.env;
                ApplyEnvNow();
                var rt = _lastStandingRoot.AddComponent<LastStandingPvpRuntime>();
                rt.Begin(this, LastStandingPvpArena.ArenaOrigin, built.spawns, isHost);
                Plugin.Log.LogInfo($"[LastStanding] PvP arena started (seed={seed}, isHost={isHost})");
            }
            catch (Exception e) { Plugin.Log.LogError("[LastStanding] start failed: " + e); }
        }

        public void ReturnAllToLobbyFromLastStanding()
        {
            if (_airportRequested) return;
            _lastStandingFinished = true;
            _lastStandingActive = false;
            _airportRequested = true;
            try { SetMapFlag("hasEnded", true); } catch { }
            try
            {
                var goh = Singleton<GameOverHandler>.Instance;
                if (goh != null) goh.LoadAirport();
                else Plugin.Log.LogWarning("[LastStanding] GameOverHandler missing, cannot load airport");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[LastStanding] LoadAirport: " + e.Message); }
        }

        public void HandleEndGame()
        {
            if (_endHandled) return;
            int totalPlayersInRun = 0;
            if (Character.AllCharacters != null)
            {
                for (int i = 0; i < Character.AllCharacters.Count; i++)
                    if (HazardUtil.IsRealPlayer(Character.AllCharacters[i])) totalPlayersInRun++;
            }
            if (totalPlayersInRun >= 2 && IsHostNow() && Plugin.GetLastStanding() && !_lastStandingActive && !_lastStandingFinished)
            {
                bool allDead = true;
                if (Character.AllCharacters != null && Character.AllCharacters.Count > 0)
                {
                    for (int i = 0; i < Character.AllCharacters.Count; i++)
                    {
                        var ch = Character.AllCharacters[i];
                        if (HazardUtil.IsRealPlayer(ch) && ch.data != null && !ch.data.dead) { allDead = false; break; }
                    }
                }
                if (allDead)
                {
                    int seed = Environment.TickCount ^ UnityEngine.Random.Range(1, int.MaxValue);
                    StartLastStanding(seed, true);
                    Plugin.BroadcastLastStandingStart(seed);
                    return;
                }
            }
            _endHandled = true;
            _ending = true;
            _advancing = true;
            _advanceAt = -1f;
            try { Plugin.Log.LogInfo("[UltraGen] custom endgame handler"); } catch { }

            try { Quicksave.DestroySaveData(); } catch { }

            float runTime = 1f;
            try { if (RunManager.Instance != null) runTime = Mathf.Max(1f, RunManager.Instance.TimeSinceRunStarted); } catch { }

            var chars = new List<Character>();
            try
            {
                for (int i = 0; i < Character.AllCharacters.Count; i++)
                    if (HazardUtil.IsRealPlayer(Character.AllCharacters[i])) chars.Add(Character.AllCharacters[i]);
            }
            catch { }

            foreach (var c in chars)
            {
                try { c.gameOver = true; } catch { }
            }

            bool anyWinner = false;
            foreach (var c in chars)
            {
                try
                {
                    var st = c.refs != null ? c.refs.stats : null;
                    if (st == null) continue;
                    if (st.timelineInfo == null) st.timelineInfo = new List<EndScreen.TimelineInfo>();
                    if (st.timelineInfo.Count == 0)
                    {
                        var note = c.data != null && c.data.dead ? EndScreen.TimelineNote.Dead : EndScreen.TimelineNote.Won;
                        st.timelineInfo.Add(new EndScreen.TimelineInfo(Biome.BiomeType.Peak, Mathf.Max(1f, st.heightInUnits), runTime, note));
                    }
                    if (!c.data.dead)
                    {
                        st.Win();
                        st.FixLastEntry();
                        anyWinner = true;
                    }
                }
                catch (Exception e) { Plugin.Log.LogWarning("[UltraGen] endgame stats: " + e.Message); }
            }
            foreach (var c in chars)
            {
                try
                {
                    if (c.data != null && c.data.dead)
                    {
                        var st = c.refs != null ? c.refs.stats : null;
                        if (st != null) st.Lose(anyWinner);
                    }
                }
                catch { }
            }

            try { MenuWindow.CloseAllWindows(); } catch { }
            try { if (anyWinner) GlobalEvents.TriggerSomeoneWonRun(); } catch { }

            try
            {
                var gui = GUIManager.instance;
                var es = gui != null ? gui.endScreen : null;
                if (es != null)
                {
                    if (!es.gameObject.activeSelf) es.gameObject.SetActive(true);
                    _miMenuOpen?.Invoke(es, null);
                    _endScreenOpened = true;
                }
                else Plugin.Log.LogError("[UltraGen] GUIManager.endScreen missing");
            }
            catch (Exception e) { Plugin.Log.LogError("[UltraGen] open end screen: " + e); }

            try { GlobalEvents.TriggerRunEnded(); } catch { }
            try { _miRunEndGame?.Invoke(RunManager.Instance, null); } catch { }
        }

        private void MonitorEndScreen()
        {
            if (!_ending || !_endScreenOpened || _airportRequested) return;
            try
            {
                if (GameHandler.TryGetStatus<SceneSwitchingStatus>(out _)) return;
            }
            catch { }
            try
            {
                var players = new List<global::Player>();
                foreach (var p in PlayerHandler.GetAllPlayers()) if (p != null) players.Add(p);
                int n = players.Count;
                if (n == 0)
                {
                    // offline / fallback: only the local player counts
                    if (Player.localPlayer != null)
                    {
                        players.Add(Player.localPlayer);
                        n = 1;
                    }
                }
                if (n == 0) return;
                int closed = 0;
                for (int i = 0; i < n; i++) if (players[i].hasClosedEndScreen) closed++;
                int threshold;
                if (n > 4) threshold = n / 2;
                else if (n == 4) threshold = 3;
                else if (n == 3) threshold = 2;
                else threshold = n;
                if (threshold < 1) threshold = 1;
                if (closed >= threshold)
                {
                    _airportRequested = true;
                    SetMapFlag("hasEnded", true);
                    Plugin.Log.LogInfo($"[UltraGen] end screen closed by {closed}/{n}, loading airport");
                    var goh = Singleton<GameOverHandler>.Instance;
                    if (goh != null) goh.LoadAirport();
                    else Plugin.Log.LogWarning("[UltraGen] GameOverHandler missing, cannot load airport");
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[UltraGen] end monitor: " + e.Message); }
        }

        // ------------------------------------------------------------------ environment override
        private void ApplyEnvNow()
        {
            if (_env == null) return;
            if (!_camCached)
            {
                _cam = Camera.main; if (_cam == null) _cam = FindFirstObjectByType<Camera>();
                if (_cam != null) { _origCamClear = _cam.clearFlags; _origCamBg = _cam.backgroundColor; _camCached = true; }
            }
            ApplyEnv(_env);
        }

        private void ApplyVanillaEnvNow()
        {
            try
            {
                var amb = AmbienceManager.instance;
                var dn = DayNightManager.instance;
                if (amb != null)
                {
                    Shader.SetGlobalFloat("USEFOG", amb.useFog ? 1f : 0f);
                    Shader.SetGlobalFloat("MAXFOG", amb.maxFog);
                    RenderSettings.skybox = amb.skyboxMaterial;
                    RenderSettings.fogColor = amb.fogColor;
                    if (dn != null && amb.ambienceGradient != null)
                    {
                        Color col = amb.ambienceGradient.Evaluate(dn.timeOfDayNormalized);
                        RenderSettings.ambientLight = col * amb.brightness * col.a;
                    }
                }
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogDensity = 0.0015f;
                if (_camCached && _cam != null)
                {
                    _cam.clearFlags = _origCamClear;
                    _cam.backgroundColor = _origCamBg;
                }
                Shader.SetGlobalFloat("FogCutoutAmount", 0f);
                Shader.SetGlobalFloat("FakeMountainEnabled", 0f);
                Shader.SetGlobalFloat("_FogSphereSize", 9999999f);
            }
            catch { }
        }

        private void ApplyEnv(StageEnv env)
        {
            if (env == null) return;
            RenderSettings.fog = env.fog;
            RenderSettings.fogMode = env.fogExponential ? FogMode.ExponentialSquared : FogMode.Linear;
            RenderSettings.fogColor = env.fogColor;
            RenderSettings.fogStartDistance = env.fogStart;
            RenderSettings.fogEndDistance = env.fogEnd;
            RenderSettings.fogDensity = env.fogDensity;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = env.ambient;
            RenderSettings.ambientSkyColor = env.ambient;
            RenderSettings.skybox = null;

            Color bg = env.solidBackground ? env.backgroundColor : Color.Lerp(env.skyBottom, env.skyMid, 0.45f);
            if (_camCached && _cam != null)
            {
                _cam.clearFlags = CameraClearFlags.SolidColor;
                _cam.backgroundColor = bg;
            }

            Shader.SetGlobalFloat("USEFOG", 1f);
            Shader.SetGlobalFloat("MAXFOG", Mathf.Max(50f, env.fogEnd));
            Shader.SetGlobalFloat("FogEnabled", 0f);
            Shader.SetGlobalFloat("_FogSphereSize", 9999999f);
            Shader.SetGlobalFloat("LavaAlpha", 0f);
            Shader.SetGlobalFloat("FakeMountainEnabled", 0f);
            Shader.SetGlobalFloat("CloseDistanceMod", 1f);
            Shader.SetGlobalFloat("_GlobalHazeAmount", 0f);
            Shader.SetGlobalFloat("RimFresnelIntensity", 0f);
            Shader.SetGlobalFloat("BandFogAmount", 0f);
            Shader.SetGlobalFloat("SunSizeMult", 1f);
            Shader.SetGlobalFloat("HeightFogAmount", 0f);
            Shader.SetGlobalFloat("HeightFogHeight", 0f);
            Shader.SetGlobalFloat("GloomSoften", 0f);
            Shader.SetGlobalFloat("InSpace", 0f);
            Shader.SetGlobalFloat("EXTRAFOG", 0f);
            Shader.SetGlobalFloat("FogCutoutAmount", 0f);
            Shader.SetGlobalFloat("_TimeOfDay", env.timeOfDay);
            Shader.SetGlobalFloat("IsDay", 1f);
            Shader.SetGlobalFloat("IsDayReal", 1f);
            Shader.SetGlobalColor("SkyTopColor", env.skyTop);
            Shader.SetGlobalColor("SkyMidColor", env.skyMid);
            Shader.SetGlobalColor("SkyBottomColor", env.skyBottom);
            Shader.SetGlobalColor("DeepFogColor", env.fogColor);

            var dn = DayNightManager.instance;
            if (dn != null)
            {
                if (dn.sun != null)
                {
                    dn.sun.enabled = env.sunEnabled;
                    dn.sun.color = env.sunColor;
                    dn.sun.intensity = env.sunIntensity;
                }
                if (dn.moon != null) dn.moon.enabled = env.moonEnabled;
                if (dn.lensFlare != null) dn.lensFlare.enabled = false;
            }
        }

        // ------------------------------------------------------------------ unity loop
        private void Update()
        {
            if (!_active) return;
            if (_advanceAt > 0f && Time.time >= _advanceAt) AdvanceStage();
            if (IsHostNow() && InRoomNow() && Time.time >= _nextStageSyncAt)
            {
                _nextStageSyncAt = Time.time + 3.0f;
                Plugin.BroadcastSyncStageOnly(_stageIndex);
            }
            if (_ending) MonitorEndScreen();
            try { _runtime?.OnControllerUpdate(); } catch { }
            try { _antiCheat?.Tick(this, !_vanillaStage, _stage != null ? _stage.maxLegalY : 80f); } catch { }
            if (_plan != null && _stageIndex < _plan.Count && _stage != null && _stage.runtime == null && _runtime != null)
            {
                // no-op safety
            }
        }

        private void LateUpdate()
        {
            if (!_active) return;
            try
            {
                if (_env != null && !_vanillaStage) ApplyEnv(_env);
                else if (_vanillaStage) ApplyVanillaEnvNow();
            }
            catch { }
            // fall-through safety: never let the local player fall forever below a custom stage
            if (!_vanillaStage && _stage != null && _stage.fallLimitY > -900f)
            {
                try
                {
                    var c = Character.localCharacter;
                    if (c != null && c.data != null && !c.data.dead && c.photonView.IsMine &&
                        c.Center.y < _stage.fallLimitY && Time.time - _lastFallWarpAt > 0.75f && !_warpHasRequest)
                    {
                        _lastFallWarpAt = Time.time;
                        int fa = c.photonView.OwnerActorNr;
                        _obstacleWarpAt[fa] = Time.time;
                        float fdm = _stage.fallDamage;
                        if (fdm > 0f)
                        {
                            try { GraceActor(fa, 3.0f); } catch { }
                            DamageLocalCharacter(c, fdm, "Падение! −" + (fdm * 100f).ToString("0.#") + " HP · возврат к чекпоинту");
                        }
                        else Toast("Падение! Возврат к чекпоинту", new Color(1f, 0.75f, 0.55f));
                        WarpLocalTo(_checkpoint, false);
                        try { AssetLib.Play2D("sfx_gd_death.wav", 0.58f, 1.0f); } catch { }
                    }
                }
                catch { }
            }
        }
    }
}
