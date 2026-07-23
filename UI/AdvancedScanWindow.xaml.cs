using QuickPlayCSharp.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel; // 🎯 引入動態同步集合
using System.IO;
using System.Linq;
using System.Runtime.Intrinsics.Arm;
using System.Windows;
using System.Windows.Controls;
using static QuickPlayCSharp.UI.MainWindow;

namespace QuickPlayCSharp.UI
{
    public partial class AdvancedScanWindow : Window
    {
        // 供主視窗讀取的公用引數成果
        public Emulator SelectedEmulator { get; private set; } = null!;

        // 🎯【多目錄全面進化】：主視窗改讀此公開列表來獲取這 5~10 個所有要掃描的目錄
        public List<string> TargetScanDirectories { get; private set; } = new List<string>();
        public string TargetScanDirectory { get; private set; } = string.Empty; // 保持舊版相容性（回傳第一個目錄）
        public List<string> FilteredExtensions { get; private set; } = new List<string>();
        public List<string> ArcadeRomDirectories { get; private set; } = new List<string>();
        public List<string> ArcadeChdDirectories { get; private set; } = new List<string>();
        public bool IsMergeType { get; private set; } = false; // 記錄 ROM 模式
        public bool IsChdMergeType { get; private set; } = false;
        // 🎯 是否為手動模式，以及手動選取到的複選檔案完整絕對路徑清單
        public bool IsManualMode { get; private set; } = false;
        // 在類別內增加屬性
        public bool IsAutoGroupEnabled { get; private set; } = false;
        public List<string> SelectedManualRomPaths { get; private set; } = new List<string>();

        // 供手動清單綁定顯示的資料小結構
        public class ManualFileItem
        {
            public string FileName { get; set; } = string.Empty;      // 乾淨檔名 (供畫面上看)
            public string FullPath { get; set; } = string.Empty;      // 實體絕對路徑
        }

        public class ExtItem
        {
            public string Extension { get; set; } = string.Empty;
            public bool IsSelected { get; set; } = true;
        }

        private List<ExtItem> _extList = new List<ExtItem>();
        private bool _isBindingReady = false; // 防靠開機連動載入報錯的開關

        // 🎯【核心大改裝】：宣告一個動態同步的字串集合，專門與 XAML 的 LstTargetFolders 物理連動
        private ObservableCollection<string> _scanFolderList = new ObservableCollection<string>();

        public AdvancedScanWindow(CustomPlatformConfig config)
        {
            InitializeComponent();

            string category = config.Category ?? string.Empty;
            string platName = config.PlatformName ?? string.Empty;

            // 🎯【全方位大型電玩與 Softlist 判定】：只要是大類叫大型電玩、或者平台名稱結尾是 -SL、或者是 Softlist 容器、或是具備裝置 XML 路徑的，一律走大型電玩/Softlist 共用介面！
            bool isArcade = category.Equals("大型電玩", StringComparison.OrdinalIgnoreCase) ||
                            platName.EndsWith("-SL", StringComparison.OrdinalIgnoreCase) ||
                            platName.Equals("Softlist", StringComparison.OrdinalIgnoreCase) ||
                            !string.IsNullOrEmpty(config.DeviceXmlPath);

            if (isArcade)
            {
                // 如果是大型電玩或 Softlist/第四層：只顯示大型電玩/Softlist 共用分頁
                TabAutoScan.Visibility = Visibility.Collapsed;
                TabManual.Visibility = Visibility.Collapsed;
                TabArcade.Visibility = Visibility.Visible;

                // 強制切換過去
                TabArcade.IsSelected = true;

                // 🌟 動態標題切換
                bool isSoftlist = platName.EndsWith("-SL", StringComparison.OrdinalIgnoreCase) ||
                                  platName.Equals("Softlist", StringComparison.OrdinalIgnoreCase) ||
                                  !string.IsNullOrEmpty(config.DeviceXmlPath);

                if (isSoftlist)
                {
                    TabArcade.Header = "Softlist掃描";
                }
                else
                {
                    TabArcade.Header = "大型電玩掃描";
                }

                // 1. 設定模擬器選單
                CboEmulatorArcade.ItemsSource = config.Emulators;
                CboEmulatorArcade.SelectedIndex = 0;

                // 將設定檔的路徑匯入全域變數
                ArcadeRomDirectories = config.ScanDirectories ?? new List<string>();
                ArcadeChdDirectories = config.ChdDirectories ?? new List<string>();

                // 顯示在 UI 上 (供使用者確認)
                TxtRomPathDisplay.Text = string.Join("; ", ArcadeRomDirectories);
                TxtChdPathDisplay.Text = string.Join("; ", ArcadeChdDirectories);
                // 🎯【修正副檔名未讀取問題】：將設定檔內的副檔名正確載入並顯示在大型電玩/Softlist 掃描頁面上
                // 假設你的介面上用來顯示副檔名的 TextBlock 或 ListBox 叫 TxtAllowedExtensions 或類似名稱（請依你 XAML 實際控制項名稱調整）
                var allExtensions = new List<string>();
                if (config.AllowedExtensions != null) allExtensions.AddRange(config.AllowedExtensions);
                if (config.ChdExtensions != null) allExtensions.AddRange(config.ChdExtensions);

                // 🎯【動態賦值副檔名】：從 config 讀取真實副檔名並顯示在畫面上
                if (config.AllowedExtensions != null && config.AllowedExtensions.Count > 0)
                {
                    TxtRomExtDisplay.Text = string.Join(", ", config.AllowedExtensions);
                }
                else
                {
                    TxtRomExtDisplay.Text = ".zip";
                }

                if (config.ChdExtensions != null && config.ChdExtensions.Count > 0)
                {
                    TxtChdExtDisplay.Text = string.Join(", ", config.ChdExtensions);
                }
                else
                {
                    TxtChdExtDisplay.Text = ".chd";
                }
            }
            else
            {
                // 如果是一般平台：隱藏大型電玩分頁
                TabAutoScan.Visibility = Visibility.Visible;
                TabManual.Visibility = Visibility.Visible;
                TabArcade.Visibility = Visibility.Collapsed;

                // 1. 填入模擬器資料源 (兩邊同步綁定)
                CboEmulator.ItemsSource = config.Emulators;
                CboEmulatorManual.ItemsSource = config.Emulators;
                if (config.Emulators != null && config.Emulators.Count > 0)
                {
                    CboEmulator.SelectedIndex = 0;
                    CboEmulatorManual.SelectedIndex = 0;
                }

                // 2. 🎯【多目錄初始化】：將 LstTargetFolders 資料源繫結至 _scanFolderList
                LstTargetFolders.ItemsSource = _scanFolderList;

                // 讀取該平台設定檔裡原本存過的所有歷史目錄
                if (config.ScanDirectories != null && config.ScanDirectories.Count > 0)
                {
                    foreach (var folder in config.ScanDirectories)
                    {
                        if (!string.IsNullOrWhiteSpace(folder) && !_scanFolderList.Contains(folder))
                        {
                            _scanFolderList.Add(folder);
                        }
                    }
                    // 手動分頁如果是單一資料夾，預設先帶第一個目錄進去
                    TxtScanPathManual.Text = config.ScanDirectories[0];
                }

                // 🎯 監聽多目錄列表選取異動，當使用者在自動分頁點擊不同目錄時，手動分頁的預設路徑跟著走！
                LstTargetFolders.SelectionChanged += (s, e) =>
                {
                    if (LstTargetFolders.SelectedItem is string selectedPath)
                    {
                        TxtScanPathManual.Text = selectedPath;
                    }
                };

                // 3. 解析並填入副檔名
                if (config.AllowedExtensions != null)
                {
                    foreach (var ext in config.AllowedExtensions)
                    {
                        _extList.Add(new ExtItem { Extension = ext.StartsWith(".") ? ext : "." + ext });
                    }
                }
                LstExtensions.ItemsSource = _extList;

                _isBindingReady = true;

                // 開機全自動初次裝填手動檔案列表清單
                RefreshManualFileList();
            }
        }

        /// <summary>
        /// 🎯【即時連動核心】：根據當前路徑與打勾的副檔名，全自動即時掃描目錄更新手動清單
        /// </summary>
        private void RefreshManualFileList()
        {
            if (!_isBindingReady) return;

            try
            {
                // 決定要抓哪一頁的路徑字串
                string activePath = "";
                if (TabScanMode.SelectedItem == TabManual)
                {
                    activePath = TxtScanPathManual.Text;
                }
                else
                {
                    // 🎯【多目錄調配】：如果是自動掃描頁面，手動清單優先抓取玩家點選高亮的那一條路徑；若沒選，就抓清單第一條
                    activePath = LstTargetFolders.SelectedItem is string sel ? sel : _scanFolderList.FirstOrDefault() ?? "";
                }

                activePath = activePath?.Trim() ?? "";

                // 收集目前被勾選的所有副檔名格式
                var activeExts = _extList.Where(item => item.IsSelected).Select(item => item.Extension).ToList();

                // 更新提示文字
                if (TxtExtsTip != null)
                {
                    TxtExtsTip.Text = activeExts.Count == 0 ? "⚠️ 未勾選任何格式" : string.Join(", ", activeExts);
                }

                if (string.IsNullOrEmpty(activePath) || !Directory.Exists(activePath) || activeExts.Count == 0)
                {
                    LstManualFiles.ItemsSource = null;
                    return;
                }

                // 實體從該資料夾抓取符合的檔案 (不遞迴子目錄，方便精準手動選取)
                var fileItems = new List<ManualFileItem>();
                var allFiles = Directory.GetFiles(activePath, "*.*", SearchOption.TopDirectoryOnly);

                foreach (var file in allFiles)
                {
                    string ext = Path.GetExtension(file);
                    if (activeExts.Contains(ext, StringComparer.OrdinalIgnoreCase))
                    {
                        fileItems.Add(new ManualFileItem
                        {
                            FileName = Path.GetFileName(file),
                            FullPath = file
                        });
                    }
                }

                // 重新綁定給手動清單控制項
                LstManualFiles.ItemsSource = fileItems;
            }
            catch
            {
                if (LstManualFiles != null) LstManualFiles.ItemsSource = null;
            }
        }

        // 當手動分頁的文字框路徑改變時，依然保持即時刷新連動
        private void TxtScanPath_TextChanged(object sender, TextChangedEventArgs e)
        {
            RefreshManualFileList();
        }

        // 當副檔名被勾選或取消時，觸發即時連動刷新
        private void CheckBoxExt_Click(object sender, RoutedEventArgs e)
        {
            RefreshManualFileList();
        }

        // ➕ 🎯【全新加入】：「＋」按鈕點擊，開啟資料夾瀏覽並加入列表
        private void BtnAddFolder_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "請選擇欲加入掃描列表的遊戲 ROM 目錄",
                ShowNewFolderButton = false
            };

            // 如果列表已經有路徑，預設幫他開啟最後一個路徑，省去從頭翻找的麻煩
            if (_scanFolderList.Count > 0 && Directory.Exists(_scanFolderList.Last()))
            {
                dialog.SelectedPath = _scanFolderList.Last();
            }

            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                string selectedPath = dialog.SelectedPath.Trim();

                // 鐵壁防呆：不准重複加入
                if (_scanFolderList.Contains(selectedPath))
                {
                    MessageBox.Show("該目錄路徑已經存在於下方的掃描清單中！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // 物理進表，畫面即時同步
                _scanFolderList.Add(selectedPath);

                // 全自動幫他高亮點選最新加入的這一行
                LstTargetFolders.SelectedItem = selectedPath;
                RefreshManualFileList();
            }
        }

        // ➖ 🎯【全新加入】：「－」按鈕點擊，將選中目錄從列表抹除
        private void BtnRemoveFolder_Click(object sender, RoutedEventArgs e)
        {
            if (LstTargetFolders.SelectedItem is string selectedPath)
            {
                _scanFolderList.Remove(selectedPath);
                RefreshManualFileList();
            }
            else
            {
                MessageBox.Show("請先在左側列表中點選您想要移出的目錄路徑！", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        // 手動分頁專用的舊瀏覽按鈕（保持原樣，僅微調名稱防止報錯）
        private void BtnBrowseManual_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog();
            if (!string.IsNullOrEmpty(TxtScanPathManual.Text) && Directory.Exists(TxtScanPathManual.Text))
            {
                dialog.InitialDirectory = TxtScanPathManual.Text;
            }
            if (dialog.ShowDialog() == true)
            {
                TxtScanPathManual.Text = dialog.FolderName;
                RefreshManualFileList();
            }
        }

        private void BtnConfirm_Click(object sender, RoutedEventArgs e)
        {
            bool isManual = TabScanMode.SelectedItem == TabManual;
            Emulator emu = isManual ? (CboEmulatorManual.SelectedItem as Emulator)! : (CboEmulator.SelectedItem as Emulator)!;
            Emulator? emu_arcade = CboEmulatorArcade.SelectedItem as Emulator;

            // 檢查是否為「大型電玩」分頁
            bool isArcade = TabArcade.IsSelected;

            if (isArcade)
            {
                if (emu_arcade == null)
                {
                    MessageBox.Show("請指派一個執行模擬器核心！", "系統提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                IsMergeType = (RadMerge.IsChecked == true);
                IsChdMergeType = (RadChdMerge.IsChecked == true);
                IsAutoGroupEnabled = (ChkAutoGroup.IsChecked == true); // 🎯 傳出勾選狀態

                SelectedEmulator = emu_arcade;
            }
            else
            {
                if (emu == null)
                {
                    MessageBox.Show("請指派一個執行模擬器核心！", "系統提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // 🎯【多目錄驗證防線】：根據分頁採取不同的路徑安全檢查
                if (!isManual)
                {
                    if (_scanFolderList.Count == 0)
                    {
                        MessageBox.Show("掃描目錄列表不能為空！請至少按【＋】加入一個目標目錄。", "系統提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }
                else
                {
                    string manualPath = TxtScanPathManual.Text.Trim();
                    if (string.IsNullOrWhiteSpace(manualPath) || !Directory.Exists(manualPath))
                    {
                        MessageBox.Show("請確認手動選擇的目錄路徑是否有效且實體存在！", "系統提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }

                var activeExts = _extList.Where(item => item.IsSelected).Select(item => item.Extension).ToList();
                if (activeExts.Count == 0)
                {
                    MessageBox.Show("請至少在自動掃描頁勾選一種副檔名格式！", "系統提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // 🎯【手動分頁專用防線】
                if (isManual)
                {
                    if (LstManualFiles.SelectedItems == null || LstManualFiles.SelectedItems.Count == 0)
                    {
                        MessageBox.Show("您選擇了手動增加模式，請在檔案列表中至少點選一款遊戲！", "系統提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }

                    var pathList = new List<string>();
                    foreach (var item in LstManualFiles.SelectedItems)
                    {
                        if (item is ManualFileItem fileItem) pathList.Add(fileItem.FullPath);
                    }

                    IsManualMode = true;
                    SelectedManualRomPaths = pathList;

                    // 手動模式回傳單一路徑
                    TargetScanDirectory = TxtScanPathManual.Text.Trim();
                    TargetScanDirectories = new List<string> { TargetScanDirectory };
                }
                else
                {
                    IsManualMode = false;

                    // 🎯【多目錄最終打包】：把 LstBox 內存下的所有目錄通通搜集回傳給主視窗
                    TargetScanDirectories = _scanFolderList.ToList();
                    TargetScanDirectory = _scanFolderList[0]; // 貼心相容舊版：第一條路徑釘給 TargetScanDirectory
                }

                // 賦值通用變數
                SelectedEmulator = emu;
                FilteredExtensions = activeExts;
            }
            DialogResult = true;
            Close();
        }
        // 輔助搜尋方法
    }
}