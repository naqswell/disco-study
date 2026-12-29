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
    public sealed partial class StudyPanelBehaviour : MonoBehaviour
    {
        // Injected MonoBehaviours need this constructor (IL2CPP).
        public StudyPanelBehaviour(IntPtr ptr)
            : base(ptr)
        {
        }

        // Geometry matched to the game's own dialogue log (540..520 wide strip, 55-unit text inset,
        // 410 content column, replies text hanging at 54 from the content column).
        private const float PanelWidth = 520f;
        private const float Pad = 55f;
        private const float ContentWidth = PanelWidth - (Pad * 2f);
        private const float ReplyIndent = 13f;
        private const float ReplyContentWidth = ContentWidth - ReplyIndent;
        private const float ReplyTextIndent = 54f;

        // Transcript viewport: from just under the top edge down to the replies block (dynamic).
        private const float ViewportTopOffset = 44f;
        private const int HistoryFontSize = 22;
        private const float HistoryLineHeight = 28f;
        private const int CurrentFontSize = 24;
        private const float CurrentLineHeight = 32f;
        private const float EntryGap = 12f;
        private const float ContinuationIndent = 20f;
        private const float EntryBuffer = 40f;

        // Replies block (bottom-anchored above the card block, height measured from the options).
        private const float RepliesBottom = 352f;
        private const float HudBottomOffset = 292f;
        private const float RepliesGap = 2f;
        private const int ReplyFontSize = 22;
        private const float ReplyLineHeight = 30f;
        // One mouse-wheel notch over the game's original dialogue log moves its text ~15 screen
        // pixels at 2940x1912 (canvas scale 1.6465 -> ~9.1 canvas units). Use the same visual
        // step for the study panel; 3 * HistoryLineHeight (84 units) was ~9x too fast.
        private const float WheelScrollPerNotch = 9.1f;

        // Inline card block: inserted into the transcript flow directly below the entry it
        // explains (the backdrop overhangs the card rect by 10 units on top and 9 on the bottom,
        // so the gaps keep it clear of the neighbouring lines).
        private const float CardInlineTopGap = 16f;
        private const float CardInlineBottomGap = 18f;

        private const int PollIntervalFrames = 10;
        private const float FollowBottomThreshold = 24f;
        // HUD buttons: mimic the game's bottom-right HUD strip. The strip piece extends the game's
        // strip to the left and holds two icons at the game's icon pitch (~111 units): the study
        // book (icon centre -739 from the view's right edge) and the settings sliders (-850).
        // The constants are relative to the GameView rect (the game's rendered viewport, which
        // excludes the letterbox bars), so they hold on every aspect ratio: the game's strip sits
        // flush on the view's bottom edge (0..82 units), the piece spans -911..-700 units from the
        // view's right edge, 60-unit glyphs, 16-unit underlines.
        private const float HudStripLeft = 911f;
        private const float HudStripRight = 700f;
        private const float HudStripBottom = 0f;
        private const float HudStripTop = 82f;
        private const float HudBookSlotWidth = 100f;
        private const float HudIconCenterRight = 739f;
        private const float HudIconPitch = 111f;
        private const float HudSettingsCenterRight = HudIconCenterRight + HudIconPitch;
        private const float HudIconCenterBottom = 40f;
        private const float HudIconSize = 60f;
        private static readonly Color HudIconColor = new Color(0.584f, 0.545f, 0.498f, 1f);
        private static readonly Color HudIconHoverColor = new Color(0.78f, 0.74f, 0.67f, 1f);
        private static readonly Color HudSlotBorderColor = new Color(0.584f, 0.545f, 0.498f, 0.36f);

        // Colours sampled from the game's own log panel: near-black #0E0E0E, white #F5F4F1 for
        // the current line and reply numerals, #94341A for reply text.
        // The game's log panel is a dark translucent overlay (world and snowflakes show through
        // faintly); ~68% opacity over a near-black tint reproduces it.
        private static readonly Color PanelColor = new Color(0.035f, 0.035f, 0.04f, 0.78f);
        private static readonly Color TextColor = new Color(0.96f, 0.95f, 0.93f, 1f);
        private static readonly Color CurrentTextColor = Color.white;
        private static readonly Color HistoryColor = new Color(0.56f, 0.56f, 0.55f, 1f);
        private static readonly Color DimColor = new Color(0.48f, 0.48f, 0.48f, 1f);
        private static readonly Color GoldColor = new Color(0.91f, 0.77f, 0.42f, 1f);
        private static readonly Color HighlightColor = new Color(1f, 0.85f, 0.47f, 1f);
        private static readonly Color ReplyOrange = new Color(0.58f, 0.204f, 0.102f, 1f);
        private static readonly Color PillColor = new Color(0.082f, 0.106f, 0.133f, 0.98f);
        private static readonly Color DividerColor = new Color(1f, 1f, 1f, 0.14f);
        private static readonly Color ScrollTrackColor = new Color(0.35f, 0.36f, 0.37f, 0.55f);
        private static readonly Color ScrollThumbColor = new Color(0.94f, 0.93f, 0.92f, 0.92f);
        private static readonly Color HoverFillColor = new Color(1f, 1f, 1f, 0.08f);
        private static readonly Color DragFillColor = new Color(0.91f, 0.77f, 0.42f, 0.16f);

        // Card (gloss-reader style): chips, section labels, quoted line with a blue bar.
        private static readonly Color QuoteBarColor = new Color(0.30f, 0.49f, 0.94f, 1f);
        private static readonly Color QuoteTextColor = new Color(0.92f, 0.93f, 0.95f, 1f);
        private static readonly Color SectionLabelColor = new Color(0.72f, 0.75f, 0.78f, 1f);
        private static readonly Color AiAccentColor = new Color(0.78f, 0.49f, 1f, 1f);
        private static readonly Color ChipBgColor = new Color(0.15f, 0.17f, 0.20f, 1f);
        private static readonly Color ChipFgColor = new Color(0.86f, 0.88f, 0.91f, 1f);
        private static readonly Color MutedChipBgColor = new Color(0.11f, 0.125f, 0.15f, 1f);
        private static readonly Color BodyTextColor = new Color(0.94f, 0.94f, 0.93f, 1f);
        private static readonly Color SoftTextColor = new Color(0.62f, 0.65f, 0.69f, 1f);
        private static readonly Color SavedColor = new Color(0.58f, 0.90f, 0.68f, 1f);
        private static readonly Color SavedChipBg = new Color(0.10f, 0.23f, 0.15f, 1f);
        private static readonly Color SavedChipHover = new Color(0.14f, 0.32f, 0.21f, 1f);
        private static readonly Color SavedBannerBg = new Color(0.08f, 0.21f, 0.13f, 0.92f);
        private static readonly Color DuplicateBannerBg = new Color(0.20f, 0.17f, 0.10f, 0.88f);
        private static readonly Color FailedBannerBg = new Color(0.18f, 0.07f, 0.07f, 0.88f);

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

            /// <summary>Hover / drag-range fill behind the word (disabled unless needed).</summary>
            public Image? Bg;

            /// <summary>2-unit gold underline under the word a card is explaining.</summary>
            public Image? Underline;
        }

        // Filled once by Plugin.Load before the first frame.
        internal static KeyCode ToggleKey = KeyCode.H;

        /// <summary>Keep the panel visible on the left from startup and follow the dialogue live.</summary>
        internal static bool Docked = true;
        internal static StudyDependencies? Dependencies;
        internal static SettingsController? Settings;

        private readonly List<Chip> _chips = new List<Chip>();          // reply-option chips
        private readonly List<GameObject> _chipObjects = new List<GameObject>();
        private readonly List<Chip> _tChips = new List<Chip>();         // transcript chips
        private readonly List<GameObject> _tObjects = new List<GameObject>();
        // Pooled transcript entry objects (Text labels and Image fills/underlines): cleared from the
        // content pane on every rebuild and re-acquired instead of destroying/recreating them.
        private readonly List<Text> _pooledTexts = new List<Text>();
        private readonly List<Image> _pooledImages = new List<Image>();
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
        private bool _cardVisible;
        private float _repliesHeight = 28f;
        private float _viewportTop = ViewportTopOffset;
        private RectTransform? _cardRoot;
        private RectTransform? _cardContent;
        private RectTransform? _cardCloseRect;
        private Image? _cardCloseBg;
        private Text? _noticeText;
        private struct PanelTick
        {
            public RectTransform Rect;
            public float Y;
        }

        private readonly List<PanelTick> _panelTicks = new List<PanelTick>();
        private Text? _edgeLabel;
        private const string EdgeLabelFull = "D I S C O   S T U D Y   ·   W O R D S   O F   M A R T I N A I S E   ·   R E A D   ·   L O O K   U P   ·";
        private const string EdgeLabelMedium = "D I S C O   S T U D Y   ·   R E A D   ·   L O O K   U P   ·";
        private const string EdgeLabelShort = "D I S C O   S T U D Y";
        private bool _renderedAdvice;
        private const string TranslationAdviceText = "Three translations in a row — try guessing from the simpler version first next time.";
        private static readonly Color ErrorTextColor = new Color(0.86f, 0.45f, 0.40f, 1f);
        private static readonly Color PrimaryChipBg = new Color(0.22f, 0.18f, 0.09f, 1f);
        private static readonly Color PrimaryChipHover = new Color(0.31f, 0.25f, 0.12f, 1f);

        private struct ReplySentenceButton
        {
            public RectTransform Rect;
            public Text Label;
            public DialogueLine Line;
        }

        private readonly List<ReplySentenceButton> _replySentenceButtons = new List<ReplySentenceButton>();
        private int _replyButtonHover = -1;

        private struct TranscriptSentenceButton
        {
            public RectTransform Rect;
            public Text Label;
            public DialogueLine Line;
            public int Seq;
            public Color Normal;
        }

        private readonly List<TranscriptSentenceButton> _transcriptSentenceButtons = new List<TranscriptSentenceButton>();
        private int _transcriptSentenceHover = -1;

        private struct TranscriptParagraphButton
        {
            public RectTransform Rect;
            public Text Label;
            public int Seq;
            public Color Normal;
        }

        private readonly List<TranscriptParagraphButton> _transcriptParagraphButtons = new List<TranscriptParagraphButton>();
        private int _transcriptParagraphHover = -1;

        private struct ReplyGroupButton
        {
            public RectTransform Rect;
            public Text Label;
        }

        private readonly List<ReplyGroupButton> _replyGroupButtons = new List<ReplyGroupButton>();
        private int _replyGroupHover = -1;
        private int _renderedCardLookup = -1;
        private float _cardContentHeight;
        private bool _pendingCardScroll;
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
        private Image[]? _hudSlotBorders;
        private bool _hudHovered;
        private bool _hudButtonVisible = true;
        private GameObject? _hudTooltipGo;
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
        private Vector2 _dragStartMouse;
        private bool _dragMoved;
        private const float DragThreshold = 4f;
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
        private bool _renderedFollow;
        private bool _transcriptDirty = true;
        // Layout signature + visible window of the currently built transcript entry views, so
        // wheel scrolling that leaves the window unchanged just moves the content instead of
        // destroying and recreating every visible token.
        private IReadOnlyList<TranscriptEntry>? _builtTranscript;
        private int _builtFirst = -1;
        private int _builtLast = -1;
        private bool _builtCardOn;
        private int _builtAnchor = -2;
        private float _builtCardHeight = -1f;
        private float _builtViewportHeight = -1f;
        private float _builtTotal = -1f;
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

                _store = new StudyStore(
                    Dependencies,
                    Post,
                    error => Plugin.Logger.LogError("Study panel observer failed: " + error));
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
            _stateSubscription = null;
            _labelSubscription = null;
            _store = null;
            _root = null;
            _viewRect = null;
            _hudButtonRect = null;
            _hudButtonGo = null;
            _hudIcon = null;
            _hudUnderline = null;
            _hudSlotBorders = null;
            _hudTooltipGo = null;
            _viewportRect = null;
            _contentRect = null;
            _panelRect = null;
            _cardRoot = null;
            _cardContent = null;
            _cardCloseRect = null;
            _cardCloseBg = null;
            _repliesArea = null;
            _noticeText = null;
            _measureText = null;
            _placeholderText = null;
            _repliesPlaceholderText = null;
            _edgeLabel = null;
            _pillGo = null;
            _pillRect = null;
            _pillText = null;
            _scrollTrackRect = null;
            _scrollThumbRect = null;
            _scrollTrackGo = null;
            _pooledTexts.Clear();
            _pooledImages.Clear();
            _tObjects.Clear();
            _tChips.Clear();
            _transcriptSentenceButtons.Clear();
            _transcriptParagraphButtons.Clear();
            ClearSettingsReferences();
            DestroySprite(ref _roundedSprite);
            if (_canvas != null)
            {
                try
                {
                    UnityEngine.Object.Destroy(_canvas);
                }
                catch (Exception)
                {
                    // already gone with the scene
                }

                _canvas = null;
            }
        }

        /// <summary>Destroys the shared procedural sprites/textures (plugin unload / app quit).</summary>
        internal static void ReleaseSharedAssets()
        {
            DestroySprite(ref _panelSprite);
            DestroySprite(ref _hudStripSprite);
            DestroySprite(ref _hudIconSprite);
            DestroySprite(ref _hudSettingsIconSprite);
        }

        private static void DestroySprite(ref Sprite? sprite)
        {
            if (sprite == null)
            {
                sprite = null;
                return;
            }

            try
            {
                var texture = sprite.texture;
                UnityEngine.Object.Destroy(sprite);
                if (texture != null)
                {
                    UnityEngine.Object.Destroy(texture);
                }
            }
            catch (Exception)
            {
                // already destroyed with the scene
            }

            sprite = null;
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

                    OnSettingsViewportChanged();
                }

                UpdateHudButtons();

                if (_settingsVisible)
                {
                    UpdateSettingsInput();
                    return;
                }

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
                if (_hudRootGo != null)
                {
                    _hudRootGo.SetActive(visible);
                }
                else if (_hudButtonGo != null)
                {
                    _hudButtonGo.SetActive(visible);
                }

                _hudHovered = false;
                _settingsHudHovered = false;
                if (_hudTooltipGo != null && _hudTooltipGo.activeSelf)
                {
                    _hudTooltipGo.SetActive(false);
                }

                if (_settingsHudTooltipGo != null && _settingsHudTooltipGo.activeSelf)
                {
                    _settingsHudTooltipGo.SetActive(false);
                }

                Plugin.Logger.LogInfo(visible ? "Game HUD visible: showing study HUD buttons" : "Game HUD hidden: hiding study HUD buttons");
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
            _pooledTexts.Clear();
            _pooledImages.Clear();
            _tObjects.Clear();
            _tChips.Clear();
            _transcriptSentenceButtons.Clear();
            _transcriptParagraphButtons.Clear();
            _builtTranscript = null;
            _builtFirst = -1;
            _builtLast = -1;
            _renderedFollow = false;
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
            // The scrollbar lives in the panel's right margin, outside the masked viewport, so the
            // thumb never sits on top of the transcript text (the viewport clips its children, so
            // the track is parented to the panel and positioned in UpdateScrollbar).
            _scrollTrackRect = track.rectTransform;
            _scrollTrackRect.SetParent(panel, false);
            TopLeft(_scrollTrackRect, Pad + ContentWidth + 8f, ViewportTopOffset + 10f, 2f, 1f);
            _scrollTrackGo = trackGo;

            var thumbGo = new GameObject("ScrollThumb");
            var thumb = thumbGo.AddComponent<Image>();
            thumb.sprite = RoundedSprite();
            thumb.type = Image.Type.Sliced;
            thumb.color = ScrollThumbColor;
            thumb.raycastTarget = false;
            _scrollThumbRect = thumb.rectTransform;
            _scrollThumbRect.SetParent(_scrollTrackRect, false);
            _scrollThumbRect.anchorMin = new Vector2(0.5f, 1f);
            _scrollThumbRect.anchorMax = new Vector2(0.5f, 1f);
            _scrollThumbRect.pivot = new Vector2(0.5f, 0.5f);
            _scrollThumbRect.anchoredPosition = new Vector2(0f, -5f);
            _scrollThumbRect.sizeDelta = new Vector2(10f, 10f);

            // Replies block, pinned near the bottom of the panel (bottom-anchored).
            _repliesArea = CreateArea(panel, "RepliesArea", Pad + ReplyIndent, RepliesBottom, ReplyContentWidth, 28f, bottom: true);

            _repliesPlaceholderText = CreateText(_repliesArea, "RepliesPlaceholder", 18, DimColor, FontStyle.Normal, TextAnchor.UpperLeft);
            TopLeft(_repliesPlaceholderText.rectTransform, 0f, 4f, ContentWidth, 40f);
            _repliesPlaceholderText.text = "No reply choices on screen.";

            // Top-row notice (e.g. why a sentence card was refused). No persistent control text:
            // sentence cards are opened from the speaker name / reply number in the log itself.
            var noticeText = CreateText(panel, "Notice", 13, GoldColor, FontStyle.Normal, TextAnchor.MiddleRight);
            noticeText.horizontalOverflow = HorizontalWrapMode.Overflow;
            noticeText.text = string.Empty;
            TopLeft(noticeText.rectTransform, Pad, 13f, ContentWidth, 20f);
            _noticeText = noticeText;

            // Inline card: a block inside the transcript content, positioned by RebuildTranscript
            // directly below the entry it explains (and at the end of the log for reply options).
            // The card root doubles as the card content container (children use top-left coords).
            var cardRootGo = new GameObject("CardRoot");
            var cardRootImage = cardRootGo.AddComponent<Image>();
            cardRootImage.color = new Color(0f, 0f, 0f, 0f);
            cardRootImage.raycastTarget = false;
            _cardRoot = cardRootImage.rectTransform;
            _cardContent = _cardRoot;
            _cardRoot.SetParent(_contentRect, false);
            TopLeft(_cardRoot, 0f, 0f, ContentWidth, 1f);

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

            // Mouse-first close control on the card (top-right; kept as the last sibling).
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
            var closeText = CreateText(closeRect, "CloseText", 16, SoftTextColor, FontStyle.Bold, TextAnchor.MiddleCenter);
            closeText.horizontalOverflow = HorizontalWrapMode.Overflow;
            closeText.text = "×";
            var closeTextRect = closeText.rectTransform;
            closeTextRect.anchorMin = new Vector2(0f, 0f);
            closeTextRect.anchorMax = new Vector2(1f, 1f);
            closeTextRect.offsetMin = new Vector2(0f, 0f);
            closeTextRect.offsetMax = new Vector2(0f, 0f);

            cardRootGo.SetActive(false);

            BuildJumpPill(_viewportRect);

            BuildHudButton(viewRect);

            UpdateGameViewport();
            ApplyBottomLayout();
            BuildSettingsUi(viewRect);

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
        private static Sprite? _panelSprite;

        private static Sprite BuildPanelSprite()
        {
            // The 512x1024 procedural texture takes tens of ms to paint: keep it across UI
            // rebuilds; Unity's null check rebuilds it if the texture was destroyed with a scene.
            if (_panelSprite != null)
            {
                return _panelSprite;
            }

            _panelSprite = BuildPanelSpriteCore();
            return _panelSprite;
        }

        private static Sprite BuildPanelSpriteCore()
        {
            const int w = 512;
            const int h = 1024;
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
                leftEdge[y] = 1 + (int)(Fractal(t * 9f, 1.3f, 3, 3) * 3.0f);
                if (Hash(y, 5, 44) > 0.97f)
                {
                    leftEdge[y] += 2;
                }

                rightEdge[y] = 1 + (int)(Fractal(t * 11f, 7.7f, 13, 3) * 3.0f);
                if (Hash(y, 9, 71) > 0.97f)
                {
                    rightEdge[y] += 2;
                }
            }

            var bottomEdge = new int[w];
            var topEdge = new int[w];
            for (var x = 0; x < w; x++)
            {
                var t = x / (float)w;
                bottomEdge[x] = 1 + (int)(Fractal(t * 12f, 3.1f, 29, 3) * 2.5f);
                if (Hash(x, 3, 83) > 0.96f)
                {
                    bottomEdge[x] += 2;
                }

                topEdge[x] = 1 + (int)(Fractal(t * 10f, 5.5f, 41, 3) * 1.0f);
            }

            // Clipped (torn-off) corners: smaller and sharper than before.
            var cutBL = 8 + (int)(Hash(1, 1, 3) * 7f);
            var cutBR = 8 + (int)(Hash(2, 2, 3) * 7f);
            var cutTL = 7 + (int)(Hash(3, 3, 3) * 6f);
            var cutTR = 7 + (int)(Hash(4, 4, 3) * 6f);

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

                    var r = 4f + (v * 14f);
                    var g = 4f + (v * 14f);
                    var b = 4f + (v * 14.8f);

                    var dx = (fx - 0.5f) * 2f;
                    var dy = (fy - 0.5f) * 2f;
                    var vig = Mathf.Clamp01(1f - ((dx * dx * 0.55f) + (dy * dy * 0.35f)));
                    var alpha = 0.90f + ((1f - vig) * 0.04f) - (t * 0.02f);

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
                        r += 18f;
                        g += 18f;
                        b += 17f;
                        alpha = Mathf.Min(0.96f, alpha + 0.05f);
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
                    if (dust > 0.9992f)
                    {
                        var k = (dust - 0.9992f) / 0.0008f;
                        r += 22f * k;
                        g += 23f * k;
                        b += 24f * k;
                        alpha = Mathf.Max(alpha - (0.18f * k), 0.62f);
                    }

                    var fleck = Hash(x, y, 57);
                    if (fleck > 0.9996f)
                    {
                        r += 30f;
                        g += 28f;
                        b += 22f;
                        alpha = 0.88f;
                    }

                    pixels[(y * w) + x] = new Color32(
                        (byte)Mathf.Clamp(r, 0f, 255f),
                        (byte)Mathf.Clamp(g, 0f, 255f),
                        (byte)Mathf.Clamp(b, 0f, 255f),
                        (byte)Mathf.Clamp(alpha * 255f, 0f, 255f));
                }
            }

            // Three faint scratches and a quiet chalk sketch (like the hand-drawn marks on the game's log).
            var rng = new System.Random(1337);
            var scratch = new Color(205f, 200f, 188f, 255f);
            for (var i = 0; i < 3; i++)
            {
                float x1 = rng.Next(30, w - 30);
                float y1 = rng.Next(40, h - 40);
                var len = rng.Next(40, 140);
                float x2 = x1 + rng.Next(-len / 3, len / 3);
                float y2 = y1 + rng.Next(-len, len);
                DrawLine(pixels, w, h, x1, y1, x2, y2, 0.7f, scratch, 0.08f);
            }

            var chalk = new Color(186f, 180f, 160f, 255f);
            // Rough arrow doodle: shaft, head and a small tail tick (scaled to the 512x1024 canvas).
            DrawLine(pixels, w, h, 86f, 480f, 112f, 723f, 1.1f, chalk, 0.12f);
            DrawLine(pixels, w, h, 112f, 723f, 90f, 672f, 1.1f, chalk, 0.12f);
            DrawLine(pixels, w, h, 112f, 723f, 138f, 678f, 1.1f, chalk, 0.12f);
            DrawLine(pixels, w, h, 74f, 515f, 99f, 509f, 1.0f, chalk, 0.09f);
            // Loose double stroke across the upper area.
            DrawLine(pixels, w, h, 314f, 810f, 378f, 864f, 0.9f, chalk, 0.07f);
            DrawLine(pixels, w, h, 320f, 819f, 387f, 877f, 0.8f, chalk, 0.06f);

            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return Sprite.Create(texture, new Rect(0f, 0f, w, h), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        }

        private void StylePanelBackground(Image panelImage, RectTransform panel)
        {
            panelImage.sprite = BuildPanelSprite();
            panelImage.type = Image.Type.Simple;
            panelImage.color = Color.white;

            // Tick marks down the left edge, like the trim scribbles on the game's log. Created
            // for the tallest layout; LayoutPanelTrim hides the ones below the actual panel
            // bottom on short panels (16:9, 21:9) and picks a caption that fits.
            _panelTicks.Clear();
            for (var i = 0; i < 16; i++)
            {
                var tickGo = new GameObject("Tick");
                var tick = tickGo.AddComponent<Image>();
                tick.color = new Color(0.65f, 0.67f, 0.70f, 0.10f);
                tick.raycastTarget = false;
                var rt = tick.rectTransform;
                rt.SetParent(panel, false);
                var tickY = 40f + (i * 52f);
                TopLeft(rt, 6f, tickY, 10f, 1f);
                _panelTicks.Add(new PanelTick { Rect = rt, Y = tickY });
            }

            // Vertical decorative margin label, rotated like the game's log margin text.
            var labelGo = new GameObject("EdgeLabel");
            var label = labelGo.AddComponent<Text>();
            var lr = label.rectTransform;
            lr.SetParent(panel, false);
            label.font = _font;
            label.fontSize = 11;
            label.color = new Color(0.64f, 0.66f, 0.68f, 0.45f);
            label.alignment = TextAnchor.MiddleCenter;
            label.raycastTarget = false;
            label.supportRichText = false;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.text = EdgeLabelFull;
            lr.anchorMin = new Vector2(1f, 0.5f);
            lr.anchorMax = new Vector2(1f, 0.5f);
            lr.pivot = new Vector2(0.5f, 0.5f);
            lr.anchoredPosition = new Vector2(-14f, 0f);
            lr.sizeDelta = new Vector2(640f, 16f);
            lr.localEulerAngles = new Vector3(0f, 0f, 90f);
            _edgeLabel = label;
            LayoutPanelTrim(panel.rect.height);
        }

        /// <summary>Keeps the decorative ticks and caption inside the panel on shorter viewports (16:9, 21:9).</summary>
        private void LayoutPanelTrim(float panelHeight)
        {
            if (panelHeight <= 0f)
            {
                return;
            }

            var limit = panelHeight - 14f;
            for (var i = 0; i < _panelTicks.Count; i++)
            {
                var tick = _panelTicks[i];
                var visible = tick.Y <= limit;
                if (tick.Rect.gameObject.activeSelf != visible)
                {
                    tick.Rect.gameObject.SetActive(visible);
                }
            }

            if (_edgeLabel != null)
            {
                var available = Mathf.Max(80f, panelHeight - 100f);
                _edgeLabel.text = available >= 560f ? EdgeLabelFull : (available >= 320f ? EdgeLabelMedium : EdgeLabelShort);
                _edgeLabel.rectTransform.sizeDelta = new Vector2(available, 16f);
            }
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
        /// True when a game menu/overlay page is open or one of the other bottom HUD views is
        /// selected (character sheet, inventory, journal, thought cabinet). The study panel hides
        /// for those, even if a dialogue is still technically active behind them.
        /// </summary>
        private static bool IsGameMenuOrOtherViewOpen()
        {
            try
            {
                if (Time.timeScale <= 0.001f)
                {
                    return true; // pause menu / paused overlay
                }

                if (HudMenuController._selectedView != null)
                {
                    return true; // charsheet / inventory / journal / thought cabinet selected
                }

                var mainPage = PagesSystem.PageStack.Main != null ? PagesSystem.PageStack.Main.CurrentContent : null;
                if (mainPage != null &&
                    !(mainPage is Pages.Gameplay.HUDPage) &&
                    !(mainPage is Pages.Gameplay.Dialogue.DialoguePage))
                {
                    return true;
                }

                var subPage = PagesSystem.PageStack.Sub != null ? PagesSystem.PageStack.Sub.CurrentContent : null;
                if (subPage != null &&
                    !(subPage is Pages.Gameplay.HUDPage) &&
                    !(subPage is Pages.Gameplay.Dialogue.DialoguePage))
                {
                    return true;
                }
            }
            catch (Exception)
            {
                // If the game API ever changes, keep the panel's own controls working.
            }

            return false;
        }

        /// <summary>
        /// The docked panel appears by itself only while a conversation is on screen and no game
        /// menu / other bottom HUD view is open. It hides as soon as the pause menu or another
        /// bottom HUD item (character sheet, inventory, journal, thought cabinet) is selected, and
        /// whenever dialogue ends. A manual toggle (H / HUD button) still works in the world.
        /// </summary>
        private void UpdateAutoVisibility()
        {
            if (_store == null)
            {
                return;
            }

            var menuOrView = IsGameMenuOrOtherViewOpen();
            if (menuOrView)
            {
                _wasConversationActive = false;
                if (_settingsVisible)
                {
                    CloseSettings("game menu or other HUD view opened");
                }

                if (_store.State.IsOpen)
                {
                    Plugin.Logger.LogInfo("Game menu or other HUD view opened: hiding study panel");
                    _store.Dispatch(StudyIntent.Close.Instance);
                }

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
                Plugin.Logger.LogInfo("Dialogue ended: hiding study panel");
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
                SetReplyButtonHover(-1);
            }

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

            var followChanged = state.Follow != _renderedFollow;
            _renderedFollow = state.Follow;
            if (_transcriptDirty || (state.Follow && followChanged))
            {
                if (state.Follow)
                {
                    _scrollPos = float.MaxValue; // sentinel: RebuildTranscript clamps it to the bottom
                }

                RebuildTranscript(state);
            }

            // Jump pill: only when there is something to jump to - unseen lines while browsing,
            // or a log that actually overflows the viewport. Never on a short log just because a
            // card is open.
            // Never over an open card just because the log can scroll; with unseen lines the pill
            // ("2 new lines") still appears so the reader knows the chat moved on.
            var showPill = !state.Follow && (state.Unseen > 0 || (!_cardVisible && _maxScroll > 1f));
            if (_pillGo != null && _pillGo.activeSelf != showPill)
            {
                _pillGo.SetActive(showPill);
            }

            UpdateNotice(state);
            RefreshChipColors(state);
            RefreshHudVisuals(state.IsOpen);
        }

        /// <summary>Top-row notice only (e.g. a refusal reason); ordinary sentence cards have no chrome here.</summary>
        private void UpdateNotice(StudyState? state)
        {
            if (_noticeText == null)
            {
                return;
            }

            var text = state != null ? state.Notice ?? string.Empty : string.Empty;
            if (_noticeText.text != text)
            {
                _noticeText.text = text;
            }
        }

        private void RenderCard(StudyState state)
        {
            var cardOpen = state.Card != null;
            var changed = cardOpen != _cardVisible;
            _cardVisible = cardOpen;

            if (_cardRoot != null && _cardRoot.gameObject.activeSelf != cardOpen)
            {
                _cardRoot.gameObject.SetActive(cardOpen);
            }

            if (!cardOpen)
            {
                _cardContentHeight = 0f;
                _renderedCardLookup = -1;
                _pendingCardScroll = false;
                _renderedCard = null;
                _renderedAdvice = false;
                if (changed)
                {
                    // The card block leaves the transcript flow: re-layout, and keep the newest
                    // line visible when following or when the card had held the view.
                    _transcriptDirty = true;
                    if (state.Follow || state.CardHeld)
                    {
                        _scrollPos = float.MaxValue;
                    }
                }

                return;
            }

            var card = state.Card!;
            // The card now sits inline directly below the entry it explains (with a gold marker on
            // that entry), so the "FROM AN EARLIER LINE" tag is no longer shown.
            const bool earlier = false;

            if (!ReferenceEquals(_renderedCard, card) || _renderedCardEarlier != earlier || _renderedAdvice != state.ShowTranslationAdvice)
            {
                var newLookup = state.LookupId != _renderedCardLookup;
                if (newLookup)
                {
                    _renderedCardLookup = state.LookupId;
                }

                _renderedCard = card;
                _renderedCardEarlier = earlier;
                _renderedAdvice = state.ShowTranslationAdvice;
                RebuildCard(card, earlier, Dependencies!, state.ShowTranslationAdvice);
                if (newLookup)
                {
                    // A freshly opened card is always brought into view (including reply cards
                    // opened while another card is open or while browsing older lines), like new
                    // transcript text. RebuildTranscript scrolls just enough to show the card.
                    _scrollPos = float.MaxValue;
                    _pendingCardScroll = true;
                }
                else if (state.Follow || state.CardHeld)
                {
                    // The same card changed (answer/reveal): keep the held view at the bottom.
                    _scrollPos = float.MaxValue;
                }

                _transcriptDirty = true;
            }
            else if (changed)
            {
                _transcriptDirty = true;
            }
        }

        /// <summary>Stores the measured content height of a freshly built card block.</summary>
        private void SetCardContentHeight(float height)
        {
            _cardContentHeight = Mathf.Max(1f, height);
            if (_cardRoot != null)
            {
                _cardRoot.sizeDelta = new Vector2(ContentWidth, _cardContentHeight);
            }

            if (_cardCloseRect != null)
            {
                _cardCloseRect.SetAsLastSibling(); // keep the × above the rebuilt card children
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
        private float CardActionChip(
            string text,
            int fontSize,
            float x,
            float y,
            Action onClick,
            Color? foreground = null,
            Color? background = null,
            Color? backgroundHover = null,
            bool rightAligned = false)
        {
            var label = CreateText(_cardContent!, "ChipText", fontSize, foreground ?? ChipFgColor, FontStyle.Bold, TextAnchor.MiddleCenter);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.text = text;
            var width = label.preferredWidth + 24f;
            if (rightAligned)
            {
                x -= width;
            }

            var pillGo = new GameObject("ActionChip");
            var image = pillGo.AddComponent<Image>();
            image.sprite = RoundedSprite();
            image.type = Image.Type.Sliced;
            var normal = background ?? new Color(0.17f, 0.19f, 0.24f, 1f);
            image.color = normal;
            image.raycastTarget = false;
            var pillRect = image.rectTransform;
            pillRect.SetParent(_cardContent!, false);
            TopLeft(pillRect, x, y, width, 30f);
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
                Hover = backgroundHover ?? new Color(0.27f, 0.30f, 0.37f, 1f),
                OnClick = onClick,
            });
            return width;
        }

        /// <summary>Primary gold reveal chip (e.g. "✦ Show me more →").</summary>
        private float PrimaryCardChip(string text, float x, float y, Action onClick) =>
            CardActionChip(text, 14, x, y, onClick, GoldColor, PrimaryChipBg, PrimaryChipHover);

        /// <summary>
        /// The translation section of a card (word or sentence): label plus loading / error / answer.
        /// Only called once the translation step is revealed or a keyless translation was requested.
        /// </summary>
        private void DrawTranslationSection(StudyCard card, SentenceExplanation? sentenceInfo, string language, ref float y)
        {
            CardSectionLabel("TRANSLATION · " + language.ToUpperInvariant(), 0f, y, SectionLabelColor);
            y += 22f;
            var status = card.TranslationStatus;
            if (status == LlmStatus.Loading)
            {
                y += CardBlock("Translating…", 16, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 6f;
                return;
            }

            if (status == LlmStatus.Error)
            {
                y += CardBlock("Translation error: " + card.TranslationError, 15, ErrorTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.4f) + 6f;
                return;
            }

            var text = string.Empty;
            if (status == LlmStatus.Success)
            {
                text = card.Translation;
            }
            else if (card.Scope == StudyCardScope.Word && card.Llm.HasAnswer && card.Llm.Explanation != null)
            {
                text = card.Llm.Explanation.Translation;
            }
            else if (sentenceInfo != null)
            {
                text = sentenceInfo.Translation;
            }

            if (text.Length == 0)
            {
                text = card.Translation;
            }

            y += CardBlock(text, 17, BodyTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 6f;
        }

        /// <summary>One line of advice after 3 translations in a row (never a block), then any hint.</summary>
        private void DrawAdviceAndHint(StudyCard card, bool showAdvice, ref float y)
        {
            if (showAdvice && card.TranslationRevealed)
            {
                y += CardBlock(TranslationAdviceText, 15, GoldColor, FontStyle.Italic, 0f, y, ContentWidth, 1.4f) + 6f;
            }

            if (!string.IsNullOrEmpty(card.ActionHint))
            {
                y += CardBlock(card.ActionHint, 15, GoldColor, FontStyle.Normal, 0f, y, ContentWidth, 1.4f) + 2f;
            }
        }

        /// <summary>True while a keyless translation is already on screen or in flight (chip hidden).</summary>
        private static bool TranslationBusy(StudyCard card) =>
            card.TranslationRevealed || card.TranslationStatus == LlmStatus.Loading || card.TranslationStatus == LlmStatus.Success;

        private void CardSectionLabel(string text, float x, float y, Color color)
        {
            var label = CreateText(_cardContent!, "Section", 13, color, FontStyle.Bold, TextAnchor.UpperLeft);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.text = text;
            TopLeft(label.rectTransform, x, y, ContentWidth, 18f);
            _cardObjects.Add(label.gameObject);
        }

        /// <summary>
        /// Prominent card banner for the Save result: green success box ("Saved ✓ — word #3 in your
        /// card list."), gold duplicate note, or red error. The panel always stays open after Save.
        /// </summary>
        private void DrawSaveBanner(StudyCard card, ref float y)
        {
            if (string.IsNullOrEmpty(card.SaveNote))
            {
                return;
            }

            var note = card.SaveNote;
            var success = card.Saved && note.StartsWith("Saved", StringComparison.Ordinal);
            var duplicate = note.StartsWith("Already saved", StringComparison.Ordinal);
            var textColor = success ? SavedColor : duplicate ? GoldColor : ErrorTextColor;
            var background = success ? SavedBannerBg : duplicate ? DuplicateBannerBg : FailedBannerBg;
            var style = success ? FontStyle.Bold : FontStyle.Normal;
            var lines = WrapLines(note, 15, ContentWidth - 20f, style);
            var height = Mathf.Max(34f, lines.Count * 20f + 14f);

            var bgGo = new GameObject("SaveBannerBg");
            var bg = bgGo.AddComponent<Image>();
            bg.sprite = RoundedSprite();
            bg.type = Image.Type.Sliced;
            bg.color = background;
            bg.raycastTarget = false;
            var bgRect = bg.rectTransform;
            bgRect.SetParent(_cardContent!, false);
            TopLeft(bgRect, 0f, y, ContentWidth, height);
            _cardObjects.Add(bgGo);

            var label = CreateText(_cardContent!, "SaveBannerText", 15, textColor, style, TextAnchor.UpperLeft);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.text = string.Join("\n", lines);
            TopLeft(label.rectTransform, 10f, y + 7f, ContentWidth - 20f, height - 10f);
            _cardObjects.Add(label.gameObject);
            y += height + 8f;
        }

        /// <summary>
        /// Sentence card: one click opens the full explanation — Gist, verbatim chunks, What to
        /// notice / Grammar / Tone and Translation together (no reveal ladder). Offline shows the
        /// AI-off note plus the keyless Translate fallback; errors show Try again + Translate.
        /// </summary>
        private void RebuildSentenceCard(StudyCard card, bool earlier, StudyDependencies dependencies, bool showAdvice)
        {
            ClearCardObjects();
            var y = 0f;
            var language = dependencies.Settings.TargetLanguage;

            // Heading row: title, sentence cycler when a line has several eligible sentences, Save.
            var heading = CreateText(_cardContent!, "SentenceHeading", 26, BodyTextColor, FontStyle.Bold, TextAnchor.UpperLeft);
            heading.horizontalOverflow = HorizontalWrapMode.Overflow;
            heading.text = "Sentence";
            var headingWidth = heading.preferredWidth;
            TopLeft(heading.rectTransform, 0f, 2f, headingWidth + 4f, 32f);
            _cardObjects.Add(heading.gameObject);

            if (card.SentenceCount > 1)
            {
                var sentenceLine = card.Line;
                var replyOption = card.IsReplyOption;
                CardActionChip("next › " + (card.SentenceIndex + 1) + " / " + card.SentenceCount, 13, headingWidth + 12f, 4f, () =>
                {
                    if (sentenceLine != null)
                    {
                        _store?.Dispatch(new StudyIntent.SentenceRequested(sentenceLine, null, replyOption));
                    }
                });
            }

            CardActionChip(
                card.Saved ? "✓ Saved" : "Save",
                14,
                ContentWidth - 34f,
                2f,
                () => _store?.Dispatch(StudyIntent.SaveCard.Instance),
                card.Saved ? SavedColor : GoldColor,
                card.Saved ? SavedChipBg : PrimaryChipBg,
                card.Saved ? SavedChipHover : PrimaryChipHover,
                rightAligned: true);
            y += 38f;

            if (card.IsReplyOption)
            {
                var tag = CreateText(_cardContent!, "ReplyTag", 12, GoldColor, FontStyle.Bold, TextAnchor.UpperLeft);
                tag.horizontalOverflow = HorizontalWrapMode.Overflow;
                tag.text = "REPLY OPTION — not chosen yet";
                TopLeft(tag.rectTransform, 0f, y, ContentWidth, 18f);
                _cardObjects.Add(tag.gameObject);
                y += 20f;
            }

            // The card sits inline below the line it explains, so a single-sentence line is already
            // visible above it. Only show the sentence again when cycling a multi-sentence line.
            if (card.SentenceCount > 1)
            {
                var quoteLines = WrapLines(card.Sentence, 17, ContentWidth - 16f, FontStyle.Italic);
                var quoteHeight = quoteLines.Count * 24f;
                var barGo = new GameObject("QuoteBar");
                var bar = barGo.AddComponent<Image>();
                bar.color = QuoteBarColor;
                bar.raycastTarget = false;
                var barRect = bar.rectTransform;
                barRect.SetParent(_cardContent!, false);
                TopLeft(barRect, 0f, y, 3f, Mathf.Max(16f, quoteHeight - 2f));
                _cardObjects.Add(barGo);

                var quote = CreateText(_cardContent!, "Quote", 17, QuoteTextColor, FontStyle.Italic, TextAnchor.UpperLeft);
                quote.horizontalOverflow = HorizontalWrapMode.Overflow;
                quote.text = string.Join("\n", quoteLines);
                TopLeft(quote.rectTransform, 13f, y, ContentWidth - 10f, quoteHeight + 2f);
                _cardObjects.Add(quote.gameObject);
                y += quoteHeight + 10f;
            }

            DrawSaveBanner(card, ref y);

            var status = card.SentenceStatus ?? LlmStatus.NotConfigured;
            var info = card.SentenceInfo;
            var hasAnswer = (status == LlmStatus.Success || status == LlmStatus.Cached) && info != null;
            // TranslateOnlyReplies: NPC sentence cards stay in the language being learned; only
            // the player's own reply option cards show the Translate control.
            var translationAllowed = !dependencies.TranslateOnlyReplies || card.IsReplyOption;

            if (status == LlmStatus.Loading)
            {
                y += CardBlock("Asking the AI…", 16, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 6f;
            }
            else if (status == LlmStatus.Error)
            {
                y += CardBlock("AI error: " + card.ErrorMessage, 16, ErrorTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 8f;
                PrimaryCardChip("✦ Try again", 0f, y, () => _store?.Dispatch(StudyIntent.RevealNext.Instance));
                y += 38f;
                if (translationAllowed)
                {
                    if (card.TranslationStatus != null)
                    {
                        DrawTranslationSection(card, null, language, ref y);
                    }

                    if (!TranslationBusy(card))
                    {
                        CardActionChip("Translate to " + language, 14, 0f, y, () => _store?.Dispatch(StudyIntent.TranslateTapped.Instance));
                        y += 38f;
                    }
                }
            }
            else if (!hasAnswer)
            {
                var hint = status == LlmStatus.NotInitialised
                    ? "AI client is not initialised."
                    : "AI explanation is off — free translation below still works. Add Llm.ApiKey for AI explanations.";
                y += CardBlock(hint, 15, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.4f) + 8f;
                if (translationAllowed)
                {
                    if (card.TranslationStatus != null)
                    {
                        DrawTranslationSection(card, null, language, ref y);
                    }

                    if (!TranslationBusy(card))
                    {
                        CardActionChip("Translate to " + language, 14, 0f, y, () => _store?.Dispatch(StudyIntent.TranslateTapped.Instance));
                        y += 38f;
                    }
                }
            }
            else
            {
                // The explanation itself is always in the language being learned at the
                // learner level and appears at once; only the translation into the target
                // language waits for the Translate chip.
                CardSectionLabel("GIST", 0f, y, SectionLabelColor);
                y += 22f;
                y += CardBlock(info!.Gist, 20, BodyTextColor, FontStyle.Bold, 0f, y, ContentWidth, 1.4f) + 8f;

                if (info.Chunks.Count > 0)
                {
                    CardSectionLabel("BREAKDOWN", 0f, y, SectionLabelColor);
                    y += 22f;
                    var shownChunks = 0;
                    foreach (var chunk in info.Chunks)
                    {
                        if (shownChunks >= SentenceExplanation.MaxChunks)
                        {
                            break;
                        }

                        y += CardBlock("“" + chunk.Text + "” — " + chunk.Plain, 16, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 5f;
                        shownChunks++;
                    }

                    y += 4f;
                }

                if (info.Notice.Length > 0)
                {
                    CardSectionLabel("WHAT TO NOTICE", 0f, y, SectionLabelColor);
                    y += 22f;
                    y += CardBlock(info.Notice, 16, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 6f;
                }

                if (info.Grammar.Length > 0)
                {
                    CardSectionLabel("GRAMMAR", 0f, y, SectionLabelColor);
                    y += 22f;
                    y += CardBlock(info.Grammar, 16, BodyTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 6f;
                }

                if (info.Tone.Length > 0)
                {
                    CardSectionLabel("TONE", 0f, y, SectionLabelColor);
                    y += 22f;
                    y += CardBlock(info.Tone, 16, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 6f;
                }

                if (translationAllowed)
                {
                    if (card.RevealDepth >= card.FinalDepth || card.TranslationStatus != null)
                    {
                        DrawTranslationSection(card, info, language, ref y);
                    }
                    else if (info.Translation.Length > 0)
                    {
                        PrimaryCardChip("Translate to " + language, 0f, y, () => _store?.Dispatch(StudyIntent.RevealNext.Instance));
                        y += 38f;
                    }
                    else if (!TranslationBusy(card))
                    {
                        CardActionChip("Translate to " + language, 14, 0f, y, () => _store?.Dispatch(StudyIntent.TranslateTapped.Instance));
                        y += 38f;
                    }
                }
            }

            DrawAdviceAndHint(card, false, ref y);
            SetCardContentHeight(y + 2f);
        }

        /// <summary>
        /// Word/phrase card, attempt-first and level-aware: heading, quoted line, AI header row
        /// (label + language pill + Save chip), attempt line at rung 1, the WordNet senses (English
        /// learning only), and the AI ladder revealed one step per click: 2 simpler version in the
        /// learned language (first LLM call), 3 MEANING IN &lt;LANG&gt;, 4 TRANSLATION (last, counted).
        /// Offline shows a short note and the keyless Translate chip instead; a capitalised WordNet
        /// miss shows "Name or made-up word — skip" with no call (English learning only).
        /// </summary>
        /// <summary>
        /// A clickable left-aligned text block inside the card (useful chunk / closer-look sentence):
        /// transparent rounded background that shows the standard hover fill; runs onClick.
        /// </summary>
        private float CardClickableBlock(string text, int fontSize, Color color, FontStyle style, float x, float y, float width, Action onClick, float spacing = 1.375f)
        {
            var lines = WrapLines(text, fontSize, width, style);
            var lineHeight = fontSize * spacing;
            var height = lines.Count * lineHeight;

            var bgGo = new GameObject("CardLinkBg");
            var bg = bgGo.AddComponent<Image>();
            bg.sprite = RoundedSprite();
            bg.type = Image.Type.Sliced;
            var transparent = new Color(0f, 0f, 0f, 0f);
            bg.color = transparent;
            bg.raycastTarget = false;
            var bgRect = bg.rectTransform;
            bgRect.SetParent(_cardContent!, false);
            TopLeft(bgRect, x - 4f, y - 2f, width + 8f, height + 4f);
            _cardObjects.Add(bgGo);

            var label = CreateText(_cardContent!, "CardLinkText", fontSize, color, style, TextAnchor.UpperLeft);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.text = string.Join("\n", lines);
            TopLeft(label.rectTransform, x, y, width + 2f, height + 2f);
            _cardObjects.Add(label.gameObject);

            _cardButtons.Add(new CardActionButton
            {
                Rect = bgRect,
                Background = bg,
                Normal = transparent,
                Hover = HoverFillColor,
                OnClick = onClick,
            });
            return height;
        }

        private static bool ContainsWordSequence(string text, string phrase)
        {
            var words = new List<string>();
            foreach (var word in DialogueTokenizer.Words(text))
            {
                words.Add(word);
            }

            var target = new List<string>();
            foreach (var word in DialogueTokenizer.Words(phrase))
            {
                target.Add(word);
            }

            if (target.Count == 0)
            {
                return false;
            }

            for (var start = 0; start + target.Count <= words.Count; start++)
            {
                var match = true;
                for (var i = 0; i < target.Count; i++)
                {
                    if (!string.Equals(words[start + i], target[i], StringComparison.OrdinalIgnoreCase))
                    {
                        match = false;
                        break;
                    }
                }

                if (match)
                {
                    return true;
                }
            }

            return false;
        }

        private static ParagraphSentence? FindParagraphSentenceForChunk(StudyCard card, string chunkText)
        {
            foreach (var sentence in card.ParagraphSentences)
            {
                if (ContainsWordSequence(sentence.Text, chunkText))
                {
                    return sentence;
                }
            }

            return null;
        }

        private static ParagraphSentence? FindParagraphSentenceByIndex(StudyCard card, int index)
        {
            foreach (var sentence in card.ParagraphSentences)
            {
                if (sentence.Index == index)
                {
                    return sentence;
                }
            }

            return null;
        }

        private static RepliesGroupOption? FindRepliesOption(RepliesGroupExplanation info, int optionNumber)
        {
            foreach (var option in info.Options)
            {
                if (option.Index == optionNumber)
                {
                    return option;
                }
            }

            return null;
        }

        /// <summary>
        /// Paragraph card: the teacher-like breakdown of a dialogue beat (gist, situation, useful
        /// chunks, closer look, what to notice) with the per-sentence translation behind its button.
        /// Never saved; useful chunks open their phrase card and closer-look rows open that sentence.
        /// </summary>
        private void RebuildParagraphCard(StudyCard card, StudyDependencies dependencies)
        {
            ClearCardObjects();
            var y = 0f;
            var language = dependencies.Settings.TargetLanguage;
            var translationAllowed = !dependencies.TranslateOnlyReplies;

            var heading = CreateText(_cardContent!, "ParagraphHeading", 26, BodyTextColor, FontStyle.Bold, TextAnchor.UpperLeft);
            heading.horizontalOverflow = HorizontalWrapMode.Overflow;
            heading.text = "Paragraph";
            var headingWidth = heading.preferredWidth;
            TopLeft(heading.rectTransform, 0f, 2f, headingWidth + 4f, 32f);
            _cardObjects.Add(heading.gameObject);
            y += 38f;

            var status = card.ParagraphStatus ?? LlmStatus.NotConfigured;
            var info = card.ParagraphInfo;
            var hasAnswer = (status == LlmStatus.Success || status == LlmStatus.Cached) && info != null;

            if (status == LlmStatus.Loading)
            {
                y += CardBlock("Asking the AI…", 16, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 6f;
            }
            else if (status == LlmStatus.Error)
            {
                y += CardBlock("AI error: " + card.ErrorMessage, 16, ErrorTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 8f;
                PrimaryCardChip("✦ Try again", 0f, y, () => _store?.Dispatch(StudyIntent.RevealNext.Instance));
                y += 38f;
                if (translationAllowed)
                {
                    if (card.TranslationStatus != null)
                    {
                        DrawParagraphTranslationSection(card, language, ref y);
                    }

                    if (!TranslationBusy(card))
                    {
                        CardActionChip("Translate to " + language, 14, 0f, y, () => _store?.Dispatch(StudyIntent.TranslateTapped.Instance));
                        y += 38f;
                    }
                }
            }
            else if (!hasAnswer)
            {
                var hint = status == LlmStatus.NotInitialised
                    ? "AI client is not initialised."
                    : "AI explanation is off — free translation below still works. Add Llm.ApiKey for AI explanations.";
                y += CardBlock(hint, 15, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.4f) + 8f;
                if (translationAllowed)
                {
                    if (card.TranslationStatus != null)
                    {
                        DrawParagraphTranslationSection(card, language, ref y);
                    }

                    if (!TranslationBusy(card))
                    {
                        CardActionChip("Translate to " + language, 14, 0f, y, () => _store?.Dispatch(StudyIntent.TranslateTapped.Instance));
                        y += 38f;
                    }
                }
            }
            else
            {
                CardSectionLabel("GIST", 0f, y, SectionLabelColor);
                y += 22f;
                y += CardBlock(info!.Gist, 20, BodyTextColor, FontStyle.Bold, 0f, y, ContentWidth, 1.4f) + 8f;

                if (info.Situation.Length > 0)
                {
                    CardSectionLabel("SITUATION", 0f, y, SectionLabelColor);
                    y += 22f;
                    y += CardBlock(info.Situation, 16, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 8f;
                }

                if (info.Chunks.Count > 0)
                {
                    CardSectionLabel("USEFUL CHUNKS", 0f, y, SectionLabelColor);
                    y += 22f;
                    var shown = 0;
                    foreach (var chunk in info.Chunks)
                    {
                        if (shown >= ParagraphExplanation.MaxChunks)
                        {
                            break;
                        }

                        var chunkText = chunk.Text;
                        var row = "“" + chunkText + "” — " + chunk.Plain;
                        var sentence = FindParagraphSentenceForChunk(card, chunkText);
                        if (sentence != null)
                        {
                            var entryLine = sentence.EntryLine;
                            var entrySeq = sentence.EntrySeq;
                            y += CardClickableBlock(row, 16, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth, () =>
                            {
                                Plugin.Logger.LogInfo($"Paragraph chunk clicked: \"{chunkText}\" in {entryLine.Key}");
                                _store?.Dispatch(new StudyIntent.WordTapped(entryLine, chunkText, entrySeq, replyOption: false));
                            }) + 5f;
                        }
                        else
                        {
                            y += CardBlock(row, 16, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 5f;
                        }

                        shown++;
                    }

                    y += 4f;
                }

                if (info.Candidates.Count > 0)
                {
                    CardSectionLabel("CLOSER LOOK", 0f, y, SectionLabelColor);
                    y += 22f;
                    foreach (var candidate in info.Candidates)
                    {
                        var sentence = FindParagraphSentenceByIndex(card, candidate.Index);
                        var why = candidate.Why.Length > 0 ? " — " + candidate.Why : string.Empty;
                        var row = candidate.Index + ". " + (sentence != null ? "“" + sentence.Text + "”" : "Sentence " + candidate.Index) + why;
                        if (sentence != null)
                        {
                            var s = sentence;
                            y += CardClickableBlock(row, 16, BodyTextColor, FontStyle.Normal, 0f, y, ContentWidth, () =>
                            {
                                Plugin.Logger.LogInfo($"Paragraph sentence clicked: {s.Index} ({s.EntryLine.Key})");
                                _store?.Dispatch(new StudyIntent.SentenceRequested(s.EntryLine, s.EntrySeq, replyOption: false, sentenceIndex: s.SentenceIndexInEntry));
                            }) + 5f;
                        }
                        else
                        {
                            y += CardBlock(row, 16, BodyTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 5f;
                        }
                    }

                    y += 4f;
                }

                if (info.Notice.Length > 0)
                {
                    CardSectionLabel("WHAT TO NOTICE", 0f, y, SectionLabelColor);
                    y += 22f;
                    y += CardBlock(info.Notice, 16, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 6f;
                }

                if (translationAllowed)
                {
                    if (card.RevealDepth >= card.FinalDepth || card.TranslationStatus != null)
                    {
                        DrawParagraphTranslationSection(card, language, ref y);
                    }
                    else if (info.HasTranslation)
                    {
                        PrimaryCardChip("Translate to " + language, 0f, y, () => _store?.Dispatch(StudyIntent.RevealNext.Instance));
                        y += 38f;
                    }
                    else if (!TranslationBusy(card))
                    {
                        CardActionChip("Translate to " + language, 14, 0f, y, () => _store?.Dispatch(StudyIntent.TranslateTapped.Instance));
                        y += 38f;
                    }
                }
            }

            DrawAdviceAndHint(card, false, ref y);
            SetCardContentHeight(y + 2f);
        }

        private void DrawParagraphTranslationSection(StudyCard card, string language, ref float y)
        {
            CardSectionLabel("TRANSLATION · " + language.ToUpperInvariant(), 0f, y, SectionLabelColor);
            y += 22f;
            var status = card.TranslationStatus;
            if (status == LlmStatus.Loading)
            {
                y += CardBlock("Translating…", 16, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 6f;
                return;
            }

            if (status == LlmStatus.Error)
            {
                y += CardBlock("Translation error: " + card.TranslationError, 15, ErrorTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.4f) + 6f;
                return;
            }

            if (status == LlmStatus.Success)
            {
                y += CardBlock(card.Translation, 17, BodyTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 6f;
                return;
            }

            var info = card.ParagraphInfo;
            var any = false;
            if (info != null)
            {
                for (var i = 0; i < info.Translations.Count; i++)
                {
                    var line = info.Translations[i].Trim();
                    if (line.Length == 0)
                    {
                        continue;
                    }

                    any = true;
                    var text = info.Translations.Count > 1 ? (i + 1) + ". " + line : line;
                    y += CardBlock(text, 17, BodyTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 4f;
                }
            }

            if (!any)
            {
                y += CardBlock(card.Translation, 17, BodyTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 4f;
            }

            y += 2f;
        }

        /// <summary>
        /// Replies-group card: every reply option in simple language with its tone, how the options
        /// differ, and what to notice. No recommendation, no translation, never saved.
        /// </summary>
        private void RebuildRepliesGroupCard(StudyCard card, StudyDependencies dependencies)
        {
            ClearCardObjects();
            var y = 0f;

            var heading = CreateText(_cardContent!, "RepliesHeading", 26, BodyTextColor, FontStyle.Bold, TextAnchor.UpperLeft);
            heading.horizontalOverflow = HorizontalWrapMode.Overflow;
            heading.text = "Replies";
            var headingWidth = heading.preferredWidth;
            TopLeft(heading.rectTransform, 0f, 2f, headingWidth + 4f, 32f);
            _cardObjects.Add(heading.gameObject);
            y += 38f;

            var status = card.RepliesStatus ?? LlmStatus.NotConfigured;
            var info = card.RepliesInfo;
            var hasAnswer = (status == LlmStatus.Success || status == LlmStatus.Cached) && info != null;

            if (status == LlmStatus.Loading)
            {
                y += CardBlock("Asking the AI…", 16, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 6f;
            }
            else if (status == LlmStatus.Error)
            {
                y += CardBlock("AI error: " + card.ErrorMessage, 16, ErrorTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 8f;
                PrimaryCardChip("✦ Try again", 0f, y, () => _store?.Dispatch(StudyIntent.RevealNext.Instance));
                y += 38f;
            }
            else if (!hasAnswer)
            {
                var hint = status == LlmStatus.NotInitialised
                    ? "AI client is not initialised."
                    : "AI explanation is off — add Llm.ApiKey in the plugin config.";
                y += CardBlock(hint, 15, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.4f) + 8f;
            }
            else
            {
                for (var i = 0; i < card.RepliesLines.Count; i++)
                {
                    var optionNumber = i + 1;
                    var line = card.RepliesLines[i];
                    y += CardBlock(optionNumber + ". " + line.Text, 16, BodyTextColor, FontStyle.Bold, 0f, y, ContentWidth, 1.375f) + 2f;
                    var analysis = FindRepliesOption(info!, optionNumber);
                    if (analysis != null)
                    {
                        if (analysis.Plain.Length > 0)
                        {
                            y += CardBlock(analysis.Plain, 16, SoftTextColor, FontStyle.Normal, 14f, y, ContentWidth - 14f, 1.375f) + 2f;
                        }

                        if (analysis.Tone.Length > 0)
                        {
                            y += CardBlock("Tone: " + analysis.Tone, 15, GoldColor, FontStyle.Italic, 14f, y, ContentWidth - 14f, 1.4f) + 8f;
                        }
                        else
                        {
                            y += 6f;
                        }
                    }
                    else
                    {
                        y += 6f;
                    }
                }

                if (info!.Difference.Length > 0)
                {
                    CardSectionLabel("HOW THEY DIFFER", 0f, y, SectionLabelColor);
                    y += 22f;
                    y += CardBlock(info.Difference, 16, BodyTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 8f;
                }

                if (info.Notice.Length > 0)
                {
                    CardSectionLabel("WHAT TO NOTICE", 0f, y, SectionLabelColor);
                    y += 22f;
                    y += CardBlock(info.Notice, 16, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 6f;
                }
            }

            DrawAdviceAndHint(card, false, ref y);
            SetCardContentHeight(y + 2f);
        }

        private void RebuildCard(StudyCard card, bool earlier, StudyDependencies dependencies, bool showAdvice)
        {
            if (card.Scope == StudyCardScope.Sentence)
            {
                RebuildSentenceCard(card, earlier, dependencies, showAdvice);
                return;
            }

            if (card.Scope == StudyCardScope.Paragraph)
            {
                RebuildParagraphCard(card, dependencies);
                return;
            }

            if (card.Scope == StudyCardScope.RepliesGroup)
            {
                RebuildRepliesGroupCard(card, dependencies);
                return;
            }

            ClearCardObjects();
            var y = 0f;
            var language = dependencies.Settings.TargetLanguage;

            // Heading row: word, optional base-form chip.
            var isPhrase = IsPhraseCard(card);
            if (isPhrase)
            {
                var phraseWidth = earlier ? ContentWidth - 150f : ContentWidth - 32f;
                var phraseFont = 24;
                var lineHeight = 30f;
                var headingLines = WrapLines(StudyFormat.CardWord(card), phraseFont, phraseWidth, FontStyle.Bold);
                if (headingLines.Count > 2)
                {
                    // Cap dragged phrases at two lines: shrink 24 -> 20, then ellipsize the second line.
                    phraseFont = 20;
                    lineHeight = 25f;
                    headingLines = WrapLines(StudyFormat.CardWord(card), phraseFont, phraseWidth, FontStyle.Bold);
                    if (headingLines.Count > 2)
                    {
                        headingLines = headingLines.GetRange(0, 2);
                        headingLines[1] = Ellipsize(headingLines[1] + "…", phraseFont, phraseWidth, FontStyle.Bold);
                    }
                }

                var heading = CreateText(_cardContent!, "Heading", phraseFont, BodyTextColor, FontStyle.Bold, TextAnchor.UpperLeft);
                heading.horizontalOverflow = HorizontalWrapMode.Overflow;
                heading.text = string.Join("\n", headingLines);
                TopLeft(heading.rectTransform, 0f, 0f, ContentWidth, headingLines.Count * lineHeight + 2f);
                _cardObjects.Add(heading.gameObject);
                y += headingLines.Count * lineHeight + 8f;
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

                    y += 38f;
                }
            }

            if (card.IsReplyOption)
            {
                var tag = CreateText(_cardContent!, "ReplyTag", 12, GoldColor, FontStyle.Bold, TextAnchor.UpperLeft);
                tag.horizontalOverflow = HorizontalWrapMode.Overflow;
                tag.text = "REPLY OPTION — not chosen yet";
                TopLeft(tag.rectTransform, 0f, y, ContentWidth, 18f);
                _cardObjects.Add(tag.gameObject);
                y += 20f;
            }

            // Quoted line from the game, with a blue bar on the left like the gloss reader.
            var quoteLines = WrapLines(card.Line.Text, 17, ContentWidth - 16f, FontStyle.Italic);
            var quoteHeight = quoteLines.Count * 24f;
            var barGo = new GameObject("QuoteBar");
            var bar = barGo.AddComponent<Image>();
            bar.color = QuoteBarColor;
            bar.raycastTarget = false;
            var barRect = bar.rectTransform;
            barRect.SetParent(_cardContent!, false);
            TopLeft(barRect, 0f, y, 3f, Mathf.Max(16f, quoteHeight - 2f));
            _cardObjects.Add(barGo);

            var quote = CreateText(_cardContent!, "Quote", 17, QuoteTextColor, FontStyle.Italic, TextAnchor.UpperLeft);
            quote.horizontalOverflow = HorizontalWrapMode.Overflow;
            quote.text = string.Join("\n", quoteLines);
            TopLeft(quote.rectTransform, 13f, y, ContentWidth - 10f, quoteHeight + 2f);
            _cardObjects.Add(quote.gameObject);
            y += quoteHeight + 10f;

            // AI header row: label, language pill, and the explicit Save chip right-aligned.
            var aiLabel = CreateText(_cardContent!, "AiLabel", 13, AiAccentColor, FontStyle.Bold, TextAnchor.UpperLeft);
            aiLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
            aiLabel.text = "✦ AI TUTOR";
            var aiLabelWidth = aiLabel.preferredWidth;
            TopLeft(aiLabel.rectTransform, 0f, y, aiLabelWidth + 4f, 20f);
            _cardObjects.Add(aiLabel.gameObject);
            CardPill(language, 13, new Color(0.17f, 0.19f, 0.24f, 1f), ChipFgColor, aiLabelWidth + 8f, y + 1f, 22f, 8f);

            CardActionChip(
                card.Saved ? "✓ Saved" : "Save",
                14,
                ContentWidth - 2f,
                y - 3f,
                () => _store?.Dispatch(StudyIntent.SaveCard.Instance),
                card.Saved ? SavedColor : GoldColor,
                card.Saved ? SavedChipBg : PrimaryChipBg,
                card.Saved ? SavedChipHover : PrimaryChipHover,
                rightAligned: true);
            y += 38f;

            DrawSaveBanner(card, ref y);

            var depth = card.RevealDepth;

            // Rung 1: attempt prompt, or the name skip note.
            if (card.NameSkip)
            {
                y += CardBlock("Name or made-up word — skip", 16, GoldColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 8f;
            }
            else if (depth == 1)
            {
                y += CardBlock("What does it mean here? Make a guess, then reveal.", 15, SoftTextColor, FontStyle.Italic, 0f, y, ContentWidth, 1.4f) + 8f;
            }

            // Revealed AI ladder: SIMPLER VERSION (rung 2), MEANING IN <LANG> (rung 3), TRANSLATION (rung 4).
            if (depth >= 2)
            {
                var llm = card.Llm;
                if (llm.Status == LlmStatus.Loading)
                {
                    y += CardBlock("Writing a simpler version of this line…", 16, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 6f;
                }
                else if (llm.Status == LlmStatus.Error)
                {
                    y += CardBlock("AI error: " + llm.ErrorMessage, 16, ErrorTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 6f;
                }
                else if (llm.HasAnswer && llm.Explanation != null)
                {
                    var explanation = llm.Explanation;
                    if (explanation.IsName)
                    {
                        // The model itself says this is a name / made-up word: show only the skip
                        // note (no rephrase, meaning or translation for a name).
                        y += CardBlock("Name or made-up word — skip", 16, GoldColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 8f;
                    }
                    else
                    {
                        if (explanation.Rephrase.Length > 0)
                        {
                            CardSectionLabel("SIMPLER VERSION", 0f, y, SectionLabelColor);
                            y += 22f;
                            y += CardBlock(explanation.Rephrase, 16, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 8f;
                        }

                        if (depth >= 3 && explanation.MeaningHere.Length > 0)
                        {
                            CardSectionLabel("MEANING IN " + language.ToUpperInvariant(), 0f, y, SectionLabelColor);
                            y += 22f;
                            y += CardBlock(explanation.MeaningHere, 18, BodyTextColor, FontStyle.Bold, 0f, y, ContentWidth, 1.375f) + 8f;
                        }
                    }
                }
            }

            if (depth >= 4 || card.TranslationStatus != null)
            {
                DrawTranslationSection(card, null, language, ref y);
            }

            // Action chips: the next reveal step, or the keyless Translate chip when AI is unavailable.
            var modelSaysName = depth >= 2 && card.Llm.HasAnswer && card.Llm.Explanation != null && card.Llm.Explanation.IsName;
            if (!card.TranslationRevealed && !modelSaysName)
            {
                var llm = card.Llm;
                if (depth == 1)
                {
                    if (!card.NameSkip)
                    {
                        if (llm.Status == LlmStatus.NotConfigured || llm.Status == LlmStatus.NotInitialised)
                        {
                            var hint = llm.Status == LlmStatus.NotInitialised
                                ? "AI client is not initialised."
                                : "AI explanation is off — free dictionary + translation still work. Add Llm.ApiKey for the AI ladder.";
                            y += CardBlock(hint, 15, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.4f) + 8f;
                            if (card.TranslationStatus != LlmStatus.Loading)
                            {
                                CardActionChip("Translate to " + language, 14, 0f, y, () => _store?.Dispatch(StudyIntent.TranslateTapped.Instance));
                                y += 38f;
                            }
                        }
                        else
                        {
                            PrimaryCardChip("✦ Show me more →", 0f, y, () => _store?.Dispatch(StudyIntent.RevealNext.Instance));
                            y += 38f;
                        }
                    }
                }
                else if (depth == 2)
                {
                    if (llm.Status == LlmStatus.Loading)
                    {
                        // loading text is already shown above; nothing to click yet
                    }
                    else if (llm.Status == LlmStatus.Error)
                    {
                        PrimaryCardChip("✦ Try again", 0f, y, () => _store?.Dispatch(StudyIntent.RevealNext.Instance));
                        y += 38f;
                        if (card.TranslationStatus != LlmStatus.Loading &&
                            (card.TranslationStatus == null || card.TranslationStatus == LlmStatus.Error))
                        {
                            CardActionChip("Translate to " + language, 14, 0f, y, () => _store?.Dispatch(StudyIntent.TranslateTapped.Instance));
                            y += 38f;
                        }
                    }
                    else if (llm.HasAnswer)
                    {
                        PrimaryCardChip("Meaning in " + language + " ›", 0f, y, () => _store?.Dispatch(StudyIntent.RevealNext.Instance));
                        y += 38f;
                    }
                }
                else if (depth == 3)
                {
                    if (llm.HasAnswer && llm.Explanation != null && llm.Explanation.Translation.Length > 0)
                    {
                        PrimaryCardChip("Translate to " + language, 0f, y, () => _store?.Dispatch(StudyIntent.RevealNext.Instance));
                        y += 38f;
                    }
                    else if (card.TranslationStatus != LlmStatus.Loading &&
                             (card.TranslationStatus == null || card.TranslationStatus == LlmStatus.Error))
                    {
                        CardActionChip("Translate to " + language, 14, 0f, y, () => _store?.Dispatch(StudyIntent.TranslateTapped.Instance));
                        y += 38f;
                    }
                }
            }

            y += 6f;

            // DICTIONARY + SYNONYMS: free dictionaries (Wiktionary pack, WordNet, or the keyless
            // web dictionary fallback). Skipped for skipped names and for dragged phrases without
            // a pack entry; a pack phrase hit still shows its senses.
            var synonyms = new List<string>();
            if (card.NameSkip || (isPhrase && card.Senses.Count == 0))
            {
                // nothing to show here
            }
            else
            {
                var dictLabel = "DICTIONARY" + (card.DictionaryName.Length > 0 ? " · " + card.DictionaryName.ToUpperInvariant() : string.Empty);
                if (MeasureWidth(dictLabel, 13, FontStyle.Bold) > ContentWidth)
                {
                    dictLabel = Ellipsize(dictLabel, 13, ContentWidth, FontStyle.Bold);
                }

                CardSectionLabel(dictLabel, 0f, y, SectionLabelColor);
                y += 22f;
                if (card.WordNetStatus == WordNetStatus.Loading)
                {
                    y += CardBlock("Looking up the free dictionary…", 16, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 4f;
                }
                else if (card.WordNetStatus == WordNetStatus.Found && card.Senses.Count > 0)
                {
                    var shown = 0;
                    var textWidth = ContentWidth - 78f;
                    foreach (var sense in card.Senses)
                    {
                        if (shown >= StudyFormat.MaxSensesShown)
                        {
                            break;
                        }

                        var hasGloss = !string.IsNullOrWhiteSpace(sense.Gloss);
                        var translationsText = StudyFormat.TranslationsText(sense.Translations, StudyFormat.MaxTranslationsShown);
                        var bodyText = hasGloss
                            ? StudyFormat.ClipWords(sense.Gloss, StudyFormat.MaxGlossChars)
                            : translationsText;
                        if (bodyText.Length == 0 && translationsText.Length == 0)
                        {
                            continue;
                        }

                        var glossLines = WrapLines(bodyText, 17, textWidth);
                        var glossHeight = glossLines.Count * 24f;
                        CardPill(sense.PartOfSpeech, 13, PosColor(sense.PartOfSpeech), Color.white, 0f, y, 24f, 9f);
                        var gloss = CreateText(_cardContent!, "Gloss", 17, BodyTextColor, FontStyle.Normal, TextAnchor.UpperLeft);
                        gloss.horizontalOverflow = HorizontalWrapMode.Overflow;
                        gloss.text = string.Join("\n", glossLines);
                        TopLeft(gloss.rectTransform, 78f, y, textWidth, glossHeight + 2f);
                        _cardObjects.Add(gloss.gameObject);
                        var blockHeight = glossHeight;

                        // Language packs and the free web dictionary add target-language words:
                        // show them under the gloss in gold (the gloss-row body alone when empty).
                        if (hasGloss && translationsText.Length > 0)
                        {
                            var translationLines = WrapLines("→ " + translationsText, 16, textWidth);
                            var translationHeight = translationLines.Count * 22f;
                            var translation = CreateText(_cardContent!, "GlossTranslations", 16, GoldColor, FontStyle.Bold, TextAnchor.UpperLeft);
                            translation.horizontalOverflow = HorizontalWrapMode.Overflow;
                            translation.text = string.Join("\n", translationLines);
                            TopLeft(translation.rectTransform, 78f, y + glossHeight + 2f, textWidth, translationHeight + 2f);
                            _cardObjects.Add(translation.gameObject);
                            blockHeight += translationHeight + 2f;
                        }

                        y += Mathf.Max(26f, blockHeight) + 8f;

                        foreach (var synonym in sense.Synonyms)
                        {
                            if (synonyms.Count < 8 && !synonyms.Contains(synonym))
                            {
                                synonyms.Add(synonym);
                            }
                        }

                        shown++;
                    }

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
                        : card.WordNetStatus == WordNetStatus.NotAvailableForLanguage
                            ? StudyFormat.WordNetLanguageMessage
                            : card.WordNetStatus == WordNetStatus.Failed
                                ? "Free dictionary lookup failed — check your connection or use Translate."
                                : card.DictionaryName.Length > 0
                                    ? "No entry in " + card.DictionaryName + " for \"" + card.Word + "\"."
                                    : "No dictionary entry for \"" + card.Word + "\".";
                    y += CardBlock(none, 16, SoftTextColor, FontStyle.Normal, 0f, y, ContentWidth, 1.375f) + 4f;
                }
            }

            // SYNONYMS: chips flowing left to right, wrapping.
            if (synonyms.Count > 0)
            {
                y += 6f;
                CardSectionLabel("SYNONYMS", 0f, y, SectionLabelColor);
                y += 22f;
                var cx = 0f;
                foreach (var synonym in synonyms)
                {
                    var synonymLabel = synonym;
                    var chipWidth = (MeasureWidth(synonym, 15, FontStyle.Bold) * 1.06f) + 22f;
                    if (chipWidth > ContentWidth)
                    {
                        chipWidth = ContentWidth;
                        synonymLabel = Ellipsize(synonym, 15, ContentWidth - 22f, FontStyle.Bold);
                    }

                    if (cx > 0f && cx + chipWidth > ContentWidth)
                    {
                        cx = 0f;
                        y += 32f;
                    }

                    CardPill(synonymLabel, 15, ChipBgColor, ChipFgColor, cx, y, 26f, 11f);
                    cx += chipWidth + 8f;
                }

                y += 28f;
            }

            DrawAdviceAndHint(card, showAdvice, ref y);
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
            if (_dragList != list || !_dragMoved || _dragCurrent < 0 || _dragAnchor < 0)
            {
                return false;
            }

            var lo = Mathf.Min(_dragAnchor, _dragCurrent);
            var hi = Mathf.Max(_dragAnchor, _dragCurrent);
            return index >= lo && index <= hi;
        }

        /// <summary>
        /// True when the chip is the looked-up word or one of the words of the looked-up phrase
        /// (word-scope cards): those chips stay gold so the reader sees what the card explains.
        /// </summary>
        private static bool IsChipInCardSpan(Chip chip, StudyCard card)
        {
            if (card.Scope != StudyCardScope.Word || !StudyReducer.SameLine(chip.Line, card.Line))
            {
                return false;
            }

            var text = card.Line.Text ?? string.Empty;
            var index = string.IsNullOrEmpty(card.Word) ? -1 : text.IndexOf(card.Word, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return chip.Word == card.Word;
            }

            return chip.Start >= index && chip.End <= index + card.Word.Length;
        }

        /// <summary>
        /// Gesture feedback: hover = bright text + 8% white fill; drag range = bright text + 16%
        /// gold fill; the word/phrase the open card explains = gold text + 2-unit gold underline.
        /// </summary>
        private void RefreshChipColors(StudyState state)
        {
            var card = state.Card;
            for (var i = 0; i < _chips.Count; i++)
            {
                var replyChip = _chips[i];
                var drag = InDragRange(1, i);
                var hover = i == _hovered && !drag;
                var active = card != null && IsChipInCardSpan(replyChip, card);
                replyChip.Label.color = drag || i == _hovered
                    ? HighlightColor
                    : (active ? GoldColor : ReplyOrange);
                ApplyChipDecoration(replyChip, drag, hover, active);
            }

            var newestSeq = state.Transcript.Count > 0 ? state.Transcript[state.Transcript.Count - 1].Seq : -1;
            for (var i = 0; i < _tChips.Count; i++)
            {
                var chip = _tChips[i];
                var drag = InDragRange(0, i);
                var hover = i == _tHovered && !drag;
                var active = card != null && IsChipInCardSpan(chip, card);
                Color color;
                if (drag || i == _tHovered)
                {
                    color = HighlightColor;
                }
                else if (active)
                {
                    color = GoldColor;
                }
                else
                {
                    color = chip.Seq == newestSeq ? CurrentTextColor : HistoryColor;
                }

                chip.Label.color = color;
                ApplyChipDecoration(chip, drag, hover, active);
            }
        }

        private static void ApplyChipDecoration(Chip chip, bool drag, bool hover, bool active)
        {
            if (chip.Bg != null)
            {
                var showFill = drag || hover;
                chip.Bg.enabled = showFill;
                if (showFill)
                {
                    chip.Bg.color = drag ? DragFillColor : HoverFillColor;
                }
            }

            if (chip.Underline != null)
            {
                chip.Underline.enabled = active && !drag;
            }
        }

        /// <summary>Hover/drag-range fill behind a word chip (behind all labels, disabled by default).</summary>
        private Image CreateChipBg(Transform parent, List<GameObject> objects, float x, float y, float width, float lineHeight)
        {
            var go = new GameObject("TokBg");
            var image = go.AddComponent<Image>();
            image.sprite = RoundedSprite();
            image.type = Image.Type.Sliced;
            image.color = HoverFillColor;
            image.raycastTarget = false;
            var rect = image.rectTransform;
            rect.SetParent(parent, false);
            TopLeft(rect, x - 2f, y + 2f, width + 6f, lineHeight - 4f);
            rect.SetAsFirstSibling();
            image.enabled = false;
            objects.Add(go);
            return image;
        }

        /// <summary>2-unit gold underline under the active word/phrase (disabled by default).</summary>
        private Image CreateChipUnderline(Transform parent, List<GameObject> objects, float x, float y, float width, float lineHeight)
        {
            var go = new GameObject("TokUnderline");
            var image = go.AddComponent<Image>();
            image.color = GoldColor;
            image.raycastTarget = false;
            var rect = image.rectTransform;
            rect.SetParent(parent, false);
            TopLeft(rect, x, y + lineHeight - 2f, width + 2f, 2f);
            image.enabled = false;
            objects.Add(go);
            return image;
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
            _replySentenceButtons.Clear();
            _replyButtonHover = -1;
            _replyGroupButtons.Clear();
            _replyGroupHover = -1;
            _dragList = -1;
            _dragAnchor = -1;
            _dragCurrent = -1;
            _dragMoved = false;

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

                // "1." number: the reply's own button for its sentence card (reply-first,
                // mouse-only), styled like the game's reply list — white, no background. It lives
                // in the marker column, so it costs no extra vertical space and long reply lists
                // cannot push the transcript / inline card out of the panel. A transparent rect
                // is kept purely as the hit target for UpdateReplyButtons.
                var markerText = CreateText(_repliesArea!, "ReplyNo", ReplyFontSize, TextColor, FontStyle.Normal, TextAnchor.MiddleCenter);
                markerText.horizontalOverflow = HorizontalWrapMode.Overflow;
                markerText.text = (i + 1) + ".";
                var markerWidth = markerText.preferredWidth + 10f;
                const float markerHeight = 26f;
                var markerGo = new GameObject("ReplyNumber");
                var markerHit = markerGo.AddComponent<Image>();
                markerHit.color = new Color(0f, 0f, 0f, 0f);
                markerHit.raycastTarget = false; // hit-tested in UpdateReplyButtons
                var markerRect = markerHit.rectTransform;
                markerRect.SetParent(_repliesArea!, false);
                TopLeft(markerRect, x, y - 2f, markerWidth, markerHeight);
                var markerTextRect = markerText.rectTransform;
                markerTextRect.SetParent(markerRect, false);
                markerTextRect.anchorMin = new Vector2(0f, 0f);
                markerTextRect.anchorMax = new Vector2(1f, 1f);
                markerTextRect.offsetMin = new Vector2(0f, 0f);
                markerTextRect.offsetMax = new Vector2(0f, 0f);
                _chipObjects.Add(markerGo);
                _chipObjects.Add(markerText.gameObject);
                _replySentenceButtons.Add(new ReplySentenceButton
                {
                    Rect = markerRect,
                    Label = markerText,
                    Line = line,
                });
                x += markerWidth + 1f;

                // White "- " before the option text, like the game's reply list. Clicking the dash
                // opens the replies-group card (all options explained at once); the number beside
                // it opens that single reply's sentence card.
                var dash = CreateText(_repliesArea!, "ReplyDash", ReplyFontSize, TextColor, FontStyle.Normal, TextAnchor.UpperLeft);
                dash.horizontalOverflow = HorizontalWrapMode.Overflow;
                dash.text = "- ";
                var dashWidth = dash.preferredWidth;
                TopLeft(dash.rectTransform, x, y, dashWidth + 6f, lineHeight);
                _chipObjects.Add(dash.gameObject);
                _replyGroupButtons.Add(new ReplyGroupButton
                {
                    Rect = dash.rectTransform,
                    Label = dash,
                });
                x += dashWidth;

                // One hanging indent per option: wrapped lines and the first word line up at the
                // same x (54 from the content column, or just after the dash for 2-digit numbers).
                var indent = Mathf.Max(x, ReplyTextIndent - ReplyIndent);
                x = indent;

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
                        var bg = CreateChipBg(_repliesArea!, _chipObjects, x, y, width, lineHeight);
                        TopLeft(label.rectTransform, x, y, width + 8f, lineHeight);
                        var underline = CreateChipUnderline(_repliesArea!, _chipObjects, x, y, width, lineHeight);
                        _chips.Add(new Chip { Rect = label.rectTransform, Label = label, Word = token.Text, Line = line, Seq = 0, Start = token.Start, End = token.Start + token.Length, Bg = bg, Underline = underline });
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

        /// <summary>Hover + click for speaker names in the transcript (each spoken line's sentence-card trigger).</summary>
        private bool UpdateTranscriptSentenceButtons(Vector2 mouse, bool overViewport)
        {
            if (_transcriptSentenceButtons.Count == 0)
            {
                return false;
            }

            var over = -1;
            if (overViewport)
            {
                for (var i = 0; i < _transcriptSentenceButtons.Count; i++)
                {
                    if (RectTransformUtility.RectangleContainsScreenPoint(_transcriptSentenceButtons[i].Rect, mouse, null))
                    {
                        over = i;
                        break;
                    }
                }
            }

            if (over != _transcriptSentenceHover)
            {
                _transcriptSentenceHover = over;
                for (var i = 0; i < _transcriptSentenceButtons.Count; i++)
                {
                    var button = _transcriptSentenceButtons[i];
                    button.Label.color = i == over ? HighlightColor : button.Normal;
                }
            }

            if (over >= 0 && Input.GetMouseButtonDown(0))
            {
                var button = _transcriptSentenceButtons[over];
                _store!.Dispatch(new StudyIntent.SentenceRequested(button.Line, button.Seq, replyOption: false));
                return true;
            }

            return false;
        }

        /// <summary>
        /// Hover + click for the reply list controls: the reply number opens that reply's sentence
        /// card; the dash opens the replies-group card (all options explained at once).
        /// </summary>
        private bool UpdateReplyButtons(Vector2 mouse)
        {
            var overNumber = -1;
            for (var i = 0; i < _replySentenceButtons.Count; i++)
            {
                if (RectTransformUtility.RectangleContainsScreenPoint(_replySentenceButtons[i].Rect, mouse, null))
                {
                    overNumber = i;
                    break;
                }
            }

            var overGroup = -1;
            if (overNumber < 0)
            {
                for (var i = 0; i < _replyGroupButtons.Count; i++)
                {
                    if (RectTransformUtility.RectangleContainsScreenPoint(_replyGroupButtons[i].Rect, mouse, null))
                    {
                        overGroup = i;
                        break;
                    }
                }
            }

            SetReplyButtonHover(overNumber);
            SetReplyGroupHover(overGroup);
            if (!Input.GetMouseButtonDown(0))
            {
                return false;
            }

            if (overNumber >= 0)
            {
                var line = _replySentenceButtons[overNumber].Line;
                Plugin.Logger.LogInfo($"Explain sentence clicked for reply {line.Key}");
                _store!.Dispatch(new StudyIntent.SentenceRequested(line, null, replyOption: true));
                return true;
            }

            if (overGroup >= 0)
            {
                Plugin.Logger.LogInfo("Replies group clicked");
                _store!.Dispatch(StudyIntent.RepliesGroupRequested.Instance);
                return true;
            }

            return false;
        }

        private void SetReplyButtonHover(int over)
        {
            if (over == _replyButtonHover)
            {
                return;
            }

            _replyButtonHover = over;
            for (var i = 0; i < _replySentenceButtons.Count; i++)
            {
                var button = _replySentenceButtons[i];
                button.Label.color = i == over ? HighlightColor : TextColor;
            }
        }

        private void SetReplyGroupHover(int over)
        {
            if (over == _replyGroupHover)
            {
                return;
            }

            _replyGroupHover = over;
            for (var i = 0; i < _replyGroupButtons.Count; i++)
            {
                _replyGroupButtons[i].Label.color = i == over ? HighlightColor : TextColor;
            }
        }

        /// <summary>Hover + click for the speaker em dash in the transcript (opens the paragraph card for that beat).</summary>
        private bool UpdateTranscriptParagraphButtons(Vector2 mouse, bool overViewport)
        {
            if (_transcriptParagraphButtons.Count == 0)
            {
                return false;
            }

            var over = -1;
            if (overViewport)
            {
                for (var i = 0; i < _transcriptParagraphButtons.Count; i++)
                {
                    if (RectTransformUtility.RectangleContainsScreenPoint(_transcriptParagraphButtons[i].Rect, mouse, null))
                    {
                        over = i;
                        break;
                    }
                }
            }

            if (over != _transcriptParagraphHover)
            {
                _transcriptParagraphHover = over;
                for (var i = 0; i < _transcriptParagraphButtons.Count; i++)
                {
                    var button = _transcriptParagraphButtons[i];
                    button.Label.color = i == over ? HighlightColor : button.Normal;
                }
            }

            if (over >= 0 && Input.GetMouseButtonDown(0))
            {
                var seq = _transcriptParagraphButtons[over].Seq;
                Plugin.Logger.LogInfo($"Explain paragraph clicked for entry {seq}");
                _store!.Dispatch(new StudyIntent.ParagraphRequested(seq));
                return true;
            }

            return false;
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
            return StudyLayout.EffectiveRepliesBottom(panelHeight, _repliesHeight);
        }

        private void ApplyBottomLayout()
        {
            var panelHeight = _panelRect != null ? _panelRect.rect.height : 1080f;
            LayoutPanelTrim(panelHeight);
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

        /// <summary>Trims text with an ellipsis so it fits in maxWidth at this font size/style.</summary>
        private string Ellipsize(string text, int fontSize, float maxWidth, FontStyle style = FontStyle.Normal)
        {
            if (string.IsNullOrEmpty(text) || MeasureWidth(text, fontSize, style) <= maxWidth)
            {
                return text;
            }

            var trimmed = text;
            while (trimmed.Length > 1 && MeasureWidth(trimmed + "…", fontSize, style) > maxWidth)
            {
                trimmed = trimmed.Substring(0, trimmed.Length - 1);
            }

            return trimmed.TrimEnd(' ', ',', ';', ':', '-') + "…";
        }

        private static string EntryPrefixName(TranscriptEntry entry)
        {
            return entry.Line.Speaker.Length > 0 ? entry.Line.Speaker.ToUpperInvariant() : "???";
        }

        private static string EntryPrefix(TranscriptEntry entry)
        {
            return EntryPrefixName(entry) + " — ";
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

        /// <summary>Recycles a transcript entry label instead of creating a new GameObject.</summary>
        private Text AcquireEntryText(string name, int size, Color color, FontStyle style)
        {
            Text text;
            if (_pooledTexts.Count > 0)
            {
                text = _pooledTexts[_pooledTexts.Count - 1];
                _pooledTexts.RemoveAt(_pooledTexts.Count - 1);
                text.gameObject.name = name;
                if (!text.gameObject.activeSelf)
                {
                    text.gameObject.SetActive(true);
                }
            }
            else
            {
                text = CreateText(_contentRect!, name, size, color, style, TextAnchor.UpperLeft);
            }

            text.font = _font;
            text.fontSize = size;
            text.color = color;
            text.fontStyle = style;
            text.alignment = TextAnchor.UpperLeft;
            text.raycastTarget = false;
            text.supportRichText = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.text = string.Empty;
            return text;
        }

        /// <summary>Recycles a transcript entry image (word fill, underline or card anchor bar).</summary>
        private Image AcquireEntryImage(string name, Color color, bool rounded)
        {
            Image image;
            if (_pooledImages.Count > 0)
            {
                image = _pooledImages[_pooledImages.Count - 1];
                _pooledImages.RemoveAt(_pooledImages.Count - 1);
                image.gameObject.name = name;
                if (!image.gameObject.activeSelf)
                {
                    image.gameObject.SetActive(true);
                }
            }
            else
            {
                var go = new GameObject(name);
                image = go.AddComponent<Image>();
                image.rectTransform.SetParent(_contentRect!, false);
            }

            image.sprite = rounded ? RoundedSprite() : null;
            image.type = rounded ? Image.Type.Sliced : Image.Type.Simple;
            image.color = color;
            image.raycastTarget = false;
            image.enabled = true;
            return image;
        }

        private void ClearTranscriptObjects()
        {
            foreach (var go in _tObjects)
            {
                if (go == null)
                {
                    continue;
                }

                go.SetActive(false);
                var text = go.GetComponent<Text>();
                if (text != null)
                {
                    _pooledTexts.Add(text);
                    continue;
                }

                var image = go.GetComponent<Image>();
                if (image != null)
                {
                    _pooledImages.Add(image);
                }
            }

            _tObjects.Clear();
            _tChips.Clear();
            _transcriptSentenceButtons.Clear();
            _transcriptParagraphButtons.Clear();
            _transcriptSentenceHover = -1;
            _transcriptParagraphHover = -1;
            _builtTranscript = null;
            _builtFirst = -1;
            _builtLast = -1;
        }

        private void RebuildTranscript(StudyState state)
        {
            _transcriptDirty = false;

            var entries = state.Transcript;
            var count = entries.Count;
            var tops = new float[count];
            var heights = new float[count];

            // Inline card: inserted into the flow directly below the entry it explains. The owning
            // entry is the anchored one (CardAnchorSeq), else the entry with the same line, else
            // the card goes after the last entry (reply options, newest-line cards, stale anchors).
            var cardOn = _cardVisible && state.Card != null;
            var anchorIndex = -1;
            if (cardOn)
            {
                if (state.CardAnchorSeq.HasValue)
                {
                    for (var i = 0; i < count; i++)
                    {
                        if (entries[i].Seq == state.CardAnchorSeq.Value)
                        {
                            anchorIndex = i;
                            break;
                        }
                    }
                }

                if (anchorIndex < 0)
                {
                    for (var i = 0; i < count; i++)
                    {
                        if (StudyReducer.SameLine(entries[i].Line, state.Card!.Line))
                        {
                            anchorIndex = i;
                            break;
                        }
                    }
                }

                if (anchorIndex < 0)
                {
                    anchorIndex = count - 1; // after the last entry (-1 when the log is empty)
                }
            }

            var cardHeight = cardOn ? _cardContentHeight : 0f;
            var y = 0f;
            var cardTop = 0f;
            for (var i = 0; i < count; i++)
            {
                var height = MeasureEntryHeight(entries[i], i == count - 1);
                tops[i] = y;
                heights[i] = height;
                y += height;
                if (cardOn && i == anchorIndex)
                {
                    cardTop = y + CardInlineTopGap;
                    y = cardTop + cardHeight + CardInlineBottomGap;
                }
            }

            if (cardOn && anchorIndex < 0)
            {
                // No spoken entry to attach to (empty log or anchor not found): card at the end.
                cardTop = y + (count > 0 ? CardInlineTopGap : 0f);
                y = cardTop + cardHeight + CardInlineBottomGap;
            }

            var total = y;
            if (_cardRoot != null && cardOn)
            {
                TopLeft(_cardRoot, 0f, cardTop, ContentWidth, Mathf.Max(1f, cardHeight));
            }

            _placeholderText!.gameObject.SetActive(count == 0 && !cardOn);

            // Replies stay pinned at the bottom; the transcript fills the space above them and the
            // card is part of the transcript content, so one scroll reaches everything.
            var panelHeight = _panelRect != null ? _panelRect.rect.height : 1080f;
            var repliesBottom = EffectiveRepliesBottom(panelHeight);
            var bottomOffset = repliesBottom + _repliesHeight + RepliesGap;
            _viewportTop = ViewportTopOffset;
            ApplyBottomLayout();
            var viewportHeight = _viewportRect!.rect.height;

            // Pill: rounded chip at the bottom-right just above the replies block.
            if (_pillRect != null)
            {
                TopLeft(_pillRect, PanelWidth - Pad - 2f - _pillWidth, panelHeight - bottomOffset - 38f, _pillWidth, 30f);
            }

            if (total <= 0.01f)
            {
                ClearTranscriptObjects();
                _tHovered = -1;
                _dragList = -1;
                _dragAnchor = -1;
                _dragCurrent = -1;
                _dragMoved = false;
                _maxScroll = 0f;
                _scrollPos = 0f;
                _contentRect!.sizeDelta = new Vector2(ContentWidth, 1f);
                _contentRect.anchoredPosition = Vector2.zero;
                UpdateScrollbar(viewportHeight, state.Transcript.Count > 0);
                RefreshChipColors(state);
                return;
            }

            _maxScroll = Math.Max(0f, total - viewportHeight);
            if (_pendingCardScroll)
            {
                _pendingCardScroll = false;
                // Bring the freshly opened card into view: if the line + card fit, pin the card's
                // bottom to the viewport bottom (line peeks above it); otherwise put the card's top
                // just under the top edge so reading starts at its heading.
                var lineHeight = anchorIndex >= 0 && anchorIndex < count ? heights[anchorIndex] : 0f;
                if (anchorIndex >= 0 && lineHeight + CardInlineTopGap + cardHeight <= viewportHeight)
                {
                    _scrollPos = cardTop + cardHeight + CardInlineBottomGap - viewportHeight;
                }
                else
                {
                    _scrollPos = cardTop - 36f;
                }

                if (float.IsNaN(_scrollPos))
                {
                    _scrollPos = 0f;
                }

                _scrollPos = Mathf.Clamp(_scrollPos, 0f, _maxScroll);
            }

            if (float.IsNaN(_scrollPos) || _scrollPos > _maxScroll)
            {
                _scrollPos = _maxScroll; // includes the float.MaxValue "follow" sentinel
            }

            // Short transcript: start at the top of the viewport (no empty upper-left block in the
            // panel); long transcripts scroll as before.
            var contentOffset = _scrollPos;

            // Visible entry window (with a small buffer) for this scroll position.
            var viewTop = _scrollPos;
            var viewBottom = _scrollPos + viewportHeight;
            var first = count;
            var last = -1;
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

                if (first == count)
                {
                    first = i;
                }

                last = i;
            }

            // A scroll step can move the content without changing the layout or the visible
            // window: keep the built entry objects and just move them (no destroy/recreate per
            // wheel notch).
            var sameLayout = ReferenceEquals(_builtTranscript, entries) &&
                             _builtCardOn == cardOn &&
                             _builtAnchor == anchorIndex &&
                             Mathf.Abs(_builtCardHeight - cardHeight) < 0.01f &&
                             Mathf.Abs(_builtViewportHeight - viewportHeight) < 0.01f &&
                             Mathf.Abs(_builtTotal - total) < 0.01f;
            if (sameLayout && _builtFirst == first && _builtLast == last)
            {
                _contentRect!.anchoredPosition = new Vector2(0f, contentOffset);
                UpdateScrollbar(viewportHeight, state.Transcript.Count > 0);
                RefreshChipColors(state);
                return;
            }

            ClearTranscriptObjects();
            _tHovered = -1;
            _dragList = -1;
            _dragAnchor = -1;
            _dragCurrent = -1;
            _dragMoved = false;

            _contentRect!.sizeDelta = new Vector2(ContentWidth, Math.Max(total, 1f));
            _contentRect.anchoredPosition = new Vector2(0f, contentOffset);

            for (var i = first; i <= last; i++)
            {
                BuildEntryView(entries, i, tops[i]);
                if (cardOn && i == anchorIndex)
                {
                    // Gold marker on the left edge of the entry the open card belongs to.
                    var barImage = AcquireEntryImage("AnchorBar", GoldColor, rounded: false);
                    TopLeft(barImage.rectTransform, -12f, tops[i] + 2f, 3f, Mathf.Max(10f, heights[i] - 4f));
                    barImage.rectTransform.SetAsLastSibling();
                    _tObjects.Add(barImage.gameObject);
                }
            }

            _builtTranscript = entries;
            _builtFirst = first;
            _builtLast = last;
            _builtCardOn = cardOn;
            _builtAnchor = anchorIndex;
            _builtCardHeight = cardHeight;
            _builtViewportHeight = viewportHeight;
            _builtTotal = total;

            UpdateScrollbar(viewportHeight, state.Transcript.Count > 0);
            RefreshChipColors(state);
        }

        /// <summary>
        /// Subtle scroll indicator in the panel's right margin, visible whenever the log has
        /// entries (like the game's own log line): a 2-unit track with a small round thumb that
        /// sits at the top when everything fits and moves down as the reader scrolls.
        /// </summary>
        private void UpdateScrollbar(float viewportHeight, bool hasEntries)
        {
            if (_scrollTrackGo == null || _scrollThumbRect == null || _scrollTrackRect == null)
            {
                return;
            }

            if (_scrollTrackGo.activeSelf != hasEntries)
            {
                _scrollTrackGo.SetActive(hasEntries);
            }

            if (!hasEntries)
            {
                return;
            }

            var trackHeight = Mathf.Max(20f, viewportHeight - 20f);
            TopLeft(_scrollTrackRect, Pad + ContentWidth + 8f, _viewportTop + 10f, 2f, trackHeight);
            var progress = _maxScroll > 0f ? Mathf.Clamp01(_scrollPos / _maxScroll) : 0f;
            _scrollThumbRect.sizeDelta = new Vector2(10f, 10f);
            _scrollThumbRect.anchoredPosition = new Vector2(0f, -(5f + (progress * (trackHeight - 10f))));
        }

        private void BuildEntryView(IReadOnlyList<TranscriptEntry> entries, int index, float top)
        {
            var entry = entries[index];
            var newest = index == entries.Count - 1;
            var size = newest ? CurrentFontSize : HistoryFontSize;
            var lineHeight = newest ? CurrentLineHeight : HistoryLineHeight;
            var color = newest ? CurrentTextColor : HistoryColor;
            var y = top;

            // Speaker prefix, bold caps, inline like "KIM KITSURAGI — ". The speaker name opens the
            // sentence card; the em dash after it opens the paragraph card for this entry's beat.
            var prefixStyle = _serifFont ? FontStyle.Normal : FontStyle.Bold;
            var nameText = EntryPrefixName(entry);
            const string dashText = " — ";
            var nameWidth = MeasureWidth(nameText, size, prefixStyle);
            var dashWidth = MeasureWidth(dashText, size, prefixStyle);
            var prefixWidth = nameWidth + dashWidth;
            var x = 0f;
            if (prefixWidth > ContentWidth)
            {
                // Very long speaker name: keep one label and no separate dash trigger.
                var prefix = AcquireEntryText("Speaker", size, color, prefixStyle);
                prefix.horizontalOverflow = HorizontalWrapMode.Overflow;
                prefix.text = nameText + dashText;
                var wraps = (int)(prefixWidth / (ContentWidth - ContinuationIndent));
                y += wraps * lineHeight;
                x = prefixWidth % (ContentWidth - ContinuationIndent);
                TopLeft(prefix.rectTransform, 0f, y, ContentWidth, lineHeight);
                _tObjects.Add(prefix.gameObject);
                _transcriptSentenceButtons.Add(new TranscriptSentenceButton
                {
                    Rect = prefix.rectTransform,
                    Label = prefix,
                    Line = entry.Line,
                    Seq = entry.Seq,
                    Normal = color,
                });
            }
            else
            {
                var name = AcquireEntryText("Speaker", size, color, prefixStyle);
                name.horizontalOverflow = HorizontalWrapMode.Overflow;
                name.text = nameText;
                TopLeft(name.rectTransform, 0f, y, nameWidth + 2f, lineHeight);
                _tObjects.Add(name.gameObject);
                _transcriptSentenceButtons.Add(new TranscriptSentenceButton
                {
                    Rect = name.rectTransform,
                    Label = name,
                    Line = entry.Line,
                    Seq = entry.Seq,
                    Normal = color,
                });

                var dash = AcquireEntryText("SpeakerDash", size, color, prefixStyle);
                dash.horizontalOverflow = HorizontalWrapMode.Overflow;
                dash.text = dashText;
                TopLeft(dash.rectTransform, nameWidth, y, dashWidth + 4f, lineHeight);
                _tObjects.Add(dash.gameObject);
                _transcriptParagraphButtons.Add(new TranscriptParagraphButton
                {
                    Rect = dash.rectTransform,
                    Label = dash,
                    Seq = entry.Seq,
                    Normal = color,
                });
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
                    x = ContinuationIndent;
                    y += lineHeight;
                }

                var label = AcquireEntryText("Tok", size, color, FontStyle.Normal);
                label.horizontalOverflow = HorizontalWrapMode.Overflow;
                label.text = token.Text;
                if (token.Kind == TokenKind.Word)
                {
                    var bg = AcquireEntryImage("TokBg", HoverFillColor, rounded: true);
                    TopLeft(bg.rectTransform, x - 2f, y + 2f, width + 6f, lineHeight - 4f);
                    bg.rectTransform.SetAsFirstSibling();
                    bg.enabled = false;
                    _tObjects.Add(bg.gameObject);

                    TopLeft(label.rectTransform, x, y, width + 8f, lineHeight);
                    var underline = AcquireEntryImage("TokUnderline", GoldColor, rounded: false);
                    TopLeft(underline.rectTransform, x, y + lineHeight - 2f, width + 2f, 2f);
                    underline.enabled = false;
                    _tObjects.Add(underline.gameObject);
                    _tChips.Add(new Chip
                    {
                        Rect = label.rectTransform,
                        Label = label,
                        Word = token.Text,
                        Line = entry.Line,
                        Seq = entry.Seq,
                        Start = token.Start,
                        End = token.Start + token.Length,
                        Bg = bg,
                        Underline = underline,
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

            // Ctrl/Cmd+S is the Save shortcut for any open card (S alone opens the sentence
            // card). Any Ctrl/Cmd+S is consumed here, even with no card open, so a modified S can
            // never fall through to the plain-S sentence card branch below.
            if (Input.GetKeyDown(KeyCode.S) &&
                (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) ||
                 Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand)))
            {
                if (state.Card != null)
                {
                    _store!.Dispatch(StudyIntent.SaveCard.Instance);
                }

                return;
            }

            // Word chips and card buttons are live only inside the visible transcript viewport
            // (RectMask2D clips rendering, not hit-testing).
            var overViewport = _viewportRect != null && RectTransformUtility.RectangleContainsScreenPoint(_viewportRect, mouse, null);
            if (UpdateCardButtons(mouse, overViewport))
            {
                return;
            }

            // Speaker names open sentence cards; the em dash after the speaker opens the paragraph
            // card for that entry's beat (no extra chrome).
            if (UpdateTranscriptSentenceButtons(mouse, overViewport))
            {
                return;
            }

            if (UpdateTranscriptParagraphButtons(mouse, overViewport))
            {
                return;
            }

            // Reply-number buttons (each reply's sentence card) and the reply dash (replies group).
            if (UpdateReplyButtons(mouse))
            {
                return;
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

            // Word chips: transcript first (only inside the visible viewport), then the reply options.
            var overCard = _cardVisible && _cardRoot != null && RectTransformUtility.RectangleContainsScreenPoint(_cardRoot, mouse, null);
            var tHover = -1;
            if (overViewport && !overCard && _dragList != 1)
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
            if (tHover < 0 && _dragList != 0)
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
                _dragStartMouse = mouse;
                _dragMoved = false;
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
                // A press only becomes a phrase drag after the pointer travels 4 units, so a
                // twitchy click stays a word click.
                var dragThresholdPx = DragThreshold * (_vpScale > 0.01f ? _vpScale : 1f);
                if (!_dragMoved)
                {
                    _dragMoved = (mouse - _dragStartMouse).magnitude >= dragThresholdPx;
                }

                if (_dragMoved)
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
            }

            if (_dragList >= 0 && Input.GetMouseButtonUp(0))
            {
                var list = _dragList;
                var anchor = _dragAnchor;
                var current = _dragCurrent;
                var dragReleaseThresholdPx = DragThreshold * (_vpScale > 0.01f ? _vpScale : 1f);
                var moved = _dragMoved || (mouse - _dragStartMouse).magnitude >= dragReleaseThresholdPx;
                _dragList = -1;
                _dragAnchor = -1;
                _dragCurrent = -1;
                _dragMoved = false;
                RefreshChipColors(state);

                if (anchor >= 0)
                {
                    var chips = list == 0 ? _tChips : _chips;
                    if (!moved || current == anchor)
                    {
                        ClickChip(chips[anchor], list == 1);
                    }
                    else if (current >= 0)
                    {
                        SelectRange(chips[anchor], chips[current], list == 1);
                    }
                }
            }

            // The card is part of the transcript content now: one scroll (wheel anywhere over the
            // panel, or the keys) reaches both the log and the open card block.
            var overPanel = _panelRect != null && RectTransformUtility.RectangleContainsScreenPoint(_panelRect, mouse, null);
            var wheel = Input.mouseScrollDelta.y;
            if (Mathf.Abs(wheel) > 0.01f && (overViewport || overPanel))
            {
                ScrollBy(-wheel * WheelScrollPerNotch);
            }

            // Scroll keys only while the pointer is over the panel or a card is open.
            if (overPanel || state.Card != null)
            {
                var page = Mathf.Max(60f, (_viewportRect != null ? _viewportRect.rect.height : 300f) - 70f);
                if (Input.GetKeyDown(KeyCode.UpArrow))
                {
                    ScrollBy(-HistoryLineHeight);
                }
                else if (Input.GetKeyDown(KeyCode.DownArrow))
                {
                    ScrollBy(HistoryLineHeight);
                }
                else if (Input.GetKeyDown(KeyCode.PageUp))
                {
                    ScrollBy(-page);
                }
                else if (Input.GetKeyDown(KeyCode.PageDown))
                {
                    ScrollBy(page);
                }
                else if (Input.GetKeyDown(KeyCode.Home))
                {
                    ScrollTo(0f);
                }
                else if (Input.GetKeyDown(KeyCode.End))
                {
                    JumpToLatest();
                }
                else if (Input.GetKeyDown(KeyCode.S))
                {
                    RequestSentence(state);
                }
                else if (Input.GetKeyDown(KeyCode.E))
                {
                    // E = reveal the next step (same as the card's primary chip).
                    if (state.Card != null)
                    {
                        _store!.Dispatch(StudyIntent.RevealNext.Instance);
                    }
                }
                else if (Input.GetKeyDown(KeyCode.T))
                {
                    TryTranslationKey(state);
                }
            }
        }

        /// <summary>
        /// T = the translation step: reveals the AI translation when it is the next step on the
        /// ladder, or the keyless Translate chip when AI is unavailable and no translation is shown yet.
        /// </summary>
        private void TryTranslationKey(StudyState state)
        {
            var card = state.Card;
            if (card == null || card.TranslationRevealed)
            {
                return;
            }

            if (card.Scope == StudyCardScope.RepliesGroup)
            {
                return; // replies-group cards have no translation
            }

            if ((card.Scope == StudyCardScope.Sentence || card.Scope == StudyCardScope.Paragraph) &&
                !card.IsReplyOption &&
                Dependencies != null &&
                Dependencies.TranslateOnlyReplies)
            {
                return; // NPC sentence/paragraph cards are not translatable with TranslateOnlyReplies on
            }

            bool hasAiTranslation;
            bool aiUnavailable;
            if (card.Scope == StudyCardScope.Word)
            {
                hasAiTranslation = card.Llm.HasAnswer && card.Llm.Explanation != null && card.Llm.Explanation.Translation.Length > 0;
                aiUnavailable = card.Llm.Status == LlmStatus.NotConfigured || card.Llm.Status == LlmStatus.NotInitialised || card.Llm.Status == LlmStatus.Error;
            }
            else if (card.Scope == StudyCardScope.Paragraph)
            {
                hasAiTranslation = (card.ParagraphStatus == LlmStatus.Success || card.ParagraphStatus == LlmStatus.Cached) &&
                                   card.ParagraphInfo != null &&
                                   card.ParagraphInfo.HasTranslation;
                aiUnavailable = card.ParagraphStatus == LlmStatus.NotConfigured || card.ParagraphStatus == LlmStatus.NotInitialised || card.ParagraphStatus == LlmStatus.Error;
            }
            else
            {
                hasAiTranslation = (card.SentenceStatus == LlmStatus.Success || card.SentenceStatus == LlmStatus.Cached) &&
                                   card.SentenceInfo != null &&
                                   card.SentenceInfo.Translation.Length > 0;
                aiUnavailable = card.SentenceStatus == LlmStatus.NotConfigured || card.SentenceStatus == LlmStatus.NotInitialised || card.SentenceStatus == LlmStatus.Error;
            }

            var atTranslationStep = card.RevealDepth == card.FinalDepth - 1;
            if (hasAiTranslation)
            {
                if (atTranslationStep)
                {
                    _store!.Dispatch(StudyIntent.RevealNext.Instance);
                }

                return;
            }
            if ((aiUnavailable || atTranslationStep) &&
                (card.TranslationStatus == null || card.TranslationStatus == LlmStatus.Error))
            {
                _store!.Dispatch(StudyIntent.TranslateTapped.Instance);
            }
        }

        /// <summary>Hover + click for the card's buttons (close ×, action chips, next sentence).</summary>
        private bool UpdateCardButtons(Vector2 mouse, bool overViewport)
        {
            if (!_cardVisible || _cardButtons.Count == 0 || _dragList >= 0)
            {
                SetCardButtonHover(-1);
                return false;
            }

            // Buttons live inside the transcript viewport mask: a button scrolled out of view must
            // neither highlight nor swallow clicks meant for the panel below.
            if (!overViewport)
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

        /// <summary>S key / footer button: sentence card for the focused card's line, else the newest line (cycles eligible sentences).</summary>
        private void RequestSentence(StudyState state)
        {
            if (state.Card != null)
            {
                _store!.Dispatch(new StudyIntent.SentenceRequested(state.Card.Line, state.CardAnchorSeq, state.Card.IsReplyOption));
                return;
            }

            var line = state.Line;
            if (line == null)
            {
                return;
            }

            _store!.Dispatch(new StudyIntent.SentenceRequested(line, null));
        }

        private void SelectRange(Chip a, Chip b, bool replyOption)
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
                ClickChip(a, replyOption);
                return;
            }

            Plugin.Logger.LogInfo($"Phrase selected: \"{phrase}\" in {a.Line.Key}");
            _store!.Dispatch(new StudyIntent.WordTapped(a.Line, phrase, a.Seq > 0 ? a.Seq : (int?)null, replyOption));
        }

        private void ClickChip(Chip chip, bool replyOption = false)
        {
            var state = _store!.State;
            if (state.Card != null && state.Card.Scope == StudyCardScope.Word && state.Card.Word == chip.Word && StudyReducer.SameLine(state.Card.Line, chip.Line))
            {
                Plugin.Logger.LogInfo("Same word clicked again: dismissing card");
                _store.Dispatch(StudyIntent.DismissCard.Instance);
                return;
            }

            _store.Dispatch(new StudyIntent.WordTapped(chip.Line, chip.Word, chip.Seq > 0 ? chip.Seq : (int?)null, replyOption));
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

        // ------------------------------------------------------------------ HUD entry point

        /// <summary>
        /// Strip piece that extends the game's dark HUD strip to the left so the study button sits
        /// in the same strip as the game's own icons: near-black translucent fill, a slightly
        /// rising ragged top edge, lighter top/bottom rims, faint noise and scratches.
        /// 100 units wide x 82 units tall at 1.65 px per unit.
        /// </summary>
        private static Sprite? _hudStripSprite;

        private static Sprite BuildHudStripSprite()
        {
            // Kept across UI rebuilds like the panel sprite; Unity's null check rebuilds it if it
            // was destroyed with a scene.
            if (_hudStripSprite != null)
            {
                return _hudStripSprite;
            }

            _hudStripSprite = BuildHudStripSpriteCore();
            return _hudStripSprite;
        }

        private static Sprite BuildHudStripSpriteCore()
        {
            const int w = 348; // 211 units * 1.6465 px/unit: book + settings slots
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

            // A few faint scratches spread along the piece, like the game's strip.
            var scratches = new (float X0, float Y0, float X1, float Y1, float Strength)[]
            {
                (14f, 92f, 58f, 74f, 0.50f),
                (22f, 70f, 62f, 96f, 0.42f),
                (48f, 40f, 96f, 22f, 0.34f),
                (8f, 52f, 34f, 44f, 0.30f),
                (170f, 104f, 236f, 78f, 0.42f),
                (182f, 52f, 238f, 88f, 0.34f),
                (262f, 36f, 322f, 58f, 0.32f),
                (280f, 98f, 334f, 74f, 0.28f),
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
        private static Sprite? _hudIconSprite;

        private static Sprite BuildBookIconSprite()
        {
            if (_hudIconSprite != null)
            {
                return _hudIconSprite;
            }

            _hudIconSprite = BuildBookIconSpriteCore();
            return _hudIconSprite;
        }

        private static Sprite BuildBookIconSpriteCore()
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
            // One container for the whole strip extension: the shared painted piece plus the two
            // icon slots (study book, settings sliders), so hiding/showing the HUD strip hides both.
            var rootGo = new GameObject("StudyHudButtons");
            var rootRect = rootGo.AddComponent<RectTransform>();
            rootRect.SetParent(canvas, false);
            rootRect.anchorMin = new Vector2(1f, 0f);
            rootRect.anchorMax = new Vector2(1f, 0f);
            rootRect.pivot = new Vector2(1f, 0f);
            rootRect.anchoredPosition = new Vector2(-HudStripRight, HudStripBottom);
            rootRect.sizeDelta = new Vector2(HudStripLeft - HudStripRight, HudStripTop - HudStripBottom);
            _hudRootGo = rootGo;

            // Strip piece that extends the game's HUD strip to the left (spans both icons).
            var stripGo = new GameObject("Strip");
            var strip = stripGo.AddComponent<Image>();
            strip.sprite = BuildHudStripSprite();
            strip.color = Color.white;
            strip.raycastTarget = false;
            var stripRect = strip.rectTransform;
            stripRect.SetParent(rootRect, false);
            stripRect.anchorMin = new Vector2(0f, 0f);
            stripRect.anchorMax = new Vector2(1f, 1f);
            stripRect.offsetMin = new Vector2(0f, 0f);
            stripRect.offsetMax = new Vector2(0f, 0f);

            // Book slot: hit rect spanning right offsets 700..800 from the view's right edge.
            var go = new GameObject("StudyHudButton");
            var hit = go.AddComponent<Image>();
            hit.color = new Color(0f, 0f, 0f, 0f);
            hit.raycastTarget = true;
            var rect = hit.rectTransform;
            rect.SetParent(rootRect, false);
            rect.anchorMin = new Vector2(1f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(1f, 0f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(HudBookSlotWidth, HudStripTop - HudStripBottom);
            _hudButtonRect = rect;
            _hudButtonGo = go;

            // Line-art book icon, same size and weight as the game's HUD icons.
            _hudIcon = CreateHudIcon(rect, "Icon", BuildBookIconSprite(), -(HudIconCenterRight - HudStripRight));
            _hudUnderline = CreateHudUnderline(rect, "Underline", -(HudIconCenterRight - HudStripRight));

            // Settings slot: hit rect spanning right offsets 800..911 from the view's right edge.
            var settingsGo = new GameObject("StudySettingsHudButton");
            var settingsHit = settingsGo.AddComponent<Image>();
            settingsHit.color = new Color(0f, 0f, 0f, 0f);
            settingsHit.raycastTarget = true;
            _settingsHudRect = settingsHit.rectTransform;
            _settingsHudRect.SetParent(rootRect, false);
            _settingsHudRect.anchorMin = new Vector2(1f, 0f);
            _settingsHudRect.anchorMax = new Vector2(1f, 0f);
            _settingsHudRect.pivot = new Vector2(1f, 0f);
            _settingsHudRect.anchoredPosition = new Vector2(-HudBookSlotWidth, 0f);
            _settingsHudRect.sizeDelta = new Vector2(HudStripLeft - HudStripRight - HudBookSlotWidth, HudStripTop - HudStripBottom);
            _settingsHudGo = settingsGo;
            var settingsIconX = -(HudSettingsCenterRight - (HudStripRight + HudBookSlotWidth));
            _settingsHudIcon = CreateHudIcon(_settingsHudRect, "SettingsIcon", BuildSettingsIconSprite(), settingsIconX);
            _settingsHudUnderline = CreateHudUnderline(_settingsHudRect, "SettingsUnderline", settingsIconX);

            // Thin slot frame around each of our two buttons, matching the outlined look of the
            // game's own dockbar items (instead of two bare icons on a plain strip).
            _hudSlotBorders = CreateHudSlotBorder(rect, "StudyHudBorder");
            _settingsSlotBorders = CreateHudSlotBorder(_settingsHudRect, "SettingsHudBorder");

            // Hover tooltips above the HUD piece: what each icon is and how to start.
            _hudTooltipGo = CreateHudTooltip(canvas, "HudTooltip", "Study words · H — click a word, drag for a phrase", -(HudStripRight + 50f));
            _settingsHudTooltipGo = CreateHudTooltip(canvas, "SettingsHudTooltip", "Settings · language, AI model, Anki", -HudSettingsCenterRight);

            _hudButtonVisible = true;
            RefreshHudVisuals(false);
            UpdateHudVisibility();
        }

        /// <summary>Four thin strips forming a subtle rectangular frame around a HUD dockbar slot.</summary>
        private static Image[] CreateHudSlotBorder(RectTransform slot, string name)
        {
            const float insetX = 10f;
            const float insetY = 8f;
            const float thickness = 1.5f;
            var images = new Image[4];
            images[0] = Make("Top", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -insetY), new Vector2(-(insetX * 2f), thickness));
            images[1] = Make("Bottom", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, insetY), new Vector2(-(insetX * 2f), thickness));
            images[2] = Make("Left", new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(insetX, 0f), new Vector2(thickness, -(insetY * 2f)));
            images[3] = Make("Right", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f), new Vector2(-insetX, 0f), new Vector2(thickness, -(insetY * 2f)));
            return images;

            Image Make(string part, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 position, Vector2 size)
            {
                var go = new GameObject(name + part);
                var image = go.AddComponent<Image>();
                image.color = HudSlotBorderColor;
                image.raycastTarget = false;
                var rect = image.rectTransform;
                rect.SetParent(slot, false);
                rect.anchorMin = anchorMin;
                rect.anchorMax = anchorMax;
                rect.pivot = pivot;
                rect.anchoredPosition = position;
                rect.sizeDelta = size;
                return image;
            }
        }

        private Image CreateHudIcon(RectTransform slot, string name, Sprite sprite, float anchoredX)
        {
            var iconGo = new GameObject(name);
            var icon = iconGo.AddComponent<Image>();
            icon.sprite = sprite;
            icon.color = HudIconColor;
            icon.raycastTarget = false;
            var iconRect = icon.rectTransform;
            iconRect.SetParent(slot, false);
            iconRect.anchorMin = new Vector2(1f, 0f);
            iconRect.anchorMax = new Vector2(1f, 0f);
            iconRect.pivot = new Vector2(0.5f, 0.5f);
            iconRect.anchoredPosition = new Vector2(anchoredX, HudIconCenterBottom - HudStripBottom);
            iconRect.sizeDelta = new Vector2(HudIconSize, HudIconSize);
            return icon;
        }

        private Image CreateHudUnderline(RectTransform slot, string name, float anchoredX)
        {
            var lineGo = new GameObject(name);
            var line = lineGo.AddComponent<Image>();
            line.sprite = RoundedSprite();
            line.type = Image.Type.Sliced;
            line.color = GoldColor;
            line.raycastTarget = false;
            var lineRect = line.rectTransform;
            lineRect.SetParent(slot, false);
            lineRect.anchorMin = new Vector2(1f, 0f);
            lineRect.anchorMax = new Vector2(1f, 0f);
            lineRect.pivot = new Vector2(0.5f, 0.5f);
            lineRect.anchoredPosition = new Vector2(anchoredX, 16f - HudStripBottom);
            lineRect.sizeDelta = new Vector2(24f, 2.5f);
            return line;
        }

        private GameObject CreateHudTooltip(Transform canvas, string name, string text, float anchoredX)
        {
            var tipGo = new GameObject(name);
            var tipBg = tipGo.AddComponent<Image>();
            tipBg.sprite = RoundedSprite();
            tipBg.type = Image.Type.Sliced;
            tipBg.color = new Color(0.075f, 0.085f, 0.105f, 0.94f);
            tipBg.raycastTarget = false;
            var tipText = CreateText(tipGo.transform, name + "Text", 15, new Color(0.94f, 0.92f, 0.88f, 1f), FontStyle.Normal, TextAnchor.MiddleCenter);
            tipText.horizontalOverflow = HorizontalWrapMode.Overflow;
            tipText.text = text;
            var tipWidth = tipText.preferredWidth + 26f;
            var tipRect = tipBg.rectTransform;
            tipRect.SetParent(canvas, false);
            tipRect.anchorMin = new Vector2(1f, 0f);
            tipRect.anchorMax = new Vector2(1f, 0f);
            tipRect.pivot = new Vector2(0.5f, 0f);
            tipRect.anchoredPosition = new Vector2(anchoredX, HudStripTop + 14f);
            tipRect.sizeDelta = new Vector2(tipWidth, 30f);
            var tipTextRect = tipText.rectTransform;
            tipTextRect.anchorMin = new Vector2(0f, 0f);
            tipTextRect.anchorMax = new Vector2(1f, 1f);
            tipTextRect.offsetMin = new Vector2(0f, 0f);
            tipTextRect.offsetMax = new Vector2(0f, 0f);
            tipGo.SetActive(false);
            return tipGo;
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
            SetHudBorderColor(_hudSlotBorders, panelOpen, _hudHovered);
            if (_hudTooltipGo != null)
            {
                var showTip = _hudHovered && _hudButtonVisible && !_settingsVisible;
                if (_hudTooltipGo.activeSelf != showTip)
                {
                    _hudTooltipGo.SetActive(showTip);
                }
            }

            if (_settingsHudIcon != null && _settingsHudUnderline != null)
            {
                _settingsHudIcon.color = _settingsVisible
                    ? (_settingsHudHovered ? HighlightColor : GoldColor)
                    : (_settingsHudHovered ? HudIconHoverColor : HudIconColor);
                _settingsHudUnderline.enabled = _settingsVisible;
                _settingsHudUnderline.color = _settingsHudHovered ? HighlightColor : GoldColor;
                SetHudBorderColor(_settingsSlotBorders, _settingsVisible, _settingsHudHovered);
            }

            if (_settingsHudTooltipGo != null)
            {
                var showSettingsTip = _settingsHudHovered && _hudButtonVisible && !_settingsVisible;
                if (_settingsHudTooltipGo.activeSelf != showSettingsTip)
                {
                    _settingsHudTooltipGo.SetActive(showSettingsTip);
                }
            }
        }

        private static void SetHudBorderColor(Image[]? borders, bool active, bool hovered)
        {
            if (borders == null)
            {
                return;
            }

            Color color;
            if (active)
            {
                color = hovered ? HighlightColor : new Color(GoldColor.r, GoldColor.g, GoldColor.b, 0.58f);
            }
            else
            {
                color = hovered ? new Color(HudIconHoverColor.r, HudIconHoverColor.g, HudIconHoverColor.b, 0.82f) : HudSlotBorderColor;
            }

            for (var i = 0; i < borders.Length; i++)
            {
                if (borders[i] != null)
                {
                    borders[i].color = color;
                }
            }
        }

        /// <summary>Hover highlight and click-to-toggle for the two HUD buttons (study book, settings) while the HUD is on screen.</summary>
        private void UpdateHudButtons()
        {
            if (_hudButtonRect == null || _store == null || !_hudButtonVisible)
            {
                return;
            }

            // The settings dialog sits above the dockbar, so the HUD buttons stay live while it
            // is open: sliders closes the dialog, the book closes it and toggles the study panel.
            var mouse = new Vector2(Input.mousePosition.x, Input.mousePosition.y);
            var overSettings = _settingsHudRect != null &&
                               RectTransformUtility.RectangleContainsScreenPoint(_settingsHudRect, mouse, null);
            var overBook = !overSettings &&
                           RectTransformUtility.RectangleContainsScreenPoint(_hudButtonRect, mouse, null);
            if (overBook != _hudHovered || overSettings != _settingsHudHovered)
            {
                _hudHovered = overBook;
                _settingsHudHovered = overSettings;
                RefreshHudVisuals(_store.State.IsOpen);
            }

            if (!Input.GetMouseButtonDown(0))
            {
                return;
            }

            if (overSettings)
            {
                Plugin.Logger.LogInfo(_settingsVisible ? "HUD settings button clicked (closing)" : "HUD settings button clicked");
                if (_settingsVisible)
                {
                    CloseSettings("HUD button");
                }
                else
                {
                    OpenSettings();
                }
            }
            else if (overBook)
            {
                Plugin.Logger.LogInfo("HUD button clicked");
                if (_settingsVisible)
                {
                    CloseSettings("HUD button");
                }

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
