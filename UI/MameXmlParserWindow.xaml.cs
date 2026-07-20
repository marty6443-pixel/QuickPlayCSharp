using Microsoft.Win32;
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
        private void BtnBrowse_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog ofd = new OpenFileDialog { Filter = "XML files (*.xml)|*.xml" };
            if (ofd.ShowDialog() == true) TxtXmlPath.Text = ofd.FileName;
        }

        // 在 BtnGenerate_Click 中修改流程
        private async void BtnGenerate_Click(object sender, RoutedEventArgs e)
        {
            if (!File.Exists(TxtXmlPath.Text)) { MessageBox.Show("請選擇有效的 XML 檔案！"); return; }

            BtnGenerate.Visibility = Visibility.Collapsed;
            PbParse.Visibility = Visibility.Visible;
            TxtParserStatus.Text = "解析中...";

            string xmlPath = TxtXmlPath.Text;
            string catPath = TxtCatIniPath.Text;
            string langPath = TxtLangIniPath.Text;

            var token = _cts.Token; // 取得 Token

            try
            {
                // 1. 取得 XML 版本
                string mameVer = GetMameXmlVersion(xmlPath);
                // 2. 取得 INI 版本 (這裡共用一個解析方法，參數傳入路徑)
                string langVer = GetIniVersion(langPath);
                string catVer = GetIniVersion(catPath);

                // 1. 先計算總數以精確計算百分比
                int totalGames = await Task.Run(() => GetTotalGames(xmlPath));

                // 2. 建立進度回報機制
                var progress = new Progress<int>(value => {
                    PbParse.Value = Math.Min(value, 100);
                });

                var games = await Task.Run(() =>
                {
                    //token.ThrowIfCancellationRequested();
                    // 階段一：解析 XML (0% - 40%)
                    var list = ParseMameXml(xmlPath, new Progress<int>(p => {
                        int percent = (int)((p / (double)totalGames) * 40);
                        ((IProgress<int>)progress).Report(percent);
                    }));

                    //token.ThrowIfCancellationRequested();
                    // 階段二：解析 Category INI (40% - 70%)
                    if (File.Exists(catPath))
                    {
                        // 這裡直接呼叫 ApplyTypeData，但你在該方法內部也需要修改以支援 IProgress
                        ApplyTypeData(list, catPath, new Progress<int>(p => {
                            int percent = 40 + (int)((p / (double)totalGames) * 30);
                            ((IProgress<int>)progress).Report(percent);
                        }), token);
                    }
                    //token.ThrowIfCancellationRequested();
                    // 階段三：解析 Language INI (70% - 100%)
                    if (File.Exists(langPath))
                    {
                        // 這裡直接呼叫 ApplyLanguageeData，但你在該方法內部也需要修改以支援 IProgress
                        ApplyLanguageData(list, langPath, new Progress<int>(p => {
                            int percent = 70 + (int)((p / (double)totalGames) * 30);
                            ((IProgress<int>)progress).Report(percent);
                        }), token);
                    }

                    return list;
                }, token);

                if (token.IsCancellationRequested) return;

                PbParse.Value = 100;
                TxtParserStatus.Text = "解析完成！開始產生資料庫";

                // 3. 封裝資料並儲存
                var db = new MameDbRoot
                {
                    MameVersion = mameVer,
                    LanguageVersion = langVer,
                    CategoryVersion = catVer,
                    Games = games
                };

                await SaveDbToJson(db, _jsonPath);
                // 4. 更新 UI 顯示
                TxtDbVersionMame.Text = mameVer;
                TxtDbVersionLang.Text = langVer;
                TxtDbVersionCat.Text = catVer;

                MessageBox.Show("資料庫產生完成！");
                this.Close();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message); }
            finally { PbParse.Visibility = Visibility.Collapsed; BtnGenerate.Visibility = Visibility.Visible; }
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
                var result = MessageBox.Show("確定終止產生 MAME 資料庫？", "確認", MessageBoxButton.YesNo);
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
            var ofd = new Microsoft.Win32.OpenFileDialog { Filter = "XML files (*.xml)|*.xml" };
            if (ofd.ShowDialog() == true) TxtXmlPath.Text = ofd.FileName;
        }

        private void BtnBrowseFolder_Click(object sender, RoutedEventArgs e)
        {
            // 使用 Windows Forms 的 FolderBrowserDialog
            using (var fbd = new System.Windows.Forms.FolderBrowserDialog())
            {
                if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    TxtSoftlistFolder.Text = fbd.SelectedPath;
                }
            }
        }
        private void BtnBrowseLangIni_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog openFileDialog = new OpenFileDialog();
            openFileDialog.Filter = "INI files (*.ini)|*.ini|All files (*.*)|*.*";
            if (openFileDialog.ShowDialog() == true)
            {
                TxtLangIniPath.Text = openFileDialog.FileName;
            }
        }

        private void BtnBrowseCatIni_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog openFileDialog = new OpenFileDialog();
            openFileDialog.Filter = "INI files (*.ini)|*.ini|All files (*.*)|*.*";
            if (openFileDialog.ShowDialog() == true)
            {
                TxtCatIniPath.Text = openFileDialog.FileName;
            }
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
                throw new Exception($"儲存資料庫時發生錯誤: {ex.Message}");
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
                        return (!string.IsNullOrEmpty(build) && build.Length >= 5) ? build.Substring(0, 5) : "未知";
                    }
                }
            }
            return "未知";
        }

        private string GetIniVersion(string iniPath)
        {
            if (!File.Exists(iniPath)) return "尚未建立";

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
            return "未知";
        }
    }
}