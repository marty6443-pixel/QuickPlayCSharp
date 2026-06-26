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
    }
}