using QuickPlayCSharp.Core;
using QuickPlayCSharp.Data; // 確保有引用 Data 命名空間來使用 ConfigRepository
using QuickPlayCSharp.Models;
using System;
using System.Collections.Generic;
using System.IO;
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
        // ⭕ 用來暫存按下「資料編輯」那一瞬間的原始資料 JSON 備份
        private string _romsBackupJson = string.Empty;
        private bool _isEditingMode = false; // 紀錄目前是否為編輯狀態
        // ⭕ 存放從 type.txt 讀取出來的所有遊戲類型
        private List<string> _gameTypes = new List<string>();
        // ⭕ 存放從 language.txt 讀取出來的所有語言種類
        private List<string> _languages = new List<string>();
        // 1. 在 MainWindow 類別內宣告一個用來記錄「目前使用者新增了哪些自訂平台」的清單
        private List<CustomPlatformConfig> _customPlatforms = new List<CustomPlatformConfig>();

        // 為了方便 JSON 記憶儲存，我們定義一個簡單的結構（可以放在 MainWindow.xaml.cs 最下面或獨立檔案）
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
        }
        private readonly string _cachePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "roms_cache.json");

        public MainWindow()
        {
            InitializeComponent();

            // ⬇️ 【新增】綁定左邊 TreeView 的點擊事件
            PlatformTreeView.SelectedItemChanged += PlatformTreeView_SelectedItemChanged;
            RomDataGrid.CellEditEnding += RomDataGrid_CellEditEnding;
            RomDataGrid.PreviewKeyDown += RomDataGrid_HorizontalPreviewKeyDown;
        }

        // ?? 【核心新增】當視窗一打開，全自動載入快取 ??
        private void Window_Loaded(object sender, RoutedEventArgs e)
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

                // 刷新左側樹狀圖介面（這時平台與它裡面的多個模擬器就安全進駐了）
                UpdatePlatformTreeView();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"載入平台模擬器設定檔失敗: {ex.Message}");
            }

            // ================= 2. 載入歷史掃描的 ROM 遊戲清單快取 =================
            try
            {
                // ⭕ 在每個存檔方法的 try 區塊最上方，統一改成這樣：
                datsFolder = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats");
                if (!System.IO.Directory.Exists(datsFolder))
                {
                    System.IO.Directory.CreateDirectory(datsFolder);
                }

                cachePath = System.IO.Path.Combine(datsFolder, "rom_cache.json"); 
                
               if (System.IO.File.Exists(cachePath))
                {
                    string cacheJson = System.IO.File.ReadAllText(cachePath);
                    // 還原歷史掃描出來的 GameRom 物件清單
                    var loadedRoms = System.Text.Json.JsonSerializer.Deserialize<List<GameRom>>(cacheJson);
                    if (loadedRoms != null)
                    {
                        _allScannedRoms = loadedRoms;
                    }
                }
                else
                {
                    _allScannedRoms = new List<GameRom>();
                    // ⭕【核心實體對齊】：重新把遊戲跟「你剛剛讀回來的實體模擬器物件」綁在一起！
                    // 避免因為 JSON 還原後物件位址不同，導致 WPF DataGrid 抓不到點點欄位
                    // ⭕ 請將 Window_Loaded 裡面的 foreach (var rom in _allScannedRoms) 改成這樣：
                    foreach (var rom in _allScannedRoms)
                    {
                        // 🔥【舊快取自動防漏修復】：如果發現這欄是空的
                        if (string.IsNullOrEmpty(rom.RomFileName))
                        {
                            // 既然原始名稱就是沒副檔名的檔名，我們可以直接從實體路徑切出不帶副檔名的名稱來補回！
                            if (!string.IsNullOrEmpty(rom.RomPath))
                            {
                                rom.RomFileName = System.IO.Path.GetFileNameWithoutExtension(rom.RomPath);
                            }
                            else
                            {
                                // 如果連路徑都抓不到的極端狀況，就拿當前的 RomName 當備案
                                rom.RomFileName = rom.RomName;
                            }
                        }

                        // 以下是你原本就有的模擬器對齊綁定代碼（維持不變）...
                        var platConfig = _customPlatforms.Find(p => p.PlatformName.Equals(rom.Platform, StringComparison.OrdinalIgnoreCase));
                        if (platConfig != null && platConfig.Emulators.Count > 0)
                        {
                            var matchedEmu = platConfig.Emulators.Find(e => e.EmulatorName == rom.Emulator?.EmulatorName);
                            rom.Emulator = matchedEmu ?? platConfig.Emulators[0];
                        }
                    }
                }

                TxtStatus.Text = $"系統滿血初始化成功！已讀取 {_customPlatforms.Count} 個自訂平台及 歷史掃描的 {_allScannedRoms.Count} 款遊戲快取！";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"載入遊戲歷史快取檔失敗: {ex.Message}");
                _allScannedRoms = new List<GameRom>();
            }
            // ⭕【強制全自動校準刷新】
            UpdatePlatformTreeView(); // 重新整理所有樹狀圖節點的括號數字

            // 讓程式剛啟動時，自動選取樹狀圖的第一個項目（也就是全部遊戲）
            if (PlatformTreeView.Items.Count > 0)
            {
                var firstNode = PlatformTreeView.Items[0] as TreeViewItem;
                if (firstNode != null)
                {
                    firstNode.IsSelected = true; // 觸發 SelectionChanged，全自動把資料倒進 DataGrid
                }
            }
        }

        // 手動點擊「掃描 ROM」按鈕
        private async void BtnScan_Click(object sender, RoutedEventArgs e)
        {
            // 1. 確認選中的平台
            if (!(PlatformTreeView.SelectedItem is TreeViewItem selectedNode) || !selectedNode.Tag.ToString().StartsWith("PLAT_"))
            {
                MessageBox.Show("請先從左側樹狀圖選中一個你想掃描的具體平台！", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string currentPlatform = selectedNode.Tag.ToString().Replace("PLAT_", "");
            var targetPlatformConfig = _customPlatforms.Find(p => p.PlatformName.Equals(currentPlatform, StringComparison.OrdinalIgnoreCase));

            if (targetPlatformConfig == null || targetPlatformConfig.ScanDirectories.Count == 0)
            {
                MessageBox.Show("該平台尚未配置任何有效的掃描路徑，請先點擊「修改平台」設定資料夾。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 2. 檢查模擬器配置數量
            if (targetPlatformConfig.Emulators == null || targetPlatformConfig.Emulators.Count == 0)
            {
                MessageBox.Show("該平台目前沒有設定任何模擬器！請先至設定中心增加模擬器再進行掃描。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            await ExecuteRomScanAsync(targetPlatformConfig, currentPlatform);

            /*            // ⭕【核心進化】：如果有多個模擬器，彈出選單讓使用者選
                        if (targetPlatformConfig.Emulators.Count > 1)
                        {
                            ContextMenu menu = new ContextMenu();

                            // 提示標頭項目 (唯讀)
                            MenuItem titleItem = new MenuItem { Header = "--- 請選擇本次掃描要指派的模擬器 ---", IsEnabled = false };
                            menu.Items.Add(titleItem);

                            foreach (var emu in targetPlatformConfig.Emulators)
                            {
                                MenuItem item = new MenuItem { Header = emu.EmulatorName, Tag = emu };
                                item.Click += async (s, args) =>
                                {
                                    var selectedEmu = (QuickPlayCSharp.Models.Emulator)((MenuItem)s).Tag;
                                    // 呼叫核心掃描程序，並傳入指定的模擬器
                                    await ExecuteRomScanAsync(targetPlatformConfig, currentPlatform, selectedEmu);
                                };
                                menu.Items.Add(item);
                            }

                            // 讓選單精準彈在「掃描 ROM」按鈕的下方
                            menu.PlacementTarget = BtnScan;
                            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                            menu.IsOpen = true;
                        }
                        else
                        {
                            // 只有一個模擬器，直接無縫執行
                            await ExecuteRomScanAsync(targetPlatformConfig, currentPlatform, targetPlatformConfig.Emulators[0]);
                        }*/
        }
        // ?? 【共用方法】抽取出來的 TreeView 節點更新邏輯 ??
        private void UpdatePlatformTreeView()
        {
            PlatformTreeView.Items.Clear();

            // ⭕ 1. 建立「全部遊戲」頂層節點，並即時帶入歷史快取數量
            TreeViewItem allGamesNode = new TreeViewItem
            {
                Header = $"🎮 全部遊戲 ({_allScannedRoms.Count})", // 👈 這裡要動態反映全域快取數量
                Tag = "ALL_GAMES",
                IsExpanded = true
            };
            PlatformTreeView.Items.Add(allGamesNode);

            // 2. 遍歷四大類別與自訂平台 (以下邏輯對齊你的樹狀圖刻法)
            var categories = new[] { "大型電玩", "家用主機", "掌上型主機", "個人電腦" };
            foreach (var cat in categories)
            {
                // 找出屬於這個大類的所有自訂平台配置
                var platsInCat = _customPlatforms.FindAll(p => p.Category == cat);
                if (platsInCat.Count == 0) continue; // 如果大類底下沒平台就先隱藏

                // 計算這個大類底下的遊戲總數
                int catGameCount = _allScannedRoms.Count(rom =>
                    platsInCat.Any(p => p.PlatformName.Equals(rom.Platform, StringComparison.OrdinalIgnoreCase)));

                TreeViewItem catNode = new TreeViewItem
                {
                    Header = $"{cat} ({catGameCount})",
                    Tag = $"CAT_{cat}",
                    IsExpanded = true
                };

                // 建立具體平台子節點
                foreach (var plat in platsInCat)
                {
                    // 計算這個具體平台在快取中有多少款遊戲
                    int platGameCount = _allScannedRoms.Count(rom => rom.Platform.Equals(plat.PlatformName, StringComparison.OrdinalIgnoreCase));

                    TreeViewItem platNode = new TreeViewItem
                    {
                        Header = $"{plat.PlatformName} ({platGameCount})", // 👈 讓平台標題重開後也帶有正確數量
                        Tag = $"PLAT_{plat.PlatformName}"
                    };
                    catNode.Items.Add(platNode);
                }

                PlatformTreeView.Items.Add(catNode);
            }
        }
        // 點擊「儲存清單」按鈕
/*        private async void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            if (_allScannedRoms == null || _allScannedRoms.Count == 0)
            {
                MessageBox.Show("目前沒有任何遊戲資料可以儲存喔！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                // 實例化我們的 JSON 儲存庫大腦
                QuickPlayCSharp.Data.ConfigRepository repository = new QuickPlayCSharp.Data.ConfigRepository();

                // 將資料存入執行檔同目錄下的 roms_cache.json
                string cachePath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "roms_cache.json");

                await repository.SaveRomListAsync(cachePath, _allScannedRoms);

                MessageBox.Show($"儲存成功！已將 598 筆清單快取至本地硬碟。", "系統提示", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"儲存失敗: {ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
*/
        // 左邊 TreeView 點擊過濾事件
        private void PlatformTreeView_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (PlatformTreeView.SelectedItem is TreeViewItem selectedNode && selectedNode.Tag != null)
            {
                string tagStr = selectedNode.Tag.ToString()!;

                // 1. 檢視：全部遊戲
                if (tagStr == "ALL_GAMES")
                {
                    RomDataGrid.ItemsSource = null;
                    RomDataGrid.ItemsSource = _allScannedRoms;
                    TxtStatus.Text = $"當前檢視：全部遊戲，總共載入 {_allScannedRoms.Count} 款。";
                    return;
                }

                // 2. ⭕【全新解鎖：點擊硬體大類別】(例如: CAT_家用主機)
                if (tagStr.StartsWith("CAT_"))
                {
                    string currentCategory = tagStr.Replace("CAT_", "");

                    // 找出在這個大類底下的所有平台名稱 (例如: NES, NDS)
                    var platsInCat = _customPlatforms.FindAll(p => p.Category == currentCategory)
                                                     .Select(p => p.PlatformName)
                                                     .ToList();

                    // 從全域快取中，把屬於這些平台的遊戲通通撈出來！
                    var categoryGames = _allScannedRoms.FindAll(rom =>
                        platsInCat.Contains(rom.Platform, StringComparer.OrdinalIgnoreCase));

                    RomDataGrid.ItemsSource = null;
                    RomDataGrid.ItemsSource = categoryGames;

                    TxtStatus.Text = $"當前檢視大類：【{currentCategory}】，旗下總共包含 {categoryGames.Count} 款遊戲。";
                    return;
                }

                // 3. 檢視：具體平台 (例如: PLAT_Nintendo Entertainment System)
                if (tagStr.StartsWith("PLAT_"))
                {
                    string currentPlatform = tagStr.Replace("PLAT_", "");
                    var platformGames = _allScannedRoms.FindAll(rom => rom.Platform.Equals(currentPlatform, StringComparison.OrdinalIgnoreCase));

                    RomDataGrid.ItemsSource = null;
                    RomDataGrid.ItemsSource = platformGames;

                    TxtStatus.Text = $"已載入平台 【{currentPlatform}】 的歷史快取遊戲，共 {platformGames.Count} 款。";
                    return;
                }
            }

            // 防呆：如果都沒選中，清空列表
            RomDataGrid.ItemsSource = null;
        }        // 雙擊啟動模擬器事件
        private void RomDataGrid_PreviewKeyDown(object? sender, System.Windows.Input.KeyEventArgs e)
        {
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

                            // 在獨立的非同步執行緒安全喚醒模擬器
                            System.Diagnostics.Process.Start(startInfo);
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
            // 打開管理中心，把整份帶有平台的配置丟進去
            SettingsWindow settingsWin = new SettingsWindow(_customPlatforms);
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
                    AllowedExtensions = addWin.ParsedExtensions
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
        }
        private async void BtnEditPlatform_Click(object sender, RoutedEventArgs e)
        {
            // 檢查使用者有沒有在左邊樹狀圖選中某個平台節點
            if (PlatformTreeView.SelectedItem is TreeViewItem selectedNode && selectedNode.Tag.ToString().StartsWith("PLAT_"))
            {
                string platName = selectedNode.Tag.ToString().Replace("PLAT_", "");
                var targetConfig = _customPlatforms.Find(p => p.PlatformName.Equals(platName, StringComparison.OrdinalIgnoreCase));

                if (targetConfig != null)
                {
                    // 打開修改模式的視窗，把舊設定丟進去回填
                    AddPlatformWindow editWin = new AddPlatformWindow(targetConfig);
                    editWin.Owner = this;

                    if (editWin.ShowDialog() == true)
                    {
                        // 更新路徑與副檔名設定
                        targetConfig.Category = editWin.SelectedCategory;
                        targetConfig.ScanDirectories = editWin.ParsedDirectories;
                        targetConfig.AllowedExtensions = editWin.ParsedExtensions;

                        // 儲存至本地 JSON 存檔
                        string configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "platform_configs.json");
                        string json = System.Text.Json.JsonSerializer.Serialize(_customPlatforms);
                        await File.WriteAllTextAsync(configPath, json);

                        UpdatePlatformTreeView();
                        TxtStatus.Text = $"平台【{platName}】的掃描路徑與配置已更新完成！";
                    }
                }
            }
            else
            {
                MessageBox.Show("請先從左側樹狀圖點選你想修改的「具體平台」（例如 NES），再按此按鈕喔！", "系統提示", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        private async System.Threading.Tasks.Task ExecuteRomScanAsync(CustomPlatformConfig targetPlatformConfig, string currentPlatform)
        {
            // ⭕【關鍵亮點：拋棄舊視窗，改為召喚高階掃描配置面板】
            var advancedScanWin = new AdvancedScanWindow(targetPlatformConfig);
            advancedScanWin.Owner = this;

            if (advancedScanWin.ShowDialog() != true)
            {
                return; // 使用者按下取消，安全中斷離開
            }

            // ⭕【完美承接玩家客製化出來的掃描條件】
            QuickPlayCSharp.Models.Emulator assignedEmu = advancedScanWin.SelectedEmulator;
            string customScanPath = advancedScanWin.TargetScanDirectory;
            List<string> customExtensions = advancedScanWin.FilteredExtensions;
            
            BtnScan.IsEnabled = false;
            ScanProgressBar.Visibility = Visibility.Visible;
            ScanProgressBar.Value = 0;

            // 清除全域清單中這個平台的舊遊戲
            _allScannedRoms.RemoveAll(rom => rom.Platform.Equals(currentPlatform, StringComparison.OrdinalIgnoreCase));

            try
            {
                RomScanner scanner = new RomScanner();
                int currentFolderIndex = 1;
                int totalFolders = targetPlatformConfig.ScanDirectories.Count;

                foreach (var directory in targetPlatformConfig.ScanDirectories)
                {
                    // ⭕ 調整為使用剛剛在視窗挑選的單一客製化路徑與過濾後的副檔名
                    TxtStatus.Text = $"正在掃描指定目錄: {customScanPath} [指派: {assignedEmu.EmulatorName}]...";

                    var folderRoms = await scanner.ScanDirectoryAsync(directory, targetPlatformConfig.AllowedExtensions, currentPlatform);

                    // ⭕【核心指定】：全面掛上剛剛使用者選定的那個模擬器物件！
                    foreach (var rom in folderRoms)
                    {
                        rom.Emulator = assignedEmu;
                    }

                    _allScannedRoms.AddRange(folderRoms);
                    currentFolderIndex++;
                }

                // ⭕【核心修正】：在重新畫樹狀圖之前，先記住當前是哪一個平台在發動掃描
                string platformToReSelect = currentPlatform;
                
                // 刷新 UI
                // ... 原本 ExecuteRomScanAsync 裡面整理 UI 的地方 ...
                RomDataGrid.ItemsSource = null;
                RomDataGrid.ItemsSource = _allScannedRoms.FindAll(rom => rom.Platform.Equals(currentPlatform, StringComparison.OrdinalIgnoreCase));
                UpdatePlatformTreeView();

                // 3. 🔥【全新加入】：全自動找回剛才的平台並重新選取
                ReSelectPlatformNode(platformToReSelect);
                
                // ⭕【全新加入：持久化遊戲快取】
                try
                {
                    // ⭕ 在每個存檔方法的 try 區塊最上方，統一改成這樣：
                    string datsFolder = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats");
                    if (!System.IO.Directory.Exists(datsFolder))
                    {
                        System.IO.Directory.CreateDirectory(datsFolder);
                    }

                    string cachePath = System.IO.Path.Combine(datsFolder, "rom_cache.json"); 
                    
                    cachePath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rom_cache.json");
                    string cacheJson = System.Text.Json.JsonSerializer.Serialize(_allScannedRoms);
                    await System.IO.File.WriteAllTextAsync(cachePath, cacheJson);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"快取遊戲清單失敗: {ex.Message}");
                }

                // ⭕ 記憶目前掃描的平台名稱
                platformToReSelect = currentPlatform;

                // 1. 重新整理右邊 DataGrid 的顯示
                RomDataGrid.ItemsSource = null;
                RomDataGrid.ItemsSource = _allScannedRoms.FindAll(rom => rom.Platform.Equals(platformToReSelect, StringComparison.OrdinalIgnoreCase));

                // 2. 刷新左側樹狀圖（這會更新括號內的數量）
                UpdatePlatformTreeView();

                // 3. 核心新增：全自動找回剛才的平台並重新選取高亮
                ReSelectPlatformNode(platformToReSelect);

                // 4. 🔥【核心防線】：掃描完成當下，立刻發動萬能存檔引擎，強制寫入硬碟！
                await SaveRomCacheToDiskAsync();

                TxtStatus.Text = $"掃描完成！【{currentPlatform}】全數指派給【{assignedEmu.EmulatorName}】，並已成功建立本地快取。";
            }
    // ... 後續原本的 catch 與 finally 不變 ...
            catch (Exception ex)
            {
                MessageBox.Show($"掃描時發生錯誤: {ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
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
        private async void RomDataGrid_CellEditEnding(object? sender, System.Windows.Controls.DataGridCellEditEndingEventArgs e)
        {
            // 延遲一小下，確保 WPF 內建的資料回填程序百分之百完成
            await Dispatcher.InvokeAsync(async () =>
            {
                await SaveRomCacheToDiskAsync();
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
        private void EmulatorComboBox_DropDownOpened(object? sender, EventArgs e)
        {
            if (sender is ComboBox comboBox && comboBox.DataContext is GameRom currentRom)
            {
                // 根據這款遊戲記錄的平台名稱，去自訂平台配置清單中抓出對應的設定
                var targetPlatformConfig = _customPlatforms.Find(p => p.PlatformName.Equals(currentRom.Platform, StringComparison.OrdinalIgnoreCase));

                if (targetPlatformConfig != null && targetPlatformConfig.Emulators != null)
                {
                    // 將這個 ComboBox 的資料源，精準限定為該平台目前擁有的所有模擬器物件！
                    comboBox.ItemsSource = targetPlatformConfig.Emulators;
                }
                else
                {
                    comboBox.ItemsSource = null;
                }
            }
        }
        // 2. ⭕ 微調：當切換選單選項時
        private async void EmulatorComboBox_SelectionChanged(object? sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            // ⭕ 嚴格防線：只有當選單真的被「滑鼠點開」且選取改變時才處理，防止自動掃描回填資料時引發死鎖
            if (sender is ComboBox comboBox && comboBox.IsDropDownOpen)
            {
                await Dispatcher.InvokeAsync(async () =>
                {
                    RomDataGrid.CommitEdit(DataGridEditingUnit.Row, true);
                    await SaveRomCacheToDiskAsync();
                    TxtStatus.Text = "⚡ 遊戲執行模擬器已切換，並成功即時同步至 dats 快取庫！";
                });
            }
        }
        // ⭕ 全新加入：滑鼠雙擊整行直接啟動遊戲
        private void RomDataGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            // 🔥【防呆核心二】：如果目前處於「資料編輯模式」，雙擊滑鼠是要讓格子進入打字或點選狀態，絕對禁止啟動遊戲！
            if (_isEditingMode) return;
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
                        System.Diagnostics.Process.Start(startInfo);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"無法啟動模擬器: {ex.Message}", "啟動失敗", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }, System.Windows.Threading.DispatcherPriority.Background); // 使用 Background 優先權確保安全
            }
        }
        // ⭕ 防呆機制一：「資料編輯 / 資料鎖定」按鈕狀態切換
        private async void BtnToggleEdit_Click(object sender, RoutedEventArgs e)
        {
            if (!_isEditingMode)
            {
                // === 【準備進入編輯模式】 ===
                // 1. 在玩家動手前，先把目前完整的記憶體清單序列化成 JSON 備份起來
                var options = new System.Text.Json.JsonSerializerOptions { ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles };
                _romsBackupJson = System.Text.Json.JsonSerializer.Serialize(_allScannedRoms, options);

                // 2. 解鎖 DataGrid 表格，讓玩家可以點擊修改、勾選
                RomDataGrid.IsReadOnly = false;
                _isEditingMode = true;

                // 3. UI 視覺切換
                BtnToggleEdit.Content = " 🔓 資料鎖定 ";
                BtnToggleEdit.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 180, 0)); // 亮橘色警告正在修改
                BtnCancelEdit.Visibility = Visibility.Visible; // 秀出放棄修改按鈕

                TxtStatus.Text = "⚠️ 已解鎖安全防線！現在您可以自由修改遊戲內容、通關勾選等，完成後請記得按下「資料鎖定」儲存。";
            }
            else
            {
                // === 【結束編輯模式，安全鎖定】 ===
                RomDataGrid.CommitEdit(DataGridEditingUnit.Row, true); // 強制將手邊未完成的格子送進去

                // 1. 重新鎖定表格
                RomDataGrid.IsReadOnly = true;
                _isEditingMode = false;

                // 2. UI 視覺還原
                BtnToggleEdit.Content = " 🔒 資料編輯 ";
                BtnToggleEdit.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(224, 224, 224)); // 恢復灰色
                BtnCancelEdit.Visibility = Visibility.Collapsed; // 隱藏放棄按鈕

                // 3. 強制寫入硬碟 JSON 檔存檔
                await SaveRomCacheToDiskAsync();
                TxtStatus.Text = "🔒 資料已重新鎖定，且所有修改內容已安全同步保存至本地快取。";
            }
        }

        // ⭕ 防呆機制二：「放棄修改」一鍵倒回原始狀態
        private async void BtnCancelEdit_Click(object sender, RoutedEventArgs e)
        {
            MessageBoxResult result = MessageBox.Show(
                "您確定要「清空當前修改」並還原到本次編輯前的原始狀態嗎？\n(這會將您剛剛改到一半的所有文字與勾選全部倒回喔！)",
                "放棄修改確認",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result == MessageBoxResult.Yes)
            {
                try
                {
                    if (!string.IsNullOrEmpty(_romsBackupJson))
                    {
                        // 1. 還原記憶體資料
                        var restoredRoms = System.Text.Json.JsonSerializer.Deserialize<List<GameRom>>(_romsBackupJson);
                        if (restoredRoms != null)
                        {
                            _allScannedRoms = restoredRoms;

                            // 2. 還原模擬器連結
                            foreach (var rom in _allScannedRoms)
                            {
                                var platConfig = _customPlatforms.Find(p => p.PlatformName.Equals(rom.Platform, StringComparison.OrdinalIgnoreCase));
                                if (platConfig != null && platConfig.Emulators.Count > 0)
                                {
                                    var matchedEmu = platConfig.Emulators.Find(e => e.EmulatorName == rom.Emulator?.EmulatorName);
                                    rom.Emulator = matchedEmu ?? platConfig.Emulators[0];
                                }
                            }

                            // 3. 實體寫入硬碟快取還原
                            await SaveRomCacheToDiskAsync();

                            // 4. 🔥【終極解構重繪】：澈底摧毀舊的 DataGrid，原地滿血復活全新的表格物件！
                            if (PlatformTreeView.SelectedItem is TreeViewItem selectedNode && selectedNode.Tag != null)
                            {
                                string tagStr = selectedNode.Tag.ToString()!;

                                // 🛑 拔除並摧毀卡死、反灰的舊 Grid 實體
                                DataGridContainer.Child = null;

                                // 🛑 建立一個100%全新、乾淨、毫無歷史反灰快取包袱的 DataGrid 物件
                                var brandNewGrid = CreateFreshRomDataGrid();

                                // 重新將全域成員指針對齊給這個新生的 Grid 實體，讓其他方法的 RomDataGrid 依然有效
                                this.RomDataGrid = brandNewGrid;

                                // 根據目前的分類，分配資料來源
                                if (tagStr.StartsWith("PLAT_"))
                                {
                                    string currentPlatform = tagStr.Replace("PLAT_", "");
                                    brandNewGrid.ItemsSource = _allScannedRoms.FindAll(rom => rom.Platform.Equals(currentPlatform, StringComparison.OrdinalIgnoreCase));
                                }
                                else if (tagStr.StartsWith("CAT_"))
                                {
                                    string currentCategory = tagStr.Replace("CAT_", "");
                                    var targetPlatforms = _customPlatforms.FindAll(p => p.Category.Equals(currentCategory, StringComparison.OrdinalIgnoreCase))
                                                                          .Select(p => p.PlatformName)
                                                                          .ToList();
                                    brandNewGrid.ItemsSource = _allScannedRoms.FindAll(rom => targetPlatforms.Contains(rom.Platform));
                                }
                                else if (tagStr == "ALL_ROMS" || tagStr.StartsWith("ROOT"))
                                {
                                    // 情況 C：全部遊戲 (大數據量) ➡️ 這次是投喂給全新的乾淨元件，絕對是完美的初始原色！
                                    brandNewGrid.ItemsSource = _allScannedRoms.ToArray();
                                }

                                // 5. 🔥 把滿血復活、100%乾淨的新 DataGrid 掛回外殼容器畫面上！
                                DataGridContainer.Child = brandNewGrid;
                                brandNewGrid.Items.Refresh();
                            }
                        }
                    }

                    // 6. 強制退出編輯狀態，將防線重新鎖上
                    _isEditingMode = false;
                    BtnToggleEdit.Content = " 🔒 資料編輯 ";
                    BtnToggleEdit.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(224, 224, 224));
                    BtnCancelEdit.Visibility = Visibility.Collapsed;

                    TxtStatus.Text = "🔄 已安全放棄本次所有修改，遊戲資料與硬碟快取已完美同步還原！";
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"還原資料時發生錯誤: {ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
        // ⭕ 終極鐵證：動態生成全新 DataGrid 實體的方法，徹底粉碎 WPF 所有虛擬化反灰快取！
        // ⭕ 終極鐵證：動態生成全新 DataGrid 實體，結合 XAML 資源，徹底解決所有編譯錯誤！
        private DataGrid CreateFreshRomDataGrid()
        {
            var newGrid = new DataGrid
            {
                AutoGenerateColumns = false,
                CanUserAddRows = false,
                IsReadOnly = true, // 預設全面唯讀鎖定
                Margin = new Thickness(5, 0, 0, 0),
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FrozenColumnCount = 1
            };

            // 1. 綁定你之前寫好的所有核心事件
            newGrid.PreviewKeyDown += RomDataGrid_PreviewKeyDown;
            newGrid.MouseDoubleClick += RomDataGrid_MouseDoubleClick;

            // 2. 註冊橫向按欄滾動優化屬性
            VirtualizingPanel.SetScrollUnit(newGrid, ScrollUnit.Item);

            // 3. 設定底層 ScrollViewer 資源樣式
            var style = new Style(typeof(ScrollViewer));
            style.Setters.Add(new Setter(ScrollViewer.CanContentScrollProperty, true));
            newGrid.Resources.Add(typeof(ScrollViewer), style);

            // 4. 【核心重構】：乾淨重建欄位
            // 欄位 1：遊戲名稱 (唯讀凍結)
            newGrid.Columns.Add(new DataGridTextColumn { Header = "遊戲名稱", Binding = new System.Windows.Data.Binding("RomName") { UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged }, Width = 300, IsReadOnly = true });

            // 欄位 2：平台 (唯讀)
            newGrid.Columns.Add(new DataGridTextColumn { Header = "平台", Binding = new System.Windows.Data.Binding("Platform"), Width = 80, IsReadOnly = true });

            // 欄位 3：類型 (下拉選單 - 綁定全域遊戲類型庫)
            newGrid.Columns.Add(new DataGridComboBoxColumn { Header = "類型", SelectedItemBinding = new System.Windows.Data.Binding("GameType") { UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged }, ItemsSource = _gameTypes, Width = 150 });

            // 欄位 4：語言 (下拉選單 - 綁定全域語言庫)
            newGrid.Columns.Add(new DataGridComboBoxColumn { Header = "語言", SelectedItemBinding = new System.Windows.Data.Binding("Language") { UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged }, ItemsSource = _languages, Width = 100 });

            // 欄位 5：執行模擬器 (從 XAML 資源中直接抽出完美定義好的 Template)
            var emuColumn = new DataGridTemplateColumn { Header = "執行模擬器", Width = 140 };

            // 🔥 直接去 XAML 撈出安全、合法的範本套上，徹底告別 CS0117 錯誤！
            emuColumn.CellTemplate = (DataTemplate)this.FindResource("DynamicEmulatorCellTemplate");
            emuColumn.CellEditingTemplate = (DataTemplate)this.FindResource("DynamicEmulatorCellEditTemplate");

            newGrid.Columns.Add(emuColumn);

            // 💡 註：如果你還有「別名」、「備註」、「已通關」等其他欄位，記得在下方繼續 newGrid.Columns.Add 進來喔！

            return newGrid;
        }
    }
}