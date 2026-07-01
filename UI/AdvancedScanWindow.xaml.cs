using QuickPlayCSharp.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using static QuickPlayCSharp.UI.MainWindow;

namespace QuickPlayCSharp.UI
{
    public partial class AdvancedScanWindow : Window
    {
        // 供主視窗讀取的公用引數成果
        public Emulator SelectedEmulator { get; private set; } = null!;
        public string TargetScanDirectory { get; private set; } = string.Empty;
        public List<string> FilteredExtensions { get; private set; } = new List<string>();

        // 🎯 新增：是否為手動模式，以及手動選取到的複選檔案完整絕對路徑清難
        public bool IsManualMode { get; private set; } = false;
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

        public AdvancedScanWindow(CustomPlatformConfig config)
        {
            InitializeComponent();

            // 1. 填入模擬器資料源 (兩邊同步綁定)
            CboEmulator.ItemsSource = config.Emulators;
            CboEmulatorManual.ItemsSource = config.Emulators;
            if (config.Emulators != null && config.Emulators.Count > 0)
            {
                CboEmulator.SelectedIndex = 0;
                CboEmulatorManual.SelectedIndex = 0;
            }

            // 2. 填入預設路徑 (兩邊同步綁定)
            if (config.ScanDirectories != null && config.ScanDirectories.Count > 0)
            {
                TxtScanPath.Text = config.ScanDirectories[0];
                TxtScanPathManual.Text = config.ScanDirectories[0];
            }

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

        /// <summary>
        /// 🎯【即時連動核心】：根據當前路徑與打勾的副檔名，全自動即時掃描目錄更新手動清單
        /// </summary>
        private void RefreshManualFileList()
        {
            if (!_isBindingReady) return;

            try
            {
                // 決定要抓哪一頁的路徑字串
                string activePath = TabScanMode.SelectedItem == TabManual ? TxtScanPathManual.Text : TxtScanPath.Text;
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

        // 當文字框路徑改變時，觸發即時連動刷新
        private void TxtScanPath_TextChanged(object sender, TextChangedEventArgs e)
        {
            // 當其中一邊手改時，同步把數值倒給另一邊，保持同步
            if (sender == TxtScanPath && TxtScanPathManual != null) TxtScanPathManual.Text = TxtScanPath.Text;
            if (sender == TxtScanPathManual && TxtScanPath != null) TxtScanPath.Text = TxtScanPathManual.Text;

            RefreshManualFileList();
        }

        // 當副檔名被勾選或取消時，觸發即時連動刷新
        private void CheckBoxExt_Click(object sender, RoutedEventArgs e)
        {
            RefreshManualFileList();
        }

        private void BtnBrowse_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog();
            if (!string.IsNullOrEmpty(TxtScanPath.Text) && Directory.Exists(TxtScanPath.Text))
            {
                dialog.InitialDirectory = TxtScanPath.Text;
            }
            if (dialog.ShowDialog() == true)
            {
                TxtScanPath.Text = dialog.FolderName;
            }
        }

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
            }
        }

        private void BtnConfirm_Click(object sender, RoutedEventArgs e)
        {
            // 判斷目前究竟停留在哪一個分頁
            bool isManual = TabScanMode.SelectedItem == TabManual;
            Emulator emu = isManual ? (CboEmulatorManual.SelectedItem as Emulator)! : (CboEmulator.SelectedItem as Emulator)!;
            string pathStr = isManual ? TxtScanPathManual.Text.Trim() : TxtScanPath.Text.Trim();

            if (emu == null)
            {
                MessageBox.Show("請指派一個執行模擬器核心！", "系統提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (string.IsNullOrWhiteSpace(pathStr) || !Directory.Exists(pathStr))
            {
                MessageBox.Show("請確認選擇的路徑是否有效且實體存在！", "系統提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var activeExts = _extList.Where(item => item.IsSelected).Select(item => item.Extension).ToList();
            if (activeExts.Count == 0)
            {
                MessageBox.Show("請至少在自動掃描頁勾選一種副檔名格式！", "系統提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 🎯【手動分頁專用防線】：如果是手動模式，必須確認使用者真的有在清單內挑選檔案！
            if (isManual)
            {
                if (LstManualFiles.SelectedItems == null || LstManualFiles.SelectedItems.Count == 0)
                {
                    MessageBox.Show("您選擇了手動增加模式，請在檔案列表中至少點選一款遊戲！", "系統提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // 收集所有選中列的完整實體路徑
                var pathList = new List<string>();
                foreach (var item in LstManualFiles.SelectedItems)
                {
                    if (item is ManualFileItem fileItem) pathList.Add(fileItem.FullPath);
                }

                IsManualMode = true;
                SelectedManualRomPaths = pathList;
            }
            else
            {
                IsManualMode = false;
            }

            // 賦值通用變數，讓主視窗相容舊格式
            SelectedEmulator = emu;
            TargetScanDirectory = pathStr;
            FilteredExtensions = activeExts;

            DialogResult = true;
            Close();
        }
    }
}