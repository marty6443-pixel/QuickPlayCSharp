using Microsoft.Win32;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using Microsoft.VisualBasic.FileIO;
using System.Windows;
using System.Windows.Controls;
using QuickPlayCSharp.Core;

namespace QuickPlayCSharp.UI
{
    public partial class ImageEditorSettingsWindow : Window
    {
        public string EditorPath { get; private set; } = string.Empty;
        public string PreviewPath { get; private set; } = string.Empty;
        public string ManualPreviewPath { get; private set; } = string.Empty;
        public string Arguments { get; private set; } = string.Empty;

        public bool UseCustomBrowser { get; private set; } = false;
        public string BrowserPath { get; private set; } = string.Empty;
        public string BrowserArguments { get; private set; } = string.Empty;
        public bool BrowserOpenFolder { get; private set; } = false;
        public string ScreenshotFormat { get; private set; } = "png";
        public string ManualPreviewImageFormat { get; private set; } = "png";
        public bool AskReplaceImageLibraryAfterScreenshot { get; private set; } = false;
        public bool ShowImageCompletenessMark { get; private set; } = false;
        public bool FullImageIncludeBox { get; private set; } = true;
        public bool FullImageIncludeFlyer { get; private set; } = true;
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
            List<string>? aiImageSearchModels = null,
            string manualPreviewPath = "",
            bool showImageCompletenessMark = false,
            string manualPreviewImageFormat = "png",
            bool fullImageIncludeBox = true,
            bool fullImageIncludeFlyer = true)
        {
            InitializeComponent();

            TxtEditorPath.Text = editorPath ?? string.Empty;
            TxtPreviewPath.Text = previewPath ?? string.Empty;
            TxtManualPreviewPath.Text = manualPreviewPath ?? string.Empty;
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

            string manualFormat = (manualPreviewImageFormat ?? "png").Trim().ToLowerInvariant();
            if (manualFormat != "jpg" && manualFormat != "png")
                manualFormat = "png";
            RdoManualPreviewPng.IsChecked = manualFormat == "png";
            RdoManualPreviewJpg.IsChecked = manualFormat == "jpg";

            ChkAskReplaceImageLibraryAfterScreenshot.IsChecked =
                askReplaceImageLibraryAfterScreenshot;

            ChkShowImageCompletenessMark.IsChecked =
                showImageCompletenessMark;

            ChkFullImageIncludeBox.IsChecked = fullImageIncludeBox;
            ChkFullImageIncludeFlyer.IsChecked = fullImageIncludeFlyer;

            CbAIImageSearchMode.Items.Clear();
            CbAIImageSearchMode.Items.Add(LocalizationManager.GetString("ImgEditorPaidMode"));
            CbAIImageSearchMode.Items.Add(LocalizationManager.GetString("ImgEditorFreeMode"));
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
                Filter = LocalizationManager.GetString("ImgEditorExecutableFilter"),
                Title = LocalizationManager.GetString("ImgEditorSelectCustomBrowser")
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
        // 瀏覽：說明書 PDF 閱讀程式
        // ============================================================
        private void BtnBrowseManualPreview_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Filter = LocalizationManager.GetString("ImgEditorExecutableOnlyFilter"), Title = LocalizationManager.GetString("ImgEditorSelectManualViewer") };
            string currentPath = TxtManualPreviewPath.Text?.Trim() ?? string.Empty;
            if (File.Exists(currentPath)) dialog.InitialDirectory = Path.GetDirectoryName(currentPath);
            if (dialog.ShowDialog() == true) TxtManualPreviewPath.Text = dialog.FileName;
        }

        // ============================================================
        // 瀏覽：圖檔編輯程式
        // ============================================================
        private void BtnBrowse_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = LocalizationManager.GetString("ImgEditorExecutableFilter"),
                Title = LocalizationManager.GetString("ImgEditorSelectImageEditor")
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
                Filter = LocalizationManager.GetString("ImgEditorExecutableFilter"),
                Title = LocalizationManager.GetString("ImgEditorSelectImageViewer")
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
        // 圖檔暫存資料夾
        // ============================================================
        private string GetImageTempFolderPath()
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "temp");
        }

        private void BtnOpenImageTempFolder_Click(object sender, RoutedEventArgs e)
        {
            string tempPath = GetImageTempFolderPath();

            try
            {
                if (!Directory.Exists(tempPath))
                    Directory.CreateDirectory(tempPath);

                if (RdoCustomBrowser.IsChecked == true)
                {
                    string browserPath = TxtBrowserPath.Text?.Trim() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(browserPath) || !File.Exists(browserPath))
                    {
                        TopmostMessageBox.Show(
                            LocalizationManager.GetString("ImgEditorCustomBrowserMissing"),
                            LocalizationManager.GetString("ImgEditorCannotOpenFolder"),
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                        return;
                    }

                    string configuredArguments = TxtBrowserArguments.Text?.Trim() ?? string.Empty;
                    string quotedFolder = "\"" + tempPath + "\"";
                    string arguments = configuredArguments;

                    bool hasFolderPlaceholder =
                        arguments.Contains("{folder}", StringComparison.OrdinalIgnoreCase) ||
                        arguments.Contains("{path}", StringComparison.OrdinalIgnoreCase) ||
                        arguments.Contains("{file}", StringComparison.OrdinalIgnoreCase);

                    arguments = arguments
                        .Replace("{folder}", quotedFolder, StringComparison.OrdinalIgnoreCase)
                        .Replace("{path}", quotedFolder, StringComparison.OrdinalIgnoreCase)
                        .Replace("{file}", quotedFolder, StringComparison.OrdinalIgnoreCase);

                    if (!hasFolderPlaceholder)
                        arguments = string.IsNullOrWhiteSpace(arguments)
                            ? quotedFolder
                            : arguments + " " + quotedFolder;

                    Process.Start(new ProcessStartInfo
                    {
                        FileName = browserPath,
                        Arguments = arguments,
                        UseShellExecute = true
                    });
                }
                else
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = "\"" + tempPath + "\"",
                        UseShellExecute = true
                    });
                }
            }
            catch (Exception ex)
            {
                TopmostMessageBox.Show(
                    string.Format(LocalizationManager.GetString("ImgEditorOpenTempFailed"), ex.Message),
                    LocalizationManager.GetString("ImgEditorError"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private enum TempFolderClearAction
        {
            Cancel,
            RecycleBin,
            Permanent
        }

        private TempFolderClearAction ShowTempFolderClearDialog()
        {
            var dialog = new Window
            {
                Title = LocalizationManager.GetString("ImgEditorClearTempTitle"),
                Width = 430,
                Height = 155,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                Owner = this
            };

            var panel = new StackPanel { Margin = new Thickness(16) };
            panel.Children.Add(new TextBlock
            {
                Text = LocalizationManager.GetString("ImgEditorChooseClearMethod"),
                Margin = new Thickness(0, 0, 0, 18),
                VerticalAlignment = VerticalAlignment.Center
            });

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            TempFolderClearAction result = TempFolderClearAction.Cancel;

            var recycleButton = new Button
            {
                Content = LocalizationManager.GetString("ImgEditorRecycleBin"),
                MinWidth = 125,
                Height = 30,
                Margin = new Thickness(0, 0, 8, 0)
            };
            recycleButton.Click += (_, _) =>
            {
                result = TempFolderClearAction.RecycleBin;
                dialog.DialogResult = true;
            };

            var permanentButton = new Button
            {
                Content = LocalizationManager.GetString("ImgEditorPermanentClear"),
                MinWidth = 90,
                Height = 30,
                Margin = new Thickness(0, 0, 8, 0)
            };
            permanentButton.Click += (_, _) =>
            {
                result = TempFolderClearAction.Permanent;
                dialog.DialogResult = true;
            };

            var cancelButton = new Button
            {
                Content = LocalizationManager.GetString("ImgEditorCancel"),
                MinWidth = 70,
                Height = 30,
                IsCancel = true
            };
            cancelButton.Click += (_, _) =>
            {
                result = TempFolderClearAction.Cancel;
                dialog.DialogResult = false;
            };

            buttons.Children.Add(recycleButton);
            buttons.Children.Add(permanentButton);
            buttons.Children.Add(cancelButton);
            panel.Children.Add(buttons);
            dialog.Content = panel;
            dialog.ShowDialog();

            return result;
        }

        private void BtnClearImageTempFolder_Click(object sender, RoutedEventArgs e)
        {
            TempFolderClearAction action = ShowTempFolderClearDialog();
            if (action == TempFolderClearAction.Cancel)
                return;

            string tempPath = GetImageTempFolderPath();

            try
            {
                if (!Directory.Exists(tempPath))
                {
                    TopmostMessageBox.Show(
                        LocalizationManager.GetString("ImgEditorTempFolderMissing"),
                        LocalizationManager.GetString("ImgEditorInfo"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }

                foreach (string file in Directory.GetFiles(tempPath))
                {
                    if (action == TempFolderClearAction.RecycleBin)
                    {
                        FileSystem.DeleteFile(
                            file,
                            UIOption.OnlyErrorDialogs,
                            RecycleOption.SendToRecycleBin);
                    }
                    else
                    {
                        File.SetAttributes(file, FileAttributes.Normal);
                        File.Delete(file);
                    }
                }

                foreach (string directory in Directory.GetDirectories(tempPath))
                {
                    if (action == TempFolderClearAction.RecycleBin)
                    {
                        FileSystem.DeleteDirectory(
                            directory,
                            UIOption.OnlyErrorDialogs,
                            RecycleOption.SendToRecycleBin);
                    }
                    else
                    {
                        Directory.Delete(directory, recursive: true);
                    }
                }

                TopmostMessageBox.Show(
                    action == TempFolderClearAction.RecycleBin
                        ? LocalizationManager.GetString("ImgEditorTempClearedRecycle")
                        : LocalizationManager.GetString("ImgEditorTempClearedPermanent"),
                    LocalizationManager.GetString("ImgEditorCompleted"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                TopmostMessageBox.Show(
                    string.Format(LocalizationManager.GetString("ImgEditorClearTempFailed"), ex.Message),
                    LocalizationManager.GetString("ImgEditorError"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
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

            string manualPreviewImageFormat =
                RdoManualPreviewJpg.IsChecked == true ? "jpg" : "png";

            bool askReplaceImageLibraryAfterScreenshot =
                ChkAskReplaceImageLibraryAfterScreenshot.IsChecked == true;

            bool showImageCompletenessMark =
                ChkShowImageCompletenessMark.IsChecked == true;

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
                TopmostMessageBox.Show(
                    LocalizationManager.GetString("ImgEditorCustomBrowserRequired"),
                    LocalizationManager.GetString("ImgEditorSettingsError"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            if (useCustomBrowser &&
                !File.Exists(browserPath))
            {
                TopmostMessageBox.Show(
                    LocalizationManager.GetString("ImgEditorCustomBrowserNotFound"),
                    LocalizationManager.GetString("ImgEditorSettingsError"),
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
                TopmostMessageBox.Show(
                    LocalizationManager.GetString("ImgEditorImageEditorNotFound"),
                    LocalizationManager.GetString("ImgEditorSettingsError"),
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
                TopmostMessageBox.Show(
                    LocalizationManager.GetString("ImgEditorImageViewerNotFound"),
                    LocalizationManager.GetString("ImgEditorSettingsError"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            string manualPreviewPath = TxtManualPreviewPath.Text?.Trim() ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(manualPreviewPath) && !File.Exists(manualPreviewPath))
            {
                TopmostMessageBox.Show(LocalizationManager.GetString("ImgEditorManualViewerNotFound"), LocalizationManager.GetString("ImgEditorSettingsError"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // ========================================================
            // 回傳設定
            // ========================================================
            EditorPath = editorPath;
            PreviewPath = previewPath;
            ManualPreviewPath = manualPreviewPath;
            Arguments = arguments;

            UseCustomBrowser = useCustomBrowser;
            BrowserPath = browserPath;
            BrowserArguments = browserArguments;
            BrowserOpenFolder = browserOpenFolder;
            ScreenshotFormat = screenshotFormat;
            ManualPreviewImageFormat = manualPreviewImageFormat;
            AskReplaceImageLibraryAfterScreenshot =
                askReplaceImageLibraryAfterScreenshot;
            ShowImageCompletenessMark =
                showImageCompletenessMark;
            FullImageIncludeBox = ChkFullImageIncludeBox.IsChecked == true;
            FullImageIncludeFlyer = ChkFullImageIncludeFlyer.IsChecked == true;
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
