using Microsoft.Win32;
using QuickPlayCSharp.Core;
using QuickPlayCSharp.Models;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using System.Windows;

namespace QuickPlayCSharp.UI
{
    public partial class FBNeoXmlParserWindow : Window
    {
        private readonly string _platformName;
        private readonly string _jsonPath;

        public FBNeoXmlParserWindow(string platformName)
        {
            InitializeComponent();
            _platformName = string.IsNullOrWhiteSpace(platformName) ? "FBNeo" : platformName.Trim();
            _jsonPath = PlatformDatabaseManager.GetDatabasePath(_platformName, "FBNeo");
            TxtCurrentPlatform.Text = string.Format(LocalizationManager.GetString("CurrentPlatformLabel"), _platformName);
            Title = $"{LocalizationManager.GetString("FBNeoParserTitle")} - {_platformName}";
            LoadSettings();
            LoadExistingDbInfo();
        }

        private void LoadSettings()
        {
            var settings = ToolWindowSettingsStore.Load<FBNeoToolWindowSettings>(_platformName, "fbneo");
            TxtFBNeoExePath.Text = settings?.ExecutablePath ?? string.Empty;
            TxtTranslationListPath.Text = settings?.TranslationListPath ?? string.Empty;
            RbTranslationColumn3.IsChecked = settings?.TranslationColumn == 2;
            RbTranslationColumn2.IsChecked = settings?.TranslationColumn != 2;
            if (!string.IsNullOrWhiteSpace(TxtTranslationListPath.Text) && File.Exists(TxtTranslationListPath.Text))
                UpdateTranslationColumnOptions(TxtTranslationListPath.Text, showWarning: false);
        }

        private void SaveSettings()
        {
            ToolWindowSettingsStore.Save(_platformName, "fbneo", new FBNeoToolWindowSettings
            {
                ExecutablePath = TxtFBNeoExePath.Text.Trim(),
                TranslationListPath = TxtTranslationListPath.Text.Trim(),
                TranslationColumn = RbTranslationColumn3.IsChecked == true ? 2 : 1
            });
        }

        private void LoadExistingDbInfo()
        {
            if (!File.Exists(_jsonPath)) return;
            try
            {
                var db = JsonSerializer.Deserialize<FBNeoDbRoot>(File.ReadAllText(_jsonPath));
                if (db != null)
                    TxtFBNeoVersion.Text = string.IsNullOrWhiteSpace(db.FBNeoVersion) ? LocalizationManager.GetString("ParserNotCreated") : db.FBNeoVersion;
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[FBNeoDb] Existing database read failed: {ex.Message}");
            }
        }

        private void BtnBrowseFile_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = LocalizationManager.GetString("ParserChooseFBNeoExe"),
                Filter = "FBNeo 執行檔 (*.exe)|*.exe|執行檔 (*.exe)|*.exe|所有檔案 (*.*)|*.*",
                CheckFileExists = true
            };
            if (!string.IsNullOrWhiteSpace(TxtFBNeoExePath.Text))
            {
                try { dialog.InitialDirectory = Path.GetDirectoryName(TxtFBNeoExePath.Text); } catch { }
            }
            if (dialog.ShowDialog(this) == true) TxtFBNeoExePath.Text = dialog.FileName;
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
            string exePath = TxtFBNeoExePath.Text.Trim();
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath) ||
                !string.Equals(Path.GetExtension(exePath), ".exe", StringComparison.OrdinalIgnoreCase))
            {
                TopmostMessageBox.Show(LocalizationManager.GetString("ParserInvalidFBNeoExe"));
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
            try
            {
                TxtParserStatus.Text = string.Format(LocalizationManager.GetString("ParserStatusRunningListInfo"), "FBNeo");
                string listInfo = await RunCommandAsync(exePath, "-listinfo");
                if (string.IsNullOrWhiteSpace(listInfo))
                    throw new InvalidDataException("FBNeo -listinfo 沒有輸出 XML 資料。");

                TxtParserStatus.Text = string.Format(LocalizationManager.GetString("ParserStatusRunningExtraInfo"), "FBNeo");
                string extraInfo = await RunCommandAsync(exePath, "-listextrainfo");
                if (string.IsNullOrWhiteSpace(extraInfo))
                    throw new InvalidDataException("FBNeo -listextrainfo 沒有輸出資料。");

                TxtParserStatus.Text = LocalizationManager.GetString("ParserStatusParsingBasicData");
                var parsed = await Task.Run(() => ParseDatabase(listInfo, extraInfo));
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
                    throw new InvalidDataException("listinfo 輸出中找不到任何 game 資料。");

                Directory.CreateDirectory(Path.GetDirectoryName(_jsonPath)!);
                string tempPath = _jsonPath + ".tmp";
                await File.WriteAllTextAsync(tempPath, JsonSerializer.Serialize(parsed,
                    new JsonSerializerOptions { WriteIndented = true }));
                using (JsonDocument.Parse(await File.ReadAllTextAsync(tempPath))) { }
                File.Move(tempPath, _jsonPath, overwrite: true);

                TxtFBNeoVersion.Text = parsed.FBNeoVersion;
                TxtParserStatus.Text = string.Format(LocalizationManager.GetString("ParserStatusDatabaseCreated"), parsed.Games.Count);
                TopmostMessageBox.Show(string.Format(LocalizationManager.GetString("ParserDatabaseCreated"), "FBNeo", parsed.FBNeoVersion, parsed.Games.Count));
                Close();
            }
            catch (Exception ex)
            {
                TxtParserStatus.Text = LocalizationManager.GetString("ParserStatusDatabaseFailed");
                TopmostMessageBox.Show(string.Format(LocalizationManager.GetString("ParserDatabaseFailed"), "FBNeo", ex.Message), LocalizationManager.GetString("FBNeoParserTitle"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                PbParse.Visibility = Visibility.Collapsed;
                BtnGenerate.IsEnabled = true;
            }
        }

        private static async Task<string> RunCommandAsync(string exePath, string arguments)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = arguments,
                WorkingDirectory = Path.GetDirectoryName(exePath) ?? AppDomain.CurrentDomain.BaseDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            using var process = new Process { StartInfo = startInfo };
            if (!process.Start()) throw new InvalidOperationException($"無法啟動 FBNeo {arguments}。");
            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            // FBNeo 的 listinfo / listextrainfo 內容以 stdout 為主；部分版本可能將提示寫入 stderr。
            string output = stdout;
            if (string.IsNullOrWhiteSpace(output)) output = stderr;
            if (string.IsNullOrWhiteSpace(output))
                throw new InvalidDataException($"FBNeo {arguments} 沒有輸出資料。");
            return output.TrimStart('\uFEFF', '\u200B', '\r', '\n', ' ', '\t');
        }

        private static FBNeoDbRoot ParseDatabase(string xmlText, string extraText)
        {
            using var stringReader = new StringReader(xmlText);
            using var xmlReader = XmlReader.Create(stringReader, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreWhitespace = true
            });
            XDocument document = XDocument.Load(xmlReader, LoadOptions.None);
            XElement? header = document.Root?.Element("header");
            var root = new FBNeoDbRoot
            {
                RomStatusAvailable = true,
                DatabaseName = ChildValue(header, "name"),
                Description = ChildValue(header, "description"),
                Category = ChildValue(header, "category"),
                FBNeoVersion = ChildValue(header, "version"),
                Author = ChildValue(header, "author"),
                Homepage = ChildValue(header, "homepage"),
                Url = ChildValue(header, "url"),
                GeneratedDate = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            };

            var extraByName = ParseExtraInfo(extraText)
                .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Info).ToList(), StringComparer.OrdinalIgnoreCase);

            foreach (XElement gameElement in document.Root?.Elements("game") ?? Enumerable.Empty<XElement>())
            {
                string name = AttributeValue(gameElement, "name");
                if (string.IsNullOrWhiteSpace(name)) continue;
                var game = new FBNeoGameInfo
                {
                    Name = name,
                    Description = ChildValue(gameElement, "description"),
                    Year = ChildValue(gameElement, "year"),
                    Manufacturer = ChildValue(gameElement, "manufacturer"),
                    SourceFile = AttributeValue(gameElement, "sourcefile"),
                    Comment = ChildValue(gameElement, "comment"),
                    IsBios = AttributeValue(gameElement, "isbios").Equals("yes", StringComparison.OrdinalIgnoreCase),
                    CloneOf = AttributeValue(gameElement, "cloneof"),
                    RomOf = AttributeValue(gameElement, "romof")
                };

                XElement? video = gameElement.Element("video");
                if (video != null)
                {
                    game.Video = new FBNeoVideoInfo
                    {
                        Type = AttributeValue(video, "type"),
                        Orientation = AttributeValue(video, "orientation"),
                        Width = ParseInt(AttributeValue(video, "width")),
                        Height = ParseInt(AttributeValue(video, "height")),
                        AspectX = ParseInt(AttributeValue(video, "aspectx")),
                        AspectY = ParseInt(AttributeValue(video, "aspecty"))
                    };
                }

                XElement? driver = gameElement.Element("driver");
                if (driver != null)
                    game.Driver = new FBNeoDriverInfo { Status = AttributeValue(driver, "status") };

                foreach (XElement rom in gameElement.Elements("rom"))
                {
                    string romName = AttributeValue(rom, "name");
                    if (string.IsNullOrWhiteSpace(romName)) continue;
                    game.Roms.Add(new FBNeoRomInfo
                    {
                        Name = romName,
                        Merge = NullIfEmpty(AttributeValue(rom, "merge")),
                        Status = AttributeValue(rom, "status"),
                        Size = ParseLong(AttributeValue(rom, "size")),
                        CRC = AttributeValue(rom, "crc")
                    });
                }

                foreach (XElement sample in gameElement.Elements("sample"))
                {
                    string sampleName = AttributeValue(sample, "name");
                    if (!string.IsNullOrWhiteSpace(sampleName)) game.Samples.Add(sampleName);
                }

                if (extraByName.TryGetValue(name, out List<FBNeoExtraInfo>? extras))
                    game.ExtraInfo.AddRange(extras);

                root.Games.Add(game);
            }
            root.GameCount = root.Games.Count;
            return root;
        }

        private static List<(string Name, FBNeoExtraInfo Info)> ParseExtraInfo(string text)
        {
            var results = new List<(string, FBNeoExtraInfo)>();
            using var reader = new StringReader(text ?? string.Empty);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                string[] fields = line.Split('\t');
                if (fields.Length < 10) continue;
                string name = fields[0].Trim();
                if (string.IsNullOrWhiteSpace(name)) continue;
                results.Add((name, new FBNeoExtraInfo
                {
                    VisibleSize = CleanField(fields[1]),
                    AspectRatio = CleanField(fields[2]),
                    HardwareCode = CleanField(fields[3]),
                    HardwareDescription = CleanField(fields[4]),
                    WorkingStatus = ParseInt(CleanField(fields[5])),
                    MaxPlayers = ParseInt(CleanField(fields[6])),
                    GenreFlags = ParseInt(CleanField(fields[7])),
                    FamilyFlags = ParseInt(CleanField(fields[8])),
                    Comments = NullIfPlaceholder(CleanField(fields[9]))
                }));
            }
            return results;
        }

        private static string ChildValue(XElement? parent, string name) =>
            parent?.Element(name)?.Value?.Trim() ?? string.Empty;

        private static string AttributeValue(XElement element, string name) =>
            element.Attribute(name)?.Value?.Trim() ?? string.Empty;

        private static string CleanField(string value) =>
            (value ?? string.Empty).Trim().Trim('"');

        private static string NullIfPlaceholder(string value) =>
            string.Equals(value, "(null)", StringComparison.OrdinalIgnoreCase) ? string.Empty : value;

        private static string? NullIfEmpty(string value) =>
            string.IsNullOrWhiteSpace(value) ? null : value;

        private static int ParseInt(string value) =>
            int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result) ? result : 0;

        private static long ParseLong(string value) =>
            long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long result) ? result : 0L;
    }
}
