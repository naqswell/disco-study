using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using DiscoStudy.Core;
using UnityEngine;
using UnityEngine.UI;

namespace DiscoStudy.Plugin
{
    /// <summary>
    /// The in-game study panel: a left-edge, full-height strip styled like the game's own dialogue
    /// log. The transcript reads as chat paragraphs ("KIM KITSURAGI — "Yes?""): past lines are
    /// dimmed, the newest line is bright and larger, the player's reply options are the numbered
    /// orange list underneath. Every word stays tappable and a lookup card (WordNet + LLM) opens
    /// under the replies for the word you are studying. A hotkey (H) or the HUD book button
    /// shows/hides the panel; scrolling up pauses following, the jump pill returns to the newest
    /// line. All UI is built at runtime with legacy Unity UI.
    /// </summary>
    public sealed class StudyPanelBehaviour : MonoBehaviour
    {
        // Injected MonoBehaviours need this constructor (IL2CPP).
        public StudyPanelBehaviour(IntPtr ptr)
            : base(ptr)
        {
        }

        private const float PanelWidth = 490f;
        private const float Pad = 26f;
        private const float ContentWidth = PanelWidth - (Pad * 2f);
        private const float ReplyIndent = 14f;
        private const float ReplyContentWidth = ContentWidth - ReplyIndent;

        // Transcript viewport: from just under the top edge down to the replies block (dynamic).
        private const float ViewportTopOffset = 16f;
        private const int HistoryFontSize = 22;
        private const float HistoryLineHeight = 28f;
        private const int CurrentFontSize = 26;
        private const float CurrentLineHeight = 34f;
        private const float EntryGap = 12f;
        private const float ContinuationIndent = 20f;
        private const float EntryBuffer = 40f;

        // Replies block (bottom-anchored above the card block, height measured from the options).
        private const float RepliesBottom = 352f;
        private const float RepliesBottomNoCard = 64f;
        private const float HudBottomOffset = 292f;
        private const float RepliesGap = 10f;
        private const int ReplyFontSize = 23;
        private const float ReplyLineHeight = 30f;

        // Card block (shown when a word or sentence is selected; position is computed in layout).
        private const float CardLogGap = 26f;
        private const float CardFadeHeight = 30f;
        private const float CardFullPanelBelow = 240f;

        private const int MaxSensesShown = 2;
        private const int PollIntervalFrames = 10;
        private const float FollowBottomThreshold = 24f;
        // HUD book button: mimics the game's bottom-right HUD strip. The strip piece extends the
        // game's strip to the left. The constants are relative to the GameView rect (the game's
        // rendered viewport, which excludes the letterbox bars), so they hold on every aspect
        // ratio: the game's strip sits flush on the view's bottom edge (0..82 units), the piece
        // spans -800..-700 units from the view's right edge, and the icon slot pitch is ~111
        // units (icon centre -739 / 40 units, 60-unit glyph, 16-unit underline).
        private const float HudStripLeft = 800f;
        private const float HudStripRight = 700f;
        private const float HudStripBottom = 0f;
        private const float HudStripTop = 82f;
        private const float HudIconCenterRight = 739f;
        private const float HudIconCenterBottom = 40f;
        private const float HudIconSize = 60f;
        private static readonly Color HudIconColor = new Color(0.584f, 0.545f, 0.498f, 1f);
        private static readonly Color HudIconHoverColor = new Color(0.78f, 0.74f, 0.67f, 1f);

        // Colours sampled from the game's own log panel: near-black #0E0E0E, white #F5F4F1 for
        // the current line and reply numerals, #94341A for reply text.
        // The game's log panel is a dark translucent overlay (world and snowflakes show through
        // faintly); ~68% opacity over a near-black tint reproduces it.
        private static readonly Color PanelColor = new Color(0.035f, 0.035f, 0.04f, 0.78f);
        private static readonly Color TextColor = new Color(0.96f, 0.95f, 0.93f, 1f);
        private static readonly Color CurrentTextColor = new Color(0.97f, 0.96f, 0.94f, 1f);
        private static readonly Color HistoryColor = new Color(0.56f, 0.56f, 0.55f, 1f);
        private static readonly Color DimColor = new Color(0.48f, 0.48f, 0.48f, 1f);
        private static readonly Color GoldColor = new Color(0.91f, 0.77f, 0.42f, 1f);
        private static readonly Color HighlightColor = new Color(1f, 0.85f, 0.47f, 1f);
        private static readonly Color ReplyOrange = new Color(0.58f, 0.204f, 0.102f, 1f);
        private static readonly Color PillColor = new Color(0.082f, 0.106f, 0.133f, 0.98f);
        private static readonly Color DividerColor = new Color(0.12f, 0.12f, 0.13f, 1f);
        private static readonly Color ScrollTrackColor = new Color(0.15f, 0.15f, 0.16f, 1f);

        // Card (gloss-reader style): chips, section labels, quoted line with a blue bar.
        private static readonly Color QuoteBarColor = new Color(0.30f, 0.49f, 0.94f, 1f);
        private static readonly Color QuoteTextColor = new Color(0.92f, 0.93f, 0.95f, 1f);
        private static readonly Color SectionLabelColor = new Color(0.62f, 0.65f, 0.70f, 1f);
        private static readonly Color AiAccentColor = new Color(0.78f, 0.49f, 1f, 1f);
        private static readonly Color ChipBgColor = new Color(0.15f, 0.17f, 0.20f, 1f);
        private static readonly Color ChipFgColor = new Color(0.86f, 0.88f, 0.91f, 1f);
        private static readonly Color MutedChipBgColor = new Color(0.11f, 0.125f, 0.15f, 1f);
        private static readonly Color BodyTextColor = new Color(0.94f, 0.94f, 0.93f, 1f);
        private static readonly Color SoftTextColor = new Color(0.62f, 0.65f, 0.69f, 1f);

        private struct Chip
        {
            public RectTransform Rect;
            public Text Label;
            public string Word;
            public DialogueLine Line;

            /// <summary>Transcript entry Seq for history chips; 0 for reply-option chips.</summary>
            public int Seq;

            /// <summary>Span of the word inside its line text (for drag-selecting a phrase).</summary>
            public int Start;

            public int End;
        }

        // Filled once by Plugin.Load before the first frame.
        internal static KeyCode ToggleKey = KeyCode.H;

        /// <summary>Keep the panel visible on the left from startup and follow the dialogue live.</summary>
        internal static bool Docked = true;
        internal static StudyDependencies? Dependencies;

        private readonly List<Chip> _chips = new List<Chip>();          // reply-option chips
        private readonly List<GameObject> _chipObjects = new List<GameObject>();
        private readonly List<Chip> _tChips = new List<Chip>();         // transcript chips
        private readonly List<GameObject> _tObjects = new List<GameObject>();
        private readonly ConcurrentQueue<Action> _pending = new ConcurrentQueue<Action>();
        private readonly Dictionary<string, float> _tokenWidths = new Dictionary<string, float>();

        private static GameObject? _canvas;
        private StudyStore? _store;
        private IDisposable? _stateSubscription;
        private IDisposable? _labelSubscription;
        private int _mainThreadId;
        private GameObject? _root;
        private RectTransform? _panelRect;
        private Font? _font;
        private bool _serifFont;
        private RectTransform? _viewportRect;
        private RectTransform? _contentRect;
        private Text? _measureText;
        private Text? _placeholderText;
        private RectTransform? _repliesArea;
        private Text? _repliesPlaceholderText;
        private GameObject? _cardDividerGo;
        private bool _cardVisible;
        private float _repliesHeight = 28f;
        private float _viewportTop = ViewportTopOffset;
        private float _cardHeight;
        private RectTransform? _cardRoot;
        private RectTransform? _cardViewportRect;
        private RectTransform? _cardContent;
        private GameObject? _cardMoreGo;
        private RectTransform? _cardMoreRect;
        private Image? _cardFade;
        private RectTransform? _cardCloseRect;
        private Image? _cardCloseBg;
        private RectTransform? _sentenceBtnRect;
        private Image? _sentenceBtnBg;
        private Text? _sentenceBtnText;
        private bool _sentenceBtnHover;
        private string _sentenceBtnLabel = string.Empty;
        private GameObject? _cardTrackGo;
        private RectTransform? _cardTrackRect;
        private RectTransform? _cardThumbRect;
        private int _renderedCardLookup = -1;
        private float _cardContentHeight;
        private float _cardScroll;
        private readonly List<GameObject> _cardObjects = new List<GameObject>();
        private Sprite? _roundedSprite;
        private StudyCard? _renderedCard;
        private bool _renderedCardEarlier;
        private GameObject? _pillGo;
        private RectTransform? _pillRect;
        private Text? _pillText;
        private RectTransform? _scrollTrackRect;
        private RectTransform? _scrollThumbRect;
        private GameObject? _scrollTrackGo;

        private RectTransform? _hudButtonRect;
        private GameObject? _hudButtonGo;
        private Image? _hudIcon;
        private Image? _hudUnderline;
        private bool _hudHovered;
        private bool _hudButtonVisible = true;
        private bool _cardCoversReplies;
        private RectTransform? _viewRect;
        private int _vpX = -1;
        private int _vpY = -1;
        private int _vpW = -1;
        private int _vpH = -1;
        private float _vpScale = -1f;
        private bool _viewportChanged;

        private bool _built;
        private int _hovered = -1;
        private int _tHovered = -1;
        private int _dragList = -1;
        private int _dragAnchor = -1;
        private int _dragCurrent = -1;
        private struct CardActionButton
        {
            public RectTransform Rect;
            public Image Background;
            public Color Normal;
            public Color Hover;
            public Action OnClick;
        }

        private readonly List<CardActionButton> _cardButtons = new List<CardActionButton>();
        private int _cardButtonHover = -1;
        private float _pillWidth = 150f;
        private bool _pillHovered;
        private int _pollCounter;
        private IReadOnlyList<DialogueLine>? _renderedOptions;
        private IReadOnlyList<TranscriptEntry>? _renderedTranscript;
        private bool _transcriptDirty = true;
        private float _scrollPos;
        private float _maxScroll;
        private int _errorCount;
        private bool _updateLogged;
        private bool _wasConversationActive;

        private void Awake()
        {
            try
            {
                _mainThreadId = Thread.CurrentThread.ManagedThreadId;
                Build();

                if (Dependencies == null)
                {
                    Plugin.Logger.LogError("Study panel dependencies were not initialised");
                    return;
                }

                _store = new StudyStore(Dependencies, Post);
                _stateSubscription = _store.Observe(Render);
                _labelSubscription = _store.ObserveLabels(label => Plugin.Logger.LogInfo(label.Message));

                // The panel is not opened here: UpdateAutoVisibility shows it only while a
                // conversation is active (never in the main menu, pause or world view).
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Study panel build failed: " + e);
            }
        }

        private void OnDestroy()
        {
            _stateSubscription?.Dispose();
            _labelSubscription?.Dispose();
            _store?.Dispose();
        }

        private void Update()
        {
            try
            {
                ProcessPending();

                if (++_pollCounter >= PollIntervalFrames)
                {
                    _pollCounter = 0;
                    DialogueCapture.PollOptions();
                    SyncCapture();
                    UpdateAutoVisibility();
                    UpdateHudVisibility();
                    UpdateGameViewport();
                }

                if (!_built)
                {
                    return;
                }

                if (_root == null)
                {
                    // The scene teardown took our UI with it (Unity destroys non-persistent objects).
                    // History is per conversation, in memory: forget it and rebuild fresh.
                    Plugin.Logger.LogInfo("Study panel UI was lost; rebuilding");
                    DialogueCapture.ResetTranscript();
                    _built = false;
                    _renderedOptions = null;
                    _renderedTranscript = null;
                    _renderedCard = null;
                    _transcriptDirty = true;
                    _tokenWidths.Clear();
                    Build();
                    if (_store != null)
                    {
                        Render(_store.State);
                    }
                }

                if (!_updateLogged)
                {
                    _updateLogged = true;
                    Plugin.Logger.LogInfo("Study panel update loop is running");
                }

                if (_store == null)
                {
                    return;
                }

                if (_viewportChanged)
                {
                    // A resolution / fullscreen / letterbox change resizes the panel behind the
                    // store's back: re-render now so replies, card bounds, pill and footer follow.
                    _viewportChanged = false;
                    if (_store.State.IsOpen)
                    {
                        Render(_store.State);
                    }
                }

                UpdateHudButton();

                if (Input.GetKeyDown(ToggleKey))
                {
                    Plugin.Logger.LogInfo("Study hotkey pressed (" + ToggleKey + ")");
                    if (_store.State.IsOpen)
                    {
                        _store.Dispatch(StudyIntent.Close.Instance);
                    }
                    else
                    {
                        OpenPanel();
                    }
                }

                if (!_store.State.IsOpen)
                {
                    return;
                }

                // Esc belongs to the game (it opens the pause menu). Backspace closes the card
                // first, then hides the panel.
                if (Input.GetKeyDown(KeyCode.Backspace))
                {
                    if (_store.State.Card != null)
                    {
                        _store.Dispatch(StudyIntent.DismissCard.Instance);
                    }
                    else
                    {
                        _store.Dispatch(StudyIntent.Close.Instance);
                    }

                    return;
                }

                UpdatePointerAndKeys();
            }
            catch (Exception e)
            {
                if (_errorCount++ < 5)
                {
                    Plugin.Logger.LogError("Study panel update failed: " + e);
                }
            }
        }

        /// <summary>
        /// Keeps the View rect equal to the game's rendered viewport (the HUD canvas pixelRect, or
        /// the main camera's pixelRect). Equal to the full screen unless the game letterboxes the
        /// picture for the current aspect ratio (4:3 and other unsupported ratios).
        /// </summary>
        private void UpdateGameViewport()
        {
            if (_viewRect == null || _canvas == null)
            {
                return;
            }

            var myCanvas = _canvas.GetComponent<Canvas>();
            var scale = myCanvas != null ? myCanvas.scaleFactor : 1f;
            if (scale <= 0.0001f)
            {
                return;
            }

            var screenW = (float)Screen.width;
            var screenH = (float)Screen.height;
            var x = 0f;
            var y = 0f;
            var w = screenW;
            var h = screenH;
            var src = "screen";
            try
            {
                // The game letterboxes the picture on unsupported aspect ratios (4:3 and taller):
                // the world camera then has a pixelRect smaller than the window. Use it when it is
                // a sane on-screen rect (not a render texture, not degenerate, not tiny).
                var cam = Camera.main;
                var ok = false;
                if (cam != null && cam.enabled && cam.targetTexture == null)
                {
                    var cr = cam.pixelRect;
                    ok = cr.width > 1f && cr.height > 1f &&
                         cr.x >= -1f && cr.y >= -1f &&
                         cr.x + cr.width <= screenW + 2f && cr.y + cr.height <= screenH + 2f &&
                         cr.width * cr.height >= 0.25f * screenW * screenH;
                    if (ok)
                    {
                        x = cr.x;
                        y = cr.y;
                        w = cr.width;
                        h = cr.height;
                        src = "maincam " + cam.name;
                    }
                }

                if (!ok)
                {
                    // Fallback: the game HUD canvas, but only when it is camera/overlay-rendered
                    // through a viewport (a ScreenSpaceOverlay canvas pixelRect is always the
                    // whole screen and tells us nothing about letterboxing).
                    var menu = HudMenuController.Current;
                    var menuGo = menu != null ? menu.gameObject : null;
                    var gameCanvas = menuGo != null ? menuGo.GetComponentInParent<Canvas>() : null;
                    if (gameCanvas != null && gameCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
                    {
                        var pr = gameCanvas.pixelRect;
                        if (pr.width > 1f && pr.height > 1f &&
                            pr.x >= -1f && pr.y >= -1f &&
                            pr.x + pr.width <= screenW + 2f && pr.y + pr.height <= screenH + 2f)
                        {
                            x = pr.x;
                            y = pr.y;
                            w = pr.width;
                            h = pr.height;
                            src = "canvas";
                        }
                    }
                }
            }
            catch (Exception)
            {
                // fall back to the full screen
            }

            var ix = Mathf.RoundToInt(x);
            var iy = Mathf.RoundToInt(y);
            var iw = Mathf.RoundToInt(w);
            var ih = Mathf.RoundToInt(h);
            if (ix == _vpX && iy == _vpY && iw == _vpW && ih == _vpH && Mathf.Abs(scale - _vpScale) < 0.0005f)
            {
                return;
            }

            _vpX = ix;
            _vpY = iy;
            _vpW = iw;
            _vpH = ih;
            _vpScale = scale;
            _viewRect.anchoredPosition = new Vector2(ix / scale, iy / scale);
            _viewRect.sizeDelta = new Vector2(iw / scale, ih / scale);
            _transcriptDirty = true;
            _viewportChanged = true;
            Plugin.Logger.LogInfo($"Game viewport: {iw}x{ih} at ({ix},{iy}) scale={scale:F3} on {Screen.width}x{Screen.height} [{src}]");
        }

        /// <summary>
        /// True while the game's own HUD icon strip is on screen (in the world, in dialogue, in the
        /// character sheet). False in the main menu, loading screens, pause menu and other pages
        /// that hide the strip. HudMenuController stays active for the strip in the character sheet
        /// views while HudController goes inactive, so the menu controller is the right signal.
        /// </summary>
        private static bool IsGameHudMenuVisible()
        {
            try
            {
                var menu = HudMenuController.Current;
                if (menu == null)
                {
                    return false;
                }

                var go = menu.gameObject;
                if (go == null || !go.activeInHierarchy)
                {
                    return false;
                }

                var cg = menu.canvasGroup;
                return cg == null || cg.alpha > 0.05f;
            }
            catch (Exception)
            {
                // If the game API ever fails, keep the button available rather than losing it.
                return true;
            }
        }

        /// <summary>Shows the HUD book button only while the game's HUD strip is visible.</summary>
        private void UpdateHudVisibility()
        {
            if (_hudButtonGo == null)
            {
                return;
            }

            var visible = IsGameHudMenuVisible();
            if (visible != _hudButtonVisible)
            {
                _hudButtonVisible = visible;
                _hudButtonGo.SetActive(visible);
                _hudHovered = false;
                Plugin.Logger.LogInfo(visible ? "Game HUD visible: showing study HUD button" : "Game HUD hidden: hiding study HUD button");
                RefreshHudVisuals(_store != null && _store.State.IsOpen);
            }
        }

        private void ProcessPending()
        {
            while (_pending.TryDequeue(out var action))
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    Plugin.Logger.LogWarning("Study panel callback failed: " + e.Message);
                }
            }
        }

        /// <summary>
        /// Store callback scheduler: runs inline on the Unity main thread and queues everything
        /// posted from background threads for the next Update.
        /// </summary>
        private void Post(Action action)
        {
            if (Thread.CurrentThread.ManagedThreadId == _mainThreadId)
            {
                action();
            }
            else
            {
                _pending.Enqueue(action);
            }
        }

        // ------------------------------------------------------------------ build UI

        private void Build()
        {
            if (_built)
            {
                return;
            }

            _font = CreateFont();

            if (_canvas != null)
            {
                try
                {
                    UnityEngine.Object.Destroy(_canvas);
                }
                catch (Exception)
                {
                    // old canvas already gone
                }
            }

            _tokenWidths.Clear();
            _vpX = -1;
            _vpY = -1;
            _vpW = -1;
            _vpH = -1;
            _vpScale = -1f;

            var canvasGo = new GameObject("DiscoStudyCanvas");
            UnityEngine.Object.DontDestroyOnLoad(canvasGo);
            _canvas = canvasGo;
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            // Match the game's own HUD canvas, which scales with the screen WIDTH (reference
            // 1920x1200, match 0: scale = pixelWidth / 1920) regardless of aspect ratio. Our
            // reference width 1785.6 = 1920 / 1.0754 keeps the current on-screen sizes at the
            // measured 2940x1912 display and scales every panel / HUD constant by the same ratio
            // as the game's HUD on other resolutions and aspect ratios (16:9, 16:10, 21:9, 4:3).
            scaler.referenceResolution = new Vector2(1785.6f, 1080f);
            scaler.matchWidthOrHeight = 0f;
            canvasGo.AddComponent<GraphicRaycaster>();

            // "GameView": the rectangle the game actually renders into. Normally the whole screen,
            // but on aspect ratios the game does not support it letterboxes the 3D view (e.g. 4:3
            // gets black bars top/bottom); the game's own HUD canvas reports that viewport as its
            // pixelRect. All our UI is anchored inside this rect, so it follows the letterboxed
            // view instead of drawing into the black bars. UpdateGameViewport keeps it in sync.
            var viewGo = new GameObject("GameView");
            var viewRect = viewGo.AddComponent<RectTransform>();
            viewRect.SetParent(canvasGo.transform, false);
            viewRect.anchorMin = new Vector2(0f, 0f);
            viewRect.anchorMax = new Vector2(0f, 0f);
            viewRect.pivot = new Vector2(0f, 0f);
            viewRect.anchoredPosition = Vector2.zero;
            viewRect.sizeDelta = new Vector2(1785.6f, 1080f);
            _viewRect = viewRect;

            // Transparent container without a full-screen blocker, so the game stays playable
            // beside the panel. The panel strip itself is the only raycast target.
            var rootGo = new GameObject("Root");
            var container = rootGo.AddComponent<Image>();
            container.color = new Color(0f, 0f, 0f, 0f);
            container.raycastTarget = false;
            var rootRect = container.rectTransform;
            rootRect.SetParent(viewRect, false);
            rootRect.anchorMin = new Vector2(0f, 0f);
            rootRect.anchorMax = new Vector2(1f, 1f);
            rootRect.offsetMin = new Vector2(0f, 0f);
            rootRect.offsetMax = new Vector2(0f, 0f);
            _root = rootGo;

            // Panel: a full-height strip flush with the left screen edge, like the game's own
            // dialogue log strip on the right.
            var panelGo = new GameObject("Panel");
            var panelImage = panelGo.AddComponent<Image>();
            panelImage.color = PanelColor;
            panelImage.raycastTarget = true;
            var panel = panelImage.rectTransform;
            panel.SetParent(rootRect, false);
            // The strip stops above the game's bottom-left HUD (hero portraits, health and
            // morale), so it never covers them.
            panel.anchorMin = new Vector2(0f, 0f);
            panel.anchorMax = new Vector2(0f, 1f);
            panel.pivot = new Vector2(0f, 0.5f);
            panel.anchoredPosition = new Vector2(0f, HudBottomOffset * 0.5f);
            panel.sizeDelta = new Vector2(PanelWidth, -HudBottomOffset);
            _panelRect = panel;

            StylePanelBackground(panelImage, panel);

            // Thin edge line on the panel's right border.
            var edgeGo = new GameObject("Edge");
            var edge = edgeGo.AddComponent<Image>();
            edge.color = DividerColor;
            edge.raycastTarget = false;
            var edgeRect = edge.rectTransform;
            edgeRect.SetParent(panel, false);
            edgeRect.anchorMin = new Vector2(1f, 0f);
            edgeRect.anchorMax = new Vector2(1f, 1f);
            edgeRect.pivot = new Vector2(1f, 0.5f);
            edgeRect.anchoredPosition = new Vector2(0f, 0f);
            edgeRect.sizeDelta = new Vector2(1f, 0f);

            // Transcript viewport: flexible height from ViewportTopOffset down to ViewportBottomOffset.
            var viewportGo = new GameObject("Viewport");
            var viewportImage = viewportGo.AddComponent<Image>();
            viewportImage.color = new Color(0f, 0f, 0f, 0f);
            viewportImage.raycastTarget = false;
            viewportGo.AddComponent<RectMask2D>();
            _viewportRect = viewportImage.rectTransform;
            _viewportRect.SetParent(panel, false);
            _viewportRect.anchorMin = new Vector2(0f, 0f);
            _viewportRect.anchorMax = new Vector2(0f, 1f);
            _viewportRect.pivot = new Vector2(0f, 1f);
            _viewportRect.offsetMin = new Vector2(Pad, RepliesBottom + 28f + RepliesGap);
            _viewportRect.offsetMax = new Vector2(Pad + ContentWidth, -ViewportTopOffset);

            var contentGo = new GameObject("Content");
            var contentImage = contentGo.AddComponent<Image>();
            contentImage.color = new Color(0f, 0f, 0f, 0f);
            contentImage.raycastTarget = false;
            _contentRect = contentImage.rectTransform;
            _contentRect.SetParent(_viewportRect, false);
            TopLeft(_contentRect, 0f, 0f, ContentWidth, 1f);

            _measureText = CreateText(_contentRect, "Measure", HistoryFontSize, new Color(0f, 0f, 0f, 0f), FontStyle.Normal, TextAnchor.UpperLeft);
            _measureText.horizontalOverflow = HorizontalWrapMode.Overflow;
            TopLeft(_measureText.rectTransform, 0f, 0f, ContentWidth, 1f);

            _placeholderText = CreateText(_viewportRect, "Placeholder", 20, DimColor, FontStyle.Normal, TextAnchor.UpperLeft);
            TopLeft(_placeholderText.rectTransform, 0f, 4f, ContentWidth - 10f, 80f);
            _placeholderText.text = "No dialogue yet — lines appear here as they are spoken.";

            // Thin scroll indicator on the viewport's right edge (like the game's log).
            var trackGo = new GameObject("ScrollTrack");
            var track = trackGo.AddComponent<Image>();
            track.color = ScrollTrackColor;
            track.raycastTarget = false;
            _scrollTrackRect = track.rectTransform;
            _scrollTrackRect.SetParent(_viewportRect, false);
            _scrollTrackRect.anchorMin = new Vector2(0f, 0f);
            _scrollTrackRect.anchorMax = new Vector2(0f, 1f);
            _scrollTrackRect.pivot = new Vector2(0f, 0.5f);
            _scrollTrackRect.anchoredPosition = new Vector2(ContentWidth - 1f, -26f);
            _scrollTrackRect.sizeDelta = new Vector2(1f, -52f);
            _scrollTrackGo = trackGo;

            var thumbGo = new GameObject("ScrollThumb");
            var thumb = thumbGo.AddComponent<Image>();
            thumb.color = TextColor;
            thumb.raycastTarget = false;
            _scrollThumbRect = thumb.rectTransform;
            _scrollThumbRect.SetParent(_scrollTrackRect, false);
            _scrollThumbRect.anchorMin = new Vector2(0.5f, 1f);
            _scrollThumbRect.anchorMax = new Vector2(0.5f, 1f);
            _scrollThumbRect.pivot = new Vector2(0.5f, 1f);
            _scrollThumbRect.anchoredPosition = new Vector2(0f, 0f);
            _scrollThumbRect.sizeDelta = new Vector2(5f, 18f);

            // Replies block, pinned near the bottom of the panel (bottom-anchored).
            _repliesArea = CreateArea(panel, "RepliesArea", Pad + ReplyIndent, RepliesBottom, ReplyContentWidth, 28f, bottom: true);

            _repliesPlaceholderText = CreateText(_repliesArea, "RepliesPlaceholder", 18, DimColor, FontStyle.Normal, TextAnchor.UpperLeft);
            TopLeft(_repliesPlaceholderText.rectTransform, 0f, 4f, ContentWidth, 40f);
            _repliesPlaceholderText.text = "No reply choices on screen.";

            // Footer control: a mouse-first "Sentence card" button in the free strip under the
            // replies (the S key is only a shortcut). It opens the sentence card for the focused
            // line / newest line, and cycles sentences ("Next sentence 2/3 ›") while one is open.
            var sentenceBtnGo = new GameObject("SentenceButton");
            var sentenceBtnBg = sentenceBtnGo.AddComponent<Image>();
            sentenceBtnBg.sprite = RoundedSprite();
            sentenceBtnBg.type = Image.Type.Sliced;
            sentenceBtnBg.color = new Color(0.11f, 0.13f, 0.17f, 0.92f);
            sentenceBtnBg.raycastTarget = true;
            var sentenceBtnRect = sentenceBtnBg.rectTransform;
            sentenceBtnRect.SetParent(panel, false);
            BottomLeft(sentenceBtnRect, Pad, 18f, 150f, 26f);
            _sentenceBtnRect = sentenceBtnRect;
            _sentenceBtnBg = sentenceBtnBg;

            var sentenceBtnText = CreateText(sentenceBtnRect, "SentenceButtonText", 13, GoldColor, FontStyle.Bold, TextAnchor.MiddleCenter);
            sentenceBtnText.horizontalOverflow = HorizontalWrapMode.Overflow;
            sentenceBtnText.text = "✦ Sentence card";
            var sentenceBtnTextRect = sentenceBtnText.rectTransform;
            sentenceBtnTextRect.anchorMin = new Vector2(0f, 0f);
            sentenceBtnTextRect.anchorMax = new Vector2(1f, 1f);
            sentenceBtnTextRect.offsetMin = new Vector2(0f, 0f);
            sentenceBtnTextRect.offsetMax = new Vector2(0f, 0f);
            _sentenceBtnText = sentenceBtnText;
            var initialLabel = "✦ Sentence card";
            _sentenceBtnLabel = initialLabel;
            sentenceBtnRect.sizeDelta = new Vector2(sentenceBtnText.preferredWidth + 26f, 26f);

            // Card block, under the replies, kept compact so the transcript stays the star.
            var dividerGo = new GameObject("Divider");
            var divider = dividerGo.AddComponent<Image>();
            divider.color = DividerColor;
            divider.raycastTarget = false;
            var dividerRect = divider.rectTransform;
            dividerRect.SetParent(panel, false);
            TopLeft(dividerRect, 0f, 0f, PanelWidth, 1f);
            dividerGo.SetActive(false);
            _cardDividerGo = dividerGo;

            // Card root: all card content (word heading, quote, AI block, dictionary, synonyms)
            // is rebuilt inside it and positioned right above the log block.
            var cardRootGo = new GameObject("CardRoot");
            var cardRootImage = cardRootGo.AddComponent<Image>();
            cardRootImage.color = new Color(0f, 0f, 0f, 0f);
            cardRootImage.raycastTarget = false;
            _cardRoot = cardRootImage.rectTransform;
            _cardRoot.SetParent(panel, false);
            _cardRoot.anchorMin = new Vector2(0f, 0f);
            _cardRoot.anchorMax = new Vector2(0f, 0f);
            _cardRoot.pivot = new Vector2(0f, 1f);
            _cardRoot.anchoredPosition = new Vector2(Pad, 0f);
            _cardRoot.sizeDelta = new Vector2(ContentWidth, 1f);

            // Dark backdrop behind the card so the text never sits directly on the noisy strip.
            var backdropGo = new GameObject("CardBackdrop");
            var backdrop = backdropGo.AddComponent<Image>();
            backdrop.sprite = RoundedSprite();
            backdrop.type = Image.Type.Sliced;
            backdrop.color = new Color(0.040f, 0.045f, 0.055f, 0.62f);
            backdrop.raycastTarget = false;
            var backdropRect = backdrop.rectTransform;
            backdropRect.SetParent(_cardRoot, false);
            backdropRect.anchorMin = new Vector2(0f, 0f);
            backdropRect.anchorMax = new Vector2(1f, 1f);
            backdropRect.offsetMin = new Vector2(-14f, -10f);
            backdropRect.offsetMax = new Vector2(14f, 9f);

            // Masked card viewport + content: a card taller than the space above the replies is
            // clipped and scrolls (wheel / arrows) instead of covering the replies or the HUD.
            var cardViewportGo = new GameObject("CardViewport");
            var cardViewportImage = cardViewportGo.AddComponent<Image>();
            cardViewportImage.color = new Color(0f, 0f, 0f, 0f);
            cardViewportImage.raycastTarget = false;
            cardViewportGo.AddComponent<RectMask2D>();
            var cardViewport = cardViewportImage.rectTransform;
            cardViewport.SetParent(_cardRoot, false);
            cardViewport.anchorMin = new Vector2(0f, 1f);
            cardViewport.anchorMax = new Vector2(1f, 1f);
            cardViewport.pivot = new Vector2(0f, 1f);
            cardViewport.anchoredPosition = new Vector2(0f, 0f);
            cardViewport.sizeDelta = new Vector2(0f, 1f);
            _cardViewportRect = cardViewport;

            var cardContentGo = new GameObject("CardContent");
            var cardContentImage = cardContentGo.AddComponent<Image>();
            cardContentImage.color = new Color(0f, 0f, 0f, 0f);
            cardContentImage.raycastTarget = false;
            var cardContent = cardContentImage.rectTransform;
            cardContent.SetParent(cardViewport, false);
            cardContent.anchorMin = new Vector2(0f, 1f);
            cardContent.anchorMax = new Vector2(0f, 1f);
            cardContent.pivot = new Vector2(0f, 1f);
            cardContent.anchoredPosition = new Vector2(0f, 0f);
            cardContent.sizeDelta = new Vector2(ContentWidth, 1f);
            _cardContent = cardContent;

            // "more" cue shown at the card's bottom-right corner while it has clipped content below.
            var moreGo = new GameObject("CardMore");
            var moreBg = moreGo.AddComponent<Image>();
            moreBg.sprite = RoundedSprite();
            moreBg.type = Image.Type.Sliced;
            moreBg.color = new Color(0.07f, 0.085f, 0.105f, 0.96f);
            moreBg.raycastTarget = false;
            var moreRect = moreBg.rectTransform;
            moreRect.SetParent(_cardRoot, false);
            moreRect.anchorMin = new Vector2(1f, 0f);
            moreRect.anchorMax = new Vector2(1f, 0f);
            moreRect.pivot = new Vector2(1f, 0f);
            moreRect.anchoredPosition = new Vector2(-4f, 4f);
            moreRect.sizeDelta = new Vector2(74f, 22f);
            var moreText = CreateText(moreRect, "MoreText", 12, GoldColor, FontStyle.Bold, TextAnchor.MiddleCenter);
            moreText.horizontalOverflow = HorizontalWrapMode.Overflow;
            moreText.text = "▾ more";
            var moreTextRect = moreText.rectTransform;
            moreTextRect.anchorMin = new Vector2(0f, 0f);
            moreTextRect.anchorMax = new Vector2(1f, 1f);
            moreTextRect.offsetMin = new Vector2(0f, 0f);
            moreTextRect.offsetMax = new Vector2(0f, 0f);
            moreGo.SetActive(false);
            _cardMoreGo = moreGo;
            _cardMoreRect = moreRect;

            // Bottom fade: clipped card text fades into the backdrop instead of being cut mid-letter.
            var fadeGo = new GameObject("CardFade");
            var fade = fadeGo.AddComponent<Image>();
            fade.sprite = BuildFadeSprite();
            fade.type = Image.Type.Simple;
            fade.color = new Color(0.040f, 0.045f, 0.055f, 0.97f);
            fade.raycastTarget = false;
            var fadeRect = fade.rectTransform;
            fadeRect.SetParent(_cardRoot, false);
            fadeRect.anchorMin = new Vector2(0f, 1f);
            fadeRect.anchorMax = new Vector2(1f, 1f);
            fadeRect.pivot = new Vector2(0.5f, 1f);
            fadeRect.sizeDelta = new Vector2(16f, CardFadeHeight);
            fadeRect.anchoredPosition = new Vector2(0f, -CardFadeHeight);
            fadeGo.SetActive(false);
            _cardFade = fade;

            // Slim card scrollbar at the backdrop's right edge, shown only when the card scrolls.
            var cardTrackGo = new GameObject("CardTrack");
            var cardTrack = cardTrackGo.AddComponent<Image>();
            cardTrack.sprite = RoundedSprite();
            cardTrack.type = Image.Type.Sliced;
            cardTrack.color = new Color(0.35f, 0.36f, 0.37f, 0.55f);
            cardTrack.raycastTarget = false;
            var cardTrackRect = cardTrack.rectTransform;
            cardTrackRect.SetParent(_cardRoot, false);
            cardTrackRect.anchorMin = new Vector2(1f, 1f);
            cardTrackRect.anchorMax = new Vector2(1f, 1f);
            cardTrackRect.pivot = new Vector2(0.5f, 1f);
            cardTrackRect.anchoredPosition = new Vector2(7f, -4f);
            cardTrackRect.sizeDelta = new Vector2(2.5f, 1f);
            cardTrackGo.SetActive(false);
            _cardTrackGo = cardTrackGo;
            _cardTrackRect = cardTrackRect;

            var cardThumbGo = new GameObject("CardThumb");
            var cardThumb = cardThumbGo.AddComponent<Image>();
            cardThumb.sprite = RoundedSprite();
            cardThumb.type = Image.Type.Sliced;
            cardThumb.color = new Color(0.94f, 0.93f, 0.91f, 0.92f);
            cardThumb.raycastTarget = false;
            var cardThumbRect = cardThumb.rectTransform;
            cardThumbRect.SetParent(_cardRoot, false);
            cardThumbRect.anchorMin = new Vector2(1f, 1f);
            cardThumbRect.anchorMax = new Vector2(1f, 1f);
            cardThumbRect.pivot = new Vector2(0.5f, 1f);
            cardThumbRect.anchoredPosition = new Vector2(7f, -4f);
            cardThumbRect.sizeDelta = new Vector2(5f, 24f);
            cardThumbGo.SetActive(false);
            _cardThumbRect = cardThumbRect;

            // Mouse-first close control on the card (top-right, outside the scrolling viewport).
            var closeGo = new GameObject("CardClose");
            var closeBg = closeGo.AddComponent<Image>();
            closeBg.sprite = RoundedSprite();
            closeBg.type = Image.Type.Sliced;
            closeBg.color = new Color(0.13f, 0.15f, 0.19f, 0.92f);
            closeBg.raycastTarget = true;
            var closeRect = closeBg.rectTransform;
            closeRect.SetParent(_cardRoot, false);
            closeRect.anchorMin = new Vector2(1f, 1f);
            closeRect.anchorMax = new Vector2(1f, 1f);
            closeRect.pivot = new Vector2(1f, 1f);
            closeRect.anchoredPosition = new Vector2(-2f, -2f);
            closeRect.sizeDelta = new Vector2(24f, 24f);
            _cardCloseRect = closeRect;
            _cardCloseBg = closeBg;
            // keep the close button above the fade/cue/scrollbar
            closeGo.transform.SetAsLastSibling();
            var closeText = CreateText(closeRect, "CloseText", 16, SoftTextColor, FontStyle.Bold, TextAnchor.MiddleCenter);
            closeText.horizontalOverflow = HorizontalWrapMode.Overflow;
            closeText.text = "×";
            var closeTextRect = closeText.rectTransform;
            closeTextRect.anchorMin = new Vector2(0f, 0f);
            closeTextRect.anchorMax = new Vector2(1f, 1f);
            closeTextRect.offsetMin = new Vector2(0f, 0f);
            closeTextRect.offsetMax = new Vector2(0f, 0f);

            cardRootGo.SetActive(false);

            // The divider is created before the card root; draw it above the card backdrop.
            dividerRect.SetAsLastSibling();

            BuildJumpPill(_viewportRect);

            BuildHudButton(viewRect);

            UpdateGameViewport();
            ApplyBottomLayout();

            _root.SetActive(false);
            _built = true;
            Plugin.Logger.LogInfo("Study panel UI built (hotkey " + ToggleKey + ")");
        }

        private void BuildJumpPill(Transform viewport)
        {
            var go = new GameObject("JumpPill");
            var border = go.AddComponent<Image>();
            border.sprite = RoundedSprite();
            border.type = Image.Type.Sliced;
            border.color = new Color(0.91f, 0.77f, 0.42f, 0.85f);
            border.raycastTarget = true;
            var rect = border.rectTransform;
            rect.SetParent(_panelRect != null ? (Transform)_panelRect : viewport, false);
            TopLeft(rect, PanelWidth - Pad - 150f, 0f, 150f, 30f);
            _pillGo = go;
            _pillRect = rect;

            var innerGo = new GameObject("Fill");
            var inner = innerGo.AddComponent<Image>();
            inner.sprite = RoundedSprite();
            inner.type = Image.Type.Sliced;
            inner.color = new Color(0.07f, 0.085f, 0.105f, 0.97f);
            inner.raycastTarget = false;
            var innerRect = inner.rectTransform;
            innerRect.SetParent(rect, false);
            innerRect.anchorMin = new Vector2(0f, 0f);
            innerRect.anchorMax = new Vector2(1f, 1f);
            innerRect.offsetMin = new Vector2(1.5f, 1.5f);
            innerRect.offsetMax = new Vector2(-1.5f, -1.5f);

            _pillText = CreateText(rect, "PillText", 13, GoldColor, FontStyle.Bold, TextAnchor.MiddleCenter);
            _pillText.horizontalOverflow = HorizontalWrapMode.Overflow;
            _pillText.text = "Jump to latest";
            var textRect = _pillText.rectTransform;
            textRect.anchorMin = new Vector2(0f, 0f);
            textRect.anchorMax = new Vector2(1f, 1f);
            textRect.offsetMin = new Vector2(0f, 0f);
            textRect.offsetMax = new Vector2(0f, 0f);
            _pillWidth = _pillText.preferredWidth + 26f;
            go.SetActive(false);
        }

        // ------------------------------------------------------------------ painted panel background

        private static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                var n = (uint)(x * 374761393) + (uint)(y * 668265263) + (uint)(seed * 1442695041);
                n = (n ^ (n >> 13)) * 1274126177u;
                n ^= n >> 16;
                return (n & 0xFFFFFF) / (float)0xFFFFFF;
            }
        }

        private static float Fractal(float x, float y, int seed, int octaves)
        {
            var sum = 0f;
            var amplitude = 0.5f;
            var norm = 0f;
            for (var o = 0; o < octaves; o++)
            {
                var ix = Mathf.FloorToInt(x);
                var iy = Mathf.FloorToInt(y);
                var fx = x - ix;
                var fy = y - iy;
                fx = fx * fx * (3f - (2f * fx));
                fy = fy * fy * (3f - (2f * fy));
                var s = seed + (o * 17);
                var a = Hash(ix, iy, s);
                var b = Hash(ix + 1, iy, s);
                var c = Hash(ix, iy + 1, s);
                var d = Hash(ix + 1, iy + 1, s);
                var v = Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
                sum += v * amplitude;
                norm += amplitude;
                amplitude *= 0.5f;
                x *= 2.03f;
                y *= 2.03f;
            }

            return sum / norm;
        }

        private static float SegDistance(float px, float py, float x1, float y1, float x2, float y2)
        {
            var dx = x2 - x1;
            var dy = y2 - y1;
            var len2 = (dx * dx) + (dy * dy);
            var t = len2 <= 0f ? 0f : Mathf.Clamp01((((px - x1) * dx) + ((py - y1) * dy)) / len2);
            var qx = x1 + (t * dx);
            var qy = y1 + (t * dy);
            var ex = px - qx;
            var ey = py - qy;
            return Mathf.Sqrt((ex * ex) + (ey * ey));
        }

        private static void BlendOver(Color32[] pixels, int w, int h, int x, int y, Color color, float strength)
        {
            if (x < 0 || y < 0 || x >= w || y >= h)
            {
                return;
            }

            var i = (y * w) + x;
            var c = pixels[i];
            if (c.a == 0)
            {
                return;
            }

            var t = Mathf.Clamp01(strength);
            pixels[i] = new Color32(
                (byte)Mathf.Clamp(c.r + ((color.r - c.r) * t), 0f, 255f),
                (byte)Mathf.Clamp(c.g + ((color.g - c.g) * t), 0f, 255f),
                (byte)Mathf.Clamp(c.b + ((color.b - c.b) * t), 0f, 255f),
                c.a);
        }

        private static void DrawLine(Color32[] pixels, int w, int h, float x1, float y1, float x2, float y2, float radius, Color color, float strength)
        {
            var minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(x1, x2) - radius - 1f));
            var maxX = Mathf.Min(w - 1, Mathf.CeilToInt(Mathf.Max(x1, x2) + radius + 1f));
            var minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(y1, y2) - radius - 1f));
            var maxY = Mathf.Min(h - 1, Mathf.CeilToInt(Mathf.Max(y1, y2) + radius + 1f));
            for (var y = minY; y <= maxY; y++)
            {
                for (var x = minX; x <= maxX; x++)
                {
                    var d = SegDistance(x + 0.5f, y + 0.5f, x1, y1, x2, y2);
                    if (d <= radius)
                    {
                        BlendOver(pixels, w, h, x, y, color, strength * (1f - (d / (radius + 0.4f))));
                    }
                }
            }
        }

        /// <summary>
        /// Procedural "painted" background in the game's noir palette: mottled dark clouds with
        /// diagonal brush streaks, a soft vignette, faint dust/snow flecks, torn/rough cut edges
        /// with nicks and clipped corners, a worn light outline following the cut edge, a few
        /// scratches and a faint chalk sketch - generated entirely in code (no game assets).
        /// </summary>
        private static Sprite BuildPanelSprite()
        {
            const int w = 320;
            const int h = 640;
            var texture = new Texture2D(w, h, TextureFormat.RGBA32, false);
            texture.filterMode = FilterMode.Bilinear;
            texture.wrapMode = TextureWrapMode.Clamp;
            var pixels = new Color32[w * h];
            var inside = new bool[w * h];

            // Rough cut edges: inset per row/column from fractal noise, with occasional nicks.
            var leftEdge = new int[h];
            var rightEdge = new int[h];
            for (var y = 0; y < h; y++)
            {
                var t = y / (float)h;
                leftEdge[y] = 1 + (int)(Fractal(t * 9f, 1.3f, 3, 3) * 5.5f);
                if (Hash(y, 5, 44) > 0.93f)
                {
                    leftEdge[y] += 3;
                }

                rightEdge[y] = 1 + (int)(Fractal(t * 11f, 7.7f, 13, 3) * 5f);
                if (Hash(y, 9, 71) > 0.94f)
                {
                    rightEdge[y] += 3;
                }
            }

            var bottomEdge = new int[w];
            var topEdge = new int[w];
            for (var x = 0; x < w; x++)
            {
                var t = x / (float)w;
                bottomEdge[x] = 1 + (int)(Fractal(t * 12f, 3.1f, 29, 3) * 4.5f);
                if (Hash(x, 3, 83) > 0.9f)
                {
                    bottomEdge[x] += 4;
                }

                topEdge[x] = 1 + (int)(Fractal(t * 10f, 5.5f, 41, 3) * 3.5f);
            }

            // Clipped (torn-off) corners.
            var cutBL = 12 + (int)(Hash(1, 1, 3) * 12f);
            var cutBR = 12 + (int)(Hash(2, 2, 3) * 12f);
            var cutTL = 10 + (int)(Hash(3, 3, 3) * 10f);
            var cutTR = 10 + (int)(Hash(4, 4, 3) * 10f);

            for (var y = 0; y < h; y++)
            {
                var fy = y / (float)h;
                for (var x = 0; x < w; x++)
                {
                    var ok = x >= leftEdge[y] && x < w - rightEdge[y] && y >= bottomEdge[x] && y < h - topEdge[x];
                    if (ok)
                    {
                        if (x + y < cutBL)
                        {
                            ok = false;
                        }
                        else if (((w - 1 - x) + y) < cutBR)
                        {
                            ok = false;
                        }
                        else if ((x + (h - 1 - y)) < cutTL)
                        {
                            ok = false;
                        }
                        else if (((w - 1 - x) + (h - 1 - y)) < cutTR)
                        {
                            ok = false;
                        }
                    }

                    inside[(y * w) + x] = ok;
                }
            }

            for (var y = 0; y < h; y++)
            {
                var fy = y / (float)h;
                for (var x = 0; x < w; x++)
                {
                    if (!inside[(y * w) + x])
                    {
                        pixels[(y * w) + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    var fx = x / (float)w;
                    var clouds = Fractal((fx * 5f) + (fy * 2.2f), (fy * 7f) - (fx * 1.2f), 7, 4);
                    var grain = Fractal(fx * 14f, fy * 20f, 23, 3);
                    var t = Mathf.Clamp01((clouds * 0.72f) + (grain * 0.28f));
                    var streak = Mathf.Sin(((fx * 9f) + (fy * 26f)) * Mathf.PI * 2f + (clouds * 6f));
                    streak = Mathf.Clamp01((streak * 0.5f) + 0.5f);
                    var v = (Mathf.Pow(t, 1.6f) * 0.78f) + (streak * 0.07f);

                    var r = 4f + (v * 15f);
                    var g = 5f + (v * 16f);
                    var b = 6f + (v * 18f);

                    var dx = (fx - 0.5f) * 2f;
                    var dy = (fy - 0.5f) * 2f;
                    var vig = Mathf.Clamp01(1f - ((dx * dx * 0.55f) + (dy * dy * 0.35f)));
                    var alpha = 0.87f + ((1f - vig) * 0.06f) - (t * 0.03f);

                    // Worn outline: pixels next to the torn edge are lighter and more opaque.
                    var edge = false;
                    if (x == 0 || y == 0 || x == w - 1 || y == h - 1)
                    {
                        edge = true;
                    }
                    else if (!inside[((y - 1) * w) + x] || !inside[((y + 1) * w) + x] || !inside[(y * w) + x - 1] || !inside[(y * w) + x + 1])
                    {
                        edge = true;
                    }

                    if (edge)
                    {
                        r += 34f;
                        g += 33f;
                        b += 32f;
                        alpha = Mathf.Min(0.98f, alpha + 0.09f);
                    }
                    else if (x > 1 && y > 1 && x < w - 2 && y < h - 2 &&
                             (!inside[((y - 2) * w) + x] || !inside[(y * w) + x - 2] || !inside[(y * w) + x + 2]))
                    {
                        // Soft inner shade under the outline gives it a cut-paper feel.
                        r -= 1.5f;
                        g -= 1.5f;
                        b -= 1.5f;
                    }

                    var dust = Hash(x, y, 91);
                    if (dust > 0.9968f)
                    {
                        var k = (dust - 0.9968f) / 0.0032f;
                        r += 52f * k;
                        g += 54f * k;
                        b += 58f * k;
                        alpha = Mathf.Max(alpha - (0.25f * k), 0.56f);
                    }

                    var fleck = Hash(x, y, 57);
                    if (fleck > 0.9988f)
                    {
                        r += 46f;
                        g += 42f;
                        b += 32f;
                        alpha = 0.9f;
                    }

                    pixels[(y * w) + x] = new Color32(
                        (byte)Mathf.Clamp(r, 0f, 255f),
                        (byte)Mathf.Clamp(g, 0f, 255f),
                        (byte)Mathf.Clamp(b, 0f, 255f),
                        (byte)Mathf.Clamp(alpha * 255f, 0f, 255f));
                }
            }

            // Scratches and a faint chalk sketch (like the hand-drawn marks on the game's log).
            var rng = new System.Random(1337);
            var scratch = new Color(205f, 200f, 188f, 255f);
            for (var i = 0; i < 9; i++)
            {
                float x1 = rng.Next(20, w - 20);
                float y1 = rng.Next(30, h - 30);
                var len = rng.Next(24, 90);
                float x2 = x1 + rng.Next(-len / 3, len / 3);
                float y2 = y1 + rng.Next(-len, len);
                DrawLine(pixels, w, h, x1, y1, x2, y2, 0.55f, scratch, 0.22f);
            }

            var chalk = new Color(186f, 180f, 160f, 255f);
            // Rough arrow doodle: shaft, head and a small tail tick.
            DrawLine(pixels, w, h, 54f, 300f, 70f, 452f, 0.9f, chalk, 0.20f);
            DrawLine(pixels, w, h, 70f, 452f, 56f, 420f, 0.9f, chalk, 0.20f);
            DrawLine(pixels, w, h, 70f, 452f, 86f, 424f, 0.9f, chalk, 0.20f);
            DrawLine(pixels, w, h, 46f, 322f, 62f, 318f, 0.8f, chalk, 0.14f);
            // Loose double stroke across the upper area.
            DrawLine(pixels, w, h, 196f, 506f, 236f, 540f, 0.7f, chalk, 0.12f);
            DrawLine(pixels, w, h, 200f, 512f, 242f, 548f, 0.6f, chalk, 0.10f);

            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return Sprite.Create(texture, new Rect(0f, 0f, w, h), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        }

        private void StylePanelBackground(Image panelImage, RectTransform panel)
        {
            panelImage.sprite = BuildPanelSprite();
            panelImage.type = Image.Type.Simple;
            panelImage.color = Color.white;

            // Tick marks down the left edge, like the trim scribbles on the game's log.
            for (var i = 0; i < 14; i++)
            {
                var tickGo = new GameObject("Tick");
                var tick = tickGo.AddComponent<Image>();
                tick.color = new Color(0.65f, 0.67f, 0.70f, 0.14f);
                tick.raycastTarget = false;
                var rt = tick.rectTransform;
                rt.SetParent(panel, false);
                TopLeft(rt, 0f, 56f + (i * 56f), 9f, 1f);
            }

            // Vertical decorative margin label, rotated like the game's log margin text.
            var labelGo = new GameObject("EdgeLabel");
            var label = labelGo.AddComponent<Text>();
            var lr = label.rectTransform;
            lr.SetParent(panel, false);
            label.font = _font;
            label.fontSize = 10;
            label.color = new Color(0.64f, 0.66f, 0.68f, 0.30f);
            label.alignment = TextAnchor.MiddleCenter;
            label.raycastTarget = false;
            label.supportRichText = false;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.text = "D I S C O   S T U D Y   ·   W O R D S   O F   M A R T I N A I S E   ·   R E A D   ·   L O O K   U P   ·";
            lr.anchorMin = new Vector2(1f, 0.5f);
            lr.anchorMax = new Vector2(1f, 0.5f);
            lr.pivot = new Vector2(0.5f, 0.5f);
            lr.anchoredPosition = new Vector2(-12f, 0f);
            lr.sizeDelta = new Vector2(560f, 14f);
            lr.localEulerAngles = new Vector3(0f, 0f, 90f);
        }

        private RectTransform CreateArea(Transform parent, string name, float x, float y, float width, float height, bool bottom)
        {
            var go = new GameObject(name);
            var image = go.AddComponent<Image>();
            image.color = new Color(0f, 0f, 0f, 0f);
            image.raycastTarget = false;
            var rect = image.rectTransform;
            rect.SetParent(parent, false);
            if (bottom)
            {
                BottomLeft(rect, x, y, width, height);
            }
            else
            {
                TopLeft(rect, x, y, width, height);
            }

            return rect;
        }

        private Font CreateFont()
        {
            // OS fonts cannot be created reliably in this interop build (both the dynamic and the
            // from-path native calls yield fonts with no glyphs), so the built-in dynamic font is
            // used; sizes, colours and spacing follow the game's log measurements.
            _serifFont = false;
            Font? font = null;
            try
            {
                font = Font.CreateDynamicFontFromOSFont(
                    new[] { "Helvetica Neue", "Segoe UI", "Arial", "Tahoma", "Verdana" },
                    28);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning("OS font creation failed: " + e.Message);
            }

            if (font == null)
            {
                font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            }

            return font!;
        }

        private Text CreateText(Transform parent, string name, int size, Color color, FontStyle style, TextAnchor anchor)
        {
            var go = new GameObject(name);
            var text = go.AddComponent<Text>();
            var rect = go.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            text.font = _font;
            text.fontSize = size;
            text.color = color;
            text.fontStyle = style;
            text.alignment = anchor;
            text.raycastTarget = false;
            text.supportRichText = false;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            return text;
        }

        private static RectTransform TopLeft(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        private static RectTransform BottomLeft(RectTransform rect, float x, float bottom, float width, float height)
        {
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(0f, 0f);
            rect.pivot = new Vector2(0f, 0f);
            rect.anchoredPosition = new Vector2(x, bottom);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        // ------------------------------------------------------------------ state -> UI

        private void OpenPanel()
        {
            DialogueCapture.PollOptions();
            var current = DialogueCapture.Current;
            var captured = DialogueCapture.Options;
            var options = new DialogueLine[captured.Length];
            for (var i = 0; i < captured.Length; i++)
            {
                var option = captured[i].AsLine();
                options[i] = new DialogueLine(option.Speaker, option.Text, option.ConversationId, option.EntryId);
            }

            _store!.Dispatch(new StudyIntent.Open(ToDialogueLine(current), options, DialogueCapture.Entries));
        }

        private static DialogueLine? ToDialogueLine(CapturedLine? line)
        {
            return line == null ? null : new DialogueLine(line.Speaker, line.Text, line.ConversationId, line.EntryId);
        }

        private static bool IsConversationActive()
        {
            try
            {
                if (Time.timeScale <= 0.001f)
                {
                    return false; // paused (pause menu and similar overlays)
                }

                if (PixelCrushers.DialogueSystem.DialogueManager.isConversationActive)
                {
                    return true;
                }
            }
            catch (Exception)
            {
                // fall through to the capture check
            }

            return DialogueCapture.Options.Length > 0;
        }

        /// <summary>
        /// The docked panel appears by itself only while a conversation is on screen; it hides on
        /// the main menu, in the pause menu, in the world view and whenever dialogue ends, so it is
        /// never shown without a reason. A manual toggle (H / HUD button) still works anywhere.
        /// </summary>
        private void UpdateAutoVisibility()
        {
            if (_store == null)
            {
                return;
            }

            var active = IsConversationActive();
            if (active == _wasConversationActive)
            {
                return;
            }

            _wasConversationActive = active;
            if (active)
            {
                if (Docked && !_store.State.IsOpen)
                {
                    Plugin.Logger.LogInfo("Dialogue started: showing study panel");
                    OpenPanel();
                }
            }
            else if (_store.State.IsOpen)
            {
                Plugin.Logger.LogInfo("Dialogue ended or menu opened: hiding study panel");
                _store.Dispatch(StudyIntent.Close.Instance);
            }
        }

        /// <summary>
        /// While the panel is visible, feeds new spoken lines, reply options and the transcript
        /// from the capture into the store, so the panel follows the dialogue live.
        /// </summary>
        private void SyncCapture()
        {
            if (_store == null || !_store.State.IsOpen)
            {
                return;
            }

            var current = DialogueCapture.Current;
            var captured = DialogueCapture.Options;
            var options = new DialogueLine[captured.Length];
            for (var i = 0; i < captured.Length; i++)
            {
                var option = captured[i].AsLine();
                options[i] = new DialogueLine(option.Speaker, option.Text, option.ConversationId, option.EntryId);
            }

            var entries = DialogueCapture.Entries;
            var line = ToDialogueLine(current);
            var state = _store.State;
            if (StudyReducer.SameLine(state.Line, line) &&
                StudyReducer.SameOptions(state.Options, options) &&
                StudyReducer.SameTranscript(state.Transcript, entries))
            {
                return;
            }

            _store.Dispatch(new StudyIntent.CaptureChanged(line, options, entries));
        }

        private void Render(StudyState state)
        {
            if (!_built || _root == null)
            {
                return;
            }

            if (_root.activeSelf != state.IsOpen)
            {
                _root.SetActive(state.IsOpen);
            }

            if (!state.IsOpen)
            {
                _hovered = -1;
                _tHovered = -1;
                if (_sentenceBtnHover)
                {
                    _sentenceBtnHover = false;
                    RefreshSentenceButtonVisuals();
                }
            }

            UpdateSentenceButtonLabel(state);

            if (!ReferenceEquals(_renderedTranscript, state.Transcript))
            {
                _renderedTranscript = state.Transcript;
                _transcriptDirty = true;
            }

            if (!ReferenceEquals(_renderedOptions, state.Options))
            {
                _renderedOptions = state.Options;
                _hovered = -1;
                RebuildReplies(state.Options);
            }

            RenderCard(state);

            if (_pillText != null)
            {
                _pillText.text = state.Unseen > 0
                    ? (state.Unseen == 1 ? "1 new line" : state.Unseen + " new lines")
                    : "Jump to latest";
                _pillWidth = _pillText.preferredWidth + 26f;
            }

            if (state.Follow)
            {
                _scrollPos = float.MaxValue; // sentinel: RebuildTranscript clamps it to the bottom
            }

            if (_transcriptDirty || state.Follow)
            {
                RebuildTranscript(state);
            }

            // Jump pill: only when there is something to jump to - unseen lines while browsing,
            // or a log that actually overflows the viewport. Never on a short log just because a
            // card is open.
            var showPill = !state.Follow && (state.Unseen > 0 || _maxScroll > 1f) && !_cardCoversReplies;
            if (_pillGo != null && _pillGo.activeSelf != showPill)
            {
                _pillGo.SetActive(showPill);
            }

            RefreshChipColors(state);
            RefreshHudVisuals(state.IsOpen);
        }

        /// <summary>
        /// Footer button label: "✦ Sentence card" normally; while a multi-sentence card is open
        /// "✦ Next sentence 2/3 ›" so the mouse-only path to cycling is obvious.
        /// </summary>
        private void UpdateSentenceButtonLabel(StudyState state)
        {
            if (_sentenceBtnText == null || _sentenceBtnRect == null)
            {
                return;
            }

            var label = "✦ Sentence card";
            var card = state.Card;
            if (card != null && card.Scope == StudyCardScope.Sentence && card.SentenceCount > 1)
            {
                label = "✦ Next sentence " + (card.SentenceIndex + 1) + " / " + card.SentenceCount + " ›";
            }

            if (label == _sentenceBtnLabel)
            {
                return;
            }

            _sentenceBtnLabel = label;
            _sentenceBtnText.text = label;
            _sentenceBtnRect.sizeDelta = new Vector2(_sentenceBtnText.preferredWidth + 26f, 26f);
        }

        private void RefreshSentenceButtonVisuals()
        {
            if (_sentenceBtnBg == null || _sentenceBtnText == null)
            {
                return;
            }

            _sentenceBtnBg.color = _sentenceBtnHover
                ? new Color(0.20f, 0.22f, 0.27f, 0.98f)
                : new Color(0.11f, 0.13f, 0.17f, 0.92f);
            _sentenceBtnText.color = _sentenceBtnHover ? HighlightColor : GoldColor;
        }

        private void RenderCard(StudyState state)
        {
            var cardOpen = state.Card != null;
            var changed = cardOpen != _cardVisible;
            _cardVisible = cardOpen;
            if (_cardDividerGo != null)
            {
                _cardDividerGo.SetActive(cardOpen);
            }

            if (_cardRoot != null && _cardRoot.gameObject.activeSelf != cardOpen)
            {
                _cardRoot.gameObject.SetActive(cardOpen);
            }

            if (!cardOpen)
            {
                _cardHeight = 0f;
                _cardContentHeight = 0f;
                _cardScroll = 0f;
                _renderedCardLookup = -1;
                if (_cardMoreGo != null)
                {
                    _cardMoreGo.SetActive(false);
                }

                UpdateCardAffordances();

                _viewportTop = ViewportTopOffset;
                _renderedCard = null;
                if (changed)
                {
                    // The log gets the space back: re-layout even while browsing, and keep the
                    // newest line visible when following or when the card had held the view.
                    _transcriptDirty = true;
                    if (state.Follow || state.CardHeld)
                    {
                        _scrollPos = float.MaxValue;
                    }
                }

                return;
            }

            var card = state.Card!;
            var earlier = IsCardFromEarlierLine(state);

            if (!ReferenceEquals(_renderedCard, card) || _renderedCardEarlier != earlier)
            {
                // A new card opens at the top; a rebuild of the same card keeps the reader's scroll.
                if (state.LookupId != _renderedCardLookup)
                {
                    _renderedCardLookup = state.LookupId;
                    _cardScroll = 0f;
                }

                _renderedCard = card;
                _renderedCardEarlier = earlier;
                RebuildCard(card, earlier, Dependencies!);

                // Keep the newest line visible while the card changes height above the log.
                if (state.Follow || state.CardHeld)
                {
                    _scrollPos = float.MaxValue;
                }

                _transcriptDirty = true;
            }
            else if (changed)
            {
                _transcriptDirty = true;
            }
        }

        /// <summary>
        /// Stores the measured content height of a freshly built card. The scroll position is kept
        /// across rebuilds of the same card (a new line flipping the earlier-line tag, a translation
        /// or AI answer arriving) and reset only when a different card opens (RenderCard).
        /// </summary>
        private void SetCardContentHeight(float height)
        {
            _cardContentHeight = Mathf.Max(1f, height);
            if (_cardContent != null)
            {
                _cardContent.sizeDelta = new Vector2(ContentWidth, _cardContentHeight);
            }
        }

        /// <summary>
        /// Bounds the card to maxHeight. A card taller than that is clipped by its masked viewport
        /// and scrolls inside it; the scrollbar, bottom fade and "more" cue appear only then.
        /// </summary>
        private void ApplyCardBounds(float maxHeight)
        {
            _cardHeight = Mathf.Min(_cardContentHeight, Mathf.Max(120f, maxHeight));
            var maxScroll = Mathf.Max(0f, _cardContentHeight - _cardHeight);
            _cardScroll = Mathf.Clamp(_cardScroll, 0f, maxScroll);
            if (_cardRoot != null)
            {
                _cardRoot.sizeDelta = new Vector2(ContentWidth, _cardHeight);
            }

            if (_cardViewportRect != null)
            {
                _cardViewportRect.sizeDelta = new Vector2(0f, _cardHeight);
            }

            if (_cardContent != null)
            {
                _cardContent.sizeDelta = new Vector2(ContentWidth, _cardContentHeight);
                _cardContent.anchoredPosition = new Vector2(0f, _cardScroll);
            }

            UpdateCardAffordances();
        }

        /// <summary>
        /// Shows the scroll affordances while the card is clipped: the bottom fade, the "more" cue
        /// (while content remains below) and the slim scrollbar on the right edge.
        /// </summary>
        private void UpdateCardAffordances()
        {
            var maxScroll = Mathf.Max(0f, _cardContentHeight - _cardHeight);
            var clipped = _cardVisible && maxScroll > 0.5f;

            if (_cardFade != null)
            {
                if (_cardFade.gameObject.activeSelf != clipped)
                {
                    _cardFade.gameObject.SetActive(clipped);
                }

                if (clipped)
                {
                    _cardFade.rectTransform.anchoredPosition = new Vector2(0f, -(_cardHeight - CardFadeHeight));
                }
            }

            if (_cardMoreGo != null)
            {
                var showMore = clipped && _cardScroll < maxScroll - 1f;
                if (_cardMoreGo.activeSelf != showMore)
                {
                    _cardMoreGo.SetActive(showMore);
                }
            }

            if (_cardTrackGo != null && _cardTrackRect != null && _cardThumbRect != null)
            {
                if (_cardTrackGo.activeSelf != clipped)
                {
                    _cardTrackGo.SetActive(clipped);
                    _cardThumbRect.gameObject.SetActive(clipped);
                }

                if (clipped)
                {
                    var trackHeight = Mathf.Max(1f, _cardHeight - 8f);
                    var thumbHeight = Mathf.Clamp(trackHeight * (_cardHeight / Mathf.Max(1f, _cardContentHeight)), 22f, trackHeight);
                    var progress = maxScroll > 0f ? Mathf.Clamp01(_cardScroll / maxScroll) : 0f;
                    _cardTrackRect.sizeDelta = new Vector2(2.5f, trackHeight);
                    _cardThumbRect.sizeDelta = new Vector2(5f, thumbHeight);
                    _cardThumbRect.anchoredPosition = new Vector2(7f, -4f - (progress * (trackHeight - thumbHeight)));
                }
            }
        }

        /// <summary>Scrolls the masked card viewport by delta units (positive = down), clamped.</summary>
        private void ScrollCardBy(float delta)
        {
            if (!_cardVisible)
            {
                return;
            }

            var maxScroll = Mathf.Max(0f, _cardContentHeight - _cardHeight);
            if (maxScroll <= 0.5f)
            {
                return;
            }

            var next = Mathf.Clamp(_cardScroll + delta, 0f, maxScroll);
            if (Mathf.Abs(next - _cardScroll) < 0.01f)
            {
                return;
            }

            _cardScroll = next;
            if (_cardContent != null)
            {
                _cardContent.anchoredPosition = new Vector2(0f, _cardScroll);
            }

            UpdateCardAffordances();
        }

        /// <summary>Places the card block so its bottom edge is at cardBottomAbovePanelBottom.</summary>
        private void PositionCard(float cardBottomAbovePanelBottom)
        {
            if (_cardRoot != null)
            {
                _cardRoot.anchoredPosition = new Vector2(Pad, cardBottomAbovePanelBottom + _cardHeight);
            }

            if (_cardDividerGo != null)
            {
                TopFromBottom(_cardDividerGo.GetComponent<RectTransform>(), 0f, cardBottomAbovePanelBottom - 6f, PanelWidth, 1f);
            }
        }

        // ------------------------------------------------------------------ card (gloss-reader style)

        private static Color PosColor(string pos)
        {
            switch (pos)
            {
                case "verb":
                    return new Color(0.42f, 0.28f, 0.62f, 1f);
                case "adjective":
                    return new Color(0.20f, 0.45f, 0.38f, 1f);
                case "adverb":
                    return new Color(0.55f, 0.40f, 0.20f, 1f);
                default:
                    return new Color(0.24f, 0.38f, 0.65f, 1f);
            }
        }

        private Sprite RoundedSprite()
        {
            if (_roundedSprite != null)
            {
                return _roundedSprite;
            }

            const int size = 16;
            const float radius = 5f;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            texture.filterMode = FilterMode.Bilinear;
            texture.wrapMode = TextureWrapMode.Clamp;
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var px = x + 0.5f;
                    var py = y + 0.5f;
                    var dx = Mathf.Max(0f, Mathf.Max(radius - px, px - (size - radius)));
                    var dy = Mathf.Max(0f, Mathf.Max(radius - py, py - (size - radius)));
                    var dist = Mathf.Sqrt((dx * dx) + (dy * dy));
                    var alpha = Mathf.Clamp01(radius - dist + 0.5f);
                    pixels[(y * size) + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            _roundedSprite = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(6f, 6f, 6f, 6f));
            return _roundedSprite;
        }

        private void ClearCardObjects()
        {
            foreach (var go in _cardObjects)
            {
                if (go != null)
                {
                    UnityEngine.Object.Destroy(go);
                }
            }

            _cardObjects.Clear();
            _cardButtons.Clear();
            _cardButtonHover = -1;
            RegisterCardCloseButton();
        }

        /// <summary>Adds the persistent top-right × of the card to the clickable card buttons.</summary>
        private void RegisterCardCloseButton()
        {
            if (_cardCloseRect == null || _cardCloseBg == null)
            {
                return;
            }

            var normal = new Color(0.13f, 0.15f, 0.19f, 0.92f);
            _cardCloseBg.color = normal;
            _cardButtons.Add(new CardActionButton
            {
                Rect = _cardCloseRect,
                Background = _cardCloseBg,
                Normal = normal,
                Hover = new Color(0.27f, 0.30f, 0.37f, 1f),
                OnClick = () => _store?.Dispatch(StudyIntent.DismissCard.Instance),
            });
        }

        private List<string> WrapLines(string? text, int fontSize, float maxWidth, FontStyle style = FontStyle.Normal)
        {
            var lines = new List<string>();
            if (string.IsNullOrWhiteSpace(text))
            {
                lines.Add(string.Empty);
                return lines;
            }

            var current = new StringBuilder();
            var x = 0f;
            var space = fontSize * 0.30f;
            foreach (var token in DialogueTokenizer.Tokenize(text))
            {
                if (token.Kind == TokenKind.Whitespace)
                {
                    if (current.Length > 0)
                    {
                        current.Append(' ');
                        x += space;
                    }

                    continue;
                }

                var width = MeasureWidth(token.Text, fontSize, style);
                if (x > 0f && x + width > maxWidth)
                {
                    lines.Add(current.ToString().TrimEnd());
                    current.Length = 0;
                    current.Append(token.Text);
                    x = width;
                }
                else
                {
                    current.Append(token.Text);
                    x += width;
                }
            }

            if (current.Length > 0)
            {
                lines.Add(current.ToString().TrimEnd());
            }

            if (lines.Count == 0)
            {
                lines.Add(string.Empty);
            }

            return lines;
        }

        /// <summary>True for a word-scope card whose target is a multi-word phrase (drag-selected).</summary>
        private static bool IsPhraseCard(StudyCard card)
        {
            if (card.Scope != StudyCardScope.Word)
            {
                return false;
            }

            var words = 0;
            foreach (var _ in DialogueTokenizer.Words(card.Word))
            {
                if (++words > 1)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Adds a pre-wrapped multiline text block inside the card; returns its height.</summary>
        private float CardBlock(string text, int fontSize, Color color, FontStyle style, float x, float y, float width, float spacing = 1.28f)
        {
            var lines = WrapLines(text, fontSize, width, style);
            var lineHeight = fontSize * spacing;
            var height = lines.Count * lineHeight;
            var label = CreateText(_cardContent!, "CardText", fontSize, color, style, TextAnchor.UpperLeft);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.text = string.Join("\n", lines);
            TopLeft(label.rectTransform, x, y, width + 2f, height + 2f);
            _cardObjects.Add(label.gameObject);
            return height;
        }

        /// <summary>Adds a rounded pill chip; returns its width.</summary>
        private float CardPill(string text, int fontSize, Color background, Color foreground, float x, float y, float height = 24f, float padX = 10f)
        {
            var label = CreateText(_cardContent!, "ChipText", fontSize, foreground, FontStyle.Bold, TextAnchor.MiddleCenter);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.text = text;
            var width = label.preferredWidth + (padX * 2f);

            var pillGo = new GameObject("Chip");
            var image = pillGo.AddComponent<Image>();
            image.sprite = RoundedSprite();
            image.type = Image.Type.Sliced;
            image.color = background;
            image.raycastTarget = false;
            var pillRect = image.rectTransform;
            pillRect.SetParent(_cardContent!, false);
            TopLeft(pillRect, x, y, width, height);
            _cardObjects.Add(pillGo);

            var textRect = label.rectTransform;
            textRect.SetParent(pillRect, false);
            textRect.anchorMin = new Vector2(0f, 0f);
            textRect.anchorMax = new Vector2(1f, 1f);
            textRect.offsetMin = new Vector2(0f, 0f);
            textRect.offsetMax = new Vector2(0f, 0f);
            _cardObjects.Add(label.gameObject);
            return width;
        }

        /// <summary>A clickable chip on the card (runs an action when clicked).</summary>
        private float CardActionChip(string text, int fontSize, float x, float y, Action onClick)
        {
            var label = CreateText(_cardContent!, "ChipText", fontSize, ChipFgColor, FontStyle.Bold, TextAnchor.MiddleCenter);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.text = text;
            var width = label.preferredWidth + 24f;

            var pillGo = new GameObject("ActionChip");
            var image = pillGo.AddComponent<Image>();
            image.sprite = RoundedSprite();
            image.type = Image.Type.Sliced;
            var normal = new Color(0.17f, 0.19f, 0.24f, 1f);
            image.color = normal;
            image.raycastTarget = false;
            var pillRect = image.rectTransform;
            pillRect.SetParent(_cardContent!, false);
            TopLeft(pillRect, x, y, width, 28f);
            _cardObjects.Add(pillGo);

            var textRect = label.rectTransform;
            textRect.SetParent(pillRect, false);
            textRect.anchorMin = new Vector2(0f, 0f);
            textRect.anchorMax = new Vector2(1f, 1f);
            textRect.offsetMin = new Vector2(0f, 0f);
            textRect.offsetMax = new Vector2(0f, 0f);
            _cardObjects.Add(label.gameObject);

            _cardButtons.Add(new CardActionButton
            {
                Rect = pillRect,
                Background = image,
                Normal = normal,
                Hover = new Color(0.27f, 0.30f, 0.37f, 1f),
                OnClick = onClick,
            });
            return width;
        }

        /// <summary>
        /// After the action chips: the plain translation (loading / answer / error) once requested,
        /// otherwise the hint how to unlock AI, plus any short hint raised by a chip click.
        /// </summary>
        private void DrawTranslationAndHint(StudyCard card, string language, string hint, ref float y)
        {
            var status = card.TranslationStatus;
            if (status == null)
            {
                if (!string.IsNullOrEmpty(hint))
                {
                    y += CardBlock(hint, 14, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth) + 2f;
                }
            }
            else
            {
                CardSectionLabel("TRANSLATION · " + language.ToUpperInvariant(), 0f, y, SectionLabelColor);
                y += 18f;
                if (status == LlmStatus.Loading)
                {
                    y += CardBlock("Translating…", 16, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth) + 4f;
                }
                else if (status == LlmStatus.Error)
                {
                    y += CardBlock("Translation error: " + card.TranslationError, 14, new Color(0.86f, 0.45f, 0.40f, 1f), FontStyle.Normal, 0f, y, ContentWidth) + 4f;
                }
                else
                {
                    y += CardBlock(card.Translation, 17, BodyTextColor, FontStyle.Normal, 0f, y, ContentWidth) + 4f;
                }
            }

            if (!string.IsNullOrEmpty(card.ActionHint))
            {
                y += CardBlock(card.ActionHint, 14, GoldColor, FontStyle.Normal, 0f, y, ContentWidth) + 2f;
            }
        }

        private void CardSectionLabel(string text, float x, float y, Color color)
        {
            var label = CreateText(_cardContent!, "Section", 12, color, FontStyle.Bold, TextAnchor.UpperLeft);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.text = text;
            TopLeft(label.rectTransform, x, y, ContentWidth, 16f);
            _cardObjects.Add(label.gameObject);
        }

        /// <summary>
        /// Sentence card (S key): the sentence in a quoted block, then the AI teacher breakdown -
        /// gist, clause-by-clause meaning, grammar, what to notice, tone and translation.
        /// </summary>
        private void RebuildSentenceCard(StudyCard card, bool earlier, StudyDependencies dependencies)
        {
            ClearCardObjects();
            var y = 0f;
            var language = dependencies.Settings.TargetLanguage;

            var heading = CreateText(_cardContent!, "SentenceHeading", 22, BodyTextColor, FontStyle.Bold, TextAnchor.UpperLeft);
            heading.horizontalOverflow = HorizontalWrapMode.Overflow;
            heading.text = "Sentence";
            var headingWidth = heading.preferredWidth;
            TopLeft(heading.rectTransform, 0f, 2f, headingWidth + 4f, 28f);
            _cardObjects.Add(heading.gameObject);

            if (card.SentenceCount > 1)
            {
                // Clickable: advances to the next sentence of the same line (S is only a shortcut).
                var sentenceLine = card.Line;
                CardActionChip("next › " + (card.SentenceIndex + 1) + " / " + card.SentenceCount, 12, headingWidth + 10f, 2f, () =>
                {
                    if (sentenceLine != null)
                    {
                        _store?.Dispatch(new StudyIntent.SentenceRequested(sentenceLine, null));
                    }
                });
            }

            if (earlier)
            {
                var tag = CreateText(_cardContent!, "Earlier", 11, GoldColor, FontStyle.Bold, TextAnchor.UpperRight);
                tag.horizontalOverflow = HorizontalWrapMode.Overflow;
                tag.text = "FROM AN EARLIER LINE";
                TopLeft(tag.rectTransform, 0f, 8f, ContentWidth - 30f, 16f);
                _cardObjects.Add(tag.gameObject);
            }

            y += 34f;

            var quoteLines = WrapLines(card.Sentence, 16, ContentWidth - 14f, FontStyle.Italic);
            var quoteHeight = quoteLines.Count * 20f;
            var barGo = new GameObject("QuoteBar");
            var bar = barGo.AddComponent<Image>();
            bar.color = QuoteBarColor;
            bar.raycastTarget = false;
            var barRect = bar.rectTransform;
            barRect.SetParent(_cardContent!, false);
            TopLeft(barRect, 0f, y, 3f, Mathf.Max(16f, quoteHeight - 2f));
            _cardObjects.Add(barGo);

            var quote = CreateText(_cardContent!, "Quote", 16, QuoteTextColor, FontStyle.Italic, TextAnchor.UpperLeft);
            quote.horizontalOverflow = HorizontalWrapMode.Overflow;
            quote.text = string.Join("\n", quoteLines);
            TopLeft(quote.rectTransform, 13f, y, ContentWidth - 10f, quoteHeight + 2f);
            _cardObjects.Add(quote.gameObject);
            y += quoteHeight + 10f;

            var aiLabel = CreateText(_cardContent!, "AiLabel", 13, AiAccentColor, FontStyle.Bold, TextAnchor.UpperLeft);
            aiLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
            aiLabel.text = "✦ AI TUTOR";
            var aiLabelWidth = aiLabel.preferredWidth;
            TopLeft(aiLabel.rectTransform, 0f, y, aiLabelWidth + 4f, 20f);
            _cardObjects.Add(aiLabel.gameObject);
            CardPill(language, 12, new Color(0.17f, 0.19f, 0.24f, 1f), ChipFgColor, aiLabelWidth + 8f, y + 1f, 20f, 8f);
            y += 26f;

            switch (card.SentenceStatus ?? LlmStatus.NotConfigured)
            {
                case LlmStatus.Success:
                case LlmStatus.Cached:
                {
                    var info = card.SentenceInfo ?? new SentenceExplanation(string.Empty, Array.Empty<string>(), string.Empty, string.Empty, string.Empty, string.Empty);
                    CardSectionLabel("GIST", 0f, y, SectionLabelColor);
                    y += 18f;
                    y += CardBlock(info.Gist, 19, BodyTextColor, FontStyle.Bold, 0f, y, ContentWidth) + 8f;

                    if (info.Clauses.Count > 0)
                    {
                        CardSectionLabel("CLAUSES", 0f, y, SectionLabelColor);
                        y += 18f;
                        var shownClauses = 0;
                        foreach (var clause in info.Clauses)
                        {
                            if (shownClauses >= 4)
                            {
                                break;
                            }

                            y += CardBlock("• " + clause, 15, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth) + 4f;
                            shownClauses++;
                        }

                        y += 4f;
                    }

                    if (info.Grammar.Length > 0)
                    {
                        CardSectionLabel("GRAMMAR", 0f, y, SectionLabelColor);
                        y += 18f;
                        y += CardBlock(info.Grammar, 15, BodyTextColor, FontStyle.Normal, 0f, y, ContentWidth) + 6f;
                    }

                    if (info.Notice.Length > 0)
                    {
                        CardSectionLabel("WHAT TO NOTICE", 0f, y, SectionLabelColor);
                        y += 18f;
                        y += CardBlock(info.Notice, 15, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth) + 6f;
                    }

                    if (info.Tone.Length > 0)
                    {
                        CardSectionLabel("TONE", 0f, y, SectionLabelColor);
                        y += 18f;
                        y += CardBlock(info.Tone, 15, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth) + 6f;
                    }

                    if (info.Translation.Length > 0)
                    {
                        CardSectionLabel("TRANSLATION · " + language.ToUpperInvariant(), 0f, y, SectionLabelColor);
                        y += 18f;
                        y += CardBlock(info.Translation, 17, BodyTextColor, FontStyle.Normal, 0f, y, ContentWidth) + 4f;
                    }

                    break;
                }

                case LlmStatus.Loading:
                    y += CardBlock("Asking the AI…", 16, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth) + 4f;
                    break;

                case LlmStatus.Error:
                    y += CardBlock("AI error: " + card.ErrorMessage, 15, new Color(0.86f, 0.45f, 0.40f, 1f), FontStyle.Normal, 0f, y, ContentWidth) + 4f;
                    break;

                default:
                {
                    if (card.TranslationStatus != LlmStatus.Loading)
                    {
                        CardActionChip("Translate to " + language, 14, 0f, y, () => _store?.Dispatch(StudyIntent.TranslateTapped.Instance));
                        y += 36f;
                    }

                    var hint = card.SentenceStatus == LlmStatus.NotInitialised
                        ? "AI client is not initialised."
                        : "AI explanation is off — add Llm.ApiKey in " + dependencies.ConfigFilePath + ".";
                    DrawTranslationAndHint(card, language, hint, ref y);
                    break;
                }
            }

            SetCardContentHeight(y + 2f);
        }

        /// <summary>
        /// Builds the whole card top-down like a gloss-reader entry: word heading, quoted line,
        /// AI block (chips + meaning/rephrase/translation), DICTIONARY senses with part-of-speech
        /// chips, and SYNONYMS as chips.
        /// </summary>
        private void RebuildCard(StudyCard card, bool earlier, StudyDependencies dependencies)
        {
            if (card.Scope == StudyCardScope.Sentence)
            {
                RebuildSentenceCard(card, earlier, dependencies);
                return;
            }

            ClearCardObjects();
            var y = 0f;
            var language = dependencies.Settings.TargetLanguage;

            // Heading row: word, optional base-form chip, earlier-line tag on the right.
            // A dragged phrase can be long: it wraps at a slightly smaller size instead of running
            // off the panel, and multi-word phrases skip the (word-level) dictionary below.
            var isPhrase = IsPhraseCard(card);
            if (isPhrase)
            {
                var phraseWidth = earlier ? ContentWidth - 150f : ContentWidth - 32f;
                var headingLines = WrapLines(StudyFormat.CardWord(card), 22, phraseWidth, FontStyle.Bold);
                var lineHeight = 28f;
                var heading = CreateText(_cardContent!, "Heading", 22, BodyTextColor, FontStyle.Bold, TextAnchor.UpperLeft);
                heading.horizontalOverflow = HorizontalWrapMode.Overflow;
                heading.text = string.Join("\n", headingLines);
                TopLeft(heading.rectTransform, 0f, 0f, ContentWidth, headingLines.Count * lineHeight + 2f);
                _cardObjects.Add(heading.gameObject);
                y += headingLines.Count * lineHeight + 6f;
            }
            else
            {
                var headingText = StudyFormat.CardWord(card);
                var heading = CreateText(_cardContent!, "Heading", 26, BodyTextColor, FontStyle.Bold, TextAnchor.UpperLeft);
                heading.horizontalOverflow = HorizontalWrapMode.Overflow;
                heading.text = headingText;
                var headingWidth = heading.preferredWidth;
                if (headingWidth > ContentWidth - 32f)
                {
                    // Long single word: wrap like phrases so it never runs under the × button.
                    heading.fontSize = 22;
                    var headingLines = WrapLines(headingText, 22, ContentWidth - 32f, FontStyle.Bold);
                    heading.text = string.Join("\n", headingLines);
                    TopLeft(heading.rectTransform, 0f, 0f, ContentWidth, headingLines.Count * 28f + 2f);
                    _cardObjects.Add(heading.gameObject);
                    y += headingLines.Count * 28f + 6f;
                }
                else
                {
                    TopLeft(heading.rectTransform, 0f, 0f, headingWidth + 4f, 32f);
                    _cardObjects.Add(heading.gameObject);

                    var x = headingWidth + 8f;
                    if (card.Lemma.Length > 0 && card.Lemma != card.NormalizedWord)
                    {
                        var baseLabel = "base: " + card.Lemma;
                        var baseWidth = MeasureWidth(baseLabel, 12, FontStyle.Bold) + 16f;
                        if (x + baseWidth <= ContentWidth - 32f)
                        {
                            CardPill(baseLabel, 12, new Color(0.22f, 0.19f, 0.12f, 1f), GoldColor, x, 6f, 20f, 8f);
                        }
                    }

                    y += 36f;
                }
            }

            if (earlier)
            {
                var tag = CreateText(_cardContent!, "Earlier", 11, GoldColor, FontStyle.Bold, TextAnchor.UpperRight);
                tag.horizontalOverflow = HorizontalWrapMode.Overflow;
                tag.text = "FROM AN EARLIER LINE";
                TopLeft(tag.rectTransform, 0f, 8f, ContentWidth - 30f, 16f);
                _cardObjects.Add(tag.gameObject);
            }

            // Quoted line from the game, with a blue bar on the left like the gloss reader.
            var quoteLines = WrapLines(card.Line.Text, 16, ContentWidth - 14f, FontStyle.Italic);
            var quoteHeight = quoteLines.Count * 20f;
            var barGo = new GameObject("QuoteBar");
            var bar = barGo.AddComponent<Image>();
            bar.color = QuoteBarColor;
            bar.raycastTarget = false;
            var barRect = bar.rectTransform;
            barRect.SetParent(_cardContent!, false);
            TopLeft(barRect, 0f, y, 3f, Mathf.Max(16f, quoteHeight - 2f));
            _cardObjects.Add(barGo);

            var quote = CreateText(_cardContent!, "Quote", 16, QuoteTextColor, FontStyle.Italic, TextAnchor.UpperLeft);
            quote.horizontalOverflow = HorizontalWrapMode.Overflow;
            quote.text = string.Join("\n", quoteLines);
            TopLeft(quote.rectTransform, 13f, y, ContentWidth - 10f, quoteHeight + 2f);
            _cardObjects.Add(quote.gameObject);
            y += quoteHeight + 10f;

            // AI block.
            var aiLabel = CreateText(_cardContent!, "AiLabel", 13, AiAccentColor, FontStyle.Bold, TextAnchor.UpperLeft);
            aiLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
            aiLabel.text = "✦ AI TUTOR";
            var aiLabelWidth = aiLabel.preferredWidth;
            TopLeft(aiLabel.rectTransform, 0f, y, aiLabelWidth + 4f, 20f);
            _cardObjects.Add(aiLabel.gameObject);
            CardPill(language, 12, new Color(0.17f, 0.19f, 0.24f, 1f), ChipFgColor, aiLabelWidth + 8f, y + 1f, 20f, 8f);
            y += 26f;

            switch (card.Llm.Status)
            {
                case LlmStatus.Success:
                case LlmStatus.Cached:
                {
                    var explanation = card.Llm.Explanation ?? new LlmExplanation(string.Empty, string.Empty, string.Empty);
                    y += CardBlock(explanation.MeaningHere, 20, BodyTextColor, FontStyle.Bold, 0f, y, ContentWidth) + 8f;
                    CardSectionLabel("PLAIN ENGLISH", 0f, y, SectionLabelColor);
                    y += 18f;
                    y += CardBlock(explanation.Rephrase, 16, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth) + 8f;
                    CardSectionLabel("TRANSLATION · " + language.ToUpperInvariant(), 0f, y, SectionLabelColor);
                    y += 18f;
                    y += CardBlock(explanation.Translation, 17, BodyTextColor, FontStyle.Normal, 0f, y, ContentWidth) + 4f;
                    break;
                }

                case LlmStatus.Loading:
                    y += CardBlock("Asking the AI…", 16, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth) + 4f;
                    break;

                case LlmStatus.Error:
                    y += CardBlock("AI error: " + card.Llm.ErrorMessage, 15, new Color(0.86f, 0.45f, 0.40f, 1f), FontStyle.Normal, 0f, y, ContentWidth) + 4f;
                    break;

                default:
                {
                    // Offline: only the keyless translation is a real action (hidden while loading);
                    // the AI explanation needs a key, so show a short note instead of a dead chip.
                    if (card.TranslationStatus != LlmStatus.Loading)
                    {
                        CardActionChip("Translate to " + language, 14, 0f, y, () => _store?.Dispatch(StudyIntent.TranslateTapped.Instance));
                        y += 36f;
                    }

                    var hint = card.Llm.Status == LlmStatus.NotInitialised
                        ? "AI client is not initialised."
                        : "AI explanation is off — add Llm.ApiKey in " + dependencies.ConfigFilePath + ".";
                    DrawTranslationAndHint(card, language, hint, ref y);
                    break;
                }
            }

            y += 10f;

            // DICTIONARY: senses as rows with a coloured part-of-speech chip. Skipped for dragged
            // phrases (WordNet only knows single words; "no dictionary entry for <phrase>" is noise).
            var synonyms = new List<string>();
            if (isPhrase)
            {
                // nothing to show here
            }
            else
            {
            CardSectionLabel("DICTIONARY", 0f, y, SectionLabelColor);
            y += 20f;
            if (card.WordNetStatus == WordNetStatus.Found && card.Senses.Count > 0)
            {
                var shown = 0;
                foreach (var sense in card.Senses)
                {
                    if (shown >= MaxSensesShown)
                    {
                        break;
                    }

                    var glossLines = WrapLines(StudyFormat.Clip(sense.Gloss, StudyFormat.MaxGlossChars), 16, ContentWidth - 70f);
                    var glossHeight = glossLines.Count * 20f;
                    CardPill(sense.PartOfSpeech, 12, PosColor(sense.PartOfSpeech), Color.white, 0f, y + 1f, 22f, 9f);
                    var gloss = CreateText(_cardContent!, "Gloss", 16, BodyTextColor, FontStyle.Normal, TextAnchor.UpperLeft);
                    gloss.horizontalOverflow = HorizontalWrapMode.Overflow;
                    gloss.text = string.Join("\n", glossLines);
                    TopLeft(gloss.rectTransform, 70f, y, ContentWidth - 70f, glossHeight + 2f);
                    _cardObjects.Add(gloss.gameObject);
                    y += Mathf.Max(24f, glossHeight) + 6f;

                    foreach (var synonym in sense.Synonyms)
                    {
                        if (synonyms.Count < 8 && !synonyms.Contains(synonym))
                        {
                            synonyms.Add(synonym);
                        }
                    }

                    shown++;
                }

                // Synonyms may live on senses beyond the two shown: gather them all for the chips.
                foreach (var sense in card.Senses)
                {
                    foreach (var synonym in sense.Synonyms)
                    {
                        if (synonyms.Count < 8 && !synonyms.Contains(synonym))
                        {
                            synonyms.Add(synonym);
                        }
                    }
                }
            }
            else
            {
                var none = card.WordNetStatus == WordNetStatus.Unavailable
                    ? StudyFormat.WordNetUnavailableMessage
                    : "No dictionary entry for \"" + card.Word + "\".";
                y += CardBlock(none, 15, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth) + 4f;
            }
            }

            // SYNONYMS: chips flowing left to right, wrapping.
            if (synonyms.Count > 0)
            {
                y += 6f;
                CardSectionLabel("SYNONYMS", 0f, y, SectionLabelColor);
                y += 20f;
                var cx = 0f;
                foreach (var synonym in synonyms)
                {
                    var chipWidth = Mathf.Min(ContentWidth, (MeasureWidth(synonym, 14, FontStyle.Bold) * 1.06f) + 20f);
                    if (cx > 0f && cx + chipWidth > ContentWidth)
                    {
                        cx = 0f;
                        y += 30f;
                    }

                    CardPill(synonym, 14, ChipBgColor, ChipFgColor, cx, y, 24f, 10f);
                    cx += chipWidth + 6f;
                }

                y += 24f;
            }

            SetCardContentHeight(y + 2f);
        }

        /// <summary>Anchor a rect's top edge at a given height above the panel bottom.</summary>
        private static void TopFromBottom(RectTransform rect, float x, float topAboveBottom, float width, float height)
        {
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(0f, 0f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, topAboveBottom);
            rect.sizeDelta = new Vector2(width, height);
        }

        private bool InDragRange(int list, int index)
        {
            if (_dragList != list || _dragCurrent < 0 || _dragAnchor < 0)
            {
                return false;
            }

            var lo = Mathf.Min(_dragAnchor, _dragCurrent);
            var hi = Mathf.Max(_dragAnchor, _dragCurrent);
            return index >= lo && index <= hi;
        }

        private void RefreshChipColors(StudyState state)
        {
            for (var i = 0; i < _chips.Count; i++)
            {
                _chips[i].Label.color = InDragRange(1, i) || i == _hovered ? HighlightColor : ReplyOrange;
            }

            var card = state.Card;
            var newestSeq = state.Transcript.Count > 0 ? state.Transcript[state.Transcript.Count - 1].Seq : -1;
            for (var i = 0; i < _tChips.Count; i++)
            {
                var chip = _tChips[i];
                Color color;
                if (InDragRange(0, i) || i == _tHovered)
                {
                    color = HighlightColor;
                }
                else if (card != null && chip.Word == card.Word && StudyReducer.SameLine(chip.Line, card.Line))
                {
                    color = GoldColor;
                }
                else
                {
                    color = chip.Seq == newestSeq ? CurrentTextColor : HistoryColor;
                }

                chip.Label.color = color;
            }
        }

        // ------------------------------------------------------------------ replies block

        private void RebuildReplies(IReadOnlyList<DialogueLine> options)
        {
            foreach (var go in _chipObjects)
            {
                if (go != null)
                {
                    UnityEngine.Object.Destroy(go);
                }
            }

            _chipObjects.Clear();
            _chips.Clear();
            _dragList = -1;
            _dragAnchor = -1;
            _dragCurrent = -1;

            if (options.Count == 0)
            {
                _repliesPlaceholderText!.gameObject.SetActive(true);
                UpdateRepliesHeight(28f);
                return;
            }

            _repliesPlaceholderText!.gameObject.SetActive(false);

            const float spaceWidth = ReplyFontSize * 0.30f;
            const float maxWidth = ReplyContentWidth;
            const float lineHeight = ReplyLineHeight;
            var y = 0f;

            for (var i = 0; i < options.Count; i++)
            {
                var line = options[i];
                var x = 0f;

                // "1." marker in cream, like the game's numbered reply list.
                var marker = CreateText(_repliesArea!, "ReplyNo", ReplyFontSize, TextColor, FontStyle.Normal, TextAnchor.UpperLeft);
                marker.horizontalOverflow = HorizontalWrapMode.Overflow;
                marker.text = (i + 1) + ".";
                var markerWidth = marker.preferredWidth;
                TopLeft(marker.rectTransform, x, y, markerWidth + 2f, lineHeight);
                _chipObjects.Add(marker.gameObject);
                x += markerWidth + 8f;

                // Orange "- " before the option text, like the game's reply list.
                var dash = CreateText(_repliesArea!, "ReplyDash", ReplyFontSize, ReplyOrange, FontStyle.Normal, TextAnchor.UpperLeft);
                dash.horizontalOverflow = HorizontalWrapMode.Overflow;
                dash.text = "- ";
                var dashWidth = dash.preferredWidth;
                TopLeft(dash.rectTransform, x, y, dashWidth + 2f, lineHeight);
                _chipObjects.Add(dash.gameObject);
                x += dashWidth;
                var indent = x;

                foreach (var token in DialogueTokenizer.Tokenize(line.Text))
                {
                    if (token.Kind == TokenKind.Whitespace)
                    {
                        x += spaceWidth;
                        continue;
                    }

                    var label = CreateText(_repliesArea!, "ReplyTok", ReplyFontSize, ReplyOrange, FontStyle.Normal, TextAnchor.UpperLeft);
                    label.horizontalOverflow = HorizontalWrapMode.Overflow;
                    label.text = token.Text;
                    var width = label.preferredWidth;
                    if (x > indent && x + width > maxWidth)
                    {
                        x = indent;
                        y += lineHeight;
                    }

                    if (token.Kind == TokenKind.Word)
                    {
                        TopLeft(label.rectTransform, x, y, width + 8f, lineHeight);
                        _chips.Add(new Chip { Rect = label.rectTransform, Label = label, Word = token.Text, Line = line, Seq = 0, Start = token.Start, End = token.Start + token.Length });
                    }
                    else
                    {
                        TopLeft(label.rectTransform, x, y, width, lineHeight);
                    }

                    _chipObjects.Add(label.gameObject);
                    x += width;
                }

                y += lineHeight;
            }

            UpdateRepliesHeight(Mathf.Max(y, 28f));
        }

        private void UpdateRepliesHeight(float height)
        {
            _repliesHeight = height;
            if (_repliesArea != null)
            {
                _repliesArea.sizeDelta = new Vector2(ReplyContentWidth, height);
            }

            ApplyBottomLayout();
            _transcriptDirty = true;
        }

        /// <summary>
        /// Replies stay near the panel's bottom edge like the game's option list (222 px bottom
        /// gap, the same gap the game's log keeps above its HUD buttons). The transcript fills the
        /// space between the top (below an open card, if any) and the replies block.
        /// </summary>
        /// <summary>
        /// Bottom gap under the replies: normally 64 units (the same breathing room the game's log
        /// keeps above its HUD) but reduced on short panels (ultrawide aspect ratios) so a long
        /// reply list can never run off the top of the panel.
        /// </summary>
        private float EffectiveRepliesBottom(float panelHeight)
        {
            return Mathf.Min(RepliesBottomNoCard, Mathf.Max(12f, panelHeight - _repliesHeight - 12f));
        }

        private void ApplyBottomLayout()
        {
            var panelHeight = _panelRect != null ? _panelRect.rect.height : 1080f;
            var repliesBottom = EffectiveRepliesBottom(panelHeight);
            if (_repliesArea != null)
            {
                var pos = _repliesArea.anchoredPosition;
                _repliesArea.anchoredPosition = new Vector2(Pad + ReplyIndent, repliesBottom);
            }

            if (_viewportRect != null)
            {
                _viewportRect.offsetMin = new Vector2(Pad, repliesBottom + _repliesHeight + RepliesGap);
                _viewportRect.offsetMax = new Vector2(Pad + ContentWidth, -_viewportTop);
            }

            // Footer button sits in the gap just under the replies; hidden when there is no gap.
            if (_sentenceBtnRect != null)
            {
                var btnY = repliesBottom - 34f;
                var showBtn = btnY >= 2f && !_cardCoversReplies;
                if (_sentenceBtnRect.gameObject.activeSelf != showBtn)
                {
                    _sentenceBtnRect.gameObject.SetActive(showBtn);
                }

                if (showBtn)
                {
                    BottomLeft(_sentenceBtnRect, Pad, btnY, _sentenceBtnRect.sizeDelta.x, 26f);
                }
            }
        }

        // ------------------------------------------------------------------ transcript (chat)

        private float MeasureWidth(string text, int fontSize, FontStyle style = FontStyle.Normal)
        {
            var key = fontSize.ToString(CultureInfo.InvariantCulture) + "|" + (int)style + "|" + text;
            if (_tokenWidths.TryGetValue(key, out var width))
            {
                return width;
            }

            _measureText!.fontSize = fontSize;
            _measureText.fontStyle = style;
            _measureText.text = text;
            width = _measureText.preferredWidth;
            _tokenWidths[key] = width;
            return width;
        }

        private static string EntryPrefix(TranscriptEntry entry)
        {
            var speaker = entry.Line.Speaker.Length > 0 ? entry.Line.Speaker.ToUpperInvariant() : "???";
            return speaker + " — ";
        }

        private float MeasureEntryHeight(TranscriptEntry entry, bool newest)
        {
            var size = newest ? CurrentFontSize : HistoryFontSize;
            var lineHeight = newest ? CurrentLineHeight : HistoryLineHeight;
            var lines = 1;
            var x = 0f;

            // Speaker prefix ("KIM KITSURAGI — ") is one unbreakable piece at the start of the line.
            var prefixWidth = MeasureWidth(EntryPrefix(entry), size, _serifFont ? FontStyle.Normal : FontStyle.Bold);
            if (prefixWidth > ContentWidth)
            {
                lines += (int)(prefixWidth / (ContentWidth - ContinuationIndent));
                x = prefixWidth % (ContentWidth - ContinuationIndent);
            }
            else
            {
                x = prefixWidth;
            }

            foreach (var token in DialogueTokenizer.Tokenize(entry.Line.Text))
            {
                if (token.Kind == TokenKind.Whitespace)
                {
                    x += size * 0.30f;
                    continue;
                }

                var width = MeasureWidth(token.Text, size);
                if (x > 0f && x + width > ContentWidth)
                {
                    lines++;
                    x = ContinuationIndent;
                }

                x += width;
            }

            return (lines * lineHeight) + EntryGap;
        }

        private void ClearTranscriptObjects()
        {
            foreach (var go in _tObjects)
            {
                if (go != null)
                {
                    UnityEngine.Object.Destroy(go);
                }
            }

            _tObjects.Clear();
            _tChips.Clear();
        }

        private void RebuildTranscript(StudyState state)
        {
            _transcriptDirty = false;
            ClearTranscriptObjects();
            _tHovered = -1;
            _dragList = -1;
            _dragAnchor = -1;
            _dragCurrent = -1;

            var entries = state.Transcript;
            var count = entries.Count;
            var tops = new float[count];
            var heights = new float[count];
            var total = 0f;

            if (count == 0)
            {
                _placeholderText!.gameObject.SetActive(true);
                _contentRect!.sizeDelta = new Vector2(ContentWidth, 1f);
                _contentRect.anchoredPosition = Vector2.zero;
            }
            else
            {
                _placeholderText!.gameObject.SetActive(false);
                var y = 0f;
                for (var i = 0; i < count; i++)
                {
                    var height = MeasureEntryHeight(entries[i], i == count - 1);
                    tops[i] = y;
                    heights[i] = height;
                    y += height;
                }

                total = y;
            }

            // Vertical layout: replies at the bottom (222 px gap like the game's option list), the
            // log above them (bottom-aligned), and an open card directly above the log block - not
            // pinned to the panel top. If log + card do not both fit, the log viewport shrinks so
            // the card stays right above the visible log.
            var panelHeight = _panelRect != null ? _panelRect.rect.height : 1080f;
            var repliesBottom = EffectiveRepliesBottom(panelHeight);
            var bottomOffset = repliesBottom + _repliesHeight + RepliesGap;
            var available = panelHeight - ViewportTopOffset - bottomOffset;
            _cardCoversReplies = false;
            if (_cardVisible)
            {
                // Short card: it sits above the log and the log stays visible below it. Tall card:
                // it gets the whole space above the replies (the log hides while the card is open)
                // so most answers fit without any scrolling; only a card taller than that scrolls.
                // On cramped screens (short panels, ultrawide aspect ratios + long replies) the
                // card instead takes the whole panel and covers the replies block, which returns
                // as soon as the card is closed.
                var fitsWithLog = total + CardLogGap + _cardContentHeight <= available;
                var aboveOnly = available - CardLogGap;
                if (fitsWithLog)
                {
                    ApplyCardBounds(_cardContentHeight);
                    _viewportTop = ViewportTopOffset;
                    PositionCard(bottomOffset + total + CardLogGap);
                }
                else if (aboveOnly >= CardFullPanelBelow)
                {
                    ApplyCardBounds(aboveOnly);
                    _viewportTop = panelHeight - bottomOffset; // log viewport height 0: hidden
                    PositionCard(bottomOffset + CardLogGap);
                }
                else
                {
                    ApplyCardBounds(panelHeight - ViewportTopOffset - 8f);
                    _viewportTop = panelHeight - bottomOffset; // log hidden
                    PositionCard(panelHeight - ViewportTopOffset - _cardHeight);
                    _cardCoversReplies = true;
                }
            }
            else
            {
                _viewportTop = ViewportTopOffset;
            }

            if (_repliesArea != null && _repliesArea.gameObject.activeSelf == _cardCoversReplies)
            {
                _repliesArea.gameObject.SetActive(!_cardCoversReplies);
            }

            ApplyBottomLayout();
            var viewportHeight = _viewportRect!.rect.height;

            // Pill: rounded chip at the bottom-right just above the replies block (out of the way
            // of the oldest visible line the reader is looking at); at the panel bottom when the
            // card covers the replies.
            if (_pillRect != null)
            {
                var pillTop = _cardCoversReplies ? panelHeight - 42f : panelHeight - bottomOffset - 38f;
                TopLeft(_pillRect, PanelWidth - Pad - 2f - _pillWidth, pillTop, _pillWidth, 30f);
            }

            if (viewportHeight < 24f)
            {
                // The card covers the log area: nothing of the transcript is visible right now.
                _maxScroll = 0f;
                ClearTranscriptObjects();
                if (_placeholderText != null)
                {
                    _placeholderText.gameObject.SetActive(false);
                }

                if (_scrollTrackGo != null && _scrollTrackGo.activeSelf)
                {
                    _scrollTrackGo.SetActive(false);
                }

                return;
            }

            if (count == 0)
            {
                _maxScroll = 0f;
                _scrollPos = 0f;
                UpdateScrollbar(viewportHeight);
                return;
            }

            _maxScroll = Math.Max(0f, total - viewportHeight);
            if (float.IsNaN(_scrollPos) || _scrollPos > _maxScroll)
            {
                _scrollPos = _maxScroll; // includes the float.MaxValue "follow" sentinel
            }

            _contentRect!.sizeDelta = new Vector2(ContentWidth, Math.Max(total, 1f));

            // Short transcript: sit at the bottom of the viewport, right above the replies.
            var bottomAligned = total < viewportHeight;
            var contentOffset = bottomAligned ? -(viewportHeight - total) : _scrollPos;
            _contentRect.anchoredPosition = new Vector2(0f, contentOffset);

            var viewTop = _scrollPos;
            var viewBottom = _scrollPos + viewportHeight;
            for (var i = 0; i < count; i++)
            {
                if (tops[i] + heights[i] < viewTop - EntryBuffer)
                {
                    continue;
                }

                if (tops[i] > viewBottom + EntryBuffer)
                {
                    break;
                }

                BuildEntryView(entries, i, tops[i]);
            }

            UpdateScrollbar(viewportHeight);
        }

        private void UpdateScrollbar(float viewportHeight)
        {
            if (_scrollTrackGo == null || _scrollThumbRect == null)
            {
                return;
            }

            var hasOverflow = _maxScroll > 1f;
            if (_scrollTrackGo.activeSelf != hasOverflow)
            {
                _scrollTrackGo.SetActive(hasOverflow);
            }

            if (!hasOverflow)
            {
                return;
            }

            var trackHeight = Mathf.Max(1f, viewportHeight - 52f);
            var thumbHeight = Mathf.Clamp(trackHeight * (viewportHeight / (viewportHeight + _maxScroll)), 18f, trackHeight);
            var progress = _maxScroll > 0f ? Mathf.Clamp01(_scrollPos / _maxScroll) : 1f;
            _scrollThumbRect.sizeDelta = new Vector2(5f, thumbHeight);
            _scrollThumbRect.anchoredPosition = new Vector2(0f, -progress * (trackHeight - thumbHeight));
        }

        private void BuildEntryView(IReadOnlyList<TranscriptEntry> entries, int index, float top)
        {
            var entry = entries[index];
            var newest = index == entries.Count - 1;
            var size = newest ? CurrentFontSize : HistoryFontSize;
            var lineHeight = newest ? CurrentLineHeight : HistoryLineHeight;
            var color = newest ? CurrentTextColor : HistoryColor;
            var y = top;

            // Speaker prefix, bold caps, inline like "KIM KITSURAGI — ".
            var prefixStyle = _serifFont ? FontStyle.Normal : FontStyle.Bold;
            var prefix = CreateText(_contentRect!, "Speaker", size, color, prefixStyle, TextAnchor.UpperLeft);
            prefix.horizontalOverflow = HorizontalWrapMode.Overflow;
            prefix.text = EntryPrefix(entry);
            var prefixWidth = MeasureWidth(prefix.text, size, prefixStyle);
            var x = 0f;
            if (prefixWidth > ContentWidth)
            {
                var wraps = (int)(prefixWidth / (ContentWidth - ContinuationIndent));
                y += wraps * lineHeight;
                x = prefixWidth % (ContentWidth - ContinuationIndent);
                TopLeft(prefix.rectTransform, 0f, y, ContentWidth, lineHeight);
            }
            else
            {
                TopLeft(prefix.rectTransform, 0f, y, prefixWidth + 4f, lineHeight);
                x = prefixWidth;
            }

            _tObjects.Add(prefix.gameObject);

            foreach (var token in DialogueTokenizer.Tokenize(entry.Line.Text))
            {
                if (token.Kind == TokenKind.Whitespace)
                {
                    x += size * 0.30f;
                    continue;
                }

                var width = MeasureWidth(token.Text, size);
                if (x > 0f && x + width > ContentWidth)
                {
                    x = ContinuationIndent;
                    y += lineHeight;
                }

                var label = CreateText(_contentRect!, "Tok", size, color, FontStyle.Normal, TextAnchor.UpperLeft);
                label.horizontalOverflow = HorizontalWrapMode.Overflow;
                label.text = token.Text;
                if (token.Kind == TokenKind.Word)
                {
                    TopLeft(label.rectTransform, x, y, width + 8f, lineHeight);
                    _tChips.Add(new Chip
                    {
                        Rect = label.rectTransform,
                        Label = label,
                        Word = token.Text,
                        Line = entry.Line,
                        Seq = entry.Seq,
                        Start = token.Start,
                        End = token.Start + token.Length,
                    });
                }
                else
                {
                    TopLeft(label.rectTransform, x, y, width, lineHeight);
                }

                _tObjects.Add(label.gameObject);
                x += width;
            }
        }

        // ------------------------------------------------------------------ pointer and keys

        private void UpdatePointerAndKeys()
        {
            var state = _store!.State;
            var mouse = new Vector2(Input.mousePosition.x, Input.mousePosition.y);

            if (UpdateCardButtons(mouse))
            {
                return;
            }

            // Footer "Sentence card" / "Next sentence" button: opens or cycles the sentence card.
            if (_sentenceBtnRect != null && _sentenceBtnRect.gameObject.activeSelf && !_cardCoversReplies)
            {
                var btnOver = RectTransformUtility.RectangleContainsScreenPoint(_sentenceBtnRect, mouse, null);
                if (btnOver != _sentenceBtnHover)
                {
                    _sentenceBtnHover = btnOver;
                    RefreshSentenceButtonVisuals();
                }

                if (btnOver && Input.GetMouseButtonDown(0))
                {
                    RequestSentence(state);
                    return;
                }
            }

            // Jump pill.
            if (_pillGo != null && _pillGo.activeSelf && _pillRect != null)
            {
                var pillOver = RectTransformUtility.RectangleContainsScreenPoint(_pillRect, mouse, null);
                if (pillOver != _pillHovered)
                {
                    _pillHovered = pillOver;
                    _pillText!.color = pillOver ? HighlightColor : GoldColor;
                }

                if (pillOver && Input.GetMouseButtonDown(0))
                {
                    JumpToLatest();
                    return;
                }
            }

            // "more" cue on a clipped card: click scrolls the card down one step.
            if (_cardMoreGo != null && _cardMoreGo.activeSelf && _cardMoreRect != null &&
                RectTransformUtility.RectangleContainsScreenPoint(_cardMoreRect, mouse, null))
            {
                if (Input.GetMouseButtonDown(0))
                {
                    ScrollCardBy(140f);
                    return;
                }
            }

            // Word chips: transcript first (only inside the visible viewport - RectMask2D clips the
            // chip rects but hit-testing does not), then the reply options.
            var overViewport = _viewportRect != null && RectTransformUtility.RectangleContainsScreenPoint(_viewportRect, mouse, null);
            var tHover = -1;
            if (overViewport)
            {
                for (var i = 0; i < _tChips.Count; i++)
                {
                    if (RectTransformUtility.RectangleContainsScreenPoint(_tChips[i].Rect, mouse, null))
                    {
                        tHover = i;
                        break;
                    }
                }
            }

            var rHover = -1;
            if (tHover < 0)
            {
                for (var i = 0; i < _chips.Count; i++)
                {
                    if (RectTransformUtility.RectangleContainsScreenPoint(_chips[i].Rect, mouse, null))
                    {
                        rHover = i;
                        break;
                    }
                }
            }

            if (tHover != _tHovered || rHover != _hovered)
            {
                _tHovered = tHover;
                _hovered = rHover;
                RefreshChipColors(state);
            }

            // Click = word card; drag from one word to another in the same line = phrase card.
            // A press is resolved on mouse-up so both gestures share the same detection.
            if (Input.GetMouseButtonDown(0))
            {
                if (tHover >= 0)
                {
                    _dragList = 0;
                    _dragAnchor = tHover;
                    _dragCurrent = tHover;
                }
                else if (rHover >= 0)
                {
                    _dragList = 1;
                    _dragAnchor = rHover;
                    _dragCurrent = rHover;
                }
                else
                {
                    _dragList = -1;
                    _dragAnchor = -1;
                    _dragCurrent = -1;
                }
            }

            if (_dragList >= 0 && Input.GetMouseButton(0))
            {
                var cur = _dragList == 0 ? tHover : rHover;
                var next = _dragCurrent;
                if (cur < 0)
                {
                    next = -1; // dragged off the words: cancel
                }
                else if (cur == _dragAnchor)
                {
                    next = _dragAnchor;
                }
                else
                {
                    var a = _dragList == 0 ? _tChips[_dragAnchor] : _chips[_dragAnchor];
                    var b = _dragList == 0 ? _tChips[cur] : _chips[cur];
                    next = StudyReducer.SameLine(a.Line, b.Line) ? cur : -1;
                }

                if (next != _dragCurrent)
                {
                    _dragCurrent = next;
                    RefreshChipColors(state);
                }
            }

            if (_dragList >= 0 && Input.GetMouseButtonUp(0))
            {
                var list = _dragList;
                var anchor = _dragAnchor;
                var current = _dragCurrent;
                _dragList = -1;
                _dragAnchor = -1;
                _dragCurrent = -1;
                RefreshChipColors(state);

                if (anchor >= 0 && current >= 0)
                {
                    var chips = list == 0 ? _tChips : _chips;
                    if (current == anchor)
                    {
                        ClickChip(chips[anchor]);
                    }
                    else
                    {
                        SelectRange(chips[anchor], chips[current]);
                    }
                }
            }

            // Wheel: over a clipped card it scrolls the card wherever the pointer is over the card;
            // over the log viewport it scrolls the log; anywhere else on the panel while the card
            // is clipped it still scrolls the card (no need to aim at the card itself).
            var overCard = _cardVisible && _cardViewportRect != null && RectTransformUtility.RectangleContainsScreenPoint(_cardViewportRect, mouse, null);
            var overPanel = _panelRect != null && RectTransformUtility.RectangleContainsScreenPoint(_panelRect, mouse, null);
            var cardScrollable = _cardVisible && _cardContentHeight > _cardHeight + 0.5f;
            var wheel = Input.mouseScrollDelta.y;
            if (Mathf.Abs(wheel) > 0.01f)
            {
                if (overCard)
                {
                    ScrollCardBy(-wheel * 60f);
                }
                else if (overViewport)
                {
                    ScrollBy(-wheel * 3f * HistoryLineHeight);
                }
                else if (overPanel && cardScrollable)
                {
                    ScrollCardBy(-wheel * 60f);
                }
            }

            // Scroll keys only while the pointer is over the panel or a card is open.
            if (overPanel || state.Card != null)
            {
                var cardPage = Mathf.Max(60f, _cardHeight - 50f);
                var page = Mathf.Max(60f, (_viewportRect != null ? _viewportRect.rect.height : 300f) - 70f);
                if (Input.GetKeyDown(KeyCode.UpArrow))
                {
                    if (cardScrollable) { ScrollCardBy(-56f); } else { ScrollBy(-HistoryLineHeight); }
                }
                else if (Input.GetKeyDown(KeyCode.DownArrow))
                {
                    if (cardScrollable) { ScrollCardBy(56f); } else { ScrollBy(HistoryLineHeight); }
                }
                else if (Input.GetKeyDown(KeyCode.PageUp))
                {
                    if (cardScrollable) { ScrollCardBy(-cardPage); } else { ScrollBy(-page); }
                }
                else if (Input.GetKeyDown(KeyCode.PageDown))
                {
                    if (cardScrollable) { ScrollCardBy(cardPage); } else { ScrollBy(page); }
                }
                else if (Input.GetKeyDown(KeyCode.Home))
                {
                    if (cardScrollable) { ScrollCardBy(-_cardContentHeight); } else { ScrollTo(0f); }
                }
                else if (Input.GetKeyDown(KeyCode.End))
                {
                    if (cardScrollable) { ScrollCardBy(_cardContentHeight); } else { JumpToLatest(); }
                }
                else if (Input.GetKeyDown(KeyCode.S))
                {
                    RequestSentence(state);
                }
                else if (Input.GetKeyDown(KeyCode.T))
                {
                    if (state.Card != null && (state.Card.TranslationStatus == null || state.Card.TranslationStatus == LlmStatus.Error))
                    {
                        _store!.Dispatch(StudyIntent.TranslateTapped.Instance);
                    }
                }
            }
        }

        /// <summary>Hover + click for the card's action chips (Translate / Explain grammar).</summary>
        private bool UpdateCardButtons(Vector2 mouse)
        {
            if (!_cardVisible || _cardButtons.Count == 0 || _dragList >= 0)
            {
                SetCardButtonHover(-1);
                return false;
            }

            // Chips live inside the masked/scrolled card viewport: a chip scrolled out of the
            // visible card must neither highlight nor swallow clicks meant for the panel below.
            var overCard = _cardViewportRect != null && RectTransformUtility.RectangleContainsScreenPoint(_cardViewportRect, mouse, null);
            if (!overCard)
            {
                SetCardButtonHover(-1);
                return false;
            }

            var over = -1;
            for (var i = 0; i < _cardButtons.Count; i++)
            {
                if (RectTransformUtility.RectangleContainsScreenPoint(_cardButtons[i].Rect, mouse, null))
                {
                    over = i;
                    break;
                }
            }

            SetCardButtonHover(over);

            if (over >= 0 && Input.GetMouseButtonDown(0))
            {
                _cardButtons[over].OnClick?.Invoke();
                return true;
            }

            return false;
        }

        private void SetCardButtonHover(int over)
        {
            if (over == _cardButtonHover)
            {
                return;
            }

            _cardButtonHover = over;
            for (var i = 0; i < _cardButtons.Count; i++)
            {
                _cardButtons[i].Background.color = i == over ? _cardButtons[i].Hover : _cardButtons[i].Normal;
            }
        }

        /// <summary>S key: sentence card for the focused card's line, else the newest line (cycles sentences).</summary>
        private void RequestSentence(StudyState state)
        {
            var line = state.Card != null ? state.Card.Line : state.Line;
            if (line == null)
            {
                return;
            }

            _store!.Dispatch(new StudyIntent.SentenceRequested(line, state.Card != null ? state.CardAnchorSeq : null));
        }

        private void SelectRange(Chip a, Chip b)
        {
            if (!StudyReducer.SameLine(a.Line, b.Line))
            {
                return;
            }

            var text = a.Line.Text;
            var start = Mathf.Clamp(Mathf.Min(a.Start, b.Start), 0, text.Length);
            var end = Mathf.Clamp(Mathf.Max(a.End, b.End), start, text.Length);
            var phrase = text.Substring(start, end - start).Trim();
            if (phrase.Length == 0 || phrase.IndexOf(' ') < 0)
            {
                ClickChip(a);
                return;
            }

            Plugin.Logger.LogInfo($"Phrase selected: \"{phrase}\" in {a.Line.Key}");
            _store!.Dispatch(new StudyIntent.WordTapped(a.Line, phrase, a.Seq > 0 ? a.Seq : (int?)null));
        }

        private void ClickChip(Chip chip)
        {
            var state = _store!.State;
            if (state.Card != null && state.Card.Word == chip.Word && StudyReducer.SameLine(state.Card.Line, chip.Line))
            {
                Plugin.Logger.LogInfo("Same word clicked again: dismissing card");
                _store.Dispatch(StudyIntent.DismissCard.Instance);
                return;
            }

            _store.Dispatch(new StudyIntent.WordTapped(chip.Line, chip.Word, chip.Seq > 0 ? chip.Seq : (int?)null));
        }

        private void ScrollBy(float delta) => ScrollTo(_scrollPos + delta);

        private void ScrollTo(float target)
        {
            var state = _store!.State;
            if (_maxScroll <= 0f)
            {
                if (!state.Follow || state.Unseen > 0)
                {
                    _store.Dispatch(StudyIntent.FollowLatest.Instance);
                }

                return;
            }

            var clamped = Mathf.Clamp(target, 0f, _maxScroll);
            var atBottom = clamped >= _maxScroll - FollowBottomThreshold;
            _scrollPos = clamped;
            _transcriptDirty = true;
            if (atBottom)
            {
                if (!state.Follow || state.Unseen > 0)
                {
                    _store.Dispatch(StudyIntent.FollowLatest.Instance);
                }
                else
                {
                    RebuildTranscript(_store.State);
                }
            }
            else if (state.Follow || state.CardHeld)
            {
                _store.Dispatch(new StudyIntent.BrowseStarted(BrowseReason.ScrollUp));
            }
            else
            {
                RebuildTranscript(_store.State);
            }
        }

        private void JumpToLatest()
        {
            var state = _store!.State;
            if (!state.Follow || state.Unseen > 0)
            {
                _store.Dispatch(StudyIntent.FollowLatest.Instance);
            }
            else
            {
                _scrollPos = _maxScroll;
                _transcriptDirty = true;
                RebuildTranscript(state);
            }
        }

        private static bool IsCardFromEarlierLine(StudyState state)
        {
            if (state.Card == null || StudyReducer.SameLine(state.Line, state.Card.Line))
            {
                return false;
            }

            var transcript = state.Transcript;
            for (var i = 0; i < transcript.Count; i++)
            {
                if (StudyReducer.SameLine(transcript[i].Line, state.Card.Line))
                {
                    return true;
                }
            }

            return false;
        }

        // ------------------------------------------------------------------ HUD entry point

        /// <summary>Vertical alpha ramp (transparent at the top, opaque at the bottom) for the card fade.</summary>
        private static Sprite BuildFadeSprite()
        {
            const int w = 4;
            const int h = 64;
            var texture = new Texture2D(w, h, TextureFormat.RGBA32, false);
            texture.filterMode = FilterMode.Bilinear;
            texture.wrapMode = TextureWrapMode.Clamp;
            var pixels = new Color32[w * h];
            for (var y = 0; y < h; y++)
            {
                // Texture row 0 is the bottom: opaque there, fading to transparent at the top.
                var t = 1f - (float)y / (h - 1);
                var alpha = (byte)Mathf.RoundToInt(Mathf.Clamp01(t * t) * 255f);
                for (var x = 0; x < w; x++)
                {
                    pixels[y * w + x] = new Color32(255, 255, 255, alpha);
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return Sprite.Create(texture, new Rect(0f, 0f, w, h), new Vector2(0f, 0f), 1f, 0, SpriteMeshType.FullRect);
        }

        /// <summary>
        /// Strip piece that extends the game's dark HUD strip to the left so the study button sits
        /// in the same strip as the game's own icons: near-black translucent fill, a slightly
        /// rising ragged top edge, lighter top/bottom rims, faint noise and scratches.
        /// 100 units wide x 82 units tall at 1.65 px per unit.
        /// </summary>
        private static Sprite BuildHudStripSprite()
        {
            const int w = 165;
            const int h = 135;
            var texture = new Texture2D(w, h, TextureFormat.RGBA32, false);
            texture.filterMode = FilterMode.Bilinear;
            texture.wrapMode = TextureWrapMode.Clamp;
            var pixels = new Color32[w * h];

            // Top edge height (px above the bottom of the texture) rises slightly to the right,
            // matching the game's strip whose top edge climbs ~1.5 px across our piece.
            var rng = new System.Random(20241227);
            float[] topEdge = new float[w];
            for (var x = 0; x < w; x++)
            {
                var t = (float)x / (w - 1);
                topEdge[x] = 134.1f + 0.4f * t + ((float)rng.NextDouble() - 0.5f) * 0.7f;
            }

            // A couple of small wear nicks on the top edge.
            for (var i = 0; i < 3; i++)
            {
                var cx = rng.Next(12, w - 12);
                var depth = 1.2f + (float)rng.NextDouble() * 1.6f;
                for (var dx = -4; dx <= 4; dx++)
                {
                    topEdge[cx + dx] -= depth * (1f - Mathf.Abs(dx) / 5f);
                }
            }

            var cloud = new float[w * h];
            for (var i = 0; i < cloud.Length; i++)
            {
                cloud[i] = (float)rng.NextDouble();
            }

            // A few faint scratches in the left half, like the game's strip.
            var scratches = new (float X0, float Y0, float X1, float Y1, float Strength)[]
            {
                (14f, 92f, 58f, 74f, 0.50f),
                (22f, 70f, 62f, 96f, 0.42f),
                (48f, 40f, 96f, 22f, 0.34f),
                (8f, 52f, 34f, 44f, 0.30f),
            };

            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var top = topEdge[x];
                    var coverage = Mathf.Clamp01(top - y + 0.5f);
                    if (coverage <= 0f)
                    {
                        pixels[y * w + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    // Base fill a touch darker than the game's 18,18,20 so the translucent
                    // composite lands on ~18 over the snowy world.
                    var r = 16f;
                    var g = 16f;
                    var b = 18f;

                    // Subtle cloudy variation.
                    var n = cloud[y * w + x] * 0.55f + cloud[((y / 3) * w + (x / 3)) % cloud.Length] * 0.45f;
                    r += (n - 0.5f) * 3.2f;
                    g += (n - 0.5f) * 3.2f;
                    b += (n - 0.5f) * 3.4f;

                    // Lighter rim along the top edge and along the bottom edge (observed 24-26).
                    var fromTop = top - y;
                    if (fromTop < 3.5f)
                    {
                        var k = (1f - fromTop / 3.5f) * 4f;
                        r += k;
                        g += k;
                        b += k;
                    }

                    if (y < 6)
                    {
                        var k = (1f - y / 6f) * 4f;
                        r += k;
                        g += k;
                        b += k;
                    }

                    // Scratches.
                    foreach (var sc in scratches)
                    {
                        var dx = sc.X1 - sc.X0;
                        var dy = sc.Y1 - sc.Y0;
                        var len2 = dx * dx + dy * dy;
                        var t = Mathf.Clamp01(((x - sc.X0) * dx + (y - sc.Y0) * dy) / len2);
                        var px = sc.X0 + dx * t;
                        var py = sc.Y0 + dy * t;
                        var d = Mathf.Sqrt((x - px) * (x - px) + (y - py) * (y - py));
                        if (d < 1.2f)
                        {
                            var k = (1f - d / 1.2f) * sc.Strength;
                            r += 46f * k;
                            g += 45f * k;
                            b += 42f * k;
                        }
                    }

                    // Fade the last 10 units at the right edge so the piece melts into the game's
                    // strip (which continues underneath from 715 units to the right).
                    var fade = Mathf.Clamp01((w - 1 - x) / 16f);
                    var alpha = (byte)Mathf.RoundToInt(249f * coverage * fade);
                    pixels[y * w + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(r), 0f, 255f),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(g), 0f, 255f),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(b), 0f, 255f),
                        alpha);
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return Sprite.Create(texture, new Rect(0f, 0f, w, h), new Vector2(1f, 0f), 1.6465f, 0, SpriteMeshType.FullRect);
        }

        /// <summary>
        /// Line-art open book icon in the same thin warm-grey outline style as the game's HUD icons
        /// (thought cabinet squares, briefcase, journal, diamond). Drawn as a white alpha mask from
        /// signed distances to strokes, then tinted with Image.color. 144 px for a 44-unit icon.
        /// </summary>
        private static Sprite BuildBookIconSprite()
        {
            const int size = 144;
            const float scale = size / 100f; // design space is 0..100
            const float halfWidth = 1.8f;    // stroke half-width in texture px (~1.5 units on screen)

            var segments = new List<Vector4>();
            var leftTop = new[] { new Vector2(11f, 31f), new Vector2(28f, 25f), new Vector2(48.5f, 23f) };
            var leftBottom = new[] { new Vector2(48.5f, 83f), new Vector2(28f, 79f), new Vector2(11f, 85f) };
            var rightTop = new[] { new Vector2(51.5f, 23f), new Vector2(72f, 25f), new Vector2(89f, 31f) };
            var rightBottom = new[] { new Vector2(89f, 85f), new Vector2(72f, 79f), new Vector2(51.5f, 83f) };

            void AddLine(Vector2 a, Vector2 b) => segments.Add(new Vector4(a.x, a.y, b.x, b.y));
            void AddCurve(Vector2[] pts, int steps)
            {
                for (var i = 0; i < steps; i++)
                {
                    var t0 = (float)i / steps;
                    var t1 = (float)(i + 1) / steps;
                    // Quadratic Bezier through the three points.
                    Vector2 P(float t) => new Vector2(
                        (1 - t) * (1 - t) * pts[0].x + 2 * (1 - t) * t * pts[1].x + t * t * pts[2].x,
                        (1 - t) * (1 - t) * pts[0].y + 2 * (1 - t) * t * pts[1].y + t * t * pts[2].y);
                    AddLine(P(t0), P(t1));
                }
            }

            // Left page: outer edge, top and bottom curves, spine.
            AddLine(new Vector2(11f, 85f), new Vector2(11f, 31f));
            AddCurve(leftTop, 10);
            AddLine(new Vector2(48.5f, 23f), new Vector2(48.5f, 83f));
            AddCurve(leftBottom, 10);
            // Right page.
            AddLine(new Vector2(89f, 31f), new Vector2(89f, 85f));
            AddCurve(rightTop, 10);
            AddLine(new Vector2(51.5f, 23f), new Vector2(51.5f, 83f));
            AddCurve(rightBottom, 10);

            // Two lines of text on each page.
            AddLine(new Vector2(19f, 46f), new Vector2(40f, 43.5f));
            AddLine(new Vector2(19f, 58f), new Vector2(40f, 55.5f));
            AddLine(new Vector2(60f, 43.5f), new Vector2(81f, 46f));
            AddLine(new Vector2(60f, 55.5f), new Vector2(81f, 58f));

            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            texture.filterMode = FilterMode.Bilinear;
            texture.wrapMode = TextureWrapMode.Clamp;
            var pixels = new Color32[size * size];
            for (var py = 0; py < size; py++)
            {
                for (var px = 0; px < size; px++)
                {
                    var x = (px + 0.5f) / scale;
                    var y = (py + 0.5f) / scale;
                    var best = float.MaxValue;
                    for (var i = 0; i < segments.Count; i++)
                    {
                        var sg = segments[i];
                        var ax = sg.x;
                        var ay = sg.y;
                        var dx = sg.z - ax;
                        var dy = sg.w - ay;
                        var len2 = dx * dx + dy * dy;
                        var t = Mathf.Clamp01(((x - ax) * dx + (y - ay) * dy) / len2);
                        var cx = ax + dx * t;
                        var cy = ay + dy * t;
                        var d = (x - cx) * (x - cx) + (y - cy) * (y - cy);
                        if (d < best)
                        {
                            best = d;
                        }
                    }

                    var distPx = Mathf.Sqrt(best) * scale;
                    var alpha = (byte)Mathf.Clamp(Mathf.RoundToInt((halfWidth + 0.5f - distPx) * 255f), 0, 255);
                    // Texture rows start at the bottom; design y grows downward.
                    pixels[py * size + px] = new Color32(255, 255, 255, alpha);
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), size, 0, SpriteMeshType.FullRect);
        }

        private void BuildHudButton(Transform canvas)
        {
            var go = new GameObject("StudyHudButton");
            var hit = go.AddComponent<Image>();
            hit.color = new Color(0f, 0f, 0f, 0f);
            hit.raycastTarget = true;
            var rect = hit.rectTransform;
            rect.SetParent(canvas, false);
            rect.anchorMin = new Vector2(1f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(1f, 0f);
            rect.anchoredPosition = new Vector2(-HudStripRight, HudStripBottom);
            rect.sizeDelta = new Vector2(HudStripLeft - HudStripRight, HudStripTop - HudStripBottom);
            _hudButtonRect = rect;
            _hudButtonGo = go;

            // Strip piece that extends the game's HUD strip to the left.
            var stripGo = new GameObject("Strip");
            var strip = stripGo.AddComponent<Image>();
            strip.sprite = BuildHudStripSprite();
            strip.color = Color.white;
            strip.raycastTarget = false;
            var stripRect = strip.rectTransform;
            stripRect.SetParent(rect, false);
            stripRect.anchorMin = new Vector2(0f, 0f);
            stripRect.anchorMax = new Vector2(1f, 1f);
            stripRect.offsetMin = new Vector2(0f, 0f);
            stripRect.offsetMax = new Vector2(0f, 0f);

            // Line-art book icon, same size and weight as the game's HUD icons.
            var iconGo = new GameObject("Icon");
            var icon = iconGo.AddComponent<Image>();
            icon.sprite = BuildBookIconSprite();
            icon.color = HudIconColor;
            icon.raycastTarget = false;
            var iconRect = icon.rectTransform;
            iconRect.SetParent(rect, false);
            iconRect.anchorMin = new Vector2(1f, 0f);
            iconRect.anchorMax = new Vector2(1f, 0f);
            iconRect.pivot = new Vector2(0.5f, 0.5f);
            iconRect.anchoredPosition = new Vector2(-(HudIconCenterRight - HudStripRight), HudIconCenterBottom - HudStripBottom);
            iconRect.sizeDelta = new Vector2(HudIconSize, HudIconSize);
            _hudIcon = icon;

            // Short gold underline under the icon, shown while the study panel is open.
            var lineGo = new GameObject("Underline");
            var line = lineGo.AddComponent<Image>();
            line.sprite = RoundedSprite();
            line.type = Image.Type.Sliced;
            line.color = GoldColor;
            line.raycastTarget = false;
            var lineRect = line.rectTransform;
            lineRect.SetParent(rect, false);
            lineRect.anchorMin = new Vector2(1f, 0f);
            lineRect.anchorMax = new Vector2(1f, 0f);
            lineRect.pivot = new Vector2(0.5f, 0.5f);
            lineRect.anchoredPosition = new Vector2(-(HudIconCenterRight - HudStripRight), 16f - HudStripBottom);
            lineRect.sizeDelta = new Vector2(24f, 2.5f);
            _hudUnderline = line;

            _hudButtonVisible = true;
            RefreshHudVisuals(false);
            UpdateHudVisibility();
        }

        private void RefreshHudVisuals(bool panelOpen)
        {
            if (_hudIcon == null || _hudUnderline == null)
            {
                return;
            }

            _hudIcon.color = panelOpen
                ? (_hudHovered ? HighlightColor : GoldColor)
                : (_hudHovered ? HudIconHoverColor : HudIconColor);
            _hudUnderline.enabled = panelOpen;
            _hudUnderline.color = _hudHovered ? HighlightColor : GoldColor;
        }

        /// <summary>Hover highlight and click-to-toggle for the HUD book button while the HUD is on screen.</summary>
        private void UpdateHudButton()
        {
            if (_hudButtonRect == null || _store == null || !_hudButtonVisible)
            {
                return;
            }

            var mouse = new Vector2(Input.mousePosition.x, Input.mousePosition.y);
            var over = RectTransformUtility.RectangleContainsScreenPoint(_hudButtonRect, mouse, null);
            if (over != _hudHovered)
            {
                _hudHovered = over;
                RefreshHudVisuals(_store.State.IsOpen);
            }

            if (over && Input.GetMouseButtonDown(0))
            {
                Plugin.Logger.LogInfo("HUD button clicked");
                if (_store.State.IsOpen)
                {
                    _store.Dispatch(StudyIntent.Close.Instance);
                }
                else
                {
                    OpenPanel();
                }
            }
        }
    }
}
