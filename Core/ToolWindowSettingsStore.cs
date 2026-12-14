using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace QuickPlayCSharp.Core
{
    /// <summary>保存工具視窗上次使用的輸入與分析狀態。</summary>
    public static class ToolWindowSettingsStore
    {
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        // 工具視窗設定屬於平台資料，統一放在 dats/platforms，並以平台名稱及工具類型區分。
        public static string GetPlatformSettingsPath(string platformName, string settingsType)
        {
            string safePlatform = Uri.EscapeDataString((platformName ?? string.Empty).Trim());
            string safeType = (settingsType ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(safePlatform) || string.IsNullOrWhiteSpace(safeType))
                throw new ArgumentException("PlatformName 與設定類型不可為空。");
            return Path.Combine(PlatformDatabaseManager.PlatformsDirectory,
                $"{safePlatform}_{safeType}_tool_settings.json");
        }

        public static T? Load<T>(string platformName, string settingsType) where T : class
        {
            try
            {
                string path = GetPlatformSettingsPath(platformName, settingsType);
                if (!File.Exists(path))
                {
                    // 相容上一版存放於 dats 根目錄的設定檔，首次讀取時遷移至 dats/platforms。
                    string encodedPlatform = Uri.EscapeDataString((platformName ?? string.Empty).Trim());
                    IEnumerable<string> legacyNames = settingsType.Equals("mame", StringComparison.OrdinalIgnoreCase)
                        ? new[] {
                            $"mame_tool_settings_MAME_{encodedPlatform}.json",
                            $"mame_tool_settings_HBMAME_{encodedPlatform}.json"
                          }
                        : (settingsType.Equals("raine", StringComparison.OrdinalIgnoreCase) ||
                           settingsType.Equals("fbneo", StringComparison.OrdinalIgnoreCase))
                            ? Array.Empty<string>()
                            : new[] { $"softlist_analyze_settings_{encodedPlatform}.json" };
                    foreach (string legacyName in legacyNames)
                    {
                        string legacyPath = Path.Combine(AppDataPathManager.DataRootDirectory, legacyName);
                        if (!File.Exists(legacyPath)) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                        File.Move(legacyPath, path, overwrite: false);
                        break;
                    }
                }
                if (!File.Exists(path)) return null;
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions);
            }
            catch { return null; }
        }

        public static void Save<T>(string platformName, string settingsType, T value)
        {
            string path = GetPlatformSettingsPath(platformName, settingsType);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string tempPath = path + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(value, JsonOptions));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tempPath, path);
        }

        public static byte[]? ReadPlatformSettings(string platformName, string settingsType)
        {
            string path = GetPlatformSettingsPath(platformName, settingsType);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }

        public static void WritePlatformSettings(string platformName, string settingsType, byte[]? data)
        {
            string path = GetPlatformSettingsPath(platformName, settingsType);
            if (data == null)
            {
                if (File.Exists(path)) File.Delete(path);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string tempPath = path + ".tmp";
            File.WriteAllBytes(tempPath, data);
            using (JsonDocument.Parse(File.ReadAllBytes(tempPath))) { }
            if (File.Exists(path)) File.Delete(path);
            File.Move(tempPath, path);
        }

        public static void DeletePlatformToolSettings(string platformName, string settingsType)
        {
            string path = GetPlatformSettingsPath(platformName, settingsType);
            if (File.Exists(path)) File.Delete(path);

            // 相容舊版存放於 dats 根目錄的 Softlist 分析設定。
            if (settingsType.Equals("softlist", StringComparison.OrdinalIgnoreCase))
            {
                string encodedPlatform = Uri.EscapeDataString((platformName ?? string.Empty).Trim());
                string legacyPath = Path.Combine(AppDataPathManager.DataRootDirectory,
                    $"softlist_analyze_settings_{encodedPlatform}.json");
                if (File.Exists(legacyPath)) File.Delete(legacyPath);
            }
        }

        public static void DeletePlatformSettings(string platformName)
        {
            foreach (string type in new[] { "mame", "softlist", "raine", "fbneo" })
            {
                string path = GetPlatformSettingsPath(platformName, type);
                if (File.Exists(path)) File.Delete(path);
            }
            string encodedPlatform = Uri.EscapeDataString((platformName ?? string.Empty).Trim());
            foreach (string legacyName in new[] {
                $"mame_tool_settings_MAME_{encodedPlatform}.json",
                $"mame_tool_settings_HBMAME_{encodedPlatform}.json",
                $"softlist_analyze_settings_{encodedPlatform}.json" })
            {
                string legacyPath = Path.Combine(AppDataPathManager.DataRootDirectory, legacyName);
                if (File.Exists(legacyPath)) File.Delete(legacyPath);
            }
        }

        public static void RenamePlatformSettings(string oldPlatformName, string newPlatformName)
        {
            foreach (string type in new[] { "mame", "softlist", "raine", "fbneo" })
            {
                string oldPath = GetPlatformSettingsPath(oldPlatformName, type);
                if (!File.Exists(oldPath)) continue;
                string newPath = GetPlatformSettingsPath(newPlatformName, type);
                if (File.Exists(newPath))
                    throw new IOException($"目標平台工具設定已存在，取消平台更名：{newPath}");
                Directory.CreateDirectory(Path.GetDirectoryName(newPath)!);
                File.Move(oldPath, newPath);
            }
        }
    }

    public sealed class MameToolWindowSettings
    {
        public string ExecutablePath { get; set; } = string.Empty;
        public string LanguageIniPath { get; set; } = string.Empty;
        public string CategoryIniPath { get; set; } = string.Empty;
        public string TranslationListPath { get; set; } = string.Empty;
    }

    public sealed class RaineToolWindowSettings
    {
        public string ExecutablePath { get; set; } = string.Empty;
        public string TranslationListPath { get; set; } = string.Empty;
        // 1=第二列，2=第三列；舊設定預設第二列。
        public int TranslationColumn { get; set; } = 1;
    }

    public sealed class FBNeoToolWindowSettings
    {
        public string ExecutablePath { get; set; } = string.Empty;
        public string TranslationListPath { get; set; } = string.Empty;
        // 1=第二列，2=第三列；舊設定預設第二列。
        public int TranslationColumn { get; set; } = 1;
    }

    public sealed class SoftlistAnalyzeWindowSettings
    {
        public string ExecutablePath { get; set; } = string.Empty;
        public string Version { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public int ExcludedCloneCount { get; set; }
        public List<SoftlistAnalyzeCandidateSettings> Candidates { get; set; } = new();
        public List<SoftlistAnalyzePlatformSettings> Platforms { get; set; } = new();
        // 最近一次按下「建立平台結構」時，使用者實際勾選的項目快照。
        public List<SoftlistAnalyzeSelectionSettings> LastAutoScanSelection { get; set; } = new();
        // 平台結構建立後的資料夾與勾選快照；只要勾選或 Root 路徑改變，就必須重新建立。
        public string LastStructureSignature { get; set; } = string.Empty;
        public bool StructureNeedsRebuild { get; set; } = true;
    }

    public sealed class SoftlistAnalyzeSelectionSettings
    {
        public string PlatformName { get; set; } = string.Empty;
        public bool IsChecked { get; set; } = true;
        public List<string> XmlNames { get; set; } = new();
    }

    public sealed class SoftlistAnalyzeCandidateSettings
    {
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public bool IsChecked { get; set; } = true;
        public List<string> Lists { get; set; } = new();
    }
    public sealed class SoftlistAnalyzePlatformSettings
    {
        public string PlatformName { get; set; } = string.Empty;
        public string MachineName { get; set; } = string.Empty;
        public string IconName { get; set; } = string.Empty;
        public bool IsChecked { get; set; } = true;
        public List<SoftlistAnalyzeListSettings> Lists { get; set; } = new();
    }

    public sealed class SoftlistAnalyzeListSettings
    {
        public string XmlName { get; set; } = string.Empty;
        public string IconName { get; set; } = string.Empty;
        public string MachineName { get; set; } = string.Empty;
        public bool IsChecked { get; set; } = true;
        public List<string> MatchedMachines { get; set; } = new();
        public List<string> MachineCandidates { get; set; } = new();
    }
}



