using QuickPlayCSharp.Core;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Resources;
using System.Text.Json;
using System.Threading;

namespace QuickPlayCSharp.Core
{
    /// <summary>GPC 介面語系管理。語系於程式啟動時載入，變更後需重新啟動。</summary>
    public static class LocalizationManager
    {
        public sealed record LanguageOption(string CultureCode, string DisplayName);
        private sealed class LanguageConfig
        {
            public string? CultureCode { get; set; }
        }

        private static readonly string ConfigDirectory = Path.Combine(
            AppDataPathManager.DataDirectory);
        private static readonly string ConfigPath = Path.Combine(ConfigDirectory, "ui-language.json");
        private static readonly ResourceManager ResourceManager = new(
            "QuickPlayCSharp.Properties.Resources", Assembly.GetExecutingAssembly());

        public static IReadOnlyList<LanguageOption> SupportedLanguages { get; } = new[]
        {
            new LanguageOption("zh-TW", "繁體中文"),
            new LanguageOption("zh-CN", "简体中文"),
            new LanguageOption("en-US", "English"),
            new LanguageOption("ja-JP", "日本語"),
            new LanguageOption("ko-KR", "한국어"),
            new LanguageOption("fr-FR", "Français"),
            new LanguageOption("es-ES", "Español"),
            new LanguageOption("pt-PT", "Português (Portugal)"),
            new LanguageOption("de-DE", "Deutsch"),
            new LanguageOption("it-IT", "Italiano")
        };

        public static string CurrentCultureCode { get; private set; } = "zh-TW";

        public static void Initialize()
        {
            string? savedCulture = null;
            try
            {
                if (File.Exists(ConfigPath))
                {
                    var config = JsonSerializer.Deserialize<LanguageConfig>(File.ReadAllText(ConfigPath));
                    savedCulture = config?.CultureCode;
                }
            }
            catch
            {
                // 設定檔損毀或無法讀取時，回退到 Windows 語言，不阻斷啟動。
            }

            string cultureCode = IsSupported(savedCulture)
                ? savedCulture!
                : ResolveWindowsCulture();
            ApplyCulture(cultureCode);
        }

        public static void SaveLanguage(string cultureCode)
        {
            if (!IsSupported(cultureCode))
                throw new ArgumentException("Unsupported UI language.", nameof(cultureCode));

            Directory.CreateDirectory(ConfigDirectory);
            string json = JsonSerializer.Serialize(
                new LanguageConfig { CultureCode = cultureCode },
                new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(ConfigPath, json);
        }

        public static string GetString(string key)
        {
            string value = ResourceManager.GetString(key, CultureInfo.CurrentUICulture) ?? $"!{key}!";

#if GPC_WINDOWS7
            // Windows 7 build: remove leading icon glyphs unavailable in older system fonts.
            return RemoveLeadingIcons(value);
#else
            return value;
#endif
        }

#if GPC_WINDOWS7
        private static string RemoveLeadingIcons(string value)
        {
            int index = 0;

            while (index < value.Length)
            {
                int codePoint;
                int charCount;
                char current = value[index];

                if (char.IsHighSurrogate(current) && index + 1 < value.Length &&
                    char.IsLowSurrogate(value[index + 1]))
                {
                    codePoint = char.ConvertToUtf32(current, value[index + 1]);
                    charCount = 2;
                }
                else
                {
                    codePoint = current;
                    charCount = 1;
                }

                if (char.IsWhiteSpace(value, index))
                {
                    index += charCount;
                    continue;
                }

                UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(value, index);
                bool isSymbol = category == UnicodeCategory.MathSymbol ||
                                category == UnicodeCategory.CurrencySymbol ||
                                category == UnicodeCategory.ModifierSymbol ||
                                category == UnicodeCategory.OtherSymbol;

                // Some emoji-capable characters are classified as letters rather than
                // symbols by Unicode (for example U+2139 INFORMATION SOURCE used by
                // the "ℹ️ About GPC" resource). When such a character is followed by
                // VS16, treat the pair as a leading icon and remove both code points.
                bool hasEmojiVariationSelector = index + charCount < value.Length &&
                                                 value[index + charCount] == '\uFE0F';

                // Emoji sequences may contain variation selectors, zero-width joiners,
                // and tag characters after the first symbol. Remove those as part of
                // the leading icon sequence, but stop as soon as normal text begins.
                bool isIconSequencePart = isSymbol ||
                                          hasEmojiVariationSelector ||
                                          category == UnicodeCategory.Format ||
                                          (codePoint >= 0xFE00 && codePoint <= 0xFE0F) ||
                                          (codePoint >= 0xE0100 && codePoint <= 0xE01EF) ||
                                          (codePoint >= 0xE0020 && codePoint <= 0xE007F);

                if (!isIconSequencePart)
                    break;

                index += charCount;
                if (hasEmojiVariationSelector)
                    index++; // Also consume VS16 so it cannot remain as a stray mark.
            }

            return value.Substring(index).TrimStart();
        }
#endif

        private static void ApplyCulture(string cultureCode)
        {
            var culture = CultureInfo.GetCultureInfo(cultureCode);
            CurrentCultureCode = culture.Name;
            CultureInfo.DefaultThreadCurrentCulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = culture;
            Thread.CurrentThread.CurrentCulture = culture;
            Thread.CurrentThread.CurrentUICulture = culture;
        }

        private static string ResolveWindowsCulture()
        {
            string windowsCulture = CultureInfo.CurrentUICulture.Name;
            if (IsSupported(windowsCulture)) return windowsCulture;

            // 將 Windows 的地區變體對應到 GPC 提供的標準介面語言。
            if (windowsCulture.StartsWith("zh-Hans", StringComparison.OrdinalIgnoreCase) ||
                windowsCulture.Equals("zh-CN", StringComparison.OrdinalIgnoreCase) ||
                windowsCulture.Equals("zh-SG", StringComparison.OrdinalIgnoreCase))
                return "zh-CN";
            if (windowsCulture.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
                return "zh-TW";
            if (windowsCulture.StartsWith("ja", StringComparison.OrdinalIgnoreCase)) return "ja-JP";
            if (windowsCulture.StartsWith("ko", StringComparison.OrdinalIgnoreCase)) return "ko-KR";
            if (windowsCulture.StartsWith("fr", StringComparison.OrdinalIgnoreCase)) return "fr-FR";
            if (windowsCulture.StartsWith("es", StringComparison.OrdinalIgnoreCase)) return "es-ES";
            if (windowsCulture.StartsWith("pt", StringComparison.OrdinalIgnoreCase)) return "pt-PT";
            if (windowsCulture.StartsWith("de", StringComparison.OrdinalIgnoreCase)) return "de-DE";
            if (windowsCulture.StartsWith("it", StringComparison.OrdinalIgnoreCase)) return "it-IT";
            return "en-US";
        }

        private static bool IsSupported(string? cultureCode) =>
            !string.IsNullOrWhiteSpace(cultureCode) &&
            SupportedLanguages.Any(x => x.CultureCode.Equals(cultureCode, StringComparison.OrdinalIgnoreCase));
    }
}
