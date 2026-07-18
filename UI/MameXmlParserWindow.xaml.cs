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
        private string _jsonPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "mame_db.json");
        private CancellationTokenSource? _cts;

        public MameXmlParserWindow() => InitializeComponent();

        private void BtnBrowse_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog ofd = new OpenFileDialog { Filter = "XML files (*.xml)|*.xml" };
            if (ofd.ShowDialog() == true) TxtXmlPath.Text = ofd.FileName;
        }

        private async void BtnGenerate_Click(object sender, RoutedEventArgs e)
        {
            if (!File.Exists(TxtXmlPath.Text)) { MessageBox.Show("請選擇有效的 XML 檔案！"); return; }

            BtnGenerate.Visibility = Visibility.Collapsed;
            PbParse.Visibility = Visibility.Visible;
            TxtParserStatus.Text = "正在解析 XML...";
            //_cts = new CancellationTokenSource();

            try
            {
                string xmlPath = TxtXmlPath.Text;
                string TypePath = TxtCatIniPath.Text;
                string langPath = TxtLangIniPath.Text;
                // 執行解析流程

                var games = await Task.Run(() =>
                {
                    // 這裡執行解析
                    var list = ParseMameXml(xmlPath, null);

                    // 這裡執行 INI 補資料 (背景執行，不卡 UI)
                    if (File.Exists(TypePath)) ApplyTypeData(list, TypePath);
                    if (File.Exists(langPath)) ApplyLanguageData(list, langPath);

                    return list;
                });

                await SaveDbToJson(games, _jsonPath);
                MessageBox.Show("資料庫產生完成！");
                this.Close();
            }
            catch (OperationCanceledException)
            {
                if (File.Exists(_jsonPath)) File.Delete(_jsonPath);
                PbParse.Visibility = Visibility.Collapsed;
                BtnGenerate.Visibility = Visibility.Visible;
                TxtParserStatus.Text = "作業已取消。";
            }
            catch (Exception ex) // 處理儲存錯誤
            {
                MessageBox.Show(ex.Message);
                PbParse.Visibility = Visibility.Collapsed;
                BtnGenerate.Visibility = Visibility.Visible;
            }
            finally { _cts = null; }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            if (BtnGenerate.Visibility == Visibility.Collapsed)
            {
                var result = MessageBox.Show("確定終止產生 MAME 資料庫？", "確認", MessageBoxButton.YesNo);
                if (result == MessageBoxResult.Yes)
                {
                    _cts?.Cancel(); // 觸發中斷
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

                        var gameInfo = new MameGameInfo
                        {
                            Name = name,
                            ParentName = cloneof,
                            Source = romOf,
                            PlatformName = "Arcade" // MAME 預設為 Arcade
                        };

                        // 進入 machine 內部讀取描述、年份、公司
                        using (XmlReader subReader = reader.ReadSubtree())
                        {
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
                                    }
                                }
                            }
                            games.Add(gameInfo);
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
        private void ApplyTypeData(List<MameGameInfo> games, string iniPath)
        {
            //Debug.WriteLine($"開始解析 INI: {iniPath}"); // 檢查路徑是否正確
            string currentType = "";
            foreach (var line in File.ReadLines(iniPath))
            {
                //Debug.WriteLine($"讀取行: {line}");
                string trimmedLine = line.Trim();
                if (string.IsNullOrWhiteSpace(trimmedLine)) continue;

                if (trimmedLine.StartsWith("[") && trimmedLine.EndsWith("]"))
                {
                    currentType = trimmedLine.Substring(1, trimmedLine.Length - 2);
                }
                else
                {
                    var game = games.FirstOrDefault(g => g.Name.Equals(trimmedLine, StringComparison.OrdinalIgnoreCase));
                    if (game != null) game.Type = currentType;
                }
            }
        }
        private void ApplyLanguageData(List<MameGameInfo> games, string iniPath)
        {
            string currentLanguage = "";
            foreach (var line in File.ReadLines(iniPath))
            {
                string trimmedLine = line.Trim();
                if (string.IsNullOrWhiteSpace(trimmedLine)) continue;

                if (trimmedLine.StartsWith("[") && trimmedLine.EndsWith("]"))
                {
                    currentLanguage = trimmedLine.Substring(1, trimmedLine.Length - 2);
                }
                else
                {
                    var game = games.FirstOrDefault(g => g.Name.Equals(trimmedLine, StringComparison.OrdinalIgnoreCase));
                    if (game != null) game.Language = currentLanguage;
                }
            }
        }
    }
}