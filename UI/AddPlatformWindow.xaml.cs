using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using static QuickPlayCSharp.UI.MainWindow;

namespace QuickPlayCSharp.UI
{
    public partial class AddPlatformWindow : Window
    {
        public string SelectedCategory { get; private set; } = string.Empty;
        public string PlatformName { get; private set; } = string.Empty;

        // 傳回切換好的多路徑與多副檔名清單
        public List<string> ParsedDirectories { get; private set; } = new List<string>();
        public List<string> ParsedExtensions { get; private set; } = new List<string>();

        // 🎯【核心新增】：用來告訴 MainWindow 使用者是否按下了刪除按鈕
        public bool IsDeleted { get; private set; } = false;
        // ⭕ 支援「修改平台模式」的建構函式
        public AddPlatformWindow(CustomPlatformConfig? existingConfig = null)
        {
            InitializeComponent();

            if (existingConfig != null)
            {
                this.Title = "✏️ 修改自訂平台配置";
                TxtPlatformName.Text = existingConfig.PlatformName;
                TxtPlatformName.IsReadOnly = true; // 平台代號通常不建議修改，避免關聯錯亂
                TxtDirectories.Text = string.Join(";", existingConfig.ScanDirectories);
                TxtExtensions.Text = string.Join(";", existingConfig.AllowedExtensions);

                // 選定原本的大類
                foreach (ComboBoxItem item in CboCategory.Items)
                {
                    if (item.Content.ToString() == existingConfig.Category)
                    {
                        CboCategory.SelectedItem = item;
                        break;
                    }
                }
                // 🔥【關鍵現身防線】：只要傳入的 existingConfig 不是 null（代表是修改模式）
                // 就在後台強行把 XAML 裡的 BtnDelete 按鈕顯示出來！
                if (this.FindName("BtnDelete") is Button btnDelete)
                {
                    btnDelete.Visibility = Visibility.Visible;
                }
            }
        }

        private void BtnOk_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(TxtPlatformName.Text))
            {
                MessageBox.Show("請輸入平台名稱！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SelectedCategory = (CboCategory.SelectedItem as ComboBoxItem)?.Content.ToString() ?? "家用主機";
            PlatformName = TxtPlatformName.Text.Trim();

            // ⭕ 核心解析：利用分號拆分多個資料夾路徑，並排除空白行
            ParsedDirectories = TxtDirectories.Text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                                                  .Select(d => d.Trim())
                                                  .Where(d => System.IO.Directory.Exists(d)) // 防呆：只保留實體存在的資料夾
                                                  .ToList();

            // ⭕ 核心解析：拆分多個副檔名，並確保開頭都有帶「點 .」且一律小寫
            ParsedExtensions = TxtExtensions.Text.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries)
                                                 .Select(ext => ext.Trim().ToLower())
                                                 .Select(ext => ext.StartsWith(".") ? ext : "." + ext)
                                                 .ToList();

            if (ParsedDirectories.Count == 0)
            {
                MessageBox.Show("請至少輸入一個真實存在的掃描資料夾路徑喔！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            this.DialogResult = true;
            this.Close();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            this.DialogResult = false;
            this.Close();
        }
        // 🗑️ 刪除按鈕點擊事件：不自己存檔，只做確認與標記
        // ⭕ 修正後的點擊「刪除此平台」事件
        private void BtnDelete_Click(object sender, RoutedEventArgs e)
        {
            // 💡 修正點：將原本誤寫的 MessageBox.Box 改為標準的 MessageBox.Show
            var result = MessageBox.Show(
                "您確定要澈底刪除此平台嗎？\n此操作將移除配置且無法復原！",
                "確認刪除",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result == MessageBoxResult.Yes)
            {
                IsDeleted = true;           // 1. 成功標記為刪除狀態
                this.DialogResult = true;   // 2. 讓 ShowDialog() 回傳 true，觸發主視窗更新
                this.Close();               // 3. 關閉視窗
            }
        }
    }
}