using Microsoft.Win32;
using QuickPlayCSharp.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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
        private bool _isSoftlistRootPlatform;
        private bool _isSoftlistDevicePathSettings;
        private bool _isUpdatingDevicePathCheckbox;
        private readonly bool _platformAppearanceOnly;
        private readonly Action<string>? _resetPlatformGamesToDefault;
        private readonly Func<string, Task>? _scanMediaAfterSaveAsync;
        private readonly Dictionary<string, bool> _originalStandardTypesComplete = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        private static readonly string[] StandardImageTypes =
        { "Title", "ScreenShot", "Front", "Back", "Box", "Media", "Flyer" };

        private static readonly (string Value, string Display)[] GameMediaTypeOptions =
        {
            ("Default", LocalizationManager.GetString("ImgSettingsDefaultMedia")),
            ("PhysicalWithManual", LocalizationManager.GetString("ImgSettingsPhysicalWithManual")),
            ("PhysicalNoManual", LocalizationManager.GetString("ImgSettingsPhysicalNoManual")),
            ("DigitalWithManual", LocalizationManager.GetString("ImgSettingsDigitalWithManual")),
            ("DigitalNoManual", LocalizationManager.GetString("ImgSettingsDigitalNoManual"))
        };

        public ImageSettingsWindow(List<CustomPlatformConfig> platforms, string? initialPlatform = null, Action<string>? resetPlatformGamesToDefault = null, Func<string, Task>? scanMediaAfterSaveAsync = null, bool platformAppearanceOnly = false, bool softlistDevicePathSettings = false, string? initialPlatformImagePath = null, string? initialPlatformDescription = null)
        {
            InitializeComponent();
            _platforms = platforms ?? new List<CustomPlatformConfig>();
            _resetPlatformGamesToDefault = resetPlatformGamesToDefault;
            _scanMediaAfterSaveAsync = scanMediaAfterSaveAsync;
            _platformAppearanceOnly = platformAppearanceOnly;
            _isSoftlistDevicePathSettings = softlistDevicePathSettings;

            if (_platformAppearanceOnly)
            {
                Title = LocalizationManager.GetString("SoftlistPlatformAppearanceMenu");
                Height = 400;
                MinHeight = 360;
            }

            foreach (var option in GameMediaTypeOptions)
                CmbDefaultGameMediaType.Items.Add(new ComboBoxItem { Content = option.Display, Tag = option.Value });

            string datDir = AppDataPathManager.DataDirectory;
            if (!Directory.Exists(datDir)) Directory.CreateDirectory(datDir);
            _configFilePath = Path.Combine(datDir, "platform_image_configs.json");

            LoadConfigs();
            InitializePlatforms(initialPlatform);

            if (!string.IsNullOrWhiteSpace(initialPlatformImagePath))
                TxtPlatformRootPath.Text = initialPlatformImagePath;
            if (initialPlatformDescription != null)
                TxtPlatformDescription.Text = initialPlatformDescription;

            if (_platformAppearanceOnly)
            {
                // 平台外觀設定仍顯示目前平台下拉選單，但由呼叫端指定平台，不允許切換。
                MainLayoutGrid.RowDefinitions[0].Height = GridLength.Auto;
                MainLayoutGrid.RowDefinitions[1].Height = new GridLength(0);
                MainLayoutGrid.RowDefinitions[2].Height = GridLength.Auto;
                MainLayoutGrid.RowDefinitions[3].Height = new GridLength(1, GridUnitType.Star);
                BtnSave.Content = LocalizationManager.GetString("SoftlistPlatformAppearanceSave");
            }

            // 由左側平台樹呼叫時，使用呼叫端指定的平台，不允許在表單內切換平台。
            if (!string.IsNullOrWhiteSpace(initialPlatform))
                CmbPlatforms.IsEnabled = false;
        }


        private void ImageSettingsWindow_Loaded(object sender, RoutedEventArgs e)
        {
            // 依目前語系的左側群組標題實際寬度調整清單欄與視窗，避免長文字被裁切。
            if (_platformAppearanceOnly || ImageTypeListGroup?.Header is not string header || string.IsNullOrWhiteSpace(header))
                return;

            var typeface = new System.Windows.Media.Typeface(
                FontFamily, FontStyle, FontWeight, FontStretch);
            var formatted = new System.Windows.Media.FormattedText(
                header,
                System.Globalization.CultureInfo.CurrentUICulture,
                FlowDirection,
                typeface,
                12,
                Foreground,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);

            double requiredColumnWidth = Math.Max(260, formatted.Width + 42);
            double extraWidth = requiredColumnWidth - 260;
            if (extraWidth > 0)
            {
                ImageTypeListColumn.Width = new GridLength(requiredColumnWidth);
                Width += extraWidth;
            }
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
                TopmostMessageBox.Show(string.Format(LocalizationManager.GetString("ImgSettingsLoadFailed"), ex.Message), LocalizationManager.GetString("ImgSettingsError"), MessageBoxButton.OK, MessageBoxImage.Error);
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
                        SoftlistPlatformResolver.IsSoftlistCategory(p, _platforms);

                    return _platformAppearanceOnly || !isThirdLayerSoftlist;
                })
                .Select(p =>
                {
                    string actualName = p.PlatformName.Trim();

                    // 顯示實際平台名稱；新版 Softlist 建立時就不應產生 -SL。
                    // 舊版 Legacy 名稱維持原樣，不以 UI 隱藏後綴掩蓋資料。
                    string displayName = actualName;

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
                    // 第三層 Softlist 不提供獨立媒體設定時，依明確 ParentPlatformName
                    // 找到所屬 Softlist 根平台；不再透過移除 -SL 猜測另一個平台。
                    string parentName = normalizedInitialPlatform;
                    var visitedParents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    while (visitedParents.Add(parentName))
                    {
                        var parentConfig = _platforms.FirstOrDefault(p =>
                            string.Equals(p.PlatformName, parentName, StringComparison.OrdinalIgnoreCase));
                        if (parentConfig == null || string.IsNullOrWhiteSpace(parentConfig.ParentPlatformName))
                            break;

                        parentName = parentConfig.ParentPlatformName.Trim();
                        var parentMatch = platformItems.FirstOrDefault(p =>
                            p.ActualName.Equals(parentName, StringComparison.OrdinalIgnoreCase));
                        if (parentMatch != null)
                        {
                            CmbPlatforms.SelectedItem = parentMatch;
                            break;
                        }
                    }

                    // 舊版唯一 Softlist 根節點可能沒有 PlatformRole / ParentPlatformName。
                    // 僅在沒有新式根節點 metadata 時，明確回到舊名稱 Softlist。
                    if (CmbPlatforms.SelectedIndex < 0 &&
                        !_platforms.Any(p => string.Equals(p.PlatformRole, "SoftlistRoot", StringComparison.OrdinalIgnoreCase)))
                    {
                        var legacyRoot = platformItems.FirstOrDefault(p =>
                            p.ActualName.Equals("Softlist", StringComparison.OrdinalIgnoreCase));
                        if (legacyRoot != null)
                            CmbPlatforms.SelectedItem = legacyRoot;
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

        private bool IsFixedDefaultImagePlatform(string platformName)
        {
            var platform = _platforms.FirstOrDefault(p =>
                string.Equals(p.PlatformName, platformName, StringComparison.OrdinalIgnoreCase));
            if (platform == null) return false;

            string scannerType = (platform.ScannerType ?? string.Empty).Trim();
            bool fixedScanner = scannerType.Equals("MAME", StringComparison.OrdinalIgnoreCase) ||
                                scannerType.Equals("HBMAME", StringComparison.OrdinalIgnoreCase) ||
                                scannerType.Equals("Raine", StringComparison.OrdinalIgnoreCase) ||
                                scannerType.Equals("FBNeo", StringComparison.OrdinalIgnoreCase);

            return fixedScanner || SoftlistPlatformResolver.Resolve(platform, _platforms).IsSoftlist ||
                   // 舊版大型電玩平台可能尚未寫入 ScannerType，保留原有固定預設行為。
                   (string.IsNullOrWhiteSpace(scannerType) &&
                    string.Equals(platform.Category, "大型電玩", StringComparison.OrdinalIgnoreCase));
        }

        private bool HasAllStandardImageTypes(PlatformImageConfig config)
        {
            var types = config.ImageTypes ?? new List<string>();
            return StandardImageTypes.All(required =>
                types.Any(actual => string.Equals(actual?.Trim(), required, StringComparison.OrdinalIgnoreCase)));
        }

        private bool ShouldResetGamesDueToMissingStandardTypes(PlatformImageConfig config)
        {
            bool originallyComplete = _originalStandardTypesComplete.TryGetValue(config.PlatformName, out bool complete) && complete;
            return originallyComplete && !HasAllStandardImageTypes(config);
        }

        private void UpdateGameMediaTypeControls()
        {
            if (_currentConfig == null) return;

            bool lockedPlatform = IsFixedDefaultImagePlatform(_currentConfig.PlatformName);
            bool hasStandardTypes = HasAllStandardImageTypes(_currentConfig);
            bool canChooseMediaType = !lockedPlatform && hasStandardTypes;

            string selectedValue = _currentConfig.DefaultGameMediaType;
            if (!canChooseMediaType || !GameMediaTypeOptions.Any(x => x.Value.Equals(selectedValue, StringComparison.OrdinalIgnoreCase)))
                selectedValue = "Default";

            CmbDefaultGameMediaType.Items.Clear();
            var availableOptions = canChooseMediaType ? GameMediaTypeOptions : GameMediaTypeOptions.Take(1);
            foreach (var option in availableOptions)
                CmbDefaultGameMediaType.Items.Add(new ComboBoxItem { Content = option.Display, Tag = option.Value });
            CmbDefaultGameMediaType.SelectedItem = CmbDefaultGameMediaType.Items
                .OfType<ComboBoxItem>()
                .FirstOrDefault(x => string.Equals(x.Tag?.ToString(), selectedValue, StringComparison.OrdinalIgnoreCase));
            CmbDefaultGameMediaType.IsEnabled = canChooseMediaType;

            LblMediaTypeHint.Text = lockedPlatform
                ? LocalizationManager.GetString("ImgSettingsMediaHintLocked")
                : !hasStandardTypes
                    ? LocalizationManager.GetString("ImgSettingsMediaHintIncomplete")
                    : LocalizationManager.GetString("ImgSettingsMediaHintDefault");
        }

        private List<string> GetDefaultImageTypesForPlatform(string platformName)
        {
            var parentPlatform = _platforms.FirstOrDefault(p =>
                string.Equals(p.PlatformName, platformName, StringComparison.OrdinalIgnoreCase));
            bool isSoftlist = parentPlatform != null &&
                SoftlistPlatformResolver.Resolve(parentPlatform, _platforms).IsSoftlist;
            string scannerType = (parentPlatform?.ScannerType ?? string.Empty).Trim();
            bool isRaine = scannerType.Equals("Raine", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(parentPlatform?.PlatformRole, "RaineRoot", StringComparison.OrdinalIgnoreCase);
            bool isFBNeo = scannerType.Equals("FBNeo", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(parentPlatform?.PlatformRole, "FBNeoRoot", StringComparison.OrdinalIgnoreCase);
            bool isArcade = parentPlatform != null &&
                string.Equals(parentPlatform.Category, "大型電玩", StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrWhiteSpace(parentPlatform.DeviceXmlPath);

            // Raine 的預設圖種精簡為 Title、ScreenShot、Artwork。
            if (isRaine)
                return new List<string> { "Title", "ScreenShot", "Artwork" };
            // FBNeo 比照 MAME 大型電玩預設清單，但不包含 End 與 Artwork。
            if (isFBNeo)
                return new List<string> { "Title", "ScreenShot", "How to", "Select", "Versus", "Boss", "Game Over", "Score", "Cabinet", "Control Panel", "Marquee", "PCB", "Flyer" };
            if (isSoftlist)
                return new List<string> { "Title", "ScreenShot", "Front" };
            if (isArcade || platformName.Equals("Arcade", StringComparison.OrdinalIgnoreCase))
                return new List<string> { "Title", "ScreenShot", "How to", "Select", "Versus", "Boss", "End", "Game Over", "Score", "Artwork", "Cabinet", "Control Panel", "Marquee", "PCB", "Flyer" };
            return StandardImageTypes.ToList();
        }

        private void BtnRestoreDefaultTypes_Click(object sender, RoutedEventArgs e)
        {
            if (_currentConfig == null) return;
            SaveCurrentTypeValues();

            var defaults = GetDefaultImageTypesForPlatform(_currentConfig.PlatformName);
            var restored = new List<string>(defaults);

            // 自訂圖種及改名後的標準圖種均保留，並沿用原本 TypeDetails。
            bool isFBNeoPlatform = _platforms.Any(p =>
                string.Equals(p.PlatformName, _currentConfig.PlatformName, StringComparison.OrdinalIgnoreCase) &&
                (string.Equals(p.ScannerType, "FBNeo", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(p.PlatformRole, "FBNeoRoot", StringComparison.OrdinalIgnoreCase)));
            foreach (var existing in _currentConfig.ImageTypes ?? new List<string>())
            {
                if (string.IsNullOrWhiteSpace(existing)) continue;
                // FBNeo 的舊預設清單曾沿用 Arcade 全清單；恢復預設時移除 End / Artwork，其他自訂圖種仍保留。
                if (isFBNeoPlatform &&
                    (existing.Equals("End", StringComparison.OrdinalIgnoreCase) ||
                     existing.Equals("Artwork", StringComparison.OrdinalIgnoreCase)))
                    continue;
                if (!restored.Any(x => x.Equals(existing, StringComparison.OrdinalIgnoreCase)))
                    restored.Add(existing);
            }

            foreach (var typeName in restored)
            {
                if (!_currentConfig.TypeDetails.ContainsKey(typeName))
                    _currentConfig.TypeDetails[typeName] = new ImageTypeDetail { TypeName = typeName, ReadSourceType = 0 };
            }

            _currentConfig.ImageTypes = restored;
            RefreshTypeListUI();
            UpdateGameMediaTypeControls();
        }

        private void SwitchPlatform(string platformName)
        {
            var platformConfig = _platforms.FirstOrDefault(p =>
                string.Equals(p.PlatformName, platformName, StringComparison.OrdinalIgnoreCase));
            var platformResolution = SoftlistPlatformResolver.Resolve(platformConfig, _platforms);
            _isSoftlistRootPlatform =
                platformResolution.PlatformLayer == SoftlistPlatformResolver.Layer.Root;
            bool isSoftlistDevice = _isSoftlistDevicePathSettings &&
                platformResolution.PlatformLayer == SoftlistPlatformResolver.Layer.Device;

            if (ChkManualSoftlistDevicePaths != null)
            {
                ChkManualSoftlistDevicePaths.Visibility = isSoftlistDevice ? Visibility.Visible : Visibility.Collapsed;
                _isUpdatingDevicePathCheckbox = true;
                try
                {
                    ChkManualSoftlistDevicePaths.IsChecked =
                        isSoftlistDevice && _imageConfigs.TryGetValue(platformName, out var devicePathConfig)
                            ? devicePathConfig.UseCustomMediaPaths
                            : false;
                }
                finally
                {
                    _isUpdatingDevicePathCheckbox = false;
                }
            }

            if (RbZip != null)
            {
                RbZip.Visibility = _isSoftlistRootPlatform ? Visibility.Collapsed : Visibility.Visible;
                ZipSourcePanel.Visibility = _isSoftlistRootPlatform ? Visibility.Collapsed : Visibility.Visible;
                TxtSoftlistFolderHint.Visibility = _isSoftlistRootPlatform ? Visibility.Visible : Visibility.Collapsed;
            }

            if (!_imageConfigs.TryGetValue(platformName, out var config))
            {
                List<string> defaultTypes = GetDefaultImageTypesForPlatform(platformName);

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

            if (!_originalStandardTypesComplete.ContainsKey(platformName))
                _originalStandardTypesComplete[platformName] = HasAllStandardImageTypes(config);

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
            if (isSoftlistDevice && ChkManualSoftlistDevicePaths?.IsChecked != true)
                TxtManualPdfPath.Text = GetSoftlistDeviceInheritedManualPath(platformConfig);
            UpdateGameMediaTypeControls();
            UpdateSoftlistDevicePathControls();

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
                LblCurrentTypeHint.Text = string.Format(LocalizationManager.GetString("ImgSettingsCurrentType"), selectedType);

                if (_currentConfig.TypeDetails.TryGetValue(selectedType, out var detail))
                {
                    if (!_isSoftlistRootPlatform && detail.ReadSourceType == 1) RbZip.IsChecked = true;
                    else RbFolder.IsChecked = true;

                    TxtFolderPath.Text = detail.FolderPath ?? string.Empty;
                    TxtZipPath.Text = detail.ZipPath ?? string.Empty;
                    if (IsSoftlistDeviceInheritedMode())
                        TxtFolderPath.Text = GetSoftlistDeviceInheritedImagePath(_currentSelectedType);
                }
                else
                {
                    RbFolder.IsChecked = true;
                    TxtFolderPath.Text = string.Empty;
                    TxtZipPath.Text = string.Empty;
                    if (IsSoftlistDeviceInheritedMode())
                        TxtFolderPath.Text = GetSoftlistDeviceInheritedImagePath(_currentSelectedType);
                }
                UpdateSourceControlsState();
            }
        }

        private void SaveCurrentTypeValues()
        {
            if (_currentConfig != null && !string.IsNullOrEmpty(_currentSelectedType))
            {
                if (IsSoftlistDeviceInheritedMode())
                    return;

                if (!_currentConfig.TypeDetails.TryGetValue(_currentSelectedType, out var detail))
                {
                    detail = new ImageTypeDetail { TypeName = _currentSelectedType };
                    _currentConfig.TypeDetails[_currentSelectedType] = detail;
                }

                detail.ReadSourceType = !_isSoftlistRootPlatform && RbZip.IsChecked == true ? 1 : 0;
                detail.FolderPath = TxtFolderPath.Text.Trim();
                detail.ZipPath = TxtZipPath.Text.Trim();
            }
        }

        private void UpdateSourceControlsState()
        {
            if (_isSoftlistRootPlatform)
                RbFolder.IsChecked = true;

            bool isFolder = RbFolder.IsChecked == true;
            TxtFolderPath.IsEnabled = isFolder;
            BtnBrowseFolder.IsEnabled = isFolder;

            bool isZip = !_isSoftlistRootPlatform && RbZip.IsChecked == true;
            TxtZipPath.IsEnabled = isZip;
            BtnBrowseZip.IsEnabled = isZip;

            UpdateSoftlistDevicePathControls();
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
                Title = LocalizationManager.GetString("ImgSettingsAddTypeTitle"),
                Width = 320,
                Height = 150,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize
            };

            var panel = new StackPanel { Margin = new Thickness(15) };
            panel.Children.Add(new TextBlock { Text = LocalizationManager.GetString("ImgSettingsEnterTypeName"), Margin = new Thickness(0, 0, 0, 5) });
            var txtInput = new TextBox { Height = 26, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 15) };
            panel.Children.Add(txtInput);

            var btnOk = new Button { Content = LocalizationManager.GetString("ImgSettingsConfirm"), Width = 80, Height = 28, HorizontalAlignment = HorizontalAlignment.Right };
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
                    UpdateGameMediaTypeControls();
                }
                else
                {
                    TopmostMessageBox.Show(LocalizationManager.GetString("ImgSettingsTypeExists"), LocalizationManager.GetString("ImgSettingsHint"), MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }

        private void BtnRemoveType_Click(object sender, RoutedEventArgs e)
        {
            if (LstImageTypes.SelectedItem is string selectedType && _currentConfig != null)
            {
                if (_currentConfig.ImageTypes.Count <= 1)
                {
                    TopmostMessageBox.Show(LocalizationManager.GetString("ImgSettingsAtLeastOneType"), LocalizationManager.GetString("ImgSettingsHint"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                _currentConfig.ImageTypes.Remove(selectedType);
                _currentConfig.TypeDetails.Remove(selectedType);
                RefreshTypeListUI();
                UpdateGameMediaTypeControls();
            }
        }

        private void BtnBrowseFolder_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFolder(
                TxtFolderPath.Text,
                LocalizationManager.GetString("ImgSettingsChooseImageFolder"));

            if (selectedPath != null)
                TxtFolderPath.Text = selectedPath;
        }

        private void BtnBrowseZip_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFile(
                TxtZipPath.Text,
                LocalizationManager.GetString("ImgSettingsZipFilter"),
                LocalizationManager.GetString("ImgSettingsChooseZip"));

            if (selectedPath != null)
                TxtZipPath.Text = selectedPath;
        }

        private void BtnBrowseRootFolder_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFolder(
                TxtPlatformRootPath.Text,
                LocalizationManager.GetString("ImgSettingsChoosePlatformRoot"));

            if (selectedPath != null)
                TxtPlatformRootPath.Text = selectedPath;
        }

        private void BtnBrowseManualPdf_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFolder(
                TxtManualPdfPath.Text,
                LocalizationManager.GetString("ImgSettingsChooseManualFolder"));

            if (selectedPath != null)
                TxtManualPdfPath.Text = selectedPath;
        }

        private bool IsSoftlistDeviceInheritedMode()
        {
            if (!_isSoftlistDevicePathSettings || _currentConfig == null)
                return false;

            var platform = _platforms.FirstOrDefault(p =>
                string.Equals(p.PlatformName, _currentConfig.PlatformName, StringComparison.OrdinalIgnoreCase));
            return SoftlistPlatformResolver.Resolve(platform, _platforms).PlatformLayer ==
                       SoftlistPlatformResolver.Layer.Device &&
                   ChkManualSoftlistDevicePaths.IsChecked != true;
        }

        private CustomPlatformConfig? GetSoftlistDeviceRoot(CustomPlatformConfig? devicePlatform)
        {
            var resolution = SoftlistPlatformResolver.Resolve(devicePlatform, _platforms);
            string parentName = resolution.ParentPlatformName;
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            while (!string.IsNullOrWhiteSpace(parentName) && visited.Add(parentName))
            {
                var parent = _platforms.FirstOrDefault(p =>
                    string.Equals(p.PlatformName, parentName, StringComparison.OrdinalIgnoreCase));
                if (parent == null)
                    return null;

                var parentResolution = SoftlistPlatformResolver.Resolve(parent, _platforms);
                if (parentResolution.PlatformLayer == SoftlistPlatformResolver.Layer.Root)
                    return parent;

                parentName = parentResolution.ParentPlatformName;
            }

            return null;
        }

        private string GetSoftlistDeviceXmlFolderName(CustomPlatformConfig? devicePlatform)
        {
            string xmlPath = devicePlatform?.DeviceXmlPath ?? string.Empty;
            return string.IsNullOrWhiteSpace(xmlPath)
                ? string.Empty
                : Path.GetFileNameWithoutExtension(xmlPath);
        }

        private string GetSoftlistDeviceInheritedImagePath(string? imageType)
        {
            if (string.IsNullOrWhiteSpace(imageType) || _currentConfig == null)
                return string.Empty;

            var devicePlatform = _platforms.FirstOrDefault(p =>
                string.Equals(p.PlatformName, _currentConfig.PlatformName, StringComparison.OrdinalIgnoreCase));
            var rootPlatform = GetSoftlistDeviceRoot(devicePlatform);
            string xmlFolder = GetSoftlistDeviceXmlFolderName(devicePlatform);
            if (rootPlatform == null || string.IsNullOrWhiteSpace(xmlFolder) ||
                !_imageConfigs.TryGetValue(rootPlatform.PlatformName, out var rootImageConfig) ||
                rootImageConfig.TypeDetails == null ||
                !rootImageConfig.TypeDetails.TryGetValue(imageType, out var rootTypeDetail))
                return string.Empty;

            string rootPath = rootTypeDetail.FolderPath ?? string.Empty;
            return string.IsNullOrWhiteSpace(rootPath) ? string.Empty : Path.Combine(rootPath, xmlFolder);
        }

        private string GetSoftlistDeviceInheritedManualPath(CustomPlatformConfig? devicePlatform)
        {
            var rootPlatform = GetSoftlistDeviceRoot(devicePlatform);
            string xmlFolder = GetSoftlistDeviceXmlFolderName(devicePlatform);
            if (rootPlatform == null || string.IsNullOrWhiteSpace(xmlFolder) ||
                !_manualPdfPaths.TryGetValue(rootPlatform.PlatformName, out var rootManualPath) ||
                string.IsNullOrWhiteSpace(rootManualPath))
                return string.Empty;

            return Path.Combine(rootManualPath, xmlFolder);
        }

        private void UpdateSoftlistDevicePathControls()
        {
            if (!_isSoftlistDevicePathSettings || ChkManualSoftlistDevicePaths.Visibility != Visibility.Visible)
                return;

            bool editable = ChkManualSoftlistDevicePaths.IsChecked == true;
            TxtFolderPath.IsEnabled = editable;
            BtnBrowseFolder.IsEnabled = editable;
            TxtManualPdfPath.IsEnabled = editable;
            BtnBrowseManualPdf.IsEnabled = editable;

            // Softlist Device 的圖檔與說明書來源固定為資料夾，不提供 ZIP 來源。
            RbZip.Visibility = Visibility.Collapsed;
            ZipSourcePanel.Visibility = Visibility.Collapsed;
            RbFolder.IsChecked = true;
            TxtZipPath.IsEnabled = false;
            BtnBrowseZip.IsEnabled = false;
        }

        private void ChkManualSoftlistDevicePaths_Changed(object sender, RoutedEventArgs e)
        {
            if (_currentConfig == null || _isInitializing || _isUpdatingDevicePathCheckbox)
                return;

            if (ChkManualSoftlistDevicePaths.IsChecked != true)
            {
                var platform = _platforms.FirstOrDefault(p =>
                    string.Equals(p.PlatformName, _currentConfig.PlatformName, StringComparison.OrdinalIgnoreCase));
                TxtManualPdfPath.Text = GetSoftlistDeviceInheritedManualPath(platform);
                if (!string.IsNullOrWhiteSpace(_currentSelectedType))
                    TxtFolderPath.Text = GetSoftlistDeviceInheritedImagePath(_currentSelectedType);
            }
            // 勾選時保留目前畫面上的繼承路徑作為編輯起點，讓使用者再自行修改。
            UpdateSoftlistDevicePathControls();
        }

        private List<string> GetSoftlistDevicePlatformNamesForRoot(string rootPlatformName)
        {
            var result = new List<string>();

            foreach (var platform in _platforms)
            {
                var resolution = SoftlistPlatformResolver.Resolve(platform, _platforms);
                if (resolution.PlatformLayer != SoftlistPlatformResolver.Layer.Device)
                    continue;

                string parentName = resolution.ParentPlatformName;
                var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                while (!string.IsNullOrWhiteSpace(parentName) && visited.Add(parentName))
                {
                    var parent = _platforms.FirstOrDefault(p =>
                        string.Equals(p.PlatformName, parentName, StringComparison.OrdinalIgnoreCase));
                    if (parent == null)
                        break;

                    var parentResolution = SoftlistPlatformResolver.Resolve(parent, _platforms);
                    if (parentResolution.PlatformLayer == SoftlistPlatformResolver.Layer.Root)
                    {
                        if (string.Equals(parent.PlatformName, rootPlatformName, StringComparison.OrdinalIgnoreCase))
                            result.Add(platform.PlatformName);
                        break;
                    }

                    parentName = parentResolution.ParentPlatformName;
                }
            }

            return result
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private async void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            if (!_platformAppearanceOnly)
                SaveCurrentTypeValues(); // 儲存當前正停留在的型態數值

            if (!_platformAppearanceOnly && _currentConfig != null && CmbPlatforms.SelectedItem != null)
            {
                bool resetGamesToDefault =
                    !IsFixedDefaultImagePlatform(_currentConfig.PlatformName) &&
                    ShouldResetGamesDueToMissingStandardTypes(_currentConfig);

                if (resetGamesToDefault)
                {
                    var result = TopmostMessageBox.Show(
                        this,
                        LocalizationManager.GetString("ImgSettingsIncompleteConfirm"),
                        LocalizationManager.GetString("ImgSettingsStandardTypesIncomplete"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
                    if (result != MessageBoxResult.Yes) return;
                }

                if (CmbDefaultGameMediaType.SelectedItem is ComboBoxItem mediaItem)
                    _currentConfig.DefaultGameMediaType = mediaItem.Tag?.ToString() ?? "Default";
                if (IsFixedDefaultImagePlatform(_currentConfig.PlatformName) || !HasAllStandardImageTypes(_currentConfig))
                    _currentConfig.DefaultGameMediaType = "Default";
            }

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
                if (_isSoftlistDevicePathSettings &&
                    SoftlistPlatformResolver.Resolve(_platforms.FirstOrDefault(p =>
                        string.Equals(p.PlatformName, _currentConfig.PlatformName, StringComparison.OrdinalIgnoreCase)), _platforms).PlatformLayer
                        == SoftlistPlatformResolver.Layer.Device)
                {
                    bool useCustomPaths = ChkManualSoftlistDevicePaths.IsChecked == true;
                    _currentConfig.UseCustomMediaPaths = useCustomPaths;
                    if (useCustomPaths)
                        _manualPdfPaths[actualName ?? _currentConfig.PlatformName] = TxtManualPdfPath.Text.Trim();
                }
                else if (!_platformAppearanceOnly)
                {
                    _manualPdfPaths[actualName ?? _currentConfig.PlatformName] = TxtManualPdfPath.Text.Trim();
                }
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

                if (!_platformAppearanceOnly && _currentConfig != null &&
                    !IsFixedDefaultImagePlatform(_currentConfig.PlatformName) &&
                    ShouldResetGamesDueToMissingStandardTypes(_currentConfig))
                {
                    _resetPlatformGamesToDefault?.Invoke(_currentConfig.PlatformName);
                }

                // 設定檔先完成寫入，再同步目前平台的既有媒體狀態。
                // 掃描核心本身使用 Task.Run，這裡以 await 等待，不阻塞 UI 訊息迴圈。
                if (!_platformAppearanceOnly && _scanMediaAfterSaveAsync != null)
                {
                    string platformToScan = _currentConfig?.PlatformName ?? string.Empty;
                    Window? progressWindow = null;
                    bool originalEnabled = IsEnabled;
                    IsEnabled = false;
                    try
                    {
                        var progressPanel = new StackPanel
                        {
                            Margin = new Thickness(22),
                            MinWidth = 390
                        };
                        progressPanel.Children.Add(new TextBlock
                        {
                            Text = LocalizationManager.GetString("ImgSettingsSavingProgress"),
                            TextWrapping = TextWrapping.Wrap,
                            Margin = new Thickness(0, 0, 0, 16),
                            FontSize = 14
                        });
                        progressPanel.Children.Add(new ProgressBar
                        {
                            IsIndeterminate = true,
                            Height = 18,
                            MinWidth = 350
                        });

                        progressWindow = new Window
                        {
                            Title = LocalizationManager.GetString("ImgSettingsSyncing"),
                            Content = progressPanel,
                            Owner = this,
                            WindowStartupLocation = WindowStartupLocation.CenterOwner,
                            ResizeMode = ResizeMode.NoResize,
                            SizeToContent = SizeToContent.WidthAndHeight,
                            ShowInTaskbar = false
                        };
                        progressWindow.Show();

                        if (_isSoftlistRootPlatform)
                        {
                            // Root 的共用圖庫路徑變更後，重新檢查其底下所有第四層 Device。
                            List<string> devicePlatforms = GetSoftlistDevicePlatformNamesForRoot(platformToScan);
                            foreach (string devicePlatformName in devicePlatforms)
                                await _scanMediaAfterSaveAsync(devicePlatformName);
                        }
                        else
                        {
                            await _scanMediaAfterSaveAsync(platformToScan);
                        }

                        progressWindow.Close();
                        progressWindow = null;

                        // 成功訊息顯示期間仍停用設定視窗；使用者按下確定後才重新啟用。
                        TopmostMessageBox.Show(
                            this,
                            LocalizationManager.GetString("ImgSettingsSaveSuccess"),
                            LocalizationManager.GetString("ImgSettingsComplete"), MessageBoxButton.OK, MessageBoxImage.Information);

                        IsEnabled = originalEnabled;
                        this.DialogResult = true;
                        this.Close();
                        return;
                    }
                    catch (Exception scanEx)
                    {
                        if (progressWindow != null)
                            progressWindow.Close();
                        IsEnabled = originalEnabled;
                        TopmostMessageBox.Show(
                            this,
                            string.Format(LocalizationManager.GetString("ImgSettingsSyncFailed"), scanEx.Message),
                            LocalizationManager.GetString("ImgSettingsSyncWarning"), MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }

                TopmostMessageBox.Show(this, LocalizationManager.GetString("ImgSettingsSaveSuccess"), LocalizationManager.GetString("ImgSettingsComplete"), MessageBoxButton.OK, MessageBoxImage.Information);
                this.DialogResult = true;
                this.Close();
            }
            catch (Exception ex)
            {
                TopmostMessageBox.Show(this, string.Format(LocalizationManager.GetString("ImgSettingsSaveFailed"), ex.Message), LocalizationManager.GetString("ImgSettingsError"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        private void BtnBrowseRootFile_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFile(
                TxtPlatformRootPath.Text,
                LocalizationManager.GetString("ImgSettingsImageFilter"),
                LocalizationManager.GetString("ImgSettingsChooseImageFile"));

            if (selectedPath != null)
                TxtPlatformRootPath.Text = selectedPath;
        }
    }
}