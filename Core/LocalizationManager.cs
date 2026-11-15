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
            AppDomain.CurrentDomain.BaseDirectory,
            "dats");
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
            return ResourceManager.GetString(key, CultureInfo.CurrentUICulture) ?? $"!{key}!";
        }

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
