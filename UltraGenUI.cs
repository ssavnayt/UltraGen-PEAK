using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace UltraGen
{
    /// <summary>
    /// Pure Unity uGUI (Canvas + GraphicRaycaster) replacement for the old IMGUI menu and HUD.
    /// Zero OnGUI() calls, zero global GUI.skin mutations, proper CanvasScaler scaling and
    /// dirty-checked text updates to avoid per-frame allocations.
    /// </summary>
    public sealed class UltraGenUI
    {
        private static readonly Color[] StageColors =
        {
            new Color(0.62f, 0.62f, 0.65f, 1f),
            new Color(0.55f, 0.95f, 0.62f, 1f),
            new Color(0.55f, 0.82f, 1f, 1f),
            new Color(1f, 0.78f, 0.5f, 1f),
            new Color(0.95f, 0.65f, 0.95f, 1f)
        };

        // PEAK-inspired scout/boarding-pass palette: warm parchment/amber buttons, dark slate backing, crisp ink outlines
        private static readonly Color BgWindow = new Color(0.082f, 0.090f, 0.110f, 0.96f);
        private static readonly Color BgBackdrop = new Color(0f, 0f, 0f, 0.30f);
        private static readonly Color BgCard = new Color(0.175f, 0.168f, 0.158f, 0.98f);
        private static readonly Color BgCardSelected = new Color(0.345f, 0.255f, 0.125f, 0.99f);
        private static readonly Color BgStageBtn = new Color(0.168f, 0.162f, 0.154f, 0.98f);
        private static readonly Color BgStageBtnSel = new Color(0.355f, 0.262f, 0.128f, 1f);
        private static readonly Color PeakAmber = new Color(0.94f, 0.64f, 0.20f, 1f);
        private static readonly Color PeakAmberHover = new Color(0.99f, 0.74f, 0.32f, 1f);
        private static readonly Color PeakAmberPress = new Color(0.76f, 0.48f, 0.12f, 1f);
        private static readonly Color PeakInk = new Color(0.11f, 0.09f, 0.07f, 0.96f);
        private static readonly Color AccentCyan = new Color(0.95f, 0.68f, 0.24f, 1f);
        private static readonly Color AccentGold = new Color(1f, 0.91f, 0.56f, 1f);
        private static readonly Color TextPrimary = new Color(0.98f, 0.96f, 0.91f, 1f);
        private static readonly Color TextMuted = new Color(0.80f, 0.77f, 0.71f, 1f);
        private static readonly Color BorderSubtle = new Color(0.42f, 0.35f, 0.25f, 0.92f);

        private static Sprite _roundedBtnSprite;
        private static Sprite _roundedWinSprite;
        private PeakButtonTemplate _tplPrimary;
        private PeakButtonTemplate _tplSecondary;
        private PeakButtonTemplate _tplCloseX;
        private bool _peakTemplatesApplied;
        private readonly List<StyledButtonEntry> _styledButtons = new List<StyledButtonEntry>();

        private sealed class ModeButtonRefs
        {
            public RunMode Mode;
            public string Title;
            public string Desc;
            public Image Bg;
            public Image AccentBar;
            public Text Label;
        }

        private sealed class StageButtonRefs
        {
            public int Index;
            public string Name;
            public Image Bg;
            public Image AccentBar;
            public Text Label;
        }

        private sealed class PeakButtonTemplate
        {
            public Sprite Sprite;
            public Image.Type ImageType;
            public float PpuMultiplier = 1f;
            public Material Material;
            public Color BaseColor = Color.white;
            public Selectable.Transition Transition = Selectable.Transition.ColorTint;
            public ColorBlock Colors;
            public SpriteState SpriteState;
            public SFX_Instance SfxClick;
            public SFX_Instance SfxHover;
            public bool HasHoverFeedback;
            public bool Valid => Sprite != null;
        }

        private sealed class StyledButtonEntry
        {
            public GameObject Go;
            public Image Bg;
            public Button Btn;
            public Outline FallbackOutline;
            public Shadow FallbackShadow;
            public NicksButtonSFX SfxComp;
            public int Role; // 0 = secondary/card, 1 = primary (Close), 2 = closeX
            public bool HasNativeAsset;
        }

        private readonly Action<RunMode> _onSelectMode;
        private readonly Action<int> _onSelectStage;
        private readonly Action<bool> _onToggleCustomAllInOne;
        private readonly Action _onCloseRequested;
        private readonly Action _onInstantStart;
        private readonly Action<bool> _onToggleLastStanding;

        private Font _font;
        private GameObject _canvasGo;
        private Canvas _canvas;
        private GameObject _fallbackEventSystemGo;

        // HUD
        private GameObject _hudRoot;
        private Text _hudTagText;
        private string _lastTagText;

        private CanvasGroup _titleGroup;
        private Text _counterText;
        private Text _titleText;
        private Text _hintText;
        private string _lastCounter;
        private string _lastTitle;
        private string _lastHint;

        private CanvasGroup _toastGroup;
        private Text _toastText;
        private string _lastToast;

        // On-screen stage objective panel (used by GingerbreadHouse instead of world billboards)
        private GameObject _objectiveRoot;
        private Image _objectiveAccent;
        private Text _objectiveText;
        private Text _objectiveStatusText;
        private string _lastObjective;
        private string _lastObjectiveStatus;

        // Boarding pass overlay
        private GameObject _bpRoot;
        private Toggle _bpToggle;
        private bool _suppressToggleCallback;

        // Settings window
        private GameObject _configRoot;
        private RectTransform _winRt;
        private GameObject _stageGridRoot;
        private GameObject _hintCardRoot;
        private Text _footerModeText;
        private readonly List<ModeButtonRefs> _modeButtons = new List<ModeButtonRefs>();
        private readonly List<StageButtonRefs> _stageButtons = new List<StageButtonRefs>();

        private Text _headerTitleText;
        private Text _subtitleText;
        private Text _stageHeaderText;
        private Text _hintCardText;
        private Text _infoBoxText;
        private Text _closeBtnText;
        private Button _instantStartBtn;
        private Image _instantStartBg;
        private Text _instantStartText;
        private Text _lookAtText;
        private string _lastLookAtCoords = "";
        private Text _bpToggleText;
        private Text _bpDescText;
        private Toggle _lastStandingToggle;
        private Text _lastStandingText;
        private int _lastLocVersion = -1;

        private RunMode _lastMode = (RunMode)(-1);
        private int _lastStage = -1;
        private bool _isOpen;

        public bool IsOpen => _isOpen;

        public UltraGenUI(
            Action<RunMode> onSelectMode,
            Action<int> onSelectStage,
            Action<bool> onToggleCustomAllInOne,
            Action onCloseRequested,
            Action onInstantStart = null,
            Action<bool> onToggleLastStanding = null)
        {
            _onSelectMode = onSelectMode;
            _onSelectStage = onSelectStage;
            _onToggleCustomAllInOne = onToggleCustomAllInOne;
            _onCloseRequested = onCloseRequested;
            _onInstantStart = onInstantStart;
            _onToggleLastStanding = onToggleLastStanding;
        }

        private Font ResolveFont()
        {
            if (_font != null) return _font;
            try { _font = Kit.GetFont(); } catch { }
            if (_font == null)
            {
                try { _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); } catch { }
            }
            if (_font == null)
            {
                try { _font = Resources.GetBuiltinResource<Font>("Arial.ttf"); } catch { }
            }
            return _font;
        }

        public void EnsureBuilt()
        {
            if (_canvasGo != null) return;

            _canvasGo = new GameObject("UltraGen_Canvas");
            UnityEngine.Object.DontDestroyOnLoad(_canvasGo);

            _canvas = _canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 500;
            _canvas.pixelPerfect = false;

            var scaler = _canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            _canvasGo.AddComponent<GraphicRaycaster>();

            BuildHud(_canvasGo.transform);
            BuildBoardingPassOverlay(_canvasGo.transform);
            BuildConfigWindow(_canvasGo.transform);

            RefreshLanguageTexts();
            _configRoot.SetActive(false);
            _bpRoot.SetActive(false);
            _hudRoot.SetActive(false);
        }

        private void EnsureEventSystem()
        {
            if (EventSystem.current != null) return;
            try
            {
                _fallbackEventSystemGo = new GameObject("UltraGen_EventSystem");
                UnityEngine.Object.DontDestroyOnLoad(_fallbackEventSystemGo);
                _fallbackEventSystemGo.AddComponent<EventSystem>();
                _fallbackEventSystemGo.AddComponent<StandaloneInputModule>();
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning("[UltraGen] EnsureEventSystem: " + e.Message);
            }
        }

        public void SetConfigOpen(bool open, RunMode currentMode, int currentStage)
        {
            EnsureBuilt();
            _isOpen = open;
            if (open)
            {
                EnsureEventSystem();
                TryCaptureAndApplyPeakTemplates();
                RefreshConfig(currentMode, currentStage);
            }
            if (_configRoot != null) _configRoot.SetActive(open);
            if (open)
            {
                if (_bpRoot != null) _bpRoot.SetActive(false);
                if (_hudRoot != null) _hudRoot.SetActive(false);
            }
        }

        private void RefreshLanguageTexts()
        {
            int count = StageInfo.Count;
            if (_headerTitleText != null) _headerTitleText.text = Loc.T("ui.header");
            if (_subtitleText != null) _subtitleText.text = Loc.T("ui.subtitle");
            if (_stageHeaderText != null) _stageHeaderText.text = Loc.T("ui.single.header");
            if (_hintCardText != null) _hintCardText.text = Loc.T("ui.hint.card");
            if (_infoBoxText != null) _infoBoxText.text = Loc.F("ui.info.box", count);
            if (_closeBtnText != null) _closeBtnText.text = Loc.T("ui.footer.close");
            if (_instantStartText != null) _instantStartText.text = Loc.T("ui.footer.instant_start");
            if (_lastStandingText != null) _lastStandingText.text = Loc.T("ui.last_standing.label");
            if (_bpToggleText != null) _bpToggleText.text = Loc.F("ui.bp.toggle", count);
            if (_bpDescText != null) _bpDescText.text = Loc.T("ui.bp.desc");

            for (int i = 0; i < _modeButtons.Count; i++)
            {
                var b = _modeButtons[i];
                switch (b.Mode)
                {
                    case RunMode.Off: b.Title = Loc.T("ui.mode.off.title"); b.Desc = Loc.T("ui.mode.off.desc"); break;
                    case RunMode.AllInOne: b.Title = Loc.T("ui.mode.allinone.title"); b.Desc = Loc.F("ui.mode.allinone.desc", count); break;
                    case RunMode.OnlyModded: b.Title = Loc.T("ui.mode.onlymodded.title"); b.Desc = Loc.T("ui.mode.onlymodded.desc"); break;
                    case RunMode.Mix: b.Title = Loc.T("ui.mode.mix.title"); b.Desc = Loc.T("ui.mode.mix.desc"); break;
                    case RunMode.Single: b.Title = Loc.T("ui.mode.single.title"); b.Desc = Loc.F("ui.mode.single.desc", count); break;
                    case RunMode.Combo: b.Title = Loc.T("ui.mode.combo.title"); b.Desc = Loc.F("ui.mode.combo.desc", count); break;
                }
            }
            for (int i = 0; i < _stageButtons.Count; i++)
            {
                var sb = _stageButtons[i];
                sb.Name = StageInfo.Name((ModStage)sb.Index);
            }
            _lastLocVersion = Loc.Version;
            _lastTagText = null;
            _lastObjectiveStatus = null;
        }


        public void UpdateLookAtCoords()
        {
            if (!_isOpen || _lookAtText == null) return;
            try
            {
                var cam = Camera.main;
                if (cam == null) { _lookAtText.text = "LookAt: —"; return; }
                Ray ray = new Ray(cam.transform.position, cam.transform.forward);
                RaycastHit hit;
                if (Physics.Raycast(ray, out hit, 120f, ~0, QueryTriggerInteraction.Ignore))
                {
                    Vector3 p = hit.point;
                    _lastLookAtCoords = $"{p.x:F2}, {p.y:F2}, {p.z:F2}";
                    _lookAtText.text = $"LookAt: ({_lastLookAtCoords}) | {hit.collider.name}";
                }
                else
                {
                    _lastLookAtCoords = "";
                    _lookAtText.text = "LookAt: нет попадания (120м)";
                }
            }
            catch { }
        }

        public void RefreshConfig(RunMode currentMode, int currentStage)
        {
            if (_configRoot == null) return;
            if (!_peakTemplatesApplied) TryCaptureAndApplyPeakTemplates();
            if (_lastLocVersion != Loc.Version) RefreshLanguageTexts();

            bool isHost = Plugin.CanHostControlLobby();
            for (int i = 0; i < _modeButtons.Count; i++)
            {
                var b = _modeButtons[i];
                bool sel = b.Mode == currentMode;
                var btn = b.Bg != null ? b.Bg.GetComponent<Button>() : null;
                if (btn != null) btn.interactable = isHost;
                Color baseCol = HasNativeTemplate(b.Bg) ? (sel ? new Color(1f, 0.88f, 0.56f, 1f) : new Color(0.84f, 0.82f, 0.78f, 0.96f)) : (sel ? BgCardSelected : BgCard);
                b.Bg.color = isHost ? baseCol : new Color(baseCol.r * 0.65f, baseCol.g * 0.65f, baseCol.b * 0.65f, 0.72f);
                b.AccentBar.color = sel ? PeakAmber : new Color(PeakAmber.r, PeakAmber.g, PeakAmber.b, 0.22f);
                string dot = sel ? "▶  " : "○  ";
                bool nativeBg = HasNativeTemplate(b.Bg);
                string titleColor = nativeBg ? (sel ? "#1B1206" : (isHost ? "#221B12" : "#5B5347")) : (sel ? "#FFE89A" : (isHost ? "#FAF5E8" : "#9E988C"));
                string descColor = nativeBg ? (isHost ? "#3B3124" : "#6A6256") : "#CFC7B6";
                b.Label.text = $"<color={titleColor}><b>{dot}{b.Title}</b></color>   <size=13><color={descColor}>{b.Desc}</color></size>";
            }

            bool isSingle = currentMode == RunMode.Single;
            if (_stageGridRoot != null) _stageGridRoot.SetActive(isSingle);
            if (_hintCardRoot != null) _hintCardRoot.SetActive(!isSingle);
            if (_winRt != null) _winRt.sizeDelta = new Vector2(740f, isSingle ? 745f : 595f);

            for (int i = 0; i < _stageButtons.Count; i++)
            {
                var sb = _stageButtons[i];
                bool sel = sb.Index == currentStage;
                var sbtn = sb.Bg != null ? sb.Bg.GetComponent<Button>() : null;
                if (sbtn != null) sbtn.interactable = isHost;
                Color sCol = HasNativeTemplate(sb.Bg) ? (sel ? new Color(1f, 0.88f, 0.56f, 1f) : new Color(0.84f, 0.82f, 0.78f, 0.96f)) : (sel ? BgStageBtnSel : BgStageBtn);
                sb.Bg.color = isHost ? sCol : new Color(sCol.r * 0.65f, sCol.g * 0.65f, sCol.b * 0.65f, 0.72f);
                sb.AccentBar.color = sel ? AccentGold : new Color(1f, 1f, 1f, 0.08f);
                string dot = sel ? "●  " : "○  ";
                bool sNative = HasNativeTemplate(sb.Bg);
                string col = sNative ? (sel ? "#1B1206" : (isHost ? "#221B12" : "#5B5347")) : (sel ? "#FFEFA6" : "#E6ECF5");
                sb.Label.text = $"<color={col}><b>{dot}{sb.Index + 1}. {sb.Name}</b></color>";
            }

            if (_footerModeText != null)
            {
                string modeStr = Loc.F("ui.footer.mode", Plugin.ModeName(currentMode));
                _footerModeText.text = isHost ? modeStr : (modeStr + Loc.T("ui.host_only_badge"));
            }
            if (_instantStartBtn != null)
            {
                _instantStartBtn.interactable = isHost;
                if (_instantStartBg != null)
                {
                    _instantStartBg.color = isHost ? new Color(0.32f, 0.72f, 0.36f, 1f) : new Color(0.36f, 0.36f, 0.36f, 0.65f);
                }
            }

            _lastMode = currentMode;
            _lastStage = currentStage;
        }

        public void UpdateBoardingPass(bool visible, bool customAllInOne)
        {
            EnsureBuilt();
            if (_lastLocVersion != Loc.Version) RefreshLanguageTexts();
            bool show = visible && !_isOpen;
            if (_bpRoot != null && _bpRoot.activeSelf != show)
            {
                _bpRoot.SetActive(show);
            }
            if (show && _bpToggle != null) _bpToggle.interactable = Plugin.CanHostControlLobby();
            if (show && _bpToggle != null && _bpToggle.isOn != customAllInOne)
            {
                _suppressToggleCallback = true;
                _bpToggle.isOn = customAllInOne;
                _suppressToggleCallback = false;
            }
        }

        public void UpdateHud(UltraRunController ctl, bool visible, float now)
        {
            EnsureBuilt();
            bool show = visible && !_isOpen && ctl != null && ctl.Active;
            if (_hudRoot != null && _hudRoot.activeSelf != show)
            {
                _hudRoot.SetActive(show);
            }
            if (!show) return;

            if (_lastLocVersion != Loc.Version) RefreshLanguageTexts();
            string tag = Loc.F("ui.hud.tag", ctl.HudCounter);
            if (tag != _lastTagText)
            {
                _lastTagText = tag;
                _hudTagText.text = tag;
            }

            // Stage title fade
            float dt = now - ctl.HudTitleTime;
            if (dt >= 0f && dt < 8.5f)
            {
                float a = 1f;
                if (dt < 0.25f) a = dt / 0.25f;
                else if (dt > 7.0f) a = Mathf.Clamp01((8.5f - dt) / 1.5f);

                _titleGroup.alpha = a;
                int ci = Mathf.Clamp(ctl.StageIndex, 0, StageColors.Length - 1);
                _counterText.color = StageColors[ci];

                if (ctl.HudCounter != _lastCounter)
                {
                    _lastCounter = ctl.HudCounter;
                    _counterText.text = _lastCounter ?? "";
                }
                if (ctl.HudTitle != _lastTitle)
                {
                    _lastTitle = ctl.HudTitle;
                    _titleText.text = _lastTitle ?? "";
                }
                if (ctl.HudHint != _lastHint)
                {
                    _lastHint = ctl.HudHint;
                    _hintText.text = _lastHint ?? "";
                    _hintText.gameObject.SetActive(!string.IsNullOrEmpty(_lastHint));
                }
            }
            else if (_titleGroup.alpha > 0f)
            {
                _titleGroup.alpha = 0f;
            }

            // Toast fade
            float tdt = now - ctl.HudToastTime;
            if (tdt >= 0f && tdt < 3.8f && !string.IsNullOrEmpty(ctl.HudToast))
            {
                float a = 1f;
                if (tdt < 0.12f) a = tdt / 0.12f;
                else if (tdt > 2.9f) a = Mathf.Clamp01((3.8f - tdt) / 0.9f);

                _toastGroup.alpha = a;
                _toastText.color = ctl.HudToastColor;
                if (ctl.HudToast != _lastToast)
                {
                    _lastToast = ctl.HudToast;
                    _toastText.text = _lastToast;
                }
            }
            else if (_toastGroup.alpha > 0f)
            {
                _toastGroup.alpha = 0f;
            }

            // On-screen objective panel (GingerbreadHouse & RedLightGreenLight)
            var ls = LastStandingPvpRuntime.Current;
            bool showLs = ls != null && ls.active;
            var gb = GingerbreadHouseRuntime.Current;
            var rlgl = RedLightGreenLightRuntime.Current;
            bool showGb = !showLs && gb != null && gb.IsCurrent && !string.IsNullOrEmpty(gb.objective);
            bool showRlgl = !showLs && !showGb && rlgl != null && rlgl.IsCurrent;
            bool showObj = showLs || showGb || showRlgl;
            if (_objectiveRoot != null)
            {
                if (_objectiveRoot.activeSelf != showObj) _objectiveRoot.SetActive(showObj);
                if (showObj)
                {
                    var rt = _objectiveRoot.GetComponent<RectTransform>();
                    bool isRlgl = ctl != null && ctl.IsRedLightGreenLightStage;
                    if (rt != null)
                    {
                        if (isRlgl)
                        {
                            rt.anchorMin = new Vector2(0.5f, 1f);
                            rt.anchorMax = new Vector2(0.5f, 1f);
                            rt.pivot = new Vector2(0.5f, 1f);
                            rt.anchoredPosition = new Vector2(0f, -18f);
                        }
                        else
                        {
                            rt.anchorMin = new Vector2(0f, 1f);
                            rt.anchorMax = new Vector2(0f, 1f);
                            rt.pivot = new Vector2(0f, 1f);
                            rt.anchoredPosition = new Vector2(22f, -66f);
                        }
                    }
                }
            }
            if (showLs)
            {
                _objectiveAccent.color = ls.GetHudAccent();
                string title = ls.GetHudTitle();
                if (title != _lastObjective)
                {
                    _lastObjective = title;
                    _objectiveText.text = _lastObjective;
                }
                string status = ls.GetHudStatus();
                if (status != _lastObjectiveStatus)
                {
                    _lastObjectiveStatus = status;
                    _objectiveStatusText.text = status;
                }
            }
            else if (showGb)
            {
                _objectiveAccent.color = gb.revealed ? new Color(1f, 0.36f, 0.32f, 1f) : (gb.stormOn ? AccentCyan : new Color(0.55f, 0.91f, 0.66f, 1f));
                if (gb.objective != _lastObjective)
                {
                    _lastObjective = gb.objective;
                    _objectiveText.text = _lastObjective;
                }
                string status = gb.GetHudStatus();
                if (status != _lastObjectiveStatus)
                {
                    _lastObjectiveStatus = status;
                    _objectiveStatusText.text = status;
                }
            }
            else if (showRlgl)
            {
                _objectiveAccent.color = rlgl.GetHudAccent();
                string title = rlgl.GetHudTitle();
                if (title != _lastObjective)
                {
                    _lastObjective = title;
                    _objectiveText.text = _lastObjective;
                }
                string status = rlgl.GetHudStatus();
                if (status != _lastObjectiveStatus)
                {
                    _lastObjectiveStatus = status;
                    _objectiveStatusText.text = status;
                }
            }
        }

        public void Dispose()
        {
            if (_fallbackEventSystemGo != null)
            {
                try { UnityEngine.Object.Destroy(_fallbackEventSystemGo); } catch { }
                _fallbackEventSystemGo = null;
            }
            if (_canvasGo != null)
            {
                try { UnityEngine.Object.Destroy(_canvasGo); } catch { }
                _canvasGo = null;
            }
            _canvas = null;
            _modeButtons.Clear();
            _stageButtons.Clear();
            _isOpen = false;
        }

        // ------------------------------------------------------------------ builders
        private void BuildHud(Transform parent)
        {
            _hudRoot = CreateStretchObj("HUD", parent);

            // Persistent bottom-left tag
            var tagObj = CreateRect("Tag", _hudRoot.transform,
                new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(20f, 12f), new Vector2(640f, 30f));
            _hudTagText = AddText(tagObj, "", 16, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(1f, 1f, 1f, 0.58f), false);

            // Stage title block
            var titleObj = CreateRect("StageTitle", _hudRoot.transform,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -64f), new Vector2(1400f, 220f));
            _titleGroup = titleObj.AddComponent<CanvasGroup>();
            _titleGroup.alpha = 0f;
            _titleGroup.blocksRaycasts = false;
            _titleGroup.interactable = false;

            var counterObj = CreateRect("Counter", titleObj.transform,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, 0f), new Vector2(1200f, 34f));
            _counterText = AddText(counterObj, "", 22, FontStyle.Bold, TextAnchor.MiddleCenter, AccentCyan, true);

            var mainTitleObj = CreateRect("Title", titleObj.transform,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -38f), new Vector2(1600f, 64f));
            _titleText = AddText(mainTitleObj, "", 44, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white, true);

            var hintObj = CreateRect("Hint", titleObj.transform,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -106f), new Vector2(1240f, 92f));
            _hintText = AddText(hintObj, "", 22, FontStyle.Normal, TextAnchor.UpperCenter, new Color(0.96f, 0.96f, 0.92f, 1f), true);

            // Toast banner
            var toastObj = CreateRect("Toast", _hudRoot.transform,
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 196f), new Vector2(920f, 66f));
            _toastGroup = toastObj.AddComponent<CanvasGroup>();
            _toastGroup.alpha = 0f;
            _toastGroup.blocksRaycasts = false;
            _toastGroup.interactable = false;

            var toastBg = toastObj.AddComponent<Image>();
            toastBg.color = new Color(0f, 0f, 0f, 0.58f);
            toastBg.raycastTarget = false;

            var toastTextObj = CreateStretchObj("ToastText", toastObj.transform, 20f, 20f, 6f, 6f);
            _toastText = AddText(toastTextObj, "", 26, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white, false);

            // On-screen objective card (top-left, compact, non-blocking)
            _objectiveRoot = CreateRect("StageObjective", _hudRoot.transform,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(22f, -22f), new Vector2(560f, 96f));
            var objBg = _objectiveRoot.AddComponent<Image>();
            objBg.color = new Color(0.055f, 0.067f, 0.098f, 0.82f);
            objBg.raycastTarget = false;

            var objAccentGo = CreateRect("Accent", _objectiveRoot.transform,
                new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f),
                Vector2.zero, new Vector2(4f, 0f));
            _objectiveAccent = objAccentGo.AddComponent<Image>();
            _objectiveAccent.color = AccentCyan;
            _objectiveAccent.raycastTarget = false;

            var objMainGo = CreateRect("ObjectiveText", _objectiveRoot.transform,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(4f, -10f), new Vector2(-28f, 38f));
            _objectiveText = AddText(objMainGo, "", 17, FontStyle.Bold, TextAnchor.MiddleLeft, TextPrimary, true);

            var objStatusGo = CreateRect("ObjectiveStatus", _objectiveRoot.transform,
                new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f),
                new Vector2(4f, 8f), new Vector2(-28f, 44f));
            _objectiveStatusText = AddText(objStatusGo, "", 14, FontStyle.Normal, TextAnchor.MiddleLeft, TextMuted, false);
            _objectiveRoot.SetActive(false);
        }

        private void BuildBoardingPassOverlay(Transform parent)
        {
            int count = StageInfo.Count;
            _bpRoot = CreateRect("BoardingPassOverlay", parent,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(28f, -28f), new Vector2(650f, 96f));
            var bg = _bpRoot.AddComponent<Image>();
            bg.color = BgWindow;
            bg.raycastTarget = true;

            // Left accent strip
            var accent = CreateRect("Accent", _bpRoot.transform,
                new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f),
                Vector2.zero, new Vector2(5f, 0f));
            accent.AddComponent<Image>().color = AccentCyan;

            // Toggle row
            var toggleGo = CreateRect("AllInOneToggle", _bpRoot.transform,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(10f, -12f), new Vector2(-36f, 36f));
            _bpToggle = toggleGo.AddComponent<Toggle>();

            var boxGo = CreateRect("Checkbox", toggleGo.transform,
                new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(6f, 0f), new Vector2(26f, 26f));
            var boxImg = boxGo.AddComponent<Image>();
            boxImg.color = new Color(0.18f, 0.22f, 0.30f, 1f);

            var checkGo = CreateStretchObj("Checkmark", boxGo.transform, 4f, 4f, 4f, 4f);
            var checkImg = checkGo.AddComponent<Image>();
            checkImg.color = AccentCyan;
            checkImg.raycastTarget = false;

            var labelGo = CreateRect("Label", toggleGo.transform,
                new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f),
                new Vector2(22f, 0f), new Vector2(-46f, 0f));
            _bpToggleText = AddText(labelGo, Loc.F("ui.bp.toggle", count),
                19, FontStyle.Normal, TextAnchor.MiddleLeft, TextPrimary, false);
            var labelTxt = _bpToggleText;
            labelTxt.raycastTarget = false;

            _bpToggle.targetGraphic = boxImg;
            _bpToggle.graphic = checkImg;
            _bpToggle.isOn = false;
            _bpToggle.onValueChanged.AddListener(val =>
            {
                if (_suppressToggleCallback) return;
                AssetLib.Play2D("sfx_ui_click.wav", 0.35f);
                _onToggleCustomAllInOne?.Invoke(val);
            });

            var descGo = CreateRect("Desc", _bpRoot.transform,
                new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f),
                new Vector2(10f, 10f), new Vector2(-36f, 36f));
            _bpDescText = AddText(descGo, Loc.T("ui.bp.desc"),
                15, FontStyle.Normal, TextAnchor.MiddleLeft, TextMuted, false);
        }

        private void BuildConfigWindow(Transform parent)
        {
            _configRoot = CreateStretchObj("ConfigModal", parent);
            var backdrop = _configRoot.AddComponent<Image>();
            backdrop.color = BgBackdrop;
            backdrop.raycastTarget = true;

            var win = CreateRect("Window", _configRoot.transform,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(740f, 610f));
            var winRt = win.GetComponent<RectTransform>();
            _winRt = winRt;
            var winBg = win.AddComponent<Image>();
            winBg.sprite = GetRoundedSprite(64, 14, ref _roundedWinSprite);
            winBg.type = Image.Type.Sliced;
            winBg.color = BgWindow;
            winBg.raycastTarget = true;

            // Chunky PEAK-style border + soft drop bevel
            var outline = win.AddComponent<Outline>();
            outline.effectColor = PeakInk;
            outline.effectDistance = new Vector2(3f, -3f);
            var winShadow = win.AddComponent<Shadow>();
            winShadow.effectColor = new Color(0f, 0f, 0f, 0.52f);
            winShadow.effectDistance = new Vector2(0f, -6f);

            // Top + left cyan accent bars
            var topBar = CreateRect("TopAccent", win.transform,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                Vector2.zero, new Vector2(0f, 5f));
            topBar.AddComponent<Image>().color = AccentCyan;

            var leftBar = CreateRect("LeftAccent", win.transform,
                new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f),
                Vector2.zero, new Vector2(5f, 0f));
            leftBar.AddComponent<Image>().color = new Color(AccentCyan.r, AccentCyan.g, AccentCyan.b, 0.85f);

            // Content container
            var content = CreateStretchObj("Content", win.transform, 20f, 20f, 16f, 16f);
            var vlg = content.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 6f;
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // Header row (draggable handle!)
            var headerRow = CreateLayoutChild("HeaderRow", content.transform, 34f);
            var dragHit = headerRow.AddComponent<Image>();
            dragHit.color = new Color(1f, 1f, 1f, 0.004f);
            dragHit.raycastTarget = true;
            var dragger = headerRow.AddComponent<UltraGenWindowDrag>();
            dragger.Target = winRt;
            dragger.Canvas = _canvas;

            var titleGo = CreateRect("HeaderTitle", headerRow.transform,
                new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0f, 0.5f),
                Vector2.zero, new Vector2(-44f, 0f));
            _headerTitleText = AddText(titleGo, Loc.T("ui.header"), 22, FontStyle.Bold, TextAnchor.MiddleLeft, TextPrimary, false);

            var closeXGo = CreateRect("CloseX", headerRow.transform,
                new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                Vector2.zero, new Vector2(30f, 30f));
            var closeXImg = closeXGo.AddComponent<Image>();
            var closeXEntry = StylePeakButton(closeXGo, closeXImg, BgCard, new Color(0.28f, 0.23f, 0.16f, 1f), new Color(0.14f, 0.12f, 0.10f, 1f), 2);
            var closeXBtn = closeXEntry.Btn;
            closeXBtn.onClick.AddListener(() => { if (!closeXEntry.HasNativeAsset || closeXEntry.SfxComp == null) AssetLib.Play2D("sfx_ui_click.wav", 0.30f, 0.9f); _onCloseRequested?.Invoke(); });
            var closeXTxt = CreateStretchObj("X", closeXGo.transform);
            AddText(closeXTxt, "×", 24, FontStyle.Bold, TextAnchor.MiddleCenter, TextPrimary, false);

            var subGo = CreateLayoutChild("Subtitle", content.transform, 20f);
            _subtitleText = AddText(subGo, Loc.T("ui.subtitle"),
                13, FontStyle.Normal, TextAnchor.MiddleLeft, TextMuted, false);

            int stageCount = StageInfo.Count;
            AddModeCard(content.transform, RunMode.Off, "Выключено", "— ванильная игра PEAK (по умолчанию)");
            AddModeCard(content.transform, RunMode.AllInOne, "All in one", $"— все {stageCount} модовых локаций подряд (в обычном забеге)");
            AddModeCard(content.transform, RunMode.OnlyModded, "Только модовые", "— 5 случайных локаций: 3 из группы A (слоты 1–3) и 2 из группы B (слоты 4–5)");
            AddModeCard(content.transform, RunMode.Mix, "Микс", "— 5 слотов: ванильные и модовые локации вперемешку (слот 5 всегда модовый)");
            AddModeCard(content.transform, RunMode.Combo, "Combo", $"— все ванильные + {stageCount} модовых (старт: Shore, финал: Вершина)");
            AddModeCard(content.transform, RunMode.Single, "Одна локация", $"— выбрать одну из {stageCount}; забег закончится после её костра");

            // Dynamic Single-stage grid
            _stageGridRoot = CreateLayoutChild("StageGridSection", content.transform, 204f);
            var stageVlg = _stageGridRoot.AddComponent<VerticalLayoutGroup>();
            stageVlg.spacing = 4f;
            stageVlg.padding = new RectOffset(0, 0, 4, 0);
            stageVlg.childControlWidth = true;
            stageVlg.childControlHeight = true;
            stageVlg.childForceExpandWidth = true;
            stageVlg.childForceExpandHeight = false;

            var stageHeader = CreateLayoutChild("StageHeader", _stageGridRoot.transform, 20f);
            _stageHeaderText = AddText(stageHeader, Loc.T("ui.single.header"), 14, FontStyle.Normal, TextAnchor.MiddleLeft, TextPrimary, false);

            var gridGo = CreateLayoutChild("Grid", _stageGridRoot.transform, 178f);
            var grid = gridGo.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(345f, 31f);
            grid.spacing = new Vector2(10f, 5f);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 2;
            grid.startCorner = GridLayoutGroup.Corner.UpperLeft;
            grid.startAxis = GridLayoutGroup.Axis.Horizontal;
            grid.childAlignment = TextAnchor.UpperLeft;

            var allStages = StageInfo.All;
            for (int i = 0; i < allStages.Length; i++)
            {
                int idx = (int)allStages[i];
                string nm = StageInfo.Name(allStages[i]);
                AddStageButton(gridGo.transform, idx, nm);
            }

            // Hint card shown when mode != Single
            _hintCardRoot = CreateLayoutChild("HintCard", content.transform, 42f);
            var hintBg = _hintCardRoot.AddComponent<Image>();
            hintBg.color = new Color(0.09f, 0.12f, 0.17f, 0.8f);
            var hintTxtGo = CreateStretchObj("HintText", _hintCardRoot.transform, 14f, 14f, 8f, 8f);
            _hintCardText = AddText(hintTxtGo, Loc.T("ui.hint.card"),
                13, FontStyle.Normal, TextAnchor.MiddleLeft, TextMuted, false);

            // How it works box
            var infoGo = CreateLayoutChild("InfoBox", content.transform, 96f);
            var infoBg = infoGo.AddComponent<Image>();
            infoBg.color = new Color(0.075f, 0.09f, 0.13f, 0.85f);
            var infoTxtGo = CreateStretchObj("InfoText", infoGo.transform, 14f, 14f, 8f, 8f);
            _infoBoxText = AddText(infoTxtGo, Loc.F("ui.info.box", stageCount),
                12, FontStyle.Normal, TextAnchor.MiddleLeft, TextMuted, false);

            // The Last Standing mode toggle row
            var lsRow = CreateLayoutChild("LastStandingRow", content.transform, 32f);
            var lsBg = lsRow.AddComponent<Image>();
            lsBg.color = new Color(0.14f, 0.08f, 0.08f, 0.90f);

            var lsToggleGo = CreateRect("LastStandingToggle", lsRow.transform,
                new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(10f, 0f), new Vector2(22f, 22f));
            var lsBoxImg = lsToggleGo.AddComponent<Image>();
            lsBoxImg.color = new Color(0.24f, 0.14f, 0.14f, 1f);
            var lsCheckGo = CreateStretchObj("Checkmark", lsToggleGo.transform, 3f, 3f, 3f, 3f);
            var lsCheckImg = lsCheckGo.AddComponent<Image>();
            lsCheckImg.color = new Color(1f, 0.42f, 0.28f, 1f);
            _lastStandingToggle = lsToggleGo.AddComponent<Toggle>();
            _lastStandingToggle.targetGraphic = lsBoxImg;
            _lastStandingToggle.graphic = lsCheckImg;
            _lastStandingToggle.isOn = Plugin.GetLastStanding();
            _lastStandingToggle.onValueChanged.AddListener(v =>
            {
                if (_suppressToggleCallback) return;
                if (!Plugin.CanHostControlLobby())
                {
                    Plugin.ShowHostOnlyToast();
                    _suppressToggleCallback = true;
                    _lastStandingToggle.isOn = Plugin.GetLastStanding();
                    _suppressToggleCallback = false;
                    return;
                }
                AssetLib.Play2D("sfx_ui_click.wav", 0.30f, 1.05f);
                _onToggleLastStanding?.Invoke(v);
            });

            var lsLblGo = CreateRect("Label", lsRow.transform,
                new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0f, 0.5f),
                new Vector2(40f, 0f), new Vector2(-48f, 0f));
            _lastStandingText = AddText(lsLblGo, Loc.T("ui.last_standing.label"), 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.86f, 0.78f, 1f), false);

            // Flexible spacer
            var spacer = new GameObject("Spacer", typeof(RectTransform), typeof(LayoutElement));
            spacer.transform.SetParent(content.transform, false);
            var spLe = spacer.GetComponent<LayoutElement>();
            spLe.flexibleHeight = 1f;
            spLe.minHeight = 4f;

            // Live LookAt coordinates row (helps grab lobby radio / prop positions)
            var lookRow = CreateLayoutChild("LookAtRow", content.transform, 24f);
            var lookBg = lookRow.AddComponent<Image>();
            lookBg.color = new Color(0.06f, 0.08f, 0.11f, 0.82f);
            var lookTxtGo = CreateRect("LookAtText", lookRow.transform,
                new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0f, 0.5f),
                new Vector2(8f, 0f), new Vector2(-92f, 0f));
            _lookAtText = AddText(lookTxtGo, "LookAt: —", 12, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.75f, 0.92f, 1f, 1f), false);

            var copyBtnGo = CreateRect("CopyLookAtBtn", lookRow.transform,
                new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-4f, 0f), new Vector2(78f, 20f));
            var copyBg = copyBtnGo.AddComponent<Image>();
            copyBg.color = new Color(0.22f, 0.34f, 0.46f, 1f);
            var copyBtn = copyBtnGo.AddComponent<Button>();
            copyBtn.targetGraphic = copyBg;
            copyBtn.onClick.AddListener(() =>
            {
                if (!string.IsNullOrEmpty(_lastLookAtCoords))
                {
                    try { GUIUtility.systemCopyBuffer = _lastLookAtCoords; } catch { }
                    AssetLib.Play2D("sfx_ui_click.wav", 0.28f, 1.15f);
                }
            });
            var copyTxt = CreateStretchObj("Label", copyBtnGo.transform);
            AddText(copyTxt, "Copy", 11, FontStyle.Bold, TextAnchor.MiddleCenter, TextPrimary, false);

            // Footer
            var footer = CreateLayoutChild("Footer", content.transform, 38f);
            var modeLblGo = CreateRect("CurrentMode", footer.transform,
                new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0f, 0.5f),
                Vector2.zero, new Vector2(-344f, 0f));
            _footerModeText = AddText(modeLblGo, "Текущий режим:", 14, FontStyle.Normal, TextAnchor.MiddleLeft, TextPrimary, false);

            var startBtnGo = CreateRect("InstantStartButton", footer.transform,
                new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-168f, 0f), new Vector2(160f, 34f));
            _instantStartBg = startBtnGo.AddComponent<Image>();
            var startEntry = StylePeakButton(startBtnGo, _instantStartBg,
                new Color(0.32f, 0.72f, 0.36f, 1f),
                new Color(0.42f, 0.84f, 0.46f, 1f),
                new Color(0.22f, 0.56f, 0.26f, 1f), 1);
            _instantStartBtn = startEntry.Btn;
            _instantStartBtn.onClick.AddListener(() =>
            {
                if (!Plugin.CanHostControlLobby()) { Plugin.ShowHostOnlyToast(); return; }
                if (!startEntry.HasNativeAsset || startEntry.SfxComp == null) AssetLib.Play2D("sfx_ui_click.wav", 0.36f, 1.08f);
                _onInstantStart?.Invoke();
            });
            var startTxt = CreateStretchObj("Label", startBtnGo.transform);
            _instantStartText = AddText(startTxt, Loc.T("ui.footer.instant_start"), 14, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.08f, 0.12f, 0.08f, 1f), false);

            var closeBtnGo = CreateRect("CloseButton", footer.transform,
                new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                Vector2.zero, new Vector2(160f, 34f));
            var closeBg = closeBtnGo.AddComponent<Image>();
            var closeEntry = StylePeakButton(closeBtnGo, closeBg, PeakAmber, PeakAmberHover, PeakAmberPress, 1);
            var closeBtn = closeEntry.Btn;
            closeBtn.onClick.AddListener(() => { if (!closeEntry.HasNativeAsset || closeEntry.SfxComp == null) AssetLib.Play2D("sfx_ui_click.wav", 0.30f, 0.9f); _onCloseRequested?.Invoke(); });

            var closeTxt = CreateStretchObj("Label", closeBtnGo.transform);
            _closeBtnText = AddText(closeTxt, Loc.T("ui.footer.close"), 14, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.11f, 0.08f, 0.04f, 1f), false);
        }

        private void AddModeCard(Transform parent, RunMode mode, string title, string desc)
        {
            var row = CreateLayoutChild("Mode_" + mode, parent, 38f);
            var bg = row.AddComponent<Image>();
            var mcEntry = StylePeakButton(row, bg, BgCard, new Color(1.16f, 1.10f, 0.98f, 1f), new Color(0.88f, 0.84f, 0.78f, 1f), 0);
            var btn = mcEntry.Btn;
            btn.onClick.AddListener(() => { if (!Plugin.CanHostControlLobby()) { Plugin.ShowHostOnlyToast(); return; } if (!mcEntry.HasNativeAsset || mcEntry.SfxComp == null) AssetLib.Play2D("sfx_ui_click.wav", 0.35f); _onSelectMode?.Invoke(mode); });

            var accent = CreateRect("AccentBar", row.transform,
                new Vector2(0f, 0.14f), new Vector2(0f, 0.86f), new Vector2(0f, 0.5f),
                new Vector2(6f, 0f), new Vector2(5f, 0f));
            var accentImg = accent.AddComponent<Image>();
            accentImg.sprite = GetRoundedSprite(64, 10, ref _roundedBtnSprite);
            accentImg.type = Image.Type.Sliced;
            accentImg.color = new Color(PeakAmber.r, PeakAmber.g, PeakAmber.b, 0.22f);
            accentImg.raycastTarget = false;

            var lblGo = CreateStretchObj("Label", row.transform, 18f, 14f, 4f, 4f);
            var lbl = AddText(lblGo, "", 13, FontStyle.Normal, TextAnchor.MiddleLeft, TextPrimary, false);
            lbl.raycastTarget = false;

            _modeButtons.Add(new ModeButtonRefs
            {
                Mode = mode,
                Title = title,
                Desc = desc,
                Bg = bg,
                AccentBar = accentImg,
                Label = lbl
            });
        }

        private void AddStageButton(Transform parent, int idx, string stageName)
        {
            var go = new GameObject("Stage_" + idx, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var bg = go.AddComponent<Image>();
            var sbEntry = StylePeakButton(go, bg, BgStageBtn, new Color(1.16f, 1.10f, 0.98f, 1f), new Color(0.88f, 0.84f, 0.78f, 1f), 0);
            var btn = sbEntry.Btn;
            int captured = idx;
            btn.onClick.AddListener(() => { if (!Plugin.CanHostControlLobby()) { Plugin.ShowHostOnlyToast(); return; } if (!sbEntry.HasNativeAsset || sbEntry.SfxComp == null) AssetLib.Play2D("sfx_ui_click.wav", 0.32f, 1.05f); _onSelectStage?.Invoke(captured); });

            var accent = CreateRect("AccentBar", go.transform,
                new Vector2(0f, 0.16f), new Vector2(0f, 0.84f), new Vector2(0f, 0.5f),
                new Vector2(5f, 0f), new Vector2(4f, 0f));
            var accentImg = accent.AddComponent<Image>();
            accentImg.color = new Color(1f, 1f, 1f, 0.08f);
            accentImg.raycastTarget = false;

            var lblGo = CreateStretchObj("Label", go.transform, 14f, 10f, 2f, 2f);
            var lbl = AddText(lblGo, "", 16, FontStyle.Normal, TextAnchor.MiddleLeft, TextPrimary, false);
            lbl.raycastTarget = false;

            _stageButtons.Add(new StageButtonRefs
            {
                Index = idx,
                Name = stageName,
                Bg = bg,
                AccentBar = accentImg,
                Label = lbl
            });
        }

        // ------------------------------------------------------------------ PEAK native button asset helpers
        private bool HasNativeTemplate(Image bg)
        {
            for (int i = 0; i < _styledButtons.Count; i++)
            {
                if (_styledButtons[i].Bg == bg) return _styledButtons[i].HasNativeAsset;
            }
            return false;
        }

        private static PeakButtonTemplate CaptureFromButton(Button src)
        {
            if (src == null) return null;
            Image img = src.image != null ? src.image : src.GetComponent<Image>();
            if (img == null || img.sprite == null) return null;
            var tpl = new PeakButtonTemplate
            {
                Sprite = img.sprite,
                ImageType = img.type,
                PpuMultiplier = img.pixelsPerUnitMultiplier,
                Material = img.material,
                BaseColor = img.color,
                Transition = src.transition,
                Colors = src.colors,
                SpriteState = src.spriteState,
                HasHoverFeedback = src.GetComponent<ButtonHoverFeedback>() != null
            };
            var sfx = src.GetComponent<NicksButtonSFX>();
            if (sfx != null)
            {
                tpl.SfxClick = sfx.sfxClick;
                tpl.SfxHover = sfx.sfxHover;
            }
            return tpl;
        }

        private static T ReadField<T>(object obj, string name) where T : class
        {
            if (obj == null) return null;
            try
            {
                var fi = obj.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                return fi != null ? fi.GetValue(obj) as T : null;
            }
            catch { return null; }
        }

        private void TryCaptureAndApplyPeakTemplates()
        {
            if (_tplPrimary == null || !_tplPrimary.Valid)
            {
                try
                {
                    var gui = GUIManager.instance;
                    if (gui != null)
                    {
                        var pm = ReadField<object>(gui, "pauseMenuMainPage");
                        var bp = ReadField<object>(gui, "boardingPass");

                        _tplPrimary = CaptureFromButton(ReadField<Button>(pm, "m_resumeButton"))
                            ?? CaptureFromButton(ReadField<Button>(bp, "startGameButton"))
                            ?? CaptureFromButton(ReadField<Button>(pm, "m_confirmOkButton"));

                        _tplSecondary = CaptureFromButton(ReadField<Button>(pm, "m_settingsButton"))
                            ?? CaptureFromButton(ReadField<Button>(bp, "customRunButton"))
                            ?? CaptureFromButton(ReadField<Button>(pm, "m_controllsButton"))
                            ?? _tplPrimary;

                        _tplCloseX = CaptureFromButton(ReadField<Button>(bp, "closeButton"))
                            ?? _tplSecondary;
                    }
                }
                catch (Exception e)
                {
                    Plugin.Log?.LogWarning("[UltraGen] PeakButtonTemplate capture: " + e.Message);
                }

                // Fallback: scan loaded scene/prefab buttons (e.g. main menu before GUIManager is populated)
                if (_tplPrimary == null || !_tplPrimary.Valid)
                {
                    try
                    {
                        Button best = null;
                        int bestScore = -1;
                        var allBtns = Resources.FindObjectsOfTypeAll<Button>();
                        for (int i = 0; i < allBtns.Length; i++)
                        {
                            var b = allBtns[i];
                            if (b == null || b.gameObject == null) continue;
                            if (b.transform.root != null && b.transform.root.name.StartsWith("UltraGen")) continue;
                            var img = b.image != null ? b.image : b.GetComponent<Image>();
                            if (img == null || img.sprite == null) continue;
                            int score = 1;
                            if (b.GetComponent<NicksButtonSFX>() != null) score += 3;
                            if (b.GetComponent<ButtonHoverFeedback>() != null) score += 2;
                            if (img.type == Image.Type.Sliced) score += 2;
                            if (score > bestScore) { bestScore = score; best = b; }
                        }
                        if (best != null)
                        {
                            _tplPrimary = CaptureFromButton(best);
                            if (_tplSecondary == null) _tplSecondary = _tplPrimary;
                            if (_tplCloseX == null) _tplCloseX = _tplPrimary;
                        }
                    }
                    catch { }
                }
            }

            if (_tplPrimary == null || !_tplPrimary.Valid) return;

            for (int i = 0; i < _styledButtons.Count; i++)
            {
                ApplyTemplateToEntry(_styledButtons[i]);
            }
            _peakTemplatesApplied = true;
            Plugin.Log?.LogInfo($"[UltraGen] Applied native PEAK button assets to {_styledButtons.Count} buttons (sprite={_tplPrimary.Sprite.name}).");
        }

        private void ApplyTemplateToEntry(StyledButtonEntry e)
        {
            if (e == null || e.Bg == null || e.Btn == null) return;
            PeakButtonTemplate tpl = e.Role == 1 ? _tplPrimary : (e.Role == 2 ? _tplCloseX : _tplSecondary);
            if (tpl == null || !tpl.Valid) tpl = _tplPrimary;
            if (tpl == null || !tpl.Valid) return;
            // Avoid stretching icon sprites (like the small white close hand/X icon) across rectangular buttons.
            if (e.Role == 2 || tpl.ImageType != Image.Type.Sliced)
            {
                if (tpl.SfxClick != null || tpl.SfxHover != null)
                {
                    if (e.SfxComp == null)
                    {
                        try
                        {
                            var sfxOnly = e.Go.AddComponent<NicksButtonSFX>();
                            sfxOnly.button = e.Btn;
                            sfxOnly.sfxClick = tpl.SfxClick;
                            sfxOnly.sfxHover = tpl.SfxHover;
                            e.SfxComp = sfxOnly;
                        }
                        catch { }
                    }
                }
                if (tpl.HasHoverFeedback && e.Go.GetComponent<ButtonHoverFeedback>() == null)
                {
                    try { e.Go.AddComponent<ButtonHoverFeedback>(); } catch { }
                }
                return;
            }

            e.Bg.sprite = tpl.Sprite;
            e.Bg.type = tpl.ImageType;
            e.Bg.pixelsPerUnitMultiplier = tpl.PpuMultiplier > 0.01f ? tpl.PpuMultiplier : 1f;
            if (tpl.Material != null) e.Bg.material = tpl.Material;
            e.Bg.color = (e.Go == _instantStartBg?.gameObject) ? new Color(0.32f, 0.72f, 0.36f, 1f) : (e.Role == 1 ? tpl.BaseColor : new Color(0.86f, 0.84f, 0.80f, 0.96f));

            e.Btn.transition = tpl.Transition;
            e.Btn.colors = tpl.Colors;
            if (tpl.Transition == Selectable.Transition.SpriteSwap) e.Btn.spriteState = tpl.SpriteState;

            if (e.FallbackOutline != null) e.FallbackOutline.enabled = false;
            if (e.FallbackShadow != null) e.FallbackShadow.enabled = false;

            if ((tpl.SfxClick != null || tpl.SfxHover != null) && e.SfxComp == null)
            {
                try
                {
                    var sfx = e.Go.AddComponent<NicksButtonSFX>();
                    sfx.button = e.Btn;
                    sfx.sfxClick = tpl.SfxClick;
                    sfx.sfxHover = tpl.SfxHover;
                    e.SfxComp = sfx;
                }
                catch { }
            }
            if (tpl.HasHoverFeedback && e.Go.GetComponent<ButtonHoverFeedback>() == null)
            {
                try { e.Go.AddComponent<ButtonHoverFeedback>(); } catch { }
            }
            e.HasNativeAsset = true;
        }

        private StyledButtonEntry StylePeakButton(GameObject go, Image bg, Color normalColor, Color highlightTint, Color pressedTint, int role)
        {
            bg.sprite = GetRoundedSprite(64, 10, ref _roundedBtnSprite);
            bg.type = Image.Type.Sliced;
            bg.color = normalColor;
            bg.raycastTarget = true;

            var outline = go.AddComponent<Outline>();
            outline.effectColor = PeakInk;
            outline.effectDistance = new Vector2(2f, -2f);

            var shadow = go.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.44f);
            shadow.effectDistance = new Vector2(0f, -3f);

            var btn = go.AddComponent<Button>();
            btn.targetGraphic = bg;
            var cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = highlightTint;
            cb.pressedColor = pressedTint;
            cb.selectedColor = Color.white;
            cb.fadeDuration = 0.08f;
            btn.colors = cb;

            var entry = new StyledButtonEntry
            {
                Go = go,
                Bg = bg,
                Btn = btn,
                FallbackOutline = outline,
                FallbackShadow = shadow,
                Role = role
            };
            _styledButtons.Add(entry);
            if (_peakTemplatesApplied) ApplyTemplateToEntry(entry);
            return entry;
        }

        private static Sprite GetRoundedSprite(int size, int radius, ref Sprite cache)
        {
            if (cache != null) return cache;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var px = new Color[size * size];
            float r = radius;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = 0f, dy = 0f;
                    if (x < r) dx = r - x - 0.5f;
                    else if (x >= size - r) dx = x - (size - r) + 0.5f;
                    if (y < r) dy = r - y - 0.5f;
                    else if (y >= size - r) dy = y - (size - r) + 0.5f;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(r - dist + 0.5f);
                    px[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(px);
            tex.Apply(false, true);
            cache = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
            return cache;
        }

        // ------------------------------------------------------------------ low-level helpers
        private GameObject CreateStretchObj(string name, Transform parent, float left = 0f, float right = 0f, float top = 0f, float bottom = 0f)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
            return go;
        }

        private GameObject CreateRect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 anchoredPos, Vector2 sizeDelta)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = sizeDelta;
            return go;
        }

        private GameObject CreateLayoutChild(string name, Transform parent, float height)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(0f, height);
            var le = go.GetComponent<LayoutElement>();
            le.preferredHeight = height;
            le.minHeight = height;
            le.flexibleHeight = 0f;
            return go;
        }

        private Text AddText(GameObject go, string text, int fontSize, FontStyle style, TextAnchor align, Color color, bool shadow)
        {
            var t = go.AddComponent<Text>();
            t.font = ResolveFont();
            t.text = text;
            t.fontSize = fontSize;
            t.fontStyle = style;
            t.alignment = align;
            t.color = color;
            t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            if (shadow)
            {
                var sh = go.AddComponent<Shadow>();
                sh.effectColor = new Color(0f, 0f, 0f, 0.78f);
                sh.effectDistance = new Vector2(2f, -2f);
            }
            return t;
        }
    }

    /// <summary>Allows dragging the F4 config window by its header bar, clamped inside the screen.</summary>
    internal sealed class UltraGenWindowDrag : MonoBehaviour, IBeginDragHandler, IDragHandler
    {
        public RectTransform Target;
        public Canvas Canvas;
        private Vector2 _offset;

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (Target == null) return;
            var parentRt = Target.parent as RectTransform;
            if (parentRt == null) return;
            Vector2 localPt;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRt, eventData.position, eventData.pressEventCamera, out localPt))
            {
                _offset = Target.anchoredPosition - localPt;
            }
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (Target == null) return;
            var parentRt = Target.parent as RectTransform;
            if (parentRt == null) return;
            Vector2 localPt;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRt, eventData.position, eventData.pressEventCamera, out localPt))
            {
                Vector2 next = localPt + _offset;
                Vector2 halfP = parentRt.rect.size * 0.5f;
                Vector2 halfT = Target.rect.size * 0.5f;
                float maxX = Mathf.Max(0f, halfP.x - halfT.x * 0.35f);
                float maxY = Mathf.Max(0f, halfP.y - halfT.y * 0.5f);
                next.x = Mathf.Clamp(next.x, -maxX, maxX);
                next.y = Mathf.Clamp(next.y, -maxY, maxY);
                Target.anchoredPosition = next;
            }
        }
    }
}
