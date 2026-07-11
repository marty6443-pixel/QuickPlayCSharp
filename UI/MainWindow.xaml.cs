using QuickPlayCSharp.Core;
using QuickPlayCSharp.Data; // 確保有引用 Data 命名空間來使用 ConfigRepository
using QuickPlayCSharp.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics; // 確保 Process 可以使用
using System.IO;
using System.Runtime.Intrinsics.Arm;
using System.Security.Policy;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace QuickPlayCSharp.UI
{
    public partial class MainWindow : Window
    {
        // ⬇️ 【新增】用來儲存完整掃描結果的全域清單
        private List<GameRom> _allScannedRoms = new List<GameRom>();
        private bool _isInitializing = true; // 🎯 預設為 true，代表程式正在開機初始化中
        // ⭕ 用來暫存按下「資料編輯」那一瞬間的原始資料 JSON 備份
        private string _romsBackupJson = string.Empty;
        private bool _isEditingMode = false; // 紀錄目前是否為編輯狀態
        private string _editingCellOriginalValue = string.Empty; // 🎯 記憶體防線：點擊進入儲存格時，用來暫存那一格的原始字串
        private bool _isSavingToDisk = false; // 💾 硬碟防撞安全鎖：當正在寫入 JSON 快取時，此值為 true
        // ⭕ 存放從 type.txt 讀取出來的所有遊戲類型
        private List<string> _gameTypes = new List<string>();
        // ⭕ 存放從 language.txt 讀取出來的所有語言種類
        private List<string> _languages = new List<string>();
        // 1. 在 MainWindow 類別內宣告一個用來記錄「目前使用者新增了哪些自訂平台」的清單
        private List<CustomPlatformConfig> _customPlatforms = new List<CustomPlatformConfig>();
        // ⭕ 用來持久化紀錄最後選擇遊戲的路徑檔（放到軟體執行目錄下）
        private readonly string _lastSelectedRomPathFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "last_selected_rom.txt");
        // ⭕ 連續按鍵搜尋緩衝區
        private string _searchPrefixBuffer = string.Empty;
        // ⭕ 用來倒數清空緩衝區的計時器
        private System.Windows.Threading.DispatcherTimer? _searchResetTimer;
        // 為了方便 JSON 記憶儲存，我們定義一個簡單的結構（可以放在 MainWindow.xaml.cs 最下面或獨立檔案）
        private List<CustomSeriesConfig> _customSeries = new List<CustomSeriesConfig>();
        private readonly string _seriesConfigPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "series_configs.json");
        // 🌟【全域變數宣告】：加上完整前綴，劃清界線
        private System.Windows.Forms.NotifyIcon? _notifyIcon;
        // 🎯 記住當前是否處於搜尋模式，以及當時的搜尋條件
        private bool _isSearching = false;
        private string _currentSearchCriteria = "";
        private string _currentSearchKeyword = "";
        public class CustomPlatformConfig
        {
            public string Category { get; set; } = string.Empty;     // 四大大類之一
            public string PlatformName { get; set; } = string.Empty; // 平台名稱 (例如: NES)

            // ⭕ 【升級】支援多個掃描資料夾與多個允許的副檔名
            public List<string> ScanDirectories { get; set; } = new List<string>();
            public List<string> AllowedExtensions { get; set; } = new List<string>();

            // 平台下擁有的多個模擬器清單
            public List<QuickPlayCSharp.Models.Emulator> Emulators { get; set; } = new List<QuickPlayCSharp.Models.Emulator>();
            public string DefaultEmulatorId { get; set; } = string.Empty;
            // 🎯 新增：儲存該平台專屬的圖示路徑，預設為 series.ico
            public string PlatformIcon { get; set; } = "UI/icons/series.ico";
        }
        public class CustomSeriesConfig
        {
            public string SeriesName { get; set; } = string.Empty; // 系列名稱
            public string SeriesIcon { get; set; } = "UI/icons/series.ico"; // 系列圖示，預設為 series.ico
        }
        private readonly string _cachePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "roms_cache.json");
        // ⭕ 用來記錄轉生前，使用者到底點在左邊樹狀圖的哪一個節點 Tag 上
        private string _savedTargetTag = string.Empty;

        public class WindowSettings
        {
            public double Width { get; set; } = 1024;  // 預設寬度
            public double Height { get; set; } = 768;   // 預設高度
            public double Left { get; set; } = 100;    // 預設左邊界
            public double Top { get; set; } = 100;     // 預設上邊界
            public WindowState State { get; set; } = WindowState.Normal; // 視窗狀態
        }

        public MainWindow()
        {
            InitializeComponent();

            // 💡【全新加入】：開機立刻還原上一次的視窗大小與位置
            LoadWindowSettings();

            // ⬇️ 【新增】綁定左邊 TreeView 的點擊事件
            PlatformTreeView.SelectedItemChanged += PlatformTreeView_SelectedItemChanged;
            RomDataGrid.CellEditEnding += RomDataGrid_CellEditEnding;
            RomDataGrid.PreviewKeyDown += RomDataGrid_HorizontalPreviewKeyDown;
            // ⭕ 全新監聽：當右邊表格選取的遊戲改變時，立刻紀錄
            RomDataGrid.SelectionChanged += RomDataGrid_SelectionChanged;
            // ⭕ 全域註冊：只要在這個視窗內，不管是選中樹狀圖還是表格，按鍵事件都會先給我們攔截
            this.KeyDown += MainWindow_KeyDown;
            // ⭕ 全新綁定：當使用者在右邊遊戲區域按下鍵盤按鍵時觸發
            RomDataGrid.KeyDown += RomDataGrid_KeyDown;
            // ⭕ 初始化計時器：1 秒內沒有再按鍵，就自動把搜尋字串洗掉，重新開始計數
            _searchResetTimer = new System.Windows.Threading.DispatcherTimer();
            _searchResetTimer.Interval = TimeSpan.FromSeconds(1.0); // 緩衝時間可自由調整（如 1.0 秒或 0.8 秒）
            _searchResetTimer.Tick += (s, e) =>
            {
                _searchPrefixBuffer = string.Empty; // 倒數結束，清空緩衝
                _searchResetTimer.Stop();           // 關閉計時
            };
            // ==========================================================
            // 🌟【核心常駐】：初始化右下角通知區域 Icon
            // ==========================================================
            InitNotifyIcon();

        }
        public MainWindow(string savedTag) : this()
        {
            _savedTargetTag = savedTag;
        }

        // ?? 【核心新增】當視窗一打開，全自動載入快取 ??
        // ?? 【核心新增】當視窗一打開，全自動載入快取 ??
        // 🎯【終極核心開機引擎】：完美融合群組磁鐵排序與經典系列開機防線
        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            // ================= 1. 載入自訂平台與模擬器配置 =================
            // ⭕ 1. 定義 dats 資料夾的絕對路徑
            string datsFolder = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats");

            // 防呆：如果 dats 資料夾還不存在，程式一啟動就先全自動幫你建立好！
            if (!System.IO.Directory.Exists(datsFolder))
            {
                System.IO.Directory.CreateDirectory(datsFolder);
            }

            // ⭕【全新加入】：載入自訂遊戲類型庫
            string typeFilePath = System.IO.Path.Combine(datsFolder, "type.txt");
            try
            {
                if (System.IO.File.Exists(typeFilePath))
                {
                    // 按行讀取所有類型，並剔除空白行
                    _gameTypes = System.IO.File.ReadAllLines(typeFilePath)
                                            .Select(line => line.Trim())
                                            .Where(line => !string.IsNullOrEmpty(line))
                                            .ToList();
                }
                else
                {
                    // 防呆：如果檔案不存在，給幾個預設基本款
                    _gameTypes = new List<string> { "Action", "Adventure", "Platform", "RPG", "Shooter" };
                }

                // 🔥 關鍵：把讀好的清單，直接綁定給 DataGrid 的下拉選單資料源
                RomTypeComboBoxColumn.ItemsSource = _gameTypes;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"載入 type.txt 失敗: {ex.Message}");
            }
            // ⭕ 在 Window_Loaded 裡接著補上：載入自訂語言庫
            string languageFilePath = System.IO.Path.Combine(datsFolder, "language.txt");
            try
            {
                if (System.IO.File.Exists(languageFilePath))
                {
                    // 按行讀取所有語言，並剔除空白行
                    _languages = System.IO.File.ReadAllLines(languageFilePath)
                                               .Select(line => line.Trim())
                                               .Where(line => !string.IsNullOrEmpty(line))
                                               .ToList();
                }
                else
                {
                    // 防呆：如果檔案不存在，給幾個預設基本款
                    _languages = new List<string> { "Chinese", "English", "Japanese", "Korean" };
                }

                // 🔥 關鍵：把讀好的語言清單，綁定給 DataGrid 的語言下拉選單資料源
                RomLanguageComboBoxColumn.ItemsSource = _languages;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"載入 language.txt 失敗: {ex.Message}");
            }
            // 2. 將 JSON 檔案鎖定在 dats 目錄下
            string configPath = System.IO.Path.Combine(datsFolder, "platform_configs.json");
            string cachePath = System.IO.Path.Combine(datsFolder, "rom_cache.json");

            try
            {
                if (System.IO.File.Exists(configPath))
                {
                    string json = System.IO.File.ReadAllText(configPath);
                    var loadedPlatforms = System.Text.Json.JsonSerializer.Deserialize<List<CustomPlatformConfig>>(json);
                    if (loadedPlatforms != null) _customPlatforms = loadedPlatforms;
                }
                else
                {
                    _customPlatforms = new List<CustomPlatformConfig>();
                }

                // 🌟【終極回歸與類型看齊】：既然平台已經成功載入，在此直接拼裝全域模擬器大清單！
                var allGlobalEmulators = new List<QuickPlayCSharp.Models.Emulator>();
                if (_customPlatforms != null)
                {
                    foreach (var p in _customPlatforms)
                    {
                        if (p.Emulators != null)
                        {
                            allGlobalEmulators.AddRange(p.Emulators);
                        }
                    }
                }
                // 🔥 灌入選單！讓它開機就擁有完整的資料源
                RomEmulatorComboBoxColumn.ItemsSource = allGlobalEmulators;

                // 🌟 【全新功能加載】：開機同步讀取客製化經典系列配置
                if (File.Exists(_seriesConfigPath))
                {
                    string sJson = File.ReadAllText(_seriesConfigPath);
                    var loadedSeries = System.Text.Json.JsonSerializer.Deserialize<List<CustomSeriesConfig>>(sJson);
                    if (loadedSeries != null) _customSeries = loadedSeries;
                }

                // 刷新左側樹狀圖介面（這時平台、系列與模擬器全數進駐）
                UpdatePlatformTreeView();

                // 🔥【全自動黏回焦點防線】：如果這架新視窗是轉生來的，且有帶密碼
                if (!string.IsNullOrEmpty(_savedTargetTag))
                {
                    if (_savedTargetTag.StartsWith("PLAT_"))
                    {
                        string platformName = _savedTargetTag.Replace("PLAT_", "");
                        ReSelectPlatformNode(platformName);
                    }
                    else
                    {
                        foreach (TreeViewItem rootNode in PlatformTreeView.Items)
                        {
                            if (rootNode.Tag?.ToString() == _savedTargetTag)
                            {
                                rootNode.IsSelected = true;
                                rootNode.Focus();
                                break;
                            }
                            foreach (TreeViewItem childNode in rootNode.Items)
                            {
                                if (childNode.Tag?.ToString() == _savedTargetTag)
                                {
                                    rootNode.IsExpanded = true;
                                    childNode.IsSelected = true;
                                    childNode.Focus();
                                    break;
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"載入平台模擬器設定檔失敗: {ex.Message}");
            }

            // ================= 2. 載入歷史掃描的 ROM 遊戲清單快取 =================
            try
            {
                datsFolder = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats");
                if (!System.IO.Directory.Exists(datsFolder))
                {
                    System.IO.Directory.CreateDirectory(datsFolder);
                }

                cachePath = System.IO.Path.Combine(datsFolder, "rom_cache.json");

                if (System.IO.File.Exists(cachePath))
                {
                    string cacheJson = System.IO.File.ReadAllText(cachePath);
                    var loadedRoms = System.Text.Json.JsonSerializer.Deserialize<List<GameRom>>(cacheJson);
                    if (loadedRoms != null)
                    {
                        _allScannedRoms = loadedRoms;

                        // ==========================================================
                        // 🌟【鐵壁關鍵一】：開機/F5 轉生時，全自動綁定群組老大的名字快取
                        // ==========================================================
                        foreach (var rom in _allScannedRoms)
                        {
                            if (rom.IsGroupParent)
                            {
                                rom.IsGroupExpanded = false;
                                rom.IsVisibleOnList = true;
                                rom.IconPath = "UI\\icons\\500.ico";

                                var children = _allScannedRoms.Where(c => c.GroupId == rom.GroupId && c.IsGroupChild);
                                foreach (var child in children)
                                {
                                    child.ParentGroupName = rom.RomName; // 鎖定老大的血緣關係
                                }
                            }
                            if (rom.IsGroupChild)
                            {
                                rom.IsVisibleOnList = false;
                                rom.DisplayMargin = "24,0,0,0";
                            }
                        }

                        // ==========================================================
                        // 🌟【鐵壁關鍵二】：底層清單排序全方位升級為 SortWeight 權重排序！
                        // 如此一來，展開群組時，Disk 遊戲才會被磁鐵強制吸回老大的正下方！
                        // ==========================================================
                        _allScannedRoms.Sort((x, y) => string.Compare(x.SortWeight, y.SortWeight, StringComparison.CurrentCulture));

                        if (RomDataGrid.Columns.Count > 0)
                        {
                            RomDataGrid.Columns[0].SortDirection = System.ComponentModel.ListSortDirection.Ascending;
                        }
                    }
                }
                else
                {
                    _allScannedRoms = new List<GameRom>();
                }

                // ⭕【核心實體對齊】：重新把遊戲跟實體模擬器物件綁在一起
                foreach (var rom in _allScannedRoms)
                {
                    if (string.IsNullOrEmpty(rom.RomFileName))
                    {
                        if (!string.IsNullOrEmpty(rom.RomPath))
                        {
                            rom.RomFileName = System.IO.Path.GetFileNameWithoutExtension(rom.RomPath);
                        }
                        else
                        {
                            rom.RomFileName = rom.RomName;
                        }
                    }

                    // 🎯【防護線一】：加上 _customPlatforms != null 判定，防止空參考警告
                    if (_customPlatforms != null)
                    {
                        var platConfig = _customPlatforms.Find(p => p.PlatformName.Equals(rom.Platform, StringComparison.OrdinalIgnoreCase));
                        // 🎯【防護線二】：platConfig.Emulators 也加上 ? 確保安全
                        if (platConfig != null && platConfig.Emulators?.Count > 0)
                        {
                            var matchedEmu = platConfig.Emulators.Find(e => e.EmulatorName == rom.Emulator?.EmulatorName);
                            rom.Emulator = matchedEmu ?? platConfig.Emulators[0];
                        }
                    }
                }

                // 🎯【防護線三】：使用 ?.Count ?? 0，就算為 null 也能優雅地吐出 0
                TxtStatus.Text = $"系統滿血初始化成功！已讀取 {_customPlatforms?.Count ?? 0} 個自訂平台及 歷史掃描的 {_allScannedRoms.Count} 款遊戲快取！";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"載入遊戲歷史快取檔失敗: {ex.Message}");
                _allScannedRoms = new List<GameRom>();
            }

            UpdatePlatformTreeView(); // 重新整理所有樹狀圖節點的括號數字

            // 🔥【焦點還原防線】
            if (!string.IsNullOrEmpty(_savedTargetTag))
            {
                if (_savedTargetTag.StartsWith("PLAT_"))
                {
                    string platformName = _savedTargetTag.Replace("PLAT_", "");
                    ReSelectPlatformNode(platformName);
                }
                else
                {
                    foreach (TreeViewItem rootNode in PlatformTreeView.Items)
                    {
                        if (rootNode.Tag?.ToString() == _savedTargetTag)
                        {
                            rootNode.IsSelected = true;
                            rootNode.Focus();
                            break;
                        }
                        foreach (TreeViewItem childNode in rootNode.Items)
                        {
                            if (childNode.Tag?.ToString() == _savedTargetTag)
                            {
                                rootNode.IsExpanded = true;
                                childNode.IsSelected = true;
                                childNode.Focus();
                                break;
                            }
                        }
                    }
                }
            }
            else
            {
                if (PlatformTreeView.Items.Count > 0)
                {
                    var firstNode = PlatformTreeView.Items[0] as TreeViewItem;
                    if (firstNode != null)
                    {
                        firstNode.IsSelected = true;
                    }
                }
            }

            // ==================================================
            // 🔥【超神開機防線】：無縫黏回最後選擇的「分類」與「遊戲」
            // ==================================================
            if (File.Exists(_lastSelectedRomPathFile))
            {
                try
                {
                    string[] lines = File.ReadAllLines(_lastSelectedRomPathFile);
                    if (lines.Length > 0)
                    {
                        string savedRomPath = lines[0].Trim();
                        string savedTag = lines.Length > 1 ? lines[1].Trim() : "ALL_GAMES";

                        GameRom? targetRom = _allScannedRoms.Find(r => r.RomPath == savedRomPath);

                        // 1. 精準注入資料源時，同步將群組過濾與經典系列融合過濾
                        if (savedTag == "FAVORITE_GAMES")
                        {
                            RomDataGrid.ItemsSource = _allScannedRoms.FindAll(r => r.IsFavorite && (!r.IsGroupChild || r.IsVisibleOnList));
                        }
                        else if (savedTag == "ALL_GAMES")
                        {
                            RomDataGrid.ItemsSource = _allScannedRoms.FindAll(r => !r.IsGroupChild || r.IsVisibleOnList);
                        }
                        else if (savedTag == "MAIN_SERIES")
                        {
                            RomDataGrid.ItemsSource = _allScannedRoms.FindAll(r => !string.IsNullOrEmpty(r.Series) && (!r.IsGroupChild || r.IsVisibleOnList));
                        }
                        else if (savedTag.StartsWith("SERIES_"))
                        {
                            string pureSeriesName = savedTag.Replace("SERIES_", "");
                            RomDataGrid.ItemsSource = _allScannedRoms.FindAll(r => !string.IsNullOrEmpty(r.Series) && r.Series.Equals(pureSeriesName, StringComparison.OrdinalIgnoreCase) && (!r.IsGroupChild || r.IsVisibleOnList));
                        }
                        else if (savedTag.StartsWith("CAT_"))
                        {
                            string currentCategory = savedTag.Replace("CAT_", "");
                            List<GameRom> categoryGames = new List<GameRom>();
                            if (_customPlatforms != null && _customPlatforms.Count > 0)
                            {
                                var platsInCat = _customPlatforms.FindAll(p => p.Category == currentCategory).Select(p => p.PlatformName).ToList();
                                categoryGames = _allScannedRoms.FindAll(rom => platsInCat.Contains(rom.Platform, StringComparer.OrdinalIgnoreCase) && (!rom.IsGroupChild || rom.IsVisibleOnList));
                            }
                            RomDataGrid.ItemsSource = (categoryGames != null && categoryGames.Count > 0) ? categoryGames : _allScannedRoms.FindAll(r => !r.IsGroupChild || r.IsVisibleOnList);
                        }
                        else if (savedTag.StartsWith("PLAT_"))
                        {
                            string purePlatName = savedTag.Replace("PLAT_", "");
                            RomDataGrid.ItemsSource = _allScannedRoms.FindAll(r => r.Platform.Equals(purePlatName, StringComparison.OrdinalIgnoreCase) && (!r.IsGroupChild || r.IsVisibleOnList));
                        }

                        _isInitializing = false;

                        // 3. ⚡ 最低優先權將視圖排序完全死釘至 "SortWeight"
                        await this.Dispatcher.InvokeAsync(async () =>
                        {
                            // A. 還原左側樹狀圖選取視覺高亮
                            bool nodeFound = false;
                            foreach (var item in PlatformTreeView.Items)
                            {
                                if (item is TreeViewItem firstLevelNode)
                                {
                                    if (firstLevelNode.Tag?.ToString() == savedTag)
                                    {
                                        firstLevelNode.IsSelected = true;
                                        firstLevelNode.Focus();
                                        nodeFound = true;
                                        break;
                                    }

                                    foreach (var subItem in firstLevelNode.Items)
                                    {
                                        if (subItem is TreeViewItem secondLevelNode && secondLevelNode.Tag?.ToString() == savedTag)
                                        {
                                            firstLevelNode.IsExpanded = true;
                                            secondLevelNode.IsSelected = true;
                                            secondLevelNode.Focus();
                                            nodeFound = true;
                                            break;
                                        }
                                    }
                                    if (nodeFound) break;
                                }
                            }

                            // B. 🎯【SortWeight 權重排序全制霸】
                            await System.Threading.Tasks.Task.Delay(60);

                            if (RomDataGrid.ItemsSource != null)
                            {
                                var view = System.Windows.Data.CollectionViewSource.GetDefaultView(RomDataGrid.ItemsSource);
                                var nameColumn = RomDataGrid.Columns.FirstOrDefault(c => c.Header?.ToString() == "遊戲名稱");
                                if (nameColumn != null)
                                {
                                    foreach (var col in RomDataGrid.Columns) col.SortDirection = null;
                                    nameColumn.SortDirection = System.ComponentModel.ListSortDirection.Ascending;

                                    view.SortDescriptions.Clear();
                                    // 🌟 鐵壁綁定：CollectionView 排序與底層陣列一致同步，徹底防禦字母拆散 Bug
                                    view.SortDescriptions.Add(new System.ComponentModel.SortDescription("SortWeight", System.ComponentModel.ListSortDirection.Ascending));
                                    view.Refresh();
                                }
                            }

                            // C. 安全滾動
                            if (!string.IsNullOrEmpty(savedRomPath) && targetRom != null)
                            {
                                RomDataGrid.Focus();
                                await FocusAndScrollToRom(savedRomPath);
                            }

                        }, System.Windows.Threading.DispatcherPriority.Background);
                    }
                }
                catch { /* 防呆 */ }
                finally
                {
                    _isInitializing = false;
                }
            }
            _isInitializing = false;
        }

        // 手動點擊「掃描 ROM」按鈕
        // ⭕ 手動點擊「掃描 ROM」按鈕 (100% 消除選取節點 CS8602 警告安全版)
        private async void BtnScan_Click(object sender, RoutedEventArgs e)
        {
            // 💡 修正點一：利用 ?. 與 ?? 安全撈出 Tag 字串，若為 null 則給予空字串 ""，澈底消除 CS8602
            var selectedNode = PlatformTreeView.SelectedItem as TreeViewItem;
            string nodeTag = selectedNode?.Tag?.ToString() ?? "";

            // 1. 確認選中的平台
            if (selectedNode == null || !nodeTag.StartsWith("PLAT_"))
            {
                MessageBox.Show("請先從左側樹狀圖選中一個你想掃描的具體平台！", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // 💡 修正點二：既然上面過濾完 nodeTag 必定不為空且帶有 PLAT_，這裡直接安全轉換
            string currentPlatform = nodeTag.Replace("PLAT_", "");
            var targetPlatformConfig = _customPlatforms.Find(p => p.PlatformName.Equals(currentPlatform, StringComparison.OrdinalIgnoreCase));

            if (targetPlatformConfig == null || targetPlatformConfig.ScanDirectories.Count == 0)
            {
                MessageBox.Show("該平台尚未配置任何有效的掃描路徑，請先點擊「修改平台」設定資料夾。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 2. 檢查模擬器配置數量 (以下維持你原本的 code 不動)
            if (targetPlatformConfig.Emulators == null || targetPlatformConfig.Emulators.Count == 0)
            {
                MessageBox.Show("該平台目前沒有設定任何模擬器！請先至設定中心增加模擬器再進行掃描。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            await ExecuteRomScanAsync(targetPlatformConfig, currentPlatform);

            // ====================================================================
            // 🎯【終極狀態定錨】：掃描完美落幕！立刻發動維持搜尋模式刷新
            // ====================================================================
            RefreshListKeepSearchMode();
        }        // ?? 【共用方法】抽取出來的 TreeView 節點更新邏輯 ??

        // ?? 【共用方法】抽取出來的 TreeView 節點更新邏輯 ??
        private void UpdatePlatformTreeView()
        {
            // 💡 防止初始化或重刷時閃爍，先備份當前選取的節點 Tag
            string? savedSelectedTag = (PlatformTreeView.SelectedItem as TreeViewItem)?.Tag?.ToString();

            PlatformTreeView.Items.Clear();

            // ==========================================================
            // 🌟 1. 建立「我的最愛」節點
            // ==========================================================
            int favoriteCount = _allScannedRoms.FindAll(r => r.IsFavorite && !r.IsGroupChild).Count;
            var favoriteNode = CreateIconicTreeViewItem($"我的最愛 ({favoriteCount})", "FAVORITE_GAMES", "UI/icons/44.ico");
            PlatformTreeView.Items.Add(favoriteNode);

            // ==========================================================
            // 🌟 2. 建立「全部遊戲」節點
            // ==========================================================
            int allGamesCount = _allScannedRoms.Count(r => !r.IsGroupChild);
            var allGamesNode = CreateIconicTreeViewItem($"全部遊戲 ({allGamesCount})", "ALL_GAMES", "UI/icons/All.ico");
            PlatformTreeView.Items.Add(allGamesNode);

            // ==========================================================
            // 🌟 3. 建立「四大分類」與其底下的「子平台」節點 (升級：子平台 A~Z 排序)
            // ==========================================================
            var categories = new List<string> { "大型電玩", "家用主機", "掌上型主機", "個人電腦" };

            var categoryIcons = new Dictionary<string, string>
            {
                { "大型電玩", "UI/icons/arcade.ico" },
                { "家用主機", "UI/icons/console.ico" },
                { "掌上型主機", "UI/icons/handheld.ico" },
                { "個人電腦", "UI/icons/pc.ico" }
            };

            foreach (var cat in categories)
            {
                var platsInCat = _customPlatforms.FindAll(p => p.Category == cat);
                var platNamesInCat = platsInCat.Select(p => p.PlatformName).ToList();

                int catGameCount = _allScannedRoms.FindAll(rom =>
                    platNamesInCat.Contains(rom.Platform, StringComparer.OrdinalIgnoreCase) && !rom.IsGroupChild).Count;

                string catIcon = categoryIcons.ContainsKey(cat) ? categoryIcons[cat] : "UI/icons/series.ico";
                var catNode = CreateIconicTreeViewItem($"{cat} ({catGameCount})", $"CAT_{cat}", catIcon);
                catNode.IsExpanded = true;

                // 🎯【子母排序防線】：使用 OrderBy 強迫子平台依照 PlatformName 進行 A~Z 排序！
                foreach (var plat in platsInCat.OrderBy(p => p.PlatformName, StringComparer.OrdinalIgnoreCase))
                {
                    int platGameCount = _allScannedRoms.FindAll(r =>
                        r.Platform.Equals(plat.PlatformName, StringComparison.OrdinalIgnoreCase) && !r.IsGroupChild).Count;

                    string iconName = string.IsNullOrWhiteSpace(plat.PlatformIcon) ? "series.ico" : Path.GetFileName(plat.PlatformIcon);
                    string localDiskPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "icons", iconName);

                    string platIconPath;
                    if (File.Exists(localDiskPath))
                    {
                        platIconPath = new Uri(localDiskPath).AbsoluteUri;
                    }
                    else
                    {
                        platIconPath = "UI/icons/series.ico";
                    }

                    var platNode = CreateIconicTreeViewItem($"{plat.PlatformName} ({platGameCount})", $"PLAT_{plat.PlatformName}", platIconPath);
                    catNode.Items.Add(platNode);
                }

                PlatformTreeView.Items.Add(catNode);
            }

            // ==========================================================
            // 🌟 4. 建立「經典系列」常駐大目錄 (升級：子系列 A~Z 排序)
            // ==========================================================
            int totalSeriesGamesCount = _allScannedRoms.Count(r => !string.IsNullOrEmpty(r.Series) && !r.IsGroupChild);
            var mainSeriesNode = CreateIconicTreeViewItem($"經典系列 ({totalSeriesGamesCount})", "MAIN_SERIES", "UI/icons/series.ico");
            mainSeriesNode.IsExpanded = true;

            // 🎯【子母排序防線】：使用 OrderBy 強迫子系列依照 SeriesName 進行 A~Z 排序！
            foreach (var series in _customSeries.OrderBy(s => s.SeriesName, StringComparer.OrdinalIgnoreCase))
            {
                int seriesGameCount = _allScannedRoms.Count(r =>
                    !string.IsNullOrEmpty(r.Series) &&
                    r.Series.Equals(series.SeriesName, StringComparison.OrdinalIgnoreCase) &&
                    !r.IsGroupChild);

                string localDiskPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, series.SeriesIcon);
                string seriesIconPath = File.Exists(localDiskPath) ? new Uri(localDiskPath).AbsoluteUri : "UI/icons/series.ico";

                var subSeriesNode = CreateIconicTreeViewItem($"{series.SeriesName} ({seriesGameCount})", $"SERIES_{series.SeriesName}", seriesIconPath);
                mainSeriesNode.Items.Add(subSeriesNode);
            }
            PlatformTreeView.Items.Add(mainSeriesNode);

            // ==========================================================
            // ⚡ 焦點防線自動還原
            // ==========================================================
            if (!string.IsNullOrEmpty(savedSelectedTag))
            {
                RestoreTreeViewSelectionByTag(PlatformTreeView.Items, savedSelectedTag);
            }
        }
        // 🎯【全新核心輔助方法】：專門用來光速生成帶有 Icon 與 Text 的樹狀圖節點項目
        // 🎯【鐵壁完全體】：同時相容內嵌資源 (pack://) 與外部實體硬碟檔案 (file:///) 的節點產生器
        private TreeViewItem CreateIconicTreeViewItem(string headerText, string tagValue, string iconRelativePath)
        {
            var item = new TreeViewItem { Tag = tagValue };

            // 建立橫排打包容器
            var stack = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };

            // 1. 動態建立 Image
            try
            {
                var img = new System.Windows.Controls.Image
                {
                    Width = 16,
                    Height = 16,
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center
                    // 💡 修正點：原本這裡有偷跑的一行 Source 指派已徹底拔除，避免 premature 報錯！
                };

                // 🌟【智慧解碼防線】：根據傳入的路徑前綴發動無誤分流
                if (iconRelativePath.StartsWith("file://", StringComparison.OrdinalIgnoreCase) ||
                    iconRelativePath.Contains(":") ||
                    System.IO.Path.IsPathRooted(iconRelativePath))
                {
                    // 📁 情況 A：外部實體硬碟檔案 (自訂子平台圖示)
                    var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                    bitmap.BeginInit();
                    // 如果原本就是 file:/// 網址就直接用，如果是純 C:\ 絕對路徑則用 Uri 包裹轉型
                    bitmap.UriSource = iconRelativePath.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
                        ? new Uri(iconRelativePath)
                        : new Uri(iconRelativePath);

                    // 💡 開啟 OnLoad 快取，強迫當下解碼釋放檔案控制權，確保更換圖示時不互鎖
                    bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    img.Source = bitmap;
                }
                else
                {
                    // 📦 情況 B：專案內置內嵌資源 (我的最愛、全部遊戲、四大目錄)
                    img.Source = new System.Windows.Media.Imaging.BitmapImage(new Uri($"pack://application:,,,/{iconRelativePath}"));
                }

                stack.Children.Add(img);
            }
            catch { /* 防污染兜底，圖片加載失敗時直接略過，不讓全程式崩潰 */ }

            // 2. 建立文字 TextBlock
            var textBlock = new TextBlock
            {
                Text = headerText,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12
            };
            stack.Children.Add(textBlock);

            // 指派給節點的 Header
            item.Header = stack;
            return item;
        }
        // 🎯【焦點重繫結輔助方法】：確保重繪數量後，高亮焦點依然在原位
        private bool RestoreTreeViewSelectionByTag(ItemCollection items, string targetTag)
        {
            foreach (TreeViewItem item in items)
            {
                if (item.Tag?.ToString() == targetTag)
                {
                    item.IsSelected = true;
                    item.Focus();
                    return true;
                }
                if (item.Items.Count > 0)
                {
                    if (RestoreTreeViewSelectionByTag(item.Items, targetTag)) return true;
                }
            }
            return false;
        }
        private void PlatformTreeView_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            // 🎯【狀態解除】：只要玩家點擊了左側樹狀圖切換平台，就代表他想看該平台的完整清單，必須解除搜尋模式
            _isSearching = false;

            // 💡 貼心同步：順手把文字輸入框也清空，這樣介面看起來最直覺、乾淨！
            if (TxtSearchKey != null && !string.IsNullOrEmpty(TxtSearchKey.Text))
            {
                TxtSearchKey.Text = "";
            }
            // 🔥【核心防線】：如果程式還在開機初始化，左邊樹狀圖不管是誰被選中，右邊格子通通不准換資料！
            if (_isInitializing) return;

            if (PlatformTreeView.SelectedItem is TreeViewItem selectedNode && selectedNode.Tag != null)
            {
                string tagStr = selectedNode.Tag.ToString()!;
                List<GameRom>? filteredScope = null;
                string statusText = "";

                // 🌟【全新功能】：檢視經典大系列目錄
                if (tagStr == "MAIN_SERIES")
                {
                    filteredScope = _allScannedRoms.FindAll(r => !string.IsNullOrEmpty(r.Series) && (!r.IsGroupChild || r.IsVisibleOnList));
                    statusText = $"當前檢視：所有已加入經典系列的遊戲，共 {filteredScope.Count} 款。";
                }
                // 🌟【全新功能】：檢視單一客製化系列 (例如: SERIES_1942系列)
                else if (tagStr.StartsWith("SERIES_"))
                {
                    string pureSeriesName = tagStr.Replace("SERIES_", "");
                    filteredScope = _allScannedRoms.FindAll(r =>
                        !string.IsNullOrEmpty(r.Series) &&
                        r.Series.Equals(pureSeriesName, StringComparison.OrdinalIgnoreCase) &&
                        (!r.IsGroupChild || r.IsVisibleOnList));

                    statusText = $"已載入經典系列 【{pureSeriesName}】 的遊戲，共 {filteredScope.Count} 款。";
                }
                // 🌟【虛擬節點】：我的最愛
                else if (tagStr == "FAVORITE_GAMES")
                {
                    filteredScope = _allScannedRoms.FindAll(r => r.IsFavorite && (!r.IsGroupChild || r.IsVisibleOnList));
                    statusText = $"★ 目前已載入「我的最愛」歷史遊戲，共 {filteredScope.Count} 款。";
                }
                // 1. 檢視：全部遊戲
                else if (tagStr == "ALL_GAMES")
                {
                    filteredScope = _allScannedRoms.FindAll(r => !r.IsGroupChild || r.IsVisibleOnList);
                    statusText = $"當前檢視：全部遊戲，總共載入 {filteredScope.Count} 款。";
                }
                // 2. ⭕【點擊硬體大類別】(例如: CAT_家用主機)
                else if (tagStr.StartsWith("CAT_"))
                {
                    string currentCategory = tagStr.Replace("CAT_", "");
                    var platsInCat = _customPlatforms.FindAll(p => p.Category == currentCategory)
                                                     .Select(p => p.PlatformName)
                                                     .ToList();

                    filteredScope = _allScannedRoms.FindAll(rom =>
                        platsInCat.Contains(rom.Platform, StringComparer.OrdinalIgnoreCase) &&
                        (!rom.IsGroupChild || rom.IsVisibleOnList));

                    statusText = $"當前檢視大類：【{currentCategory}】，旗下總共包含 {filteredScope.Count} 款遊戲。";
                }
                // 3. 檢視：具體平台 (例如: PLAT_Nintendo Entertainment System)
                else if (tagStr.StartsWith("PLAT_"))
                {
                    string currentPlatform = tagStr.Replace("PLAT_", "");
                    filteredScope = _allScannedRoms.FindAll(rom =>
                        rom.Platform.Equals(currentPlatform, StringComparison.OrdinalIgnoreCase) &&
                        (!rom.IsGroupChild || rom.IsVisibleOnList));

                    statusText = $"已載入平台 【{currentPlatform}】 的歷史快取遊戲，共 {filteredScope.Count} 款。";
                }

                // ====================================================================
                // 🎯【實體資料大會審】：在回填畫面之前，物理檢查檔案生死與替換警告 Icon
                // ====================================================================
                if (filteredScope != null)
                {
                    foreach (var rom in filteredScope)
                    {
                        // 自動掃描實體硬碟路徑是否存在
                        if (string.IsNullOrWhiteSpace(rom.RomPath) || !System.IO.File.Exists(rom.RomPath))
                        {
                            // 🔴 檔案已不存在：啟動最高優先權觸發開關，逼 XAML 換成 510.ico
                            rom.IsFileMissing = true;
                        }
                        else
                        {
                            // 🟢 檔案健康存在：維持原廠開關
                            rom.IsFileMissing = false;
                        }
                    }

                    // 將安全會審過後的資料倒回介面
                    RomDataGrid.ItemsSource = null;
                    RomDataGrid.ItemsSource = filteredScope;
                    TxtStatus.Text = statusText;

                    // 特殊處理：我的最愛預設選中第一行
                    if (tagStr == "FAVORITE_GAMES" && RomDataGrid.Items.Count > 0)
                    {
                        RomDataGrid.SelectedIndex = 0;
                    }

                    // 執行原廠預設排序
                    ApplyDefaultSort();
                }
            }
        }        
        private void ApplyDefaultSort()
        {
            if (RomDataGrid.ItemsSource != null)
            {
                bool hasExistingSort = RomDataGrid.Columns.Any(c => c.SortDirection.HasValue);
                if (!hasExistingSort)
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        var nameColumn = RomDataGrid.Columns.FirstOrDefault(c => c.Header?.ToString() == "遊戲名稱");
                        if (nameColumn != null)
                        {
                            nameColumn.SortDirection = System.ComponentModel.ListSortDirection.Ascending;

                            var view = System.Windows.Data.CollectionViewSource.GetDefaultView(RomDataGrid.ItemsSource);
                            view.SortDescriptions.Clear();

                            // 🌟【關鍵修改】：將原來的 nameColumn.SortMemberPath (也就是 RomName) 
                            // 換成我們全新定義、帶有 Unicode 權重的 "SortWeight"！
                            view.SortDescriptions.Add(new System.ComponentModel.SortDescription("SortWeight", System.ComponentModel.ListSortDirection.Ascending));
                            view.Refresh();
                        }
                    }), System.Windows.Threading.DispatcherPriority.Render);
                }
            }
        }
        private void RomDataGrid_PreviewKeyDown(object? sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Delete)
            {
                // 防呆：如果目前使用者正在 TextBox 編輯欄位裡打字，按 Delete 是要刪字，絕對不能誤刪遊戲！
                if (e.OriginalSource is System.Windows.Controls.TextBox) return;

                if (_isEditingMode)
                {
                    // 💡【核心修正一】：改用 SelectedItems 抓出所有被選取的遊戲清單
                    if (RomDataGrid.SelectedItems != null && RomDataGrid.SelectedItems.Count > 0)
                    {
                        e.Handled = true;

                        // 轉型為 List<GameRom> 方便後面處理
                        var selectedRoms = new List<GameRom>();
                        foreach (var item in RomDataGrid.SelectedItems)
                        {
                            if (item is GameRom rom) selectedRoms.Add(rom);
                        }

                        if (selectedRoms.Count == 0) return;

                        // 提示訊息根據數量動態調整
                        string msg = selectedRoms.Count == 1
                            ? $"確定要將遊戲【{selectedRoms[0].RomName}】自目前的顯示清單中移除嗎？"
                            : $"確定要將選中的【{selectedRoms.Count}】款遊戲自目前的顯示清單中整批移除嗎？";

                        MessageBoxResult result = MessageBox.Show(
                            msg + "\n(注意：此動作目前僅在編輯模式中暫存，按下「資料鎖定」後才會真正寫入硬碟快取。)",
                            "移除多筆遊戲確認",
                            MessageBoxButton.YesNo,
                            MessageBoxImage.Question);

                        if (result == MessageBoxResult.Yes)
                        {
                            try
                            {
                                // 1. 物理強行切斷目前 DataGrid 的一切編輯與格子鎖定
                                RomDataGrid.CancelEdit(DataGridEditingUnit.Cell);
                                RomDataGrid.CancelEdit(DataGridEditingUnit.Row);

                                // 2. 撈出目前的黃金座標 Tag
                                string currentTag = "ALL_GAMES";
                                if (PlatformTreeView.SelectedItem is TreeViewItem selectedNode && selectedNode.Tag != null)
                                {
                                    currentTag = selectedNode.Tag.ToString()!;
                                }

                                // 3. 🎯【純記憶體物理抹除】：只對底層陣列做事情，絕不當場碰觸 ItemsSource！
                                var targetPaths = new HashSet<string>(selectedRoms.Select(r => r.RomPath));
                                _allScannedRoms.RemoveAll(rom => targetPaths.Contains(rom.RomPath));

                                // 4. 🎯【群組血緣即時重繫結】：強迫總庫裡剩下的所有群組與子遊戲重新認親、核對顯示生死
                                foreach (var rom in _allScannedRoms)
                                {
                                    if (rom.IsGroupParent)
                                    {
                                        var children = _allScannedRoms.Where(c => c.GroupId == rom.GroupId && c.IsGroupChild);
                                        foreach (var child in children)
                                        {
                                            child.ParentGroupName = rom.RomName; // 鎖定血緣
                                            child.IsVisibleOnList = rom.IsGroupExpanded; // 嚴格聽從老大的展開/收合記憶
                                        }
                                    }
                                }

                                // 5. 🎯【磁鐵權重物理回灌】：強迫記憶體陣列重新排好 SortWeight
                                _allScannedRoms.Sort((x, y) => string.Compare(x.SortWeight, y.SortWeight, StringComparison.CurrentCulture));

                                // 6. 🔥【物理重載大發動】：利用你原廠最純淨的樹狀圖與選取切換事件，強迫表格全面重繪！
                                UpdatePlatformTreeView();

                                var dummyArgs = new RoutedPropertyChangedEventArgs<object>(new object(), new object());
                                PlatformTreeView_SelectedItemChanged(PlatformTreeView, dummyArgs);

                                // 7. 視覺化狀態列同步更新
                                string successMsg = selectedRoms.Count == 1
                                    ? $"❌ 【暫存修改】已將遊戲【{selectedRoms[0].RomName}】移出清單。"
                                    : $"❌ 【暫存修改】已將【{selectedRoms.Count}】款遊戲整批移出清單。";

                                TxtStatus.Text = $"{successMsg}您可以按「資料鎖定」儲存，或按「放棄修改」還原！";
                            }
                            catch (Exception ex)
                            {
                                MessageBox.Show($"移除遊戲時發生錯誤：{ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
                            }
                        }
                    }
                    else
                    {
                        TxtStatus.Text = "⚠️ 請先在右邊遊戲格子中選取要移除的遊戲項目。";
                    }
                }
                else
                {
                    e.Handled = true;
                    TxtStatus.Text = "🔒 目前為「唯讀模式」，欲移除遊戲清單請先開啟「資料編輯模式」。";
                }
            }
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                // 🔥【防呆核心一】：如果目前處於「資料編輯模式」，Enter 鍵回歸原本 WPF 結束儲存格編輯的用途，不准開玩遊戲！
                if (_isEditingMode) return;

                if (e.OriginalSource is System.Windows.Controls.TextBox) return;

                // 2. 如果只是純粹選中該行，這時按 Enter 就是要啟動遊戲！
                if (RomDataGrid.SelectedItem is GameRom selectedRom)
                {
                    // 🔥【關鍵一】：立刻攔截事件，讓 DataGrid 穩穩停在原位，不往下跳格
                    e.Handled = true;

                    // 💥【Enter 生死攔截防線】：如果硬碟檔案不存在，禁止做任何執行遊戲的動作！
                    if (string.IsNullOrWhiteSpace(selectedRom.RomPath) || !System.IO.File.Exists(selectedRom.RomPath))
                    {
                        TxtStatus.Text = $"❌ 啟動失敗！檔案已不存在：{selectedRom.RomPath}，禁止執行遊戲！";
                        System.Media.SystemSounds.Hand.Play(); // 播放系統警告音
                        return; // 鋼鐵切斷，絕對不執行後續的模擬器喚醒流程
                    }

                    // 🔥【關鍵二：解除死鎖的靈魂】：利用 InvokeAsync 將「呼叫模擬器」排進下一個 UI 隊列
                    // 這樣 WPF 會先安全結束 PreviewKeyDown 事件，絕對不會與作業系統核心發生執行緒卡死！
                    Dispatcher.InvokeAsync(() =>
                    {
                        try
                        {
                            QuickPlayCSharp.Models.Emulator? activeEmu = selectedRom.Emulator;

                            if (activeEmu == null)
                            {
                                var targetPlatform = _customPlatforms.Find(p => p.PlatformName.Equals(selectedRom.Platform, StringComparison.OrdinalIgnoreCase));
                                if (targetPlatform != null && targetPlatform.Emulators != null && targetPlatform.Emulators.Count > 0)
                                {
                                    activeEmu = targetPlatform.Emulators[0];
                                }
                            }

                            if (activeEmu == null || string.IsNullOrWhiteSpace(activeEmu.ExecutablePath))
                            {
                                MessageBox.Show($"無法啟動！遊戲【{selectedRom.RomName}】尚未指派有效的執行模擬器或路徑。", "系統提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                                return;
                            }

                            TxtStatus.Text = $"正在呼叫【{activeEmu.EmulatorName}】啟動遊戲：{selectedRom.RomName}...";

                            System.Diagnostics.ProcessStartInfo startInfo = new System.Diagnostics.ProcessStartInfo
                            {
                                FileName = activeEmu.ExecutablePath,
                                Arguments = $"{activeEmu.BaseArguments} \"{selectedRom.RomPath}\"",
                                UseShellExecute = true
                            };

                            // 在 independent 的非同步執行緒安全喚醒模擬器
                            ExecuteRomWithEmulator(selectedRom, activeEmu);
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show($"無法啟動模擬器: {ex.Message}", "啟動失敗", MessageBoxButton.OK, MessageBoxImage.Error);
                        }
                    }, System.Windows.Threading.DispatcherPriority.Background); // 使用 Background 優先權，確保 UI 事件完全釋放後才執行
                }
            }
        }
        private async void BtnSettings_Click(object sender, RoutedEventArgs e)
        {
            // 🎯【字母排序防線】：在把平台配置丟進管理視窗前，強迫內容物先按照 PlatformName A~Z 完美排好隊！
            var sortedPlatforms = _customPlatforms
                .OrderBy(p => p.PlatformName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            // 打開管理中心，把我們精心排好序的平台配置丟進去
            SettingsWindow settingsWin = new SettingsWindow(sortedPlatforms);
            settingsWin.Owner = this;

            // ⭕ 關鍵：當使用者在設定視窗按下關閉/確定（DialogResult = true）回傳時
            if (settingsWin.ShowDialog() == true)
            {
                try
                {
                    string datsFolder = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats");
                    if (!System.IO.Directory.Exists(datsFolder))
                    {
                        System.IO.Directory.CreateDirectory(datsFolder);
                    }

                    string configPath = System.IO.Path.Combine(datsFolder, "platform_configs.json");

                    // 💾 存檔時依然保持 _customPlatforms 的參考同步更新
                    string json = System.Text.Json.JsonSerializer.Serialize(_customPlatforms);

                    // 立即將帶有新模擬器的資料強制寫入硬碟！
                    await System.IO.File.WriteAllTextAsync(configPath, json);

                    TxtStatus.Text = "全平台多模擬器配置已成功更新並寫入設定檔！";
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"更新模擬器設定檔失敗: {ex.Message}", "警報", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            RefreshListKeepSearchMode();
        }
        private async void BtnAddPlatform_Click(object sender, RoutedEventArgs e)
        {
            AddPlatformWindow addWin = new AddPlatformWindow();
            addWin.Owner = this;

            if (addWin.ShowDialog() == true)
            {
                var newPlat = new CustomPlatformConfig
                {
                    Category = addWin.SelectedCategory,
                    PlatformName = addWin.PlatformName,
                    ScanDirectories = addWin.ParsedDirectories,
                    AllowedExtensions = addWin.ParsedExtensions,
                    // 🎯 核心接收：將新增視窗選好的 Icon 存入模型！
                    PlatformIcon = addWin.SelectedPlatformIcon
                };

                _customPlatforms.RemoveAll(p => p.PlatformName.Equals(newPlat.PlatformName, StringComparison.OrdinalIgnoreCase));
                _customPlatforms.Add(newPlat);

                // ⭕【強制寫入檢查】：確保路徑是在 AppDomain.CurrentDomain.BaseDirectory
                try
                {
                    string datsFolder = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats");
                    if (!System.IO.Directory.Exists(datsFolder))
                    {
                        System.IO.Directory.CreateDirectory(datsFolder);
                    }

                    string configPath = System.IO.Path.Combine(datsFolder, "platform_configs.json");

                    string json = System.Text.Json.JsonSerializer.Serialize(_customPlatforms);

                    // 使用同步或非同步寫入，確保檔案有被穩穩寫進去
                    await System.IO.File.WriteAllTextAsync(configPath, json);

                    // 立即刷新介面
                    UpdatePlatformTreeView();
                    TxtStatus.Text = $"成功建立平台：{newPlat.PlatformName}，設定已成功寫入硬碟設定檔！";
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"寫入設定檔失敗！錯誤訊息: {ex.Message}", "存檔失敗", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            RefreshListKeepSearchMode();
        }
        // ⭕ 點擊「修改平台」按鈕（完美整合「刪除平台」與「手動本地存檔」轉生版）
        // ⭕ 點擊「修改平台」按鈕（徹底執行 .Remove 刪除平台修正版）
        private async void BtnEditPlatform_Click(object sender, RoutedEventArgs e)
        {
            // 💡 安全防禦：利用 ?. 與 ?? 安全撈出 Tag 字串，若為 null 則給予空字串 ""，澈底消除 CS8602
            var selectedNode = PlatformTreeView.SelectedItem as TreeViewItem;
            string nodeTag = selectedNode?.Tag?.ToString() ?? "";

            if (selectedNode != null && nodeTag.StartsWith("PLAT_"))
            {
                string platName = nodeTag.Replace("PLAT_", "");
                var targetConfig = _customPlatforms.Find(p => p.PlatformName.Equals(platName, StringComparison.OrdinalIgnoreCase));

                if (targetConfig != null)
                {
                    // 打開修改模式的視窗，把舊設定丟進去回填
                    AddPlatformWindow editWin = new AddPlatformWindow(targetConfig);
                    editWin.Owner = this;

                    if (editWin.ShowDialog() == true)
                    {
                        // 🎯【核心分流防線】：判斷使用者在子視窗到底是按「刪除」還是「儲存」
                        if (editWin.IsDeleted)
                        {
                            _customPlatforms.Remove(targetConfig);

                            try
                            {
                                string cacheFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, $"cache_{targetConfig.PlatformName}.json");
                                if (File.Exists(cacheFilePath))
                                {
                                    File.Delete(cacheFilePath);
                                }
                            }
                            catch { /* 容錯放行 */ }
                        }
                        else
                        {
                            targetConfig.Category = editWin.SelectedCategory;
                            targetConfig.ScanDirectories = editWin.ParsedDirectories;
                            targetConfig.AllowedExtensions = editWin.ParsedExtensions;
                            // 🎯 核心接收：將修改視窗變更後的 Icon 路徑進行覆蓋更新！
                            targetConfig.PlatformIcon = editWin.SelectedPlatformIcon;
                        }

                        // 💾【終極路徑修正】：完全校正回 dats 資料夾內，確保與你原本的載入機制 100% 同步！
                        string configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "platform_configs.json");
                        string json = System.Text.Json.JsonSerializer.Serialize(_customPlatforms);
                        await File.WriteAllTextAsync(configPath, json);

                        // =======================================================
                        // 🔥【核心修正】：徹底拋棄容易斷線的 TreeView.SelectedItem！
                        // =======================================================
                        string currentTag = "ALL_GAMES"; // 如果是刪除平台，預設回到「全部遊戲」

                        // 💡 降維打擊：如果只是單純修改配置（沒刪除），我們直接使用方法最一開始抓到、100% 絕對正確的 nodeTag！
                        if (!editWin.IsDeleted && !string.IsNullOrEmpty(nodeTag))
                        {
                            currentTag = nodeTag; // 釘牢黃金座標，無視任何 WPF 的 UI 重新整理沖刷！
                        }

                        // 2. 🔥【物理轉生】：建立全新、乾淨、完全解除反灰鎖定的 MainWindow 視窗！
                        MainWindow freshWindow = new MainWindow(currentTag);
                        Application.Current.MainWindow = freshWindow;
                        freshWindow.Show();

                        // 3. 順暢關閉這個快取反灰的舊視窗
                        this.Close();

                        // 依狀態更新狀態列提示文字
                        if (editWin.IsDeleted)
                        {
                            TxtStatus.Text = $"平台【{platName}】已成功從系統中澈底刪除！";
                        }
                        else
                        {
                            TxtStatus.Text = $"平台【{platName}】的掃描路徑與配置已更新完成！";
                        }
                    }
                }
            }
            else
            {
                MessageBox.Show("請先從左側樹狀圖點選你想修改的「具體平台」，再按此按鈕喔！", "系統提示", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            RefreshListKeepSearchMode();
        }
        private async System.Threading.Tasks.Task ExecuteRomScanAsync(CustomPlatformConfig targetPlatformConfig, string currentPlatform)
        {
            var advancedScanWin = new AdvancedScanWindow(targetPlatformConfig);
            advancedScanWin.Owner = this;

            if (advancedScanWin.ShowDialog() != true)
            {
                return; // 使用者按下取消，安全中斷離開
            }

            // ====================================================================
            // 🎯【臨時分流防線】：將視窗中「本次剩下」的目錄列表，僅覆蓋至記憶體變數中！
            // 💥 注意：這裡我們「徹底拔除」了寫入 platform_configs.json 的 File.WriteAllText 代碼！
            // 這樣硬碟裡的預設目錄就不會被洗掉，下一次開窗就會自動回復成完好的預設狀態！
            // ====================================================================
            List<string> activeFoldersToScan = advancedScanWin.TargetScanDirectories;

            // 完美承接玩家客製化出來的掃描條件
            QuickPlayCSharp.Models.Emulator assignedEmu = advancedScanWin.SelectedEmulator;
            string customScanPath = advancedScanWin.TargetScanDirectory;
            List<string> customExtensions = advancedScanWin.FilteredExtensions;

            BtnScan.IsEnabled = false;
            ScanProgressBar.Visibility = Visibility.Visible;
            ScanProgressBar.Value = 0;

            try
            {
                // 💡【增量核心】：建立目前全域總庫已存在的 HashSet 雜湊表，達到 0 毫秒極速防重複比對
                var existingPaths = new HashSet<string>(_allScannedRoms.Select(r => r.RomPath), StringComparer.OrdinalIgnoreCase);
                int newCount = 0;
                int skipCount = 0;

                // 🎯【大分流】：判斷目前使用者究竟是用哪一個分頁送出成果的
                if (advancedScanWin.IsManualMode)
                {
                    // ======================= 【手動增加 ROM 分流模式】 =======================
                    TxtStatus.Text = $"正在手動裝填選取的【{advancedScanWin.SelectedManualRomPaths.Count}】款遊戲檔案...";
                    ScanProgressBar.Value = 20;

                    foreach (string file in advancedScanWin.SelectedManualRomPaths)
                    {
                        if (existingPaths.Contains(file))
                        {
                            skipCount++;
                            continue;
                        }

                        // 手動模式相容無副檔名判定
                        var fileName = System.IO.Path.GetFileNameWithoutExtension(file);
                        string ext = System.IO.Path.GetExtension(file).ToLower();

                        // 如果完全沒副檔名，GetFileNameWithoutExtension 算出來會是空的，此時直接用完整檔名
                        if (string.IsNullOrEmpty(fileName))
                        {
                            fileName = System.IO.Path.GetFileName(file);
                        }

                        var newRom = new GameRom(
                            romName: fileName,
                            romPath: file,
                            extension: ext,
                            platform: currentPlatform
                        );
                        newRom.RomFileName = fileName;
                        newRom.Emulator = assignedEmu;

                        _allScannedRoms.Add(newRom);
                        existingPaths.Add(file);
                        newCount++;
                    }
                    ScanProgressBar.Value = 100;
                }
                else
                {
                    // ======================= 【自動掃描 ROM 分流模式】 =======================
                    RomScanner scanner = new RomScanner();

                    // 🎯【鐵壁精準迴圈】：改為直接遍歷本次畫面上真正剩下的臨時 activeFoldersToScan 清單！
                    foreach (var directory in activeFoldersToScan)
                    {
                        TxtStatus.Text = $"正在全自動掃描目錄: {directory}...";

                        // 1. 先跑原廠 Scanner 撈出符合一般副檔名的遊戲
                        // ⭕ 加上 ?? 防線，澈底粉碎 CS8604 警告！
                        var folderRoms = await scanner.ScanDirectoryAsync(directory, customExtensions ?? new List<string>(), currentPlatform);

                        foreach (var rom in folderRoms)
                        {
                            if (existingPaths.Contains(rom.RomPath))
                            {
                                skipCount++;
                                continue;
                            }

                            rom.Emulator = assignedEmu;
                            _allScannedRoms.Add(rom);
                            existingPaths.Add(rom.RomPath);
                            newCount++;
                        }

                        // ====================================================================
                        // 🌟【全新擴充：無副檔名檔案實體加撈防線】
                        // 如果該平台的允許副檔名設定裡包含 ".*"、"noext"、或空字串 ""
                        // ====================================================================
                        if (customExtensions != null && customExtensions.Any(ext => string.IsNullOrWhiteSpace(ext) || ext == "." || ext.Equals("noext", StringComparison.OrdinalIgnoreCase)))
                        {
                            try
                            {
                                if (System.IO.Directory.Exists(directory))
                                {
                                    // 物理性地抓出該資料夾（含子目錄）內的所有檔案
                                    var allFiles = System.IO.Directory.GetFiles(directory, "*.*", System.IO.SearchOption.AllDirectories);

                                    foreach (var file in allFiles)
                                    {
                                        // 💥 關鍵死鎖判定：只抓取「完全沒有副檔名」的硬碟檔案！
                                        if (string.IsNullOrEmpty(System.IO.Path.GetExtension(file)))
                                        {
                                            if (existingPaths.Contains(file))
                                            {
                                                skipCount++;
                                                continue;
                                            }

                                            // 沒有副檔名的話，純檔名就是檔案全名
                                            var fileName = System.IO.Path.GetFileName(file);
                                            if (string.IsNullOrEmpty(fileName)) continue;

                                            var newRom = new GameRom(
                                                romName: fileName,
                                                romPath: file,
                                                extension: "", // 副檔名給予乾淨空字串
                                                platform: currentPlatform
                                            );
                                            newRom.RomFileName = fileName;
                                            newRom.Emulator = assignedEmu;

                                            _allScannedRoms.Add(newRom);
                                            existingPaths.Add(file);
                                            newCount++;
                                        }
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                System.Diagnostics.Debug.WriteLine($"[無副檔名增量掃描容錯]: {ex.Message}");
                            }
                        }
                    }
                }

                // 按遊戲名稱進行預設排序
                _allScannedRoms.Sort((x, y) => string.Compare(x.SortWeight, y.SortWeight, StringComparison.CurrentCulture));

                // 重新刷新 UI 與樹狀圖
                RomDataGrid.ItemsSource = null;
                RomDataGrid.ItemsSource = _allScannedRoms.FindAll(rom => rom.Platform.Equals(currentPlatform, StringComparison.OrdinalIgnoreCase));
                UpdatePlatformTreeView();
                ReSelectPlatformNode(currentPlatform);

                // 強制立刻同步鎖定、持久化快取寫入硬碟 JSON 檔 (採用先前的黃金安全路徑)
                await SaveRomCacheToDiskAsync();
                ApplyDefaultSort();

                string scanTypeStr = advancedScanWin.IsManualMode ? "精準手動挑選" : "資料夾全自動掃描";
                TxtStatus.Text = $"🔍 【{scanTypeStr}】完畢！成功新增 {newCount} 款遊戲，安全跳過 {skipCount} 款已存在的老老遊戲！";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"掃描或新增時發生錯誤: {ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnScan.IsEnabled = true;
                ScanProgressBar.Visibility = Visibility.Collapsed;
            }
        }
        private void ReSelectPlatformNode(string platformName)
        {
            // 遍歷樹狀圖的第一層（全部遊戲、各大類別）
            foreach (var item in PlatformTreeView.Items)
            {
                if (item is TreeViewItem firstLevelNode)
                {
                    // 檢查第一層節點（防呆）
                    if (firstLevelNode.Tag != null && firstLevelNode.Tag.ToString() == $"PLAT_{platformName}")
                    {
                        firstLevelNode.IsSelected = true;
                        firstLevelNode.Focus();
                        // 🔥【核心新增】：強迫右邊格子與左邊平台百分之百完全同步！
                        var platformRoms = _allScannedRoms.FindAll(r => r.Platform.Equals(platformName, StringComparison.OrdinalIgnoreCase));
                        RomDataGrid.ItemsSource = platformRoms;
                        return;
                    }

                    // 遍歷第二層（大類別底下的具體平台，如 家用主機 -> nes）
                    foreach (var subItem in firstLevelNode.Items)
                    {
                        if (subItem is TreeViewItem secondLevelNode)
                        {
                            if (secondLevelNode.Tag != null && secondLevelNode.Tag.ToString() == $"PLAT_{platformName}")
                            {
                                // 找到了！強制展開父節點，並選取該平台
                                firstLevelNode.IsExpanded = true;
                                secondLevelNode.IsSelected = true;
                                secondLevelNode.Focus(); // 讓焦點回到該節點上

                                // 🔥【核心新增】：強迫右邊格子與左邊平台百分之百完全同步！
                                // 這樣就能完美打破「右邊格子卡在我的最愛」的 UI 物理衝突！
                                var platformRoms = _allScannedRoms.FindAll(r => r.Platform.Equals(platformName, StringComparison.OrdinalIgnoreCase));
                                RomDataGrid.ItemsSource = platformRoms;
                                return;
                            }
                        }
                    }
                }
            }
        }
        // ⭕ 全新加入：專門伺候「已通關」勾選框的即時存檔線路
        // ⭕ 1. 勾選框（18+ 和 已通關）點擊時，立刻發動萬能存檔
        private async void CheckBox_Click(object? sender, RoutedEventArgs e)
        {
            await SaveRomCacheToDiskAsync();
        }

        // ⭕ 2. 文字欄位（別名、公司等）原地編輯完按 Enter 或點旁邊離開時，也立刻發動萬能存檔
        // ⭕ 2. 文字欄位（別名、公司等）原地編輯完按 Enter 或點旁邊離開時，也立刻發動萬能存檔
        private async void RomDataGrid_CellEditEnding(object? sender, System.Windows.Controls.DataGridCellEditEndingEventArgs e)
        {
            // ====================================================================
            // 🎯【鋼鐵字串與物件雙重暴力回填防線】：如果玩家按下 ESC
            // ====================================================================
            if (System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.Escape))
            {
                // 1. 找出當前正在打字的那個文字框，將畫面上的字強制洗回去
                var activeTextBox = e.EditingElement as System.Windows.Controls.TextBox
                                    ?? FindVisualChild<System.Windows.Controls.TextBox>(e.EditingElement);

                if (activeTextBox != null)
                {
                    activeTextBox.Text = _editingCellOriginalValue; // 畫面物理還原
                }

                // 3. 貼心回報狀態並直接沒收事件，不准它去碰下方的自動存檔邏輯
                TxtStatus.Text = "↩️ 偵測到您按下 ESC，已透過記憶體雙重快取物理還原原始數值！";
                return; // 就地安全退場
            }

            // ====================================================================
            // 💥【終極防護緊箍咒】：如果目前處於「資料編輯模式」，
            // 絕對禁止背景自動存檔偷跑去寫硬碟！把硬碟實體完全凍結在乾淨狀態！
            // ====================================================================
            if (_isEditingMode)
            {
                return; // 鋼鐵攔截，就地安全退場，不准碰硬碟！
            }

            // --------------------------------------------------------------------
            // ⬇️ 以下是你在一般檢視模式下（非資料編輯模式），改完格子後的正常存檔邏輯
            // --------------------------------------------------------------------
            await Dispatcher.InvokeAsync(async () =>
            {
                // 1. 純粹執行硬碟快取寫入
                await SaveRomCacheToDiskAsync();

                // 2. ⚡【強效定錨】：編輯格子結束時，只針對當下 Item 刷新，絕不呼叫全域重排
                if (RomDataGrid.ItemsSource != null)
                {
                    // 重新將全庫血緣再鎖定一次
                    foreach (var rom in _allScannedRoms)
                    {
                        if (rom.IsGroupParent)
                        {
                            var children = _allScannedRoms.Where(c => c.GroupId == rom.GroupId && c.IsGroupChild);
                            foreach (var child in children)
                            {
                                child.IsVisibleOnList = rom.IsGroupExpanded;
                            }
                        }
                    }

                    // 清乾淨欄位殘影箭頭
                    foreach (var col in RomDataGrid.Columns) col.SortDirection = null;

                    var nameColumn = RomDataGrid.Columns.FirstOrDefault(c => c.Header?.ToString() == "遊戲名稱");
                    if (nameColumn != null) nameColumn.SortDirection = System.ComponentModel.ListSortDirection.Ascending;

                    // 重新宣示主權：用 SortWeight 刷新檢視，不准自作聰明
                    var view = System.Windows.Data.CollectionViewSource.GetDefaultView(RomDataGrid.ItemsSource);
                    if (view != null)
                    {
                        view.SortDescriptions.Clear();
                        view.SortDescriptions.Add(new System.ComponentModel.SortDescription("SortWeight", System.ComponentModel.ListSortDirection.Ascending));
                        view.Refresh();
                    }
                }
            });
        }
        // ⭕ 3. 抽離出來的核心「萬能存檔引擎」
        private async System.Threading.Tasks.Task SaveRomCacheToDiskAsync()
        {
            try
            {
                string datsFolder = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats");
                if (!System.IO.Directory.Exists(datsFolder)) System.IO.Directory.CreateDirectory(datsFolder);

                string cachePath = System.IO.Path.Combine(datsFolder, "rom_cache.json");

                // ⭕ 設定 JSON 忽略循環引用，防止記憶體炸裂導致整機當機
                var options = new System.Text.Json.JsonSerializerOptions
                {
                    WriteIndented = true,
                    ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles
                };

                string cacheJson = System.Text.Json.JsonSerializer.Serialize(_allScannedRoms, options);
                await System.IO.File.WriteAllTextAsync(cachePath, cacheJson);

                TxtStatus.Text = "⚡ 遊戲變更資料已成功即時同步至 dats 快取庫！";
            }
            catch (Exception ex)
            {
                TxtStatus.Text = $"即時同步失敗: {ex.Message}";
            }
        }
        private void RomDataGrid_HorizontalPreviewKeyDown(object? sender, System.Windows.Input.KeyEventArgs e)
        {
            // ⭕ 防呆：如果表格目前沒有資料，或是正在刷新，立刻放行，避免抓取底層元件時引發作業系統核心崩潰
            if (RomDataGrid.ItemsSource == null || RomDataGrid.Items.Count == 0) return;
            // 只攔截左、右方向鍵
            if (e.Key == System.Windows.Input.Key.Left || e.Key == System.Windows.Input.Key.Right)
            {
                // 如果使用者正在儲存格內打字，放行不攔截
                if (e.OriginalSource is System.Windows.Controls.TextBox) return;

                // 挖出 DataGrid 內部的 ScrollViewer 物件
                var scrollViewer = GetDescendantByType<ScrollViewer>(RomDataGrid);
                if (scrollViewer != null)
                {
                    e.Handled = true; // 徹底封鎖 WPF 預設的平滑滾動行為

                    // 取得當前橫向已經滾動的像素總量
                    double currentOffset = scrollViewer.HorizontalOffset;

                    // 為了精準計算，我們需要跳過被凍結的「遊戲名稱」欄位 (FrozenColumnCount = 1)
                    // 我們只去算後面會動的那些欄位寬度
                    double targetOffset = currentOffset;
                    double accumulatedWidth = 0;

                    // 遍歷所有欄位
                    foreach (var column in RomDataGrid.Columns)
                    {
                        // 跳過第一個被凍結的遊戲名稱欄位不計入滑動像素
                        if (column == RomDataGrid.Columns[0]) continue;

                        double colWidth = column.ActualWidth > 0 ? column.ActualWidth : column.Width.Value;

                        if (e.Key == System.Windows.Input.Key.Right)
                        {
                            // 往右跳一欄：尋找第一個比當前 offset 還要大的欄位邊界
                            accumulatedWidth += colWidth;
                            if (accumulatedWidth > currentOffset + 1) // +1 防止浮點數誤差
                            {
                                targetOffset = accumulatedWidth;
                                break;
                            }
                        }
                        else if (e.Key == System.Windows.Input.Key.Left)
                        {
                            // 往左跳一欄：尋找前一個欄位的起始邊界
                            if (accumulatedWidth + colWidth >= currentOffset - 1)
                            {
                                targetOffset = accumulatedWidth;
                                break;
                            }
                            accumulatedWidth += colWidth;
                        }
                    }

                    // 強制底層 ScrollViewer 的橫向坐標直接閃現（Snap）到目標像素位置
                    scrollViewer.ScrollToHorizontalOffset(targetOffset);
                }
            }
        }

        // 輔助工具：在 WPF 的 UI 樹狀結構中深度挖掘指定類型的元件 (如 ScrollViewer)
        private T? GetDescendantByType<T>(DependencyObject element) where T : DependencyObject
        {
            if (element == null) return null;
            if (element is T target) return target;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            {
                var child = VisualTreeHelper.GetChild(element, i);
                var result = GetDescendantByType<T>(child);
                if (result != null) return result;
            }
            return null;
        }
        // 2. ⭕ 微調：當切換選單選項時
        private void RomDataGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            // 💡 核心攔截：如果正在資料編輯中，直接沒收此點擊訊號，使其無法觸發雙擊執行！
            if (_isEditingMode)
            {
                e.Handled = true;
                return;
            }
            // 🔥【防呆核心二】：如果目前處於「資料編輯模式」，雙擊滑鼠是要讓格子進入打字或點選狀態，絕對禁止啟動遊戲！
            //if (_isEditingMode) return;
            // 防呆檢查 1：確保使用者雙擊的是 DataGrid 的「行 (Row)」，而不是點到最上排的欄位標頭 (Header)
            var dependencyObject = e.OriginalSource as DependencyObject;
            while (dependencyObject != null && !(dependencyObject is System.Windows.Controls.DataGridRow))
            {
                // 如果使用者點到的是 ScrollViewer 的捲軸或邊框，直接退出不觸發
                if (dependencyObject is System.Windows.Controls.Primitives.DataGridColumnHeader) return;

                dependencyObject = VisualTreeHelper.GetParent(dependencyObject);
            }

            // 防呆檢查 2：如果點到的不是有效的行，或者點擊時沒有選中游戲，則退出
            if (dependencyObject == null) return;

            // 檢查目前選中的是不是遊戲物件
            if (RomDataGrid.SelectedItem is GameRom selectedRom)
            {
                // 💥【滑鼠雙擊生死攔截防線】：只要檔案被判定不存在，全面禁止執行！
                if (string.IsNullOrWhiteSpace(selectedRom.RomPath) || !System.IO.File.Exists(selectedRom.RomPath))
                {
                    e.Handled = true; // 拦截事件
                    TxtStatus.Text = $"❌ 啟動失敗！檔案已不存在：{selectedRom.RomPath}，禁止執行遊戲！";
                    System.Media.SystemSounds.Hand.Play();
                    return; // 物理死鎖
                }
                // 🔥【核心防線】：利用 InvokeAsync 將啟動程序排入 UI 隊列後方，徹底杜絕整機死鎖！
                Dispatcher.InvokeAsync(() =>
                {
                    try
                    {
                        QuickPlayCSharp.Models.Emulator? activeEmu = selectedRom.Emulator;

                        // 如果這款遊戲沒有指派模擬器，自動去抓該平台的預設第一組模擬器
                        if (activeEmu == null)
                        {
                            var targetPlatform = _customPlatforms.Find(p => p.PlatformName.Equals(selectedRom.Platform, StringComparison.OrdinalIgnoreCase));
                            if (targetPlatform != null && targetPlatform.Emulators != null && targetPlatform.Emulators.Count > 0)
                            {
                                activeEmu = targetPlatform.Emulators[0];
                            }
                        }

                        if (activeEmu == null || string.IsNullOrWhiteSpace(activeEmu.ExecutablePath))
                        {
                            MessageBox.Show($"無法啟動！遊戲【{selectedRom.RomName}】尚未指派有效的執行模擬器或路徑。", "系統提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                            return;
                        }

                        TxtStatus.Text = $"正在呼叫【{activeEmu.EmulatorName}】啟動遊戲：{selectedRom.RomName}...";

                        System.Diagnostics.ProcessStartInfo startInfo = new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = activeEmu.ExecutablePath,
                            Arguments = $"{activeEmu.BaseArguments} \"{selectedRom.RomPath}\"",
                            UseShellExecute = true
                        };

                        // 安全喚醒外部模擬器
                        ExecuteRomWithEmulator(selectedRom, activeEmu);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"無法啟動模擬器: {ex.Message}", "啟動失敗", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }, System.Windows.Threading.DispatcherPriority.Background); // 使用 Background 優先權確保安全
            }
        }
        // ⭕ 防呆機制一：「資料編輯 / 資料鎖定」按鈕狀態切換
        // 🔒 點擊【資料編輯 / 鎖定儲存】按鈕（滿血加固深拷貝防線）
        // 🔒 點擊【資料編輯 / 鎖定儲存】按鈕（維持搜尋視野完全體）
        private async void BtnToggleEdit_Click(object sender, RoutedEventArgs e)
        {
            if (!_isEditingMode)
            {
                // === 【準備進入編輯模式】 ===
                RomDataGrid.CommitEdit(DataGridEditingUnit.Row, true); // 防呆

                var options = new System.Text.Json.JsonSerializerOptions
                {
                    ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles
                };

                // 拍下當前大庫 100% 乾淨的純文字遺照
                _romsBackupJson = System.Text.Json.JsonSerializer.Serialize(_allScannedRoms, options);

                // 解鎖表格
                RomDataGrid.IsReadOnly = false;
                _isEditingMode = true;

                // UI 視覺切換
                BtnToggleEdit.Content = " 🔓 資料鎖定 ";
                BtnToggleEdit.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 180, 0));
                BtnCancelEdit.Visibility = Visibility.Visible;

                // 物理隱藏衝突按鈕
                BtnAddPlatform.Visibility = Visibility.Collapsed;
                BtnEditPlatform.Visibility = Visibility.Collapsed;
                if (BtnAddSeries != null) BtnAddSeries.Visibility = Visibility.Collapsed;
                if (BtnEditSeries != null) BtnEditSeries.Visibility = Visibility.Collapsed;
                BtnSettings.Visibility = Visibility.Collapsed;
                BtnClearList.Visibility = Visibility.Collapsed;
                if (BtnImportIni != null) BtnImportIni.Visibility = Visibility.Collapsed;
                BtnLaunchGame.Visibility = Visibility.Collapsed;

                PlatformTreeView.IsEnabled = false; // 🔒 鎖定左側類別

                TxtStatus.Text = "⚠️ 已解鎖安全防線！您可以自由修改遊戲內容，若想還原請點擊【放棄修改】。";

                RefreshListKeepSearchMode();
            }
            else
            {
                // === 【結束編輯模式，安全鎖定儲存】 ===
                RomDataGrid.CommitEdit(DataGridEditingUnit.Cell, true);
                RomDataGrid.CommitEdit(DataGridEditingUnit.Row, true);
                RomDataGrid.Focus();

                RomDataGrid.IsReadOnly = true;
                _isEditingMode = false;

                // UI 還原
                BtnToggleEdit.Content = " 🔒 資料編輯 ";
                BtnToggleEdit.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(224, 224, 224));
                BtnCancelEdit.Visibility = Visibility.Collapsed;

                // 按鈕大復活
                BtnAddPlatform.Visibility = Visibility.Visible;
                BtnEditPlatform.Visibility = Visibility.Visible;
                if (BtnAddSeries != null) BtnAddSeries.Visibility = Visibility.Visible;
                if (BtnEditSeries != null) BtnEditSeries.Visibility = Visibility.Visible;
                BtnSettings.Visibility = Visibility.Visible;
                BtnClearList.Visibility = Visibility.Visible;
                if (BtnImportIni != null) BtnImportIni.Visibility = Visibility.Visible;
                BtnLaunchGame.Visibility = Visibility.Visible;

                PlatformTreeView.IsEnabled = true;

                // 同步群組狀態
                foreach (var rom in _allScannedRoms)
                {
                    if (rom.IsGroupParent)
                    {
                        var children = _allScannedRoms.Where(c => c.GroupId == rom.GroupId && c.IsGroupChild);
                        foreach (var child in children)
                        {
                            child.ParentGroupName = rom.RomName;
                            child.IsVisibleOnList = rom.IsGroupExpanded;
                        }
                    }
                }

                ApplyDefaultSort();

                try
                {
                    // 🔒【安全加固】：硬碟寫入大門關閉，通告全域「此時不准讀取檔案」
                    _isSavingToDisk = true;
                    TxtStatus.Text = "⏳ 正在安全寫入遊戲快取檔案，請稍候...";

                    // 3. 真正持久化存入硬碟
                    await SaveRomCacheToDiskAsync();
                }
                finally
                {
                    // 🔓【解除鎖定】：寫入已 100% 完成，無論成功或失敗都重新對 F5 放行
                    _isSavingToDisk = false;
                }

                TxtStatus.Text = "🔒 資料已重新鎖定，儲存完畢！";

                // 後續在背景安全刷新視野
                _ = Dispatcher.InvokeAsync(() =>
                {
                    RefreshListKeepSearchMode();
                }, System.Windows.Threading.DispatcherPriority.Background);
            }
        }
        // 🔄 放棄修改：完美記憶體還原完全體（維持搜尋視野完全體）
        private async void BtnCancelEdit_Click(object sender, RoutedEventArgs e)
        {
            var boxResult = MessageBox.Show("確定要放棄本次所有的資料修改，並將大庫還原至修改前的狀態嗎？", "放棄修改確認", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (boxResult != MessageBoxResult.Yes) return;

            try
            {
                TxtStatus.Text = "🔄 正在發動還原線，回滾記憶體與硬碟檔案數據...";

                // 🎯【GPS 座標定位線】：在清空畫面之前，先把玩家目前選中的那款遊戲「記憶路徑」抓下來！
                string? targetRomPathToFocus = null;
                if (RomDataGrid.SelectedItem is GameRom currentlySelectedRom)
                {
                    targetRomPathToFocus = currentlySelectedRom.RomPath;
                }

                // 1. 強制切斷 DataGrid 當前可能正在進行的所有格子打字與 row 編輯
                RomDataGrid.CancelEdit(DataGridEditingUnit.Cell);
                RomDataGrid.CancelEdit(DataGridEditingUnit.Row);
                RomDataGrid.ItemsSource = null; // 核心絕招：斷開雙向綁定，防止背景回寫

                // 2. 【鋼鐵重灌】：解析我們 100% 乾淨的備份字串，原地洗白總庫！
                if (!string.IsNullOrEmpty(_romsBackupJson))
                {
                    var options = new System.Text.Json.JsonSerializerOptions
                    {
                        ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles
                    };
                    var restoredRoms = System.Text.Json.JsonSerializer.Deserialize<List<GameRom>>(_romsBackupJson, options);
                    if (restoredRoms != null)
                    {
                        _allScannedRoms.Clear(); // 澈底清空被污染的髒總庫

                        // 重新繫結還原後遊戲與實體模擬器的映射關係
                        foreach (var rom in restoredRoms)
                        {
                            if (_customPlatforms != null)
                            {
                                var platConfig = _customPlatforms.Find(p => p.PlatformName.Equals(rom.Platform, StringComparison.OrdinalIgnoreCase));
                                if (platConfig != null && platConfig.Emulators?.Count > 0)
                                {
                                    var matchedEmu = platConfig.Emulators.Find(em => em.EmulatorName == rom.Emulator?.EmulatorName);
                                    rom.Emulator = matchedEmu ?? platConfig.Emulators[0];
                                }
                            }
                            _allScannedRoms.Add(rom); // 安全裝填回正宗的總大庫
                        }
                    }
                }

                // 3. 還原唯讀狀態與 UI 鎖定
                RomDataGrid.IsReadOnly = true;
                _isEditingMode = false;

                BtnToggleEdit.Content = " 🔒 資料編輯 ";
                BtnToggleEdit.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(224, 224, 224));
                BtnCancelEdit.Visibility = Visibility.Collapsed;

                // 隱藏按鈕大復活
                BtnAddPlatform.Visibility = Visibility.Visible;
                BtnEditPlatform.Visibility = Visibility.Visible;
                if (BtnAddSeries != null) BtnAddSeries.Visibility = Visibility.Visible;
                if (BtnEditSeries != null) BtnEditSeries.Visibility = Visibility.Visible;
                BtnSettings.Visibility = Visibility.Visible;
                BtnClearList.Visibility = Visibility.Visible;
                if (BtnImportIni != null) BtnImportIni.Visibility = Visibility.Visible;
                BtnLaunchGame.Visibility = Visibility.Visible;

                PlatformTreeView.IsEnabled = true;

                // 4. 【終極物理洗白存檔】：覆蓋硬碟 JSON
                await SaveRomCacheToDiskAsync();

                // ❌ 物理刪除：UpdatePlatformTreeView(); ➔ 拔除内鬼指令
                // ❌ 物理刪除：PlatformTreeView_SelectedItemChanged 相關代碼 ➔ 徹底切斷重置訊號

                // ====================================================================
                // 🎯【核心修正】：在 UI 重新加載資料前，直接用 RefreshListKeepSearchMode 代替 TreeView 切換！
                // 這樣大庫還原的同時，畫面依然死死固定在搜尋範圍內！
                // ====================================================================
                RefreshListKeepSearchMode();

                // ====================================================================
                // 🎯【鐵壁視覺定錨防線】：在 UI 重新綁定就緒的最後一微秒，自動追蹤定位並捲動！
                // ====================================================================
                var _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (RomDataGrid.ItemsSource != null)
                    {
                        // A. 清乾淨欄位箭頭，強行灌入排序
                        foreach (var col in RomDataGrid.Columns) col.SortDirection = null;
                        var nameColumn = RomDataGrid.Columns.FirstOrDefault(c => c.Header?.ToString() == "遊戲名稱");
                        if (nameColumn != null)
                        {
                            nameColumn.SortDirection = System.ComponentModel.ListSortDirection.Ascending;
                        }
                        RomDataGrid.Items.Refresh(); // 逼迫所有儲存格重新渲染

                        // B. 【GPS 物理咬死回滾焦點】
                        if (!string.IsNullOrEmpty(targetRomPathToFocus))
                        {
                            foreach (var item in RomDataGrid.Items)
                            {
                                if (item is GameRom rowRom && rowRom.RomPath == targetRomPathToFocus)
                                {
                                    RomDataGrid.SelectedItem = item;
                                    RomDataGrid.ScrollIntoView(item);

                                    var rowContainer = RomDataGrid.ItemContainerGenerator.ContainerFromItem(item) as System.Windows.Controls.DataGridRow;
                                    rowContainer?.Focus();
                                    break;
                                }
                            }
                        }
                    }
                }), System.Windows.Threading.DispatcherPriority.Background);

                TxtStatus.Text = "↩️ 放棄修改成功！資料已重置回溯，且視覺已自動導航至您剛才選取的遊戲！";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"放棄修改時發生未預期錯誤：{ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        // ⭕ 防呆機制二：「放棄修改」一鍵倒回原始狀態 (記憶位置全自動對齊版)
        private bool _isRebootingByF5 = false;
        private void MainWindow_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.F5)
            {
                e.Handled = true;

                // ====================================================================
                // 🛡️【F5 轉生安全盾】：如果舊視窗還在背景寫入硬碟快取，直接物理攔截！
                // 絕不允許新視窗提早出生去撞車讀取還沒寫完的 json！
                // ====================================================================
                if (_isSavingToDisk)
                {
                    TxtStatus.Text = "⚠️ 系統正在安全寫入硬碟快取中，請等提示完成後再按 F5 重載！";
                    return; // 💥 物理沒收！就地安全退場，保護檔案與新視窗的生命安全
                }

                try
                {
                    // 1. ⚡【降維打擊】：在按鍵落下的這一毫秒，視窗最健康，強行奪取座標並寫檔！
                    var settings = new WindowSettings();
                    if (this.WindowState == WindowState.Maximized)
                    {
                        settings.Width = this.RestoreBounds.Width;
                        settings.Height = this.RestoreBounds.Height;
                        settings.Left = this.RestoreBounds.Left;
                        settings.Top = this.RestoreBounds.Top;
                        settings.State = WindowState.Maximized;
                    }
                    else
                    {
                        settings.Width = this.Width;
                        settings.Height = this.Height;
                        settings.Left = this.Left;
                        settings.Top = this.Top;
                        settings.State = WindowState.Normal;
                    }

                    // 強制壓入硬碟，不給 WPF 任何反應時間
                    string settingsPath = GetWindowSettingsPath();
                    string windowJson = System.Text.Json.JsonSerializer.Serialize(settings, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
                    File.WriteAllText(settingsPath, windowJson);

                    // 2. 啟動防寫鎖定開關，告訴 OnClosing 等一下不要再覆寫污染了！
                    _isRebootingByF5 = true;

                    // 3. 取得目前選取的平台標籤與遊戲歷史座標
                    string currentTag = "ALL_GAMES";
                    if (PlatformTreeView.SelectedItem is TreeViewItem selectedNode && selectedNode.Tag != null)
                    {
                        currentTag = selectedNode.Tag.ToString()!;
                    }

                    // 4. 🔥【物理重載轉生】
                    MainWindow freshWindow = new MainWindow(currentTag);
                    Application.Current.MainWindow = freshWindow;
                    freshWindow.Show();

                    this.Close();
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"F5 重載失敗: {ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
        private void RomDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (RomDataGrid.SelectedItem is GameRom selectedRom && !string.IsNullOrEmpty(selectedRom.RomPath))
            {
                try
                {
                    string cacheDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats");
                    if (!Directory.Exists(cacheDir)) Directory.CreateDirectory(cacheDir);

                    // 🎯 抓出目前左側樹狀圖真正選中的節點 Tag (例如 PLAT_nes 或者是 FAVORITE_GAMES)
                    string currentTag = "ALL_GAMES"; // 預設值
                    if (PlatformTreeView.SelectedItem is TreeViewItem selectedNode && selectedNode.Tag != null)
                    {
                        currentTag = selectedNode.Tag.ToString()!;
                    }

                    // 🌟 🔥【核心修正】：寫入兩行資料！
                    // 第一行：ROM 物理路徑
                    // 第二行：當時選取的視圖標籤 (Tag)
                    string historyContent = $"{selectedRom.RomPath}\n{currentTag}";

                                string lastRomFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "last_selected_rom.txt");
                                File.WriteAllText(lastRomFile, historyContent);
                }
                 catch { /* 安全放行，避免頻繁點擊造成檔案暫時鎖定報錯 */ }
            }
        }
        // ⭕ 終極定位：在 DataGrid 中找出指定的遊戲，高亮選取並自動捲動到該位置
        // ⭕ 終極定位：在 DataGrid 中找出指定的遊戲，高亮選取、捲動、並強行鎖死鍵盤焦點以利按 Enter 啟動
        // ⭕ 終極定位：型別安全版 (完美消除 CS8600 警告與 CS4014 警告)
        private async Task FocusAndScrollToRom(string targetRomPath)
        {
            if (string.IsNullOrEmpty(targetRomPath) || RomDataGrid.ItemsSource == null) return;

            GameRom? foundRom = null;
            int targetIndex = -1;
            int index = 0;

            // 1. 同時找出 ROM 實體與它在目前列表中的「精準行數 (Index)」
            foreach (var item in RomDataGrid.ItemsSource)
            {
                if (item is GameRom rom && rom.RomPath == targetRomPath)
                {
                    foundRom = rom;
                    targetIndex = index;
                    break;
                }
                index++;
            }

            if (foundRom != null && targetIndex != -1)
            {
                RomDataGrid.SelectedItem = foundRom;

                // 2. ⚡【終極置頂黑魔法】：直接抓出 DataGrid 內部的 ScrollViewer
                // 透過強制將滾動條的起點設為 targetIndex，無論第一頁還是最後一頁，100% 強制置頂！
                var scrollViewer = GetDescendantByType<ScrollViewer>(RomDataGrid);
                if (scrollViewer != null)
                {
                    scrollViewer.ScrollToVerticalOffset(targetIndex);
                }
                else
                {
                    // 備援方案
                    RomDataGrid.ScrollIntoView(foundRom);
                }

                // 🔥 3. 完美保留你原汁原味的黃金焦點與 Enter 鍵防線
                await this.Dispatcher.InvokeAsync(() =>
                {
                    DataGridRow? row = RomDataGrid.ItemContainerGenerator.ContainerFromItem(foundRom) as DataGridRow;

                    if (row != null)
                    {
                        row.Focus();

                        if (RomDataGrid.Columns.Count > 0)
                        {
                            var cellContent = RomDataGrid.Columns[0].GetCellContent(row);
                            if (cellContent != null && cellContent.Parent is DataGridCell cell)
                            {
                                cell.Focus(); // 真正鎖死，完美響應 Enter 執行！
                            }
                        }
                    }
                    else
                    {
                        RomDataGrid.Focus();
                    }
                }, System.Windows.Threading.DispatcherPriority.Background);
            }
        }

        // 💡 輔助方法：用來在 WPF 樹狀結構中挖出內建的 ScrollViewer 元件
        private T? GetDescendantByType<T>(Visual element) where T : Visual
        {
            if (element == null) return null;
            if (element is T) return (T)element;
            T? foundElement = null;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            {
                Visual child = (Visual)VisualTreeHelper.GetChild(element, i);
                foundElement = GetDescendantByType<T>(child);
                if (foundElement != null) break;
            }
            return foundElement;
        }
        // ⭕ 鍵盤字母極速跳轉定位功能
        // ⭕ 鍵盤連續字母極速跳轉定位功能（支援 2 個字、3 個字或更多字母字串比對）
        private async void RomDataGrid_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            // 1. 物理防線：確保使用者此時「不是」在文字框（TextBox）裡編輯資料，否則打字會被誤觸
            if (e.OriginalSource is System.Windows.Controls.TextBox) return;

            // 2. 將按鍵轉換為字串（只處理 A ~ Z 的英文字母）
            char targetChar = '\0';
            string pressedKey = e.Key.ToString();
            if (pressedKey.Length == 1 && char.IsLetter(pressedKey[0]))
            {
                targetChar = char.ToUpper(pressedKey[0]);
            }
            // 2. 🔥【全新支援】：處理主鍵盤數字鍵 (D0 - D9)
            else if (pressedKey.Length == 2 && pressedKey.StartsWith("D") && char.IsDigit(pressedKey[1]))
            {
                targetChar = pressedKey[1];
            }
            // 3. 🔥【全新支援】：處理右側九宮格數字鍵 (NumPad0 - NumPad9)
            else if (pressedKey.StartsWith("NumPad") && pressedKey.Length == 7 && char.IsDigit(pressedKey[6]))
            {
                targetChar = pressedKey[6]; // 抓取 "NumPadX" 的最後一個字元
            }
            if (RomDataGrid.ItemsSource == null) return;

            if (targetChar != '\0')
            {
                // 3. 核心計時重置防線：每次按鍵時先停掉舊的計時，並把新字元累加進去
                _searchResetTimer?.Stop();
                _searchPrefixBuffer += targetChar;
                _searchResetTimer?.Start(); // 重新開始倒數 1 秒

                string searchPattern = _searchPrefixBuffer;
                TxtStatus.Text = $"🔍 正在尋找開頭為 \"{searchPattern}\" 的遊戲...";

                // 4. 尋找第一個名稱（RomName）是以這串累積字母開頭的遊戲
                GameRom? targetRom = null;
                foreach (var item in RomDataGrid.ItemsSource)
                {
                    if (item is GameRom rom && !string.IsNullOrEmpty(rom.RomName))
                    {
                        string cleanName = rom.RomName.TrimStart();
                        // 💡 改用 StartsWith 進行整串開頭比對，取代原本只能判斷 [0] 的限制
                        if (cleanName.StartsWith(searchPattern, StringComparison.OrdinalIgnoreCase))
                        {
                            targetRom = rom;
                            break; // 抓到第一款完全相符的就立刻停下
                        }
                    }
                }

                // 5. 🔥【神定位】：如果找到了，立刻發動高亮、捲動與焦點鎖死防線
                if (targetRom != null && !string.IsNullOrEmpty(targetRom.RomPath))
                {
                    // 標記此事件已被處理，防止 WPF 觸發預設行為而搞丟焦點
                    e.Handled = true;

                    // 呼叫你的高強度非同步定位方法
                    await FocusAndScrollToRom(targetRom.RomPath);
                }
            }
        }
        // ⭕ 【全新功能】：點擊「執行遊戲」按鈕事件
        // ⭕ 點擊「執行遊戲」按鈕事件（修正 Lambda 閉包變數綁定陷阱，並加入失效檔案死鎖防線）
        private void BtnLaunchGame_Click(object sender, RoutedEventArgs e)
        {
            // 1. 檢查右邊 DataGrid 是否有選中遊戲
            if (RomDataGrid.SelectedItem is not GameRom selectedRom)
            {
                MessageBox.Show("請先從右側列表中選擇一款你想遊玩的遊戲！", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // 💥【鐵壁生死防線】：如果硬碟實體檔案不存在，禁止做任何執行遊戲的動作！
            if (string.IsNullOrWhiteSpace(selectedRom.RomPath) || !System.IO.File.Exists(selectedRom.RomPath))
            {
                TxtStatus.Text = $"❌ 啟動失敗！檔案已不存在：{selectedRom.RomPath}，禁止執行遊戲！";
                System.Media.SystemSounds.Hand.Play(); // 播放系統警告音
                return; // 鋼鐵攔截，物理斷後，絕對不准往下讀取模擬器配置與開檔
            }

            if (string.IsNullOrEmpty(selectedRom.Platform))
            {
                MessageBox.Show("該遊戲未指定平台，無法對應模擬器！", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            // 2. 根據目前遊戲的平台，撈出該平台配置的所有模擬器
            var platformConfig = _customPlatforms.Find(p => p.PlatformName.Equals(selectedRom.Platform, StringComparison.OrdinalIgnoreCase));

            if (platformConfig == null || platformConfig.Emulators == null || platformConfig.Emulators.Count == 0)
            {
                MessageBox.Show($"目前平台【{selectedRom.Platform}】尚未設定任何模擬器！\n請先到「修改平台」中綁定模擬器核心。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 3. 核心分流判斷
            if (platformConfig.Emulators.Count == 1)
            {
                // 🎯【情境 A：只有一個模擬器】 -> 直接執行
                var singleEmu = platformConfig.Emulators[0];
                ExecuteRomWithEmulator(selectedRom, singleEmu);
            }
            else
            {
                // 🎯【情境 B：有多個模擬器】 -> 彈出下拉選單
                ContextMenu emuMenu = new ContextMenu();

                foreach (var emu in platformConfig.Emulators)
                {
                    // 🔥【黃金修正點】：在 loop 內部宣告一個區域變數
                    // 確保 Lambda 表達式在點擊時，綁定的是「當前這一個」獨立的模擬器，而不是迴圈最後一個！
                    var currentEmu = emu;

                    MenuItem item = new MenuItem();
                    item.Header = $"▶ 使用 {currentEmu.EmulatorName} 執行";

                    // 綁定點擊事件
                    item.Click += (s, args) =>
                    {
                        // 確保點下去時，能精準抓到對應的模擬器核心
                        ExecuteRomWithEmulator(selectedRom, currentEmu);
                    };

                    emuMenu.Items.Add(item);
                }

                // 將選單錨定在「執行遊戲」按鈕的下方彈出
                emuMenu.PlacementTarget = sender as Button;
                emuMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                emuMenu.IsOpen = true;
            }
        }

        private void BtnLaunchGame_RightClick(object sender, RoutedEventArgs e)
        {
            // 1. 檢查右邊 DataGrid 是否有選中遊戲
            if (RomDataGrid.SelectedItem is not GameRom selectedRom)
            {
                MessageBox.Show("請先從右側列表中選擇一款你想遊玩的遊戲！", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (string.IsNullOrEmpty(selectedRom.Platform))
            {
                MessageBox.Show("該遊戲未指定平台，無法對應模擬器！", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            // 2. 根據目前遊戲的平台，撈出該平台配置的所有模擬器
            var platformConfig = _customPlatforms.Find(p => p.PlatformName.Equals(selectedRom.Platform, StringComparison.OrdinalIgnoreCase));

            if (platformConfig == null || platformConfig.Emulators == null || platformConfig.Emulators.Count == 0)
            {
                MessageBox.Show($"目前平台【{selectedRom.Platform}】尚未設定任何模擬器！\n請先到「修改平台」中綁定模擬器核心。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 3. 🎯【直發防線】：不再判斷 Count == 1 還是大於 1！
            // 一律直接撈取清單中的第一顆 (Index 0) 作為預設模擬器，直接全速執行，不再彈出選單干擾！
            var defaultEmu = platformConfig.Emulators[0];
            ExecuteRomWithEmulator(selectedRom, defaultEmu);
        }
        // ⭕ 實體物理執行遊戲核心方法（請確保欄位名稱與你專案中定義的完全對齊）
        // 🚀 實體物理執行遊戲核心方法（升級：%ROM% 與 %ROMNAME% 萬用字元解析引擎）
        // 🚀 實體物理執行遊戲核心方法（完全體：啟動隱藏介面、結束全自動無縫彈回）
        // ⭕ 實體物理執行遊戲核心方法（完全體：啟動隱藏介面、結束全自動無縫彈回、新增 %ROMNOEXT% 巨集支援）
        private async void ExecuteRomWithEmulator(GameRom rom, Emulator emu)
        {
            if (rom == null || emu == null) return;

            try
            {
                // 🎯【全方位巨集大對齊】：準備原本的基礎路徑
                string fullRomPath = rom.RomPath;
                string pureRomName = !string.IsNullOrEmpty(rom.RomFileName)
                    ? rom.RomFileName
                    : System.IO.Path.GetFileNameWithoutExtension(fullRomPath);

                // ====================================================================
                // 🌟【全新擴充：物理提取無副檔名完整路徑】
                // 透過 Path.ChangeExtension(..., null) 物理抹除點與尾巴，只保留 [磁碟機:\目錄\檔名]
                // ====================================================================
                string romNoExtPath = string.IsNullOrWhiteSpace(fullRomPath)
                    ? ""
                    : System.IO.Path.ChangeExtension(fullRomPath, null);

                TxtStatus.Text = $"正在整備自動化環境，準備啟動遊戲【{rom.RomName}】...";

                // ====================================================================
                // 🕹️ 【第一順位】：啟動遊戲同步開啟 JoyToKey
                // ====================================================================
                if (emu.LaunchJoy2Key && !string.IsNullOrWhiteSpace(emu.JoyToKeyCommand))
                {
                    try
                    {
                        string j2kCmd = emu.JoyToKeyCommand
                            .Replace("%ROM%", fullRomPath)
                            .Replace("%ROMNAME%", pureRomName)
                            .Replace("{rom_path}", fullRomPath)
                            .Trim();

                        ExecuteCommandHidden(j2kCmd);
                        TxtStatus.Text = "🕹️ JoyToKey 已發動，等待搖桿環境就緒...";
                        await System.Threading.Tasks.Task.Delay(400);
                    }
                    catch (Exception ex)
                    {
                        TxtStatus.Text = $"⚠️ JoyToKey 啟動失敗: {ex.Message}";
                    }
                }

                // ====================================================================
                // 💿 【第二順位】：執行模擬器前掛載光碟（新增 %ROMNOEXT% 支援）
                // ====================================================================
                if (emu.MountDiscBeforeRun && !string.IsNullOrWhiteSpace(emu.MountCommand))
                {
                    try
                    {
                        // 🎯 執行鏈結代換，加入全新的 %ROMNOEXT% 鋼鐵物理替換線
                        string mountCmd = emu.MountCommand
                            .Replace("%ROMNOEXT%", romNoExtPath) // 💥 先行高優先權替換，防止被 %ROM% 誤切
                            .Replace("%ROM%", fullRomPath)
                            .Replace("%ROMNAME%", pureRomName)
                            .Replace("{rom_path}", fullRomPath)
                            .Trim();

                        ExecuteCommandHidden(mountCmd);
                        TxtStatus.Text = "💿 虛擬光碟掛載命令已送出，等待 Windows 檔案系統載入磁碟...";
                        await System.Threading.Tasks.Task.Delay(1800);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"虛擬光碟掛載失敗，模擬器仍將嘗試開啟：\n{ex.Message}", "自動化警告", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }

                // ====================================================================
                // 🚀 【第三順位】：正式執行模擬器（已升級：%ROM% / %ROMNOEXT% 代換 + 專屬參數尾隨鏈結防線）
                // ====================================================================
                TxtStatus.Text = $"▶ 模擬器啟動中：【{rom.RomName}】";

                string emuPath = emu.ExecutablePath;
                string arguments = "";

                // 🎯 1. 優先處理模擬器本體的基礎參數與 %ROM% 巨集代換
                if (!string.IsNullOrWhiteSpace(emu.BaseArguments))
                {
                    string baseArgs = emu.BaseArguments;

                    if (baseArgs.Contains("%ROMNOEXT%") || baseArgs.Contains("%ROM%"))
                    {
                        // 💥 物理代換：將 %ROMNOEXT% 與 %ROM% 轉為實體路徑（自動包覆雙引號）
                        arguments = baseArgs
                            .Replace("%ROMNOEXT%", $"\"{romNoExtPath}\"")
                            .Replace("%ROM%", $"\"{fullRomPath}\"");
                    }
                    else
                    {
                        // 備援方案：若參數內沒寫巨集，自動在尾端補上安全空格，並黏上帶副檔名的完整路徑
                        if (baseArgs.Length > 0 && !baseArgs.EndsWith(" ")) baseArgs += " ";
                        arguments = $"{baseArgs}\"{fullRomPath}\"";
                    }
                }
                else
                {
                    // 模擬器完全沒設定預設參數時，預設帶入 ROM 實體路徑
                    arguments = $"\"{fullRomPath}\"";
                }

                // ====================================================================
                // 💥【全新擴充：專屬參數物理鏈結防線】
                // 如果目前這款遊戲在 DataGrid 列表中有被玩家設定「專屬參數」，
                // 鐵壁般將其精準接在「模擬器預設參數 + ROM路徑」的最後面！
                // ====================================================================
                if (!string.IsNullOrWhiteSpace(rom.Parameters))
                {
                    string customParam = rom.Parameters.Trim();
                    // 確保前方有空格隔開，防止字串黏在一起導致模擬器不認得
                    if (!arguments.EndsWith(" ")) arguments += " ";

                    arguments += customParam;
                }

                // 🎯 灌入我們組裝完成的「終極完全體命令列」
                var emuStartInfo = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = emuPath,
                    Arguments = arguments,
                    UseShellExecute = emu.UseShellExecute ?? false,
                    WorkingDirectory = System.IO.Path.GetDirectoryName(emuPath)
                };

                this.Hide();

                using (var emuProcess = System.Diagnostics.Process.Start(emuStartInfo))
                {
                    if (emuProcess != null)
                    {
                        await System.Threading.Tasks.Task.Run(() => emuProcess.WaitForExit());
                    }
                }

                this.Show();
                this.Focus();
                TxtStatus.Text = $"🎮 遊戲【{rom.RomName}】執行結束，主視窗已還原。";

                // ====================================================================
                // 🛑 【退場機制】：執行模擬器後卸載光碟（同步相容 %ROMNOEXT%）
                // ====================================================================
                if (emu.UnmountDiscAfterExit && !string.IsNullOrWhiteSpace(emu.UnmountCommand))
                {
                    try
                    {
                        TxtStatus.Text = "♻️ 正在執行光碟退場機制，清理虛擬光碟機...";

                        string unmountCmd = emu.UnmountCommand
                            .Replace("%ROMNOEXT%", romNoExtPath) // 💥 卸載命令也完美支援
                            .Replace("%ROM%", fullRomPath)
                            .Replace("%ROMNAME%", pureRomName)
                            .Replace("{rom_path}", fullRomPath)
                            .Trim();

                        ExecuteCommandHidden(unmountCmd);
                    }
                    catch (Exception ex)
                    {
                        TxtStatus.Text = $"⚠️ 虛擬光碟卸載失敗: {ex.Message}";
                    }
                }
            }
            catch (Exception ex)
            {
                this.Show();
                MessageBox.Show($"遊戲啟動鏈結崩潰: {ex.Message}", "執行錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        // 🛠️ 輔助小工具：在背景安安靜靜執行命令列（不彈出黑色 CMD 視窗打擾玩家）
        // 🎯【終極執行防線】：不再透過 cmd.exe 轉手，直接物理呼叫執行檔，徹底解決雙引號被吞噬的 Bug！
        private void ExecuteCommandHidden(string fullCommand)
        {
            if (string.IsNullOrWhiteSpace(fullCommand)) return;

            try
            {
                string exePath = string.Empty;
                string arguments = string.Empty;

                // 💡 智慧解析：如果命令是以雙引號開頭（例如 "C:\Program Files\...\DTCommandLine.exe" ...）
                if (fullCommand.StartsWith("\""))
                {
                    int nextQuote = fullCommand.IndexOf("\"", 1);
                    if (nextQuote > 0)
                    {
                        exePath = fullCommand.Substring(1, nextQuote - 1);
                        arguments = fullCommand.Substring(nextQuote + 1).Trim();
                    }
                }
                else
                {
                    // 如果沒有雙引號，代表路徑沒有空格，直接用第一個空格切開
                    int firstSpace = fullCommand.IndexOf(" ");
                    if (firstSpace > 0)
                    {
                        exePath = fullCommand.Substring(0, firstSpace);
                        arguments = fullCommand.Substring(firstSpace + 1).Trim();
                    }
                    else
                    {
                        exePath = fullCommand;
                    }
                }

                // 防呆：如果切出來的執行檔路徑是空的，就退回原有的執行方式
                if (string.IsNullOrWhiteSpace(exePath)) return;

                var startInfo = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = exePath,        // 🎯 直接把 "DTCommandLine.exe" 填在這裡
                    Arguments = arguments,      // 🎯 把剩下的參數填在這裡
                    CreateNoWindow = true,     // 依安安靜靜在背景執行
                    UseShellExecute = false,
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
                };

                using (var proc = System.Diagnostics.Process.Start(startInfo))
                {
                    // 讓外部掛載程式在背景跑完
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[自動化命令發動失敗]: {ex.Message}");
            }
        }
        private void RomContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            // 🎯【群組核心擴充】：同時抓取多選清單與單選物件
            var selectedItems = RomDataGrid.SelectedItems.Cast<GameRom>().ToList();
            if (selectedItems.Count == 0) return;

            var selectedRom = selectedItems.First(); // 拿第一個當作單選判定參考

            // ====================================================================
            // 💥【最高優先權：右鍵物理蒸發防線】
            // 如果目前選中的遊戲檔案在硬碟上不存在，直接沒收右鍵訊號，徹底不跳選單！
            // ====================================================================
            if (string.IsNullOrWhiteSpace(selectedRom.RomPath) || !System.IO.File.Exists(selectedRom.RomPath))
            {
                e.Handled = true; // 沒收此事件，告訴 WPF 不要開窗
                if (sender is ContextMenu errorMenu)
                {
                    errorMenu.IsOpen = false; // 強制將選單閉合
                }
                TxtStatus.Text = $"⚠️ 檔案已不存在：{selectedRom.RomPath}，右鍵選單已安全封鎖。";
                System.Media.SystemSounds.Hand.Play();
                return; // 直接攔截退場
            }

            if (sender is ContextMenu menu)
            {
                // 1. 撈取所有群組相關的右鍵選單項目（請確保您的 XAML 有定義這些 Name）
                var itemCreateGroup = menu.Items.Cast<Control>().FirstOrDefault(i => i.Name == "MenuCreateGroup") as MenuItem;
                var itemUngroup = menu.Items.Cast<Control>().FirstOrDefault(i => i.Name == "MenuUngroup") as MenuItem;
                var itemToggleGroup = menu.Items.Cast<Control>().FirstOrDefault(i => i.Name == "MenuToggleGroup") as MenuItem;

                // ==========================================================
                // 📁 【群組動態顯示分流防線】
                // ==========================================================
                if (selectedItems.Count > 1)
                {
                    // 情況 A：選取了 2 個以上的遊戲 ➡️ 只能建立群組，隱藏取消與展開
                    if (itemCreateGroup != null) itemCreateGroup.Visibility = Visibility.Visible;
                    if (itemUngroup != null) itemUngroup.Visibility = Visibility.Collapsed;
                    if (itemToggleGroup != null) itemToggleGroup.Visibility = Visibility.Collapsed;
                }
                else
                {
                    // 情況 B：只選取單一遊戲
                    if (selectedRom.IsGroupParent)
                    {
                        // 它是群組大頭 ➡️ 隱藏建立群組，改秀「取消群組」與「展開/收合」
                        if (itemCreateGroup != null) itemCreateGroup.Visibility = Visibility.Collapsed;
                        if (itemUngroup != null) itemUngroup.Visibility = Visibility.Visible;
                        if (itemToggleGroup != null)
                        {
                            itemToggleGroup.Visibility = Visibility.Visible;
                            itemToggleGroup.Header = selectedRom.IsGroupExpanded ? "📁 收合群組" : "📂 展開群組";
                        }
                    }
                    else
                    {
                        // 它是一般遊戲 ➡️ 隱藏所有群組專屬選項
                        if (itemCreateGroup != null) itemCreateGroup.Visibility = Visibility.Collapsed;
                        if (itemUngroup != null) itemUngroup.Visibility = Visibility.Collapsed;
                        if (itemToggleGroup != null) itemToggleGroup.Visibility = Visibility.Collapsed;
                    }
                }

                // ==========================================================
                // 🌟【全新擴充】：功能 1 & 2 - 最上層的動態執行防線
                // ==========================================================
                var itemLaunch = menu.Items.Cast<Control>().FirstOrDefault(i => i.Name == "MenuDirectLaunch") as MenuItem;
                var itemLaunchWith = menu.Items.Cast<Control>().FirstOrDefault(i => i.Name == "MenuLaunchWith") as MenuItem;

                // 🎯【智慧分流防線】：用 if-else 代替強行 return，讓編輯狀態與狀態文字刷新並存
                if (_isEditingMode)
                {
                    // A 情況：如果正在編輯中，強制隱藏這兩個執行選單，且「跳過」中間撈取模擬器的計算
                    if (itemLaunch != null) itemLaunch.Visibility = Visibility.Collapsed;
                    if (itemLaunchWith != null) itemLaunchWith.Visibility = Visibility.Collapsed;
                }
                else
                {
                    // B 情況：正常非編輯模式，確保它們恢復顯示（Visible），並開始計算延伸選單
                    // 💡 注意：如果選取多個遊戲，或者選中群組內的子遊戲，通常不提供直接執行
                    if (selectedItems.Count > 1 || selectedRom.IsGroupChild)
                    {
                        if (itemLaunch != null) itemLaunch.Visibility = Visibility.Collapsed;
                        if (itemLaunchWith != null) itemLaunchWith.Visibility = Visibility.Collapsed;
                    }
                    else
                    {
                        if (itemLaunch != null) itemLaunch.Visibility = Visibility.Visible;
                        if (itemLaunchWith != null) itemLaunchWith.Visibility = Visibility.Visible;

                        if (itemLaunch != null && itemLaunchWith != null)
                        {
                            // 每次滑鼠右鍵打開時，先清空上一次留下來的延伸模擬器子清單，避免重複疊加
                            itemLaunchWith.Items.Clear();

                            if (selectedRom.IsExecutable)
                            {
                                // 🔍 尋找這個遊戲目前所屬的平台設定 (CustomPlatformConfig)
                                var currentPlatformConfig = _customPlatforms.FirstOrDefault(p =>
                                    p.PlatformName.Equals(selectedRom.Platform, StringComparison.OrdinalIgnoreCase));

                                // 如果有找到平台，且該平台在設定裡有綁定模擬器
                                if (currentPlatformConfig != null && currentPlatformConfig.Emulators != null && currentPlatformConfig.Emulators.Count > 0)
                                {
                                    foreach (var emu in currentPlatformConfig.Emulators)
                                    {
                                        // 為每一顆模擬器建立二級延伸子選單項目
                                        var emuItem = new MenuItem
                                        {
                                            Header = $"▶ 使用 {emu.EmulatorName} 啟動",
                                            Tag = emu // 💡 將實體模擬器物件藏在 Tag 裡
                                        };
                                        // 💥【鐵壁生死防線】：如果硬碟實體檔案不存在，禁止做任何執行遊戲的動作！
                                        if (string.IsNullOrWhiteSpace(selectedRom.RomPath) || !System.IO.File.Exists(selectedRom.RomPath))
                                        {
                                            TxtStatus.Text = $"❌ 啟動失敗！檔案已不存在：{selectedRom.RomPath}，禁止執行遊戲！";
                                            System.Media.SystemSounds.Hand.Play(); // 播放系統警告音
                                            return; // 鋼鐵攔截，物理斷後，絕對不准往下讀取模擬器配置與開檔
                                        }
                                        // 綁定子選單點擊開火事件
                                        emuItem.Click += (subSender, subE) =>
                                        {
                                            if (subSender is MenuItem clickedItem && clickedItem.Tag is Emulator selectedEmu)
                                            {
                                                // 🎯【完美共用核心】：精準呼叫你原本寫好的執行方法！
                                                ExecuteRomWithEmulator(selectedRom, selectedEmu);
                                            }
                                        };

                                        itemLaunchWith.Items.Add(emuItem);
                                    }
                                }
                                else
                                {
                                    // 平台沒設定模擬器的防呆空提示
                                    var noEmuItem = new MenuItem { Header = "(此平台尚未設定任何模擬器)", IsEnabled = false };
                                    itemLaunchWith.Items.Add(noEmuItem);
                                }
                            }
                        }
                    }
                }

                // ==========================================================
                // ---- 1. 原有的不可執行判定 ----
                // ==========================================================
                var itemExec = menu.Items.Cast<Control>().FirstOrDefault(i => i.Name == "MenuToggleExecutable") as MenuItem;
                if (itemExec != null)
                {
                    // 如果選了多個就不顯示此設定文字
                    itemExec.Visibility = selectedItems.Count > 1 ? Visibility.Collapsed : Visibility.Visible;
                    itemExec.Header = selectedRom.IsExecutable ? "❌ 標記為不可執行" : "⭕ 恢復為可執行";
                }

                // ==========================================================
                // ---- 2. 原有的我的最愛文字變更 ----
                // ==========================================================
                var itemFav = menu.Items.Cast<Control>().FirstOrDefault(i => i.Name == "MenuToggleFavorite") as MenuItem;
                if (itemFav != null)
                {
                    itemFav.Visibility = selectedItems.Count > 1 ? Visibility.Collapsed : Visibility.Visible;
                    if (selectedRom.IsFavorite)
                    {
                        itemFav.Header = "❌ 移出我的最愛";
                    }
                    else
                    {
                        itemFav.Header = "⭐ 加入我的最愛";
                    }
                }

                // ==========================================================
                // 📂 【經典系列二鍵多選指派防線】
                // ==========================================================
                var itemAddToSeries = menu.Items.Cast<Control>().FirstOrDefault(i => i.Name == "MenuAddToSeries") as MenuItem;
                var itemRemoveFromSeries = menu.Items.Cast<Control>().FirstOrDefault(i => i.Name == "MenuRemoveFromSeries") as MenuItem;

                if (itemAddToSeries != null)
                {
                    itemAddToSeries.Items.Clear(); // 清空舊殘影

                    if (_customSeries.Count == 0)
                    {
                        var noSeriesItem = new MenuItem { Header = "(目前尚未建立任何系列)", IsEnabled = false };
                        itemAddToSeries.Items.Add(noSeriesItem);
                    }
                    else
                    {
                        foreach (var series in _customSeries)
                        {
                            var subItem = new MenuItem { Header = $"⭐ {series.SeriesName}", Tag = series.SeriesName };

                            // 點擊後不論單選或多選，整批打上該系列印記
                            subItem.Click += async (subSender, subE) =>
                            {
                                if (subSender is MenuItem clickItem && clickItem.Tag != null)
                                {
                                    string targetSeries = clickItem.Tag.ToString()!;

                                    TxtStatus.Text = $"📦 正在將【{selectedItems.Count}】款項目加入經典系列【{targetSeries}】...";

                                    foreach (var rom in selectedItems)
                                    {
                                        rom.Series = targetSeries; // 指派系列
                                    }

                                    // ❌ 物理閹割：UpdatePlatformTreeView(); ➔ 徹底切斷觸發 TreeView 偷跑清空搜尋的元兇！
                                    // ❌ 物理閹割：PlatformTreeView_SelectedItemChanged(...); ➔ 拔除重置編輯與搜尋狀態的內鬼！

                                    // 1. 💾 物理持久化存檔，保存變更至硬碟快取
                                    await SaveRomCacheToDiskAsync();

                                    // ====================================================================
                                    // 🎯【全域定錨防線】：改由 RefreshListKeepSearchMode 接管全局！
                                    // 這樣加入新系列成功的瞬間，不論是在正常模式還是辛苦輸入的關鍵字搜尋與資料編輯中，
                                    // 遊戲清單依然會死死釘在當前的視野世界線裡，絕對不會跳脫或解鎖！
                                    // ====================================================================
                                    RefreshListKeepSearchMode();

                                    // 2. 🔥【數量標籤同步】：等畫面依搜尋狀態定錨刷新完畢後，最後再補上左側樹狀圖數字的更新
                                    UpdatePlatformTreeView();

                                    TxtStatus.Text = $"✅ 已將【{selectedItems.Count}】款項目成功加入經典系列：{targetSeries}，並維持當前視野。";
                                }
                            };
                            itemAddToSeries.Items.Add(subItem);
                        }
                    }
                }
                // 📌 判定「移出經典系列」顯示時機：只要被選中的遊戲中，有任何一款已經身在系列中，就開放移出選項
                if (itemRemoveFromSeries != null)
                {
                    bool anyHasSeries = selectedItems.Any(r => !string.IsNullOrEmpty(r.Series));
                    itemRemoveFromSeries.Visibility = anyHasSeries ? Visibility.Visible : Visibility.Collapsed;
                }
            }
        }
        // 🎯 點擊【建立群組】
        // 🎯 點擊【建立群組】
        // 🎯 點擊【建立群組】（加入強制存檔防線）
        // 🎯 點擊【建立群組】（加入強制存檔與搜尋狀態記憶維持防線）
        private async void MenuCreateGroup_Click(object sender, RoutedEventArgs e)
        {
            var selectedRoms = RomDataGrid.SelectedItems.Cast<GameRom>().ToList();
            GroupWindow diag = new GroupWindow(selectedRoms);
            diag.Owner = this;

            if (diag.ShowDialog() == true && diag.GroupResult != null)
            {
                // 把新群組頭塞進大清單
                _allScannedRoms.Add(diag.GroupResult);

                // ❌ 物理刪除：UpdatePlatformTreeView(); ➔ 這行是觸發 TreeView 偷跑、洗掉編輯狀態與搜尋的頭號內鬼！

                // 1. 建立成功立刻強制壓入硬碟快取，防止 F5 或重啟後消失！
                await SaveRomCacheToDiskAsync();

                // ====================================================================
                // 🎯【全域定錨】：徹底切斷 TreeView 內鬼事件，改由 RefreshListKeepSearchMode 接管全局！
                // 這樣不管是處於平常狀態還是搜尋模式，建立完群組後，都能 100% 鋼鐵鎖死當前的「搜尋」與「資料編輯」模式！
                // ====================================================================
                RefreshListKeepSearchMode();

                TxtStatus.Text = $"🎉 成功建立群組【{diag.GroupResult.RomName}】，且完美維持當前的搜尋與編輯狀態！";
                UpdatePlatformTreeView(); // 👈 請替換成你專案中實際負責重新載入 TreeView 的方法名稱
            }
        }
        // 🎯 點擊【取消群組】（加入強制存檔防線）
        private async void MenuUngroup_Click(object sender, RoutedEventArgs e)
        {
            if (RomDataGrid.SelectedItem is GameRom parentRom && parentRom.IsGroupParent)
            {
                var result = MessageBox.Show($"確定要解除「{parentRom.RomName}」的群組關係嗎？\n解除後內部的遊戲將重新獨立顯示。", "確認取消群組", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (result == MessageBoxResult.Yes)
                {
                    TxtStatus.Text = "🔓 正在解散遊戲群組並恢復獨立檔案血緣...";

                    // 1. 把隸屬這個群組的所有子遊戲恢復原狀
                    var children = _allScannedRoms.Where(r => r.GroupId == parentRom.GroupId && r.IsGroupChild);
                    foreach (var child in children)
                    {
                        child.IsGroupChild = false;
                        child.GroupId = null;
                        child.IsVisibleOnList = true;
                        child.DisplayMargin = "0,0,0,0";
                    }

                    // 2. 移除群組大頭目本身
                    _allScannedRoms.Remove(parentRom);

                    // ❌ 物理刪除：UpdatePlatformTreeView(); ➔ 徹底切斷觸發 TreeView 偷跑清空搜尋的元兇！
                    // ❌ 物理刪除：PlatformTreeView_SelectedItemChanged(...); ➔ 拔除重置編輯狀態的內鬼！

                    // 3. 💥 取消成功立刻強制壓入硬碟快取，讓快取乾淨解鎖！
                    await SaveRomCacheToDiskAsync();

                    // ====================================================================
                    // 🎯【終極狀態定錨】：徹底切斷 TreeView 內鬼事件，改由 RefreshListKeepSearchMode 接管全局！
                    // 這樣一來，群組解散、子遊戲重新獨立解放出來的當下，畫面依然死死鎖定在「搜尋」與「編輯模式」中！
                    // ====================================================================
                    RefreshListKeepSearchMode();

                    TxtStatus.Text = $"🔓 成功解除群組「{parentRom.RomName}」！子遊戲已全部獨立，且完美維持當前搜尋與編輯視野。";
                    UpdatePlatformTreeView(); // 👈 請替換成你專案中實際負責重新載入 TreeView 的方法名稱
                }
            }
        }
        // 🎯 點擊【展開 / 收合群組】
        // 🎯 點擊【展開 / 收合群組】事件
        private void MenuToggleGroup_Click(object sender, RoutedEventArgs e)
        {
            if (RomDataGrid.SelectedItem is GameRom parentRom && parentRom.IsGroupParent)
            {
                // 1. 切換展開狀態
                parentRom.IsGroupExpanded = !parentRom.IsGroupExpanded;

                // 2. 找出這個群組底下的所有 Disk 子遊戲
                var children = _allScannedRoms.Where(r => r.GroupId == parentRom.GroupId && r.IsGroupChild);
                foreach (var child in children)
                {
                    // 根據大頭目的展開狀態，動態決定孩子要不要露臉
                    child.IsVisibleOnList = parentRom.IsGroupExpanded;
                }

                // ❌ 物理刪除：PlatformTreeView_SelectedItemChanged 相關代碼 ➔ 徹底切斷重置編輯與搜尋狀態的內鬼！

                // ====================================================================
                // 🎯【終極狀態定錨】：改由 RefreshListKeepSearchMode 接管全局！
                // 這樣一來，單個群組在右鍵切換展開/收合的瞬間，畫面依然死死釘在「搜尋」與「編輯模式」中！
                // ====================================================================
                RefreshListKeepSearchMode();

                TxtStatus.Text = parentRom.IsGroupExpanded ? $"已展開群組【{parentRom.RomName}】並維持當前視野。" : $"已收合群組【{parentRom.RomName}】並維持當前視野。";
            }
        }
        // ⭕ 【最純淨的右鍵切換】：只改狀態與存檔，外觀完全交給 XAML 控制，絕不留粗體病根
        private async void MenuToggleExecutable_Click(object sender, RoutedEventArgs e)
        {
            if (RomDataGrid.SelectedItem is not GameRom selectedRom) return;

            // 1. 反轉可執行狀態
            selectedRom.IsExecutable = !selectedRom.IsExecutable;

            // 2. 狀態列提示
            if (!selectedRom.IsExecutable)
                TxtStatus.Text = $"⚠️ 遊戲【{selectedRom.RomName}】已被標記為損壞/不可執行。";
            else
                TxtStatus.Text = $"✅ 遊戲【{selectedRom.RomName}】已重新恢復為可執行狀態。";

            // 3. 💾 物理持久化存檔：統一調用你的中央非同步存檔大權，乾淨俐落！
            await SaveRomCacheToDiskAsync();

            // ====================================================================
            // 🎯【全域定錨】：用我們中央控制的維持搜尋刷新，接管最後的畫面渲染！
            // 這樣不但能觸發重繪（讓不可執行的紅色字體 Trigger 瞬間亮起），
            // 還能完美鎖死當前的搜尋視野與資料編輯狀態，手感穩如泰山！
            // ====================================================================
            RefreshListKeepSearchMode();
        }
        // ⭕ 【右鍵選單打開時】：同時判定「不可執行」與「我的最愛」狀態

        // ⭕ 【全新功能】：點擊加入/移出我的最愛事件
        // ⭕ 【最愛切換完工版】：完美解決「遊戲沒有進到/移出我的最愛視圖」的死角
        private async void MenuToggleFavorite_Click(object sender, RoutedEventArgs e)
        {
            if (RomDataGrid.SelectedItem is not GameRom selectedRom) return;

            // 1. 反轉最愛狀態 (True 變 False，False 變 True)
            selectedRom.IsFavorite = !selectedRom.IsFavorite;

            // 2. 狀態列提示文字
            if (selectedRom.IsFavorite)
                TxtStatus.Text = $"⭐ 已將遊戲【{selectedRom.RomName}】加入我的最愛！";
            else
                TxtStatus.Text = $"💔 已將遊戲【{selectedRom.RomName}】移出我的最愛。";

            // 3. 💾 物理持久化存檔：統一調用你的中央非同步存檔大權
            await SaveRomCacheToDiskAsync();

            // ====================================================================
            // 🎯【全域定錨防線】：交給中央維持搜尋機制接管！
            // 這樣一來，如果在「我的最愛」標籤頁下操作，被移出的遊戲會自動流暢地消失；
            // 如果在搜尋模式或編輯模式下操作，視野跟關鍵字也絕對被鋼鐵鎖定，絕對不漏水！
            // ====================================================================
            RefreshListKeepSearchMode();

            // 4. 🔥【數量標籤同步】：等畫面依搜尋狀態定錨刷新完畢後，最後再補上樹狀圖最愛數量的更新
            UpdateFavoriteNodeHeader();
        }
        // ⭕【全新功能】：動態計算並更新「我的最愛」樹狀節點的數量顯示
        private void UpdateFavoriteNodeHeader()
        {
            // 1. 計算目前總庫中 IsFavorite 為 true 的遊戲數量
            int favCount = _allScannedRoms.FindAll(r => r.IsFavorite).Count;

            // 2. 在左側樹狀圖的所有第一層項目中，挖出我們設定的我的最愛節點
            foreach (var item in PlatformTreeView.Items)
            {
                if (item is TreeViewItem node && node.Tag?.ToString() == "FAVORITE_GAMES")
                {
                    // 🎯 精準變更 Header 文字，完美對齊其他平台的 (數量) 格式！
                    node.Header = $"⭐ 我的最愛 ({favCount})";
                    break;
                }
            }
        }
        /// <summary>
        /// 🎯【智慧分流清除】：不需要在資料編輯模式下，一鍵物理清空「當前所在分類」的遊戲，並直接寫入硬碟
        /// </summary>
        private void BtnClearList_Click(object sender, RoutedEventArgs e)
        {
            // 1. 偵測目前左側樹狀圖到底選在哪個分類
            string currentTag = "ALL_GAMES";
            string platformDisplayName = "【全部遊戲】";

            if (PlatformTreeView.SelectedItem is TreeViewItem selectedNode && selectedNode.Tag != null)
            {
                currentTag = selectedNode.Tag.ToString()!;
                // 抓取節點畫面的文字（例如 "Nintendo Entertainment System (15)"），並切出乾淨的名稱
                string headerStr = selectedNode.Header?.ToString() ?? "";
                if (headerStr.Contains(" ("))
                {
                    platformDisplayName = "【" + headerStr.Substring(0, headerStr.LastIndexOf(" (")) + "】";
                }
                else
                {
                    platformDisplayName = $"【{headerStr}】";
                }
            }

            // 2. 彈出客製化的分流確認 MessageBox
            MessageBoxResult result = MessageBox.Show(
                $"⚠️【嚴重警告】確定要清空目前在 {platformDisplayName} 分類下的所有遊戲快取嗎？\n\n這會直接將變動寫入硬碟，該分類的遊戲將會歸零！\n(注意：此動作不會刪除您硬碟裡的實體遊戲 ROM 檔案。)",
                "分流清除列表確認",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result == MessageBoxResult.Yes)
            {
                try
                {
                    // 3. 中斷 DataGrid 任何可能殘留的編輯狀態
                    RomDataGrid.CancelEdit(DataGridEditingUnit.Cell);
                    RomDataGrid.CancelEdit(DataGridEditingUnit.Row);

                    // 4. 🔥【核心分流抹除邏輯】：根據當前的標籤，從全域總庫中把符合該分類的遊戲「物理超渡」
                    if (currentTag == "FAVORITE_GAMES")
                    {
                        // 清空我的最愛：把所有 IsFavorite 改為 false，或者直接剔除
                        _allScannedRoms.RemoveAll(r => r.IsFavorite);
                    }
                    else if (currentTag == "ALL_GAMES")
                    {
                        // 清空全部遊戲
                        _allScannedRoms.Clear();
                    }
                    else if (currentTag.StartsWith("CAT_"))
                    {
                        // 清空整個大類別（例如家用主機、掌風主機）
                        string currentCategory = currentTag.Replace("CAT_", "");
                        var platsInCat = _customPlatforms.FindAll(p => p.Category == currentCategory).Select(p => p.PlatformName).ToList();
                        _allScannedRoms.RemoveAll(rom => platsInCat.Contains(rom.Platform, StringComparer.OrdinalIgnoreCase));
                    }
                    else if (currentTag.StartsWith("PLAT_"))
                    {
                        // 精準清空單一子平台（例如只清空 MSX 或 NES）
                        string purePlatName = currentTag.Replace("PLAT_", "");
                        _allScannedRoms.RemoveAll(rom => rom.Platform.Equals(purePlatName, StringComparison.OrdinalIgnoreCase));
                    }

                    // 5. 💾【物理即時寫檔】：將已經剔除該分類遊戲的最新總庫，強制壓進硬碟 json
                    string datsFolder = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats");
                    if (!System.IO.Directory.Exists(datsFolder))
                    {
                        System.IO.Directory.CreateDirectory(datsFolder);
                    }
                    string cachePath = System.IO.Path.Combine(datsFolder, "rom_cache.json");

                    var options = new System.Text.Json.JsonSerializerOptions
                    {
                        WriteIndented = true,
                        ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles
                    };
                    string updatedJson = System.Text.Json.JsonSerializer.Serialize(_allScannedRoms, options);
                    System.IO.File.WriteAllText(cachePath, updatedJson);

                    // 6. 🔥【畫面即時蒸發】：讓當前 DataGrid 的 ItemsSource 重新 FindAll 一次，畫面當場歸零變空！
                    if (currentTag == "FAVORITE_GAMES") RomDataGrid.ItemsSource = _allScannedRoms.FindAll(r => r.IsFavorite);
                    else if (currentTag == "ALL_GAMES") RomDataGrid.ItemsSource = null;
                    else if (currentTag.StartsWith("CAT_"))
                    {
                        string currentCategory = currentTag.Replace("CAT_", "");
                        var platsInCat = _customPlatforms.FindAll(p => p.Category == currentCategory).Select(p => p.PlatformName).ToList();
                        RomDataGrid.ItemsSource = _allScannedRoms.FindAll(rom => platsInCat.Contains(rom.Platform, StringComparer.OrdinalIgnoreCase));
                    }
                    else if (currentTag.StartsWith("PLAT_"))
                    {
                        string purePlatName = currentTag.Replace("PLAT_", "");
                        RomDataGrid.ItemsSource = _allScannedRoms.FindAll(r => r.Platform.Equals(purePlatName, StringComparison.OrdinalIgnoreCase));
                    }

                    // 7. 🎯【即時動態刷新樹狀圖數量】：讓左側樹狀圖對應平台的括號數字即時刷新（歸零）
                    RomDataGrid.SelectedItem = null;
                    RomDataGrid.Items.Refresh();
                    UpdatePlatformTreeView();
                    ApplyDefaultSort();

                    // 8. 同步更新編輯暫存
                    _romsBackupJson = System.Text.Json.JsonSerializer.Serialize(_allScannedRoms, options);

                    TxtStatus.Text = $"🗑️ 已成功物理清空 {platformDisplayName} 分類下的所有遊戲歷史快取！";
                    MessageBox.Show($"{platformDisplayName} 列表快取已成功清除完畢！", "分流清除成功", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"分流清除列表時發生錯誤：{ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
        // 💡 宣告一個全域快取，用來常駐保存最純淨的 Normal 視窗座標
        private WindowSettings _currentWindowSettings = new WindowSettings();

        private string GetWindowSettingsPath()
        {
            string datsFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats");
            if (!Directory.Exists(datsFolder)) Directory.CreateDirectory(datsFolder);
            return Path.Combine(datsFolder, "window_settings.json");
        }

        /// <summary>
        /// 🎯【開機還原】：讀取 JSON 檔並無縫還原
        /// </summary>
        private void LoadWindowSettings()
        {
            try
            {
                string settingsPath = GetWindowSettingsPath();
                if (File.Exists(settingsPath))
                {
                    string json = File.ReadAllText(settingsPath);
                    var settings = System.Text.Json.JsonSerializer.Deserialize<WindowSettings>(json);

                    if (settings != null)
                    {
                        // 1. 常駐備份到全域變數中，做為萬一最大化時的「黃金備份座標」
                        _currentWindowSettings = settings;

                        // 2. 先把基礎的一般大小與位置指派好
                        if (settings.Left >= 0 && settings.Top >= 0 &&
                            settings.Left < SystemParameters.VirtualScreenWidth &&
                            settings.Top < SystemParameters.VirtualScreenHeight)
                        {
                            this.Left = settings.Left;
                            this.Top = settings.Top;
                        }

                        this.Width = settings.Width;
                        this.Height = settings.Height;

                        // 3. 🔥【最終核心】：視窗狀態（最大化）要在寬高位置都給定後，最後一刻才指派！
                        this.WindowState = settings.State;
                    }
                }
            }
            catch { /* 安全放行 */ }
        }

        /// <summary>
        /// 🎯【關機記憶】：防寫保護完全體，徹底斷絕最大化對座標的污染
        /// </summary>
        private void SaveWindowSettings()
        {
            try
            {
                var settings = new WindowSettings();
                if (this.WindowState == WindowState.Maximized)
                {
                    settings.Width = this.RestoreBounds.Width;
                    settings.Height = this.RestoreBounds.Height;
                    settings.Left = this.RestoreBounds.Left;
                    settings.Top = this.RestoreBounds.Top;
                    settings.State = WindowState.Maximized;
                }
                else
                {
                    settings.Width = this.Width;
                    settings.Height = this.Height;
                    settings.Left = this.Left;
                    settings.Top = this.Top;
                    settings.State = WindowState.Normal;
                }

                string json = System.Text.Json.JsonSerializer.Serialize(settings, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(GetWindowSettingsPath(), json);
            }
            catch { /* 安全放行 */ }
        }

        // 💡 確保關機或 F5 轉生時，會去發動上面的防污染計算與寫檔
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (!_isRebootingByF5)
            {
                SaveWindowSettings();
            }

            // 🌟【精準檢查 3】：確保這裡的呼叫和變數名稱與前面完全一致
            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
            }

            base.OnClosing(e);
        }
        // 🎯【搜尋功能核心入口】：點擊搜尋按鈕事件
        private void BtnSearchRom_Click(object sender, RoutedEventArgs e)
        {
            string keyword = TxtSearchKey.Text.Trim();

            // 💡 貼心設定：如果關鍵字是空的，直接觸發左側樹狀圖的「原定切換事件」，全自動恢復成該平台的完整清單！
            if (string.IsNullOrEmpty(keyword))
            {
                // 🎯【狀態解除】：既然玩家清空了關鍵字，就代表主動退出搜尋模式！
                _isSearching = false;
                // 🎯 用實體 object 代替 null，100% 繞過 Null 檢查，消滅兩條 CS8625 警告！
                var dummyArgs = new RoutedPropertyChangedEventArgs<object>(new object(), new object());
                PlatformTreeView_SelectedItemChanged(PlatformTreeView, dummyArgs);

                TxtStatus.Text = "關鍵字已清空，已還原當前平台的完整遊戲清單。";
                return;
            }

            // 彈出二級特選清單 ContextMenu，錨定在按鈕下方
            ContextMenu searchMenu = new ContextMenu();

            // 0. 遊戲名稱模式（含路徑、別名複合搜尋）
            MenuItem mRomName = new MenuItem { Header = "以「遊戲名稱」搜尋" };
            mRomName.Click += (s, ex) => FilterRomList("RomName", keyword);
            searchMenu.Items.Add(mRomName);
            
            // 1. 遊戲名稱模式（含路徑、別名複合搜尋）
            MenuItem mName = new MenuItem { Header = "以「遊戲名稱 / 檔案路徑 / 別名譯名」搜尋" };
            mName.Click += (s, ex) => FilterRomList("GameNameComposite", keyword);
            searchMenu.Items.Add(mName);

            // 2. 公司模式
            MenuItem mCompany = new MenuItem { Header = "以「發行公司」搜尋" };
            mCompany.Click += (s, ex) => FilterRomList("Company", keyword);
            searchMenu.Items.Add(mCompany);

            // 3. 年份模式
            MenuItem mYear = new MenuItem { Header = "以「發行年份」搜尋" };
            mYear.Click += (s, ex) => FilterRomList("Year", keyword);
            searchMenu.Items.Add(mYear);

            // 4. 類型模式
            MenuItem mType = new MenuItem { Header = "以「遊戲類型」搜尋" };
            mType.Click += (s, ex) => FilterRomList("Type", keyword);
            searchMenu.Items.Add(mType);

            // 彈出並定位在按鈕正下方
            searchMenu.PlacementTarget = sender as Button;
            searchMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            searchMenu.IsOpen = true;
        }

        // 🎯【多維度模糊過濾引擎】：精準比對並抽換 DataGrid 的數據源
        // 🎯【多維度模糊過濾引擎】：精準比對並抽換 DataGrid 的數據源（完美修復 CS0019 錯誤）
        // 🎯【多維度模糊過濾引擎】：僅限左邊所選的平台/分類範圍內進行二次搜尋
        // 🎯【多維度模糊過濾引擎】：僅限左邊所選的平台/分類範圍內進行二次搜尋
        private void FilterRomList(string criteria, string keyword)
        {
            // 🎯 只要進入這個方法，就代表開啟並記住了目前的搜尋模式
            _isSearching = true;
            _currentSearchCriteria = criteria;
            _currentSearchKeyword = keyword;

            List<GameRom> baseScopeRoms = new List<GameRom>();

            if (PlatformTreeView.SelectedItem is TreeViewItem selectedNode)
            {
                string currentTag = selectedNode.Tag?.ToString() ?? "";

                if (currentTag == "ALL_GAMES")
                {
                    baseScopeRoms = _allScannedRoms;
                }
                else if (currentTag == "FAVORITE_GAMES")
                {
                    baseScopeRoms = _allScannedRoms.Where(r => r.IsFavorite).ToList();
                }
                else if (currentTag.StartsWith("CAT_"))
                {
                    string catName = currentTag.Replace("CAT_", "");
                    var platNamesInCat = _customPlatforms.Where(p => p.Category == catName).Select(p => p.PlatformName).ToList();
                    baseScopeRoms = _allScannedRoms.Where(rom => platNamesInCat.Contains(rom.Platform, StringComparer.OrdinalIgnoreCase)).ToList();
                }
                else if (currentTag.StartsWith("PLAT_"))
                {
                    string platName = currentTag.Replace("PLAT_", "");
                    baseScopeRoms = _allScannedRoms.Where(rom => rom.Platform.Equals(platName, StringComparison.OrdinalIgnoreCase)).ToList();
                }
            }
            else
            {
                baseScopeRoms = _allScannedRoms;
            }

            if (baseScopeRoms == null || baseScopeRoms.Count == 0) return;

            List<GameRom> filteredResults = new List<GameRom>();

            switch (criteria)
            {
                // ====================================================================
                // 🎯【全新 case】：放在第一位，只針對「純遊戲名稱」欄位進行嚴格盲搜！
                // ====================================================================
                case "RomName":
                    filteredResults = baseScopeRoms.Where(rom =>
                        !string.IsNullOrEmpty(rom.RomName) && rom.RomName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                    ).ToList();
                    break;

                case "GameNameComposite":
                    filteredResults = baseScopeRoms.Where(rom =>
                        (!string.IsNullOrEmpty(rom.RomName) && rom.RomName.Contains(keyword, StringComparison.OrdinalIgnoreCase)) ||
                        (!string.IsNullOrEmpty(rom.RomPath) && rom.RomPath.Contains(keyword, StringComparison.OrdinalIgnoreCase)) ||
                        (!string.IsNullOrEmpty(rom.AlternativeName) && rom.AlternativeName.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                    ).ToList();
                    break;

                case "Company":
                    filteredResults = baseScopeRoms.Where(rom =>
                        !string.IsNullOrEmpty(rom.Company) && rom.Company.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                    ).ToList();
                    break;

                case "Year":
                    filteredResults = baseScopeRoms.Where(rom =>
                        !string.IsNullOrEmpty(rom.PublishYear) && rom.PublishYear.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                    ).ToList();
                    break;

                case "Type":
                    filteredResults = baseScopeRoms.Where(rom =>
                        !string.IsNullOrEmpty(rom.GameType) && rom.GameType.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                    ).ToList();
                    break;
            }

            // ====================================================================
            // 🌟【群組過濾核心擴充】：滿足嚴格篩選，且收合群組的孩子絕不穿透顯示！
            // ====================================================================
            var finalFiltered = filteredResults.Where(rom =>
            {
                // 情況 1：如果不是群組內部的子遊戲（是一般遊戲或群組主體大頭），只要符合關鍵字就直接通過
                if (!rom.IsGroupChild) return true;

                // 情況 2：如果是群組內的子遊戲（例如 Disk B、Disk C 等）
                // 🔍 往回尋找這個子遊戲所屬的群組大頭
                var parentGroup = _allScannedRoms.FirstOrDefault(p => p.GroupId == rom.GroupId && p.IsGroupParent);
                if (parentGroup != null)
                {
                    // 🌟 如果群組目前是「展開」狀態，子遊戲才允許出現在搜尋結果中！
                    // 🌟 如果群組是「收合」狀態，子遊戲在搜尋中直接隱藏，保持介面高質感整潔！
                    return parentGroup.IsGroupExpanded;
                }

                return false;
            }).ToList();

            // ====================================================================
            // 🔒【終極加固：同步更新大庫狀態】
            // 這是阻止沒中標的老大被 WPF 撈出來的最關鍵一步！
            // 我們直接將大庫中每個物件的 IsVisibleOnList 連動 finalFiltered 的內容！
            // ====================================================================
            var finalSet = finalFiltered.ToHashSet();
            foreach (var rom in _allScannedRoms)
            {
                if (string.IsNullOrEmpty(keyword))
                {
                    // 沒搜東西時走原本的預設展開邏輯
                    if (rom.IsGroupChild)
                    {
                        var parent = _allScannedRoms.FirstOrDefault(p => p.GroupId == rom.GroupId && p.IsGroupParent);
                        rom.IsVisibleOnList = parent != null && parent.IsGroupExpanded;
                    }
                    else
                    {
                        rom.IsVisibleOnList = true;
                    }
                }
                else
                {
                    // 🎯 有搜尋字串時，死生狀態完全依照 finalFiltered 名單！
                    // 不存在於清單裡的雜質老大或收合孩子，其 IsVisibleOnList 通通設為 false！
                    rom.IsVisibleOnList = finalSet.Contains(rom);
                }
            }

            // ⚡ 動態將最終精確過濾後的黃金清單渲染到右側 DataGrid 上
            RomDataGrid.ItemsSource = null;
            RomDataGrid.ItemsSource = finalFiltered;

            // ====================================================================
            // 🎯【鋼鐵初次開機攻頂防線】：解決剛開啟程式時實體 Row 未生成導致亂跳的死角！
            // ====================================================================
            RomDataGrid.SelectedItem = null; // 1. 先強制歸零，打斷 WPF 的無腦追蹤

            if (RomDataGrid.Items.Count > 0)
            {
                var firstItem = RomDataGrid.Items[0];

                // 2. 物理先選取第一行，把資料層先定住
                RomDataGrid.SelectedItem = firstItem;

                // 3. 💥【破案核心】：如果是在剛開啟程式的第一次搜尋，等待 LayoutUpdated 骨肉生成後才發動物理攻頂！
                EventHandler layoutHandler = null!;
                layoutHandler = (s, args) =>
                {
                    // 執行一次後立刻取消訂閱，防止平時捲動時重複觸發
                    RomDataGrid.LayoutUpdated -= layoutHandler;

                    // 物理捲動軸強行扯回最頂端
                    RomDataGrid.ScrollIntoView(firstItem);

                    // 砸回鍵盤焦點
                    RomDataGrid.Focus();

                    // 如果能抓到實體容器，把鍵盤高亮定錨進去
                    if (RomDataGrid.ItemContainerGenerator.ContainerFromItem(firstItem) is System.Windows.Controls.DataGridRow row)
                    {
                        row.Focus();
                    }
                };

                // 註冊 UI 佈局繪製完畢事件
                RomDataGrid.LayoutUpdated += layoutHandler;

                // 4. 雙保險：背景 Dispatcher 補刀（防止 UI 已經繪製完畢沒吃到 LayoutUpdated）
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    RomDataGrid.ScrollIntoView(firstItem);
                    RomDataGrid.Focus();
                }), System.Windows.Threading.DispatcherPriority.Loaded);
            }

            // 底部狀態列回報
            TxtStatus.Text = $"於當前範圍內搜尋【{keyword}】，找到 {finalFiltered.Count} 款相符的遊戲。";
        }
        private void SaveSeriesConfigToDisk()
        {
            try
            {
                string json = System.Text.Json.JsonSerializer.Serialize(_customSeries, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_seriesConfigPath, json);
            }
            catch (Exception ex) { TxtStatus.Text = $"儲存系列設定失敗: {ex.Message}"; }
        }
        // ➕ 點擊「新增系列」
        private void BtnAddSeries_Click(object sender, RoutedEventArgs e)
        {
            SeriesWindow win = new SeriesWindow();
            win.Owner = this;
            if (win.ShowDialog() == true)
            {
                if (_customSeries.Any(s => s.SeriesName.Equals(win.SeriesNameResult, StringComparison.OrdinalIgnoreCase)))
                {
                    MessageBox.Show("此系列名稱已經存在了！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                _customSeries.Add(new CustomSeriesConfig
                {
                    SeriesName = win.SeriesNameResult,
                    SeriesIcon = $"icons/{win.SeriesIconResult}"
                });

                SaveSeriesConfigToDisk();
                UpdatePlatformTreeView(); // 重新整理樹狀圖
                TxtStatus.Text = $"🎉 成功建立經典系列：{win.SeriesNameResult}";
            }
            RefreshListKeepSearchMode();
        }

        // ✏️ 點擊「修改系列」
        // ✏️ 點擊「修改系列」（完全體記憶體無縫還原版，徹底根除 rom_cache.json 鎖定錯誤）
        private async void BtnEditSeries_Click(object sender, RoutedEventArgs e)
        {
            var selectedNode = PlatformTreeView.SelectedItem as TreeViewItem;
            string nodeTag = selectedNode?.Tag?.ToString() ?? "";

            if (selectedNode == null || !nodeTag.StartsWith("SERIES_"))
            {
                MessageBox.Show("請先從左側樹狀圖點選你想修改或刪除的「經典系列」！", "系統提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string targetSeriesName = nodeTag.Replace("SERIES_", "");
            var targetConfig = _customSeries.Find(s => s.SeriesName.Equals(targetSeriesName, StringComparison.OrdinalIgnoreCase));

            if (targetConfig != null)
            {
                SeriesWindow editWin = new SeriesWindow(targetConfig);
                editWin.Owner = this;

                if (editWin.ShowDialog() == true)
                {
                    if (editWin.IsDeleted)
                    {
                        // 🗑️ 分流 A：刪除系列
                        _customSeries.Remove(targetConfig);

                        // 將全域遊戲總庫裡，Series 參數符合的全部洗空
                        foreach (var rom in _allScannedRoms)
                        {
                            if (rom.Series != null && rom.Series.Equals(targetSeriesName, StringComparison.OrdinalIgnoreCase))
                                rom.Series = string.Empty;
                        }
                        TxtStatus.Text = $"❌ 經典系列【{targetSeriesName}】已成功刪除。";
                    }
                    else
                    {
                        // 💾 分流 B：修改系列名稱或圖示
                        string newName = editWin.SeriesNameResult;

                        // 連動更新防線：如果系列名字有變，所有旗下遊戲的 Series 參數全自動同步改名！
                        if (!targetSeriesName.Equals(newName, StringComparison.OrdinalIgnoreCase))
                        {
                            foreach (var rom in _allScannedRoms)
                            {
                                if (rom.Series != null && rom.Series.Equals(targetSeriesName, StringComparison.OrdinalIgnoreCase))
                                    rom.Series = newName;
                            }
                        }

                        targetConfig.SeriesName = newName;
                        targetConfig.SeriesIcon = $"icons/{editWin.SeriesIconResult}";
                        TxtStatus.Text = $"✏️ 經典系列【{newName}】更新完畢。";
                    }

                    // ==========================================================
                    // 🌟【鐵壁防線】：先確保硬碟存檔動作「100% 寫完」才往下走
                    // ==========================================================
                    SaveSeriesConfigToDisk();
                    await SaveRomCacheToDiskAsync(); // 💡 使用 await 等待檔案完全寫入並關閉

                    // ==========================================================
                    // 🌟【無縫刷新】：原地重新計算、點亮全部遊戲，不需要再重開視窗！
                    // ==========================================================
                    // 1. 強制左側樹狀圖依照最新記憶體狀態重新繪製與計算數量
                    UpdatePlatformTreeView();

                    // 2. 讓滑鼠游標焦點自動安全退回「全部遊戲」節點
                    foreach (var item in PlatformTreeView.Items)
                    {
                        if (item is TreeViewItem rootNode && rootNode.Tag?.ToString() == "ALL_GAMES")
                        {
                            rootNode.IsSelected = true;
                            rootNode.Focus();
                            break;
                        }
                    }

                    // 3. 強制觸發選取切換，讓右邊 DataGrid 當場刷新列表渲染，洗掉被刪除或修改的系列視覺
                    var dummyArgs = new RoutedPropertyChangedEventArgs<object>(new object(), new object());
                    PlatformTreeView_SelectedItemChanged(PlatformTreeView, dummyArgs);
                }
            }
            RefreshListKeepSearchMode();
        }
        // ❌ 點擊「移出經典系列」
        private async void MenuRemoveFromSeries_Click(object sender, RoutedEventArgs e)
        {
            var selectedItems = RomDataGrid.SelectedItems.Cast<GameRom>().ToList();
            if (selectedItems.Count == 0) return;

            TxtStatus.Text = $"❌ 正在將【{selectedItems.Count}】款項目自經典系列中移出...";

            foreach (var rom in selectedItems)
            {
                rom.Series = string.Empty; // 清空系列印記
            }

            // ❌ 物理刪除：PlatformTreeView_SelectedItemChanged 相關代碼 ➔ 徹底切斷重置編輯與搜尋狀態的內鬼！
            // ❌ 物理搬移：UpdatePlatformTreeView(); ➔ 往後挪，避免在畫面刷新前引發 TreeView 重繪抽搐

            // 1. 💾 物理持久化存檔
            await SaveRomCacheToDiskAsync();

            // ====================================================================
            // 🎯【全域定錨防線】：改由 RefreshListKeepSearchMode 接管全局！
            // 這樣一來，不論是在平常狀態還是在搜尋與編輯模式下操作，
            // 被移出系列的遊戲依然會死死釘在當前的視野世界線裡，絕不漏水！
            // ====================================================================
            RefreshListKeepSearchMode();

            // 2. 🔥【數量標籤同步】：等畫面依搜尋狀態定錨刷新完畢後，最後再補上左側樹狀圖數字的更新
            UpdatePlatformTreeView();

            TxtStatus.Text = $"❌ 已成功將【{selectedItems.Count}】款項目自經典系列中移出，並維持當前視野。";
        }
        // 📥 點擊「匯入舊版 INI」功能
        private async void BtnImportIni_Click(object sender, RoutedEventArgs e)
        {
            // 1. 彈出檔案選取視窗讓使用者指名舊版的 INI 檔
            var openFileDialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "QuickPlay 匯出檔 (*.ini)|*.ini|所有檔案 (*.*)|*.*",
                Title = "請選擇原本 QuickPlay 匯出的 INI 檔案"
            };

            if (openFileDialog.ShowDialog() != true) return;

            string iniPath = openFileDialog.FileName;
            TxtStatus.Text = "正在解析 INI 檔案結構中...";

            try
            {
                // 2. ⚡【高效能記憶體雙軌解析技術】：將 INI 快取進 Dictionary，避免巢狀迴圈造成 O(N^2) 卡死
                // 結構：Dictionary<RomFileName, Dictionary<Key, Value>>
                var iniData = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

                string currentSection = string.Empty;
                var lines = await File.ReadAllLinesAsync(iniPath);

                foreach (var rawLine in lines)
                {
                    string line = rawLine.Trim();
                    if (string.IsNullOrEmpty(line) || line.StartsWith(";") || line.StartsWith("#")) continue; // 跳過空白與註解

                    // 偵測 [區段名稱]
                    if (line.StartsWith("[") && line.EndsWith("]"))
                    {
                        currentSection = line.Substring(1, line.Length - 2).Trim();
                        if (!iniData.ContainsKey(currentSection))
                        {
                            iniData[currentSection] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        }
                    }
                    else if (!string.IsNullOrEmpty(currentSection) && line.Contains("="))
                    {
                        // 拆解 Key = Value
                        int idx = line.IndexOf('=');
                        string key = line.Substring(0, idx).Trim();
                        string val = line.Substring(idx + 1).Trim();

                        iniData[currentSection][key] = val;
                    }
                }

                // 3. 🎯【全網通物理指派防線】：走訪全域大清單進行數據回填
                int matchCount = 0;
                foreach (var rom in _allScannedRoms)
                {
                    // 核心要求：用列表中遊戲的 RomFileName 與 INI 的區段名稱做精準比對
                    if (!string.IsNullOrEmpty(rom.RomFileName) && iniData.TryGetValue(rom.RomFileName, out var iniFields))
                    {
                        // A. ini的 Name 值匯入該遊戲資料的 RomName
                        if (iniFields.TryGetValue("Name", out var nameVal) && !string.IsNullOrWhiteSpace(nameVal))
                            rom.RomName = nameVal;

                        // B. ini的 Company 值匯入該遊戲資料的 Company
                        if (iniFields.TryGetValue("Company", out var compVal))
                            rom.Company = compVal;

                        // C. ini的 Type 值匯入該遊戲資料的 GameType
                        if (iniFields.TryGetValue("Type", out var typeVal))
                            rom.GameType = typeVal;

                        // D. ini的 Language 值匯入該遊戲資料的 Language
                        if (iniFields.TryGetValue("Language", out var langVal))
                            rom.Language = langVal;

                        // E. ini的 Year 值匯入該遊戲資料的 PublishYear
                        if (iniFields.TryGetValue("Year", out var yearVal))
                            rom.PublishYear = yearVal;

                        // F. ini的 Players 值匯入該遊戲資料的 MaxPlayers
                        if (iniFields.TryGetValue("Players", out var playVal))
                        {
                            if (int.TryParse(playVal, out int parsedPlayers))
                            {
                                rom.MaxPlayers = parsedPlayers; // 🎯【精準修正】：成功轉成 int 後再行指派，徹底粉碎 CS0029！
                            }
                        }

                        // 🌟【全新補上】：ini 的 Comment 值匯入該遊戲資料的 Comment
                        if (iniFields.TryGetValue("Comment", out var commentVal))
                        {
                            rom.Comment = commentVal; // 🎯 將 INI 備註無縫注入全域遊戲快取！
                        }

                        matchCount++;
                    }
                }

                if (matchCount > 0)
                {
                    // 4. 💾 強制重新整理視圖，並即時將最新黃金成果壓入硬碟
                    RomDataGrid.Items.Refresh();
                    UpdatePlatformTreeView(); // 重新整理左邊數量

                    // 原地觸發當前選取分類的刷新
                    if (PlatformTreeView.SelectedItem is TreeViewItem currentNode && currentNode.Tag != null)
                    {
                        var dummyArgs = new RoutedPropertyChangedEventArgs<object>(new object(), new object());
                        PlatformTreeView_SelectedItemChanged(PlatformTreeView, dummyArgs);
                    }

                    await SaveRomCacheToDiskAsync(); // 寫入 rom_cache.json 快取庫
                    ApplyDefaultSort();

                    MessageBox.Show($"🎉 匯入成功！共比對並升級了 【{matchCount}】 款遊戲的歷史詮釋資料！", "匯入成功", MessageBoxButton.OK, MessageBoxImage.Information);
                    TxtStatus.Text = $"📥 INI 匯入完成，成功為 {matchCount} 款遊戲注入舊版 QuickPlay 詮釋資料。";
                }
                else
                {
                    MessageBox.Show("INI 匯入完成，但目前的遊戲清單中，沒有任何遊戲的 RomFileName 與 INI 內的區段名稱相符。", "比對結果為0", MessageBoxButton.OK, MessageBoxImage.Warning);
                    TxtStatus.Text = "⚠️ INI 匯入未套用任何資料（比對相符項目為 0 筆）。";
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"匯入 INI 檔案時發生未預期的錯誤：\n{ex.Message}", "匯入失敗", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            RefreshListKeepSearchMode();
        }
        private void InitNotifyIcon()
        {
            try
            {
                _notifyIcon = new System.Windows.Forms.NotifyIcon();

                // ==========================================================
                // 🌟【完美回歸原本 Icon】：優先讀取專案內嵌的 WPF 黃金資源流
                // ==========================================================
                try
                {
                    // 🎯 直接利用 pack:// 語法向 WPF 核心借用原本的內置資源流
                    var uri = new Uri("pack://application:,,,/UI/icons/All.ico");
                    var streamInfo = System.Windows.Application.GetResourceStream(uri);
                    if (streamInfo != null && streamInfo.Stream != null)
                    {
                        // 無縫轉裝成 WinForms NotifyIcon 認得的實體 System.Drawing.Icon
                        _notifyIcon.Icon = new System.Drawing.Icon(streamInfo.Stream);
                    }
                }
                catch
                {
                    // 📁【備援分流】：萬一內嵌資源讀取失敗，退回尋找實體執行目錄下的 icons 資料夾
                    string localIconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "icons", "All.ico");
                    if (File.Exists(localIconPath))
                    {
                        _notifyIcon.Icon = new System.Drawing.Icon(localIconPath);
                    }
                    else
                    {
                        // 系統最後的兜底
                        _notifyIcon.Icon = System.Drawing.SystemIcons.Information;
                    }
                }

                _notifyIcon.Text = "QuickPlay C# 遊戲管理中心";
                _notifyIcon.Visible = true;

                _notifyIcon.DoubleClick += (s, e) =>
                {
                    this.Dispatcher.Invoke(() =>
                    {
                        this.Show();
                        this.WindowState = WindowState.Normal;
                        this.Activate();
                    });
                };
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"通知區域圖示初始化失敗: {ex.Message}");
            }
        }
        // 🎯 智慧下拉選單字母特搜專用：長字串連續輸入累加緩衝區與時間定錨器
        private string _searchBuffer = "";
        private DateTime _lastSearchTime = DateTime.MinValue;
        // ⚡【精準平台過濾防線】：當玩家點開選單時，動態抽換該格資料源，只顯示符合該遊戲平台的模擬器！
        private void RomDataGrid_PreparingCellForEdit(object sender, System.Windows.Controls.DataGridPreparingCellForEditEventArgs e)
        {
            // ====================================================================
            // 🎯【全新鋼鐵記憶體防線】：在格子剛生出來的瞬間，把還沒改的舊字串暫存起來！
            // ====================================================================
            var activeTextBox = e.EditingElement as System.Windows.Controls.TextBox
                                ?? FindVisualChild<System.Windows.Controls.TextBox>(e.EditingElement);

            if (activeTextBox != null)
            {
                _editingCellOriginalValue = activeTextBox.Text ?? string.Empty; // 💾 秒存原始字串
            }
            // --------------------------------------------------------------------
            // 🎯 防線一：如果進入編輯的是「遊戲名稱」欄位（支援 Icon 穿透全選）
            // --------------------------------------------------------------------
            if (e.Column.Header?.ToString() == "遊戲名稱")
            {
                var textBox = e.EditingElement as System.Windows.Controls.TextBox
                              ?? FindVisualChild<System.Windows.Controls.TextBox>(e.EditingElement);

                if (textBox != null)
                {
                    Dispatcher.InvokeAsync(() =>
                    {
                        textBox.Focus();
                        textBox.SelectAll();
                    }, System.Windows.Threading.DispatcherPriority.Background);
                }
                return;
            }

            // --------------------------------------------------------------------
            // 🎯 防線二：如果進入編輯的是「執行模擬器」欄位
            // --------------------------------------------------------------------
            if (e.Column.Header?.ToString() == "執行模擬器")
            {
                if (e.Row.Item is GameRom currentRom)
                {
                    if (e.EditingElement is System.Windows.Controls.ComboBox comboBox)
                    {
                        var targetPlatform = _customPlatforms.Find(p =>
                            p.PlatformName.Equals(currentRom.Platform, StringComparison.OrdinalIgnoreCase));

                        if (targetPlatform != null && targetPlatform.Emulators != null)
                        {
                            comboBox.ItemsSource = targetPlatform.Emulators;
                        }

                        // 💥【鋼鐵智慧手動特搜線】：掛載手動字母搜尋器
                        comboBox.PreviewKeyDown -= ComboBox_ManualSearch_PreviewKeyDown;
                        comboBox.PreviewKeyDown += ComboBox_ManualSearch_PreviewKeyDown;

                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            comboBox.Focus();
                            System.Windows.Input.Keyboard.Focus(comboBox);
                        }), System.Windows.Threading.DispatcherPriority.Input);
                    }
                }
                return;
            }

            // --------------------------------------------------------------------
            // 🎯 防線二.五：如果進入編輯的是「類型」或「語言」這兩個 ComboBox 欄位
            // --------------------------------------------------------------------
            if (e.Column.Header?.ToString() == "類型" || e.Column.Header?.ToString() == "語言")
            {
                if (e.EditingElement is System.Windows.Controls.ComboBox comboBox)
                {
                    // 💥【鋼鐵智慧手動特搜線】：同樣掛載手動字母搜尋器
                    comboBox.PreviewKeyDown -= ComboBox_ManualSearch_PreviewKeyDown;
                    comboBox.PreviewKeyDown += ComboBox_ManualSearch_PreviewKeyDown;

                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        comboBox.Focus();
                        System.Windows.Input.Keyboard.Focus(comboBox);
                    }), System.Windows.Threading.DispatcherPriority.Input);
                }
                return;
            }

            // --------------------------------------------------------------------
            // 🎯 防線三：如果進入編輯的是「檔案路徑」欄位，精準選取純檔案名稱
            // --------------------------------------------------------------------
            if (e.Column.Header?.ToString() == "檔案路徑")
            {
                if (e.EditingElement is System.Windows.Controls.TextBox textBox)
                {
                    Dispatcher.InvokeAsync(() =>
                    {
                        string fullPath = textBox.Text;
                        if (string.IsNullOrEmpty(fullPath)) return;

                        try
                        {
                            string fileNameWithoutExt = System.IO.Path.GetFileNameWithoutExtension(fullPath);
                            int startIndex = fullPath.IndexOf(fileNameWithoutExt);

                            if (startIndex >= 0)
                            {
                                textBox.Focus();
                                textBox.Select(startIndex, fileNameWithoutExt.Length);
                            }
                        }
                        catch
                        {
                            textBox.SelectAll();
                        }
                    }, System.Windows.Threading.DispatcherPriority.Background);
                }
            }
        }

        // ====================================================================
        // 💥【終極智慧核心】：純下拉模式專用 — 支援多字元連續累加搜尋與訊號完全隔離引擎
        // ====================================================================
        private void ComboBox_ManualSearch_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (sender is System.Windows.Controls.ComboBox comboBox && comboBox.IsDropDownOpen)
            {
                // 1. 放行正常的下拉選單方向鍵、確認鍵、離開鍵，並在離開時順便重設緩衝區
                if (e.Key == System.Windows.Input.Key.Enter ||
                    e.Key == System.Windows.Input.Key.Escape ||
                    e.Key == System.Windows.Input.Key.Tab ||
                    e.Key == System.Windows.Input.Key.Up ||
                    e.Key == System.Windows.Input.Key.Down)
                {
                    _searchBuffer = ""; // 清空長字串快取
                    return;
                }

                // 2. 判定按鍵是否為標準英文字母 (A ~ Z) 或是數字鍵 (D0~D9, NumPad0~NumPad9)
                if ((e.Key >= System.Windows.Input.Key.A && e.Key <= System.Windows.Input.Key.Z) ||
                    (e.Key >= System.Windows.Input.Key.D0 && e.Key <= System.Windows.Input.Key.D9) ||
                    (e.Key >= System.Windows.Input.Key.NumPad0 && e.Key <= System.Windows.Input.Key.NumPad9))
                {
                    // 💥 物理吃掉訊號！外面的 DataGrid 全線封鎖，絕對不允許外流觸發遊戲名稱搜尋！
                    e.Handled = true;

                    // 轉換按鍵字元 (處理 A-Z、與將數字鍵轉為純數字字串)
                    string pressedChar = "";
                    if (e.Key >= System.Windows.Input.Key.A && e.Key <= System.Windows.Input.Key.Z)
                    {
                        pressedChar = e.Key.ToString().ToUpper();
                    }
                    else if (e.Key >= System.Windows.Input.Key.D0 && e.Key <= System.Windows.Input.Key.D9)
                    {
                        pressedChar = (e.Key - System.Windows.Input.Key.D0).ToString();
                    }
                    else if (e.Key >= System.Windows.Input.Key.NumPad0 && e.Key <= System.Windows.Input.Key.NumPad9)
                    {
                        pressedChar = (e.Key - System.Windows.Input.Key.NumPad0).ToString();
                    }

                    if (string.IsNullOrEmpty(pressedChar)) return;

                    // ⏳【智慧緩衝時間判定防線】：仿造微軟原生 1 秒鐘的打字緩衝計時機制
                    DateTime now = DateTime.Now;
                    if ((now - _lastSearchTime).TotalMilliseconds > 1000)
                    {
                        // 超過 1 秒沒打字了，代表是全新的搜尋，重設為當前字母
                        _searchBuffer = pressedChar;
                    }
                    else
                    {
                        // 1 秒內連續打字，進入長字串累加模式（例如：S + P = SP）
                        _searchBuffer += pressedChar;
                    }
                    _lastSearchTime = now; // 刷新最後打字時間點

                    // 狀態列即時回饋目前盲打的進度，極客感十足 (可選)
                    TxtStatus.Text = $"⌨️ 欄位快速盲打特搜中:「{_searchBuffer}」";

                    if (comboBox.ItemsSource != null)
                    {
                        int targetIndex = -1;
                        int index = 0;

                        // 開始地毯式搜索匹配項
                        foreach (var item in comboBox.ItemsSource)
                        {
                            string itemText = "";

                            // 📁 情況 A：如果綁定的是「執行模擬器」 (讀取 EmulatorName)
                            if (item is QuickPlayCSharp.Models.Emulator emu)
                            {
                                itemText = emu.EmulatorName ?? "";
                            }
                            // 📁 情況 B：如果是「類型」或「語言」 (純字串清單)
                            else
                            {
                                itemText = item?.ToString() ?? "";
                            }

                            // 🎯 升級特搜判定：改用我們客製化累加出來的 _searchBuffer 長字串進行精準比對！
                            if (itemText.Trim().StartsWith(_searchBuffer, StringComparison.OrdinalIgnoreCase))
                            {
                                targetIndex = index;
                                break; // 尋找到最完美的先頭部隊即收兵
                            }
                            index++;
                        }

                        // 🚀 物理指針移動：如果找到了，直接命令 ComboBox 把指針滑過去高亮選取！
                        if (targetIndex >= 0)
                        {
                            comboBox.SelectedIndex = targetIndex;
                        }
                    }
                }
            }
        }        // ====================================================================
        // 💥 防線 B：處理文字輸入流事件（已修正 CS1061 參數不匹配錯誤）
        // ====================================================================
        private void ComboBox_Search_PreviewTextInput(object sender, System.Windows.Input.TextCompositionEventArgs e)
        {
            if (sender is System.Windows.Controls.ComboBox comboBox && comboBox.IsDropDownOpen)
            {
                // 當英文字母轉換為純文字輸入流時，強行就地斬斷，絕對不允許流出給外面的 DataGrid 或搜尋框
                e.Handled = true;

                var textSearch = typeof(System.Windows.Controls.ComboBox)
                    .GetMethod("OnTextInput", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

                if (textSearch != null)
                {
                    // 💡 修正點：將 e.KeyboardDevice 改為 e.Device，完美對齊 WPF 原廠建構子定義！
                    var dummyArgs = new System.Windows.Input.TextCompositionEventArgs(e.Device, e.TextComposition)
                    {
                        RoutedEvent = System.Windows.Input.TextCompositionManager.TextInputEvent
                    };
                    textSearch.Invoke(comboBox, new object[] { dummyArgs });
                }
            }
        }
        /// </summary>
        private void BtnExpandAllGroups_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // 1. 直接對記憶體總庫發動全體轟炸，將所有 Parent 的展開記憶強灌為 true
                foreach (var rom in _allScannedRoms)
                {
                    if (rom.IsGroupParent)
                    {
                        rom.IsGroupExpanded = true;

                        // 同步宣誓主權：強制旗下所有 Disk 子遊戲 100% 露臉
                        var children = _allScannedRoms.Where(c => c.GroupId == rom.GroupId && c.IsGroupChild);
                        foreach (var child in children)
                        {
                            child.IsVisibleOnList = true;
                        }
                    }
                }

                // ❌ 物理刪除：RefreshCurrentViewData(); ➔ 這行是觸發 TreeView 偷跑清空搜尋的元兇！

                // ====================================================================
                // 🎯【鋼鐵防線】：直接在 try 肚子裡、狀態沒被污染前，呼叫維持搜尋刷新！
                // 這樣展開的子遊戲（Disk B/C/D）就會極速在當前搜尋結果中現身，且絕對不跳出編輯模式！
                // ====================================================================
                RefreshListKeepSearchMode();

                TxtStatus.Text = "🔓 已成功物理展開顯示清單中的所有遊戲群組！";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"展開所有群組時發生錯誤：{ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 🎯 萬能絕招二：一鍵物理收合全庫所有群組
        /// </summary>
        private void BtnCollapseAllGroups_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // 1. 直接對記憶體總庫發動全體收網，將所有 Parent 的展開記憶強灌為 false
                foreach (var rom in _allScannedRoms)
                {
                    if (rom.IsGroupParent)
                    {
                        rom.IsGroupExpanded = false;

                        // 同步連動親情枷鎖：強制旗下所有 Disk 子遊戲 100% 隱形，退回老大肚子裡
                        var children = _allScannedRoms.Where(c => c.GroupId == rom.GroupId && c.IsGroupChild);
                        foreach (var child in children)
                        {
                            child.IsVisibleOnList = false;
                        }
                    }
                }

                // ❌ 物理刪除：RefreshCurrentViewData(); ➔ 徹底切斷觸發 TreeView 偷跑清空搜尋的元兇！

                // ====================================================================
                // 🎯【鋼鐵防線】：直接在 try 內、狀態完好如初時，發動維持搜尋刷新！
                // 這樣一來，群組收合的同時，畫面依然會死死釘在搜尋與編輯模式中，絕不漏水！
                // ====================================================================
                RefreshListKeepSearchMode();

                TxtStatus.Text = "🔒 已成功將顯示清單中的所有遊戲群組完美收合！";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"收合所有群組時發生錯誤：{ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        /// <summary>
        /// 💡 輔助核心：封裝原廠最乾淨的「樹狀圖走訪與重繪更新流水線」
        /// </summary>
        private void RefreshCurrentViewData()
        {
            // A. 大庫重新依照最健康的 SortWeight 磁鐵排序做實體對齊
            _allScannedRoms.Sort((x, y) => string.Compare(x.SortWeight, y.SortWeight, StringComparison.CurrentCulture));

            // B. 刷新左側數量標籤
            UpdatePlatformTreeView();

            // C. 觸發 SelectedItemChanged 讓右側 DataGrid 的 ItemsSource 根據最新過濾狀態全面洗牌
            var dummyArgs = new RoutedPropertyChangedEventArgs<object>(new object(), new object());
            PlatformTreeView_SelectedItemChanged(PlatformTreeView, dummyArgs);
        }
        /// <summary>
        /// 🔍 萬能視覺樹尋找器：穿透 Icon 容器，精準揪出底層控制項
        /// </summary>
        private T? FindVisualChild<T>(DependencyObject obj) where T : DependencyObject
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(obj); i++)
            {
                DependencyObject child = System.Windows.Media.VisualTreeHelper.GetChild(obj, i);
                if (child != null && child is T t) return t;

                T? childOfChild = FindVisualChild<T>(child!);
                if (childOfChild != null) return childOfChild;
            }
            return null;
        }
        /// <summary>
        /// 🎯 全專案中央控制器：在執行完任何按鈕或右鍵動作後呼叫，用來完美維持當前的搜尋/編輯視野
        /// </summary>
        private void RefreshListKeepSearchMode()
        {
            if (_isSearching)
            {
                // 如果目前是搜尋模式，帶著原本的關鍵字與維度再跑一次過濾，資料更新的同時畫面也不會亂跳
                FilterRomList(_currentSearchCriteria, _currentSearchKeyword);
            }
            else
            {
                // 如果原本就不是搜尋模式，走標準平台清單載入邏輯
                var dummyArgs = new RoutedPropertyChangedEventArgs<object>(new object(), new object());
                PlatformTreeView_SelectedItemChanged(PlatformTreeView, dummyArgs);
            }

            // ====================================================================
            // 🎯【鋼鐵編輯鎖】：防禦 DataGrid 因為 ItemsSource 刷新而自動跳脫編輯狀態的終極 Bug！
            // ====================================================================
            if (RomDataGrid != null)
            {
                // 根據我們全域的 _isEditingMode 狀態，強行在刷新後灌回 IsReadOnly 指令
                RomDataGrid.IsReadOnly = !_isEditingMode;
            }
        }
        // 1. 當打字時，動態決定 × 按鈕要不要出來
        private void TxtSearchKey_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (BtnClearSearch != null)
            {
                BtnClearSearch.Visibility = string.IsNullOrEmpty(TxtSearchKey.Text)
                    ? Visibility.Collapsed
                    : Visibility.Visible;
            }
        }

        // 2. 點擊 × 按鈕，瞬間物理退出搜尋
        private void BtnClearSearch_Click(object sender, RoutedEventArgs e)
        {
            _isSearching = false;
            TxtSearchKey.Text = ""; // 這會自動觸發 TextChanged 讓按鈕隱藏

            var dummyArgs = new RoutedPropertyChangedEventArgs<object>(new object(), new object());
            PlatformTreeView_SelectedItemChanged(PlatformTreeView, dummyArgs);

            TxtStatus.Text = "🧹 已清空關鍵字並還原遊戲清單。";
        }
    }
}