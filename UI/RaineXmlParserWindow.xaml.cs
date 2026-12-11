using Microsoft.Win32;
using QuickPlayCSharp.Core;
using QuickPlayCSharp.Models;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;

namespace QuickPlayCSharp.UI
{
    public partial class RaineXmlParserWindow : Window
    {
        private readonly string _platformName;
        private readonly string _jsonPath;

        public RaineXmlParserWindow(string platformName)
        {
            InitializeComponent();
            _platformName = string.IsNullOrWhiteSpace(platformName) ? "Raine" : platformName.Trim();
            _jsonPath = PlatformDatabaseManager.GetDatabasePath(_platformName, "Raine");
            TxtCurrentPlatform.Text = string.Format(LocalizationManager.GetString("CurrentPlatformLabel"), _platformName);
            Title = $"{LocalizationManager.GetString("RaineParserTitle")} - {_platformName}";
            LoadSettings();
            LoadExistingDbInfo();
        }

        private void LoadSettings()
        {
            var settings = ToolWindowSettingsStore.Load<RaineToolWindowSettings>(_platformName, "raine");
            TxtRaineExePath.Text = settings?.ExecutablePath ?? string.Empty;
            TxtTranslationListPath.Text = settings?.TranslationListPath ?? string.Empty;
            RbTranslationColumn3.IsChecked = settings?.TranslationColumn == 2;
            RbTranslationColumn2.IsChecked = settings?.TranslationColumn != 2;
            if (!string.IsNullOrWhiteSpace(TxtTranslationListPath.Text) && File.Exists(TxtTranslationListPath.Text))
                UpdateTranslationColumnOptions(TxtTranslationListPath.Text, showWarning: false);
        }

        private void SaveSettings()
        {
            ToolWindowSettingsStore.Save(_platformName, "raine", new RaineToolWindowSettings
            {
                ExecutablePath = TxtRaineExePath.Text.Trim(),
                TranslationListPath = TxtTranslationListPath.Text.Trim(),
                TranslationColumn = RbTranslationColumn3.IsChecked == true ? 2 : 1
            });
        }

        private void LoadExistingDbInfo()
        {
            if (!File.Exists(_jsonPath)) return;
            try
            {
                var db = JsonSerializer.Deserialize<RaineDbRoot>(File.ReadAllText(_jsonPath));
                if (db != null) TxtRaineVersion.Text = string.IsNullOrWhiteSpace(db.RaineVersion) ? LocalizationManager.GetString("ParserNotCreated") : db.RaineVersion;
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[RaineDb] Existing database read failed: {ex.Message}");
            }
        }

        private void BtnBrowseFile_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = LocalizationManager.GetString("ParserChooseRaineExe"),
                Filter = "Raine 執行檔 (raine.exe)|raine.exe|執行檔 (*.exe)|*.exe|所有檔案 (*.*)|*.*",
                CheckFileExists = true
            };
            if (!string.IsNullOrWhiteSpace(TxtRaineExePath.Text))
            {
                try { dialog.InitialDirectory = Path.GetDirectoryName(TxtRaineExePath.Text); } catch { }
            }
            if (dialog.ShowDialog(this) == true) TxtRaineExePath.Text = dialog.FileName;
        }

        private void BtnBrowseTranslationList_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFile(
                TxtTranslationListPath.Text,
                "遊戲名稱翻譯表 (*.lst)|*.lst|所有檔案 (*.*)|*.*",
                "選擇遊戲名稱翻譯表");
            if (selectedPath != null)
            {
                TxtTranslationListPath.Text = selectedPath;
                UpdateTranslationColumnOptions(selectedPath, showWarning: true);
            }
        }

        private void UpdateTranslationColumnOptions(string listPath, bool showWarning)
        {
            bool hasThirdColumn = GameNameTranslationListHelper.DetectColumnCount(listPath) >= 3;
            RbTranslationColumn3.Visibility = hasThirdColumn ? Visibility.Visible : Visibility.Collapsed;
            if (!hasThirdColumn)
            {
                RbTranslationColumn2.IsChecked = true;
                if (showWarning)
                    TopmostMessageBox.Show(LocalizationManager.GetString("ParserLstSingleColumnWarning"));
            }
        }

        private void BtnGenerate_Click(object sender, RoutedEventArgs e) => _ = GenerateDatabaseAsync();
        private void BtnCancel_Click(object sender, RoutedEventArgs e) => Close();

        private async Task GenerateDatabaseAsync()
        {
            SaveSettings();
            string exePath = TxtRaineExePath.Text.Trim();
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath) ||
                !string.Equals(Path.GetExtension(exePath), ".exe", StringComparison.OrdinalIgnoreCase))
            {
                TopmostMessageBox.Show(LocalizationManager.GetString("ParserInvalidRaineExe"));
                return;
            }

            string translationListPath = TxtTranslationListPath.Text.Trim();
            if (!string.IsNullOrWhiteSpace(translationListPath) && !File.Exists(translationListPath))
            {
                TopmostMessageBox.Show(LocalizationManager.GetString("ParserMissingTranslationList"));
                return;
            }
            int translationColumn = RbTranslationColumn3.IsChecked == true ? 2 : 1;

            BtnGenerate.IsEnabled = false;
            PbParse.Visibility = Visibility.Visible;
            TxtParserStatus.Visibility = Visibility.Visible;
            TxtParserStatus.Text = string.Format(LocalizationManager.GetString("ParserStatusRunningGameInfo"), "Raine");
            try
            {
                string output = await RunGameInfoAsync(exePath);
                TxtParserStatus.Text = LocalizationManager.GetString("ParserStatusParsingBasicData");
                var parsed = await Task.Run(() => ParseGameInfo(output));
                if (!string.IsNullOrWhiteSpace(translationListPath))
                {
                    TxtParserStatus.Text = LocalizationManager.GetString("ParserStatusApplyingNameTranslations");
                    var translations = await Task.Run(() =>
                        GameNameTranslationListHelper.LoadTranslations(translationListPath, translationColumn));
                    foreach (var game in parsed.Games)
                    {
                        if (translations.TryGetValue(game.Name, out string? translatedName))
                            game.AlternativeName = translatedName;
                    }
                }
                parsed.PlatformName = _platformName;
                if (parsed.Games.Count == 0)
                    throw new InvalidDataException("gameinfo 輸出中找不到任何 game 資料。");

                Directory.CreateDirectory(Path.GetDirectoryName(_jsonPath)!);
                string tempPath = _jsonPath + ".tmp";
                await File.WriteAllTextAsync(tempPath, JsonSerializer.Serialize(parsed,
                    new JsonSerializerOptions { WriteIndented = true }));
                using (JsonDocument.Parse(await File.ReadAllTextAsync(tempPath))) { }
                File.Move(tempPath, _jsonPath, overwrite: true);

                TxtRaineVersion.Text = parsed.RaineVersion;
                TxtParserStatus.Text = string.Format(LocalizationManager.GetString("ParserStatusDatabaseCreated"), parsed.Games.Count);
                TopmostMessageBox.Show(string.Format(LocalizationManager.GetString("ParserDatabaseCreated"), "Raine", parsed.RaineVersion, parsed.Games.Count));
                Close();
            }
            catch (Exception ex)
            {
                TxtParserStatus.Text = LocalizationManager.GetString("ParserStatusDatabaseFailed");
                TopmostMessageBox.Show(string.Format(LocalizationManager.GetString("ParserDatabaseFailed"), "Raine", ex.Message), LocalizationManager.GetString("RaineParserTitle"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                PbParse.Visibility = Visibility.Collapsed;
                BtnGenerate.IsEnabled = true;
            }
        }

        private static async Task<string> RunGameInfoAsync(string exePath)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = "-gameinfo",
                WorkingDirectory = Path.GetDirectoryName(exePath) ?? AppDomain.CurrentDomain.BaseDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8
            };
            using var process = new Process { StartInfo = startInfo };
            if (!process.Start()) throw new InvalidOperationException("無法啟動 Raine。 ");
            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            string output = stdout + Environment.NewLine + stderr;
            if (string.IsNullOrWhiteSpace(output))
                throw new InvalidDataException("Raine -gameinfo 沒有輸出資料。");
            return output;
        }

        private static RaineDbRoot ParseGameInfo(string output)
        {
            var root = new RaineDbRoot();
            var emulatorMatch = Regex.Match(output, @"emulator\s*\((?<body>.*?)\)", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            if (emulatorMatch.Success)
            {
                var versionMatch = Regex.Match(emulatorMatch.Groups["body"].Value,
                    @"\bversion\s+""(?<value>[^""]+)""", RegexOptions.IgnoreCase);
                if (versionMatch.Success) root.RaineVersion = versionMatch.Groups["value"].Value.Trim();
            }

            foreach (string block in ExtractGameBlocks(output))
            {
                string name = MatchToken(block, "name");
                if (string.IsNullOrWhiteSpace(name)) continue;
                var game = new RaineGameInfo
                {
                    Name = name,
                    Title = MatchQuoted(block, "description"),
                    Company = MatchQuoted(block, "manufacturer"),
                    Year = MatchToken(block, "year"),
                    ParentName = MatchToken(block, "cloneof"),
                    Source = MatchToken(block, "romof"),
                    Status = MatchToken(FindNestedBlock(block, "driver"), "status"),
                    Language = DetectLanguage(MatchQuoted(block, "description"))
                };

                foreach (string romBlock in ExtractNestedBlocks(block, "rom"))
                {
                    string romName = MatchToken(romBlock, "name");
                    if (string.IsNullOrWhiteSpace(romName)) continue;
                    long.TryParse(MatchToken(romBlock, "size"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long size);
                    game.Roms.Add(new RaineRomInfo
                    {
                        Name = romName,
                        Merge = MatchToken(romBlock, "merge"),
                        Size = size,
                        Crc32 = MatchToken(romBlock, "crc32"),
                        RegionA = MatchToken(romBlock, "regiona"),
                        RegionB = MatchToken(romBlock, "regionb")
                    });
                }
                string archiveBlock = FindNestedBlock(block, "archive");
                foreach (Match archive in Regex.Matches(archiveBlock, @"\bname\s+""(?<value>[^""]+)""", RegexOptions.IgnoreCase))
                    game.ArchiveNames.Add(archive.Groups["value"].Value);
                root.Games.Add(game);
            }
            return root;
        }

        private static IEnumerable<string> ExtractGameBlocks(string text) => ExtractNestedBlocks(text, "game");

        private static List<string> ExtractNestedBlocks(string text, string blockName)
        {
            var results = new List<string>();
            if (string.IsNullOrEmpty(text)) return results;

            bool quoted = false;
            bool escaped = false;
            for (int i = 0; i < text.Length; i++)
            {
                char current = text[i];
                if (quoted)
                {
                    if (escaped) escaped = false;
                    else if (current == '\\') escaped = true;
                    else if (current == '"') quoted = false;
                    continue;
                }
                if (current == '"') { quoted = true; continue; }

                if (i > 0 && (char.IsLetterOrDigit(text[i - 1]) || text[i - 1] == '_')) continue;
                if (i + blockName.Length > text.Length ||
                    !text.AsSpan(i, blockName.Length).Equals(blockName.AsSpan(), StringComparison.OrdinalIgnoreCase)) continue;
                int afterName = i + blockName.Length;
                if (afterName < text.Length && (char.IsLetterOrDigit(text[afterName]) || text[afterName] == '_')) continue;
                while (afterName < text.Length && char.IsWhiteSpace(text[afterName])) afterName++;
                if (afterName >= text.Length || text[afterName] != '(') continue;

                int open = afterName;
                int depth = 0;
                bool blockQuoted = false;
                bool blockEscaped = false;
                for (int j = open; j < text.Length; j++)
                {
                    char c = text[j];
                    if (blockQuoted)
                    {
                        if (blockEscaped) blockEscaped = false;
                        else if (c == '\\') blockEscaped = true;
                        else if (c == '"') blockQuoted = false;
                        continue;
                    }
                    if (c == '"') { blockQuoted = true; continue; }
                    if (c == '(') depth++;
                    else if (c == ')')
                    {
                        depth--;
                        if (depth == 0)
                        {
                            results.Add(text.Substring(open + 1, j - open - 1));
                            i = j;
                            break;
                        }
                    }
                }
            }
            return results;
        }

        private static string FindNestedBlock(string text, string name) => ExtractNestedBlocks(text, name).FirstOrDefault() ?? string.Empty;

        private static string MatchToken(string text, string key)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var match = Regex.Match(text, $@"\b{Regex.Escape(key)}\s+(?<value>[^\s\)]+)", RegexOptions.IgnoreCase);
            return match.Success ? match.Groups["value"].Value.Trim('"') : string.Empty;
        }

        private static string MatchQuoted(string text, string key)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var match = Regex.Match(text, $@"\b{Regex.Escape(key)}\s+""(?<value>(?:\\.|[^""])*)""", RegexOptions.IgnoreCase);
            return match.Success ? match.Groups["value"].Value.Replace("\\\"", "\"").Replace("\\\\", "\\") : string.Empty;
        }

        private static string DetectLanguage(string title)
        {
            var groups = Regex.Matches(title ?? string.Empty, @"\((?<region>[^)]*)\)");
            string regionText = string.Join(" ", groups.Cast<Match>().Select(m => m.Groups["region"].Value));
            if (ContainsAny(regionText, "Brazil", "Brazilian")) return "Brazilian Portuguese";
            if (ContainsAny(regionText, "Hispanic", "Spanish", "Spain", "Mexico", "Argentina", "Chile")) return "Spanish";
            if (ContainsAny(regionText, "Japan", "Japanese")) return "Japanese";
            if (ContainsAny(regionText, "Korea", "Korean")) return "Korean";
            if (ContainsAny(regionText, "China", "Chinese", "Taiwan")) return "Chinese";
            if (ContainsAny(regionText, "France", "French")) return "French";
            if (ContainsAny(regionText, "Germany", "German", "Austria")) return "German";
            if (ContainsAny(regionText, "Italy", "Italian")) return "Italian";
            if (ContainsAny(regionText, "Netherlands", "Dutch")) return "Dutch";
            if (ContainsAny(regionText, "Sweden", "Swedish")) return "Swedish";
            if (ContainsAny(regionText, "Russia", "Russian")) return "Russian";
            return "English";
        }

        private static bool ContainsAny(string source, params string[] values) =>
            values.Any(value => Regex.IsMatch(source ?? string.Empty, $@"(?<![A-Za-z]){Regex.Escape(value)}(?![A-Za-z])", RegexOptions.IgnoreCase));
    }
}
