using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using DiscoStudy.Core;
using UnityEngine;
using UnityEngine.UI;

namespace DiscoStudy.Plugin
{
    /// <summary>
    /// The in-game study panel. A hotkey (default H) opens it over the dialogue: the current
    /// line and the player's own reply options are shown as tappable words, and clicking a
    /// word shows its WordNet senses plus an LLM card (meaning in this line, plain-English
    /// rephrase, translation into the target language). The toggle key or Backspace closes it
    /// (Esc stays the game's pause key). All UI is built at runtime with Unity UI.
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
        private const int MaxSensesShown = 2;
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
            public CapturedLine Line;
        }

        // Filled once by Plugin.Load before the first frame.
        internal static KeyCode ToggleKey = KeyCode.H;
        internal static WordNetDictionary? Dictionary;
        internal static LlmSettings Settings = new LlmSettings();
        internal static ExplanationCache? Cache;
        internal static OpenAiCompatibleClient? Client;

        private readonly List<Chip> _chips = new List<Chip>();
        private readonly List<GameObject> _chipObjects = new List<GameObject>();
        private readonly ConcurrentQueue<Action> _pending = new ConcurrentQueue<Action>();

        private static GameObject? _canvas;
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

        private bool _built;
        private bool _isOpen;
        private int _hovered = -1;
        private int _requestId;
        private int _pollCounter;
        private CapturedLine? _line;
        private int _errorCount;
        private bool _updateLogged;

        private void Awake()
        {
            try
            {
                Build();
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Study panel build failed: " + e);
            }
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
                }

                if (!_updateLogged)
                {
                    _updateLogged = true;
                    Plugin.Logger.LogInfo("Study panel update loop is running");
                }

                var toggleDown = Input.GetKeyDown(ToggleKey);
                if (toggleDown)
                {
                    Plugin.Logger.LogInfo("Study hotkey pressed (" + ToggleKey + ")");
                    if (_isOpen)
                    {
                        Close();
                    }
                    else
                    {
                        Open();
                    }
                }

                if (!_isOpen)
                {
                    return;
                }

                // Esc belongs to the game (it opens the pause menu), so the panel closes with
                // the toggle key again or Backspace.
                if (Input.GetKeyDown(KeyCode.Backspace))
                {
                    Close();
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

            // Full-screen dim layer: blocks clicks from reaching the game UI underneath.
            var rootGo = new GameObject("Root");
            var blocker = rootGo.AddComponent<Image>();
            blocker.color = new Color(0f, 0f, 0f, 0.5f);
            blocker.raycastTarget = true;
            var rootRect = blocker.rectTransform;
            rootRect.SetParent(canvasGo.transform, false);
            rootRect.anchorMin = new Vector2(0f, 0f);
            rootRect.anchorMax = new Vector2(1f, 1f);
            rootRect.offsetMin = new Vector2(0f, 0f);
            rootRect.offsetMax = new Vector2(0f, 0f);
            _root = rootGo;

            // Panel anchored to the bottom-right corner of the screen.
            var panelGo = new GameObject("Panel");
            var panelImage = panelGo.AddComponent<Image>();
            panelImage.color = PanelColor;
            panelImage.raycastTarget = true;
            var panel = panelImage.rectTransform;
            panel.SetParent(rootRect, false);
            panel.anchorMin = new Vector2(1f, 0f);
            panel.anchorMax = new Vector2(1f, 0f);
            panel.pivot = new Vector2(1f, 0f);
            panel.anchoredPosition = new Vector2(-24f, 24f);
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
            _hintText.text = ToggleKey + " / Backspace — close";

            _lineArea = CreateArea(panel, "LineArea", Pad, 82f, ContentWidth, LineAreaHeight);

            _placeholderText = CreateText(_lineArea, "Placeholder", 24, DimColor, FontStyle.Normal, TextAnchor.UpperLeft);
            TopLeft(_placeholderText.rectTransform, 0f, 4f, ContentWidth, 80f);
            _placeholderText.text = "No dialogue line yet — open a conversation, then press " + ToggleKey + ".";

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

            _root.SetActive(false);
            _built = true;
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

        // ------------------------------------------------------------------ open / close

        private void Open()
        {
            if (!_built || _root == null)
            {
                return;
            }

            DialogueCapture.PollOptions();
            _line = DialogueCapture.Current;
            var options = DialogueCapture.Options;

            ClearCard();
            ClearChips();

            if (_line == null || string.IsNullOrWhiteSpace(_line.Text))
            {
                _placeholderText!.gameObject.SetActive(true);
            }
            else
            {
                _placeholderText!.gameObject.SetActive(false);
                BuildLine(_line);
            }

            if (options.Length == 0)
            {
                _repliesPlaceholderText!.gameObject.SetActive(true);
            }
            else
            {
                _repliesPlaceholderText!.gameObject.SetActive(false);
                BuildReplies(options);
            }

            _titleText!.text = _line != null && !string.IsNullOrEmpty(_line.Speaker)
                ? "Disco Study · " + _line.Speaker
                : "Disco Study";

            _root.SetActive(true);
            _isOpen = true;
            _hovered = -1;
            Plugin.Logger.LogInfo(_line == null
                ? $"Panel opened (no line captured yet, replies={options.Length})"
                : $"Panel opened for line {_line.Key} (\"{Clip(_line.Text, 80)}\", replies={options.Length})");
        }

        private void Close()
        {
            if (_root != null)
            {
                _root.SetActive(false);
            }

            _isOpen = false;
            _hovered = -1;
            _requestId++;
            Plugin.Logger.LogInfo("Panel closed");
        }

        private void ClearCard()
        {
            _cardWordText!.text = string.Empty;
            _wordNetText!.text = string.Empty;
            _llmText!.text = string.Empty;
            _statusText!.text = string.Empty;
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

        private void BuildLine(CapturedLine line)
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

        private void BuildReplies(CapturedOption[] options)
        {
            const float spaceWidth = ReplyFontSize * 0.30f;
            const float maxWidth = ContentWidth;
            const float lineHeight = ReplyLineHeight;
            var y = 0f;

            for (var i = 0; i < options.Length; i++)
            {
                var line = options[i].AsLine();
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

            if (hover >= 0 && Input.GetMouseButtonDown(0))
            {
                OnWordClicked(_chips[hover]);
            }
        }

        // ------------------------------------------------------------------ lookup

        private void OnWordClicked(Chip chip)
        {
            var line = chip.Line;
            var word = chip.Word;
            if (line == null || string.IsNullOrEmpty(word))
            {
                return;
            }

            _requestId++;
            Plugin.Logger.LogInfo($"Word clicked: \"{word}\" in {line.Key} ({line.Speaker}: \"{Clip(line.Text, 60)}\")");

            // 1. Offline WordNet senses.
            var normalized = WordForms.Normalize(word);
            IReadOnlyList<WordNetSense> senses = Array.Empty<WordNetSense>();
            var lemma = normalized;
            if (Dictionary == null)
            {
                _wordNetText!.text = "WordNet data is not loaded. Put wordnet-en.tsv into BepInEx/plugins/DiscoStudy/data/.";
            }
            else
            {
                senses = Dictionary.Find(word);
                foreach (var candidate in Dictionary.ExpandCandidates(word))
                {
                    if (Dictionary.Lookup(candidate).Count > 0)
                    {
                        lemma = candidate;
                        break;
                    }
                }

                _wordNetText!.text = FormatSenses(word, senses);
                Plugin.Logger.LogInfo($"WordNet: {senses.Count} sense(s) for \"{normalized}\" -> lemma \"{lemma}\"");
            }

            _cardWordText!.text = lemma.Length > 0 && lemma != normalized
                ? word + "  →  " + lemma
                : word;

            // 2. LLM card, cached per (language, model, line, word).
            if (Cache == null || Client == null)
            {
                _llmText!.text = "LLM client is not initialised.";
                _statusText!.text = string.Empty;
                return;
            }

            var key = ExplanationCache.BuildKey(Settings.TargetLanguage, Settings.Model, line.Key, word);
            if (Cache.TryGet(key, out var cached))
            {
                ShowExplanation(cached, fromCache: true);
                return;
            }

            if (!Settings.IsConfigured)
            {
                _llmText!.text =
                    "LLM is not configured. Set Llm.ApiKey (and BaseUrl / Model if needed) in " +
                    "BepInEx/config/" + Plugin.Guid + ".cfg to get the meaning in this line, a plain-English rephrase and a translation into " +
                    Settings.TargetLanguage + ".";
                _statusText!.text = "Offline: WordNet only";
                return;
            }

            _llmText!.text = "Asking the LLM…";
            _statusText!.text = "LLM request…";
            var requestId = _requestId;
            var speaker = line.Speaker;
            var lineText = line.Text;
            var wordForRequest = word;

            Task.Run(async () =>
            {
                try
                {
                    var answer = await Client.ExplainAsync(speaker, lineText, wordForRequest).ConfigureAwait(false);
                    Cache.Set(key, answer);
                    _pending.Enqueue(() =>
                    {
                        if (requestId == _requestId && _isOpen)
                        {
                            ShowExplanation(answer, fromCache: false);
                        }
                    });
                }
                catch (Exception e)
                {
                    var message = e.Message;
                    _pending.Enqueue(() =>
                    {
                        if (requestId == _requestId && _isOpen)
                        {
                            _llmText!.text = "LLM error: " + message;
                            _statusText!.text = "LLM error";
                        }
                    });
                }
            });
        }

        private static string FormatSenses(string word, IReadOnlyList<WordNetSense> senses)
        {
            if (senses.Count == 0)
            {
                return "WordNet: no entry for \"" + word + "\".";
            }

            var lines = new List<string>();
            var shown = 0;
            foreach (var sense in senses)
            {
                if (shown >= MaxSensesShown)
                {
                    break;
                }

                var line = (shown + 1) + ". (" + sense.PartOfSpeech + ") " + sense.Gloss;
                if (sense.Synonyms.Count > 0)
                {
                    line += "  [syn: " + string.Join(", ", sense.Synonyms) + "]";
                }

                lines.Add(line);
                shown++;
            }

            return string.Join("\n", lines);
        }

        private void ShowExplanation(LlmExplanation explanation, bool fromCache)
        {
            var language = Settings.TargetLanguage;
            _llmText!.text =
                "MEANING IN " + language.ToUpperInvariant() + ":\n" + explanation.MeaningHere + "\n\n" +
                "PLAIN ENGLISH:\n" + explanation.Rephrase + "\n\n" +
                "TRANSLATION (" + language.ToUpperInvariant() + "):\n" + explanation.Translation;
            _statusText!.text = fromCache ? "LLM answer (cache)" : "LLM answer";
            Plugin.Logger.LogInfo($"LLM card shown (cache={fromCache}, language={language}): " +
                                  $"meaning=\"{Clip(explanation.MeaningHere, 60)}\" rephrase=\"{Clip(explanation.Rephrase, 60)}\" translation=\"{Clip(explanation.Translation, 60)}\"");
        }

        private static string Clip(string value, int max)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            return value.Length <= max ? value : value.Substring(0, max) + "…";
        }
    }
}
