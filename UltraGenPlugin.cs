using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using ExitGames.Client.Photon;
using HarmonyLib;
using Peak;
using Peak.Network;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace UltraGen
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin, IOnEventCallback, IInRoomCallbacks
    {
        public const string PluginGuid = "com.ultragen.peak";
        public const string PluginName = "UltraGen";
        public const string PluginVersion = "1.0.6";

        public static ManualLogSource Log;
        private static Plugin _instance;
        private Harmony _harmony;

        private ConfigEntry<string> _cfgMode;
        private ConfigEntry<int> _cfgSingleStage;
        private ConfigEntry<bool> _cfgLastStanding;

        // ------------------------------------------------------------------ co-op plan/event sync
        private const byte EventPlan = 173;
        private const byte EventStageEvent = 174;
        private const byte EventSyncStage = 175;
        private const byte EventWarpRequest = 176;
        private const byte EventLastStanding = 177;
        public const byte EventPortableRadio = 178;
        public const string PropTracks = "ultragen_tracks";
        private const float TrackCheckGraceSeconds = 6.0f;
        private readonly Dictionary<int, float> _playerJoinTimes = new Dictionary<int, float>();
        private string _publishedTracksRoom;
        private float _nextTrackCheckTime;

        private static RunPlan _pendingPlan;
        private static bool _pendingPlanKnown;
        private static int _pendingStartStage = -1;

        // ------------------------------------------------------------------ custom RunSettings entry
        public const string CustomAllInOneId = "UltraGenAllInOne";
        private static readonly BindingFlags StaticAny = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static FieldInfo _fiDefaults;
        private static FieldInfo _fiDict;
        private static FieldInfo _fiAlpha;
        private static MethodInfo _miGetStringValue;
        private static MethodInfo _miSetStringValue;
        private static bool _customFirstEnsureDone;

        // ------------------------------------------------------------------ UI (uGUI)
        private UltraGenUI _ui;
        private GameObject _lobbyRadioRoot;
        private static readonly Vector3 LobbyRadioPos = new Vector3(-6.44f, 1.12f, 80f);
        private bool _showConfig;
        private int _lastToggleFrame = -1;
        private bool _legacyInputOk = true;
        private float _nextCustomEnsureTime;
        private static FieldInfo _fiCursorShowing;
        private static FieldInfo _fiBlockingInput;
        private bool _savedCursorStateValid;
        private CursorLockMode _savedCursorLock;
        private bool _savedCursorVisible;
        private bool _savedGuiCursorShowing;
        private bool _savedGuiBlockingInput;

        // ------------------------------------------------------------------ lifecycle
        private void Awake()
        {
            try { UltraPortableRadio.Ensure(); } catch { }
            _instance = this;
            Log = Logger;
            Log.LogInfo($"[UltraGen] v{PluginVersion} loading...");
            Loc.EnsureInit();

            _cfgMode = Config.Bind("General", "Mode", "Off",
                "Режим UltraGen для обычных забегов: Off, AllInOne, OnlyModded, Mix, Single, Combo. Меняется в меню F4.");
            _cfgSingleStage = Config.Bind("General", "SingleStage", 0,
                "Индекс локации для режима Single (0..9): 0 RobloxParkour, 1 LongRoad, 2 Backrooms, 3 Minefield, 4 LavaFloor, 5 TowerOfHell, 6 FindTheButton, 7 Minecraft Parkour, 8 GingerbreadHouse (Пряничный домик), 9 RedLightGreenLight (Красный свет — зелёный свет).");
            _cfgLastStanding = Config.Bind("General", "LastStanding", false,
                "The Last Standing: после гибели всех игроков запускает ПВП-арену до последнего выжившего.");

            try
            {
                _fiCursorShowing = typeof(GUIManager).GetField("<windowShowingCursor>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
                _fiBlockingInput = typeof(GUIManager).GetField("<windowBlockingInput>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
            }
            catch { }

            try
            {
                _harmony = new Harmony(PluginGuid);
                _harmony.PatchAll(Assembly.GetExecutingAssembly());
                Log.LogInfo("[UltraGen] Harmony patches applied.");
            }
            catch (Exception e)
            {
                Log.LogError("[UltraGen] Harmony PatchAll failed: " + e);
            }

            try
            {
                PhotonNetwork.EnableCloseConnection = true;
                PhotonNetwork.AddCallbackTarget(this);
                PublishLocalTracks();
            }
            catch (Exception e) { Log.LogWarning("[UltraGen] AddCallbackTarget: " + e.Message); }

            _ui = new UltraGenUI(
                mode => { SetModeConfig(mode); _ui?.RefreshConfig(GetMode(), GetSingleStage()); },
                idx => { SetSingleStageConfig(idx); _ui?.RefreshConfig(GetMode(), GetSingleStage()); },
                val => { if (CanHostControlLobby()) SetCustomAllInOne(val); else ShowHostOnlyToast(); },
                () => { if (_showConfig) ToggleConfig(); },
                () => TryInstantStart(),
                SetLastStanding
            );

            SceneManager.sceneLoaded += OnSceneLoaded;
            Log.LogInfo($"[UltraGen] ready. mode={GetMode()} single={GetSingleStage()}");
        }

        private void OnDestroy()
        {
            try { SceneManager.sceneLoaded -= OnSceneLoaded; } catch { }
            try { PhotonNetwork.RemoveCallbackTarget(this); } catch { }
            try { _ui?.Dispose(); _ui = null; } catch { }
            try { _harmony?.UnpatchSelf(); } catch { }
            if (_instance == this) _instance = null;
        }

        private void Update()
        {
            Loc.SyncWithGameLanguage();
            UpdateTrackVerification();
            // Throttled check so we don't allocate LINQ on every frame after initialization
            try
            {
                if (RunSettings.initialized && (!_customFirstEnsureDone || Time.unscaledTime >= _nextCustomEnsureTime))
                {
                    EnsureCustomSetting();
                    _nextCustomEnsureTime = Time.unscaledTime + 2.0f;
                }
            }
            catch { }

            // F4 toggle & Esc close (new InputSystem + legacy Input fallback)
            bool f4 = false;
            bool esc = false;
            try
            {
                var kb = UnityEngine.InputSystem.Keyboard.current;
                if (kb != null)
                {
                    if (kb.f4Key.wasPressedThisFrame) f4 = true;
                    if (_showConfig && kb.escapeKey.wasPressedThisFrame) esc = true;
                }
            }
            catch { }
            if (!f4 && !esc && _legacyInputOk)
            {
                try
                {
                    if (UnityEngine.Input.GetKeyDown(KeyCode.F4)) f4 = true;
                    if (_showConfig && UnityEngine.Input.GetKeyDown(KeyCode.Escape)) esc = true;
                }
                catch { _legacyInputOk = false; }
            }
            if ((f4 || esc) && Time.frameCount != _lastToggleFrame)
            {
                ToggleConfig();
            }

            // Update uGUI HUD & BoardingPass overlay
            try
            {
                if (_ui != null)
                {
                    bool bpOpen = false;
                    if (!_showConfig && RunSettings.initialized && RunSettings.IsCustomRun)
                    {
                        var bp = GUIManager.instance != null ? GUIManager.instance.boardingPass : null;
                        bpOpen = bp != null && bp.isOpen;
                    }
                    _ui.UpdateBoardingPass(bpOpen, bpOpen && GetCustomAllInOne());
                if (_showConfig) _ui.UpdateLookAtCoords();
                    _ui.UpdateHud(UltraRunController.Instance, !_showConfig, Time.time);
                }
            }
            catch (Exception e)
            {
                if (Time.frameCount % 300 == 0) Log?.LogWarning("[UltraGen] UI update: " + e.Message);
            }
        }

        private void LateUpdate()
        {
            if (!_showConfig) return;
            try
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            catch { }
            try
            {
                var gui = GUIManager.instance;
                if (gui != null)
                {
                    _fiCursorShowing?.SetValue(gui, true);
                    _fiBlockingInput?.SetValue(gui, true);
                }
            }
            catch { }
        }

        private void ToggleConfig()
        {
            bool opening = !_showConfig;
            _showConfig = opening;
            _lastToggleFrame = Time.frameCount;

            if (opening)
            {
                try
                {
                    _savedCursorLock = Cursor.lockState;
                    _savedCursorVisible = Cursor.visible;
                    var gui = GUIManager.instance;
                    if (gui != null)
                    {
                        _savedGuiCursorShowing = _fiCursorShowing != null && (bool)_fiCursorShowing.GetValue(gui);
                        _savedGuiBlockingInput = _fiBlockingInput != null && (bool)_fiBlockingInput.GetValue(gui);
                    }
                    else
                    {
                        _savedGuiCursorShowing = false;
                        _savedGuiBlockingInput = false;
                    }
                    _savedCursorStateValid = true;
                }
                catch { _savedCursorStateValid = false; }
            }
            else if (_savedCursorStateValid)
            {
                try
                {
                    Cursor.lockState = _savedCursorLock;
                    Cursor.visible = _savedCursorVisible;
                }
                catch { }
                try
                {
                    var gui = GUIManager.instance;
                    if (gui != null)
                    {
                        _fiCursorShowing?.SetValue(gui, _savedGuiCursorShowing);
                        _fiBlockingInput?.SetValue(gui, _savedGuiBlockingInput);
                    }
                }
                catch { }
                _savedCursorStateValid = false;
            }

            try
            {
                _ui?.SetConfigOpen(_showConfig, GetMode(), GetSingleStage());
            }
            catch (Exception e)
            {
                Log?.LogWarning("[UltraGen] SetConfigOpen: " + e.Message);
            }
        }

        // ------------------------------------------------------------------ config helpers
        public static RunMode GetMode()
        {
            if (_instance == null) return RunMode.Off;
            string s = _instance._cfgMode != null ? _instance._cfgMode.Value : "Off";
            RunMode m;
            if (!string.IsNullOrEmpty(s) && Enum.TryParse(s, true, out m) && Enum.IsDefined(typeof(RunMode), m)) return m;
            return RunMode.Off;
        }

        public static bool GetLastStanding()
        {
            return _instance != null && _instance._cfgLastStanding != null && _instance._cfgLastStanding.Value;
        }

        public static void SetLastStanding(bool enabled)
        {
            if (_instance == null) return;
            if (!CanHostControlLobby()) { ShowHostOnlyToast(); return; }
            try
            {
                _instance._cfgLastStanding.Value = enabled;
                _instance.Config.Save();
            }
            catch (Exception e) { Log?.LogWarning("[UltraGen] save LastStanding: " + e.Message); }
        }

        public static bool IsHostOrOffline()
        {
            try { return !PhotonNetwork.InRoom || PhotonNetwork.OfflineMode || PhotonNetwork.IsMasterClient; }
            catch { return true; }
        }

        public static void RequestHostWarp(Vector3 pos, bool poof)
        {
            try
            {
                if (!PhotonNetwork.InRoom || PhotonNetwork.OfflineMode) return;
                var buf = new byte[13];
                Buffer.BlockCopy(BitConverter.GetBytes(pos.x), 0, buf, 0, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(pos.y), 0, buf, 4, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(pos.z), 0, buf, 8, 4);
                buf[12] = poof ? (byte)1 : (byte)0;
                PhotonNetwork.RaiseEvent(EventWarpRequest, buf, new RaiseEventOptions { Receivers = ReceiverGroup.MasterClient }, SendOptions.SendReliable);
            }
            catch (Exception e) { Log?.LogWarning("[UltraGen] RequestHostWarp: " + e.Message); }
        }

        public static void BroadcastLastStandingStart(int seed)
        {
            try
            {
                if (!PhotonNetwork.InRoom || PhotonNetwork.OfflineMode || !PhotonNetwork.IsMasterClient) return;
                var buf = new byte[5];
                buf[0] = 1;
                Buffer.BlockCopy(BitConverter.GetBytes(seed), 0, buf, 1, 4);
                PhotonNetwork.RaiseEvent(EventLastStanding, buf, new RaiseEventOptions { Receivers = ReceiverGroup.Others }, SendOptions.SendReliable);
            }
            catch (Exception e) { Log?.LogWarning("[UltraGen] BroadcastLastStandingStart: " + e.Message); }
        }

        public static void BroadcastLastStandingWin(string winnerName)
        {
            try
            {
                if (!PhotonNetwork.InRoom || PhotonNetwork.OfflineMode || !PhotonNetwork.IsMasterClient) return;
                byte[] nameBytes = System.Text.Encoding.UTF8.GetBytes(winnerName ?? "");
                var buf = new byte[1 + nameBytes.Length];
                buf[0] = 2;
                Buffer.BlockCopy(nameBytes, 0, buf, 1, nameBytes.Length);
                PhotonNetwork.RaiseEvent(EventLastStanding, buf, new RaiseEventOptions { Receivers = ReceiverGroup.Others }, SendOptions.SendReliable);
            }
            catch (Exception e) { Log?.LogWarning("[UltraGen] BroadcastLastStandingWin: " + e.Message); }
        }

        public static int GetSingleStage()
        {
            if (_instance == null) return 0;
            int v = _instance._cfgSingleStage != null ? _instance._cfgSingleStage.Value : 0;
            return Mathf.Clamp(v, 0, Math.Max(0, StageInfo.Count - 1));
        }

        private static void SetModeConfig(RunMode mode)
        {
            if (_instance == null) return;
            if (!CanHostControlLobby()) { ShowHostOnlyToast(); return; }
            try
            {
                _instance._cfgMode.Value = mode.ToString();
                _instance.Config.Save();
            }
            catch (Exception e) { Log?.LogWarning("[UltraGen] save mode: " + e.Message); }
        }

        private static void SetSingleStageConfig(int idx)
        {
            if (_instance == null) return;
            if (!CanHostControlLobby()) { ShowHostOnlyToast(); return; }
            try
            {
                _instance._cfgSingleStage.Value = Mathf.Clamp(idx, 0, Math.Max(0, StageInfo.Count - 1));
                _instance.Config.Save();
            }
            catch (Exception e) { Log?.LogWarning("[UltraGen] save single: " + e.Message); }
        }

        // ------------------------------------------------------------------ custom RunSettings entry
        public static void EnsureCustomSetting()
        {
            if (!RunSettings.initialized) return;
            try
            {
                if (_fiDefaults == null)
                {
                    _fiDefaults = typeof(RunSettings).GetField("defaultRunSettings", StaticAny);
                    _fiDict = typeof(RunSettings).GetField("runSettingsDict", StaticAny);
                    _fiAlpha = typeof(RunSettings).GetField("alphabetizedIndices", StaticAny);
                    _miGetStringValue = typeof(RunSettings).GetMethod("GetValue", StaticAny, null, new[] { typeof(string), typeof(bool) }, null);
                    _miSetStringValue = typeof(RunSettings).GetMethod("SetValue", StaticAny, null, new[] { typeof(string), typeof(int) }, null);
                }
                if (_fiDefaults == null || _fiDict == null || _fiAlpha == null) return;
                var defaults = _fiDefaults.GetValue(null) as Dictionary<string, RunSettings.RunSetting>;
                var dict = _fiDict.GetValue(null) as Dictionary<string, RunSettings.RunSetting>;
                if (defaults == null || dict == null) return;

                if (!defaults.ContainsKey(CustomAllInOneId))
                {
                    int saved = 0;
                    try { saved = PlayerPrefs.GetInt("RunSetting_" + CustomAllInOneId, 0); } catch { }
                    var rs = new RunSettings.RunSetting(CustomAllInOneId, 0, 1);
                    if (saved != 0) rs.currentValue = 1;
                    defaults[CustomAllInOneId] = rs;
                }
                if (!dict.ContainsKey(CustomAllInOneId))
                {
                    int cur = 0;
                    try { cur = defaults[CustomAllInOneId].currentValue; } catch { }
                    var rs = new RunSettings.RunSetting(CustomAllInOneId, 0, 1);
                    rs.currentValue = Mathf.Clamp(cur, 0, 1);
                    dict[CustomAllInOneId] = rs;
                }
                string[] alpha = _fiAlpha.GetValue(null) as string[];
                if (alpha == null || alpha.Length != defaults.Count || !alpha.Contains(CustomAllInOneId))
                {
                    alpha = defaults.Keys.OrderBy(k => k).ToArray();
                    _fiAlpha.SetValue(null, alpha);
                }
                _customFirstEnsureDone = true;
            }
            catch (Exception e)
            {
                if (!_customFirstEnsureDone) Log?.LogWarning("[UltraGen] EnsureCustomSetting: " + e.Message);
            }
        }

        public static bool GetCustomAllInOne()
        {
            try
            {
                EnsureCustomSetting();
                if (_miGetStringValue == null) return false;
                object v = _miGetStringValue.Invoke(null, new object[] { CustomAllInOneId, true });
                return v is int && (int)v != 0;
            }
            catch { return false; }
        }

        public static void SetCustomAllInOne(bool on)
        {
            try
            {
                EnsureCustomSetting();
                int val = on ? 1 : 0;
                _miSetStringValue?.Invoke(null, new object[] { CustomAllInOneId, val });
                if (_fiDefaults != null)
                {
                    var defaults = _fiDefaults.GetValue(null) as Dictionary<string, RunSettings.RunSetting>;
                    RunSettings.RunSetting rs;
                    if (defaults != null && defaults.TryGetValue(CustomAllInOneId, out rs) && rs != null) rs.currentValue = val;
                }
                try { RunSettings.SaveToDisk(); } catch { }
            }
            catch (Exception e) { Log?.LogWarning("[UltraGen] SetCustomAllInOne: " + e.Message); }
        }

        // ------------------------------------------------------------------ plan resolution / sync
        private static int NewSeed()
        {
            unchecked
            {
                int seed = (int)(DateTime.UtcNow.Ticks & 0x7fffffff);
                seed ^= Environment.TickCount * 7919;
                return seed & 0x7fffffff;
            }
        }

        private static int PlayerCountNow()
        {
            try
            {
                if (PhotonNetwork.InRoom && PhotonNetwork.PlayerList != null && PhotonNetwork.PlayerList.Length > 0)
                    return PhotonNetwork.PlayerList.Length;
            }
            catch { }
            return 1;
        }

        public static RunPlan ResolvePlanForRun(bool customRun, bool customAllInOne, int players, int seed)
        {
            RunMode mode = GetMode();
            if (customRun)
            {
                if (customAllInOne) return PlanGenerator.Generate(RunMode.AllInOne, seed, 0, players);
                if (mode == RunMode.Single) return PlanGenerator.Generate(RunMode.Single, seed, GetSingleStage(), players);
                return null;
            }
            if (mode == RunMode.Off) return null;
            return PlanGenerator.Generate(mode, seed, GetSingleStage(), players);
        }

        public static bool CanHostControlLobby()
        {
            try
            {
                if (PhotonNetwork.OfflineMode) return true;
                if (PhotonNetwork.InRoom && !PhotonNetwork.IsMasterClient) return false;
            }
            catch { }
            try
            {
                if (NetCode.Session != null && NetCode.Session.IsConnectedAndReady && !NetCode.Session.IsHost)
                    return false;
            }
            catch { }
            return true;
        }

        public static void ShowHostOnlyToast()
        {
            try
            {
                var ctl = UltraRunController.Instance;
                if (ctl != null) ctl.Toast(Loc.T("ui.host_only"), new Color(1f, 0.72f, 0.42f));
                Log?.LogInfo("[UltraGen] " + Loc.T("ui.host_only"));
            }
            catch { }
        }

        public static void TryInstantStart()
        {
            if (!CanHostControlLobby())
            {
                ShowHostOnlyToast();
                return;
            }
            if (_instance != null && _instance._showConfig)
            {
                _instance.ToggleConfig();
            }
            try
            {
                var sceneName = SceneManager.GetActiveScene().name;
                var kiosk = UnityEngine.Object.FindFirstObjectByType<AirportCheckInKiosk>(FindObjectsInactive.Include);
                if (kiosk != null)
                {
                    int ascent = 0;
                    try
                    {
                        var gui = GUIManager.instance;
                        if (gui != null && gui.boardingPass != null)
                        {
                            var fi = typeof(BoardingPass).GetField("_ascentIndex", BindingFlags.NonPublic | BindingFlags.Instance);
                            if (fi != null) ascent = Mathf.Max(0, (int)fi.GetValue(gui.boardingPass));
                        }
                    }
                    catch { }
                    Log?.LogInfo($"[UltraGen] Instant Start via AirportCheckInKiosk (scene={sceneName}, ascent={ascent}, mode={GetMode()}, single={GetSingleStage()})");
                    kiosk.StartGame(ascent);
                    return;
                }
                BoardingPass bp = GUIManager.instance != null ? GUIManager.instance.boardingPass : null;
                if (bp == null) bp = UnityEngine.Object.FindFirstObjectByType<BoardingPass>(FindObjectsInactive.Include);
                if (bp != null)
                {
                    Log?.LogInfo($"[UltraGen] Instant Start via BoardingPass (scene={sceneName}, mode={GetMode()}, single={GetSingleStage()})");
                    bp.StartGame();
                    return;
                }
                var ctl = UltraRunController.Instance;
                string msg = Loc.T("ui.instant_start.no_lobby") + $" ({sceneName})";
                if (ctl != null) ctl.Toast(msg, new Color(1f, 0.72f, 0.42f));
                Log?.LogWarning("[UltraGen] " + msg);
            }
            catch (Exception e)
            {
                Log?.LogError("[UltraGen] Instant Start failed: " + e);
            }
        }

        private static bool IsHostNow()
        {
            try
            {
                if (PhotonNetwork.OfflineMode) return true;
                if (!PhotonNetwork.InRoom) return true;
                return PhotonNetwork.IsMasterClient;
            }
            catch { return true; }
        }

        public static void OnHostLoadIslandMaster(byte[] serializedRunSettings)
        {
            bool isHost = false;
            try { isHost = NetCode.Session.IsHost; } catch { isHost = IsHostNow(); }
            if (!isHost) return;

            EnsureCustomSetting();
            if (serializedRunSettings != null && serializedRunSettings.Length > 0 && RunSettings.initialized)
            {
                try { GameUtils.ApplySerializedRunSettings(serializedRunSettings); }
                catch (Exception e) { Log?.LogWarning("[UltraGen] apply serialized settings on host: " + e.Message); }
            }
            // never let a stale MiniRun flag survive into an UltraGen run
            try { if (RunSettings.initialized) RunSettings.SetValue(RunSettings.SETTINGTYPE.MiniRun, 0); } catch { }

            bool customRun = false;
            try { customRun = RunSettings.IsCustomRun; } catch { }
            bool customAll = GetCustomAllInOne();
            int players = PlayerCountNow();
            int seed = NewSeed();
            RunPlan plan = ResolvePlanForRun(customRun, customAll, players, seed);

            _pendingPlan = plan;
            _pendingPlanKnown = true;
            _pendingStartStage = -1;
            BroadcastPlan(plan);
            Log?.LogInfo($"[UltraGen] host resolved plan: customRun={customRun} customAll={customAll} f4={GetMode()} single={GetSingleStage()} players={players} => {(plan == null ? "VANILLA" : plan.Mode + " x" + plan.Count + " seed=" + plan.Seed)}");
        }

        private static byte[] PlanPayload(RunPlan plan)
        {
            if (plan == null) return new byte[] { 0 };
            return plan.Serialize();
        }

        private static void BroadcastPlan(RunPlan plan)
        {
            try
            {
                if (!PhotonNetwork.InRoom) return;
                PhotonNetwork.RaiseEvent(EventPlan, PlanPayload(plan), new RaiseEventOptions { Receivers = ReceiverGroup.Others }, SendOptions.SendReliable);
            }
            catch (Exception e) { Log?.LogWarning("[UltraGen] BroadcastPlan: " + e.Message); }
        }

        public static void BroadcastLobbyRadio(bool playing, int track)
        {
            try
            {
                if (!PhotonNetwork.InRoom || PhotonNetwork.OfflineMode || !PhotonNetwork.IsMasterClient) return;
                byte[] payload = new byte[10];
                payload[0] = 255; // lobby sentinel stage index
                payload[1] = 10;  // radio state event
                Array.Copy(BitConverter.GetBytes(playing ? 1 : 0), 0, payload, 2, 4);
                Array.Copy(BitConverter.GetBytes(track), 0, payload, 6, 4);
                PhotonNetwork.RaiseEvent(EventStageEvent, payload, new RaiseEventOptions { Receivers = ReceiverGroup.Others }, SendOptions.SendReliable);
            }
            catch (Exception e) { Log?.LogWarning("[UltraGen] BroadcastLobbyRadio: " + e.Message); }
        }

        public static void BroadcastSyncStage(RunPlan plan, int stageIdx)
        {
            try
            {
                if (!PhotonNetwork.InRoom || PhotonNetwork.OfflineMode || !PhotonNetwork.IsMasterClient) return;
                var opts = new RaiseEventOptions { Receivers = ReceiverGroup.Others };
                if (plan != null)
                    PhotonNetwork.RaiseEvent(EventPlan, PlanPayload(plan), opts, SendOptions.SendReliable);
                PhotonNetwork.RaiseEvent(EventSyncStage, new byte[] { (byte)Mathf.Clamp(stageIdx, 0, 255) }, opts, SendOptions.SendReliable);
            }
            catch (Exception e) { Log?.LogWarning("[UltraGen] BroadcastSyncStage: " + e.Message); }
        }

        public static void BroadcastSyncStageOnly(int stageIdx)
        {
            try
            {
                if (!PhotonNetwork.InRoom || PhotonNetwork.OfflineMode || !PhotonNetwork.IsMasterClient) return;
                PhotonNetwork.RaiseEvent(EventSyncStage, new byte[] { (byte)Mathf.Clamp(stageIdx, 0, 255) }, new RaiseEventOptions { Receivers = ReceiverGroup.Others }, SendOptions.SendReliable);
            }
            catch (Exception e) { Log?.LogWarning("[UltraGen] BroadcastSyncStageOnly: " + e.Message); }
        }

        private static void SendPlanToPlayer(RunPlan plan, int stageIdx, int actorNr)
        {
            try
            {
                if (!PhotonNetwork.InRoom) return;
                var opts = new RaiseEventOptions { TargetActors = new[] { actorNr } };
                PhotonNetwork.RaiseEvent(EventPlan, PlanPayload(plan), opts, SendOptions.SendReliable);
                PhotonNetwork.RaiseEvent(EventSyncStage, new byte[] { (byte)Mathf.Clamp(stageIdx, 0, 255) }, opts, SendOptions.SendReliable);
            }
            catch (Exception e) { Log?.LogWarning("[UltraGen] SendPlanToPlayer: " + e.Message); }
        }

        private static byte[] ExtractBytes(object data)
        {
            if (data == null) return null;
            if (data is byte[] b) return b;
            if (data is object[] arr && arr.Length > 0 && arr[0] is byte[] inner) return inner;
            try
            {
                if (data is Array a && a.Length > 0)
                {
                    var res = new byte[a.Length];
                    for (int i = 0; i < a.Length; i++) res[i] = Convert.ToByte(a.GetValue(i));
                    return res;
                }
            }
            catch { }
            return null;
        }

        public void OnEvent(EventData photonEvent)
        {
            try
            {
                byte code = photonEvent.Code;
                int senderActor = photonEvent.Sender;
                int masterActor = -1;
                bool inRealRoom = false;
                try
                {
                    inRealRoom = PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode;
                    if (PhotonNetwork.MasterClient != null) masterActor = PhotonNetwork.MasterClient.ActorNumber;
                }
                catch { }
                bool fromMaster = !inRealRoom || (senderActor > 0 && senderActor == masterActor);

                if (code == EventPortableRadio)
                {
                    byte[] prData = ExtractBytes(photonEvent.CustomData);
                    if (prData != null && prData.Length > 0)
                        UltraPortableRadio.Ensure().HandleNetworkEvent(prData, senderActor);
                    return;
                }

                if (code == EventPlan)
                {
                    if (!fromMaster)
                    {
                        Log?.LogWarning($"[UltraGen] Dropped forged EventPlan from non-host actor {senderActor} (host={masterActor})");
                        return;
                    }
                    byte[] data = ExtractBytes(photonEvent.CustomData);
                    if (data == null || data.Length == 0 || data[0] == 0)
                    {
                        _pendingPlan = null;
                        _pendingPlanKnown = true;
                        Log?.LogInfo("[UltraGen] client received plan: VANILLA");
                    }
                    else
                    {
                        var p = RunPlan.Deserialize(data);
                        if (p != null)
                        {
                            _pendingPlan = p;
                            _pendingPlanKnown = true;
                            Log?.LogInfo($"[UltraGen] client received plan: {p.Mode} x{p.Count} seed={p.Seed}");
                            var ctl = UltraRunController.Instance;
                            if (ctl != null && ctl.Active)
                            {
                                int targetIdx = (_pendingStartStage >= 0 && _pendingStartStage < p.Count) ? _pendingStartStage : 0;
                                ctl.SyncToHostStage(p, targetIdx);
                            }
                        }
                    }
                }
                else if (code == EventSyncStage)
                {
                    if (!fromMaster)
                    {
                        Log?.LogWarning($"[UltraGen] Dropped forged EventSyncStage from non-host actor {senderActor} (host={masterActor})");
                        return;
                    }
                    byte[] data = ExtractBytes(photonEvent.CustomData);
                    if (data != null && data.Length >= 1)
                    {
                        int idx = data[0];
                        _pendingStartStage = idx;
                        var ctl = UltraRunController.Instance;
                        if (ctl != null && ctl.Active)
                        {
                            ctl.SyncToHostStage(_pendingPlan ?? ctl.Plan, idx);
                        }
                    }
                }
                else if (code == EventWarpRequest)
                {
                    if (!IsHostOrOffline()) return;
                    byte[] data = ExtractBytes(photonEvent.CustomData);
                    if (data != null && data.Length >= 13 && senderActor > 0)
                    {
                        float wx = BitConverter.ToSingle(data, 0);
                        float wy = BitConverter.ToSingle(data, 4);
                        float wz = BitConverter.ToSingle(data, 8);
                        bool poof = data[12] != 0;
                        Character target = null;
                        if (Character.AllCharacters != null)
                        {
                            for (int i = 0; i < Character.AllCharacters.Count; i++)
                            {
                                var ch = Character.AllCharacters[i];
                                if (ch != null && ch.photonView != null && ch.photonView.Owner != null && ch.photonView.Owner.ActorNumber == senderActor)
                                {
                                    target = ch;
                                    break;
                                }
                            }
                        }
                        if (target != null)
                        {
                            var ctl = UltraRunController.Instance;
                            if (ctl != null) ctl.NetworkWarpCharacter(target, new Vector3(wx, wy, wz), poof);
                            else target.photonView.RPC("WarpPlayerRPC", RpcTarget.All, new Vector3(wx, wy, wz), poof);
                        }
                    }
                }
                else if (code == EventLastStanding)
                {
                    if (!fromMaster)
                    {
                        Log?.LogWarning($"[UltraGen] Dropped forged EventLastStanding from non-host actor {senderActor} (host={masterActor})");
                        return;
                    }
                    byte[] data = ExtractBytes(photonEvent.CustomData);
                    if (data != null && data.Length >= 1)
                    {
                        byte phase = data[0];
                        if (phase == 1 && data.Length >= 5)
                        {
                            int seed = BitConverter.ToInt32(data, 1);
                            var ctl = UltraRunController.Instance;
                            if (ctl != null) ctl.StartLastStanding(seed, false);
                        }
                        else if (phase == 2)
                        {
                            string wname = data.Length > 1 ? System.Text.Encoding.UTF8.GetString(data, 1, data.Length - 1) : "";
                            if (LastStandingPvpRuntime.Current != null)
                                LastStandingPvpRuntime.Current.OnWinnerBroadcast(wname);
                        }
                    }
                }
                else if (code == EventStageEvent)
                {
                    byte[] data = ExtractBytes(photonEvent.CustomData);
                    if (data != null && data.Length >= 10)
                    {
                        int stageIdx = data[0];
                        byte type = data[1];
                        int a = BitConverter.ToInt32(data, 2);
                        int b = BitConverter.ToInt32(data, 6);
                        // Host-only broadcasts: 1 (stage outcome), 2 (RLGL), 3 (mine blast), 5 (crate open),
                        // 7 (crate push), 10 (radio), 11 (coop platform), 12 (backrooms), 13 (anticheat),
                        // 14 (cluster blast), 17 with b!=0 (ore mined broadcast), 19 (gingerbread state).
                        bool hostOnly = type == 1 || type == 2 || type == 3 || type == 5 || type == 7 || type == 10
                            || type == 11 || type == 12 || type == 13 || type == 14 || type == 19 || type == 21 || type == 22
                            || (type == 17 && b != 0);
                        if (hostOnly && !fromMaster)
                        {
                            Log?.LogWarning($"[UltraGen] Dropped forged host-only event type={type} from actor {senderActor}");
                            return;
                        }
                        // Client requests are only processed by the host and must carry a valid sender.
                        bool clientReq = type == 4 || type == 6 || type == 8 || type == 9 || type == 15 || type == 16
                            || (type == 17 && b == 0) || type == 20 || type == 23;
                        if (clientReq)
                        {
                            if (inRealRoom && !PhotonNetwork.IsMasterClient) return;
                            if (inRealRoom && senderActor <= 0) return;
                            // Anti-spoofing: players can only claim bandage (9), grace window (15), or Gingerbread entrance (20/1,2) for themselves.
                            if ((type == 9 || type == 15) && inRealRoom && senderActor != a)
                            {
                                Log?.LogWarning($"[UltraGen] Dropped spoofed event type={type} from actor {senderActor} claiming actor {a}");
                                return;
                            }
                            if (type == 20 && (a == 1 || a == 2) && inRealRoom && senderActor != b)
                            {
                                Log?.LogWarning($"[UltraGen] Dropped spoofed Gingerbread entrance event from actor {senderActor} claiming actor {b}");
                                return;
                            }
                        }
                        // Lobby radio state uses stageIdx sentinel 255 so it syncs even when UltraRunController is inactive.
                        if (type == 10 && stageIdx == 255)
                        {
                            try { UltraRadio.Active?.ApplyRemoteState(a != 0, b); } catch { }
                            return;
                        }
                        var ctl = UltraRunController.Instance;
                        if (ctl != null && ctl.Active && ctl.StageIndex == stageIdx)
                        {
                            ctl.ApplyNetStageEvent(type, a, b);
                        }
                    }
                }
            }
            catch (Exception e) { Log?.LogWarning("[UltraGen] OnEvent: " + e.Message); }
        }

        private void PublishLocalTracks()
        {
            try
            {
                string key = UltraRadio.EmbeddedTrackListKey;
                var ht = new ExitGames.Client.Photon.Hashtable { { PropTracks, key } };
                PhotonNetwork.LocalPlayer?.SetCustomProperties(ht);
                _publishedTracksRoom = (PhotonNetwork.InRoom && PhotonNetwork.CurrentRoom != null) ? PhotonNetwork.CurrentRoom.Name : null;
            }
            catch (Exception e) { Log?.LogWarning("[UltraGen] PublishLocalTracks: " + e.Message); }
        }

        private void UpdateTrackVerification()
        {
            try
            {
                if (!PhotonNetwork.InRoom || PhotonNetwork.OfflineMode || PhotonNetwork.CurrentRoom == null)
                {
                    _publishedTracksRoom = null;
                    _playerJoinTimes.Clear();
                    return;
                }
                string roomName = PhotonNetwork.CurrentRoom.Name;
                if (!string.Equals(_publishedTracksRoom, roomName, StringComparison.Ordinal))
                    PublishLocalTracks();

                if (!PhotonNetwork.IsMasterClient) return;
                if (Time.unscaledTime < _nextTrackCheckTime) return;
                _nextTrackCheckTime = Time.unscaledTime + 1.5f;

                var players = PhotonNetwork.PlayerList;
                if (players == null) return;
                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p == null || p.IsLocal) continue;
                    if (!_playerJoinTimes.ContainsKey(p.ActorNumber))
                        _playerJoinTimes[p.ActorNumber] = Time.unscaledTime;
                    ValidatePlayerTracks(p, false);
                }
            }
            catch (Exception e) { Log?.LogWarning("[UltraGen] UpdateTrackVerification: " + e.Message); }
        }

        private void ValidatePlayerTracks(Photon.Realtime.Player player, bool immediateFromPropUpdate)
        {
            try
            {
                if (player == null || player.IsLocal) return;
                if (!PhotonNetwork.InRoom || PhotonNetwork.OfflineMode || !PhotonNetwork.IsMasterClient) return;

                var hostSet = UltraRadio.EmbeddedTrackSet;
                if (hostSet == null || hostSet.Count == 0) return;

                object raw = null;
                bool hasProp = player.CustomProperties != null && player.CustomProperties.TryGetValue(PropTracks, out raw);
                string clientKey = hasProp ? (raw as string ?? "") : "";

                if (!hasProp || string.IsNullOrEmpty(clientKey))
                {
                    if (immediateFromPropUpdate)
                    {
                        KickPlayerMissingTracks(player, "no track list reported");
                        return;
                    }
                    float joinedAt;
                    if (!_playerJoinTimes.TryGetValue(player.ActorNumber, out joinedAt))
                    {
                        _playerJoinTimes[player.ActorNumber] = Time.unscaledTime;
                        return;
                    }
                    if (Time.unscaledTime - joinedAt >= TrackCheckGraceSeconds)
                    {
                        KickPlayerMissingTracks(player, "no track list reported (missing UltraGen or song addon DLL)");
                    }
                    return;
                }

                var clientSet = new HashSet<string>(
                    clientKey.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries),
                    StringComparer.OrdinalIgnoreCase);

                var missing = new List<string>();
                foreach (string t in hostSet)
                {
                    if (!clientSet.Contains(t)) missing.Add(t);
                }

                if (missing.Count > 0)
                {
                    missing.Sort(StringComparer.OrdinalIgnoreCase);
                    KickPlayerMissingTracks(player, string.Join(", ", missing));
                }
            }
            catch (Exception e) { Log?.LogWarning("[UltraGen] ValidatePlayerTracks: " + e.Message); }
        }

        private void KickPlayerMissingTracks(Photon.Realtime.Player player, string reason)
        {
            if (player == null || player.IsLocal) return;
            _playerJoinTimes.Remove(player.ActorNumber);
            string nick = string.IsNullOrEmpty(player.NickName) ? ("Actor#" + player.ActorNumber) : player.NickName;
            Log?.LogWarning($"[UltraGen] Kicking player {nick} ({player.ActorNumber}) — missing tracks: {reason}");
            try
            {
                var ctl = UltraRunController.Instance;
                if (ctl != null && ctl.Active)
                    ctl.Toast($"Kick {nick}: missing tracks ({reason})", new Color(1f, 0.45f, 0.35f));
            }
            catch { }
            try { PhotonNetwork.CloseConnection(player); }
            catch (Exception e) { Log?.LogWarning("[UltraGen] CloseConnection failed: " + e.Message); }
        }

        public void OnPlayerEnteredRoom(Photon.Realtime.Player newPlayer)
        {
            try
            {
                if (newPlayer == null || newPlayer.IsLocal) return;
                if (!PhotonNetwork.IsMasterClient || PhotonNetwork.OfflineMode) return;
                _playerJoinTimes[newPlayer.ActorNumber] = Time.unscaledTime;
                PublishLocalTracks();
                var ctl = UltraRunController.Instance;
                if (ctl == null || !ctl.Active) return;
                Log?.LogInfo($"[UltraGen] host sending plan/stage {ctl.StageIndex} to late joiner {newPlayer.ActorNumber}");
                SendPlanToPlayer(ctl.Plan, ctl.StageIndex, newPlayer.ActorNumber);
            }
            catch (Exception e) { Log?.LogWarning("[UltraGen] OnPlayerEnteredRoom: " + e.Message); }
        }

        public void OnPlayerLeftRoom(Photon.Realtime.Player otherPlayer)
        {
            try
            {
                if (otherPlayer != null) _playerJoinTimes.Remove(otherPlayer.ActorNumber);
                Log?.LogInfo($"[UltraGen] player left room: {(otherPlayer != null ? otherPlayer.ActorNumber : -1)}");
                var ctl = UltraRunController.Instance;
                if (ctl != null && ctl.Active && PhotonNetwork.IsMasterClient && !PhotonNetwork.OfflineMode)
                    BroadcastSyncStageOnly(ctl.StageIndex);
            }
            catch { }
        }
        public void OnRoomPropertiesUpdate(ExitGames.Client.Photon.Hashtable propertiesThatChanged) { }
        public void OnPlayerPropertiesUpdate(Photon.Realtime.Player targetPlayer, ExitGames.Client.Photon.Hashtable changedProps)
        {
            try
            {
                if (targetPlayer == null || targetPlayer.IsLocal) return;
                if (!PhotonNetwork.IsMasterClient || PhotonNetwork.OfflineMode) return;
                if (changedProps != null && changedProps.ContainsKey(PropTracks))
                    ValidatePlayerTracks(targetPlayer, true);
            }
            catch (Exception e) { Log?.LogWarning("[UltraGen] OnPlayerPropertiesUpdate: " + e.Message); }
        }
        public void OnMasterClientSwitched(Photon.Realtime.Player newMasterClient)
        {
            try
            {
                Log?.LogInfo($"[UltraGen] master client switched to: {(newMasterClient != null ? newMasterClient.ActorNumber : -1)}");
                var ctl = UltraRunController.Instance;
                if (ctl != null && ctl.Active && PhotonNetwork.IsMasterClient && !PhotonNetwork.OfflineMode)
                    BroadcastSyncStage(ctl.Plan, ctl.StageIndex);
            }
            catch { }
        }

        // ------------------------------------------------------------------ scene load
        private void TrySpawnLobbyRadio(Scene scene)
        {
            try
            {
                if (_lobbyRadioRoot != null) { UnityEngine.Object.Destroy(_lobbyRadioRoot); _lobbyRadioRoot = null; }
                var kiosk = UnityEngine.Object.FindFirstObjectByType<AirportCheckInKiosk>(FindObjectsInactive.Include);
                if (kiosk == null) return;
                var root = new GameObject("UltraGen_LobbyRadio");
                SceneManager.MoveGameObjectToScene(root, scene);
                _lobbyRadioRoot = root;
                int tracks = UltraRadio.EmbeddedTrackCount;
                var radio = UltraRadio.Create(root.transform, LobbyRadioPos, 90f, NewSeed() % Math.Max(1, tracks));
                if (radio != null) radio.gameObject.layer = Kit.MapLayer;
                Log?.LogInfo($"[UltraGen] Spawned lobby UltraRadio at {LobbyRadioPos} in scene '{scene.name}' (tracks={tracks})");
            }
            catch (Exception e)
            {
                Log?.LogWarning("[UltraGen] LobbyRadio spawn failed: " + e.Message);
            }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            try { UltraPortableRadio.Ensure(); } catch { }
            if (scene.name == null || !scene.name.StartsWith("Level_"))
            {
                TrySpawnLobbyRadio(scene);
                return;
            }
            try
            {
                bool hasMap = false;
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root != null && root.name == "Map") { hasMap = true; break; }
                }
                if (!hasMap && !MapHandler.Exists)
                {
                    Log?.LogInfo($"[UltraGen] scene {scene.name} has no Map root, skipping");
                    return;
                }

                RunPlan plan;
                if (_pendingPlanKnown)
                {
                    plan = _pendingPlan;
                    _pendingPlanKnown = false;
                    _pendingPlan = null;
                }
                else
                {
                    bool customRun = false;
                    try { customRun = RunSettings.IsCustomRun; } catch { }
                    bool customAll = GetCustomAllInOne();
                    plan = ResolvePlanForRun(customRun, customAll, PlayerCountNow(), NewSeed());
                    Log?.LogInfo($"[UltraGen] no pending plan; local fallback => {(plan == null ? "VANILLA" : plan.Mode + " x" + plan.Count)}");
                }

                int startStage = _pendingStartStage;
                _pendingStartStage = -1;

                if (plan == null || plan.Count == 0)
                {
                    Log?.LogInfo($"[UltraGen] scene {scene.name}: vanilla run");
                    return;
                }

                var go = new GameObject("UltraRunController");
                SceneManager.MoveGameObjectToScene(go, scene);
                int initialStage = (startStage >= 0 && startStage < plan.Count) ? startStage : 0;
                if (initialStage > 0)
                    Log?.LogInfo($"[UltraGen] initializing late join directly at stage {initialStage}");
                var ctl = go.AddComponent<UltraRunController>();
                ctl.Init(plan, initialStage);
            }
            catch (Exception e)
            {
                Log?.LogError("[UltraGen] OnSceneLoaded: " + e);
            }
        }

        // ------------------------------------------------------------------ UI helpers
        public static string ModeName(RunMode m)
        {
            switch (m)
            {
                case RunMode.Off: return Loc.T("ui.mode.name.off");
                case RunMode.AllInOne: return Loc.T("ui.mode.name.allinone");
                case RunMode.OnlyModded: return Loc.T("ui.mode.name.onlymodded");
                case RunMode.Mix: return Loc.T("ui.mode.name.mix");
                case RunMode.Single: return Loc.T("ui.mode.name.single");
                case RunMode.Combo: return Loc.T("ui.mode.name.combo");
            }
            return m.ToString();
        }
    }
}
