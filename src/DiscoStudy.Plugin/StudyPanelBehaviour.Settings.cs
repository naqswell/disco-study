using System;
using System.Collections.Generic;
using DiscoStudy.Core;
using UnityEngine;
using UnityEngine.UI;

namespace DiscoStudy.Plugin
{
    public sealed partial class StudyPanelBehaviour
    {
        // Settings overlay: a centered dialog inside GameView, opened by the sliders HUD icon.
        // Every control is mouse-clickable (presets/chips/toggles and an on-screen keyboard for
        // free-text values like the custom model, endpoint, API key or AnkiConnect URL), so the
        // game's own keyboard shortcuts are never triggered while typing. Changes apply live and
        // are persisted through the plugin config entries by SettingsController.
        private const float SettingsPanelMaxWidth = 840f;
        private const float SettingsOuterPadX = 28f;
        private const float SettingsHeaderHeight = 96f;
        private const float SettingsBottomPad = 18f;
        private const float SettingsChipHeight = 28f;
        private const float SettingsChipGap = 6f;
        private const float SettingsRowH = 34f;
        private const float SettingsWheelStep = 34f;
        private const int SettingsTextMaxLength = 180;
        private const float SettingsTopMargin = 24f;
        // Keep the dialog above the bottom HUD dockbar (study book/sliders + game HUD strip) so
        // the buttons are never covered by the panel.
        private const float SettingsDockbarReserve = HudStripTop + 22f;

        private static readonly Color SettingsPanelColor = new Color(0.045f, 0.05f, 0.06f, 0.985f);
        private static readonly Color SettingsChipHover = new Color(0.23f, 0.26f, 0.31f, 1f);

        private static Sprite? _hudSettingsIconSprite;
        private RectTransform? _settingsHudRect;
        private GameObject? _settingsHudGo;
        private Image? _settingsHudIcon;
        private Image? _settingsHudUnderline;
        private Image[]? _settingsSlotBorders;
        private bool _settingsHudHovered;
        private GameObject? _settingsHudTooltipGo;
        private GameObject? _hudRootGo;

        private GameObject? _settingsRoot;
        private RectTransform? _settingsDimRect;
        private RectTransform? _settingsPanel;
        private RectTransform? _settingsViewport;
        private RectTransform? _settingsContent;
        private Text? _settingsStatusText;
        private RectTransform? _settingsCloseRect;
        private Image? _settingsCloseBg;
        private RectTransform? _settingsScrollTrackRect;
        private RectTransform? _settingsScrollThumbRect;
        private GameObject? _settingsScrollTrackGo;
        private float _settingsPanelWidth = SettingsPanelMaxWidth;
        private float _settingsPanelHeight = 800f;
        private float _settingsViewportHeight = 700f;
        private float _settingsContentWidth = 700f;
        private float _settingsContentHeight;
        private float _settingsScrollPos;
        private float _settingsMaxScroll;
        private bool _settingsVisible;
        private bool _settingsDirty = true;
        private float _settingsY;
        private float _settingsCx;
        private float _settingsEditorInnerWidth = 600f;
        private int _settingsEditableButtonStart;
        private int _settingsInputSuppressFrame = -1;

        private struct SettingsButton
        {
            public RectTransform Rect;
            public Image Background;
            public Color Normal;
            public Color Hover;
            public Action OnClick;
        }

        private readonly List<SettingsButton> _settingsButtons = new List<SettingsButton>();
        private readonly List<GameObject> _settingsObjects = new List<GameObject>();
        private int _settingsButtonHover = -1;

        private enum SettingsField
        {
            None,
            TargetLanguage,
            LearnLanguage,
            Model,
            BaseUrl,
            ApiKey,
            AnkiConnectUrl,
        }

        private SettingsField _editingField = SettingsField.None;
        private string _editBuffer = string.Empty;
        private bool _editShift;

        private sealed class SettingsKey
        {
            public SettingsKey(string label, string action, string value, float weight)
            {
                Label = label;
                Action = action;
                Value = value;
                Weight = weight;
            }

            public string Label { get; }

            /// <summary>"char" or one of shift/del/clear/space/paste/cancel/done.</summary>
            public string Action { get; }

            public string Value { get; }

            public float Weight { get; }

            public static SettingsKey Char(string c, float weight = 1f) => new SettingsKey(c, "char", c, weight);

            public static SettingsKey Command(string label, string action, float weight = 1f) => new SettingsKey(label, action, string.Empty, weight);
        }

        private static readonly SettingsKey[][] KeyboardRows =
        {
            new[] { SettingsKey.Char("1"), SettingsKey.Char("2"), SettingsKey.Char("3"), SettingsKey.Char("4"), SettingsKey.Char("5"), SettingsKey.Char("6"), SettingsKey.Char("7"), SettingsKey.Char("8"), SettingsKey.Char("9"), SettingsKey.Char("0") },
            new[] { SettingsKey.Char("q"), SettingsKey.Char("w"), SettingsKey.Char("e"), SettingsKey.Char("r"), SettingsKey.Char("t"), SettingsKey.Char("y"), SettingsKey.Char("u"), SettingsKey.Char("i"), SettingsKey.Char("o"), SettingsKey.Char("p") },
            new[] { SettingsKey.Char("a"), SettingsKey.Char("s"), SettingsKey.Char("d"), SettingsKey.Char("f"), SettingsKey.Char("g"), SettingsKey.Char("h"), SettingsKey.Char("j"), SettingsKey.Char("k"), SettingsKey.Char("l") },
            new[]
            {
                SettingsKey.Command("Shift", "shift", 1.5f),
                SettingsKey.Char("z"), SettingsKey.Char("x"), SettingsKey.Char("c"), SettingsKey.Char("v"), SettingsKey.Char("b"), SettingsKey.Char("n"), SettingsKey.Char("m"),
                SettingsKey.Char("."), SettingsKey.Char("-"),
                SettingsKey.Command("Del", "del", 1.5f),
            },
            new[]
            {
                SettingsKey.Command("Space", "space", 4f),
                SettingsKey.Char("_"), SettingsKey.Char(":"), SettingsKey.Char("/"), SettingsKey.Char("@"),
                SettingsKey.Command("Paste", "paste", 1.6f),
                SettingsKey.Command("Clear", "clear", 1.4f),
            },
            new[]
            {
                SettingsKey.Command("Cancel", "cancel", 1f),
                SettingsKey.Command("Done", "done", 1f),
            },
        };

        // ------------------------------------------------------------------ HUD settings icon

        private static Sprite BuildSettingsIconSprite()
        {
            if (_hudSettingsIconSprite != null)
            {
                return _hudSettingsIconSprite;
            }

            _hudSettingsIconSprite = BuildSettingsIconSpriteCore();
            return _hudSettingsIconSprite;
        }

        private static Sprite BuildSettingsIconSpriteCore()
        {
            const int size = 144;
            const float scale = size / 100f;
            const float halfWidth = 1.8f;

            // Three slider lines with outlined knobs, drawn as a white alpha mask (same weight as
            // the game's HUD line-art icons) and tinted by Image.color.
            var lines = new (float X1, float Y1, float X2, float Y2)[]
            {
                (16f, 30f, 84f, 30f),
                (16f, 50f, 84f, 50f),
                (16f, 70f, 84f, 70f),
            };
            var knobs = new (float X, float Y, float R)[]
            {
                (36f, 30f, 6f),
                (66f, 50f, 6f),
                (46f, 70f, 6f),
            };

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
                    for (var i = 0; i < lines.Length; i++)
                    {
                        var l = lines[i];
                        var dx = l.X2 - l.X1;
                        var dy = l.Y2 - l.Y1;
                        var len2 = (dx * dx) + (dy * dy);
                        var t = len2 <= 0f ? 0f : Mathf.Clamp01((((x - l.X1) * dx) + ((y - l.Y1) * dy)) / len2);
                        var cx = l.X1 + (t * dx);
                        var cy = l.Y1 + (t * dy);
                        var d = Mathf.Sqrt(((x - cx) * (x - cx)) + ((y - cy) * (y - cy)));
                        if (d < best)
                        {
                            best = d;
                        }
                    }

                    for (var i = 0; i < knobs.Length; i++)
                    {
                        var k = knobs[i];
                        var d = Mathf.Abs(Mathf.Sqrt(((x - k.X) * (x - k.X)) + ((y - k.Y) * (y - k.Y))) - k.R);
                        if (d < best)
                        {
                            best = d;
                        }
                    }

                    var distPx = best * scale;
                    var alpha = (byte)Mathf.Clamp(Mathf.RoundToInt((halfWidth + 0.5f - distPx) * 255f), 0, 255);
                    pixels[(py * size) + px] = new Color32(255, 255, 255, alpha);
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), size, 0, SpriteMeshType.FullRect);
        }

        // ------------------------------------------------------------------ open / close / build

        private void BuildSettingsUi(RectTransform viewRect)
        {
            _settingsObjects.Clear();
            _settingsButtons.Clear();
            _settingsButtonHover = -1;
            _editingField = SettingsField.None;
            _editBuffer = string.Empty;
            _editShift = false;
            _settingsDirty = true;

            var rootGo = new GameObject("SettingsRoot");
            var rootRect = rootGo.AddComponent<RectTransform>();
            rootRect.SetParent(viewRect, false);
            rootRect.anchorMin = Vector2.zero;
            rootRect.anchorMax = Vector2.one;
            rootRect.offsetMin = Vector2.zero;
            rootRect.offsetMax = Vector2.zero;
            _settingsRoot = rootGo;

            // Dims the game and the study panel behind the dialog (display only; the game still
            // receives its own input, our hit-testing handles the dialog controls).
            var dimGo = new GameObject("Dim");
            var dim = dimGo.AddComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.55f);
            dim.raycastTarget = false;
            var dimRect = dim.rectTransform;
            dimRect.SetParent(rootRect, false);
            dimRect.anchorMin = Vector2.zero;
            dimRect.anchorMax = Vector2.one;
            dimRect.offsetMin = new Vector2(0f, SettingsDockbarReserve);
            dimRect.offsetMax = Vector2.zero;
            _settingsDimRect = dimRect;

            var panelGo = new GameObject("SettingsPanel");
            var panelImage = panelGo.AddComponent<Image>();
            panelImage.sprite = RoundedSprite();
            panelImage.type = Image.Type.Sliced;
            panelImage.color = SettingsPanelColor;
            panelImage.raycastTarget = false;
            _settingsPanel = panelImage.rectTransform;
            _settingsPanel.SetParent(rootRect, false);

            var title = CreateText(_settingsPanel, "SettingsTitle", 24, BodyTextColor, FontStyle.Bold, TextAnchor.UpperLeft);
            title.horizontalOverflow = HorizontalWrapMode.Overflow;
            title.text = "Settings";
            TopLeft(title.rectTransform, SettingsOuterPadX, 18f, 400f, 32f);

            var closeGo = new GameObject("SettingsClose");
            var closeBg = closeGo.AddComponent<Image>();
            closeBg.sprite = RoundedSprite();
            closeBg.type = Image.Type.Sliced;
            closeBg.color = new Color(0.13f, 0.15f, 0.19f, 0.92f);
            closeBg.raycastTarget = false;
            _settingsCloseBg = closeBg;
            _settingsCloseRect = closeBg.rectTransform;
            _settingsCloseRect.SetParent(_settingsPanel, false);
            _settingsCloseRect.anchorMin = new Vector2(1f, 1f);
            _settingsCloseRect.anchorMax = new Vector2(1f, 1f);
            _settingsCloseRect.pivot = new Vector2(1f, 1f);
            _settingsCloseRect.anchoredPosition = new Vector2(-SettingsOuterPadX + 2f, -18f);
            _settingsCloseRect.sizeDelta = new Vector2(28f, 28f);
            var closeText = CreateText(_settingsCloseRect, "CloseText", 17, SoftTextColor, FontStyle.Bold, TextAnchor.MiddleCenter);
            closeText.horizontalOverflow = HorizontalWrapMode.Overflow;
            closeText.text = "×";
            StretchFill(closeText.rectTransform);

            _settingsStatusText = CreateText(_settingsPanel, "SettingsStatus", 13, SoftTextColor, FontStyle.Normal, TextAnchor.UpperLeft);
            _settingsStatusText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _settingsStatusText.verticalOverflow = VerticalWrapMode.Overflow;
            TopLeft(_settingsStatusText.rectTransform, SettingsOuterPadX, 54f, 600f, 34f);

            var viewportGo = new GameObject("SettingsViewport");
            var viewportImage = viewportGo.AddComponent<Image>();
            viewportImage.color = new Color(0f, 0f, 0f, 0f);
            viewportImage.raycastTarget = false;
            viewportGo.AddComponent<RectMask2D>();
            _settingsViewport = viewportImage.rectTransform;
            _settingsViewport.SetParent(_settingsPanel, false);

            var contentGo = new GameObject("SettingsContent");
            var contentImage = contentGo.AddComponent<Image>();
            contentImage.color = new Color(0f, 0f, 0f, 0f);
            contentImage.raycastTarget = false;
            _settingsContent = contentImage.rectTransform;
            _settingsContent.SetParent(_settingsViewport, false);
            TopLeft(_settingsContent, 0f, 0f, 100f, 1f);

            // Scrollbar sits in the panel's right margin, outside the masked content column.
            var trackGo = new GameObject("SettingsScrollTrack");
            var track = trackGo.AddComponent<Image>();
            track.color = ScrollTrackColor;
            track.raycastTarget = false;
            _settingsScrollTrackRect = track.rectTransform;
            _settingsScrollTrackRect.SetParent(_settingsPanel, false);
            _settingsScrollTrackGo = trackGo;
            var thumbGo = new GameObject("SettingsScrollThumb");
            var thumb = thumbGo.AddComponent<Image>();
            thumb.sprite = RoundedSprite();
            thumb.type = Image.Type.Sliced;
            thumb.color = ScrollThumbColor;
            thumb.raycastTarget = false;
            _settingsScrollThumbRect = thumb.rectTransform;
            _settingsScrollThumbRect.SetParent(_settingsScrollTrackRect, false);
            _settingsScrollThumbRect.anchorMin = new Vector2(0.5f, 1f);
            _settingsScrollThumbRect.anchorMax = new Vector2(0.5f, 1f);
            _settingsScrollThumbRect.pivot = new Vector2(0.5f, 0.5f);
            _settingsScrollThumbRect.anchoredPosition = new Vector2(0f, -5f);
            _settingsScrollThumbRect.sizeDelta = new Vector2(10f, 10f);

            rootGo.SetActive(_settingsVisible);
            LayoutSettingsWindow();
        }

        private static void StretchFill(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private void LayoutSettingsWindow()
        {
            if (_settingsRoot == null || _settingsPanel == null || _settingsViewport == null)
            {
                return;
            }

            var viewW = _viewRect != null && _viewRect.rect.width > 1f ? _viewRect.rect.width : 1785.6f;
            var viewH = _viewRect != null && _viewRect.rect.height > 1f ? _viewRect.rect.height : 1080f;
            var panelW = Mathf.Min(SettingsPanelMaxWidth, Mathf.Max(360f, viewW - 64f));
            // Stop above the bottom HUD dockbar (it holds the study book/sliders and the game's
            // own buttons), leaving the dockbar visible and clickable around the dialog.
            var panelH = Mathf.Max(240f, viewH - SettingsTopMargin - SettingsDockbarReserve);
            _settingsPanelWidth = panelW;
            _settingsPanelHeight = panelH;
            TopLeft(_settingsPanel, (viewW - panelW) * 0.5f, SettingsTopMargin, panelW, panelH);
            if (_settingsDimRect != null)
            {
                _settingsDimRect.offsetMin = new Vector2(0f, SettingsDockbarReserve);
                _settingsDimRect.offsetMax = Vector2.zero;
            }

            if (_settingsStatusText != null)
            {
                TopLeft(_settingsStatusText.rectTransform, SettingsOuterPadX, 54f, panelW - (SettingsOuterPadX * 2f) - 36f, 36f);
            }

            var viewportX = SettingsOuterPadX;
            var viewportW = panelW - SettingsOuterPadX - 42f;
            var viewportY = SettingsHeaderHeight;
            var viewportH = Mathf.Max(80f, panelH - viewportY - SettingsBottomPad);
            _settingsViewportHeight = viewportH;
            TopLeft(_settingsViewport, viewportX, viewportY, viewportW, viewportH);
            _settingsContentWidth = Mathf.Max(120f, viewportW - 4f);
            if (_settingsContent != null)
            {
                TopLeft(_settingsContent, 0f, 0f, _settingsContentWidth, 1f);
            }

            if (_settingsScrollTrackRect != null)
            {
                TopLeft(_settingsScrollTrackRect, panelW - 22f, viewportY + 10f, 2f, Mathf.Max(20f, viewportH - 20f));
            }

            _settingsDirty = true;
        }

        private void OnSettingsViewportChanged()
        {
            if (_settingsRoot == null)
            {
                return;
            }

            LayoutSettingsWindow();
            if (_settingsVisible)
            {
                _settingsDirty = true;
            }
        }

        private void ClearSettingsReferences()
        {
            _settingsVisible = false;
            _settingsRoot = null;
            _settingsDimRect = null;
            _settingsPanel = null;
            _settingsViewport = null;
            _settingsContent = null;
            _settingsStatusText = null;
            _settingsCloseRect = null;
            _settingsCloseBg = null;
            _settingsScrollTrackRect = null;
            _settingsScrollThumbRect = null;
            _settingsScrollTrackGo = null;
            _settingsButtons.Clear();
            _settingsObjects.Clear();
            _settingsHudRect = null;
            _settingsHudGo = null;
            _settingsHudIcon = null;
            _settingsHudUnderline = null;
            _settingsSlotBorders = null;
            _settingsHudTooltipGo = null;
            _hudRootGo = null;
            _editingField = SettingsField.None;
            _editBuffer = string.Empty;
            _editShift = false;
        }

        private void OpenSettings()
        {
            if (_settingsRoot == null || Settings == null)
            {
                return;
            }

            _settingsVisible = true;
            _editingField = SettingsField.None;
            _editBuffer = string.Empty;
            _editShift = false;
            _settingsButtonHover = -1;
            _settingsInputSuppressFrame = Time.frameCount; // the click that opened the dialog must not hit its controls
            _settingsRoot.SetActive(true);
            LayoutSettingsWindow();
            _settingsDirty = true;
            RefreshHudVisuals(_store != null && _store.State.IsOpen);
            Plugin.Logger.LogInfo("Settings opened");
        }

        private void CloseSettings(string reason)
        {
            if (!_settingsVisible && (_settingsRoot == null || !_settingsRoot.activeSelf))
            {
                return;
            }

            _settingsVisible = false;
            _editingField = SettingsField.None;
            _editBuffer = string.Empty;
            _editShift = false;
            _settingsButtonHover = -1;
            if (_settingsRoot != null)
            {
                _settingsRoot.SetActive(false);
            }

            RefreshHudVisuals(_store != null && _store.State.IsOpen);
            Plugin.Logger.LogInfo("Settings closed (" + reason + ")");
        }

        private void OnSettingsApplied()
        {
            _settingsDirty = true;
            if (_store != null)
            {
                if (_store.State.IsOpen)
                {
                    // Rebuild the open card so language labels / Translate chips reflect the new settings.
                    _renderedCard = null;
                    Render(_store.State);
                }
                else
                {
                    RefreshHudVisuals(false);
                }
            }
        }

        // ------------------------------------------------------------------ input

        private void UpdateSettingsInput()
        {
            if (_settingsDirty)
            {
                _settingsDirty = false;
                RebuildSettingsUi();
            }

            if (_settingsRoot == null || _settingsPanel == null || Time.frameCount <= _settingsInputSuppressFrame)
            {
                return;
            }

            var mouse = new Vector2(Input.mousePosition.x, Input.mousePosition.y);
            var overPanel = RectTransformUtility.RectangleContainsScreenPoint(_settingsPanel, mouse, null);
            var overViewport = _settingsViewport != null && RectTransformUtility.RectangleContainsScreenPoint(_settingsViewport, mouse, null);
            var editing = _editingField != SettingsField.None;
            var minIndex = editing ? _settingsEditableButtonStart : 0;

            var over = -1;
            for (var i = _settingsButtons.Count - 1; i >= minIndex; i--)
            {
                var b = _settingsButtons[i];
                if (b.Rect != null && RectTransformUtility.RectangleContainsScreenPoint(b.Rect, mouse, null))
                {
                    over = i;
                    break;
                }
            }

            if (over != _settingsButtonHover)
            {
                _settingsButtonHover = over;
                ApplySettingsButtonHover(over);
            }

            if (over >= 0 && Input.GetMouseButtonDown(0))
            {
                var action = _settingsButtons[over].OnClick;
                action?.Invoke();
                if (_settingsDirty)
                {
                    _settingsDirty = false;
                    RebuildSettingsUi();
                }

                return;
            }

            if (!editing)
            {
                var wheel = Input.mouseScrollDelta.y;
                if (Mathf.Abs(wheel) > 0.01f && (overPanel || overViewport))
                {
                    ScrollSettingsBy(-wheel * SettingsWheelStep);
                }

                // Optional keyboard shortcuts while the pointer is over the dialog (wheel/track
                // already covers mouse-only scrolling).
                if (overPanel && _settingsMaxScroll > 0f)
                {
                    var page = Mathf.Max(60f, _settingsViewportHeight - 60f);
                    if (Input.GetKeyDown(KeyCode.UpArrow))
                    {
                        ScrollSettingsBy(-HistoryLineHeight);
                    }
                    else if (Input.GetKeyDown(KeyCode.DownArrow))
                    {
                        ScrollSettingsBy(HistoryLineHeight);
                    }
                    else if (Input.GetKeyDown(KeyCode.PageUp))
                    {
                        ScrollSettingsBy(-page);
                    }
                    else if (Input.GetKeyDown(KeyCode.PageDown))
                    {
                        ScrollSettingsBy(page);
                    }
                    else if (Input.GetKeyDown(KeyCode.Home))
                    {
                        ScrollSettingsTo(0f);
                    }
                    else if (Input.GetKeyDown(KeyCode.End))
                    {
                        ScrollSettingsTo(_settingsMaxScroll);
                    }
                }
            }
        }

        private void ApplySettingsButtonHover(int over)
        {
            for (var i = 0; i < _settingsButtons.Count; i++)
            {
                var b = _settingsButtons[i];
                if (b.Background != null)
                {
                    b.Background.color = i == over ? b.Hover : b.Normal;
                }
            }
        }

        private void ScrollSettingsBy(float delta) => ScrollSettingsTo(_settingsScrollPos + delta);

        private void ScrollSettingsTo(float target)
        {
            _settingsScrollPos = Mathf.Clamp(target, 0f, _settingsMaxScroll);
            ApplySettingsScroll();
            UpdateSettingsScrollbar();
        }

        private void ApplySettingsScroll()
        {
            if (_settingsContent != null)
            {
                _settingsContent.anchoredPosition = new Vector2(0f, _settingsScrollPos);
            }
        }

        private void UpdateSettingsScrollbar()
        {
            if (_settingsScrollTrackGo == null || _settingsScrollTrackRect == null || _settingsScrollThumbRect == null)
            {
                return;
            }

            var show = _settingsMaxScroll > 0.5f;
            if (_settingsScrollTrackGo.activeSelf != show)
            {
                _settingsScrollTrackGo.SetActive(show);
            }

            if (!show)
            {
                return;
            }

            var trackH = Mathf.Max(20f, _settingsViewportHeight - 20f);
            TopLeft(_settingsScrollTrackRect, _settingsPanelWidth - 22f, SettingsHeaderHeight + 10f, 2f, trackH);
            var progress = _settingsMaxScroll > 0f ? Mathf.Clamp01(_settingsScrollPos / _settingsMaxScroll) : 0f;
            _settingsScrollThumbRect.sizeDelta = new Vector2(10f, 10f);
            _settingsScrollThumbRect.anchoredPosition = new Vector2(0f, -(5f + (progress * (trackH - 10f))));
        }

        // ------------------------------------------------------------------ content building

        private void ClearSettingsObjects()
        {
            foreach (var go in _settingsObjects)
            {
                if (go != null)
                {
                    go.SetActive(false);
                    UnityEngine.Object.Destroy(go);
                }
            }

            _settingsObjects.Clear();
            _settingsButtons.Clear();
            _settingsButtonHover = -1;
            _settingsEditableButtonStart = 0;
        }

        private void RebuildSettingsUi()
        {
            if (Settings == null || _settingsPanel == null || _settingsContent == null)
            {
                return;
            }

            ClearSettingsObjects();
            var settings = Settings;
            _settingsStatusText!.text = settings.StatusText();

            // Close button (top-right, outside the scroll viewport).
            var closeNormal = new Color(0.13f, 0.15f, 0.19f, 0.92f);
            _settingsCloseBg!.color = closeNormal;
            _settingsButtons.Add(new SettingsButton
            {
                Rect = _settingsCloseRect!,
                Background = _settingsCloseBg,
                Normal = closeNormal,
                Hover = new Color(0.27f, 0.30f, 0.37f, 1f),
                OnClick = () => CloseSettings("close button"),
            });

            _settingsY = 2f;
            _settingsCx = 0f;

            // Explanation language.
            SettingsSectionHeader("EXPLANATION LANGUAGE", "Edit…", () => StartSettingsEdit(SettingsField.TargetLanguage));
            SettingsFlowChips(StudySettingsOptions.TargetLanguages, settings.TargetLanguage, v =>
            {
                settings.SetTargetLanguage(v);
                OnSettingsApplied();
            });

            // Learned language.
            SettingsSectionHeader("LANGUAGE BEING LEARNED", "Edit…", () => StartSettingsEdit(SettingsField.LearnLanguage));
            SettingsFlowChips(StudySettingsOptions.LearnLanguages, settings.LearnLanguage, v =>
            {
                settings.SetLearnLanguage(v);
                OnSettingsApplied();
            });
            SettingsValueLine("The language of the game dialogue. Free dictionaries work without an LLM: WordNet for English + Wiktionary packs (data/language-packs).", SoftTextColor);

            // Free dictionaries + free translation (no LLM or API key needed).
            SettingsSectionHeader("FREE DICTIONARIES & TRANSLATION");
            SettingsValueLine(settings.DictionarySummary(), SoftTextColor);
            SettingsValueLine("Card Translate buttons use the free keyless web translator even when the AI is off.", SoftTextColor);

            // Learner level.
            SettingsSectionHeader("LEARNER LEVEL");
            SettingsFlowChips(StudySettingsOptions.LearnerLevels, settings.LearnerLevel, v =>
            {
                settings.SetLearnerLevel(v);
                OnSettingsApplied();
            });

            // Provider.
            SettingsSectionHeader("AI PROVIDER");
            _settingsCx = 0f;
            foreach (var option in StudySettingsOptions.Providers)
            {
                var label = option.Label;
                var width = MeasureWidth(label, 14, FontStyle.Bold) + 24f;
                if (_settingsCx > 0f && _settingsCx + width > _settingsContentWidth)
                {
                    _settingsCx = 0f;
                    _settingsY += SettingsRowH;
                }

                var provider = option.Provider;
                CreateSettingsChip(label, _settingsCx, _settingsY, SettingsChipHeight, 14, settings.Provider == provider, () =>
                {
                    settings.SetProvider(provider);
                    OnSettingsApplied();
                });
                _settingsCx += width + SettingsChipGap;
            }

            EndSettingsFlow();
            if (!settings.AppleAvailable && (settings.Provider == LlmProvider.AppleIntelligence || settings.Provider == LlmProvider.Auto))
            {
                var reason = string.IsNullOrWhiteSpace(settings.AppleUnavailableReason) ? "not available on this Mac" : settings.AppleUnavailableReason;
                SettingsValueLine("Apple Intelligence unavailable: " + reason, SoftTextColor);
            }

            // Model: presets follow the chosen endpoint (Alibaba Token Plan / OpenAI / local),
            // and Edit… accepts any custom model id.
            SettingsSectionHeader("MODEL (OPENAI-COMPATIBLE)", "Edit…", () => StartSettingsEdit(SettingsField.Model));
            SettingsFlowChips(StudySettingsOptions.ModelPresetsFor(settings.BaseUrl), settings.Model, v =>
            {
                settings.SetModel(v);
                OnSettingsApplied();
            });
            SettingsValueLine("Current model: " + settings.Model, SoftTextColor);

            // Endpoint.
            SettingsSectionHeader("ENDPOINT (BASE URL)", "Edit…", () => StartSettingsEdit(SettingsField.BaseUrl));
            _settingsCx = 0f;
            foreach (var preset in StudySettingsOptions.BaseUrlPresets)
            {
                var label = preset.Label;
                var width = MeasureWidth(label, 14, FontStyle.Bold) + 24f;
                if (_settingsCx > 0f && _settingsCx + width > _settingsContentWidth)
                {
                    _settingsCx = 0f;
                    _settingsY += SettingsRowH;
                }

                var url = preset.Value;
                CreateSettingsChip(label, _settingsCx, _settingsY, SettingsChipHeight, 14, StudySettingsOptions.SameValue(settings.BaseUrl, url), () =>
                {
                    settings.SetBaseUrl(url);
                    OnSettingsApplied();
                });
                _settingsCx += width + SettingsChipGap;
            }

            EndSettingsFlow();
            SettingsValueLine("Current endpoint: " + settings.BaseUrl, SoftTextColor);

            // API key.
            SettingsSectionHeader(
                "API KEY (OPENAI-COMPATIBLE)",
                "Edit…",
                () => StartSettingsEdit(SettingsField.ApiKey),
                settings.ApiKey.Length > 0 ? "Clear" : null,
                () =>
                {
                    settings.SetApiKey(string.Empty);
                    OnSettingsApplied();
                });
            SettingsValueLine(settings.ApiKey.Length == 0 ? "Not set." : "Set (" + settings.ApiKey.Length + " characters).", SoftTextColor);
            SettingsValueLine("Not needed when Apple Intelligence is active.", SoftTextColor);

            // Study toggles.
            SettingsSectionHeader("STUDY");
            _settingsCx = 0f;
            var replyLabel = "Translate only replies" + (settings.TranslateOnlyReplies ? "  ✓" : string.Empty);
            var replyWidth = MeasureWidth(replyLabel, 14, FontStyle.Bold) + 24f;
            CreateSettingsChip(replyLabel, _settingsCx, _settingsY, SettingsChipHeight, 14, settings.TranslateOnlyReplies, () =>
            {
                settings.SetTranslateOnlyReplies(!settings.TranslateOnlyReplies);
                OnSettingsApplied();
            });
            _settingsCx += replyWidth + SettingsChipGap;
            EndSettingsFlow();

            // AnkiConnect.
            SettingsSectionHeader("ANKICONNECT", "Edit…", () => StartSettingsEdit(SettingsField.AnkiConnectUrl));
            _settingsCx = 0f;
            var offLabel = "Off";
            var offWidth = MeasureWidth(offLabel, 14, FontStyle.Bold) + 24f;
            CreateSettingsChip(offLabel, _settingsCx, _settingsY, SettingsChipHeight, 14, settings.AnkiConnectUrl.Length == 0, () =>
            {
                settings.SetAnkiConnectUrl(string.Empty);
                OnSettingsApplied();
            });
            _settingsCx += offWidth + SettingsChipGap;
            var localLabel = "Local (127.0.0.1:8765)";
            var localWidth = MeasureWidth(localLabel, 14, FontStyle.Bold) + 24f;
            CreateSettingsChip(localLabel, _settingsCx, _settingsY, SettingsChipHeight, 14, StudySettingsOptions.SameValue(settings.AnkiConnectUrl, StudySettingsOptions.LocalAnkiConnectUrl), () =>
            {
                settings.SetAnkiConnectUrl(StudySettingsOptions.LocalAnkiConnectUrl);
                OnSettingsApplied();
            });
            EndSettingsFlow();
            SettingsValueLine(settings.AnkiConnectUrl.Length == 0 ? "Off — cards stay in words.json for the .apkg export." : "On · " + settings.AnkiConnectUrl, SoftTextColor);

            SettingsValueLine("Changes apply immediately and are saved to BepInEx/config/dev.discostudy.plugin.cfg.", SoftTextColor);

            _settingsContentHeight = _settingsY + 14f;
            _settingsMaxScroll = Mathf.Max(0f, _settingsContentHeight - _settingsViewportHeight);
            _settingsScrollPos = Mathf.Clamp(_settingsScrollPos, 0f, _settingsMaxScroll);
            _settingsContent!.sizeDelta = new Vector2(_settingsContentWidth, Mathf.Max(1f, _settingsContentHeight));
            ApplySettingsScroll();
            UpdateSettingsScrollbar();

            if (_editingField != SettingsField.None)
            {
                BuildSettingsEditor(settings);
            }
        }

        private void SettingsSectionHeader(string title, string? chip1 = null, Action? action1 = null, string? chip2 = null, Action? action2 = null)
        {
            var label = CreateText(_settingsContent!, "SettingsSection", 13, SectionLabelColor, FontStyle.Bold, TextAnchor.UpperLeft);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.text = title;
            TopLeft(label.rectTransform, 0f, _settingsY + 2f, _settingsContentWidth, 18f);
            _settingsObjects.Add(label.gameObject);

            var right = _settingsContentWidth;
            if (!string.IsNullOrEmpty(chip2) && action2 != null)
            {
                var w2 = MeasureWidth(chip2!, 13, FontStyle.Bold) + 20f;
                CreateSettingsChip(chip2!, right, _settingsY, 24f, 13, false, action2, rightAligned: true);
                right -= w2 + 5f;
            }

            if (!string.IsNullOrEmpty(chip1) && action1 != null)
            {
                CreateSettingsChip(chip1!, right, _settingsY, 24f, 13, false, action1, rightAligned: true);
            }

            _settingsY += 28f;
            _settingsCx = 0f;
        }

        private float CreateSettingsChip(string text, float x, float y, float height, int fontSize, bool selected, Action onClick, bool rightAligned = false)
        {
            var label = CreateText(_settingsContent!, "SettingsChipText", fontSize, selected ? GoldColor : ChipFgColor, FontStyle.Bold, TextAnchor.MiddleCenter);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.text = text;
            var width = label.preferredWidth + (fontSize >= 14 ? 24f : 20f);
            if (rightAligned)
            {
                x -= width;
            }

            var go = new GameObject("SettingsChip");
            var image = go.AddComponent<Image>();
            image.sprite = RoundedSprite();
            image.type = Image.Type.Sliced;
            var normal = selected ? PrimaryChipBg : ChipBgColor;
            var hover = selected ? PrimaryChipHover : SettingsChipHover;
            image.color = normal;
            image.raycastTarget = false;
            var rect = image.rectTransform;
            rect.SetParent(_settingsContent!, false);
            TopLeft(rect, x, y, width, height);
            _settingsObjects.Add(go);

            var textRect = label.rectTransform;
            textRect.SetParent(rect, false);
            StretchFill(textRect);
            _settingsObjects.Add(label.gameObject);

            _settingsButtons.Add(new SettingsButton
            {
                Rect = rect,
                Background = image,
                Normal = normal,
                Hover = hover,
                OnClick = onClick,
            });
            return width;
        }

        private void SettingsFlowChips(IReadOnlyList<string> presets, string current, Action<string> onPick)
        {
            _settingsCx = 0f;
            var hasCurrent = false;
            foreach (var preset in presets)
            {
                if (StudySettingsOptions.SameValue(preset, current))
                {
                    hasCurrent = true;
                    break;
                }
            }

            if (!hasCurrent && !string.IsNullOrWhiteSpace(current))
            {
                FlowSettingsChip(current, true, () => onPick(current));
            }

            foreach (var preset in presets)
            {
                var label = preset;
                FlowSettingsChip(label, StudySettingsOptions.SameValue(label, current), () => onPick(label));
            }

            EndSettingsFlow();
        }

        private void FlowSettingsChip(string label, bool selected, Action onClick)
        {
            var width = MeasureWidth(label, 14, FontStyle.Bold) + 24f;
            if (_settingsCx > 0f && _settingsCx + width > _settingsContentWidth)
            {
                _settingsCx = 0f;
                _settingsY += SettingsRowH;
            }

            CreateSettingsChip(label, _settingsCx, _settingsY, SettingsChipHeight, 14, selected, onClick);
            _settingsCx += width + SettingsChipGap;
        }

        private void EndSettingsFlow()
        {
            if (_settingsCx > 0f)
            {
                _settingsY += SettingsRowH;
                _settingsCx = 0f;
            }

            _settingsY += 8f;
        }

        private void SettingsValueLine(string text, Color color)
        {
            var lines = WrapLines(text, 14, _settingsContentWidth, FontStyle.Normal);
            const float lineH = 19f;
            var height = lines.Count * lineH;
            var label = CreateText(_settingsContent!, "SettingsValue", 14, color, FontStyle.Normal, TextAnchor.UpperLeft);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.text = string.Join("\n", lines);
            TopLeft(label.rectTransform, 0f, _settingsY, _settingsContentWidth, height + 2f);
            _settingsObjects.Add(label.gameObject);
            _settingsY += height + 4f;
        }

        // ------------------------------------------------------------------ on-screen editor

        private static string SettingsFieldTitle(SettingsField field)
        {
            switch (field)
            {
                case SettingsField.TargetLanguage: return "Edit explanation language";
                case SettingsField.LearnLanguage: return "Edit language being learned";
                case SettingsField.Model: return "Edit OpenAI-compatible model";
                case SettingsField.BaseUrl: return "Edit endpoint (base URL)";
                case SettingsField.ApiKey: return "Edit API key";
                case SettingsField.AnkiConnectUrl: return "Edit AnkiConnect URL";
                default: return "Edit";
            }
        }

        private void StartSettingsEdit(SettingsField field)
        {
            if (Settings == null)
            {
                return;
            }

            var settings = Settings;
            _editingField = field;
            _editShift = false;
            switch (field)
            {
                case SettingsField.TargetLanguage: _editBuffer = settings.TargetLanguage; break;
                case SettingsField.LearnLanguage: _editBuffer = settings.LearnLanguage; break;
                case SettingsField.Model: _editBuffer = settings.Model; break;
                case SettingsField.BaseUrl: _editBuffer = settings.BaseUrl; break;
                case SettingsField.ApiKey: _editBuffer = settings.ApiKey; break;
                case SettingsField.AnkiConnectUrl: _editBuffer = settings.AnkiConnectUrl; break;
                default: _editBuffer = string.Empty; break;
            }

            _settingsDirty = true;
        }

        private void BuildSettingsEditor(SettingsController settings)
        {
            _settingsEditableButtonStart = _settingsButtons.Count;

            const float boxPad = 16f;
            const float keyGap = 5f;
            const float keyH = 28f;
            var boxW = Mathf.Min(_settingsPanelWidth - 28f, 720f);
            var innerW = boxW - (boxPad * 2f);
            _settingsEditorInnerWidth = innerW;
            var rows = KeyboardRows.Length;
            var boxH = 12f + 20f + 32f + 10f + (rows * (keyH + keyGap)) + 8f;
            var boxX = (_settingsPanelWidth - boxW) * 0.5f;
            var boxY = _settingsPanelHeight - 14f - boxH;

            var boxGo = new GameObject("SettingsEditor");
            var box = boxGo.AddComponent<Image>();
            box.sprite = RoundedSprite();
            box.type = Image.Type.Sliced;
            box.color = new Color(0.075f, 0.085f, 0.105f, 0.99f);
            box.raycastTarget = false;
            var boxRect = box.rectTransform;
            boxRect.SetParent(_settingsPanel!, false);
            TopLeft(boxRect, boxX, boxY, boxW, boxH);
            _settingsObjects.Add(boxGo);

            var title = CreateText(boxRect, "EditorTitle", 15, GoldColor, FontStyle.Bold, TextAnchor.UpperLeft);
            title.horizontalOverflow = HorizontalWrapMode.Overflow;
            title.text = SettingsFieldTitle(_editingField);
            TopLeft(title.rectTransform, boxPad, 12f, innerW, 20f);
            _settingsObjects.Add(title.gameObject);

            var fieldBgGo = new GameObject("EditorFieldBg");
            var fieldBg = fieldBgGo.AddComponent<Image>();
            fieldBg.sprite = RoundedSprite();
            fieldBg.type = Image.Type.Sliced;
            fieldBg.color = new Color(0.12f, 0.14f, 0.18f, 1f);
            fieldBg.raycastTarget = false;
            var fieldBgRect = fieldBg.rectTransform;
            fieldBgRect.SetParent(boxRect, false);
            TopLeft(fieldBgRect, boxPad, 36f, innerW, 28f);
            _settingsObjects.Add(fieldBgGo);

            var value = CreateText(boxRect, "EditorValue", 16, BodyTextColor, FontStyle.Normal, TextAnchor.MiddleLeft);
            value.horizontalOverflow = HorizontalWrapMode.Overflow;
            value.text = SettingsEditorDisplayText();
            TopLeft(value.rectTransform, boxPad + 8f, 36f, innerW - 16f, 28f);
            _settingsObjects.Add(value.gameObject);

            var y = 36f + 28f + 10f;
            foreach (var row in KeyboardRows)
            {
                var totalWeight = 0f;
                foreach (var key in row)
                {
                    totalWeight += key.Weight;
                }

                var usable = innerW - (keyGap * (row.Length - 1));
                var x = boxPad;
                foreach (var key in row)
                {
                    var w = usable * (key.Weight / totalWeight);
                    CreateEditorKey(boxRect, key, x, y, w, keyH);
                    x += w + keyGap;
                }

                y += keyH + keyGap;
            }
        }

        private void CreateEditorKey(RectTransform box, SettingsKey key, float x, float y, float width, float height)
        {
            var isCommand = key.Action != "char";
            var selected = key.Action == "shift" && _editShift;
            var label = CreateText(box, "EditorKey", 14, selected ? GoldColor : (isCommand ? ChipFgColor : BodyTextColor), FontStyle.Bold, TextAnchor.MiddleCenter);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.text = key.Label;

            var go = new GameObject("EditorKeyBg");
            var image = go.AddComponent<Image>();
            image.sprite = RoundedSprite();
            image.type = Image.Type.Sliced;
            var normal = selected ? PrimaryChipBg : (isCommand ? new Color(0.15f, 0.17f, 0.21f, 1f) : new Color(0.12f, 0.135f, 0.165f, 1f));
            var hover = selected ? PrimaryChipHover : new Color(0.24f, 0.27f, 0.33f, 1f);
            image.color = normal;
            image.raycastTarget = false;
            var rect = image.rectTransform;
            rect.SetParent(box, false);
            TopLeft(rect, x, y, width, height);
            _settingsObjects.Add(go);

            var textRect = label.rectTransform;
            textRect.SetParent(rect, false);
            StretchFill(textRect);
            _settingsObjects.Add(label.gameObject);

            _settingsButtons.Add(new SettingsButton
            {
                Rect = rect,
                Background = image,
                Normal = normal,
                Hover = hover,
                OnClick = () => OnSettingsKey(key),
            });
        }

        private void OnSettingsKey(SettingsKey key)
        {
            switch (key.Action)
            {
                case "shift":
                    _editShift = !_editShift;
                    break;
                case "cancel":
                    _editingField = SettingsField.None;
                    _editBuffer = string.Empty;
                    _editShift = false;
                    break;
                case "del":
                    if (_editBuffer.Length > 0)
                    {
                        _editBuffer = _editBuffer.Substring(0, _editBuffer.Length - 1);
                    }

                    break;
                case "clear":
                    _editBuffer = string.Empty;
                    break;
                case "paste":
                    AppendSettingsEditText(SafeClipboardText());
                    break;
                case "space":
                    AppendSettingsEditText(" ");
                    break;
                case "done":
                    CommitSettingsEdit();
                    break;
                default:
                    var c = key.Value;
                    if (c.Length == 1 && c[0] >= 'a' && c[0] <= 'z' && _editShift)
                    {
                        c = c.ToUpperInvariant();
                        _editShift = false;
                    }

                    AppendSettingsEditText(c);
                    break;
            }

            _settingsDirty = true;
        }

        private void AppendSettingsEditText(string? text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            var clean = text!.Replace("\r", string.Empty).Replace("\n", string.Empty).Replace("\t", string.Empty);
            var remaining = SettingsTextMaxLength - _editBuffer.Length;
            if (remaining <= 0)
            {
                return;
            }

            if (clean.Length > remaining)
            {
                clean = clean.Substring(0, remaining);
            }

            _editBuffer += clean;
        }

        private static string SafeClipboardText()
        {
            try
            {
                return GUIUtility.systemCopyBuffer ?? string.Empty;
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        private string SettingsEditorDisplayText()
        {
            var masked = _editingField == SettingsField.ApiKey;
            var shown = masked ? new string('*', _editBuffer.Length) : _editBuffer;
            shown += "_";
            var maxW = Mathf.Max(40f, _settingsEditorInnerWidth - 16f);
            if (MeasureWidth(shown, 16, FontStyle.Normal) <= maxW)
            {
                return shown;
            }

            var start = 0;
            while (start < shown.Length && MeasureWidth("…" + shown.Substring(start), 16, FontStyle.Normal) > maxW)
            {
                start++;
            }

            return "…" + shown.Substring(Mathf.Min(start, shown.Length));
        }

        private void CommitSettingsEdit()
        {
            var field = _editingField;
            var value = _editBuffer.Trim();
            _editingField = SettingsField.None;
            _editBuffer = string.Empty;
            _editShift = false;
            if (Settings == null)
            {
                return;
            }

            var settings = Settings;
            switch (field)
            {
                case SettingsField.TargetLanguage:
                    if (value.Length > 0) settings.SetTargetLanguage(value);
                    break;
                case SettingsField.LearnLanguage:
                    if (value.Length > 0) settings.SetLearnLanguage(value);
                    break;
                case SettingsField.Model:
                    if (value.Length > 0) settings.SetModel(value);
                    break;
                case SettingsField.BaseUrl:
                    if (value.Length > 0) settings.SetBaseUrl(value);
                    break;
                case SettingsField.ApiKey:
                    settings.SetApiKey(value);
                    break;
                case SettingsField.AnkiConnectUrl:
                    settings.SetAnkiConnectUrl(value);
                    break;
            }

            OnSettingsApplied();
        }
    }
}
