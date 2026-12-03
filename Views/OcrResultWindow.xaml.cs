using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CryoUtils.Services;
using Microsoft.Win32;

namespace CryoUtils.Views
{
    public partial class OcrResultWindow : Window
    {
        private const int MaxColorSwatches = 16;
        private bool _suppressTextChange;
        private string? _filePath;
        private BitmapSource? _sourceBitmap;
        private IReadOnlyList<OcrStyledLine>? _styledLines;
        private string _plainCapturedText = "";
        private string _markdownCapturedText = "";
        private int _ocrRunVersion;
        private bool _isClosed;

        public OcrResultWindow(
            string text,
            BitmapSource? sourceBitmap = null,
            string? activeLanguageTag = null,
            IReadOnlyList<OcrStyledLine>? styledLines = null,
            string? markdownText = null)
        {
            InitializeComponent();
            FlowDirection = LocalizationService.Instance.FlowDirection;
            DataObject.AddCopyingHandler(TxtResult, OnTxtResultCopying);
            _styledLines = styledLines;
            _plainCapturedText = text ?? "";
            _markdownCapturedText = markdownText ?? "";

            if (sourceBitmap != null)
            {
                if (!sourceBitmap.IsFrozen && sourceBitmap.CanFreeze)
                {
                    sourceBitmap.Freeze();
                }
                _sourceBitmap = sourceBitmap;
                PopulateOcrLanguages(SettingsService.Instance.Current.OcrLanguageTag, activeLanguageTag);
                CmbOcrLanguage.Visibility = Visibility.Visible;
            }
            LoadText(text ?? "", null);
            Closed += (_, _) =>
            {
                _isClosed = true;
                _sourceBitmap = null;
                _styledLines = null;
            };
            Loaded += (_, _) =>
            {
                Activate();
                FitTextHeight();
                TxtResult.Focus();
            };
        }

        private void LoadText(string text, string? path)
        {
            _suppressTextChange = true;
            try
            {
                _filePath = path;
                string content = text ?? "";
                SetEditorText(content);

                bool code = TextAnalysisService.LooksLikeCode(content, path);
                string ext = string.IsNullOrWhiteSpace(path) ? "" : Path.GetExtension(path);
                bool isMdFile = string.Equals(ext, ".md", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(ext, ".markdown", StringComparison.OrdinalIgnoreCase);
                bool hasStyled = _styledLines is { Count: > 0 };
                ChkCodeMode.IsChecked = code;
                ChkMarkdown.IsChecked = isMdFile;
                ChkColors.IsChecked = hasStyled && !code && SettingsService.Instance.Current.OcrShowColors;
                ChkColors.IsEnabled = hasStyled || code || isMdFile || _sourceBitmap != null;
                ChkWrap.IsChecked = !code;
                ChkRtl.IsChecked = !code && ContainsRtl(content);

                if (string.IsNullOrWhiteSpace(path))
                {
                    TxtSource.Text = LocalizationService.Get("Ocr_FromSelection");
                    TxtSource.ToolTip = null;
                    TxtSource.FlowDirection = LocalizationService.Instance.FlowDirection;
                }
                else
                {
                    TxtSource.Text = Path.GetFileName(path);
                    TxtSource.ToolTip = path;
                    TxtSource.FlowDirection = FlowDirection.LeftToRight;
                }
            }
            finally
            {
                _suppressTextChange = false;
            }

            ApplyTextStyle();
            UpdateTextDetails();
            FitTextHeight();
        }

        private void ApplyTextStyle()
        {
            bool code = ChkCodeMode.IsChecked == true;
            bool wrap = ChkWrap.IsChecked != false;
            TxtResult.FontFamily = (FontFamily)FindResource(code ? "CryoMono" : "SegoeUIVariableText");
            TxtResult.Document.PageWidth = wrap ? double.NaN : 10000;
            TxtResult.HorizontalScrollBarVisibility = wrap
                ? ScrollBarVisibility.Disabled
                : ScrollBarVisibility.Auto;

            bool rtl = !code && ChkRtl.IsChecked == true;
            TxtResult.FlowDirection = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            TxtResult.Document.TextAlignment = rtl ? TextAlignment.Right : TextAlignment.Left;
            ApplyCodeHighlighting();
        }

        private string GetEditorText()
        {
            var range = new TextRange(TxtResult.Document.ContentStart, TxtResult.Document.ContentEnd);
            string text = range.Text.Replace("\r\n", "\n").Replace('\r', '\n');
            return text.EndsWith('\n') ? text[..^1] : text;
        }

        private void SetEditorText(string? text)
        {
            bool previous = _suppressTextChange;
            _suppressTextChange = true;
            try
            {
                TxtResult.Document.Blocks.Clear();
                string value = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
                foreach (string line in value.Split('\n'))
                {
                    TxtResult.Document.Blocks.Add(new Paragraph(new Run(line))
                    {
                        Margin = new Thickness(0)
                    });
                }
            }
            finally
            {
                _suppressTextChange = previous;
            }
        }

        private void ApplyCodeHighlighting()
        {
            bool previous = _suppressTextChange;
            int caretOffset = GetTextOffset(TxtResult.CaretPosition);
            int selectionStartOffset = GetTextOffset(TxtResult.Selection.Start);
            int selectionEndOffset = GetTextOffset(TxtResult.Selection.End);
            bool hasSelection = !TxtResult.Selection.IsEmpty;
            _suppressTextChange = true;
            try
            {
                string text = GetEditorText();
                bool showColors = ChkColors.IsChecked == true;

                using (TxtResult.DeclareChangeBlock())
                {
                    if (ChkCodeMode.IsChecked == true)
                    {
                        RebuildCodeDocument(text);
                    }
                    else if (ChkMarkdown.IsChecked == true)
                    {
                        RebuildMarkdownDocument(text);
                    }
                    else if (showColors && _styledLines is { Count: > 0 } styledLines)
                    {
                        RebuildColoredDocument(text, styledLines);
                    }
                    else
                    {
                        SetEditorText(text);
                    }
                }
            }
            finally
            {
                var caret = GetTextPosition(caretOffset);
                if (caret != null)
                {
                    TxtResult.CaretPosition = caret;
                }

                if (hasSelection)
                {
                    var selectionStart = GetTextPosition(selectionStartOffset);
                    var selectionEnd = GetTextPosition(selectionEndOffset);
                    if (selectionStart != null && selectionEnd != null)
                    {
                        TxtResult.Selection.Select(selectionStart, selectionEnd);
                    }
                }

                _suppressTextChange = previous;
            }
        }

        private int GetTextOffset(TextPointer pointer)
        {
            var range = new TextRange(TxtResult.Document.ContentStart, pointer);
            return range.Text.Replace("\r\n", "\n").Replace('\r', '\n').Length;
        }

        private TextPointer? GetTextPosition(int offset)
        {
            int index = 0;
            foreach (Block block in TxtResult.Document.Blocks)
            {
                if (block is not Paragraph p)
                {
                    continue;
                }

                foreach (Inline inline in p.Inlines)
                {
                    if (inline is Run run)
                    {
                        int len = run.Text.Length;
                        if (offset <= index + len)
                        {
                            return run.ContentStart.GetPositionAtOffset(offset - index, LogicalDirection.Forward);
                        }
                        index += len;
                    }
                }

                // Account for newline between paragraphs.
                index++;
                if (offset <= index)
                {
                    return p.ContentEnd;
                }
            }

            return TxtResult.Document.ContentEnd;
        }

        private void RebuildCodeDocument(string text)
        {
            var tokens = TextAnalysisService.FindCodeTokens(text);
            var spans = new List<(int Start, int Length, Brush? Fg, Brush? Bg, FontWeight? Weight, FontFamily? Font)>(tokens.Count);
            foreach (var token in tokens)
            {
                spans.Add((token.Start, token.Length, GetCodeTokenBrush(token.Kind), null, null, null));
            }
            RebuildDocumentWithSpans(text, spans);
        }

        private void RebuildColoredDocument(string editorText, IReadOnlyList<OcrStyledLine> styledLines)
        {
            bool darkBg = IsDarkBrush(ThemeService.GetBrush("InsetBackgroundBrush"));
            var monoFont = (FontFamily)FindResource("CryoMono");
            var brushCache = new Dictionary<uint, SolidColorBrush>();

            SolidColorBrush GetBrush(Color c)
            {
                uint key = ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
                if (!brushCache.TryGetValue(key, out var b))
                {
                    b = new SolidColorBrush(c);
                    b.Freeze();
                    brushCache[key] = b;
                }
                return b;
            }

            TxtResult.Document.Blocks.Clear();
            string[] editorLines = editorText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int l = 0; l < editorLines.Length; l++)
            {
                string lineStr = editorLines[l];
                var p = new Paragraph { Margin = new Thickness(0) };

                if (l < styledLines.Count && lineStr.Length > 0)
                {
                    var styledLine = styledLines[l];
                    int searchFrom = 0;
                    foreach (var word in styledLine.Words)
                    {
                        if (string.IsNullOrEmpty(word.Text))
                        {
                            continue;
                        }

                        int idx = lineStr.IndexOf(word.Text, searchFrom, StringComparison.Ordinal);
                        if (idx < 0)
                        {
                            continue;
                        }

                        if (idx > searchFrom)
                        {
                            p.Inlines.Add(new Run(lineStr.Substring(searchFrom, idx - searchFrom)));
                        }

                        var run = new Run(word.Text)
                        {
                            Foreground = GetBrush(EnsureReadableColor(word.Foreground, darkBg))
                        };
                        if (word.IsBold)
                        {
                            run.FontWeight = FontWeights.SemiBold;
                        }
                        if (word.BackgroundPill is Color pill)
                        {
                            byte pr = pill.R, pg = pill.G, pb = pill.B;
                            if (darkBg && (pr * 0.299 + pg * 0.587 + pb * 0.114) < 75.0)
                            {
                                pr = (byte)Math.Min(255, pr + 16);
                                pg = (byte)Math.Min(255, pg + 16);
                                pb = (byte)Math.Min(255, pb + 18);
                            }
                            run.Background = GetBrush(Color.FromArgb(155, pr, pg, pb));
                            run.FontFamily = monoFont;
                        }
                        p.Inlines.Add(run);
                        searchFrom = idx + word.Text.Length;
                    }

                    if (searchFrom < lineStr.Length)
                    {
                        p.Inlines.Add(new Run(lineStr[searchFrom..]));
                    }
                }
                else
                {
                    p.Inlines.Add(new Run(lineStr));
                }

                TxtResult.Document.Blocks.Add(p);
            }
        }

        private void RebuildMarkdownDocument(string text)
        {
            var monoFont = (FontFamily)FindResource("CryoMono");
            var pillBrush = new SolidColorBrush(Color.FromArgb(85, 90, 98, 110));
            pillBrush.Freeze();
            var accentText = ThemeService.GetBrush("AccentTextBrush");
            var accent = ThemeService.GetBrush("AccentBrush");
            var warning = ThemeService.GetBrush("WarningTextBrush");

            var spans = new List<(int Start, int Length, Brush? Fg, Brush? Bg, FontWeight? Weight, FontFamily? Font)>();
            foreach (Match m in Regex.Matches(text, @"`[^`\n]+`"))
                spans.Add((m.Index, m.Length, warning, pillBrush, null, monoFont));
            foreach (Match m in Regex.Matches(text, @"\[[^\]]+\]\([^)]+\)"))
                spans.Add((m.Index, m.Length, accent, null, null, null));
            foreach (Match m in Regex.Matches(text, @"\*\*[^*\n]+\*\*"))
                spans.Add((m.Index, m.Length, null, null, FontWeights.SemiBold, null));
            foreach (Match m in Regex.Matches(text, @"(?m)^#{1,6}\s+.*$"))
                spans.Add((m.Index, m.Length, accentText, null, FontWeights.SemiBold, null));
            foreach (Match m in Regex.Matches(text, @"(?m)^\s*[-*+]\s+"))
                spans.Add((m.Index, m.Length, accentText, null, FontWeights.SemiBold, null));

            RebuildDocumentWithSpans(text, spans);
        }

        private void RebuildDocumentWithSpans(
            string text,
            List<(int Start, int Length, Brush? Fg, Brush? Bg, FontWeight? Weight, FontFamily? Font)> spans)
        {
            spans.Sort((a, b) => a.Start.CompareTo(b.Start));
            TxtResult.Document.Blocks.Clear();
            string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');

            int lineStart = 0;
            int spanIdx = 0;
            string[] lines = normalized.Split('\n');
            foreach (string line in lines)
            {
                int lineEnd = lineStart + line.Length;
                var p = new Paragraph { Margin = new Thickness(0) };
                int pos = lineStart;

                while (spanIdx < spans.Count && spans[spanIdx].Start + spans[spanIdx].Length <= lineStart)
                {
                    spanIdx++;
                }

                int curSpan = spanIdx;
                while (curSpan < spans.Count && spans[curSpan].Start < lineEnd)
                {
                    var s = spans[curSpan];
                    if (s.Start >= pos)
                    {
                        if (s.Start > pos)
                        {
                            p.Inlines.Add(new Run(normalized.Substring(pos, s.Start - pos)));
                        }

                        int segEnd = Math.Min(lineEnd, s.Start + s.Length);
                        var run = new Run(normalized.Substring(s.Start, segEnd - s.Start));
                        if (s.Fg != null) run.Foreground = s.Fg;
                        if (s.Bg != null) run.Background = s.Bg;
                        if (s.Weight.HasValue) run.FontWeight = s.Weight.Value;
                        if (s.Font != null) run.FontFamily = s.Font;
                        p.Inlines.Add(run);
                        pos = segEnd;
                    }
                    curSpan++;
                }

                if (pos < lineEnd)
                {
                    p.Inlines.Add(new Run(normalized.Substring(pos, lineEnd - pos)));
                }
                else if (line.Length == 0)
                {
                    p.Inlines.Add(new Run(""));
                }

                TxtResult.Document.Blocks.Add(p);
                lineStart = lineEnd + 1;
            }
        }

        private static bool IsDarkBrush(Brush brush)
        {
            if (brush is SolidColorBrush solid)
            {
                var c = solid.Color;
                return (c.R * 0.299 + c.G * 0.587 + c.B * 0.114) < 128.0;
            }
            return true;
        }

        private static Color EnsureReadableColor(Color fg, bool darkBackground)
        {
            double lum = fg.R * 0.299 + fg.G * 0.587 + fg.B * 0.114;
            if (darkBackground && lum < 96.0)
            {
                double boost = (175.0 - lum) / Math.Max(1.0, 255.0 - lum);
                return Color.FromRgb(
                    (byte)Math.Clamp(fg.R + (255 - fg.R) * boost, 0, 255),
                    (byte)Math.Clamp(fg.G + (255 - fg.G) * boost, 0, 255),
                    (byte)Math.Clamp(fg.B + (255 - fg.B) * boost, 0, 255));
            }

            if (!darkBackground && lum > 165.0)
            {
                double scale = 95.0 / Math.Max(1.0, lum);
                return Color.FromRgb(
                    (byte)Math.Clamp(fg.R * scale, 0, 255),
                    (byte)Math.Clamp(fg.G * scale, 0, 255),
                    (byte)Math.Clamp(fg.B * scale, 0, 255));
            }

            return fg;
        }

        private static void OnTxtResultCopying(object sender, DataObjectCopyingEventArgs e)
        {
            if (sender is RichTextBox rtb && !rtb.Selection.IsEmpty)
            {
                string plain = rtb.Selection.Text.Replace("\r\n", "\n").Replace('\r', '\n');
                try
                {
                    Clipboard.SetText(plain);
                    e.CancelCommand();
                    e.Handled = true;
                }
                catch
                {
                }
            }
        }

        private async void ChkMarkdown_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressTextChange)
            {
                return;
            }

            bool md = ChkMarkdown.IsChecked == true;
            if (md && string.IsNullOrEmpty(_markdownCapturedText) && _sourceBitmap != null && !_isClosed)
            {
                await EnsureVisualMetadataAsync();
                if (_isClosed || ChkMarkdown.IsChecked != true)
                {
                    return;
                }
            }

            _suppressTextChange = true;
            try
            {
                if (md)
                {
                    ChkCodeMode.IsChecked = false;
                    if (!string.IsNullOrEmpty(_markdownCapturedText) &&
                        string.Equals(GetEditorText(), _plainCapturedText, StringComparison.Ordinal))
                    {
                        SetEditorText(_markdownCapturedText);
                    }
                }
                else if (!string.IsNullOrEmpty(_plainCapturedText) &&
                         string.Equals(GetEditorText(), _markdownCapturedText, StringComparison.Ordinal))
                {
                    SetEditorText(_plainCapturedText);
                }
            }
            finally
            {
                _suppressTextChange = false;
            }

            ApplyTextStyle();
            UpdateTextDetails();
            FitTextHeight();
        }

        private async void ChkColors_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressTextChange)
            {
                return;
            }

            bool enabled = ChkColors.IsChecked == true;
            SettingsService.Instance.Current.OcrShowColors = enabled;
            SettingsService.Instance.SaveWithoutNotification();

            if (enabled && _styledLines == null && _sourceBitmap != null && !_isClosed)
            {
                await EnsureVisualMetadataAsync();
                if (_isClosed)
                {
                    return;
                }
            }

            ApplyTextStyle();
        }

        private async System.Threading.Tasks.Task EnsureVisualMetadataAsync()
        {
            if (_sourceBitmap == null || _isClosed)
            {
                return;
            }

            string selectedTag = (CmbOcrLanguage.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
            int runVersion = ++_ocrRunVersion;
            TxtMeta.Text = LocalizationService.Get("Capture_OcrRunning");
            try
            {
                var result = await OcrService.RecognizeDetailedAsync(
                    _sourceBitmap,
                    selectedTag,
                    includeVisualMetadata: SettingsService.Instance.Current.OcrShowColors);
                if (_isClosed || runVersion != _ocrRunVersion)
                {
                    return;
                }

                _styledLines = result.StyledLines;
                if (!string.IsNullOrWhiteSpace(result.Text))
                {
                    _plainCapturedText = result.Text;
                }
                _markdownCapturedText = result.MarkdownText ?? "";
            }
            catch
            {
            }
            finally
            {
                if (!_isClosed)
                {
                    UpdateTextDetails();
                }
            }
        }
        private static Brush GetCodeTokenBrush(CodeTokenKind kind)
        {
            return kind switch
            {
                CodeTokenKind.Keyword => ThemeService.GetBrush("AccentTextBrush"),
                CodeTokenKind.String => ThemeService.GetBrush("SuccessTextBrush"),
                CodeTokenKind.Number => ThemeService.GetBrush("WarningTextBrush"),
                CodeTokenKind.Comment => ThemeService.GetBrush("TextMutedBrush"),
                CodeTokenKind.Function => ThemeService.GetBrush("AccentBrush"),
                _ => ThemeService.GetBrush("TextPrimaryBrush")
            };
        }

        private void UpdateTextDetails()
        {
            string text = GetEditorText();
            int lines = text.Length == 0 ? 0 : text.Count(character => character == '\n') + 1;
            TxtMeta.Text = lines == 1
                ? LocalizationService.Format("Ocr_MetaLine", text.Length)
                : LocalizationService.Format("Ocr_MetaLines", lines, text.Length);

            ColorSwatchesPanel.Children.Clear();
            var colors = TextAnalysisService.FindColorCodes(text);
            ColorPanel.Visibility = colors.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            foreach (var color in colors.Take(MaxColorSwatches))
            {
                ColorSwatchesPanel.Children.Add(CreateColorButton(color));
            }
        }

        private Button CreateColorButton(TextColorCode color)
        {
            var swatch = new Border
            {
                Width = 14,
                Height = 14,
                CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(color.Color),
                BorderThickness = new Thickness(1),
                BorderBrush = ThemeService.GetBrush("BorderStrongBrush"),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var label = new TextBlock
            {
                Text = color.Text,
                FontFamily = (FontFamily)FindResource("CryoMono"),
                FontSize = 10.5,
                Foreground = ThemeService.GetBrush("TextSecondaryBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                FlowDirection = FlowDirection.LeftToRight
            };
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(swatch);
            content.Children.Add(label);

            var button = new Button
            {
                Style = (Style)FindResource("SecondaryButton"),
                Content = content,
                Padding = new Thickness(6, 3, 7, 3),
                Margin = new Thickness(0, 0, 6, 6),
                ToolTip = color.Text
            };
            AutomationProperties.SetName(button, color.Text);
            button.Click += (_, _) =>
            {
                try
                {
                    Clipboard.SetText(color.Text);
                    (Application.Current as App)?.ShowToast(
                        LocalizationService.Format("Color_Copied", color.Text));
                }
                catch
                {
                }
            };
            return button;
        }

        private void FitTextHeight()
        {
            string text = GetEditorText();
            bool noWrap = ChkWrap.IsChecked == false;
            int visualLines;

            if (noWrap)
            {
                visualLines = Math.Max(1, text.Split('\n').Length);
            }
            else
            {
                double contentWidth = Math.Max(280, Width - 76);
                int charsPerLine = Math.Max(16, (int)(contentWidth / (TxtResult.FontSize * 0.56)));
                visualLines = 0;
                foreach (string line in text.Split('\n'))
                {
                    string clean = line.TrimEnd('\r');
                    visualLines += Math.Max(1, (int)Math.Ceiling(clean.Length / (double)charsPerLine));
                }
                visualLines = Math.Max(1, visualLines);
            }

            double lineHeight = TxtResult.FontSize * (ChkCodeMode.IsChecked == true ? 1.6 : 1.7);
            double horizontalScrollBar = noWrap ? SystemParameters.HorizontalScrollBarHeight : 0;
            TxtResult.Height = Math.Clamp(
                visualLines * lineHeight + 28 + horizontalScrollBar,
                72,
                360);
        }

        private static bool ContainsRtl(string? text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            foreach (char character in text)
            {
                if (OcrService.IsRtlScriptChar(character))
                {
                    return true;
                }
            }

            return false;
        }

        private void PopulateOcrLanguages(string? configuredTag, string? detectedTag)
        {
            bool previous = _suppressTextChange;
            _suppressTextChange = true;
            try
            {
                CmbOcrLanguage.Items.Clear();
                string autoLabel = string.IsNullOrWhiteSpace(configuredTag) && !string.IsNullOrWhiteSpace(detectedTag)
                    ? $"{LocalizationService.Get("Ocr_LanguageAutoShort")} ({detectedTag})"
                    : LocalizationService.Get("Ocr_LanguageAutoShort");
                CmbOcrLanguage.Items.Add(new ComboBoxItem { Content = autoLabel, Tag = "" });

                foreach (var lang in OcrService.GetAvailableLanguages())
                {
                    CmbOcrLanguage.Items.Add(new ComboBoxItem { Content = lang.DisplayName, Tag = lang.Tag });
                }

                string target = configuredTag ?? "";
                int selectedIndex = 0;
                for (int i = 0; i < CmbOcrLanguage.Items.Count; i++)
                {
                    if (CmbOcrLanguage.Items[i] is ComboBoxItem item &&
                        string.Equals(item.Tag as string, target, StringComparison.OrdinalIgnoreCase))
                    {
                        selectedIndex = i;
                        break;
                    }
                }
                CmbOcrLanguage.SelectedIndex = selectedIndex;
            }
            catch
            {
            }
            finally
            {
                _suppressTextChange = previous;
            }
        }

        private async void CmbOcrLanguage_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressTextChange || _sourceBitmap == null || _isClosed)
            {
                return;
            }

            string selectedTag = (CmbOcrLanguage.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
            int runVersion = ++_ocrRunVersion;
            TxtMeta.Text = LocalizationService.Get("Capture_OcrRunning");

            try
            {
                var result = await OcrService.RecognizeDetailedAsync(
                    _sourceBitmap,
                    selectedTag,
                    includeVisualMetadata: SettingsService.Instance.Current.OcrShowColors);
                if (_isClosed || runVersion != _ocrRunVersion)
                {
                    return;
                }

                if (string.IsNullOrWhiteSpace(result.Text))
                {
                    (Application.Current as App)?.ShowToast(LocalizationService.Get("Capture_OcrEmpty"));
                    UpdateTextDetails();
                    return;
                }

                _styledLines = result.StyledLines;
                _plainCapturedText = result.Text;
                _markdownCapturedText = result.MarkdownText ?? "";
                LoadText(result.Text, _filePath);
            }
            catch (Exception ex)
            {
                if (!_isClosed && runVersion == _ocrRunVersion)
                {
                    UpdateTextDetails();
                    (Application.Current as App)?.ShowToast(LocalizationService.Format("Error_Body", ex.Message));
                }
            }
        }

        private void ChkRtl_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressTextChange)
            {
                return;
            }

            ApplyTextStyle();
            FitTextHeight();
        }

        private void ChkCodeMode_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressTextChange)
            {
                return;
            }

            if (ChkCodeMode.IsChecked == true)
            {
                _suppressTextChange = true;
                ChkMarkdown.IsChecked = false;
                ChkWrap.IsChecked = false;
                _suppressTextChange = false;
            }

            ApplyTextStyle();
            FitTextHeight();
        }

        private void ChkWrap_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressTextChange)
            {
                return;
            }

            ApplyTextStyle();
            FitTextHeight();
        }

        private void TxtResult_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressTextChange || TxtMeta == null || ChkCodeMode == null || ChkWrap == null ||
                ColorSwatchesPanel == null || ColorPanel == null)
            {
                return;
            }

            ApplyTextStyle();
            UpdateTextDetails();
            FitTextHeight();
        }

        private void BtnOpenFile_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = LocalizationService.Get("Common_Open"),
                Filter = LocalizationService.Get("Ocr_FileFilter"),
                CheckFileExists = true
            };
            if (dialog.ShowDialog(this) == true)
            {
                LoadFile(dialog.FileName);
            }
        }

        private void LoadFile(string path)
        {
            try
            {
                string text = File.ReadAllText(path);
                LoadText(text, path);
            }
            catch
            {
                (Application.Current as App)?.ShowToast(LocalizationService.Get("Ocr_OpenFailed"));
            }
        }

        private void BtnSaveFile_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Title = LocalizationService.Get("Common_SaveAs"),
                Filter = LocalizationService.Get("Ocr_FileFilter"),
                DefaultExt = ".txt",
                AddExtension = true,
                FilterIndex = 2,
                FileName = string.IsNullOrWhiteSpace(_filePath)
                    ? "CryoUtils_text.txt"
                    : Path.GetFileName(_filePath)
            };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            try
            {
                File.WriteAllText(dialog.FileName, GetEditorText(), new UTF8Encoding(false));
                _filePath = dialog.FileName;
                TxtSource.Text = Path.GetFileName(dialog.FileName);
                TxtSource.ToolTip = dialog.FileName;
                TxtSource.FlowDirection = FlowDirection.LeftToRight;
                (Application.Current as App)?.ShowToast(LocalizationService.Get("Ocr_Saved"));
            }
            catch
            {
                (Application.Current as App)?.ShowToast(LocalizationService.Get("Common_Error"));
            }
        }

        private void BtnCopy_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(GetEditorText());
                (Application.Current as App)?.ShowToast(LocalizationService.Get("Common_Copied"));
                Close();
            }
            catch
            {
            }
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void Window_PreviewDragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
                ? DragDropEffects.Copy
                : DragDropEffects.None;
            e.Handled = true;
        }

        private void Window_PreviewDrop(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            {
                LoadFile(files[0]);
            }
            e.Handled = true;
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
                return;
            }

            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && e.Key == Key.S)
            {
                BtnSaveFile_Click(this, new RoutedEventArgs());
                e.Handled = true;
                return;
            }

            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && e.Key == Key.O)
            {
                BtnOpenFile_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
        }
    }
}
