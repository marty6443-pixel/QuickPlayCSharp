using System;
using System.Collections.Generic;
using System.IO;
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
        public List<string> ParsedDirectories { get; private set; } = new List<string>();
        public List<string> ParsedExtensions { get; private set; } = new List<string>();
        public bool IsDeleted { get; private set; } = false;

        // 🎯 這裡改存「純檔名」（例如 series.ico），方便儲存與跨電腦讀取
        public string SelectedPlatformIcon { get; private set; } = "series.ico";

        public AddPlatformWindow(CustomPlatformConfig? existingConfig = null)
        {
            InitializeComponent();

            // 🌟 1. 自動偵測程式根目錄下的 icons 資料夾並撈取所有 .ico 檔案
            string iconsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "icons");
            var iconFiles = new List<string>();

            if (Directory.Exists(iconsDir))
            {
                // 撈出所有 .ico 檔案，並只取「檔案名稱」（如 standard.ico）
                iconFiles = Directory.GetFiles(iconsDir, "*.ico")
                                     .Select(Path.GetFileName)
                                     .Where(f => f != null)
                                     .Cast<string>()
                                     .ToList();
            }

            // 防呆：如果資料夾是空的或不存在，至少塞入幾顆預設的核心圖示，確保不會空白
            if (iconFiles.Count == 0)
            {
                iconFiles.AddRange(new[] { "series.ico", "613.ico", "502.ico", "44.ico", "arcade.ico", "console.ico", "handheld.ico", "pc.ico" });
            }

            CboPlatformIcon.ItemsSource = iconFiles;

            // 🌟 2. 模式判定（修改 or 新增）
            if (existingConfig != null)
            {
                this.Title = "✏️ 修改自訂平台配置";
                TxtPlatformName.Text = existingConfig.PlatformName;
                TxtPlatformName.IsReadOnly = true;
                TxtDirectories.Text = string.Join(";", existingConfig.ScanDirectories);
                TxtExtensions.Text = string.Join(";", existingConfig.AllowedExtensions);

                // 回填舊有的 Icon 檔名（去掉原本可能帶有的路徑字串，只留純檔名）
                string savedIcon = Path.GetFileName(existingConfig.PlatformIcon);
                SelectedPlatformIcon = string.IsNullOrEmpty(savedIcon) ? "series.ico" : savedIcon;

                // 讓 ComboBox 選中它
                CboPlatformIcon.SelectedItem = SelectedPlatformIcon;

                foreach (ComboBoxItem item in CboCategory.Items)
                {
                    if (item.Content.ToString() == existingConfig.Category)
                    {
                        CboCategory.SelectedItem = item;
                        break;
                    }
                }

                if (this.FindName("BtnDelete") is Button btnDelete)
                {
                    btnDelete.Visibility = Visibility.Visible;
                }
            }
            else
            {
                // 新增平台時，如果選單裡有 series.ico 就預設選它，沒有就選第一個
                if (iconFiles.Contains("series.ico"))
                    CboPlatformIcon.SelectedItem = "series.ico";
                else
                    CboPlatformIcon.SelectedIndex = 0;
            }

            UpdateIconPreview();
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

            // 🎯 核心傳出：傳出選中的「純檔名」
            SelectedPlatformIcon = CboPlatformIcon.SelectedItem?.ToString() ?? "series.ico";

            ParsedDirectories = TxtDirectories.Text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                                                  .Select(d => d.Trim())
                                                  .Where(d => Directory.Exists(d))
                                                  .ToList();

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

        private void BtnDelete_Click(object sender, RoutedEventArgs e)
        {
            var result = MessageBox.Show("您確定要澈底刪除此平台嗎？\n此操作將移除配置且無法復原！", "確認刪除", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (result == MessageBoxResult.Yes)
            {
                IsDeleted = true;
                this.DialogResult = true;
                this.Close();
            }
        }

        private void CboPlatformIcon_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateIconPreview();
        }

        private void UpdateIconPreview()
        {
            if (ImgIconPreview == null || CboPlatformIcon == null) return;
            try
            {
                string? fileName = CboPlatformIcon.SelectedItem?.ToString();
                if (!string.IsNullOrEmpty(fileName))
                {
                    // 💡 直接讀取執行檔目錄下 icons 資料夾內對應的實體圖片
                    string localPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "icons", fileName);
                    if (File.Exists(localPath))
                    {
                        ImgIconPreview.Source = new System.Windows.Media.Imaging.BitmapImage(new Uri(localPath));
                        return;
                    }
                }
                // 兜底
                ImgIconPreview.Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/UI/icons/series.ico"));
            }
            catch { }
        }
    }
}