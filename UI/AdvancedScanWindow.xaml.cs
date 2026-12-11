using QuickPlayCSharp.Core;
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
    /// <summary>一次 Softlist 批次掃描共用的使用者選項；各第四層仍使用自己的路徑與模擬器參數。</summary>
    public sealed class AdvancedScanBatchOptions
    {
        public Guid EmulatorId { get; set; }
        public int RomScanMode { get; set; }
        public bool IsChdMergeType { get; set; }
        public bool IsQuickMode { get; set; }
        public int AutoGroupMode { get; set; }
        public bool ImportPlatformBasicData { get; set; }
        public bool FilterRegionNameFromGameTitle { get; set; }
    }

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
        public bool IsMergeType { get; private set; } = false; // 相容舊呼叫：Merge only
        public int RomScanMode { get; private set; } = 0; // 0=Merge、1=Non-Merge、2=Mix
        public bool IsQuickMode => ChkQuickMode?.IsChecked == true;
        public bool IncludeMissingRoms => IsRaineScan && ChkIncludeMissingRoms?.IsChecked == true;
        public bool IsRaineScan { get; private set; } = false;
        public bool IsFBNeoScan { get; private set; } = false;
        public bool IsChdMergeType { get; private set; } = false;
        // 🎯 是否為手動模式，以及手動選取到的複選檔案完整絕對路徑清單
        public bool IsManualMode { get; private set; } = false;
        // 在類別內增加屬性
        public int AutoGroupMode { get; private set; } = 0; // 0=MAME代號、1=平台基本資料、2=不群組
        public bool ImportPlatformBasicData => ChkImportPlatformBasicData?.IsChecked == true;
        public bool FilterRegionNameFromGameTitle => ChkFilterRegionName?.IsChecked == true;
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
        private readonly bool _disableConfirmAdd;

        // 🎯【核心大改裝】：宣告一個動態同步的字串集合，專門與 XAML 的 LstTargetFolders 物理連動
        private ObservableCollection<string> _scanFolderList = new ObservableCollection<string>();

        public AdvancedScanWindow(CustomPlatformConfig config) : this(config, disableConfirmAdd: false)
        {
        }

        // Softlist 分析流程目前只借用 ROM 掃描設定視窗；此模式下暫不允許確定新增。
        public AdvancedScanWindow(CustomPlatformConfig config, AdvancedScanBatchOptions batchOptions)
            : this(config, disableConfirmAdd: false)
        {
            if (batchOptions == null) throw new ArgumentNullException(nameof(batchOptions));

            // 批次掃描每次處理的是第四層平台；其地區模擬器在建立時會產生新的 GUID，
            // 因此不能拿 Softlist Root 的 EmulatorId 到第四層平台尋找。
            // 優先採用第四層平台自己的 DefaultEmulatorId，其次 NTSC-U，最後才取第一個可用設定。
            var platformEmulators = (config.Emulators ?? new List<Emulator>())
                .Where(e => e != null)
                .ToList();

            Emulator? selected = null;
            if (!string.IsNullOrWhiteSpace(config.DefaultEmulatorId))
            {
                selected = platformEmulators.FirstOrDefault(e =>
                    string.Equals(e.Id.ToString(), config.DefaultEmulatorId, StringComparison.OrdinalIgnoreCase));
            }

            selected ??= platformEmulators.FirstOrDefault(e =>
                string.Equals(e.SoftlistCompatibility, "NTSC-U", StringComparison.OrdinalIgnoreCase));
            selected ??= platformEmulators.FirstOrDefault();

            if (selected == null)
                throw new InvalidOperationException(string.Format(LocalizationManager.GetString("AdvancedScanPlatformNoEmulator"), config.PlatformName));

            SelectedEmulator = selected;
            if (CboEmulatorArcade != null)
                CboEmulatorArcade.SelectedItem = selected;
            RomScanMode = batchOptions.RomScanMode;
            IsMergeType = RomScanMode == 0;
            IsChdMergeType = batchOptions.IsChdMergeType;
            AutoGroupMode = batchOptions.AutoGroupMode;
            ChkQuickMode.IsChecked = batchOptions.IsQuickMode;
            ChkImportPlatformBasicData.IsChecked = batchOptions.ImportPlatformBasicData;
            ChkFilterRegionName.IsChecked = batchOptions.FilterRegionNameFromGameTitle;
            FilteredExtensions = (config.AllowedExtensions ?? new List<string>()).ToList();
            TargetScanDirectories = (config.ScanDirectories ?? new List<string>()).ToList();
            TargetScanDirectory = TargetScanDirectories.FirstOrDefault() ?? string.Empty;
        }

        public AdvancedScanBatchOptions CreateBatchOptions()
        {
            if (SelectedEmulator == null)
                throw new InvalidOperationException(LocalizationManager.GetString("AdvancedScanNoCoreSelected"));

            return new AdvancedScanBatchOptions
            {
                EmulatorId = SelectedEmulator.Id,
                RomScanMode = RomScanMode,
                IsChdMergeType = IsChdMergeType,
                IsQuickMode = IsQuickMode,
                AutoGroupMode = AutoGroupMode,
                ImportPlatformBasicData = ImportPlatformBasicData,
                FilterRegionNameFromGameTitle = FilterRegionNameFromGameTitle
            };
        }

        public AdvancedScanWindow(CustomPlatformConfig config, bool disableConfirmAdd)
        {
            InitializeComponent();
            _disableConfirmAdd = disableConfirmAdd;
            if (_disableConfirmAdd)
            {
                BtnConfirm.IsEnabled = false;
                BtnConfirm.IsDefault = false;
            }

            string category = config.Category ?? string.Empty;
            string platName = config.PlatformName ?? string.Empty;
            TxtCurrentPlatform.Text = string.Format(LocalizationManager.GetString("CurrentPlatformLabel"), platName);

            // 🎯【全方位大型電玩與 Softlist 判定】：只要是大類叫大型電玩、或者平台名稱結尾是 -SL、或者是 Softlist 容器、或是具備裝置 XML 路徑的，一律走大型電玩/Softlist 共用介面！
            string scannerType = (config.ScannerType ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(scannerType) &&
                string.Equals((config.PlatformRole ?? string.Empty).Trim(), "RaineRoot", StringComparison.OrdinalIgnoreCase))
            {
                scannerType = "Raine";
            }
            if (string.IsNullOrWhiteSpace(scannerType) &&
                string.Equals((config.PlatformRole ?? string.Empty).Trim(), "FBNeoRoot", StringComparison.OrdinalIgnoreCase))
            {
                scannerType = "FBNeo";
            }
            bool isGeneralPlatform =
                scannerType.Equals("General", StringComparison.OrdinalIgnoreCase) ||
                string.Equals((config.PlatformRole ?? string.Empty).Trim(), "General", StringComparison.OrdinalIgnoreCase);

            // General 是明確的平台模組，必須優先於分類、Softlist 舊資料欄位等推斷。
            // 即使 General 平台位於「大型電玩」分類，或殘留 DeviceXmlPath，
            // 仍應使用一般平台的 Auto Scan / Manual Scan 介面。
            bool isSoftlistPlatform = !isGeneralPlatform &&
                SoftlistPlatformResolver.Resolve(config).IsSoftlist;

            bool isRaineScanner = scannerType.Equals("Raine", StringComparison.OrdinalIgnoreCase);
            bool isFBNeoScanner = scannerType.Equals("FBNeo", StringComparison.OrdinalIgnoreCase);
            IsRaineScan = isRaineScanner;
            IsFBNeoScan = isFBNeoScanner;
            bool isArcadeScanner =
                scannerType.Equals("MAME", StringComparison.OrdinalIgnoreCase) ||
                scannerType.Equals("HBMAME", StringComparison.OrdinalIgnoreCase) ||
                scannerType.Equals("Softlist", StringComparison.OrdinalIgnoreCase) ||
                isRaineScanner ||
                isFBNeoScanner;

            // 舊設定檔可能沒有 ScannerType，透過既有 Softlist 辨識結果保留相容性。
            bool isLegacyArcadeScanner =
                !isGeneralPlatform &&
                string.IsNullOrWhiteSpace(scannerType) &&
                category.Equals("大型電玩", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(config.PlatformRole, "General", StringComparison.OrdinalIgnoreCase);

            bool isArcade = !isGeneralPlatform &&
                (isArcadeScanner || isSoftlistPlatform || isLegacyArcadeScanner);

            if (isArcade)
            {
                // 如果是大型電玩或 Softlist/第四層：只顯示大型電玩/Softlist 共用分頁
                TabAutoScan.Visibility = Visibility.Collapsed;
                TabManual.Visibility = Visibility.Collapsed;
                TabArcade.Visibility = Visibility.Visible;

                // 強制切換過去
                TabArcade.IsSelected = true;

                // 🌟 動態標題切換
                if (isSoftlistPlatform)
                {
                    TabArcade.Header = LocalizationManager.GetString("ASW_TabSoftlistScan");
                }
                else if (isRaineScanner)
                {
                    TabArcade.Header = LocalizationManager.GetString("ASW_TabRaineScan");
                }
                else if (isFBNeoScanner)
                {
                    TabArcade.Header = LocalizationManager.GetString("ASW_TabFBNeoScan");
                }
                else
                {
                    TabArcade.Header = LocalizationManager.GetString("ASW_TabArcade");
                }

                // Raine / FBNeo 僅掃描 ZIP，隱藏 CHD 設定；「缺檔仍列入」只屬於 Raine。
                PanelIncludeMissingRoms.Visibility = isRaineScanner ? Visibility.Visible : Visibility.Collapsed;
                if (isRaineScanner || isFBNeoScanner)
                {
                    PanelChdPath.Visibility = Visibility.Collapsed;
                    PanelChdExtension.Visibility = Visibility.Collapsed;
                    PanelChdMode.Visibility = Visibility.Collapsed;
                }
                if (isRaineScanner)
                {
                    TxtRomOrganizationLabel.Text = LocalizationManager.GetString("ASW_RomOrganizationRaine");
                    RadGroupByMameName.Content = LocalizationManager.GetString("ASW_GroupByRaineName");
                }
                else if (isFBNeoScanner)
                {
                    RadGroupByMameName.Content = LocalizationManager.GetString("ASW_GroupByFBNeoName");
                }

                // 1. 設定模擬器選單
                CboEmulatorArcade.ItemsSource = config.Emulators;
                CboEmulatorArcade.SelectedIndex = 0;

                // 將設定檔的路徑匯入全域變數
                ArcadeRomDirectories = config.ScanDirectories ?? new List<string>();
                ArcadeChdDirectories = config.ChdDirectories ?? new List<string>();
                if (isRaineScanner || isFBNeoScanner)
                    ArcadeChdDirectories = new List<string>();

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

                if (isRaineScanner || isFBNeoScanner)
                {
                    TxtChdPathDisplay.Text = string.Empty;
                    TxtChdExtDisplay.Text = string.Empty;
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

                // 手動增加頁面的「副檔名過濾」直接顯示平台定義的全部副檔名。
                // 這裡必須在 _extList 載入完成後立即更新，否則第一次開啟視窗時會是空白。
                UpdateManualExtensionTip();

                // 手動模式：使用 ListBox 顯示目前已加入的檔案。
                // SelectionMode=Extended 由 XAML 提供 Ctrl 隨機多選、Shift 範圍選取及 Ctrl+A。
                TxtManualSelectedFiles.ItemsSource = SelectedManualRomPaths;
                RefreshManualSelectedFilesText();
            }
        }

        /// <summary>
        /// 更新手動增加 ROM 清單。
        /// ListBox 本身負責單選/多選，真正的資料來源仍是 SelectedManualRomPaths。
        /// </summary>
        private void RefreshManualSelectedFilesText()
        {
            if (TxtManualSelectedFiles == null)
                return;

            // SelectedManualRomPaths 是一般 List，不會自動通知 ListBox。
            // 每次增加/移除後重新整理目前的 CollectionView 即可。
            TxtManualSelectedFiles.Items.Refresh();
        }

        private void UpdateManualExtensionTip()
        {
            if (TxtExtsTip == null)
                return;

            // 顯示平台目前「定義」的全部副檔名，與勾選狀態無關。
            // 例如：.nsp; .xci
            // 勾選狀態只用於「增加」時的檔案對話框 Filter。
            var allDefinedExts = _extList
                .Select(item => item.Extension?.Trim() ?? string.Empty)
                .Where(ext => !string.IsNullOrWhiteSpace(ext))
                .Select(ext => ext.StartsWith(".") ? ext : "." + ext)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            TxtExtsTip.Text = allDefinedExts.Count == 0
                ? string.Empty
                : string.Join("; ", allDefinedExts);
        }

        private void TxtScanPath_TextChanged(object sender, TextChangedEventArgs e)
        {
            UpdateManualExtensionTip();
        }

        private void CheckBoxExt_Click(object sender, RoutedEventArgs e)
        {
            UpdateManualExtensionTip();
        }

        /// <summary>
        /// 「增加」：依目前勾選的副檔名開啟檔案選擇器。
        /// 可連續按很多次，每次都累積到既有清單；重複檔案直接略過。
        /// </summary>
        private void BtnAddManualFiles_Click(object sender, RoutedEventArgs e)
        {
            // 手動增加時：若有勾選格式，只顯示勾選的格式；
            // 若完全沒有勾選，則顯示平台所定義的全部格式。
            var selectedExts = _extList
                .Where(item => item.IsSelected)
                .Select(item => item.Extension?.Trim() ?? string.Empty)
                .Where(ext => !string.IsNullOrWhiteSpace(ext))
                .Select(ext => ext.StartsWith(".") ? ext : "." + ext)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var allDefinedExts = _extList
                .Select(item => item.Extension?.Trim() ?? string.Empty)
                .Where(ext => !string.IsNullOrWhiteSpace(ext))
                .Select(ext => ext.StartsWith(".") ? ext : "." + ext)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var activeExts = selectedExts.Count > 0 ? selectedExts : allDefinedExts;

            if (activeExts.Count == 0)
            {
                TopmostMessageBox.Show(
                    LocalizationManager.GetString("ASW_NoExtensionsDefined"),
                    LocalizationManager.GetString("ASW_SystemNotice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            // 每一種副檔名各自建立一個 Windows 檔案對話框 Filter。
            // 例如：ROM 檔案 (.nsp) (*.nsp) / ROM 檔案 (.xci) (*.xci)
            // 每一種副檔名各自建立 Filter。
            // 「.」是本專案約定的「無副檔名」：
            // OpenFileDialog 無法用可靠的 wildcard 只顯示無副檔名檔案，
            // 因此這一項使用 "*" 顯示檔案，再由 FileOk 嚴格驗證。
            var filterParts = activeExts
                .Select(ext =>
                {
                    ext = ext.Trim();

                    if (string.Equals(ext, ".", StringComparison.Ordinal))
                        return LocalizationManager.GetString("ASW_NoExtensionFilesFilter") + "|*";

                    return $"{LocalizationManager.GetString("ASW_RomFilesFilter")} ({ext})|*{ext}";
                })
                .ToList();

            var dialog = new System.Windows.Forms.OpenFileDialog
            {
                Title = LocalizationManager.GetString("ASW_SelectManualRomFiles"),
                Multiselect = true,
                CheckFileExists = true,
                CheckPathExists = true,
                RestoreDirectory = true,
                Filter = string.Join("|", filterParts)
            };

            // 「無副檔名」不能單靠 Windows Filter 判斷。
            // 使用者選取檔案後，再依目前 FilterIndex 做最後驗證。
            dialog.FileOk += (s, e) =>
            {
                int filterIndex = dialog.FilterIndex - 1;

                if (filterIndex < 0 || filterIndex >= activeExts.Count)
                    return;

                string selectedExt = activeExts[filterIndex].Trim();

                if (!string.Equals(selectedExt, ".", StringComparison.Ordinal))
                    return;

                foreach (string file in dialog.FileNames)
                {
                    if (!string.IsNullOrEmpty(Path.GetExtension(file)))
                    {
                        TopmostMessageBox.Show(
                            LocalizationManager.GetString("ASW_NoExtensionMismatchMessage"),
                            LocalizationManager.GetString("ASW_FileTypeMismatch"),
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);

                        e.Cancel = true;
                        return;
                    }
                }
            };

            string targetDirectory = TxtScanPathManual.Text?.Trim() ?? string.Empty;
            if (Directory.Exists(targetDirectory))
                dialog.InitialDirectory = targetDirectory;

            if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                return;

            var existing = new HashSet<string>(SelectedManualRomPaths, StringComparer.OrdinalIgnoreCase);
            int addedCount = 0;

            foreach (string file in dialog.FileNames)
            {
                if (!File.Exists(file))
                    continue;

                if (existing.Add(file))
                {
                    SelectedManualRomPaths.Add(file);
                    addedCount++;
                }
            }

            RefreshManualSelectedFilesText();

            if (addedCount == 0 && dialog.FileNames.Length > 0)
            {
                TopmostMessageBox.Show(
                    LocalizationManager.GetString("ASW_NoNewFilesAdded"),
                    LocalizationManager.GetString("ASW_ManualAddRom"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }

        /// <summary>
        /// 「移除」：移除 ListBox 目前選取的項目。
        /// 支援標準 WPF Extended Selection：
        ///   - 單擊：單選
        ///   - Ctrl + 單擊：隨機多選/取消選取
        ///   - Shift + 單擊：連續範圍選取
        ///   - Ctrl + A：全選
        /// </summary>
        private void BtnRemoveManualFiles_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedManualRomPaths.Count == 0 || TxtManualSelectedFiles == null)
                return;

            var selectedPaths = TxtManualSelectedFiles.SelectedItems
                .Cast<string>()
                .ToList();

            if (selectedPaths.Count == 0)
                return;

            // 記住第一個被選取項目的位置，移除後讓畫面停在合理的位置。
            int firstSelectedIndex = TxtManualSelectedFiles.SelectedItems
                .Cast<object>()
                .Select(item => TxtManualSelectedFiles.Items.IndexOf(item))
                .Where(index => index >= 0)
                .DefaultIfEmpty(0)
                .Min();

            // 由尾端往前刪除，避免 List 索引因移除而改變。
            var selectedSet = new HashSet<string>(selectedPaths, StringComparer.OrdinalIgnoreCase);
            for (int i = SelectedManualRomPaths.Count - 1; i >= 0; i--)
            {
                if (selectedSet.Contains(SelectedManualRomPaths[i]))
                    SelectedManualRomPaths.RemoveAt(i);
            }

            RefreshManualSelectedFilesText();

            if (SelectedManualRomPaths.Count > 0)
            {
                int targetIndex = Math.Min(firstSelectedIndex, SelectedManualRomPaths.Count - 1);
                TxtManualSelectedFiles.SelectedIndex = targetIndex;
                TxtManualSelectedFiles.ScrollIntoView(TxtManualSelectedFiles.SelectedItem);
                TxtManualSelectedFiles.Focus();
            }
        }

        // ➕ 🎯【全新加入】：「＋」按鈕點擊，開啟資料夾瀏覽並加入列表
        private void BtnAddFolder_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = LocalizationManager.GetString("ASW_SelectRomFolderToAdd"),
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
                    TopmostMessageBox.Show(LocalizationManager.GetString("ASW_FolderAlreadyExists"), LocalizationManager.GetString("ASW_Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // 物理進表，畫面即時同步
                _scanFolderList.Add(selectedPath);

                // 全自動幫他高亮點選最新加入的這一行
                LstTargetFolders.SelectedItem = selectedPath;
                UpdateManualExtensionTip();
            }
        }

        // ➖ 🎯【全新加入】：「－」按鈕點擊，將選中目錄從列表抹除
        private void BtnRemoveFolder_Click(object sender, RoutedEventArgs e)
        {
            if (LstTargetFolders.SelectedItem is string selectedPath)
            {
                _scanFolderList.Remove(selectedPath);
                UpdateManualExtensionTip();
            }
            else
            {
                TopmostMessageBox.Show(LocalizationManager.GetString("ASW_SelectFolderToRemove"), LocalizationManager.GetString("ASW_Notice"), MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        // 手動分頁專用的舊瀏覽按鈕（保持原樣，僅微調名稱防止報錯）
        private void BtnBrowseManual_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFolder(
                TxtScanPathManual.Text,
                LocalizationManager.GetString("ASW_SelectManualScanFolder"));

            if (selectedPath != null)
            {
                TxtScanPathManual.Text = selectedPath;
                UpdateManualExtensionTip();
            }
        }

        private void BtnConfirm_Click(object sender, RoutedEventArgs e)
        {
            if (_disableConfirmAdd)
                return;

            bool isManual = TabScanMode.SelectedItem == TabManual;
            Emulator emu = isManual ? (CboEmulatorManual.SelectedItem as Emulator)! : (CboEmulator.SelectedItem as Emulator)!;
            Emulator? emu_arcade = CboEmulatorArcade.SelectedItem as Emulator;

            // 檢查是否為「大型電玩」分頁
            bool isArcade = TabArcade.IsSelected;

            if (isArcade)
            {
                if (emu_arcade == null)
                {
                    TopmostMessageBox.Show(LocalizationManager.GetString("ASW_AssignEmulatorCore"), LocalizationManager.GetString("ASW_SystemNotice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                RomScanMode = RadMerge.IsChecked == true ? 0 : (RadNonMerge.IsChecked == true ? 1 : 2);
                IsMergeType = RomScanMode == 0;
                IsChdMergeType = !IsRaineScan && !IsFBNeoScan && (RadChdMerge.IsChecked == true);
                AutoGroupMode = RadGroupByPlatformBasicData.IsChecked == true ? 1 : (RadNoAutoGroup.IsChecked == true ? 2 : 0);

                SelectedEmulator = emu_arcade;
            }
            else
            {
                if (emu == null)
                {
                    TopmostMessageBox.Show(LocalizationManager.GetString("ASW_AssignEmulatorCore"), LocalizationManager.GetString("ASW_SystemNotice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // 🎯【多目錄驗證防線】：根據分頁採取不同的路徑安全檢查
                if (!isManual)
                {
                    if (_scanFolderList.Count == 0)
                    {
                        TopmostMessageBox.Show(LocalizationManager.GetString("ASW_TargetFolderListEmpty"), LocalizationManager.GetString("ASW_SystemNotice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }
                else
                {
                    string manualPath = TxtScanPathManual.Text.Trim();
                    if (string.IsNullOrWhiteSpace(manualPath) || !Directory.Exists(manualPath))
                    {
                        TopmostMessageBox.Show(LocalizationManager.GetString("ASW_InvalidManualFolder"), LocalizationManager.GetString("ASW_SystemNotice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }

                var activeExts = _extList.Where(item => item.IsSelected).Select(item => item.Extension).ToList();
                if (activeExts.Count == 0)
                {
                    TopmostMessageBox.Show(LocalizationManager.GetString("ASW_SelectAtLeastOneExtension"), LocalizationManager.GetString("ASW_SystemNotice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // 🎯【手動分頁專用防線】
                if (isManual)
                {
                    SelectedManualRomPaths = SelectedManualRomPaths
                        .Where(File.Exists)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    if (SelectedManualRomPaths.Count == 0)
                    {
                        TopmostMessageBox.Show(LocalizationManager.GetString("ASW_SelectAtLeastOneManualRom"), LocalizationManager.GetString("ASW_SystemNotice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }

                    IsManualMode = true;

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
    }
}