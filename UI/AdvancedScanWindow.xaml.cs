using QuickPlayCSharp.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using static QuickPlayCSharp.UI.MainWindow;

namespace QuickPlayCSharp.UI
{
    public partial class AdvancedScanWindow : Window
    {
        // 定義供外部讀取的最終配置成果
        public Emulator SelectedEmulator { get; private set; } = null!;
        public string TargetScanDirectory { get; private set; } = string.Empty;
        public List<string> FilteredExtensions { get; private set; } = new List<string>();

        // 輔助用的 Class，用來把副檔名包成有勾選狀態的物件
        public class ExtItem
        {
            public string Extension { get; set; } = string.Empty;
            public bool IsSelected { get; set; } = true; // 預設全部勾選
        }

        private List<ExtItem> _extList = new List<ExtItem>();

        public AdvancedScanWindow(CustomPlatformConfig config)
        {
            InitializeComponent();

            // 1. 填入模擬器
            CboEmulator.ItemsSource = config.Emulators;
            if (config.Emulators != null && config.Emulators.Count > 0)
                CboEmulator.SelectedIndex = 0;

            // 2. 填入預設路徑 (如果配置有多個資料夾，預設抓第一個，若為空則空白)
            if (config.ScanDirectories != null && config.ScanDirectories.Count > 0)
                TxtScanPath.Text = config.ScanDirectories[0];

            // 3. 解析並填入所有支援的副檔名
            if (config.AllowedExtensions != null)
            {
                foreach (var ext in config.AllowedExtensions)
                {
                    _extList.Add(new ExtItem { Extension = ext.StartsWith(".") ? ext : "." + ext });
                }
            }
            LstExtensions.ItemsSource = _extList;
        }

        // 資料夾瀏覽按鈕
        private void BtnBrowse_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog();
            if (!string.IsNullOrEmpty(TxtScanPath.Text) && System.IO.Directory.Exists(TxtScanPath.Text))
            {
                dialog.InitialDirectory = TxtScanPath.Text;
            }
            if (dialog.ShowDialog() == true)
            {
                TxtScanPath.Text = dialog.FolderName;
            }
        }

        // 點擊確認，將玩家修改的值鎖定並回傳
        private void BtnConfirm_Click(object sender, RoutedEventArgs e)
        {
            if (CboEmulator.SelectedItem is not Emulator emu)
            {
                MessageBox.Show("請指派一個執行模擬器核心！", "系統提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (string.IsNullOrWhiteSpace(TxtScanPath.Text) || !System.IO.Directory.Exists(TxtScanPath.Text.Trim()))
            {
                MessageBox.Show("請確認選擇的路徑是否有效且實體存在！", "系統提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 收集只被使用者打勾的副檔名
            var activeExts = _extList.Where(item => item.IsSelected).Select(item => item.Extension).ToList();
            if (activeExts.Count == 0)
            {
                MessageBox.Show("請至少勾選一種副檔名格式，否則將掃描不到任何遊戲！", "系統提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 賦值給公用變數
            SelectedEmulator = emu;
            TargetScanDirectory = TxtScanPath.Text.Trim();
            FilteredExtensions = activeExts;

            DialogResult = true;
            Close();
        }
    }
}