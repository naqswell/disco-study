using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using DiscoStudy.Core;
using UnityEngine;
using UnityEngine.UI;

namespace DiscoStudy.Plugin
{
    /// <summary>
    /// The in-game study panel, as a thin view over <see cref="StudyStore"/>. A hotkey
    /// (default H) opens it over the dialogue: the current line and the player's own reply
    /// options are shown as tappable words, and clicking a word shows its WordNet senses plus
    /// an LLM card (meaning in this line, plain-English rephrase, translation into the target
    /// language). The toggle key or Backspace closes it (Esc stays the game's pause key).
    /// All UI is built at runtime with Unity UI; all logic lives in the store.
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
        private const float LineAreaHeight = 150f;
        private const int LineFontSize = 30;
        private const float LineHeight = 44f;
        private const float ReplyAreaHeight = 206f;
        private const int ReplyFontSize = 25;
        private const float ReplyLineHeight = 36f;
        private const int PollIntervalFrames = 10;

        private static readonly Color PanelColor = new Color(0.055f, 0.065f, 0.085f, 0.97f);
        private static readonly Color TextColor = new Color(0.93f, 0.90f, 0.84f, 1f);
        private static readonly Color DimColor = new Color(0.60f, 0.63f, 0.68f, 1f);
        private static readonly Color GoldColor = new Color(0.91f, 0.77f, 0.42f, 1f);
        private static readonly Color HighlightColor = new Color(1f, 0.85f, 0.47f, 1f);
        private static readonly Color DividerColor = new Color(0.16f, 0.19f, 0.23f, 1f);

        private struct Chip
        {
            public RectTransform Rect;
            public Text Label;
            public string Word;

            /// <summary>The line this word belongs to (NPC line, or a "You" reply option).</summary>
            public DialogueLine Line;
        }

        // Filled once by Plugin.Load before the first frame.
        internal static KeyCode ToggleKey = KeyCode.H;

        /// <summary>Keep the panel visible on the left from startup and follow the dialogue live.</summary>
        internal static bool Docked = true;
        internal static StudyDependencies? Dependencies;

        private readonly List<Chip> _chips = new List<Chip>();
        private readonly List<GameObject> _chipObjects = new List<GameObject>();
        private readonly ConcurrentQueue<Action> _pending = new ConcurrentQueue<Action>();

        private static GameObject? _canvas;
        private StudyStore? _store;
        private IDisposable? _stateSubscription;
        private IDisposable? _labelSubscription;
        private int _mainThreadId;
        private GameObject? _root;
        private Font? _font;
        private Text? _titleText;
        private Text? _hintText;
        private RectTransform? _lineArea;
        private Text? _placeholderText;
        private RectTransform? _repliesArea;
        private Text? _repliesPlaceholderText;
        private Text? _cardWordText;
        private Text? _wordNetText;
        private Text? _llmText;
        private Text? _statusText;
        private RectTransform? _hudButtonRect;
        private Image? _hudBackground;
        private Image? _hudUnderline;
        private bool _hudHovered;
        private bool _panelOpen;
        private bool _hintHovered;

        private bool _built;
        private int _hovered = -1;
        private int _pollCounter;
        private DialogueLine? _renderedLine;
        private IReadOnlyList<DialogueLine>? _renderedOptions;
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
                    Plugin.Logger.LogInfo("Study panel UI was lost; rebuilding");
                    _built = false;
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

                // Esc belongs to the game (it opens the pause menu), so the panel closes with
                // the toggle key again or Backspace.
                if (Input.GetKeyDown(KeyCode.Backspace))
                {
                    _store.Dispatch(StudyIntent.Close.Instance);
                    return;
                }

                UpdateHoverAndClick();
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

            _lineArea = CreateArea(panel, "LineArea", Pad, 82f, ContentWidth, LineAreaHeight);

            _placeholderText = CreateText(_lineArea, "Placeholder", 24, DimColor, FontStyle.Normal, TextAnchor.UpperLeft);
            TopLeft(_placeholderText.rectTransform, 0f, 4f, ContentWidth, 80f);
            _placeholderText.text = "No dialogue line yet — start a conversation in the game.";

            CreateDivider(panel, "Divider1", 236f);

            var repliesLabel = CreateText(panel, "RepliesLabel", 16, DimColor, FontStyle.Bold, TextAnchor.UpperLeft);
            repliesLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
            TopLeft(repliesLabel.rectTransform, Pad, 246f, ContentWidth, 22f);
            repliesLabel.text = "YOUR REPLIES";

            _repliesArea = CreateArea(panel, "RepliesArea", Pad, 270f, ContentWidth, ReplyAreaHeight);

            _repliesPlaceholderText = CreateText(_repliesArea, "RepliesPlaceholder", 22, DimColor, FontStyle.Normal, TextAnchor.UpperLeft);
            TopLeft(_repliesPlaceholderText.rectTransform, 0f, 4f, ContentWidth, 60f);
            _repliesPlaceholderText.text = "No reply options right now.";

            CreateDivider(panel, "Divider2", 484f);

            _cardWordText = CreateText(panel, "CardWord", 34, HighlightColor, FontStyle.Bold, TextAnchor.UpperLeft);
            _cardWordText.horizontalOverflow = HorizontalWrapMode.Overflow;
            TopLeft(_cardWordText.rectTransform, Pad, 498f, ContentWidth, 46f);
            _cardWordText.text = string.Empty;

            _wordNetText = CreateText(panel, "WordNet", 22, TextColor, FontStyle.Normal, TextAnchor.UpperLeft);
            _wordNetText.lineSpacing = 1.10f;
            TopLeft(_wordNetText.rectTransform, Pad, 550f, ContentWidth, 150f);
            _wordNetText.text = string.Empty;

            _llmText = CreateText(panel, "Llm", 22, TextColor, FontStyle.Normal, TextAnchor.UpperLeft);
            _llmText.lineSpacing = 1.10f;
            TopLeft(_llmText.rectTransform, Pad, 706f, ContentWidth, 246f);
            _llmText.text = string.Empty;

            _statusText = CreateText(panel, "Status", 17, DimColor, FontStyle.Normal, TextAnchor.LowerLeft);
            _statusText.horizontalOverflow = HorizontalWrapMode.Overflow;
            var statusRect = _statusText.rectTransform;
            statusRect.anchorMin = new Vector2(0f, 0f);
            statusRect.anchorMax = new Vector2(0f, 0f);
            statusRect.pivot = new Vector2(0f, 0f);
            statusRect.anchoredPosition = new Vector2(Pad, 16f);
            statusRect.sizeDelta = new Vector2(ContentWidth, 24f);
            _statusText.text = string.Empty;

            BuildHudButton(canvasGo.transform);

            _root.SetActive(false);
            _built = true;
            _hovered = -1;
            _renderedLine = null;
            _renderedOptions = null;
            Plugin.Logger.LogInfo("Study panel UI built (hotkey " + ToggleKey + ")");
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

        /// <summary>
        /// While the panel is visible, feeds new spoken lines and reply options from the capture
        /// into the store, so the panel follows the dialogue live (docked side panel).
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

            var line = ToDialogueLine(current);
            var state = _store.State;
            if (StudyReducer.SameLine(state.Line, line) && StudyReducer.SameOptions(state.Options, options))
            {
                return;
            }

            _store.Dispatch(new StudyIntent.CaptureChanged(line, options));
        }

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

            _store!.Dispatch(new StudyIntent.Open(ToDialogueLine(current), options));
        }

        private static DialogueLine? ToDialogueLine(CapturedLine? line)
        {
            return line == null ? null : new DialogueLine(line.Speaker, line.Text, line.ConversationId, line.EntryId);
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
            }

            if (!ReferenceEquals(_renderedLine, state.Line) || !ReferenceEquals(_renderedOptions, state.Options))
            {
                _renderedLine = state.Line;
                _renderedOptions = state.Options;
                _hovered = -1;
                ClearChips();

                if (state.Line == null || string.IsNullOrWhiteSpace(state.Line.Text))
                {
                    _placeholderText!.gameObject.SetActive(true);
                }
                else
                {
                    _placeholderText!.gameObject.SetActive(false);
                    BuildLine(state.Line);
                }

                if (state.Options.Count == 0)
                {
                    _repliesPlaceholderText!.gameObject.SetActive(true);
                }
                else
                {
                    _repliesPlaceholderText!.gameObject.SetActive(false);
                    BuildReplies(state.Options);
                }

                _titleText!.text = StudyFormat.Title(state);
            }

            if (state.Card == null)
            {
                _cardWordText!.text = string.Empty;
                _wordNetText!.text = string.Empty;
                _llmText!.text = string.Empty;
                _statusText!.text = string.Empty;
            }
            else
            {
                var card = state.Card;
                var dependencies = Dependencies!;
                _cardWordText!.text = StudyFormat.CardWord(card);
                _wordNetText!.text = StudyFormat.WordNet(card);
                _llmText!.text = StudyFormat.Llm(card.Llm, dependencies.Settings.TargetLanguage, dependencies.ConfigFilePath);
                _statusText!.text = StudyFormat.Status(card.Llm);
            }

            RefreshHudVisuals(state.IsOpen);
        }

        // ------------------------------------------------------------------ line layout

        private void ClearChips()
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
        }

        private void BuildLine(DialogueLine line)
        {
            const float spaceWidth = LineFontSize * 0.30f;
            const float maxWidth = ContentWidth;
            var x = 0f;
            var y = 0f;

            foreach (var token in DialogueTokenizer.Tokenize(line.Text))
            {
                if (token.Kind == TokenKind.Whitespace)
                {
                    x += spaceWidth;
                    continue;
                }

                var label = CreateText(_lineArea!, "Tok", LineFontSize, TextColor, FontStyle.Normal, TextAnchor.UpperLeft);
                label.horizontalOverflow = HorizontalWrapMode.Overflow;
                label.text = token.Text;
                var width = label.preferredWidth;
                if (x > 0f && x + width > maxWidth)
                {
                    x = 0f;
                    y += LineHeight;
                }

                if (token.Kind == TokenKind.Word)
                {
                    TopLeft(label.rectTransform, x, y, width + 8f, LineHeight);
                    _chips.Add(new Chip { Rect = label.rectTransform, Label = label, Word = token.Text, Line = line });
                }
                else
                {
                    TopLeft(label.rectTransform, x, y, width, LineHeight);
                }

                _chipObjects.Add(label.gameObject);
                x += width;
            }
        }

        private void BuildReplies(IReadOnlyList<DialogueLine> options)
        {
            const float spaceWidth = ReplyFontSize * 0.30f;
            const float maxWidth = ContentWidth;
            const float lineHeight = ReplyLineHeight;
            var y = 0f;

            for (var i = 0; i < options.Count; i++)
            {
                var line = options[i];
                var x = 0f;

                // "1." marker, not clickable.
                var marker = CreateText(_repliesArea!, "ReplyNo", ReplyFontSize, DimColor, FontStyle.Normal, TextAnchor.UpperLeft);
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
                        _chips.Add(new Chip { Rect = label.rectTransform, Label = label, Word = token.Text, Line = line });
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

        // ------------------------------------------------------------------ pointer

        private void UpdateHoverAndClick()
        {
            var mouse = new Vector2(Input.mousePosition.x, Input.mousePosition.y);
            var hover = -1;
            for (var i = 0; i < _chips.Count; i++)
            {
                if (RectTransformUtility.RectangleContainsScreenPoint(_chips[i].Rect, mouse, null))
                {
                    hover = i;
                    break;
                }
            }

            if (hover != _hovered)
            {
                _hovered = hover;
                for (var i = 0; i < _chips.Count; i++)
                {
                    _chips[i].Label.color = i == hover ? HighlightColor : TextColor;
                }
            }

            if (_hintText != null)
            {
                var hintOver = RectTransformUtility.RectangleContainsScreenPoint(_hintText.rectTransform, mouse, null);
                if (hintOver != _hintHovered)
                {
                    _hintHovered = hintOver;
                    _hintText.color = hintOver ? HighlightColor : DimColor;
                }

                if (hintOver && hover < 0 && Input.GetMouseButtonDown(0))
                {
                    _store!.Dispatch(StudyIntent.Close.Instance);
                    return;
                }
            }

            if (hover >= 0 && Input.GetMouseButtonDown(0))
            {
                var chip = _chips[hover];
                _store!.Dispatch(new StudyIntent.WordTapped(chip.Line, chip.Word));
            }
        }

        // ------------------------------------------------------------------ HUD entry point

        private const float HudButtonRight = 731f;
        private const float HudButtonBottom = 40f;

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
            _panelOpen = panelOpen;
            if (_hudBackground == null || _hudUnderline == null)
            {
                return;
            }

            _hudBackground.color = _hudHovered
                ? new Color(0.12f, 0.14f, 0.18f, 0.97f)
                : new Color(0.065f, 0.075f, 0.095f, 0.94f);
            _hudUnderline.color = _hudHovered
                ? HighlightColor
                : (_panelOpen ? GoldColor : new Color(0.45f, 0.38f, 0.24f, 0.9f));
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
