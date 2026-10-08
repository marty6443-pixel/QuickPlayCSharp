using Microsoft.Win32;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace QuickPlayCSharp.UI
{
    public partial class ImageEditorSettingsWindow : Window
    {
        public string EditorPath { get; private set; } = string.Empty;
        public string PreviewPath { get; private set; } = string.Empty;
        public string Arguments { get; private set; } = string.Empty;

        public bool UseCustomBrowser { get; private set; } = false;
        public string BrowserPath { get; private set; } = string.Empty;
        public string BrowserArguments { get; private set; } = string.Empty;
        public bool BrowserOpenFolder { get; private set; } = false;
        public string ScreenshotFormat { get; private set; } = "png";
        public bool AskReplaceImageLibraryAfterScreenshot { get; private set; } = false;
        public string AIImageSearchMode { get; private set; } = "GeminiImageSearch";
        public string AIImageSearchModel { get; private set; } = "gemini-3.1-flash-image";
        public List<string> AIImageSearchModels { get; private set; } = new List<string>();

        // 🖼️ 遊戲圖檔掃描由 MainWindow 實際執行；此視窗只負責觸發事件。
        public event EventHandler? GameImageScanRequested;


        public ImageEditorSettingsWindow(
            string editorPath = "",
            string previewPath = "",
            string arguments = "",
            bool useCustomBrowser = false,
            string browserPath = "",
            string browserArguments = "",
            bool browserOpenFolder = false,
            string screenshotFormat = "png",
            bool askReplaceImageLibraryAfterScreenshot = false,
            string aiImageSearchMode = "GeminiImageSearch",
            string aiImageSearchModel = "gemini-3.1-flash-image",
            List<string>? aiImageSearchModels = null)
        {
            InitializeComponent();

            TxtEditorPath.Text = editorPath ?? string.Empty;
            TxtPreviewPath.Text = previewPath ?? string.Empty;
            TxtArguments.Text = arguments ?? string.Empty;

            // RadioButton：檔案總管 / 自訂檔案瀏覽器
            RdoExplorer.IsChecked = !useCustomBrowser;
            RdoCustomBrowser.IsChecked = useCustomBrowser;

            TxtBrowserPath.Text = browserPath ?? string.Empty;
            TxtBrowserArguments.Text = browserArguments ?? string.Empty;

            ChkBrowserOpenFolder.IsChecked = browserOpenFolder;

            string format =
                (screenshotFormat ?? "png").Trim().ToLowerInvariant();

            if (format != "jpg" && format != "png")
                format = "png";

            RdoScreenshotPng.IsChecked = format == "png";
            RdoScreenshotJpg.IsChecked = format == "jpg";

            ChkAskReplaceImageLibraryAfterScreenshot.IsChecked =
                askReplaceImageLibraryAfterScreenshot;

            CbAIImageSearchMode.Items.Clear();
            CbAIImageSearchMode.Items.Add("Gemini Image Search（付費 API）");
            CbAIImageSearchMode.Items.Add("免費測試（Gemini 3.1 Flash-Lite + DuckDuckGo Images）");
            CbAIImageSearchMode.SelectedIndex =
                string.Equals(aiImageSearchMode, "FreeLiteDuckDuckGo", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

            AIImageSearchModels = aiImageSearchModels ?? new List<string>();
            LoadAIImageSearchModelCombo(aiImageSearchModel);

            UpdateCustomBrowserVisibility();
        }


        // ============================================================
        // AI 圖片搜尋模型：可編輯下拉選單
        // 與「遊戲名稱與 AI 設定」中的模型設定方式一致。
        // ============================================================
        private void LoadAIImageSearchModelCombo(string? currentModel)
        {
            CbAIImageSearchModel.Items.Clear();

            foreach (string model in AIImageSearchModels)
            {
                string value = model?.Trim() ?? string.Empty;
                if (!string.IsNullOrEmpty(value) &&
                    !CbAIImageSearchModel.Items.Cast<object>().Any(x =>
                        string.Equals(x?.ToString(), value, StringComparison.OrdinalIgnoreCase)))
                {
                    CbAIImageSearchModel.Items.Add(value);
                }
            }

            string selectedModel = string.IsNullOrWhiteSpace(currentModel)
                ? "gemini-3.1-flash-image"
                : currentModel.Trim();

            if (!CbAIImageSearchModel.Items.Cast<object>().Any(x =>
                    string.Equals(x?.ToString(), selectedModel, StringComparison.OrdinalIgnoreCase)))
            {
                CbAIImageSearchModel.Items.Add(selectedModel);
            }

            CbAIImageSearchModel.SelectedItem = CbAIImageSearchModel.Items.Cast<object>()
                .FirstOrDefault(x => string.Equals(
                    x?.ToString(),
                    selectedModel,
                    StringComparison.OrdinalIgnoreCase));

            if (CbAIImageSearchModel.SelectedItem == null)
                CbAIImageSearchModel.Text = selectedModel;
        }

        private static void AddAIImageSearchModelToList(List<string> models, string? modelName)
        {
            string model = modelName?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(model)) return;

            if (!models.Any(x => string.Equals(
                    x, model, StringComparison.OrdinalIgnoreCase)))
            {
                models.Add(model);
            }
        }

        // ============================================================
        // 檔案瀏覽器模式切換
        // RadioButton 本身已經會自動維持二選一
        // ============================================================
        private void BrowserMode_Checked(object sender, RoutedEventArgs e)
        {
            UpdateCustomBrowserVisibility();
        }


        // ============================================================
        // 顯示 / 隱藏自訂檔案瀏覽器設定
        // ============================================================
        private void UpdateCustomBrowserVisibility()
        {
            bool useCustom = RdoCustomBrowser?.IsChecked == true;

            if (CustomBrowserSettingsPanel != null)
            {
                CustomBrowserSettingsPanel.Visibility =
                    useCustom
                        ? Visibility.Visible
                        : Visibility.Collapsed;
            }

            if (CustomBrowserArgumentsPanel != null)
            {
                CustomBrowserArgumentsPanel.Visibility =
                    useCustom
                        ? Visibility.Visible
                        : Visibility.Collapsed;
            }
            if (ChkBrowserOpenFolder != null)
            {
                ChkBrowserOpenFolder.Visibility =
                    useCustom
                        ? Visibility.Visible
                        : Visibility.Collapsed;
            }

        }


        // ============================================================
        // 瀏覽：自訂檔案瀏覽器
        // ============================================================
        private void BtnBrowseBrowser_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "執行檔 (*.exe)|*.exe|所有檔案 (*.*)|*.*",
                Title = "請選擇自訂檔案瀏覽器"
            };

            string currentPath = TxtBrowserPath.Text?.Trim() ?? string.Empty;

            if (!string.IsNullOrEmpty(currentPath))
            {
                try
                {
                    if (File.Exists(currentPath))
                    {
                        string? directory = Path.GetDirectoryName(currentPath);

                        if (!string.IsNullOrEmpty(directory) &&
                            Directory.Exists(directory))
                        {
                            dialog.InitialDirectory = directory;
                        }
                    }
                    else if (Directory.Exists(currentPath))
                    {
                        dialog.InitialDirectory = currentPath;
                    }
                }
                catch
                {
                }
            }

            if (dialog.ShowDialog() == true)
            {
                TxtBrowserPath.Text = dialog.FileName;
            }
        }


        // ============================================================
        // 瀏覽：圖檔編輯程式
        // ============================================================
        private void BtnBrowse_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "執行檔 (*.exe)|*.exe|所有檔案 (*.*)|*.*",
                Title = "請選擇圖檔編輯程式"
            };

            string currentPath = TxtEditorPath.Text?.Trim() ?? string.Empty;

            if (!string.IsNullOrEmpty(currentPath))
            {
                try
                {
                    if (File.Exists(currentPath))
                    {
                        string? directory = Path.GetDirectoryName(currentPath);

                        if (!string.IsNullOrEmpty(directory) &&
                            Directory.Exists(directory))
                        {
                            dialog.InitialDirectory = directory;
                        }
                    }
                    else if (Directory.Exists(currentPath))
                    {
                        dialog.InitialDirectory = currentPath;
                    }
                }
                catch
                {
                }
            }

            if (dialog.ShowDialog() == true)
            {
                TxtEditorPath.Text = dialog.FileName;
            }
        }


        // ============================================================
        // 瀏覽：圖檔預覽程式
        // ============================================================
        private void BtnBrowsePreview_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "執行檔 (*.exe)|*.exe|所有檔案 (*.*)|*.*",
                Title = "請選擇圖檔預覽程式"
            };

            string currentPath = TxtPreviewPath.Text?.Trim() ?? string.Empty;

            if (!string.IsNullOrEmpty(currentPath))
            {
                try
                {
                    if (File.Exists(currentPath))
                    {
                        string? directory = Path.GetDirectoryName(currentPath);

                        if (!string.IsNullOrEmpty(directory) &&
                            Directory.Exists(directory))
                        {
                            dialog.InitialDirectory = directory;
                        }
                    }
                    else if (Directory.Exists(currentPath))
                    {
                        dialog.InitialDirectory = currentPath;
                    }
                }
                catch
                {
                }
            }

            if (dialog.ShowDialog() == true)
            {
                TxtPreviewPath.Text = dialog.FileName;
            }
        }



        // ============================================================
        // 🖼️ 遊戲圖檔掃描
        // ============================================================
        private void BtnGameImageScan_Click(object sender, RoutedEventArgs e)
        {
            GameImageScanRequested?.Invoke(this, EventArgs.Empty);
        }

        // 掃描期間鎖定設定視窗，避免重複啟動掃描或中途關閉設定視窗。
        public void SetGameImageScanRunning(bool running)
        {
            if (BtnGameImageScan != null)
                BtnGameImageScan.IsEnabled = !running;

            if (BtnSave != null)
                BtnSave.IsEnabled = !running;

            if (BtnCancel != null)
                BtnCancel.IsEnabled = !running;
        }

        // ============================================================
        // 儲存設定
        // ============================================================
        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            string editorPath =
                TxtEditorPath.Text?.Trim() ?? string.Empty;

            string previewPath =
                TxtPreviewPath.Text?.Trim() ?? string.Empty;

            string arguments =
                TxtArguments.Text?.Trim() ?? string.Empty;

            // RadioButton 判斷目前是否使用自訂瀏覽器
            bool useCustomBrowser =
                RdoCustomBrowser.IsChecked == true;

            string browserPath =
                TxtBrowserPath.Text?.Trim() ?? string.Empty;

            string browserArguments =
                TxtBrowserArguments.Text?.Trim() ?? string.Empty;

            bool browserOpenFolder =
                ChkBrowserOpenFolder.IsChecked == true;

            string screenshotFormat =
                RdoScreenshotJpg.IsChecked == true
                    ? "jpg"
                    : "png";

            bool askReplaceImageLibraryAfterScreenshot =
                ChkAskReplaceImageLibraryAfterScreenshot.IsChecked == true;

            string aiImageSearchMode =
                CbAIImageSearchMode.SelectedIndex == 1
                    ? "FreeLiteDuckDuckGo"
                    : "GeminiImageSearch";

            string aiImageSearchModel =
                CbAIImageSearchModel.Text?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(aiImageSearchModel))
            {
                aiImageSearchModel = "gemini-3.1-flash-image";
            }

            AIImageSearchModels ??= new List<string>();
            AddAIImageSearchModelToList(AIImageSearchModels, aiImageSearchModel);


            // ========================================================
            // 自訂檔案瀏覽器必須指定程式
            // ========================================================
            if (useCustomBrowser &&
                string.IsNullOrWhiteSpace(browserPath))
            {
                MessageBox.Show(
                    "已選擇「自訂檔案瀏覽器」，請指定瀏覽器程式。",
                    "設定錯誤",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            if (useCustomBrowser &&
                !File.Exists(browserPath))
            {
                MessageBox.Show(
                    "指定的自訂檔案瀏覽器不存在，請重新選擇。",
                    "設定錯誤",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            // ========================================================
            // 圖檔編輯程式
            // ========================================================
            if (!string.IsNullOrEmpty(editorPath) &&
                !File.Exists(editorPath))
            {
                MessageBox.Show(
                    "指定的圖檔編輯程式不存在，請重新選擇。",
                    "設定錯誤",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            // ========================================================
            // 圖檔預覽程式
            // ========================================================
            if (!string.IsNullOrEmpty(previewPath) &&
                !File.Exists(previewPath))
            {
                MessageBox.Show(
                    "指定的圖檔預覽程式不存在，請重新選擇。",
                    "設定錯誤",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            // ========================================================
            // 回傳設定
            // ========================================================
            EditorPath = editorPath;
            PreviewPath = previewPath;
            Arguments = arguments;

            UseCustomBrowser = useCustomBrowser;
            BrowserPath = browserPath;
            BrowserArguments = browserArguments;
            BrowserOpenFolder = browserOpenFolder;
            ScreenshotFormat = screenshotFormat;
            AskReplaceImageLibraryAfterScreenshot =
                askReplaceImageLibraryAfterScreenshot;
            AIImageSearchMode = aiImageSearchMode;
            AIImageSearchModel = aiImageSearchModel;

            DialogResult = true;
        }


        // ============================================================
        // 取消
        // ============================================================
        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}