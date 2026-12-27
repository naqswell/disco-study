using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using DiscoStudy.Core;
using UnityEngine;
using UnityEngine.UI;

namespace DiscoStudy.Plugin
{
    /// <summary>
    /// The in-game study panel, docked on the left. A hotkey (default H) or the HUD book button
    /// shows/hides it. The panel is a chat-style transcript of the ongoing dialogue: every
    /// spoken line (NPC, skill voices, your own "You" replies) is tappable; the newest line and
    /// the player's current reply options follow the game live. Clicking a word opens a card
    /// (WordNet senses now; LLM meaning / rephrase / translation once a key is configured) that
    /// belongs to its entry and survives new lines ("from an earlier line"). Scrolling up pauses
    /// following; the jump pill, End or reaching the bottom resumes it. All UI is built at
    /// runtime with legacy Unity UI.
    /// </summary>
    public sealed class StudyPanelBehaviour : MonoBehaviour
    {
        // Injected MonoBehaviours need this constructor (IL2CPP).
        public StudyPanelBehaviour(IntPtr ptr)
            : base(ptr)
        {
        }

        private const float PanelWidth = 880f;
        private const float PanelHeight = 1010f;
        private const float Pad = 36f;
        private const float ContentWidth = PanelWidth - (Pad * 2f);

        // Transcript viewport
        private const float ViewportY = 82f;
        private const float ViewportHeight = 308f;
        private const int HistoryFontSize = 26;
        private const float HistoryLineHeight = 38f;
        private const int CurrentFontSize = 30;
        private const float CurrentLineHeight = 42f;
        private const float EntryBuffer = 40f;

        // Replies block (pinned under the transcript)
        private const float ReplyLabelY = 396f;
        private const float RepliesY = 420f;
        private const float RepliesHeight = 182f;
        private const int ReplyFontSize = 24;
        private const float ReplyLineHeight = 30f;

        // Card block
        private const float DividerY = 606f;
        private const float CardWordY = 616f;
        private const float CardTagY = 620f;
        private const float WordNetY = 662f;
        private const float WordNetHeight = 124f;
        private const float LlmY = 792f;
        private const float LlmHeight = 166f;

        private const int MaxSensesShown = 2;
        private const int PollIntervalFrames = 10;
        private const float FollowBottomThreshold = 24f;
        private const float HudButtonRight = 731f;
        private const float HudButtonBottom = 40f;

        private static readonly Color PanelColor = new Color(0.055f, 0.065f, 0.085f, 0.97f);
        private static readonly Color TextColor = new Color(0.93f, 0.90f, 0.84f, 1f);
        private static readonly Color CurrentTextColor = new Color(0.95f, 0.92f, 0.87f, 1f);
        private static readonly Color DimColor = new Color(0.60f, 0.63f, 0.68f, 1f);
        private static readonly Color GoldColor = new Color(0.91f, 0.77f, 0.42f, 1f);
        private static readonly Color HighlightColor = new Color(1f, 0.85f, 0.47f, 1f);
        private static readonly Color OrangeColor = new Color(0.95f, 0.44f, 0.27f, 1f);
        private static readonly Color RuleColor = new Color(0.165f, 0.20f, 0.24f, 1f);
        private static readonly Color PillColor = new Color(0.082f, 0.106f, 0.133f, 0.98f);
        private static readonly Color DividerColor = new Color(0.16f, 0.19f, 0.23f, 1f);

        private struct Chip
        {
            public RectTransform Rect;
            public Text Label;
            public string Word;
            public DialogueLine Line;

            /// <summary>Transcript entry Seq for history chips; 0 for reply-option chips.</summary>
            public int Seq;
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
        private Text? _titleText;
        private Text? _hintText;
        private RectTransform? _viewportRect;
        private RectTransform? _contentRect;
        private Text? _measureText;
        private Text? _placeholderText;
        private Text? _repliesLabelText;
        private RectTransform? _repliesArea;
        private Text? _repliesPlaceholderText;
        private Text? _cardWordText;
        private Text? _cardTagText;
        private Text? _wordNetText;
        private Text? _llmText;
        private Text? _statusText;
        private GameObject? _pillGo;
        private RectTransform? _pillRect;
        private Image? _pillBackground;
        private Text? _pillText;

        private RectTransform? _hudButtonRect;
        private Image? _hudBackground;
        private Image? _hudUnderline;
        private bool _hudHovered;

        private bool _built;
        private int _hovered = -1;
        private int _tHovered = -1;
        private bool _hintHovered;
        private bool _pillHovered;
        private int _pollCounter;
        private IReadOnlyList<DialogueLine>? _renderedOptions;
        private IReadOnlyList<TranscriptEntry>? _renderedTranscript;
        private bool _transcriptDirty = true;
        private float _scrollPos;
        private float _maxScroll;
        private int _errorCount;
        private bool _updateLogged;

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

                if (Docked)
                {
                    // Visible from the start; Update keeps it in sync with the captured dialogue.
                    OpenPanel();
                }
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
                }

                if (!_built)
                {
                    return;
                }

                if (_root == null)
                {
                    // The scene teardown took our UI with it (Unity destroys non-persistent objects).
                    // History is per conversation, in memory: forget it and rebuild the panel fresh.
                    Plugin.Logger.LogInfo("Study panel UI was lost; rebuilding");
                    DialogueCapture.ResetTranscript();
                    _built = false;
                    _renderedOptions = null;
                    _renderedTranscript = null;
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
        /// Store callback scheduler: runs inline on the Unity main thread (so input handlers see
        /// the updated UI in the same frame) and queues everything posted from background threads.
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

            var canvasGo = new GameObject("DiscoStudyCanvas");
            UnityEngine.Object.DontDestroyOnLoad(canvasGo);
            _canvas = canvasGo;
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            // Transparent container without a full-screen blocker, so the game stays playable
            // beside the panel. The panel image itself (a raycast target) keeps clicks on the
            // panel out of the game.
            var rootGo = new GameObject("Root");
            var container = rootGo.AddComponent<Image>();
            container.color = new Color(0f, 0f, 0f, 0f);
            container.raycastTarget = false;
            var rootRect = container.rectTransform;
            rootRect.SetParent(canvasGo.transform, false);
            rootRect.anchorMin = new Vector2(0f, 0f);
            rootRect.anchorMax = new Vector2(1f, 1f);
            rootRect.offsetMin = new Vector2(0f, 0f);
            rootRect.offsetMax = new Vector2(0f, 0f);
            _root = rootGo;

            // Panel docked to the left side of the screen, vertically centred.
            var panelGo = new GameObject("Panel");
            var panelImage = panelGo.AddComponent<Image>();
            panelImage.color = PanelColor;
            panelImage.raycastTarget = true;
            var panel = panelImage.rectTransform;
            panel.SetParent(rootRect, false);
            panel.anchorMin = new Vector2(0f, 0.5f);
            panel.anchorMax = new Vector2(0f, 0.5f);
            panel.pivot = new Vector2(0f, 0.5f);
            panel.anchoredPosition = new Vector2(24f, 0f);
            panel.sizeDelta = new Vector2(PanelWidth, PanelHeight);
            _panelRect = panel;

            _titleText = CreateText(panel, "Title", 32, GoldColor, FontStyle.Bold, TextAnchor.UpperLeft);
            _titleText.horizontalOverflow = HorizontalWrapMode.Overflow;
            TopLeft(_titleText.rectTransform, Pad, 26f, ContentWidth - 220f, 44f);
            _titleText.text = "Disco Study";

            _hintText = CreateText(panel, "Hint", 18, DimColor, FontStyle.Normal, TextAnchor.UpperRight);
            _hintText.horizontalOverflow = HorizontalWrapMode.Overflow;
            var hintRect = _hintText.rectTransform;
            hintRect.anchorMin = new Vector2(1f, 1f);
            hintRect.anchorMax = new Vector2(1f, 1f);
            hintRect.pivot = new Vector2(1f, 1f);
            hintRect.anchoredPosition = new Vector2(-Pad, -34f);
            hintRect.sizeDelta = new Vector2(340f, 28f);
            _hintText.text = ToggleKey + " / Backspace — hide";

            // Transcript viewport (clips the scrolling chat) and its moving content.
            var viewportGo = new GameObject("Viewport");
            var viewportImage = viewportGo.AddComponent<Image>();
            viewportImage.color = new Color(0f, 0f, 0f, 0f);
            viewportImage.raycastTarget = false;
            viewportGo.AddComponent<RectMask2D>();
            _viewportRect = viewportImage.rectTransform;
            _viewportRect.SetParent(panel, false);
            TopLeft(_viewportRect, Pad, ViewportY, ContentWidth, ViewportHeight);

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

            _placeholderText = CreateText(_viewportRect, "Placeholder", 24, DimColor, FontStyle.Normal, TextAnchor.UpperLeft);
            TopLeft(_placeholderText.rectTransform, 0f, 4f, ContentWidth, 80f);
            _placeholderText.text = "No dialogue yet — lines appear here as they are spoken.";

            _repliesLabelText = CreateText(panel, "RepliesLabel", 16, DimColor, FontStyle.Bold, TextAnchor.UpperLeft);
            _repliesLabelText.horizontalOverflow = HorizontalWrapMode.Overflow;
            TopLeft(_repliesLabelText.rectTransform, Pad, ReplyLabelY, ContentWidth, 22f);
            _repliesLabelText.text = "YOUR REPLIES";

            _repliesArea = CreateArea(panel, "RepliesArea", Pad, RepliesY, ContentWidth, RepliesHeight);

            _repliesPlaceholderText = CreateText(_repliesArea, "RepliesPlaceholder", 22, DimColor, FontStyle.Normal, TextAnchor.UpperLeft);
            TopLeft(_repliesPlaceholderText.rectTransform, 0f, 4f, ContentWidth, 60f);
            _repliesPlaceholderText.text = "No reply choices on screen.";

            CreateDivider(panel, "Divider2", DividerY);

            _cardWordText = CreateText(panel, "CardWord", 32, HighlightColor, FontStyle.Bold, TextAnchor.UpperLeft);
            _cardWordText.horizontalOverflow = HorizontalWrapMode.Overflow;
            TopLeft(_cardWordText.rectTransform, Pad, CardWordY, ContentWidth - 260f, 42f);
            _cardWordText.text = string.Empty;

            _cardTagText = CreateText(panel, "CardTag", 16, GoldColor, FontStyle.Bold, TextAnchor.UpperRight);
            _cardTagText.horizontalOverflow = HorizontalWrapMode.Overflow;
            var tagRect = _cardTagText.rectTransform;
            tagRect.anchorMin = new Vector2(0f, 1f);
            tagRect.anchorMax = new Vector2(0f, 1f);
            tagRect.pivot = new Vector2(0f, 1f);
            tagRect.anchoredPosition = new Vector2(Pad + ContentWidth - 260f, -CardTagY);
            tagRect.sizeDelta = new Vector2(260f, 22f);
            _cardTagText.text = string.Empty;

            _wordNetText = CreateText(panel, "WordNet", 20, TextColor, FontStyle.Normal, TextAnchor.UpperLeft);
            _wordNetText.lineSpacing = 1.05f;
            TopLeft(_wordNetText.rectTransform, Pad, WordNetY, ContentWidth, WordNetHeight);
            _wordNetText.text = string.Empty;

            _llmText = CreateText(panel, "Llm", 20, TextColor, FontStyle.Normal, TextAnchor.UpperLeft);
            _llmText.lineSpacing = 1.05f;
            TopLeft(_llmText.rectTransform, Pad, LlmY, ContentWidth, LlmHeight);
            _llmText.text = string.Empty;

            _statusText = CreateText(panel, "Status", 17, DimColor, FontStyle.Normal, TextAnchor.LowerLeft);
            _statusText.horizontalOverflow = HorizontalWrapMode.Overflow;
            var statusRect = _statusText.rectTransform;
            statusRect.anchorMin = new Vector2(0f, 0f);
            statusRect.anchorMax = new Vector2(0f, 0f);
            statusRect.pivot = new Vector2(0f, 0f);
            statusRect.anchoredPosition = new Vector2(Pad, 10f);
            statusRect.sizeDelta = new Vector2(ContentWidth, 24f);
            _statusText.text = string.Empty;

            BuildJumpPill(_viewportRect);

            BuildHudButton(canvasGo.transform);

            _root.SetActive(false);
            _built = true;
            Plugin.Logger.LogInfo("Study panel UI built (hotkey " + ToggleKey + ")");
        }

        private void BuildJumpPill(Transform viewport)
        {
            var go = new GameObject("JumpPill");
            var background = go.AddComponent<Image>();
            background.color = PillColor;
            background.raycastTarget = true;
            var rect = background.rectTransform;
            rect.SetParent(viewport, false);
            TopLeft(rect, ContentWidth - 250f, ViewportHeight - 56f, 240f, 44f);
            _pillGo = go;
            _pillRect = rect;
            _pillBackground = background;

            _pillText = CreateText(rect, "PillText", 18, TextColor, FontStyle.Bold, TextAnchor.MiddleCenter);
            _pillText.horizontalOverflow = HorizontalWrapMode.Overflow;
            var textRect = _pillText.rectTransform;
            textRect.anchorMin = new Vector2(0f, 0f);
            textRect.anchorMax = new Vector2(1f, 1f);
            textRect.offsetMin = new Vector2(0f, 0f);
            textRect.offsetMax = new Vector2(0f, 0f);
            _pillText.text = "↓ Jump to latest";
            go.SetActive(false);
        }

        private RectTransform CreateArea(Transform parent, string name, float x, float y, float width, float height)
        {
            var go = new GameObject(name);
            var image = go.AddComponent<Image>();
            image.color = new Color(0f, 0f, 0f, 0f);
            image.raycastTarget = false;
            var rect = image.rectTransform;
            rect.SetParent(parent, false);
            TopLeft(rect, x, y, width, height);
            return rect;
        }

        private void CreateDivider(Transform parent, string name, float y)
        {
            var go = new GameObject(name);
            var image = go.AddComponent<Image>();
            image.color = DividerColor;
            image.raycastTarget = false;
            var rect = image.rectTransform;
            rect.SetParent(parent, false);
            TopLeft(rect, Pad, y, ContentWidth, 2f);
        }

        private Font CreateFont()
        {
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

            _titleText!.text = state.Line != null && !string.IsNullOrEmpty(state.Line.Speaker)
                ? "Disco Study · " + state.Line.Speaker
                : "Disco Study";

            _repliesLabelText!.text = state.Options.Count > 0 ? "YOUR REPLIES · " + state.Options.Count : "YOUR REPLIES";

            RenderCard(state);

            var showPill = !state.Follow;
            if (_pillGo != null && _pillGo.activeSelf != showPill)
            {
                _pillGo.SetActive(showPill);
            }

            if (showPill && _pillText != null)
            {
                _pillText.text = state.Unseen > 0
                    ? (state.Unseen == 1 ? "↓ 1 new line" : "↓ " + state.Unseen + " new lines")
                    : "↓ Jump to latest";
            }

            if (state.Follow)
            {
                _scrollPos = float.MaxValue; // sentinel: RebuildTranscript clamps it to the bottom
            }

            if (_transcriptDirty || state.Follow)
            {
                RebuildTranscript(state);
            }

            RefreshChipColors(state);
            RefreshHudVisuals(state.IsOpen);
        }

        private void RenderCard(StudyState state)
        {
            if (state.Card == null)
            {
                _cardWordText!.text = string.Empty;
                _cardTagText!.text = string.Empty;
                _wordNetText!.text = string.Empty;
                _llmText!.text = string.Empty;
                _statusText!.text = string.Empty;
                return;
            }

            var card = state.Card;
            var dependencies = Dependencies!;
            _cardWordText!.text = StudyFormat.CardWord(card);
            _cardTagText!.text = IsCardFromEarlierLine(state) ? "FROM AN EARLIER LINE" : string.Empty;
            _wordNetText!.text = StudyFormat.WordNet(card);
            _llmText!.text = StudyFormat.Llm(card.Llm, dependencies.Settings.TargetLanguage, dependencies.ConfigFilePath);
            _statusText!.text = StudyFormat.Status(card.Llm);
        }

        private void RefreshChipColors(StudyState state)
        {
            for (var i = 0; i < _chips.Count; i++)
            {
                _chips[i].Label.color = i == _hovered ? HighlightColor : TextColor;
            }

            var card = state.Card;
            for (var i = 0; i < _tChips.Count; i++)
            {
                var chip = _tChips[i];
                var active = card != null && chip.Word == card.Word && StudyReducer.SameLine(chip.Line, card.Line);
                chip.Label.color = i == _tHovered ? HighlightColor : (active ? GoldColor : TextColor);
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

            if (options.Count == 0)
            {
                _repliesPlaceholderText!.gameObject.SetActive(true);
                return;
            }

            _repliesPlaceholderText!.gameObject.SetActive(false);

            const float spaceWidth = ReplyFontSize * 0.30f;
            const float maxWidth = ContentWidth;
            const float lineHeight = ReplyLineHeight;
            var y = 0f;

            for (var i = 0; i < options.Count; i++)
            {
                var line = options[i];
                var x = 0f;

                // "1." marker, not clickable.
                var marker = CreateText(_repliesArea!, "ReplyNo", ReplyFontSize, OrangeColor, FontStyle.Normal, TextAnchor.UpperLeft);
                marker.horizontalOverflow = HorizontalWrapMode.Overflow;
                marker.text = (i + 1) + ".";
                var markerWidth = marker.preferredWidth;
                TopLeft(marker.rectTransform, x, y, markerWidth + 2f, lineHeight);
                _chipObjects.Add(marker.gameObject);
                x += markerWidth + 10f;

                foreach (var token in DialogueTokenizer.Tokenize(line.Text))
                {
                    if (token.Kind == TokenKind.Whitespace)
                    {
                        x += spaceWidth;
                        continue;
                    }

                    var label = CreateText(_repliesArea!, "ReplyTok", ReplyFontSize, TextColor, FontStyle.Normal, TextAnchor.UpperLeft);
                    label.horizontalOverflow = HorizontalWrapMode.Overflow;
                    label.text = token.Text;
                    var width = label.preferredWidth;
                    if (x > 0f && x + width > maxWidth)
                    {
                        x = 0f;
                        y += lineHeight;
                    }

                    if (token.Kind == TokenKind.Word)
                    {
                        TopLeft(label.rectTransform, x, y, width + 8f, lineHeight);
                        _chips.Add(new Chip { Rect = label.rectTransform, Label = label, Word = token.Text, Line = line, Seq = 0 });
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
        }

        // ------------------------------------------------------------------ transcript (chat)

        private float MeasureWidth(string text, int fontSize)
        {
            var key = fontSize.ToString(CultureInfo.InvariantCulture) + "|" + text;
            if (_tokenWidths.TryGetValue(key, out var width))
            {
                return width;
            }

            _measureText!.fontSize = fontSize;
            _measureText.text = text;
            width = _measureText.preferredWidth;
            _tokenWidths[key] = width;
            return width;
        }

        private static int TokenFontSize(bool newest) => newest ? CurrentFontSize : HistoryFontSize;

        private static float TokenLineHeight(bool newest) => newest ? CurrentLineHeight : HistoryLineHeight;

        private static bool IsGrouped(IReadOnlyList<TranscriptEntry> entries, int index)
        {
            if (index <= 0)
            {
                return false;
            }

            var current = entries[index];
            var previous = entries[index - 1];
            return current.Kind != TranscriptEntryKind.You &&
                   previous.Kind != TranscriptEntryKind.You &&
                   current.Line.Speaker == previous.Line.Speaker;
        }

        private float MeasureEntryHeight(TranscriptEntry entry, bool newest, bool grouped)
        {
            var size = TokenFontSize(newest);
            var lineHeight = TokenLineHeight(newest);
            var header = grouped ? 0f : 22f;
            var lines = 1;
            var x = 0f;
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
                    x = 0f;
                }

                x += width;
            }

            return header + (lines * lineHeight);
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

            var entries = state.Transcript;
            var count = entries.Count;
            if (count == 0)
            {
                _placeholderText!.gameObject.SetActive(true);
                _contentRect!.sizeDelta = new Vector2(ContentWidth, 1f);
                _contentRect.anchoredPosition = Vector2.zero;
                _maxScroll = 0f;
                _scrollPos = 0f;
                return;
            }

            _placeholderText!.gameObject.SetActive(false);

            var tops = new float[count];
            var heights = new float[count];
            var y = 0f;
            for (var i = 0; i < count; i++)
            {
                var grouped = IsGrouped(entries, i);
                if (i > 0)
                {
                    y += grouped ? 10f : 20f;
                }

                var newest = i == count - 1;
                var height = MeasureEntryHeight(entries[i], newest, grouped);
                tops[i] = y;
                heights[i] = height;
                y += height;
            }

            var total = y;
            _maxScroll = Math.Max(0f, total - ViewportHeight);
            if (float.IsNaN(_scrollPos) || _scrollPos > _maxScroll)
            {
                _scrollPos = _maxScroll; // includes the float.MaxValue "follow" sentinel
            }

            _contentRect!.sizeDelta = new Vector2(ContentWidth, Math.Max(total, 1f));
            _contentRect.anchoredPosition = new Vector2(0f, _scrollPos);

            var viewTop = _scrollPos;
            var viewBottom = _scrollPos + ViewportHeight;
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
        }

        private void BuildEntryView(IReadOnlyList<TranscriptEntry> entries, int index, float top)
        {
            var entry = entries[index];
            var newest = index == entries.Count - 1;
            var grouped = IsGrouped(entries, index);
            var isYou = entry.Kind == TranscriptEntryKind.You;
            var size = TokenFontSize(newest);
            var lineHeight = TokenLineHeight(newest);
            var color = newest ? CurrentTextColor : TextColor;
            var y = top;

            if (isYou && index > 0)
            {
                AddRule(top - 11f);
            }

            if (!grouped)
            {
                var eyebrow = CreateText(_contentRect!, "Speaker", 16, isYou ? OrangeColor : TextColor, FontStyle.Bold, TextAnchor.UpperLeft);
                eyebrow.horizontalOverflow = HorizontalWrapMode.Overflow;
                eyebrow.text = entry.Line.Speaker.Length > 0 ? entry.Line.Speaker.ToUpperInvariant() : "???";
                TopLeft(eyebrow.rectTransform, 0f, y, ContentWidth - 90f, 22f);
                _tObjects.Add(eyebrow.gameObject);

                var time = CreateText(_contentRect!, "Time", 14, DimColor, FontStyle.Normal, TextAnchor.UpperRight);
                time.horizontalOverflow = HorizontalWrapMode.Overflow;
                time.text = entry.CapturedAtLocal.ToString("HH:mm", CultureInfo.InvariantCulture);
                TopLeft(time.rectTransform, ContentWidth - 80f, y + 3f, 80f, 20f);
                _tObjects.Add(time.gameObject);
                y += 22f;
            }

            var x = 0f;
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
                    x = 0f;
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

        private void AddRule(float y)
        {
            var go = new GameObject("Rule");
            var image = go.AddComponent<Image>();
            image.color = RuleColor;
            image.raycastTarget = false;
            var rect = image.rectTransform;
            rect.SetParent(_contentRect!, false);
            TopLeft(rect, 0f, y, ContentWidth, 1f);
            _tObjects.Add(go);
        }

        // ------------------------------------------------------------------ pointer and keys

        private void UpdatePointerAndKeys()
        {
            var state = _store!.State;
            var mouse = new Vector2(Input.mousePosition.x, Input.mousePosition.y);

            // Header hint ("H / Backspace — hide") is clickable.
            if (_hintText != null)
            {
                var hintOver = RectTransformUtility.RectangleContainsScreenPoint(_hintText.rectTransform, mouse, null);
                if (hintOver != _hintHovered)
                {
                    _hintHovered = hintOver;
                    _hintText.color = hintOver ? HighlightColor : DimColor;
                }

                if (hintOver && Input.GetMouseButtonDown(0))
                {
                    _store.Dispatch(StudyIntent.Close.Instance);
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
                    _pillText!.color = pillOver ? HighlightColor : TextColor;
                }

                if (pillOver && Input.GetMouseButtonDown(0))
                {
                    JumpToLatest();
                    return;
                }
            }

            // Word chips: transcript first, then the reply options.
            var tHover = -1;
            for (var i = 0; i < _tChips.Count; i++)
            {
                if (RectTransformUtility.RectangleContainsScreenPoint(_tChips[i].Rect, mouse, null))
                {
                    tHover = i;
                    break;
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

            if (Input.GetMouseButtonDown(0))
            {
                if (tHover >= 0)
                {
                    ClickChip(_tChips[tHover]);
                    return;
                }

                if (rHover >= 0)
                {
                    ClickChip(_chips[rHover]);
                    return;
                }
            }

            // Wheel over the transcript viewport scrolls three lines per notch.
            var overViewport = _viewportRect != null && RectTransformUtility.RectangleContainsScreenPoint(_viewportRect, mouse, null);
            var wheel = Input.mouseScrollDelta.y;
            if (overViewport && Mathf.Abs(wheel) > 0.01f)
            {
                ScrollBy(-wheel * 3f * HistoryLineHeight);
            }

            // Scroll keys only while the pointer is over the panel or a card is open.
            var overPanel = _panelRect != null && RectTransformUtility.RectangleContainsScreenPoint(_panelRect, mouse, null);
            if (overPanel || state.Card != null)
            {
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
                    ScrollBy(-(ViewportHeight - 80f));
                }
                else if (Input.GetKeyDown(KeyCode.PageDown))
                {
                    ScrollBy(ViewportHeight - 80f);
                }
                else if (Input.GetKeyDown(KeyCode.Home))
                {
                    ScrollTo(0f);
                }
                else if (Input.GetKeyDown(KeyCode.End))
                {
                    JumpToLatest();
                }
            }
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

        private static readonly string[] HudIconRows =
        {
            "................",
            "..cccccc.cccccc.",
            ".cccccccccccccc.",
            ".cddddccccddddc.",
            ".cccccccccccccc.",
            ".cdddddcccddddc.",
            ".cccccccccccccc.",
            ".cdddddcccccccc.",
            ".cccccccccccccc.",
            ".cddddccccddddc.",
            ".cccccccccccccc.",
            ".cdddddcccccccc.",
            ".cccccccccccccc.",
            ".gggggg..gggggg.",
            "..gggg....gggg..",
            "................",
        };

        /// <summary>Small pixel-art book icon for the HUD button, generated in code (no game assets).</summary>
        private static Sprite BuildIconSprite()
        {
            const int size = 16;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            var pixels = new Color32[size * size];
            var ink = new Color32(20, 22, 28, 225);
            var cream = new Color32(242, 235, 221, 255);
            var gold = new Color32(232, 194, 106, 255);
            for (var row = 0; row < size; row++)
            {
                var pattern = HudIconRows[row];
                for (var col = 0; col < size; col++)
                {
                    var color = ink;
                    switch (pattern[col])
                    {
                        case 'c':
                            color = cream;
                            break;
                        case 'd':
                            color = ink;
                            break;
                        case 'g':
                            color = gold;
                            break;
                    }

                    // Texture rows start at the bottom; pattern row 0 is the top row.
                    pixels[(size - 1 - row) * size + col] = color;
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), size, 0, SpriteMeshType.FullRect);
        }

        private void BuildHudButton(Transform canvas)
        {
            var go = new GameObject("StudyHudButton");
            var background = go.AddComponent<Image>();
            background.color = new Color(0.065f, 0.075f, 0.095f, 0.94f);
            background.raycastTarget = true;
            var rect = background.rectTransform;
            rect.SetParent(canvas, false);
            rect.anchorMin = new Vector2(1f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(1f, 0f);
            rect.anchoredPosition = new Vector2(-HudButtonRight, HudButtonBottom);
            rect.sizeDelta = new Vector2(64f, 64f);
            _hudButtonRect = rect;
            _hudBackground = background;

            var iconGo = new GameObject("Icon");
            var icon = iconGo.AddComponent<Image>();
            icon.sprite = BuildIconSprite();
            icon.color = Color.white;
            icon.raycastTarget = false;
            var iconRect = icon.rectTransform;
            iconRect.SetParent(rect, false);
            iconRect.anchorMin = new Vector2(0.5f, 0.5f);
            iconRect.anchorMax = new Vector2(0.5f, 0.5f);
            iconRect.pivot = new Vector2(0.5f, 0.5f);
            iconRect.anchoredPosition = new Vector2(0f, 2f);
            iconRect.sizeDelta = new Vector2(44f, 44f);

            var lineGo = new GameObject("Underline");
            var line = lineGo.AddComponent<Image>();
            line.color = GoldColor;
            line.raycastTarget = false;
            var lineRect = line.rectTransform;
            lineRect.SetParent(rect, false);
            lineRect.anchorMin = new Vector2(0f, 0f);
            lineRect.anchorMax = new Vector2(1f, 0f);
            lineRect.pivot = new Vector2(0.5f, 0f);
            lineRect.anchoredPosition = new Vector2(0f, 0f);
            lineRect.sizeDelta = new Vector2(0f, 4f);
            _hudUnderline = line;

            RefreshHudVisuals(false);
        }

        private void RefreshHudVisuals(bool panelOpen)
        {
            if (_hudBackground == null || _hudUnderline == null)
            {
                return;
            }

            _hudBackground.color = _hudHovered
                ? new Color(0.12f, 0.14f, 0.18f, 0.97f)
                : new Color(0.065f, 0.075f, 0.095f, 0.94f);
            _hudUnderline.color = _hudHovered
                ? HighlightColor
                : (panelOpen ? GoldColor : new Color(0.45f, 0.38f, 0.24f, 0.9f));
        }

        /// <summary>Hover highlight and click-to-toggle for the HUD book button (always active).</summary>
        private void UpdateHudButton()
        {
            if (_hudButtonRect == null || _store == null)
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
