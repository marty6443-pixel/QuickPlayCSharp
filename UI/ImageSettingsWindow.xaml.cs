using Microsoft.Win32;
using QuickPlayCSharp.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using static QuickPlayCSharp.UI.MainWindow;

namespace QuickPlayCSharp
{
    public partial class ImageSettingsWindow : Window
    {
        private List<CustomPlatformConfig> _platforms;
        private Dictionary<string, PlatformImageConfig> _imageConfigs = new Dictionary<string, PlatformImageConfig>(StringComparer.OrdinalIgnoreCase);
        private string _configFilePath;
        private PlatformImageConfig? _currentConfig;
        private readonly Dictionary<string, string> _manualPdfPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private string? _currentSelectedType = null;
        private bool _isInitializing = true;

        public ImageSettingsWindow(List<CustomPlatformConfig> platforms, string? initialPlatform = null)
        {
            InitializeComponent();
            _platforms = platforms ?? new List<CustomPlatformConfig>();

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string datDir = Path.Combine(baseDir, "dats");
            if (!Directory.Exists(datDir)) Directory.CreateDirectory(datDir);
            _configFilePath = Path.Combine(datDir, "platform_image_configs.json");

            LoadConfigs();
            InitializePlatforms(initialPlatform);
        }

        private void LoadConfigs()
        {
            try
            {
                if (File.Exists(_configFilePath))
                {
                    string json = File.ReadAllText(_configFilePath);
                    // ManualPdfPath 是新增欄位；先獨立讀取，以相容既有 PlatformImageConfig 模型。
                    try
                    {
                        using var doc = JsonDocument.Parse(json);
                        if (doc.RootElement.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var item in doc.RootElement.EnumerateArray())
                            {
                                if (item.TryGetProperty("PlatformName", out var nameEl) && nameEl.ValueKind == JsonValueKind.String &&
                                    item.TryGetProperty("ManualPdfPath", out var pathEl) && pathEl.ValueKind == JsonValueKind.String)
                                    _manualPdfPaths[nameEl.GetString() ?? string.Empty] = pathEl.GetString() ?? string.Empty;
                            }
                        }
                    }
                    catch { }
                    var list = JsonSerializer.Deserialize<List<PlatformImageConfig>>(json);
                    if (list != null)
                    {
                        foreach (var cfg in list)
                        {
                            // 相容舊資料結構轉換：若舊版有 ImageTypes 但沒有 TypeDetails，自動初始化
                            if (cfg.TypeDetails == null) cfg.TypeDetails = new Dictionary<string, ImageTypeDetail>(StringComparer.OrdinalIgnoreCase);
                            if (cfg.ImageTypes != null)
                            {
                                foreach (var t in cfg.ImageTypes)
                                {
                                    if (!cfg.TypeDetails.ContainsKey(t))
                                    {
                                        cfg.TypeDetails[t] = new ImageTypeDetail { TypeName = t, ReadSourceType = 0 };
                                    }
                                }
                            }
                            _imageConfigs[cfg.PlatformName] = cfg;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                TopmostMessageBox.Show($"載入圖檔設定失敗: {ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void InitializePlatforms(string? initialPlatform)
        {
            _isInitializing = true;

            // ============================================================
            // 🎯 平台下拉選單
            //
            // 第三層 Softlist：
            //     PlatformName 以 -SL 結尾
            //     且沒有 DeviceXmlPath
            //     → 隱藏
            //
            // 第四層 Softlist Device：
            //     PlatformName 以 -SL 結尾
            //     且有 DeviceXmlPath
            //     → 保留
            //
            // 一般平台：
            //     → 保留
            // ============================================================

            var platformItems = _platforms
                .Where(p =>
                    p != null &&
                    !string.IsNullOrWhiteSpace(p.PlatformName))
                .Where(p =>
                {
                    string platformName = p.PlatformName.Trim();

                    // 第三層 Softlist：
                    // -SL + 沒有 DeviceXmlPath
                    // → 隱藏
                    bool isThirdLayerSoftlist =
                        platformName.EndsWith(
                            "-SL",
                            StringComparison.OrdinalIgnoreCase)
                        &&
                        string.IsNullOrWhiteSpace(
                            p.DeviceXmlPath);

                    return !isThirdLayerSoftlist;
                })
                .Select(p =>
                {
                    string actualName = p.PlatformName.Trim();

                    // 第四層也可能是 -SL，
                    // 但只移除「顯示文字」最後的 -SL
                    string displayName = actualName;

                    if (displayName.EndsWith(
                            "-SL",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        displayName =
                            displayName.Substring(
                                0,
                                displayName.Length - 3)
                            .Trim();
                    }

                    return new
                    {
                        DisplayName = displayName,
                        ActualName = actualName
                    };
                })
                .GroupBy(
                    p => p.DisplayName,
                    StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(
                    p => p.DisplayName,
                    StringComparer.OrdinalIgnoreCase)
                .ToList();

            CmbPlatforms.DisplayMemberPath = "DisplayName";
            CmbPlatforms.SelectedValuePath = "ActualName";
            CmbPlatforms.ItemsSource = platformItems;

            // ============================================================
            // 🎯 自動選取原本的平台
            // ============================================================
            if (!string.IsNullOrWhiteSpace(initialPlatform))
            {
                string normalizedInitialPlatform =
                    initialPlatform.Trim();

                var match = platformItems.FirstOrDefault(
                    p => p.ActualName.Equals(
                        normalizedInitialPlatform,
                        StringComparison.OrdinalIgnoreCase));

                if (match != null)
                {
                    CmbPlatforms.SelectedItem = match;
                }
                else
                {
                    // 如果傳入的是第三層 Softlist，
                    // 找不到時不要錯誤選到另一個同名平台。
                    string baseName =
                        normalizedInitialPlatform
                            .Replace(
                                "-SL",
                                "",
                                StringComparison.OrdinalIgnoreCase)
                            .Trim();

                    match = platformItems.FirstOrDefault(
                        p => p.DisplayName.Equals(
                            baseName,
                            StringComparison.OrdinalIgnoreCase));

                    if (match != null)
                    {
                        CmbPlatforms.SelectedItem = match;
                    }
                }
            }

            if (CmbPlatforms.SelectedIndex < 0 &&
                platformItems.Count > 0)
            {
                CmbPlatforms.SelectedIndex = 0;
            }

            _isInitializing = false;

            // ============================================================
            // 🎯 初始化目前平台
            // ============================================================
            if (CmbPlatforms.SelectedItem != null)
            {
                var selectedItem = CmbPlatforms.SelectedItem;

                string actualName =
                    selectedItem.GetType()
                        .GetProperty("ActualName")?
                        .GetValue(selectedItem) as string
                    ?? string.Empty;

                if (!string.IsNullOrWhiteSpace(actualName))
                {
                    SwitchPlatform(actualName);
                }
            }
        }
        private void CmbPlatforms_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing) return;
            SaveCurrentTypeValues(); // 切換平台前先儲存目前型態的輸入

            if (CmbPlatforms.SelectedItem != null)
            {
                var selectedItem = CmbPlatforms.SelectedItem;
                string? actualName = selectedItem.GetType().GetProperty("ActualName")?.GetValue(selectedItem) as string;
                if (!string.IsNullOrEmpty(actualName))
                {
                    SwitchPlatform(actualName);
                }
            }
        }

        private void SwitchPlatform(string platformName)
        {
            if (!_imageConfigs.TryGetValue(platformName, out var config))
            {
                List<string> defaultTypes;
                bool isSoftlist = platformName.EndsWith("-SL", StringComparison.OrdinalIgnoreCase);
                var parentPlatform = _platforms.FirstOrDefault(p => p.PlatformName.Equals(platformName, StringComparison.OrdinalIgnoreCase));
                bool isArcade = parentPlatform != null && parentPlatform.Category.Equals("大型電玩", StringComparison.OrdinalIgnoreCase);

                if (isSoftlist)
                {
                    defaultTypes = new List<string> { "Title", "ScreenShot", "Front" };
                }
                else if (isArcade || platformName.Equals("Arcade", StringComparison.OrdinalIgnoreCase))
                {
                    defaultTypes = new List<string>
                    {
                        "Title", "ScreenShot", "How to", "Select", "Versus",
                        "Boss", "End", "Game Over", "Score", "Artwork",
                        "Cabinet", "Control Panel", "Marquee", "PCB", "Flyer"
                    };
                }
                else
                {
                    defaultTypes = new List<string> { "Title", "ScreenShot", "Front", "Back", "Box", "Media", "Flyer" };
                }

                config = new PlatformImageConfig
                {
                    PlatformName = platformName,
                    ImageTypes = defaultTypes,
                    TypeDetails = new Dictionary<string, ImageTypeDetail>(StringComparer.OrdinalIgnoreCase),
                    PlatformImageRootPath = string.Empty,
                    PlatformDescription = string.Empty
                };

                foreach (var t in defaultTypes)
                {
                    config.TypeDetails[t] = new ImageTypeDetail { TypeName = t, ReadSourceType = 0 };
                }

                _imageConfigs[platformName] = config;
            }

            _currentConfig = config;

            // 確保清單與明細同步
            if (_currentConfig.ImageTypes == null || _currentConfig.ImageTypes.Count == 0)
            {
                _currentConfig.ImageTypes = _currentConfig.TypeDetails.Keys.ToList();
            }

            RefreshTypeListUI();

            // 載入全平台根目錄與說明
            TxtPlatformRootPath.Text = _currentConfig.PlatformImageRootPath ?? string.Empty;
            TxtPlatformDescription.Text = _currentConfig.PlatformDescription ?? string.Empty;
            TxtManualPdfPath.Text = _manualPdfPaths.TryGetValue(platformName, out var manualPdf) ? manualPdf : string.Empty;

            if (LstImageTypes.Items.Count > 0)
            {
                LstImageTypes.SelectedIndex = 0;
            }
        }

        private void RefreshTypeListUI(string? selectType = null)
        {
            if (_currentConfig == null) return;
            LstImageTypes.ItemsSource = null;
            LstImageTypes.ItemsSource = _currentConfig.ImageTypes;

            if (!string.IsNullOrEmpty(selectType) && _currentConfig.ImageTypes.Contains(selectType))
            {
                LstImageTypes.SelectedItem = selectType;
            }
            else if (_currentConfig.ImageTypes.Count > 0)
            {
                LstImageTypes.SelectedIndex = 0;
            }
        }

        private void LstImageTypes_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            SaveCurrentTypeValues(); // 切換圖檔類型前先儲存舊項目的輸入

            if (LstImageTypes.SelectedItem is string selectedType && _currentConfig != null)
            {
                _currentSelectedType = selectedType;
                LblCurrentTypeHint.Text = $"目前設定類型：{selectedType}";

                if (_currentConfig.TypeDetails.TryGetValue(selectedType, out var detail))
                {
                    if (detail.ReadSourceType == 1) RbZip.IsChecked = true;
                    else RbFolder.IsChecked = true;

                    TxtFolderPath.Text = detail.FolderPath ?? string.Empty;
                    TxtZipPath.Text = detail.ZipPath ?? string.Empty;
                }
                else
                {
                    RbFolder.IsChecked = true;
                    TxtFolderPath.Text = string.Empty;
                    TxtZipPath.Text = string.Empty;
                }
                UpdateSourceControlsState();
            }
        }

        private void SaveCurrentTypeValues()
        {
            if (_currentConfig != null && !string.IsNullOrEmpty(_currentSelectedType))
            {
                if (!_currentConfig.TypeDetails.TryGetValue(_currentSelectedType, out var detail))
                {
                    detail = new ImageTypeDetail { TypeName = _currentSelectedType };
                    _currentConfig.TypeDetails[_currentSelectedType] = detail;
                }

                detail.ReadSourceType = RbZip.IsChecked == true ? 1 : 0;
                detail.FolderPath = TxtFolderPath.Text.Trim();
                detail.ZipPath = TxtZipPath.Text.Trim();
            }
        }

        private void UpdateSourceControlsState()
        {
            bool isFolder = RbFolder.IsChecked == true;
            TxtFolderPath.IsEnabled = isFolder;
            BtnBrowseFolder.IsEnabled = isFolder;

            bool isZip = RbZip.IsChecked == true;
            TxtZipPath.IsEnabled = isZip;
            BtnBrowseZip.IsEnabled = isZip;
        }

        private void SourceType_Changed(object sender, RoutedEventArgs e)
        {
            if (_currentConfig == null) return;
            UpdateSourceControlsState();
        }

        private void BtnMoveUp_Click(object sender, RoutedEventArgs e)
        {
            if (_currentConfig == null) return;
            int index = LstImageTypes.SelectedIndex;
            if (index > 0)
            {
                string item = _currentConfig.ImageTypes[index];
                _currentConfig.ImageTypes.RemoveAt(index);
                _currentConfig.ImageTypes.Insert(index - 1, item);
                RefreshTypeListUI(item);
            }
        }

        private void BtnMoveDown_Click(object sender, RoutedEventArgs e)
        {
            if (_currentConfig == null) return;
            int index = LstImageTypes.SelectedIndex;
            if (index >= 0 && index < _currentConfig.ImageTypes.Count - 1)
            {
                string item = _currentConfig.ImageTypes[index];
                _currentConfig.ImageTypes.RemoveAt(index);
                _currentConfig.ImageTypes.Insert(index + 1, item);
                RefreshTypeListUI(item);
            }
        }

        private void BtnAddType_Click(object sender, RoutedEventArgs e)
        {
            var inputWindow = new Window
            {
                Title = "新增圖檔類型",
                Width = 320,
                Height = 150,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize
            };

            var panel = new StackPanel { Margin = new Thickness(15) };
            panel.Children.Add(new TextBlock { Text = "請輸入圖檔類型名稱 (例如 Boxart):", Margin = new Thickness(0, 0, 0, 5) });
            var txtInput = new TextBox { Height = 26, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 15) };
            panel.Children.Add(txtInput);

            var btnOk = new Button { Content = "確定", Width = 80, Height = 28, HorizontalAlignment = HorizontalAlignment.Right };
            btnOk.Click += (s, args) => { inputWindow.DialogResult = true; inputWindow.Close(); };
            panel.Children.Add(btnOk);

            inputWindow.Content = panel;
            txtInput.Focus();

            if (inputWindow.ShowDialog() == true && !string.IsNullOrWhiteSpace(txtInput.Text) && _currentConfig != null)
            {
                string newType = txtInput.Text.Trim();
                if (!_currentConfig.ImageTypes.Contains(newType, StringComparer.OrdinalIgnoreCase))
                {
                    _currentConfig.ImageTypes.Add(newType);
                    if (!_currentConfig.TypeDetails.ContainsKey(newType))
                    {
                        _currentConfig.TypeDetails[newType] = new ImageTypeDetail { TypeName = newType, ReadSourceType = 0 };
                    }
                    RefreshTypeListUI(newType);
                }
                else
                {
                    TopmostMessageBox.Show("此圖檔類型已存在！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }

        private void BtnRemoveType_Click(object sender, RoutedEventArgs e)
        {
            if (LstImageTypes.SelectedItem is string selectedType && _currentConfig != null)
            {
                if (_currentConfig.ImageTypes.Count <= 1)
                {
                    TopmostMessageBox.Show("至少必須保留一個圖檔類型！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                _currentConfig.ImageTypes.Remove(selectedType);
                _currentConfig.TypeDetails.Remove(selectedType);
                RefreshTypeListUI();
            }
        }

        private void BtnBrowseFolder_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFolder(
                TxtFolderPath.Text,
                "選擇圖片資料夾");

            if (selectedPath != null)
                TxtFolderPath.Text = selectedPath;
        }

        private void BtnBrowseZip_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFile(
                TxtZipPath.Text,
                "ZIP 檔案 (*.zip)|*.zip|所有檔案 (*.*)|*.*",
                "選擇 ZIP 檔案");

            if (selectedPath != null)
                TxtZipPath.Text = selectedPath;
        }

        private void BtnBrowseRootFolder_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFolder(
                TxtPlatformRootPath.Text,
                "選擇平台圖片根目錄");

            if (selectedPath != null)
                TxtPlatformRootPath.Text = selectedPath;
        }

        private void BtnBrowseManualPdf_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFolder(
                TxtManualPdfPath.Text,
                "選擇遊戲說明書 PDF 資料夾");

            if (selectedPath != null)
                TxtManualPdfPath.Text = selectedPath;
        }

        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            SaveCurrentTypeValues(); // 儲存當前正停留在的型態數值

            if (_currentConfig != null && CmbPlatforms.SelectedItem != null)
            {
                var selectedItem = CmbPlatforms.SelectedItem;
                string? actualName = selectedItem.GetType().GetProperty("ActualName")?.GetValue(selectedItem) as string;
                if (!string.IsNullOrEmpty(actualName))
                {
                    _currentConfig.PlatformName = actualName;
                }

                _currentConfig.PlatformImageRootPath = TxtPlatformRootPath.Text.Trim();
                _currentConfig.PlatformDescription = TxtPlatformDescription.Text.Trim();
                _manualPdfPaths[actualName ?? _currentConfig.PlatformName] = TxtManualPdfPath.Text.Trim();
            }

            try
            {
                var listToSave = _imageConfigs.Values.ToList();
                var options = new JsonSerializerOptions { WriteIndented = true };
                string json = JsonSerializer.Serialize(listToSave, options);
                // 把 ManualPdfPath 寫入同一份平台設定 JSON，不要求舊模型必須新增屬性。
                var jsonArray = JsonNode.Parse(json) as JsonArray ?? new JsonArray();
                foreach (var node in jsonArray)
                {
                    if (node is JsonObject obj && obj["PlatformName"]?.GetValue<string>() is string platformName)
                        obj["ManualPdfPath"] = _manualPdfPaths.TryGetValue(platformName, out var manualPath) ? manualPath : string.Empty;
                }
                File.WriteAllText(_configFilePath, jsonArray.ToJsonString(options));

                TopmostMessageBox.Show("平台圖檔位置及說明設定已成功儲存！", "完成", MessageBoxButton.OK, MessageBoxImage.Information);
                this.DialogResult = true;
                this.Close();
            }
            catch (Exception ex)
            {
                TopmostMessageBox.Show($"儲存設定失敗: {ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        private void BtnBrowseRootFile_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFile(
                TxtPlatformRootPath.Text,
                "圖片檔案 (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif|所有檔案 (*.*)|*.*",
                "選擇圖片檔案");

            if (selectedPath != null)
                TxtPlatformRootPath.Text = selectedPath;
        }
    }
}