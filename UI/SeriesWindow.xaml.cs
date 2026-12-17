using QuickPlayCSharp.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static QuickPlayCSharp.UI.MainWindow;

namespace QuickPlayCSharp.UI
{
    public partial class SeriesWindow : Window
    {
        public string SeriesNameResult => TxtSeriesName.Text.Trim();
        public string SeriesIconResult => CboSeriesIcon.SelectedItem?.ToString() ?? "series.ico";

        // 🌟【新增】公開屬性供 MainWindow 讀取代表圖片與詳細說明
        public string SeriesImagePathResult => TxtSeriesImagePath.Text.Trim();
        public string SeriesDescriptionResult => TxtSeriesDescription.Text;

        public bool IsDeleted { get; private set; } = false;

        public SeriesWindow(CustomSeriesConfig? existingConfig = null, bool appearanceOnly = false, string? initialImagePath = null, string? initialDescription = null)
        {
            InitializeComponent();
            LoadIconList();
            UpdateIconPreview();

            if (appearanceOnly)
            {
                Title = LocalizationManager.GetString("SeriesDescriptionHeader");
                LblSeriesName.Visibility = Visibility.Collapsed;
                TxtSeriesName.Visibility = Visibility.Collapsed;
                LblSeriesIcon.Visibility = Visibility.Collapsed;
                GridSeriesIcon.Visibility = Visibility.Collapsed;
                BtnDelete.Visibility = Visibility.Collapsed;
                ButtonGrid.Columns = 2;
            }

            if (existingConfig != null)
            {
                // 修改模式
                TxtSeriesName.Text = existingConfig.SeriesName;
                string configuredIcon = Path.GetFileName(existingConfig.SeriesIcon ?? string.Empty);
                CboSeriesIcon.SelectedItem = CboSeriesIcon.Items.Cast<object>()
                    .FirstOrDefault(item => string.Equals(item?.ToString(), configuredIcon, StringComparison.OrdinalIgnoreCase))
                    ?? CboSeriesIcon.Items.Cast<object>()
                        .FirstOrDefault(item => string.Equals(item?.ToString(), "series.ico", StringComparison.OrdinalIgnoreCase));

                // 🌟【新增】載入現有的代表圖片路徑與說明
                TxtSeriesImagePath.Text = existingConfig.SeriesImagePath ?? string.Empty;
                TxtSeriesDescription.Text = existingConfig.SeriesDescription ?? string.Empty;

                // 變更按鈕排版，秀出刪除按鈕
                ButtonGrid.Columns = 3;
                BtnDelete.Visibility = Visibility.Visible;
            }
            else
            {
                // 新增模式
                CboSeriesIcon.SelectedItem = "series.ico";
            }

            // 拖曳圖片或 AI 搜尋結果可先帶入待確認內容，
            // 最終仍由既有「系列設定中心」的「確定儲存」按鈕決定是否寫入。
            if (initialImagePath != null)
                TxtSeriesImagePath.Text = initialImagePath;
            if (initialDescription != null)
                TxtSeriesDescription.Text = initialDescription;
        }

        private void LoadIconList()
        {
            try
            {
                string? previousSelection = CboSeriesIcon?.SelectedItem?.ToString();
                string iconsDir = Path.Combine(AppDataPathManager.IconsDirectory, "series");
                if (!Directory.Exists(iconsDir)) Directory.CreateDirectory(iconsDir);
                if (Directory.GetFiles(iconsDir, "*.ico").Length == 0)
                    iconsDir = Path.Combine(AppDataPathManager.ProgramIconsDirectory, "series");
                var files = new List<string>();

                if (Directory.Exists(iconsDir))
                {
                    files = Directory.GetFiles(iconsDir, "*.ico")
                                     .Select(Path.GetFileName)
                                     .Where(f => !string.IsNullOrWhiteSpace(f))
                                     .Cast<string>()
                                     .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                                     .ToList();
                }

                // 內嵌 series.ico 永遠可選，作為新增 / 修改系列的預設圖示。
                if (!files.Any(f => string.Equals(f, "series.ico", StringComparison.OrdinalIgnoreCase)))
                    files.Insert(0, "series.ico");

                CboSeriesIcon!.ItemsSource = files;

                var match = !string.IsNullOrWhiteSpace(previousSelection)
                    ? files.FirstOrDefault(f => string.Equals(f, previousSelection, StringComparison.OrdinalIgnoreCase))
                    : null;

                CboSeriesIcon.SelectedItem = match
                    ?? files.FirstOrDefault(f => string.Equals(f, "series.ico", StringComparison.OrdinalIgnoreCase))
                    ?? files[0];

                UpdateIconPreview();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("重新掃描系列 icons 失敗: " + ex.Message);
            }
        }

        private void BtnRefreshIcons_Click(object sender, RoutedEventArgs e)
        {
            LoadIconList();
        }

        private void BtnOpenIconFolder_Click(object sender, RoutedEventArgs e)
        {
            string folderPath = Path.Combine(AppDataPathManager.IconsDirectory, "series");
            if (!ConfiguredFolderBrowser.Open(folderPath, out string errorMessage))
            {
                MessageBox.Show(errorMessage, LocalizationManager.GetString("SW_Icon"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CboSeriesIcon_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateIconPreview();
        }

        private void UpdateIconPreview()
        {
            if (ImgSeriesIconPreview == null || CboSeriesIcon == null)
                return;

            string selectedIcon = CboSeriesIcon.SelectedItem?.ToString() ?? "series.ico";
            string localPath = Path.Combine(AppDataPathManager.IconsDirectory, "series", selectedIcon);
            if (!File.Exists(localPath))
                localPath = Path.Combine(AppDataPathManager.ProgramIconsDirectory, "series", selectedIcon);

            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = File.Exists(localPath)
                    ? new Uri(localPath)
                    : new Uri("pack://application:,,,/UI/icons/series.ico", UriKind.Absolute);
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                ImgSeriesIconPreview.Source = bitmap;
            }
            catch (Exception ex)
            {
                ImgSeriesIconPreview.Source = null;
                System.Diagnostics.Debug.WriteLine("無法載入系列圖示: " + ex.Message);
            }
        }

        // 🌟【新增】瀏覽代表圖片的按鈕事件
        private void BtnBrowseImage_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFile(
                TxtSeriesImagePath.Text,
                $"{LocalizationManager.GetString("SW_ImageFilter")}|*.jpg;*.jpeg;*.png;*.bmp|{LocalizationManager.GetString("SW_AllFiles")}|*.*",
                LocalizationManager.GetString("SW_SelectImage"));

            if (selectedPath != null)
                TxtSeriesImagePath.Text = selectedPath;
        }

        private void BtnConfirm_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(TxtSeriesName.Text) && LblSeriesName.Visibility == Visibility.Visible)
            {
                TopmostMessageBox.Show(LocalizationManager.GetString("SW_InvalidName"), LocalizationManager.GetString("SW_Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            DialogResult = true;
        }

        private void BtnDelete_Click(object sender, RoutedEventArgs e)
        {
            var res = TopmostMessageBox.Show(
                string.Format(LocalizationManager.GetString("SW_DeleteConfirm"), TxtSeriesName.Text),
                LocalizationManager.GetString("SW_DeleteConfirmTitle"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (res == MessageBoxResult.Yes)
            {
                IsDeleted = true;
                DialogResult = true;
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    }
}
