using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CryoUtils.Services
{
    public sealed record OcrLanguageOption(string Tag, string DisplayName);
    public sealed record OcrStyledWord(
        string Text,
        Color Foreground,
        Color? BackgroundPill,
        bool IsBold,
        bool IsMonospace);
    public sealed record OcrStyledLine(
        IReadOnlyList<OcrStyledWord> Words,
        bool IsHeading,
        bool IsBullet);
    public sealed record OcrRecognitionResult(
        string Text,
        string LanguageTag,
        IReadOnlyList<OcrStyledLine>? StyledLines = null,
        string? MarkdownText = null);
    public sealed record OcrInstallPackResult(bool Success, bool Cancelled, int ExitCode);

    public static class OcrService
    {
        private static readonly OcrLanguageOption[] KnownWindowsOcrPacks =
        {
            new("es-ES", "Spanish (Spain) — Español"),
            new("es-MX", "Spanish (Mexico) — Español"),
            new("fr-FR", "French (France) — Français"),
            new("fr-CA", "French (Canada) — Français"),
            new("de-DE", "German (Germany) — Deutsch"),
            new("it-IT", "Italian (Italy) — Italiano"),
            new("pt-BR", "Portuguese (Brazil) — Português"),
            new("pt-PT", "Portuguese (Portugal) — Português"),
            new("tr-TR", "Turkish (Turkey) — Türkçe"),
            new("ru-RU", "Russian (Russia) — Русский"),
            new("ja-JP", "Japanese (Japan) — 日本語"),
            new("ko-KR", "Korean (Korea) — 한국어"),
            new("zh-CN", "Chinese (Simplified) — 中文(简体)"),
            new("zh-TW", "Chinese (Traditional) — 中文(繁體)"),
            new("nl-NL", "Dutch (Netherlands) — Nederlands"),
            new("pl-PL", "Polish (Poland) — Polski"),
            new("sv-SE", "Swedish (Sweden) — Svenska"),
            new("el-GR", "Greek (Greece) — Ελληνικά"),
            new("cs-CZ", "Czech (Czechia) — Čeština"),
            new("ro-RO", "Romanian (Romania) — Română"),
            new("hu-HU", "Hungarian (Hungary) — Magyar"),
            new("da-DK", "Danish (Denmark) — Dansk"),
            new("nb-NO", "Norwegian (Norway) — Norsk"),
            new("fi-FI", "Finnish (Finland) — Suomi"),
            new("ar-SA", "Arabic (Saudi Arabia) — العربية"),
            new("en-US", "English (United States)"),
            new("en-GB", "English (United Kingdom)")
        };

        private static readonly Regex LanguageTagRegex =
            new(@"^[A-Za-z]{2,3}(?:-[A-Za-z0-9]{2,8}){1,2}$", RegexOptions.Compiled);

        public static IReadOnlyList<OcrLanguageOption> GetAvailableLanguages()
        {
            var list = new List<OcrLanguageOption>();
            foreach (var item in WinRtBridge.GetAvailableOcrLanguages())
            {
                list.Add(new OcrLanguageOption(item.Tag, item.DisplayName));
            }
            return list;
        }

        public static IReadOnlyList<OcrLanguageOption> GetInstallableLanguages()
        {
            var installed = new HashSet<string>(
                GetAvailableLanguages().Select(l => l.Tag),
                StringComparer.OrdinalIgnoreCase);

            var list = new List<OcrLanguageOption>();
            foreach (var pack in KnownWindowsOcrPacks)
            {
                if (!installed.Contains(pack.Tag))
                {
                    list.Add(pack);
                }
            }
            return list;
        }

        public static Task<OcrInstallPackResult> InstallWindowsOcrPackAsync(string languageTag)
        {
            string tag = (languageTag ?? "").Trim();
            if (!LanguageTagRegex.IsMatch(tag))
            {
                return Task.FromResult(new OcrInstallPackResult(false, false, -1));
            }

            return Task.Run(() =>
            {
                string dismPath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.System),
                    "dism.exe");
                string args = $"/Online /Add-Capability /CapabilityName:Language.OCR~~~{tag}~0.0.1.0";
                bool isAdmin = StartupService.IsRunningAsAdministrator();

                try
                {
                    using var proc = Process.Start(new ProcessStartInfo
                    {
                        FileName = dismPath,
                        Arguments = args,
                        UseShellExecute = !isAdmin,
                        Verb = isAdmin ? "" : "runas",
                        CreateNoWindow = isAdmin,
                        WindowStyle = isAdmin ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Hidden
                    });
                    if (proc == null)
                    {
                        return new OcrInstallPackResult(false, false, -1);
                    }

                    if (!proc.WaitForExit(180000))
                    {
                        try { proc.Kill(); } catch { }
                        return new OcrInstallPackResult(false, false, -1);
                    }

                    bool ok = proc.ExitCode == 0 || proc.ExitCode == 3010;
                    return new OcrInstallPackResult(ok, false, proc.ExitCode);
                }
                catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
                {
                    return new OcrInstallPackResult(false, true, 1223);
                }
                catch
                {
                    return new OcrInstallPackResult(false, false, -1);
                }
            });
        }

        private static readonly System.Text.RegularExpressions.Regex EmailRegex =
            new(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", System.Text.RegularExpressions.RegexOptions.Compiled);

        private static readonly System.Text.RegularExpressions.Regex SecretTokenRegex =
            new(@"(?:sk-[A-Za-z0-9_\-]{12,}|sk_live_[A-Za-z0-9]{12,}|gh[pousr]_[A-Za-z0-9]{12,}|github_pat_[A-Za-z0-9_]{20,}|AIza[0-9A-Za-z\-_]{16,}|AKIA[0-9A-Z]{16}|eyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}(?:\.[A-Za-z0-9_\-]*)?|xox[baprs]-[A-Za-z0-9\-]{10,})", System.Text.RegularExpressions.RegexOptions.Compiled);

        private static readonly System.Text.RegularExpressions.Regex SsnRegex =
            new(@"^\d{3}-\d{2}-\d{4}$", System.Text.RegularExpressions.RegexOptions.Compiled);

        public static async Task<string> RecognizeAsync(BitmapSource bitmap, string? preferredLanguageTag = null)
        {
            var result = await RecognizeDetailedAsync(bitmap, preferredLanguageTag).ConfigureAwait(false);
            return result.Text;
        }

        public static async Task<OcrRecognitionResult> RecognizeDetailedAsync(
            BitmapSource bitmap,
            string? preferredLanguageTag = null,
            bool includeVisualMetadata = false)
        {
            byte[] pixels = PrepareOcrPixels(bitmap, out int width, out int height, out double scale, out int padding);
            string? effectiveTag = preferredLanguageTag ?? SettingsService.Instance.Current.OcrLanguageTag;
            var (bestText, bestWords, bestTag) = await WinRtBridge
                .RecognizeOcrDetailedWithWordsAsync(pixels, width, height, effectiveTag)
                .ConfigureAwait(false);
            double pass1Score = ScoreOcrCandidate(bestText, bestTag);
            bool darkBg = IsDarkBackground(pixels, width, height);

            if (string.IsNullOrWhiteSpace(bestText) || pass1Score < 18.0 || darkBg)
            {
                byte[] normalized = BuildContrastNormalizedPixels(pixels, width, height);
                if (!ReferenceEquals(normalized, pixels))
                {
                    var (altText, altWords, altTag) = await WinRtBridge
                        .RecognizeOcrDetailedWithWordsAsync(normalized, width, height, effectiveTag)
                        .ConfigureAwait(false);
                    double altScore = ScoreOcrCandidate(altText, altTag);
                    if (!string.IsNullOrWhiteSpace(altText) &&
                        (string.IsNullOrWhiteSpace(bestText) || altScore > pass1Score + 0.5))
                    {
                        bestText = altText;
                        bestWords = altWords;
                        bestTag = altTag;
                    }
                }
            }

            if (!includeVisualMetadata || bestWords.Count == 0)
            {
                return new OcrRecognitionResult(bestText, bestTag);
            }

            byte[] origPixels = CopyOriginalBgraPixels(bitmap, out int origW, out int origH);
            double invScale = 1.0 / Math.Max(0.01, scale);
            bool isRtl = IsRtlLanguageTag(bestTag);
            var scaledWords = new List<WinRtBridge.OcrWordBox>(bestWords.Count);
            foreach (var word in bestWords)
            {
                var r = word.Bounds;
                double x = Math.Max(0, (r.X - padding) * invScale);
                double y = Math.Max(0, (r.Y - padding) * invScale);
                scaledWords.Add(new WinRtBridge.OcrWordBox(
                    word.Text,
                    new System.Windows.Rect(x, y, r.Width * invScale, r.Height * invScale),
                    word.LineIndex));
            }

            var styledLines = SampleStyledLines(origPixels, origW, origH, scaledWords, isRtl);
            string markdown = BuildMarkdownFromStyledLines(styledLines);
            return new OcrRecognitionResult(bestText, bestTag, styledLines, markdown);
        }

        internal static async Task<IReadOnlyList<WinRtBridge.OcrWordBox>> RecognizeWordsAsync(
            BitmapSource bitmap,
            string? preferredLanguageTag = null)
        {
            byte[] pixels = PrepareOcrPixels(bitmap, out int width, out int height, out double scale, out int padding);
            string? effectiveTag = preferredLanguageTag ?? SettingsService.Instance.Current.OcrLanguageTag;
            var rawWords = await WinRtBridge.RecognizeOcrWordsAsync(pixels, width, height, effectiveTag).ConfigureAwait(false);
            if (Math.Abs(scale - 1.0) < 0.0001 && padding == 0)
            {
                return rawWords;
            }

            double invScale = 1.0 / scale;
            var scaled = new List<WinRtBridge.OcrWordBox>(rawWords.Count);
            foreach (var word in rawWords)
            {
                var r = word.Bounds;
                double x = Math.Max(0, (r.X - padding) * invScale);
                double y = Math.Max(0, (r.Y - padding) * invScale);
                scaled.Add(new WinRtBridge.OcrWordBox(
                    word.Text,
                    new System.Windows.Rect(x, y, r.Width * invScale, r.Height * invScale)));
            }
            return scaled;
        }

        internal static IReadOnlyList<System.Windows.Rect> FindSensitiveBounds(IReadOnlyList<WinRtBridge.OcrWordBox> words)
        {
            var results = new List<System.Windows.Rect>();
            if (words.Count == 0)
            {
                return results;
            }

            for (int i = 0; i < words.Count; i++)
            {
                string raw = words[i].Text.Trim();
                if (raw.Length == 0)
                {
                    continue;
                }

                string trimmed = raw.Trim(',', ';', '.', ':', '(', ')', '[', ']', '<', '>', '"', '\'');
                if (IsSensitiveSingleToken(trimmed))
                {
                    results.Add(PadSensitiveRect(words[i].Bounds));
                }

                if ((string.Equals(trimmed, "Bearer", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(trimmed, "Token", StringComparison.OrdinalIgnoreCase)) &&
                    i + 1 < words.Count &&
                    SameOcrRow(words[i].Bounds, words[i + 1].Bounds) &&
                    words[i + 1].Text.Trim().Length >= 8)
                {
                    results.Add(PadSensitiveRect(words[i + 1].Bounds));
                }

                if (IsNumericSequenceChunk(raw, out int startDigits))
                {
                    int totalDigits = startDigits;
                    var combined = words[i].Bounds;
                    int endIndex = i;
                    for (int j = i + 1; j < words.Count && j <= i + 4; j++)
                    {
                        if (!SameOcrRow(words[j - 1].Bounds, words[j].Bounds))
                        {
                            break;
                        }
                        double gap = words[j].Bounds.Left - words[j - 1].Bounds.Right;
                        if (gap < -4 || gap > Math.Max(14, words[i].Bounds.Height * 2.5))
                        {
                            break;
                        }
                        if (!IsNumericSequenceChunk(words[j].Text.Trim(), out int moreDigits))
                        {
                            break;
                        }

                        totalDigits += moreDigits;
                        combined.Union(words[j].Bounds);
                        endIndex = j;
                        if (totalDigits >= 10 && totalDigits <= 19)
                        {
                            results.Add(PadSensitiveRect(combined));
                            i = endIndex;
                            break;
                        }
                    }
                }
            }

            return results;
        }

        private static bool SameOcrRow(System.Windows.Rect a, System.Windows.Rect b)
        {
            double tol = Math.Max(6, Math.Max(a.Height, b.Height) * 0.65);
            return Math.Abs((a.Top + a.Height * 0.5) - (b.Top + b.Height * 0.5)) <= tol;
        }

        private static System.Windows.Rect PadSensitiveRect(System.Windows.Rect rect)
        {
            rect.Inflate(3, 2);
            return rect;
        }

        private static bool IsSensitiveSingleToken(string token)
        {
            if (token.Length < 5)
            {
                return false;
            }

            if (EmailRegex.IsMatch(token) || SecretTokenRegex.IsMatch(token) || SsnRegex.IsMatch(token))
            {
                return true;
            }

            if (IsSingleTokenPhoneOrCard(token))
            {
                return true;
            }

            if (token.Length >= 28 && IsOpaqueSecretBlob(token))
            {
                return true;
            }

            return false;
        }

        private static bool IsSingleTokenPhoneOrCard(string token)
        {
            int digits = 0;
            bool hasSeparator = false;
            foreach (char ch in token)
            {
                if (ch is >= '0' and <= '9')
                {
                    digits++;
                }
                else if (ch is '+' or '-' or '(' or ')' or '.')
                {
                    hasSeparator = true;
                }
                else
                {
                    return false;
                }
            }

            return (digits >= 13 && digits <= 19) ||
                   (digits >= 10 && digits <= 15 && (hasSeparator || token.StartsWith('+')));
        }

        private static bool IsNumericSequenceChunk(string token, out int digitCount)
        {
            digitCount = 0;
            foreach (char ch in token)
            {
                if (ch is >= '0' and <= '9')
                {
                    digitCount++;
                }
                else if (ch is not ('+' or '-' or '(' or ')'))
                {
                    return false;
                }
            }

            return digitCount >= 2;
        }

        private static bool IsOpaqueSecretBlob(string token)
        {
            int letters = 0;
            int digits = 0;
            foreach (char ch in token)
            {
                if (char.IsLetter(ch))
                {
                    letters++;
                }
                else if (ch is >= '0' and <= '9')
                {
                    digits++;
                }
                else if (ch is not ('_' or '-' or '+' or '/' or '=' or '.'))
                {
                    return false;
                }
            }

            return letters >= 4 && digits >= 4;
        }

        internal static double ComputeOcrScale(int width, int height, int maxDimension)
        {
            if (width <= 0 || height <= 0 || maxDimension <= 0)
            {
                return 1.0;
            }

            int maxSide = Math.Max(width, height);
            if (maxSide > maxDimension)
            {
                return maxDimension / (double)maxSide;
            }

            int upscaleCeiling = Math.Min(2400, maxDimension);
            if ((height < 64 || maxSide < 220) && maxSide < upscaleCeiling)
            {
                return Math.Min(4.0, upscaleCeiling / (double)maxSide);
            }

            if ((height < 140 || maxSide < 480) && maxSide < upscaleCeiling)
            {
                return Math.Min(3.0, upscaleCeiling / (double)maxSide);
            }

            if (maxSide < 1600 && maxSide < upscaleCeiling)
            {
                return Math.Min(2.0, upscaleCeiling / (double)maxSide);
            }

            return 1.0;
        }

        internal static bool IsRtlLanguageTag(string? languageTag)
        {
            if (string.IsNullOrWhiteSpace(languageTag))
            {
                return false;
            }

            string tag = languageTag.Trim();
            return HasLanguagePrefix(tag, "ar") ||
                   HasLanguagePrefix(tag, "he") ||
                   HasLanguagePrefix(tag, "fa") ||
                   HasLanguagePrefix(tag, "ur");
        }

        private static bool HasLanguagePrefix(string tag, string prefix) =>
            string.Equals(tag, prefix, StringComparison.OrdinalIgnoreCase) ||
            tag.StartsWith(prefix + "-", StringComparison.OrdinalIgnoreCase);

        internal static string BuildLogicalLineText(
            IReadOnlyList<WinRtBridge.OcrWordBox> lineWords,
            bool isRtlLanguage)
        {
            if (lineWords.Count == 0)
            {
                return "";
            }

            bool rtl = isRtlLanguage;
            var ordered = OrderLineWords(lineWords, rtl);
            return string.Join(" ", ordered.Select(w => w.Text.Trim()).Where(t => t.Length > 0));
        }

        internal static List<WinRtBridge.OcrWordBox> OrderLineWords(
            IReadOnlyList<WinRtBridge.OcrWordBox> lineWords,
            bool isRtlLanguage)
        {
            if (lineWords.Count == 0)
            {
                return new List<WinRtBridge.OcrWordBox>();
            }

            if (!isRtlLanguage)
            {
                return lineWords
                    .Where(w => !string.IsNullOrWhiteSpace(w.Text))
                    .OrderBy(w => w.Bounds.Left)
                    .ToList();
            }

            // Windows.Media.Ocr orders OcrLine.Text visually LTR; reorder RTL lines right-to-left
            // while keeping contiguous pure-LTR/numeric runs (e.g. English words or ratios) in LTR order.
            var rtlOrdered = lineWords
                .Where(w => !string.IsNullOrWhiteSpace(w.Text))
                .OrderByDescending(w => w.Bounds.Right)
                .ToList();

            if (rtlOrdered.Count == 0)
            {
                return rtlOrdered;
            }

            var output = new List<WinRtBridge.OcrWordBox>(rtlOrdered.Count);
            int i = 0;
            while (i < rtlOrdered.Count)
            {
                if (IsPureLtrOrNumericRunToken(rtlOrdered[i].Text))
                {
                    int start = i;
                    while (i < rtlOrdered.Count && IsPureLtrOrNumericRunToken(rtlOrdered[i].Text))
                    {
                        i++;
                    }

                    if (i - start > 1)
                    {
                        output.AddRange(rtlOrdered.GetRange(start, i - start).OrderBy(w => w.Bounds.Left));
                    }
                    else
                    {
                        output.Add(rtlOrdered[start]);
                    }
                }
                else
                {
                    output.Add(rtlOrdered[i]);
                    i++;
                }
            }

            return output;
        }

        private static bool IsPureLtrOrNumericRunToken(string text)
        {
            bool hasLtrOrDigit = false;
            foreach (char ch in text)
            {
                if (IsRtlScriptChar(ch))
                {
                    return false;
                }

                if ((ch is >= 'A' and <= 'Z') || (ch is >= 'a' and <= 'z') || (ch is >= '0' and <= '9'))
                {
                    hasLtrOrDigit = true;
                }
            }

            return hasLtrOrDigit;
        }

        internal static bool IsRtlScriptChar(char ch) =>
            (ch is >= '\u0590' and <= '\u08FF') ||
            (ch is >= '\uFB50' and <= '\uFDFF') ||
            (ch is >= '\uFE70' and <= '\uFEFF');

        internal static double ScoreOcrCandidate(string? text, string? languageTag)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return 0.0;
            }

            int arabicLetters = 0;
            int asciiLatinLetters = 0;
            int extendedLatinLetters = 0;
            int otherLetters = 0;
            int digits = 0;
            int noiseChars = 0;

            foreach (char ch in text)
            {
                if (char.IsWhiteSpace(ch))
                {
                    continue;
                }

                if ((ch is >= '\u0600' and <= '\u06FF') ||
                    (ch is >= '\u0750' and <= '\u077F') ||
                    (ch is >= '\u08A0' and <= '\u08FF') ||
                    (ch is >= '\uFB50' and <= '\uFDFF') ||
                    (ch is >= '\uFE70' and <= '\uFEFF'))
                {
                    if (ch is >= '\u0660' and <= '\u0669' || ch is >= '\u06F0' and <= '\u06F9')
                    {
                        digits++;
                    }
                    else
                    {
                        arabicLetters++;
                    }
                }
                else if ((ch is >= 'A' and <= 'Z') || (ch is >= 'a' and <= 'z'))
                {
                    asciiLatinLetters++;
                }
                else if (ch is >= '0' and <= '9')
                {
                    digits++;
                }
                else if (char.IsLetter(ch))
                {
                    if (ch <= '\u024F')
                    {
                        extendedLatinLetters++;
                    }
                    else
                    {
                        otherLetters++;
                    }
                }
                else if (ch is '+' or '|' or '~' or '^' or '`' or '\\' or '*' or '=' or '<' or '>')
                {
                    noiseChars++;
                }
            }

            int coherentWords = 0;
            int isolatedSingles = 0;
            string[] tokens = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            foreach (string token in tokens)
            {
                int letterCount = 0;
                foreach (char ch in token)
                {
                    if (char.IsLetter(ch))
                    {
                        letterCount++;
                    }
                }

                if (letterCount >= 2)
                {
                    coherentWords++;
                }
                else if (letterCount == 1 && token.Length == 1)
                {
                    isolatedSingles++;
                }
            }

            string tag = (languageTag ?? "").Trim();
            if (HasLanguagePrefix(tag, "ar"))
            {
                return arabicLetters * 4.0 +
                       asciiLatinLetters * 1.2 +
                       digits * 0.8 +
                       coherentWords * 2.5 -
                       isolatedSingles * 1.5 -
                       noiseChars * 2.0;
            }

            if (HasLanguagePrefix(tag, "en"))
            {
                return asciiLatinLetters * 3.05 +
                       digits * 0.8 +
                       coherentWords * 2.5 -
                       extendedLatinLetters * 4.0 -
                       isolatedSingles * 2.0 -
                       noiseChars * 2.5;
            }

            int allLetters = arabicLetters + asciiLatinLetters + extendedLatinLetters + otherLetters;
            return allLetters * 3.0 +
                   extendedLatinLetters * 1.5 +
                   otherLetters * 1.0 +
                   digits * 0.8 +
                   coherentWords * 2.5 -
                   isolatedSingles * 1.5 -
                   noiseChars * 2.0;
        }

        private static byte[] PrepareOcrPixels(
            BitmapSource bitmap,
            out int width,
            out int height,
            out double scale,
            out int padding)
        {
            var source = bitmap;
            int maxDimension = (int)WinRtBridge.GetOcrMaxImageDimension();
            scale = ComputeOcrScale(source.PixelWidth, source.PixelHeight, maxDimension);
            if (Math.Abs(scale - 1.0) > 0.0001)
            {
                source = ScaleBitmapHighQuality(source, scale);
            }

            int rawW = source.PixelWidth;
            int rawH = source.PixelHeight;
            int stride = rawW * 4;
            var pixels = new byte[stride * rawH];
            var converted = source.Format == PixelFormats.Pbgra32
                ? source
                : new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
            converted.CopyPixels(pixels, stride, 0);

            const int QuietPad = 24;
            if (rawW + QuietPad * 2 <= maxDimension && rawH + QuietPad * 2 <= maxDimension)
            {
                padding = QuietPad;
                width = rawW + QuietPad * 2;
                height = rawH + QuietPad * 2;
                return PadBgraPixels(pixels, rawW, rawH, QuietPad);
            }

            padding = 0;
            width = rawW;
            height = rawH;
            return pixels;
        }

        private static BitmapSource ScaleBitmapHighQuality(BitmapSource source, double scale)
        {
            int targetW = Math.Max(1, (int)Math.Round(source.PixelWidth * scale));
            int targetH = Math.Max(1, (int)Math.Round(source.PixelHeight * scale));
            try
            {
                var visual = new DrawingVisual();
                RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
                using (var dc = visual.RenderOpen())
                {
                    dc.DrawImage(source, new System.Windows.Rect(0, 0, targetW, targetH));
                }

                var rtb = new RenderTargetBitmap(targetW, targetH, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(visual);
                rtb.Freeze();
                return rtb;
            }
            catch
            {
                var resized = new TransformedBitmap(source, new ScaleTransform(scale, scale));
                resized.Freeze();
                return resized;
            }
        }

        internal static byte[] PadBgraPixels(byte[] src, int srcW, int srcH, int pad)
        {
            if (pad <= 0 || srcW <= 0 || srcH <= 0)
            {
                return src;
            }

            // Sample 4 corner pixels to match surrounding UI/document background seamlessly.
            int tl = 0;
            int tr = (srcW - 1) * 4;
            int bl = (srcH - 1) * srcW * 4;
            int br = bl + tr;
            byte bgB = (byte)((src[tl] + src[tr] + src[bl] + src[br]) / 4);
            byte bgG = (byte)((src[tl + 1] + src[tr + 1] + src[bl + 1] + src[br + 1]) / 4);
            byte bgR = (byte)((src[tl + 2] + src[tr + 2] + src[bl + 2] + src[br + 2]) / 4);

            int dstW = srcW + pad * 2;
            int dstH = srcH + pad * 2;
            int dstStride = dstW * 4;
            int srcStride = srcW * 4;
            var dst = new byte[dstStride * dstH];

            for (int i = 0; i < dst.Length; i += 4)
            {
                dst[i] = bgB;
                dst[i + 1] = bgG;
                dst[i + 2] = bgR;
                dst[i + 3] = 255;
            }

            int xOffset = pad * 4;
            for (int y = 0; y < srcH; y++)
            {
                Buffer.BlockCopy(src, y * srcStride, dst, (y + pad) * dstStride + xOffset, srcStride);
            }

            return dst;
        }

        internal static byte[] BuildContrastNormalizedPixels(byte[] src, int width, int height)
        {
            if (src.Length < 4 || width <= 0 || height <= 0)
            {
                return src;
            }

            int minL = 255;
            int maxL = 0;
            long borderSum = 0;
            int borderCount = 0;
            int stride = width * 4;

            for (int y = 0; y < height; y++)
            {
                int rowOffset = y * stride;
                bool isBorderRow = y == 0 || y == height - 1;
                for (int x = 0; x < width; x++)
                {
                    int idx = rowOffset + x * 4;
                    int lum = (src[idx + 2] * 77 + src[idx + 1] * 150 + src[idx] * 29) >> 8;
                    if (lum < minL) minL = lum;
                    if (lum > maxL) maxL = lum;
                    if (isBorderRow || x == 0 || x == width - 1)
                    {
                        borderSum += lum;
                        borderCount++;
                    }
                }
            }

            int span = maxL - minL;
            if (span < 12)
            {
                return src;
            }

            bool invert = borderCount > 0 && (borderSum / (double)borderCount) < 128.0;
            var dst = new byte[src.Length];
            for (int i = 0; i + 3 < src.Length; i += 4)
            {
                int lum = (src[i + 2] * 77 + src[i + 1] * 150 + src[i] * 29) >> 8;
                int norm = (lum - minL) * 255 / span;
                if (norm < 0) norm = 0;
                else if (norm > 255) norm = 255;
                byte v = (byte)(invert ? 255 - norm : norm);
                dst[i] = v;
                dst[i + 1] = v;
                dst[i + 2] = v;
                dst[i + 3] = 255;
            }

            return dst;
        }

        private static bool IsDarkBackground(byte[] bgra, int width, int height)
        {
            if (bgra.Length < 4 || width <= 0 || height <= 0)
            {
                return false;
            }

            int stride = width * 4;
            long sum = 0;
            int count = 0;
            int stepX = Math.Max(1, width / 16);
            for (int x = 0; x < width; x += stepX)
            {
                int top = x * 4;
                int bot = (height - 1) * stride + x * 4;
                sum += (bgra[top + 2] * 77 + bgra[top + 1] * 150 + bgra[top] * 29) >> 8;
                sum += (bgra[bot + 2] * 77 + bgra[bot + 1] * 150 + bgra[bot] * 29) >> 8;
                count += 2;
            }
            return count > 0 && (sum / (double)count) < 115.0;
        }

        private static byte[] CopyOriginalBgraPixels(BitmapSource bitmap, out int width, out int height)
        {
            width = bitmap.PixelWidth;
            height = bitmap.PixelHeight;
            int stride = width * 4;
            var pixels = new byte[stride * height];
            var converted = bitmap.Format == PixelFormats.Pbgra32
                ? bitmap
                : new FormatConvertedBitmap(bitmap, PixelFormats.Pbgra32, null, 0);
            converted.CopyPixels(pixels, stride, 0);
            return pixels;
        }

        internal static IReadOnlyList<OcrStyledLine> SampleStyledLines(
            byte[] bgra,
            int width,
            int height,
            IReadOnlyList<WinRtBridge.OcrWordBox> words,
            bool isRtl)
        {
            if (words.Count == 0 || bgra.Length < 4 || width <= 0 || height <= 0)
            {
                return Array.Empty<OcrStyledLine>();
            }

            Color globalBg = SampleGlobalBackground(bgra, width, height);
            var lineGroups = words
                .GroupBy(w => w.LineIndex)
                .OrderBy(g => g.Key)
                .Select(g => OrderLineWords(g.ToList(), isRtl))
                .Where(g => g.Count > 0)
                .ToList();

            var heights = lineGroups
                .Select(g => g.Average(w => w.Bounds.Height))
                .OrderBy(h => h)
                .ToList();
            double medianHeight = heights.Count > 0 ? heights[heights.Count / 2] : 14.0;

            var result = new List<OcrStyledLine>(lineGroups.Count);
            foreach (var line in lineGroups)
            {
                double lineAvgH = line.Average(w => w.Bounds.Height);
                bool isHeading = line.Count <= 8 && lineAvgH >= Math.Max(14.0, medianHeight * 1.22);
                string firstText = line[0].Text.Trim();
                bool isBullet = firstText is "•" or "▪" or "◦" or "‣" or "-" or "*";

                var styledWords = new List<OcrStyledWord>(line.Count);
                foreach (var word in line)
                {
                    var (fg, pill) = SampleWordColors(bgra, width, height, word.Bounds, globalBg);
                    styledWords.Add(new OcrStyledWord(
                        word.Text.Trim(),
                        fg,
                        pill,
                        IsBold: isHeading,
                        IsMonospace: pill.HasValue));
                }

                result.Add(new OcrStyledLine(styledWords, isHeading, isBullet));
            }

            return result;
        }

        internal static string BuildMarkdownFromStyledLines(IReadOnlyList<OcrStyledLine> lines)
        {
            if (lines.Count == 0)
            {
                return "";
            }

            var sb = new System.Text.StringBuilder();
            for (int l = 0; l < lines.Count; l++)
            {
                var line = lines[l];
                if (line.Words.Count == 0)
                {
                    continue;
                }

                if (l > 0)
                {
                    sb.Append('\n');
                }

                int startIdx = 0;
                if (line.IsHeading && !line.Words[0].Text.StartsWith('#'))
                {
                    sb.Append("## ");
                }
                else if (line.IsBullet)
                {
                    sb.Append("- ");
                    if (line.Words[0].Text is "•" or "▪" or "◦" or "‣" or "-" or "*")
                    {
                        startIdx = 1;
                    }
                }

                bool inCodeSpan = false;
                bool wroteToken = false;
                for (int i = startIdx; i < line.Words.Count; i++)
                {
                    var w = line.Words[i];
                    bool isCode = w.BackgroundPill.HasValue && !line.IsHeading;
                    if (wroteToken)
                    {
                        sb.Append(' ');
                    }

                    if (isCode && !inCodeSpan)
                    {
                        sb.Append('`');
                        inCodeSpan = true;
                    }
                    else if (!isCode && inCodeSpan)
                    {
                        // Close code span right before the separating space.
                        if (sb.Length > 0 && sb[^1] == ' ')
                        {
                            sb[^1] = '`';
                            sb.Append(' ');
                        }
                        else
                        {
                            sb.Append('`');
                        }
                        inCodeSpan = false;
                    }

                    sb.Append(w.Text);
                    wroteToken = true;
                }

                if (inCodeSpan)
                {
                    sb.Append('`');
                }
            }

            return sb.ToString().Trim();
        }

        private static Color SampleGlobalBackground(byte[] bgra, int width, int height)
        {
            int stride = width * 4;
            int tl = 0;
            int tr = (width - 1) * 4;
            int bl = (height - 1) * stride;
            int br = bl + tr;
            byte b = (byte)((bgra[tl] + bgra[tr] + bgra[bl] + bgra[br]) / 4);
            byte g = (byte)((bgra[tl + 1] + bgra[tr + 1] + bgra[bl + 1] + bgra[br + 1]) / 4);
            byte r = (byte)((bgra[tl + 2] + bgra[tr + 2] + bgra[bl + 2] + bgra[br + 2]) / 4);
            return Color.FromRgb(r, g, b);
        }

        private static (Color Foreground, Color? BackgroundPill) SampleWordColors(
            byte[] bgra,
            int width,
            int height,
            System.Windows.Rect bounds,
            Color globalBg)
        {
            int x0 = Math.Clamp((int)Math.Floor(bounds.Left), 0, width - 1);
            int y0 = Math.Clamp((int)Math.Floor(bounds.Top), 0, height - 1);
            int x1 = Math.Clamp((int)Math.Ceiling(bounds.Right), x0 + 1, width);
            int y1 = Math.Clamp((int)Math.Ceiling(bounds.Bottom), y0 + 1, height);
            int stride = width * 4;

            // Estimate local background from 1px perimeter around word box.
            long bgR = 0, bgG = 0, bgB = 0;
            int bgCount = 0;
            int padTop = Math.Max(0, y0 - 2);
            int padBot = Math.Min(height - 1, y1 + 1);
            for (int x = x0; x < x1; x += Math.Max(1, (x1 - x0) / 6))
            {
                int iTop = padTop * stride + x * 4;
                int iBot = padBot * stride + x * 4;
                bgB += bgra[iTop] + bgra[iBot];
                bgG += bgra[iTop + 1] + bgra[iBot + 1];
                bgR += bgra[iTop + 2] + bgra[iBot + 2];
                bgCount += 2;
            }

            Color localBg = bgCount > 0
                ? Color.FromRgb((byte)(bgR / bgCount), (byte)(bgG / bgCount), (byte)(bgB / bgCount))
                : globalBg;

            // Collect pixels inside word box sorted by distance from local background.
            var candidates = new List<(int Dist, byte R, byte G, byte B)>();
            int stepY = Math.Max(1, (y1 - y0) / 14);
            int stepX = Math.Max(1, (x1 - x0) / 28);
            for (int y = y0; y < y1; y += stepY)
            {
                int row = y * stride;
                for (int x = x0; x < x1; x += stepX)
                {
                    int idx = row + x * 4;
                    byte b = bgra[idx];
                    byte g = bgra[idx + 1];
                    byte r = bgra[idx + 2];
                    int dist = Math.Abs(r - localBg.R) + Math.Abs(g - localBg.G) + Math.Abs(b - localBg.B);
                    candidates.Add((dist, r, g, b));
                }
            }

            Color fg = Color.FromRgb(236, 239, 242);
            if (candidates.Count > 0)
            {
                candidates.Sort((a, b) => b.Dist.CompareTo(a.Dist));
                int take = Math.Max(1, candidates.Count / 5);
                long sumR = 0, sumG = 0, sumB = 0;
                for (int i = 0; i < take; i++)
                {
                    sumR += candidates[i].R;
                    sumG += candidates[i].G;
                    sumB += candidates[i].B;
                }
                fg = Color.FromRgb((byte)(sumR / take), (byte)(sumG / take), (byte)(sumB / take));
            }

            int pillDiff = Math.Abs(localBg.R - globalBg.R) +
                           Math.Abs(localBg.G - globalBg.G) +
                           Math.Abs(localBg.B - globalBg.B);
            Color? pill = pillDiff >= 26 ? localBg : null;
            return (fg, pill);
        }
    }
}
