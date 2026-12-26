using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using UnityEngine;
using UnityEngine.Networking;

namespace UltraGen
{
    /// <summary>
    /// Toggleable radio playing every song embedded into the main UltraGen DLL (song-*.mp3)
    /// plus any embedded mp3 resources named "ultragen-*.mp3" found in compiled DLLs
    /// (loaded assemblies or *.dll files under BepInEx/plugins). Embedded files are extracted
    /// to a temp cache once and decoded by Unity.
    /// </summary>
    public class UltraRadio : MonoBehaviour, IInteractible
    {
        public sealed class EmbeddedTrackInfo
        {
            public Assembly SourceAssembly;
            public string Resource;
            public string FileName;
            public string DisplayName;
            public int Number;
            public int Order;
        }

        private static EmbeddedTrackInfo[] _embeddedTracks;
        private static string _embeddedTrackListKey;
        private static HashSet<string> _embeddedTrackSet;

        private static readonly string[] SkipDllPrefixes =
        {
            "Unity", "System", "mscorlib", "netstandard", "Mono.", "BepInEx",
            "0Harmony", "HarmonyX", "Photon", "Newtonsoft", "Sirenix", "Zorro",
            "Assembly-CSharp", "com.rlabrecque", "steam_api", "lib_"
        };

        private static bool ShouldSkipDllFile(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return true;
            for (int i = 0; i < SkipDllPrefixes.Length; i++)
            {
                if (fileName.StartsWith(SkipDllPrefixes[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static int ParseSongNumber(string fileName)
        {
            try
            {
                string n = Path.GetFileNameWithoutExtension(fileName);
                if (n.StartsWith("ultragen-", StringComparison.OrdinalIgnoreCase)) n = n.Substring(9);
                if (n.StartsWith("song-", StringComparison.OrdinalIgnoreCase)) n = n.Substring(5);
                int dash = n.IndexOf('-');
                string numPart = dash >= 0 ? n.Substring(0, dash) : n;
                int v;
                return int.TryParse(numPart, out v) ? v : int.MaxValue;
            }
            catch { return int.MaxValue; }
        }

        private static string ParseSongTitle(string fileName)
        {
            try
            {
                string n = Path.GetFileNameWithoutExtension(fileName);
                if (n.StartsWith("ultragen-", StringComparison.OrdinalIgnoreCase)) n = n.Substring(9);
                if (n.StartsWith("song-", StringComparison.OrdinalIgnoreCase)) n = n.Substring(5);
                int dash = n.IndexOf('-');
                if (dash >= 0 && dash + 1 < n.Length)
                    return n.Substring(dash + 1).Trim();
                return null;
            }
            catch { return null; }
        }

        private static string FormatDisplayName(string fileName, int num)
        {
            if (num != int.MaxValue)
            {
                string baseLabel = Loc.F("radio.track_num", num);
                string title = ParseSongTitle(fileName);
                return !string.IsNullOrEmpty(title) ? (baseLabel + " — " + title) : baseLabel;
            }
            string n = Path.GetFileNameWithoutExtension(fileName);
            if (n.StartsWith("ultragen-", StringComparison.OrdinalIgnoreCase)) n = n.Substring(9);
            return string.IsNullOrEmpty(n) ? Path.GetFileNameWithoutExtension(fileName) : n;
        }

        private static void ScanAssemblyForTracks(Assembly asm, bool allowMainAssetsPrefix, Dictionary<string, EmbeddedTrackInfo> byName)
        {
            if (asm == null || asm.IsDynamic) return;
            string[] names;
            try { names = asm.GetManifestResourceNames(); }
            catch { return; }
            if (names == null || names.Length == 0) return;

            const string mainPrefix = "UltraGen.Assets.";
            for (int i = 0; i < names.Length; i++)
            {
                string res = names[i];
                if (string.IsNullOrEmpty(res)) continue;
                if (!res.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)) continue;

                string file = null;
                if (allowMainAssetsPrefix && res.StartsWith(mainPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    file = res.Substring(mainPrefix.Length);
                }
                else
                {
                    int idx = res.IndexOf("ultragen-", StringComparison.OrdinalIgnoreCase);
                    if (idx >= 0) file = res.Substring(idx);
                }

                if (string.IsNullOrEmpty(file)) continue;
                if (file.IndexOf('/') >= 0 || file.IndexOf('\\') >= 0) continue;

                string key = file.ToLowerInvariant();
                if (byName.ContainsKey(key)) continue;

                int num = ParseSongNumber(file);
                byName[key] = new EmbeddedTrackInfo
                {
                    SourceAssembly = asm,
                    Resource = res,
                    FileName = file,
                    Number = num,
                    DisplayName = FormatDisplayName(file, num)
                };
            }
        }

        private static EmbeddedTrackInfo[] DiscoverEmbeddedTracks()
        {
            var byName = new Dictionary<string, EmbeddedTrackInfo>(StringComparer.OrdinalIgnoreCase);
            var loadedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var selfAsm = typeof(UltraRadio).Assembly;

            // 1. Main UltraGen.dll (UltraGen.Assets.song-*.mp3 + any ultragen-*.mp3)
            try
            {
                ScanAssemblyForTracks(selfAsm, true, byName);
                try
                {
                    if (!string.IsNullOrEmpty(selfAsm.Location))
                        loadedPaths.Add(Path.GetFullPath(selfAsm.Location));
                }
                catch { }
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning("[UltraRadio] main DLL track discovery failed: " + e.Message);
            }

            // 2. All already-loaded assemblies in the AppDomain for ultragen-*.mp3 resources
            try
            {
                var asms = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < asms.Length; i++)
                {
                    var asm = asms[i];
                    if (asm == null || asm == selfAsm || asm.IsDynamic) continue;
                    string loc = null;
                    try { loc = asm.Location; } catch { }
                    if (!string.IsNullOrEmpty(loc))
                    {
                        try { loadedPaths.Add(Path.GetFullPath(loc)); } catch { }
                        if (ShouldSkipDllFile(Path.GetFileName(loc))) continue;
                    }
                    ScanAssemblyForTracks(asm, false, byName);
                }
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning("[UltraRadio] loaded assembly track scan failed: " + e.Message);
            }

            // 3. Any *.dll under BepInEx/plugins that wasn't already loaded (e.g. pure resource addon DLL)
            var pluginDirs = new List<string>();
            try
            {
                if (!string.IsNullOrEmpty(Paths.PluginPath))
                    pluginDirs.Add(Paths.PluginPath);
            }
            catch { }
            try { pluginDirs.Add(Path.GetFullPath(Path.Combine("BepInEx", "plugins"))); } catch { }

            var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int d = 0; d < pluginDirs.Count; d++)
            {
                string dir = pluginDirs[d];
                if (string.IsNullOrEmpty(dir)) continue;
                try
                {
                    dir = Path.GetFullPath(dir);
                    if (!seenDirs.Add(dir) || !Directory.Exists(dir)) continue;
                    string[] dlls = Directory.GetFiles(dir, "*.dll", SearchOption.AllDirectories);
                    Array.Sort(dlls, StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < dlls.Length; i++)
                    {
                        string dllPath;
                        try { dllPath = Path.GetFullPath(dlls[i]); } catch { dllPath = dlls[i]; }
                        if (loadedPaths.Contains(dllPath)) continue;
                        if (ShouldSkipDllFile(Path.GetFileName(dllPath))) continue;
                        loadedPaths.Add(dllPath);
                        try
                        {
                            var asm = Assembly.LoadFrom(dllPath);
                            ScanAssemblyForTracks(asm, false, byName);
                        }
                        catch { }
                    }
                }
                catch (Exception e)
                {
                    Plugin.Log?.LogWarning("[UltraRadio] plugin DLL scan failed in " + dir + ": " + e.Message);
                }
            }

            var list = new List<EmbeddedTrackInfo>(byName.Values);
            list.Sort((a, b) =>
            {
                if (a.Number != b.Number) return a.Number.CompareTo(b.Number);
                return string.Compare(a.FileName, b.FileName, StringComparison.OrdinalIgnoreCase);
            });
            for (int i = 0; i < list.Count; i++) list[i].Order = i;

            var namesForKey = new List<string>(list.Count);
            for (int i = 0; i < list.Count; i++)
                namesForKey.Add(list[i].FileName.ToLowerInvariant());
            namesForKey.Sort(StringComparer.OrdinalIgnoreCase);
            _embeddedTrackListKey = string.Join("|", namesForKey);
            _embeddedTrackSet = new HashSet<string>(namesForKey, StringComparer.OrdinalIgnoreCase);

            Plugin.Log?.LogInfo($"[UltraRadio] discovered {list.Count} DLL track(s): {_embeddedTrackListKey}");
            return list.ToArray();
        }

        private static EmbeddedTrackInfo[] EmbeddedTracks
        {
            get
            {
                if (_embeddedTracks == null) _embeddedTracks = DiscoverEmbeddedTracks();
                return _embeddedTracks;
            }
        }

        /// <summary>Number of mp3 tracks discovered across UltraGen.dll and addon DLLs (ultragen-*.mp3).</summary>
        public static int EmbeddedTrackCount => EmbeddedTracks.Length;

        private static int _ftbLastStageIndex = -999;
        private static int _ftbSong1PlaysLeft = 2;

        private static bool IsFindTheButtonActive()
        {
            try
            {
                var ctl = UltraRunController.Instance;
                if (ctl == null || !ctl.Active || ctl.Plan == null) return false;
                int idx = ctl.StageIndex;
                if (idx != _ftbLastStageIndex)
                {
                    _ftbLastStageIndex = idx;
                    _ftbSong1PlaysLeft = 2;
                }
                if (idx >= 0 && idx < ctl.Plan.Count)
                {
                    var e = ctl.Plan.Stages[idx];
                    return !e.Vanilla && e.Stage == ModStage.FindTheButton;
                }
            }
            catch { }
            return false;
        }

        private static int FindSong1Index()
        {
            var arr = EmbeddedTracks;
            for (int i = 0; i < arr.Length; i++)
            {
                if (arr[i] != null && arr[i].Number == 1)
                    return i;
            }
            return 0;
        }

        /// <summary>
        /// Picks a track index for any radio start/restart.
        /// On FindTheButton, the first 2 plays from any radio always pick song-1.mp3 (100%).
        /// </summary>
        public static int PickTrackIndexForStart(int clipCount, bool randomFallback = true)
        {
            if (clipCount <= 0) return 0;
            if (IsFindTheButtonActive() && _ftbSong1PlaysLeft > 0)
            {
                _ftbSong1PlaysLeft--;
                int idx = FindSong1Index();
                return Mathf.Clamp(idx, 0, clipCount - 1);
            }
            return randomFallback ? UnityEngine.Random.Range(0, clipCount) : 0;
        }

        /// <summary>Deterministic sorted list key of discovered track filenames for host/client verification.</summary>
        public static string EmbeddedTrackListKey
        {
            get
            {
                var _ = EmbeddedTracks;
                return _embeddedTrackListKey ?? "";
            }
        }

        /// <summary>Normalized lowercase set of all discovered track filenames.</summary>
        public static HashSet<string> EmbeddedTrackSet
        {
            get
            {
                var _ = EmbeddedTracks;
                return _embeddedTrackSet ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }
        }

        /// <summary>Forces re-discovery of embedded tracks from loaded/plugin DLLs.</summary>
        public static void RefreshEmbeddedTracks()
        {
            _embeddedTracks = DiscoverEmbeddedTracks();
        }

        public static string EmbeddedTrackFileName(int index)
        {
            var arr = EmbeddedTracks;
            return index >= 0 && index < arr.Length ? arr[index].FileName : null;
        }

        public static string EmbeddedTrackDisplayName(int index)
        {
            var arr = EmbeddedTracks;
            return index >= 0 && index < arr.Length ? arr[index].DisplayName : null;
        }

        /// <summary>Extracts one discovered DLL track into the temp cache and returns its file path.</summary>
        public static string EnsureEmbeddedTrack(int index)
        {
            var arr = EmbeddedTracks;
            if (index < 0 || index >= arr.Length) return null;
            return EnsureEmbeddedTrack(arr[index]);
        }

        private static string EnsureEmbeddedTrack(EmbeddedTrackInfo info)
        {
            if (info == null || info.SourceAssembly == null || string.IsNullOrEmpty(info.Resource)) return null;
            try
            {
                using (var s = info.SourceAssembly.GetManifestResourceStream(info.Resource))
                {
                    if (s == null)
                    {
                        Plugin.Log?.LogWarning("[UltraRadio] embedded track missing: " + info.Resource);
                        return null;
                    }
                    string dir = Path.Combine(Path.GetTempPath(), "UltraGen_RadioCache");
                    Directory.CreateDirectory(dir);
                    string path = Path.Combine(dir, info.FileName);
                    bool same = false;
                    try
                    {
                        var fi = new FileInfo(path);
                        same = fi.Exists && fi.Length == s.Length;
                    }
                    catch { }
                    if (!same)
                    {
                        using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
                            s.CopyTo(fs);
                    }
                    return Path.GetFullPath(path);
                }
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning("[UltraRadio] embedded track extract failed " + info.Resource + ": " + e.Message);
                return null;
            }
        }

        public bool playing = true;
        public int currentTrack;
        public Renderer glowRenderer;
        public Material glowOn;
        public Material glowOff;
        public Color glowColor = new Color(0.35f, 0.9f, 1f);
        public static UltraRadio Active;

        private AudioSource _src;
        private AudioClip _carrier;
        private Collider _col;
        private int _startTrack;
        private bool _hasGlow;
        private bool _hostVisInitialized;
        private bool _lastCanControl;
        private readonly List<GameObject> _hostOnlyObjects = new List<GameObject>();

        /// <summary>True only on the host (or in solo/offline play). Non-hosts cannot control or see prompts for the radio.</summary>
        public static bool CanControl()
        {
            var ctl = UltraRunController.Instance;
            if (ctl != null && ctl.Active) return ctl.IsHostAuthority;
            try
            {
                if (Photon.Pun.PhotonNetwork.OfflineMode || !Photon.Pun.PhotonNetwork.InRoom) return true;
                return Photon.Pun.PhotonNetwork.IsMasterClient;
            }
            catch { return true; }
        }

        public void RegisterHostOnlyObject(GameObject go)
        {
            if (go == null) return;
            if (!_hostOnlyObjects.Contains(go)) _hostOnlyObjects.Add(go);
            if (_hostVisInitialized)
            {
                try { go.SetActive(_lastCanControl); } catch { }
            }
        }

        private void CollectRadioSigns()
        {
            try
            {
                Transform p = transform.parent;
                if (p == null) return;
                for (int i = 0; i < p.childCount; i++)
                {
                    Transform ch = p.GetChild(i);
                    if (ch != null && ch.name != null && ch.name.StartsWith("RadioSign", StringComparison.Ordinal))
                    {
                        if (!_hostOnlyObjects.Contains(ch.gameObject)) _hostOnlyObjects.Add(ch.gameObject);
                    }
                }
            }
            catch { }
        }

        private void ApplyHostOnlyVisibility(bool force = false)
        {
            bool can = CanControl();
            if (!force && _hostVisInitialized && can == _lastCanControl) return;
            _hostVisInitialized = true;
            _lastCanControl = can;
            if (_col == null) _col = GetComponent<Collider>();
            if (_col != null) _col.enabled = can;
            for (int i = 0; i < _hostOnlyObjects.Count; i++)
            {
                var go = _hostOnlyObjects[i];
                if (go != null && go.activeSelf != can)
                {
                    try { go.SetActive(can); } catch { }
                }
            }
        }

        private readonly List<AudioClip> _clips = new List<AudioClip>();
        private readonly List<string> _names = new List<string>();
        private readonly List<UnityWebRequest> _requests = new List<UnityWebRequest>();
        private bool _mp3ScanStarted;
        private int _remoteTrack = -1;

        /// <summary>Total playable tracks loaded from UltraGen.dll and addon DLLs.</summary>
        public int TrackCount => _clips.Count;

        public int StartTrack => _startTrack;

        public string GetTrackName(int index)
        {
            if (index >= 0 && index < _names.Count) return _names[index];
            return _clips.Count == 0 ? Loc.T("radio.loading") : "?";
        }

        public void InitStatic(int startTrack, Renderer glow, Material onMat, Material offMat, Color color)
        {
            _startTrack = Mathf.Max(0, startTrack);
            currentTrack = _clips.Count > 0 ? Mathf.Clamp(_startTrack, 0, _clips.Count - 1) : 0;
            playing = true;
            glowRenderer = glow;
            glowOn = onMat;
            glowOff = offMat;
            glowColor = color;
            _hasGlow = glow != null;
            Active = this;
            ApplyGlow();
            EnsureAudio();
        }

        private void Start()
        {
            if (Active == null) Active = this;
            _col = GetComponent<Collider>();
            CollectRadioSigns();
            ApplyHostOnlyVisibility(true);
            EnsureAudio();
            StartMp3Scan();
            ApplyGlow();
        }

        private void EnsureAudio()
        {
            if (_src != null) return;
            try
            {
                _src = gameObject.AddComponent<AudioSource>();
                _src.playOnAwake = false;
                _src.loop = true;
                _src.spatialBlend = 1f; // strictly 3D positional audio from the radio object
                _src.rolloffMode = AudioRolloffMode.Logarithmic;
                _src.minDistance = 2.5f;
                _src.maxDistance = 32f;
                _src.dopplerLevel = 0f;
                _src.spread = 35f;
                _src.volume = 0.225f; // 4x quieter than the original 0.9
                _src.priority = 32;
                AssetLib.RouteToVanillaAudio(_src, true);
                _carrier = AudioClip.Create("ultraradio_carrier", 2400, 1, 24000, false);
                _carrier.SetData(new float[2400], 0);
                _src.clip = _carrier;
                StartMp3Scan();
                ApplyPlayback();
            }
            catch { _src = null; }
        }

        private void StartMp3Scan()
        {
            if (_mp3ScanStarted) return;
            if (!isActiveAndEnabled) return;
            _mp3ScanStarted = true;
            try { StartCoroutine(LoadMp3Tracks()); }
            catch (Exception e)
            {
                _mp3ScanStarted = false;
                Plugin.Log?.LogWarning("[UltraRadio] mp3 scan start failed: " + e.Message);
            }
        }

        private IEnumerator LoadMp3Tracks()
        {
            var files = new List<string>();
            var displayNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var embedded = EmbeddedTracks;
            for (int i = 0; i < embedded.Length; i++)
            {
                string path = EnsureEmbeddedTrack(embedded[i]);
                if (string.IsNullOrEmpty(path)) continue;
                string full;
                try { full = Path.GetFullPath(path); } catch { full = path; }
                if (!seen.Add(full)) continue;
                files.Add(full);
                displayNames[full] = embedded[i].DisplayName;
            }

            if (files.Count == 0)
            {
                Plugin.Log?.LogInfo("[UltraRadio] no embedded mp3 tracks found in DLLs");
                yield break;
            }

            for (int i = 0; i < files.Count; i++)
            {
                string file = files[i];
                string uri;
                try { uri = new Uri(file).AbsoluteUri; }
                catch { uri = "file://" + file; }

                UnityWebRequest req = null;
                try { req = UnityWebRequestMultimedia.GetAudioClip(uri, AudioType.MPEG); }
                catch (Exception e)
                {
                    Plugin.Log?.LogWarning("[UltraRadio] mp3 request failed " + file + ": " + e.Message);
                    continue;
                }
                if (req == null) continue;

                yield return req.SendWebRequest();

                try
                {
                    if (req.result != UnityWebRequest.Result.Success)
                    {
                        Plugin.Log?.LogWarning("[UltraRadio] mp3 load failed " + file + ": " + req.error);
                        try { req.Dispose(); } catch { }
                        continue;
                    }
                    AudioClip clip = DownloadHandlerAudioClip.GetContent(req);
                    if (clip == null)
                    {
                        Plugin.Log?.LogWarning("[UltraRadio] mp3 decode failed " + file);
                        try { req.Dispose(); } catch { }
                        continue;
                    }
                    string trackName;
                    if (!displayNames.TryGetValue(file, out trackName) || string.IsNullOrEmpty(trackName))
                        trackName = Path.GetFileNameWithoutExtension(file);
                    clip.name = trackName;
                    _clips.Add(clip);
                    _names.Add(trackName);
                    _requests.Add(req);
                    Plugin.Log?.LogInfo("[UltraRadio] loaded mp3 " + file + " (" + clip.length.ToString("0.0") + "s)");
                }
                catch (Exception e)
                {
                    Plugin.Log?.LogWarning("[UltraRadio] mp3 load error " + file + ": " + e.Message);
                    try { req.Dispose(); } catch { }
                }
            }

            if (_clips.Count == 0)
            {
                Plugin.Log?.LogWarning("[UltraRadio] no playable mp3 tracks loaded");
                yield break;
            }

            int pendingRemote = _remoteTrack;
            _remoteTrack = -1;
            int want = pendingRemote >= 0 ? pendingRemote : (IsFindTheButtonActive() ? PickTrackIndexForStart(_clips.Count, true) : _startTrack);
            want = FallbackTrack(want);
            currentTrack = Mathf.Clamp(want, 0, _clips.Count - 1);
            ApplyGlow();
            if (playing)
            {
                try { ApplyPlayback(); } catch { }
            }
        }

        private void OnDestroy()
        {
            if (Active == this) Active = null;
            try { if (_src != null) _src.Stop(); } catch { }
            for (int i = 0; i < _requests.Count; i++)
            {
                try { if (_requests[i] != null) _requests[i].Dispose(); } catch { }
            }
            _requests.Clear();
            for (int i = 0; i < _clips.Count; i++)
            {
                try { if (_clips[i] != null) Destroy(_clips[i]); } catch { }
            }
            _clips.Clear();
            _names.Clear();
            if (_carrier != null)
            {
                try { Destroy(_carrier); } catch { }
                _carrier = null;
            }
        }

        private void BroadcastState()
        {
            int track = _clips.Count > 0 ? Mathf.Clamp(currentTrack, 0, TrackCount - 1) : Mathf.Max(0, _startTrack);
            var ctl = UltraRunController.Instance;
            if (ctl != null && ctl.Active) ctl.NetStageEvent(10, playing ? 1 : 0, track);
            else Plugin.BroadcastLobbyRadio(playing, track);
        }

        private int FallbackTrack(int track)
        {
            int count = _clips.Count;
            if (count <= 0) return 0;
            return ((track % count) + count) % count;
        }

        /// <summary>Applies a radio toggle/track change relayed from another player (no re-broadcast).</summary>
        public void ApplyRemoteState(bool on, int track)
        {
            playing = on;
            int t = track < 0 ? 0 : track;
            _remoteTrack = t;
            currentTrack = FallbackTrack(t);
            ApplyGlow();
            ApplyPlayback();
        }

        private void ApplyPlayback()
        {
            if (_src == null) return;
            if (_src.outputAudioMixerGroup == null) AssetLib.RouteToVanillaAudio(_src, true);
            try
            {
                if (!playing)
                {
                    _src.Stop();
                    return;
                }
                if (_clips.Count == 0)
                {
                    _src.Stop();
                    _src.clip = _carrier;
                    return;
                }
                int tr = Mathf.Clamp(currentTrack, 0, _clips.Count - 1);
                currentTrack = tr;
                _src.Stop();
                _src.clip = _clips[tr];
                _src.loop = true;
                try { _src.time = 0f; } catch { }
                _src.Play();
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning("[UltraRadio] playback failed: " + e.Message);
            }
        }

        public void ApplyGlow()
        {
            if (!_hasGlow || glowRenderer == null) return;
            glowRenderer.sharedMaterial = playing ? glowOn : glowOff;
        }

        public void Toggle()
        {
            if (!CanControl()) return;
            playing = !playing;
            if (playing && _clips.Count > 0 && IsFindTheButtonActive())
                currentTrack = PickTrackIndexForStart(_clips.Count, true);
            ApplyGlow();
            ApplyPlayback();
            var ctl = UltraRunController.Instance;
            if (ctl != null && ctl.Active)
            {
                ctl.Toast(playing ? Loc.F("radio.toast.on", GetTrackName(currentTrack)) : Loc.T("radio.toast.off"), new Color(0.55f, 0.9f, 1f));
            }
            BroadcastState();
        }

        public void NextTrack()
        {
            if (!CanControl()) return;
            if (_clips.Count == 0) return;
            _remoteTrack = -1;
            int next = (currentTrack + 1) % _clips.Count;
            currentTrack = next;
            ApplyGlow();
            ApplyPlayback();
            var ctl = UltraRunController.Instance;
            if (ctl != null && ctl.Active)
                ctl.Toast(Loc.F("radio.toast.track", next + 1, _clips.Count, GetTrackName(next)), new Color(0.55f, 0.9f, 1f));
            BroadcastState();
        }

        private void Update()
        {
            ApplyHostOnlyVisibility(false);
            if (_src == null) EnsureAudio();
            if (!_mp3ScanStarted) StartMp3Scan();
            if (CanControl())
            {
                try { if (Input.GetKeyDown(KeyCode.F7)) NextTrack(); } catch { }
            }
        }

        // ---- IInteractible ----
        public bool IsInteractible(Character interactor) => CanControl();
        public void Interact(Character interactor) { if (CanControl()) Toggle(); }
        public void HoverEnter() { }
        public void HoverExit() { }
        public Vector3 Center() => transform.position + Vector3.up * 0.55f;
        public Transform GetTransform() => transform;
        public string GetInteractionText() => CanControl() ? Loc.T(playing ? "radio.turn_off" : "radio.turn_on") : "";
        public string GetName() => CanControl() ? Loc.T("radio.name") : "";

        public static UltraRadio Create(Transform parent, Vector3 pos, float yaw, int startTrack = 0)
        {
            var root = new GameObject("UltraRadio");
            root.transform.SetParent(parent, false);
            root.transform.position = pos;
            root.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            var col = root.AddComponent<BoxCollider>();
            col.size = new Vector3(0.95f, 1.15f, 0.55f);
            col.center = new Vector3(0f, 0.58f, 0f);
            Quaternion q = Quaternion.Euler(0f, yaw, 0f);
            System.Func<float, float, float, Vector3> L = (x, y, z) => pos + q * new Vector3(x, y, z);
            var body = Kit.Solid("radio_body", "#252a33", 0.35f, 0.5f);
            var trim = Kit.Solid("radio_trim", "#c9a34a", 0.4f, 0.7f);
            var dark = Kit.Solid("radio_speaker", "#0d0f13", 0.2f, 0.3f);
            var glowMatOn = Kit.Emissive("radio_glow_on", new Color(0.35f, 0.9f, 1f), 2.4f);
            var glowMatOff = Kit.Solid("radio_glow_off", "#26343a", 0.2f);
            Kit.Box(root.transform, "RadioBody", L(0f, 0.55f, 0f), new Vector3(0.82f, 0.9f, 0.42f), body, q, false);
            Kit.Box(root.transform, "RadioTop", L(0f, 1.03f, 0f), new Vector3(0.88f, 0.1f, 0.48f), trim, q, false);
            Kit.Cylinder(root.transform, "RadioSpeaker", L(0f, 0.52f, 0.22f), 0.27f, 0.06f, dark, q * Quaternion.Euler(90f, 0f, 0f), false);
            Kit.Cylinder(root.transform, "RadioSpeakerCap", L(0f, 0.52f, 0.25f), 0.1f, 0.04f, trim, q * Quaternion.Euler(90f, 0f, 0f), false);
            for (int i = -1; i <= 1; i++)
                Kit.Box(root.transform, "RadioGrille", L(i * 0.18f, 0.52f, 0.24f), new Vector3(0.035f, 0.5f, 0.035f), trim, q, false);
            Kit.Box(root.transform, "RadioTuner", L(0f, 0.9f, 0.215f), new Vector3(0.56f, 0.1f, 0.04f), glowMatOn, q, false);
            Kit.Cylinder(root.transform, "RadioKnobL", L(-0.25f, 0.75f, 0.23f), 0.06f, 0.05f, dark, q * Quaternion.Euler(90f, 0f, 0f), false);
            Kit.Cylinder(root.transform, "RadioKnobR", L(0.25f, 0.75f, 0.23f), 0.06f, 0.05f, dark, q * Quaternion.Euler(90f, 0f, 0f), false);
            Kit.Cylinder(root.transform, "RadioAntenna", L(0.34f, 1.32f, -0.1f), 0.018f, 0.68f, trim, q * Quaternion.Euler(0f, 0f, -14f), false);
            var glowGo = Kit.Box(root.transform, "RadioGlowBar", L(0f, 1.09f, 0.19f), new Vector3(0.62f, 0.045f, 0.06f), glowMatOn, q, false);
            var radio = root.AddComponent<UltraRadio>();
            radio.InitStatic(startTrack, glowGo.GetComponent<Renderer>(), glowMatOn, glowMatOff, new Color(0.35f, 0.9f, 1f));
            return radio;
        }
    }
}
