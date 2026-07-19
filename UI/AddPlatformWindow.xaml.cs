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
        public List<string> RomDirectories { get; set; } = new List<string>();
        public List<string> ChdDirectories { get; set; } = new List<string>();
        public List<string> RomExtensions { get; set; } = new List<string>();
        public List<string> ChdExtensions { get; set; } = new List<string>();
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
            CboPlatformIcon_Arcade.ItemsSource = iconFiles;

            // 🌟 2. 模式判定（修改 or 新增）
            if (existingConfig != null)
            {
                if (existingConfig.Category == "大型電玩")
                {
                    GeneralPlatform.SelectedIndex = 1; // 切換到大型電玩分頁

                    CboArcadeType.IsEnabled = false;
                    // 將資料載入到對應的欄位
                    TxtRomDir.Text = string.Join(";", existingConfig.ScanDirectories);
                    TxtChdDir.Text = string.Join(";", existingConfig.ChdDirectories);

                    // 嘗試設定下拉選單
                    var arcadeTypeItem = CboArcadeType.Items.Cast<ComboBoxItem>()
                                        .FirstOrDefault(i => i.Content.ToString() == existingConfig.PlatformName);
                    if (arcadeTypeItem != null) CboArcadeType.SelectedItem = arcadeTypeItem;

                    string savedIcon = Path.GetFileName(existingConfig.PlatformIcon);
                    SelectedPlatformIcon = string.IsNullOrEmpty(savedIcon) ? "series.ico" : savedIcon;

                    // 讓 ComboBox 選中它
                    CboPlatformIcon_Arcade.SelectedItem = SelectedPlatformIcon;

                    if (this.FindName("BtnDelete") is Button btnDelete)
                    {
                        btnDelete.Visibility = Visibility.Visible;
                    }
                }
                else
                {
                    GeneralPlatform.SelectedIndex = 0; // 一般平台
                    this.Title = "修改自訂平台配置";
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
            }
            else
            {
                // 新增平台時，如果選單裡有 series.ico 就預設選它，沒有就選第一個
                if (iconFiles.Contains("series.ico"))
                    CboPlatformIcon.SelectedItem = "series.ico";
                else
                    CboPlatformIcon.SelectedIndex = 0;

                if (iconFiles.Contains("Mame.ico"))
                    CboPlatformIcon_Arcade.SelectedItem = "Mame.ico";
                else
                    CboPlatformIcon_Arcade.SelectedIndex = 0;
            }
            //GeneralPlatform.SelectedIndex = 0;
            UpdateIconPreview();
        }

        private void BtnOk_Click(object sender, RoutedEventArgs e)
        {
            // 判斷哪個分頁被選中
            if (GeneralPlatform.SelectedIndex == 0) // 一般平台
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
            }
            else if (GeneralPlatform.SelectedIndex == 1) // 大型電玩
            {
                SelectedCategory = "大型電玩";
                PlatformName = (CboArcadeType.SelectedItem as ComboBoxItem)?.Content.ToString() ?? "Arcade";
                SelectedPlatformIcon = CboPlatformIcon_Arcade.SelectedItem?.ToString() ?? "Mame.ico";

                // 匯出資料到類別層級的屬性，供外部呼叫者讀取
                RomDirectories = TxtRomDir.Text.Split(';').Select(d => d.Trim()).Where(d => Directory.Exists(d)).ToList();
                RomExtensions = new List<string> { ".zip" };

                // 🎯 導入 CHD 資料
                ChdDirectories = TxtChdDir.Text.Split(';').Select(d => d.Trim()).Where(d => Directory.Exists(d)).ToList();
                ChdExtensions = new List<string> { ".chd" };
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
            int currentIndex = GeneralPlatform.SelectedIndex;
            // 1. 處理一般平台分頁
            if (currentIndex == 0)
            {
                if (ImgIconPreview == null || CboPlatformIcon == null) return;
                UpdateImageSource(ImgIconPreview, CboPlatformIcon.SelectedItem?.ToString(), "series.ico");
            }
            // 2. 處理大型電玩分頁
            else if (currentIndex == 1)
            {
                if (ImgIconPreview_Arcade == null || CboPlatformIcon_Arcade == null) return;

                // 這裡不需要判斷 Arcade/Softlist，只需要讀取 ComboBox 選項
                string selectedIcon = CboPlatformIcon_Arcade.SelectedItem?.ToString() ?? "Mame.ico";

                // 如果是 Arcade 給 Mame.ico，Softlist 給 mess.ico
                string defaultIcon = (CboArcadeType.Text == "Arcade") ? "Mame.ico" : "mess.ico";

                UpdateImageSource(ImgIconPreview_Arcade, selectedIcon, defaultIcon);
            }
        }
        // 建立一個共用的輔助方法，減少重複程式碼
        private void UpdateImageSource(System.Windows.Controls.Image targetImage, string? fileName, string defaultIcon)
        {
            try
            {
                // 確保 icons 資料夾在執行檔目錄下
                string iconsFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "icons");

                string localPath = string.IsNullOrEmpty(fileName)
                    ? Path.Combine(iconsFolder, defaultIcon)
                    : Path.Combine(iconsFolder, fileName);

                if (File.Exists(localPath))
                {
                    // 使用 BitmapCacheOption.OnLoad 避免檔案被鎖定
                    var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new Uri(localPath);
                    bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    targetImage.Source = bitmap;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("無法載入圖示: " + ex.Message);
            }
        }
        private void CboArcadeType_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CboPlatformIcon_Arcade == null) return;

            string selected = (CboArcadeType.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Arcade";
            string targetIcon = (selected == "Arcade") ? "Mame.ico" : "Mess.ico";

            // 1. 確保圖示列表內確實有我們想要的檔案名稱
            // 有時候 Items 裡面存的是物件而非單純字串，這裡確保用 ToString() 比對
            var match = CboPlatformIcon_Arcade.Items.Cast<object>()
                        .FirstOrDefault(item => item.ToString() == targetIcon);

            if (match != null)
            {
                // 2. 找到正確的項目後再設定
                CboPlatformIcon_Arcade.SelectedItem = match;
            }
            else
            {
                // 3. 如果找不到，Log 出來檢查列表內容
                System.Diagnostics.Debug.WriteLine($"找不到圖示: {targetIcon}");
                CboPlatformIcon_Arcade.SelectedIndex = 0;
            }

            UpdateIconPreview();
        }
        private void TabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // 確保只在分頁切換時執行，並觸發更新
            if (e.Source is System.Windows.Controls.TabControl)
            {
                UpdateIconPreview();
            }
        }
    }
}