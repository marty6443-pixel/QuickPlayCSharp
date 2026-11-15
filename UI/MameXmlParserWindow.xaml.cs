using Microsoft.Win32;
using QuickPlayCSharp.Core;
using QuickPlayCSharp.Models;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Xml;

namespace QuickPlayCSharp.UI
{
    public partial class MameXmlParserWindow : Window
    {
        private CancellationTokenSource _cts = new CancellationTokenSource();

        private string _jsonPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "mame_db.json");
        public MameXmlParserWindow()
        {
            InitializeComponent();
            ChkUseMameExe_Changed(this, new RoutedEventArgs());
            LoadExistingDbInfo(); // 初始化時呼叫
        }
        private void LoadExistingDbInfo()
        {
            if (File.Exists(_jsonPath))
            {
                string jsonString = File.ReadAllText(_jsonPath);
                var db = JsonSerializer.Deserialize<MameDbRoot>(jsonString);
                if (db != null)
                {
                    TxtDbVersionMame.Text = db.MameVersion;
                    TxtDbVersionLang.Text = db.LanguageVersion;
                    TxtDbVersionCat.Text = db.CategoryVersion;
                }
            }
        }
        private void ChkUseMameExe_Changed(object sender, RoutedEventArgs e)
        {
            if (LblXmlPath == null || TxtXmlPath == null) return;

            bool useMameExe = ChkUseMameExe.IsChecked == true;
            LblXmlPath.Text = useMameExe
                ? LocalizationManager.GetString("Mame_ExeFileLabel")
                : LocalizationManager.GetString("Mame_XmlFileLabel");
            TxtXmlPath.ToolTip = useMameExe
                ? LocalizationManager.GetString("Mame_ExeToolTip")
                : LocalizationManager.GetString("Mame_XmlToolTip");
        }

        private void BtnGenerate_Click(object sender, RoutedEventArgs e)
        {
            _ = GenerateDatabaseAsync();
        }

        private async Task GenerateDatabaseAsync()
        {
            bool useMameExe = ChkUseMameExe.IsChecked == true;
            string inputPath = TxtXmlPath.Text.Trim();
            string xmlPath = inputPath;
            string? generatedXmlPath = null;

            if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
            {
                TopmostMessageBox.Show(useMameExe
                    ? LocalizationManager.GetString("Mame_InvalidExe")
                    : LocalizationManager.GetString("Mame_InvalidXml"));
                return;
            }

            if (useMameExe && !string.Equals(Path.GetExtension(inputPath), ".exe", StringComparison.OrdinalIgnoreCase))
            {
                TopmostMessageBox.Show(LocalizationManager.GetString("Mame_ExeRequired"));
                return;
            }

            BtnGenerate.Visibility = Visibility.Collapsed;
            PbParse.Visibility = Visibility.Visible;
            PbParse.Value = 0;
            TxtParserStatus.Visibility = Visibility.Visible;
            TxtParserStatus.Text = useMameExe
                ? LocalizationManager.GetString("Mame_StatusUsingExe")
                : LocalizationManager.GetString("Mame_StatusParsing");

            string catPath = TxtCatIniPath.Text.Trim();
            string langPath = TxtLangIniPath.Text.Trim();
            var token = _cts.Token;

            try
            {
                if (useMameExe)
                {
                    // MAME XML 僅供本次解析使用，放在 GPC 的 temp 資料夾，不寫入 dats。
                    string tempDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "temp");
                    Directory.CreateDirectory(tempDirectory);
                    xmlPath = Path.Combine(tempDirectory, "mame.xml");
                    generatedXmlPath = xmlPath;
                    await GenerateMameXmlAsync(inputPath, xmlPath, token);
                    token.ThrowIfCancellationRequested();

                    if (!File.Exists(xmlPath) || new FileInfo(xmlPath).Length == 0)
                        throw new InvalidOperationException(LocalizationManager.GetString("Mame_InvalidGeneratedXml"));

                    // 先讀取根節點，確認產生的檔案是有效的 MAME XML。
                    _ = GetMameXmlVersion(xmlPath);
                }

                TxtParserStatus.Text = LocalizationManager.GetString("Mame_StatusParsingXml");
                token.ThrowIfCancellationRequested();

                string mameVer = GetMameXmlVersion(xmlPath);
                string langVer = GetIniVersion(langPath);
                string catVer = GetIniVersion(catPath);

                int totalGames = await Task.Run(() => GetTotalGames(xmlPath), token);
                if (totalGames <= 0)
                    throw new InvalidDataException(LocalizationManager.GetString("Mame_NoMachineEntries"));

                IProgress<int> progress = new Progress<int>(value => PbParse.Value = Math.Min(value, 100));
                var games = await Task.Run(() =>
                {
                    var list = ParseMameXml(xmlPath, new Progress<int>(p =>
                    {
                        int percent = (int)((p / (double)totalGames) * 40);
                        progress.Report(percent);
                    }));

                    if (File.Exists(catPath))
                    {
                        TxtParserStatus.Dispatcher.Invoke(() => TxtParserStatus.Text = LocalizationManager.GetString("Mame_StatusParsingCategory"));
                        ApplyTypeData(list, catPath, new Progress<int>(p =>
                        {
                            int percent = 40 + (int)((p / (double)totalGames) * 30);
                            progress.Report(percent);
                        }), token);
                    }

                    if (File.Exists(langPath))
                    {
                        TxtParserStatus.Dispatcher.Invoke(() => TxtParserStatus.Text = LocalizationManager.GetString("Mame_StatusParsingLanguage"));
                        ApplyLanguageData(list, langPath, new Progress<int>(p =>
                        {
                            int percent = 70 + (int)((p / (double)totalGames) * 30);
                            progress.Report(percent);
                        }), token);
                    }

                    token.ThrowIfCancellationRequested();
                    return list;
                }, token);

                token.ThrowIfCancellationRequested();
                PbParse.Value = 100;
                TxtParserStatus.Text = LocalizationManager.GetString("Mame_StatusGenerateDb");

                var db = new MameDbRoot
                {
                    MameVersion = mameVer,
                    LanguageVersion = langVer,
                    CategoryVersion = catVer,
                    Games = games
                };

                Directory.CreateDirectory(Path.GetDirectoryName(_jsonPath)!);
                await SaveDbToJson(db, _jsonPath);
                TxtDbVersionMame.Text = mameVer;
                TxtDbVersionLang.Text = langVer;
                TxtDbVersionCat.Text = catVer;

                TopmostMessageBox.Show(LocalizationManager.GetString("Mame_Complete"));
                Close();
            }
            catch (OperationCanceledException)
            {
                TxtParserStatus.Text = LocalizationManager.GetString("Mame_StatusCancelled");
            }
            catch (Exception ex)
            {
                TopmostMessageBox.Show(
                    string.Format(LocalizationManager.GetString("Mame_GenerateFailed"), ex.Message),
                    LocalizationManager.GetString("Mame_Title"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                TxtParserStatus.Text = LocalizationManager.GetString("Mame_StatusFailed");
            }
            finally
            {
                // 只刪除本次由 mame.exe 產生的 XML；使用者指定的既有 XML 不會刪除。
                if (!string.IsNullOrWhiteSpace(generatedXmlPath))
                {
                    try { if (File.Exists(generatedXmlPath)) File.Delete(generatedXmlPath); }
                    catch { /* 暫存檔若仍被外部程序占用，保留檔案但不影響 UI 收尾。 */ }
                }
                PbParse.Visibility = Visibility.Collapsed;
                BtnGenerate.Visibility = Visibility.Visible;
            }
        }

        private async Task GenerateMameXmlAsync(string mameExePath, string xmlOutputPath, CancellationToken token)
        {
            TxtParserStatus.Text = LocalizationManager.GetString("Mame_StatusGeneratingXml");
            PbParse.IsIndeterminate = true;

            string? outputDirectory = Path.GetDirectoryName(xmlOutputPath);
            if (!string.IsNullOrEmpty(outputDirectory)) Directory.CreateDirectory(outputDirectory);

            var startInfo = new ProcessStartInfo
            {
                FileName = mameExePath,
                Arguments = "-listxml",
                WorkingDirectory = Path.GetDirectoryName(mameExePath) ?? AppDomain.CurrentDomain.BaseDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            // 使用唯一暫存檔，並確保輸出串流關閉後才讀取／搬移檔案。
            string tempXmlPath = Path.Combine(
                outputDirectory ?? AppDomain.CurrentDomain.BaseDirectory,
                $"mame_{Guid.NewGuid():N}.xml.tmp");
            try
            {
                using var process = new Process { StartInfo = startInfo };
                if (!process.Start()) throw new InvalidOperationException(LocalizationManager.GetString("Mame_CannotStartExe"));

                Task<string> readErrorTask = process.StandardError.ReadToEndAsync();
                using (var outputStream = new FileStream(tempXmlPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536, useAsync: true))
                {
                    Task copyOutputTask = process.StandardOutput.BaseStream.CopyToAsync(outputStream);
                    using (token.Register(() =>
                    {
                        try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
                    }))
                    {
                        // 必須等待 MAME 結束，且 stdout 全部寫完，才關閉檔案。
                        await Task.WhenAll(copyOutputTask, process.WaitForExitAsync());
                    }
                    token.ThrowIfCancellationRequested();
                    await outputStream.FlushAsync(token);
                } // 關閉 tempXmlPath，避免後續驗證或 File.Move 遇到本程式自己的檔案鎖。

                string errorText = await readErrorTask;
                if (process.ExitCode != 0)
                    throw new InvalidOperationException(string.Format(
                        LocalizationManager.GetString("Mame_ProcessFailed"),
                        process.ExitCode,
                        errorText.Trim()));

                var tempInfo = new FileInfo(tempXmlPath);
                if (!tempInfo.Exists || tempInfo.Length == 0)
                    throw new InvalidDataException(string.Format(
                        LocalizationManager.GetString("Mame_ListXmlEmpty"),
                        string.IsNullOrWhiteSpace(errorText) ? string.Empty : "\n" + errorText.Trim()));

                // 驗證完整 XML 與版本資訊，成功後才替換正式檔案。
                string generatedVersion = GetMameXmlVersion(tempXmlPath);
                if (string.IsNullOrWhiteSpace(generatedVersion) || generatedVersion == LocalizationManager.GetString("Mame_Unknown"))
                    throw new InvalidDataException(LocalizationManager.GetString("Mame_NoVersionInXml"));

                File.Move(tempXmlPath, xmlOutputPath, overwrite: true);
            }
            finally
            {
                PbParse.IsIndeterminate = false;
                try { if (File.Exists(tempXmlPath)) File.Delete(tempXmlPath); } catch { }
            }
        }

        // 輔助方法：計算總量[cite: 1]
        private int GetTotalGames(string xmlPath)
        {
            int count = 0;

            // 1. 建立並設定 XmlReaderSettings 以允許 DTD 處理
            XmlReaderSettings settings = new XmlReaderSettings();
            settings.DtdProcessing = DtdProcessing.Parse;

            // 2. 將 settings 傳入 Create 方法
            using (XmlReader reader = XmlReader.Create(xmlPath, settings))
            {
                while (reader.Read())
                {
                    if (reader.NodeType == XmlNodeType.Element && reader.Name == "machine")
                        count++;
                }
            }
            return count;
        }

        // 輔助方法：統一處理 INI 的進度回報
        private void ApplyDataWithProgress(List<MameGameInfo> games, string path, Action<int> reportProgress, Action<List<MameGameInfo>, string> applyAction)
        {
            // 將 progress 回報邏輯整合進去
            applyAction(games, path);
            reportProgress(games.Count); // 回報完成
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            if (BtnGenerate.Visibility == Visibility.Collapsed)
            {
                var result = TopmostMessageBox.Show(
                    LocalizationManager.GetString("Mame_TerminateConfirm"),
                    LocalizationManager.GetString("Mame_Confirm"),
                    MessageBoxButton.YesNo);
                if (result == MessageBoxResult.Yes)
                {
                    _cts.Cancel(); // 觸發取消訊號！背景工作會在下一次檢查點自動停止
                    this.Close();
                }
            }
            else
            {
                this.Close();
            }
        }

        private void BtnBrowseFile_Click(object sender, RoutedEventArgs e)
        {
            bool useMameExe = ChkUseMameExe.IsChecked == true;
            string? selectedPath = PathBrowserHelper.BrowseFile(
                TxtXmlPath.Text,
                useMameExe
                    ? $"{LocalizationManager.GetString("Mame_ExeFilter")}|*.exe|{LocalizationManager.GetString("Mame_AllFilesFilter")}|*.*"
                    : $"{LocalizationManager.GetString("Mame_XmlFilter")}|*.xml|{LocalizationManager.GetString("Mame_AllFilesFilter")}|*.*",
                useMameExe
                    ? LocalizationManager.GetString("Mame_SelectExeDialog")
                    : LocalizationManager.GetString("Mame_SelectXmlDialog"));

            if (selectedPath != null)
                TxtXmlPath.Text = selectedPath;
        }
        private void BtnBrowseLangIni_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFile(
                TxtLangIniPath.Text,
                $"{LocalizationManager.GetString("Mame_IniFilter")}|*.ini|{LocalizationManager.GetString("Mame_AllFilesFilter")}|*.*",
                LocalizationManager.GetString("Mame_SelectLanguageIni"));

            if (selectedPath != null)
                TxtLangIniPath.Text = selectedPath;
        }

        private void BtnBrowseCatIni_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFile(
                TxtCatIniPath.Text,
                $"{LocalizationManager.GetString("Mame_IniFilter")}|*.ini|{LocalizationManager.GetString("Mame_AllFilesFilter")}|*.*",
                LocalizationManager.GetString("Mame_SelectCategoryIni"));

            if (selectedPath != null)
                TxtCatIniPath.Text = selectedPath;
        }
        private List<MameGameInfo> ParseMameXml(string xmlPath, IProgress<int>? progress)
        {
            var games = new List<MameGameInfo>();
            int count = 0; // 追蹤已處理數量

            // 1. 建立設定物件
            XmlReaderSettings settings = new XmlReaderSettings();

            // 2. 允許 DTD 處理
            settings.DtdProcessing = DtdProcessing.Parse;

            // 3. 將 settings 傳入 XmlReader.Create
            using (XmlReader reader = XmlReader.Create(xmlPath, settings))
            {
                while (reader.Read())
                {
                    // ... 原本的解析邏輯 ...
                    if (reader.NodeType == XmlNodeType.Element && reader.Name == "machine")
                    {
                        string name = reader.GetAttribute("name") ?? "";
                        string cloneof = reader.GetAttribute("cloneof") ?? ""; // 修正為 cloneof
                        string romOf = reader.GetAttribute("romof") ?? "";     // 新增 romof 獲取

                        string isBiosAttr = reader.GetAttribute("isbios") ?? "no";
                        string isDeviceAttr = reader.GetAttribute("isdevice") ?? "no";
                        string isMechAttr = reader.GetAttribute("ismechanical") ?? "no"; 
                        string isRunnableAttr = reader.GetAttribute("runnable") ?? "yes";

                        var gameInfo = new MameGameInfo
                        {
                            Name = name,
                            ParentName = cloneof,
                            Source = romOf,
                            PlatformName = "Arcade", // MAME 預設為 Arcade
                            IsBios = (isBiosAttr == "yes"),
                            IsDevice = (isDeviceAttr == "yes"),
                            IsMechanical = (isMechAttr == "yes"),
                            IsRunnable = (isRunnableAttr == "yes")
                        };

                        // 進入 machine 內部讀取描述、年份、公司
                        using (XmlReader subReader = reader.ReadSubtree())
                        {
                            bool hasRom = false;
                            bool hasDisk = false;

                            while (subReader.Read())
                            {
                                if (subReader.NodeType == XmlNodeType.Element)
                                {
                                    switch (subReader.Name)
                                    {
                                        case "description": gameInfo.Title = subReader.ReadElementContentAsString(); break;
                                        case "year": gameInfo.Year = subReader.ReadElementContentAsString(); break;
                                        case "manufacturer": gameInfo.Company = subReader.ReadElementContentAsString(); break;
                                        case "driver": gameInfo.Status = subReader.GetAttribute("status") ?? "good"; break;
                                        case "rom": 
                                            hasRom = true; 
                                            gameInfo.Roms.Add(new MameGameInfo.RomInfo
                                            {
                                                Name = subReader.GetAttribute("name") ?? "",
                                                Status = subReader.GetAttribute("status") ?? "good"
                                            });
                                            break; // 偵測到 rom 標籤
                                        case "disk":
                                            hasDisk = true;
                                            gameInfo.DiskName = subReader.GetAttribute("name") ?? "";
                                            break;
                                    }
                                }
                            }
                            if (!hasRom && !hasDisk)
                            {
                                gameInfo.NoROMDISK = true; // 若兩者皆無，則標記為 True
                            }
                            gameInfo.IsAllNoDump = !gameInfo.Roms.Any(r => !string.Equals(r.Status, "nodump", StringComparison.OrdinalIgnoreCase));
                            games.Add(gameInfo);
                            count++;
                            progress?.Report(count);
                        }
                    }
                }
            }
            return games;
        }
        private async Task SaveDbToJson(object data, string filePath)
        {
            try
            {
                // 使用序列化選項讓輸出的 JSON 易讀 (縮排)
                var options = new JsonSerializerOptions { WriteIndented = true };

                // 將資料轉換成 JSON 字串並寫入檔案
                string jsonString = JsonSerializer.Serialize(data, options);
                File.WriteAllText(filePath, jsonString);
            }
            catch (Exception ex)
            {
                throw new Exception(string.Format(LocalizationManager.GetString("Mame_SaveDbFailed"), ex.Message));
            }
        }
        private void ApplyTypeData(List<MameGameInfo> games, string iniPath, IProgress<int> progress, CancellationToken token)
        {
            //Debug.WriteLine($"開始解析 INI: {iniPath}"); // 檢查路徑是否正確
            int processedCount = 0;
            string currentType = "";
            foreach (var line in File.ReadLines(iniPath))
            {
                if (token.IsCancellationRequested) return;

                //Debug.WriteLine($"讀取行: {line}");
                string trimmedLine = line.Trim();
                if (string.IsNullOrWhiteSpace(trimmedLine)) continue;

                if (trimmedLine.StartsWith("[") && trimmedLine.EndsWith("]"))
                {
                    currentType = trimmedLine.Substring(1, trimmedLine.Length - 2);
                    string prefix = "Arcade: ";
                    if (currentType.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        currentType = currentType.Substring(prefix.Length).Trim();
                    }
                }
                else
                {
                    var game = games.FirstOrDefault(g => g.Name.Equals(trimmedLine, StringComparison.OrdinalIgnoreCase));
                    if (game != null)
                    {
                        game.Type = currentType;
                        processedCount++;
                        // 每處理一定數量回報一次，避免 UI 鎖死
                        if (processedCount % 100 == 0) progress.Report(processedCount);
                    }
                }
            }
        }
        private void ApplyLanguageData(List<MameGameInfo> games, string iniPath, IProgress<int> progress, CancellationToken token)
        {
            int processedCount = 0;
            string currentLanguage = "";
            foreach (var line in File.ReadLines(iniPath))
            {
                if (token.IsCancellationRequested) return;

                string trimmedLine = line.Trim();
                if (string.IsNullOrWhiteSpace(trimmedLine)) continue;

                if (trimmedLine.StartsWith("[") && trimmedLine.EndsWith("]"))
                {
                    currentLanguage = trimmedLine.Substring(1, trimmedLine.Length - 2);
                }
                else
                {
                    var game = games.FirstOrDefault(g => g.Name.Equals(trimmedLine, StringComparison.OrdinalIgnoreCase));
                    if (game != null)
                    {
                        game.Language = currentLanguage;
                        processedCount++;
                        // 每處理一定數量回報一次，避免 UI 鎖死
                        if (processedCount % 100 == 0) progress.Report(processedCount);
                    }
                }
            }
        }
        private string GetMameXmlVersion(string xmlPath)
        {
            // 1. 建立並設定 XmlReaderSettings 以允許 DTD 處理
            XmlReaderSettings settings = new XmlReaderSettings();
            settings.DtdProcessing = DtdProcessing.Parse;

            // 2. 將 settings 傳入 Create 方法
            using (XmlReader reader = XmlReader.Create(xmlPath, settings))
            {
                while (reader.Read())
                {
                    if (reader.Name == "mame" && reader.NodeType == XmlNodeType.Element)
                    {
                        string? build = reader.GetAttribute("build"); // 修正型別宣告
                        return (!string.IsNullOrEmpty(build) && build.Length >= 5) ? build.Substring(0, 5) : LocalizationManager.GetString("Mame_Unknown");
                    }
                }
            }
            return LocalizationManager.GetString("Mame_Unknown");
        }

        private string GetIniVersion(string iniPath)
        {
            if (!File.Exists(iniPath)) return LocalizationManager.GetString("Mame_NotCreated");

            // 讀取第五行 (索引為 4)
            var lines = File.ReadAllLines(iniPath);
            if (lines.Length >= 5)
            {
                string line = lines[4]; // 取得第五行
                                        // 範例行: ;; languages.ini 0.287 / ...
                                        // 我們用 '/' 來切分，或者直接尋找數字格式
                var parts = line.Split(' ');

                // 搜尋陣列中第一個符合版本格式 (例如: 0.287) 的字串
                foreach (var part in parts)
                {
                    // 檢查是否為版本號 (簡單判斷: 是否包含 '.')
                    if (part.Contains(".") && char.IsDigit(part[0]))
                    {
                        return part;
                    }
                }
            }
            return LocalizationManager.GetString("Mame_Unknown");
        }
    }
}