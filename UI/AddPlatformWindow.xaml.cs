using QuickPlayCSharp.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static QuickPlayCSharp.UI.MainWindow;

namespace QuickPlayCSharp.UI
{
    public partial class AddPlatformWindow : Window
    {
        private sealed class SoftlistCategoryOption
        {
            public string PlatformName { get; set; } = string.Empty;
            public string DisplayName { get; set; } = string.Empty;
            public override string ToString() => DisplayName;
        }
        public string SelectedCategory { get; private set; } = string.Empty;
        public string PlatformName { get; private set; } = string.Empty;
        public string PlatformBaseName { get; private set; } = string.Empty;
        public string PlatformSuffix { get; private set; } = string.Empty;
        public string PlatformRole { get; private set; } = "General";
        // 明確標示目前編輯的是否為 Softlist 第二層 Root，避免 MainWindow 依賴 TabControl.SelectedIndex 判斷。
        public bool IsSoftlistRootPlatform { get; private set; }
        public string ParentPlatformName { get; private set; } = string.Empty;
        public List<string> ParsedDirectories { get; private set; } = new List<string>();
        public List<string> ParsedExtensions { get; private set; } = new List<string>();
        public List<string> RomDirectories { get; set; } = new List<string>();
        public List<string> ChdDirectories { get; set; } = new List<string>();
        public string SoftlistXmlDirectory { get; private set; } = string.Empty;
        public List<string> RomExtensions { get; set; } = new List<string>();
        public List<string> ChdExtensions { get; set; } = new List<string>();
        public bool IsDeleted { get; private set; } = false;
        public string DeviceXmlPath { get; private set; } = string.Empty;

        // 🎯 這裡改存「純檔名」（例如 series.ico），方便儲存與跨電腦讀取
        public string SelectedPlatformIcon { get; private set; } = "series.ico";
        public string OnlineImageSearchPlatformNameResult => GetCurrentOnlineImageSearchPlatformName().Trim();

        // 新增模式時用來檢查平台名稱是否已存在；修改模式不做重複檢查。
        private readonly List<CustomPlatformConfig> _allPlatforms;
        private readonly bool _isNewPlatform;
        private readonly string _originalPlatformName;
        private readonly CustomPlatformConfig? _existingConfig;
        private readonly string _contextParentPlatformName;
        private bool _deviceAutoFillUpdating;

        // 截圖翻譯偏好字型大小：每個平台獨立保存。
        // UI 可調範圍為 12~72 px；36 px 為目前既有翻譯 renderer 的預設值。
        public int GameTranslationFontSize { get; private set; } = 36;

        // Softlist 主節點切換到其他平台時是否自動收合；舊設定預設啟用。
        public bool AutoCollapseSoftlist { get; private set; } = true;
        public bool SoftlistCollapseOneLevel { get; private set; } = false;

        private const double TranslationFontSizeMin = 12;
        private const double TranslationFontSizeMax = 72;

        private static readonly Dictionary<string, string> TranslationFontPreviewSamples =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Brazilian Portuguese"] = "Teste",
                ["Chinese"] = "測試",
                ["Croatian"] = "Test",
                ["Dutch"] = "Test",
                ["English"] = "Test",
                ["French"] = "Test",
                ["German"] = "Test",
                ["Greek"] = "Δοκιμή",
                ["Hungarian"] = "Teszt",
                ["Italian"] = "Test",
                ["Japanese"] = "テスト",
                ["Korean"] = "테스트",
                ["Polish"] = "Test",
                ["Portugese"] = "Teste",
                ["Russian"] = "Тест",
                ["Slovak"] = "Test",
                ["Spanish"] = "Prueba",
                ["Swedish"] = "Test"
            };

        public AddPlatformWindow(CustomPlatformConfig? existingConfig = null, List<CustomPlatformConfig>? allPlatforms = null, string? contextTag = null)
        {
            InitializeComponent();

            _allPlatforms = allPlatforms ?? new List<CustomPlatformConfig>();
            _isNewPlatform = existingConfig == null;
            _originalPlatformName = existingConfig?.PlatformName ?? string.Empty;
            _existingConfig = existingConfig;
            _contextParentPlatformName = ResolveContextParentPlatformName(contextTag, _allPlatforms);

            // MAME / Softlist 平台名稱欄位都顯示提示；一般平台分頁不使用此提示。
            TxtArcadePlatformNameHint.Visibility = Visibility.Visible;

            // 截圖翻譯字型大小預設值：沿用目前 renderer 使用的 36 px。
            SldTranslationFontSize.Value = 36;
            UpdateTranslationFontPreview();
            LoadTranslationTargetLanguagePreview();

            bool hasSoftlistPlatform = allPlatforms != null && allPlatforms.Any(p =>
                p.Category == "大型電玩" &&
                SoftlistPlatformResolver.IsSoftlistRoot(p, allPlatforms));

            // 如果已經存在 Softlist 根平台，或正在編輯 Softlist 根平台，顯示 Softlist 設定分頁。
            if (hasSoftlistPlatform || (existingConfig != null &&
                SoftlistPlatformResolver.IsSoftlistRoot(existingConfig, allPlatforms)))
            {
                TabSoftlist.Visibility = Visibility.Visible;
            }
            else
            {
                TabSoftlist.Visibility = Visibility.Collapsed;
            }

            // 🎯【更嚴格的第三層判定】：必須確實存在名稱為 "Softlist" 的容器，或是存在任何結尾為 "-SL" 的平台
            bool hasThirdLayer = allPlatforms != null && allPlatforms.Any(p =>
                SoftlistPlatformResolver.IsSoftlistCategory(p, allPlatforms));

            if (hasThirdLayer)
            {
                TabDevice.Visibility = Visibility.Visible;
            }
            else
            {
                TabDevice.Visibility = Visibility.Collapsed;
            }

            // 🌟 2. 收集第三層的所有平台名稱作為硬體大類（自動去掉 -SL 後綴）
            var thirdLayerPlatforms = allPlatforms?
                .Where(p => IsSoftlistCategory(p))
                .GroupBy(p => p.PlatformName ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .Select(p =>
                {
                    string platformName = p.PlatformName ?? string.Empty;
                    string displayName = p.PlatformBaseName ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(displayName))
                    {
                        displayName = platformName.EndsWith("-SL", StringComparison.OrdinalIgnoreCase)
                            ? platformName.Substring(0, platformName.Length - 3)
                            : platformName;
                        if (!string.IsNullOrWhiteSpace(p.ParentPlatformName) &&
                            !p.ParentPlatformName.Equals("Softlist", StringComparison.OrdinalIgnoreCase) &&
                            displayName.StartsWith(p.ParentPlatformName + "-", StringComparison.OrdinalIgnoreCase))
                            displayName = displayName.Substring(p.ParentPlatformName.Length + 1);
                    }
                    string rootName = ResolveContextParentPlatformNameForOption(p, allPlatforms ?? new List<CustomPlatformConfig>());
                    if (!string.IsNullOrWhiteSpace(rootName) && !rootName.Equals("Softlist", StringComparison.OrdinalIgnoreCase))
                        displayName = $"{displayName} ({rootName})";
                    return new SoftlistCategoryOption { PlatformName = platformName, DisplayName = displayName };
                })
                .ToList() ?? new List<SoftlistCategoryOption>();

            CboDeviceCategory.ItemsSource = thirdLayerPlatforms;
            if (CboDeviceCategory.Items.Count > 0)
            {
                CboDeviceCategory.SelectedIndex = 0;
            }

            // 🌟 載入 icons/platforms 資料夾中的 .ico 清單。
            // 另外提供「更新」按鈕，讓使用者補入 icon 後可以直接重新掃描。
            LoadIconList();

            // 🌟 2. 模式判定（修改 or 新增）
            if (existingConfig == null ||
                !SoftlistPlatformResolver.IsSoftlistRoot(existingConfig, allPlatforms))
            {
                ChkAutoCollapseSoftlist.Visibility = Visibility.Collapsed;
                PnlSoftlistCollapseMode.Visibility = Visibility.Collapsed;
            }

            if (existingConfig != null)
            {
                // 舊版平台設定沒有此欄位時，GameTranslationFontSize 會保留 36 px。
                SldTranslationFontSize.Value =
                    Math.Clamp(
                        existingConfig.GameTranslationFontSize,
                        (int)TranslationFontSizeMin,
                        (int)TranslationFontSizeMax);
                // 🔒【分頁過濾隔離】：修改模式下，先將所有分頁隱藏，只保留目標分頁
                foreach (var item in GeneralPlatform.Items)
                {
                    if (item is TabItem tab)
                    {
                        tab.Visibility = Visibility.Collapsed;
                    }
                }

                string platName = existingConfig.PlatformName ?? string.Empty;
                var softlistResolution = SoftlistPlatformResolver.Resolve(existingConfig, _allPlatforms);
                bool isDeviceTarget = softlistResolution.PlatformLayer == SoftlistPlatformResolver.Layer.Device;
                bool isSoftlistRoot = softlistResolution.PlatformLayer == SoftlistPlatformResolver.Layer.Root;
                IsSoftlistRootPlatform = isSoftlistRoot;
                bool isSoftlistCategory = softlistResolution.PlatformLayer == SoftlistPlatformResolver.Layer.Category;
                bool isSoftlistTarget = isSoftlistRoot || isSoftlistCategory;

                // 「自動收合 Softlist」只屬於第二層 Softlist 主容器；
                // 第三層平台（*-SL）及第四層 Device 不顯示此選項。
                ChkAutoCollapseSoftlist.Visibility =
                    isSoftlistRoot ? Visibility.Visible : Visibility.Collapsed;
                PnlSoftlistCollapseMode.Visibility = ChkAutoCollapseSoftlist.Visibility;

                if (isDeviceTarget)
                {
                    GeneralPlatform.SelectedIndex = 3; // 切換到第四頁裝置平台分頁
                    TabDevice.Visibility = Visibility.Visible; // 只顯示這一頁

                    string fullPlatName = existingConfig.PlatformName ?? string.Empty;
                    string deviceOnlyName = fullPlatName;
                    int lastDash = fullPlatName.LastIndexOf(" - ");
                    if (lastDash >= 0)
                    {
                        deviceOnlyName = fullPlatName.Substring(lastDash + 3).Replace("-SL", "");
                    }

                    TxtDeviceName.Text = deviceOnlyName;
                    TxtDeviceName.IsReadOnly = false;

                    TxtDeviceXmlDir.Text = existingConfig.DeviceXmlPath;
                    TxtDeviceRomDir.Text = existingConfig.ScanDirectories != null ? string.Join(";", existingConfig.ScanDirectories) : "";
                    TxtDeviceChdDir.Text = existingConfig.ChdDirectories != null ? string.Join(";", existingConfig.ChdDirectories) : "";
                    ChkDeviceManualSettings.IsChecked = false;
                    SetDeviceManualFieldsEnabled(false);

                    string savedParentPlatform = existingConfig.ParentPlatformName ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(savedParentPlatform))
                    {
                        string legacyName = existingConfig.PlatformName ?? string.Empty;
                        int legacySeparator = legacyName.LastIndexOf(" - ", StringComparison.Ordinal);
                        if (legacySeparator > 0)
                            savedParentPlatform = legacyName.Substring(0, legacySeparator);
                    }
                    if (!_allPlatforms.Any(p => string.Equals(p.PlatformName, savedParentPlatform, StringComparison.OrdinalIgnoreCase)) &&
                        _allPlatforms.Any(p => string.Equals(p.PlatformName, savedParentPlatform + "-SL", StringComparison.OrdinalIgnoreCase)))
                        savedParentPlatform += "-SL";
                    foreach (var item in CboDeviceCategory.Items)
                    {
                        if (item is SoftlistCategoryOption option &&
                            string.Equals(option.PlatformName, savedParentPlatform, StringComparison.OrdinalIgnoreCase))
                        {
                            CboDeviceCategory.SelectedItem = item;
                            break;
                        }
                    }

                    string savedIcon = Path.GetFileName(existingConfig.PlatformIcon);
                    SelectedPlatformIcon = string.IsNullOrEmpty(savedIcon) ? "series.ico" : savedIcon;
                    if (!CboPlatformIcon_Device.Items.Cast<object>().Any(item => string.Equals(item?.ToString(), SelectedPlatformIcon, StringComparison.OrdinalIgnoreCase)))
                        SelectedPlatformIcon = "series.ico";
                    CboPlatformIcon_Device.SelectedItem = SelectedPlatformIcon;
                    TxtSuggestedIconName_Device.Text = FormatSuggestedIconName(existingConfig.SuggestedIconName);
                    TxtOnlineImageSearchPlatformName_Device.Text = existingConfig.OnlineImageSearchPlatformName ?? string.Empty;

                    if (this.FindName("BtnDelete") is Button btnDelete)
                    {
                        btnDelete.Visibility = Visibility.Visible;
                    }
                }
                else if (isSoftlistTarget)
                {
                    GeneralPlatform.SelectedIndex = 2; // 切換到 Softlist 設定分頁
                    TabSoftlist.Visibility = Visibility.Visible; // 只顯示這一頁

                    if (isSoftlistRoot)
                    {
                        string rootSuffix = existingConfig.PlatformSuffix ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(rootSuffix) && platName.StartsWith("Softlist-", StringComparison.OrdinalIgnoreCase))
                            rootSuffix = platName.Substring("Softlist-".Length);

                        TxtSoftlistCategory.Text = "Softlist";
                        TxtSoftlistCategory.IsReadOnly = true;
                        GridSoftlistRootSuffix.Visibility = Visibility.Visible;
                        PnlSoftlistRootPaths.Visibility = Visibility.Visible;
                        TxtSoftlistXmlRootDir.Text = existingConfig.SoftlistXmlDirectory ?? string.Empty;
                        TxtSoftlistRootRomDir.Text = string.Join(";", existingConfig.ScanDirectories ?? new List<string>());
                        TxtSoftlistRootChdDir.Text = string.Join(";", existingConfig.ChdDirectories ?? new List<string>());
                        // 編輯 Softlist Root 時顯示完整平台名稱，而非內部使用的副名稱。
                        if (LblSoftlistRootSuffix != null)
                            LblSoftlistRootSuffix.Text = LocalizationManager.GetString("APW_PlatformName");
                        TxtSoftlistRootSuffix.Text = platName;
                        TxtSoftlistRootSuffix.IsReadOnly = true;
                    }
                    else
                    {
                        string displayPlatformName = existingConfig.PlatformBaseName ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(displayPlatformName))
                        {
                            displayPlatformName = existingConfig.PlatformName ?? string.Empty;
                            if (displayPlatformName.EndsWith("-SL", StringComparison.OrdinalIgnoreCase))
                                displayPlatformName = displayPlatformName.Substring(0, displayPlatformName.Length - 3);
                        }

                        TxtSoftlistCategory.Text = displayPlatformName;
                        TxtSoftlistCategory.IsReadOnly = true;
                        GridSoftlistRootSuffix.Visibility = Visibility.Collapsed;
                        PnlSoftlistRootPaths.Visibility = Visibility.Collapsed;
                    }

                    string savedIcon = Path.GetFileName(existingConfig.PlatformIcon);
                    SelectedPlatformIcon = string.IsNullOrEmpty(savedIcon) ? "series.ico" : savedIcon;
                    if (!CboPlatformIcon_Softlist.Items.Cast<object>().Any(item => string.Equals(item?.ToString(), SelectedPlatformIcon, StringComparison.OrdinalIgnoreCase)))
                        SelectedPlatformIcon = "series.ico";
                    CboPlatformIcon_Softlist.SelectedItem = SelectedPlatformIcon;
                    TxtSuggestedIconName_Softlist.Text = FormatSuggestedIconName(existingConfig.SuggestedIconName);
                    TxtOnlineImageSearchPlatformName_Softlist.Text = existingConfig.OnlineImageSearchPlatformName ?? string.Empty;
                    ChkAutoCollapseSoftlist.IsChecked = existingConfig.AutoCollapseSoftlist;
                    RdoSoftlistCollapseOneLevel.IsChecked = existingConfig.SoftlistCollapseOneLevel;
                    RdoSoftlistCollapseAll.IsChecked = !existingConfig.SoftlistCollapseOneLevel;
                    UpdateSoftlistCollapseModeVisibility();

                    if (this.FindName("BtnDelete") is Button btnDelete)
                    {
                        btnDelete.Visibility = Visibility.Visible;
                    }
                }
                else if (existingConfig.Category == "大型電玩")
                {
                    GeneralPlatform.SelectedIndex = 1; // 切換到傳統大型電玩分頁
                    if (this.FindName("TabArcade") is TabItem tabArcade)
                    {
                        tabArcade.Visibility = Visibility.Visible; // 🎯 確保大型電玩分頁標籤顯示
                    }

                    CboArcadeType.IsEnabled = false;
                    TxtRomDir.Text = string.Join(";", existingConfig.ScanDirectories);
                    TxtChdDir.Text =
                        string.Equals(existingConfig.PlatformRole, "RaineRoot", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(existingConfig.PlatformRole, "FBNeoRoot", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(existingConfig.ScannerType, "FBNeo", StringComparison.OrdinalIgnoreCase)
                            ? string.Empty
                            : string.Join(";", existingConfig.ChdDirectories);
                    TxtSoftlistXmlDirectory.Text = existingConfig.SoftlistXmlDirectory ?? string.Empty;
                    GridSoftlistXmlDirectory.Visibility =
                        string.Equals(existingConfig.PlatformRole, "SoftlistRoot", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(existingConfig.PlatformBaseName, "Softlist", StringComparison.OrdinalIgnoreCase)
                            ? Visibility.Visible : Visibility.Collapsed;

                    string arcadeBaseName = existingConfig.PlatformBaseName ?? string.Empty;
                    string arcadeSuffix = existingConfig.PlatformSuffix ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(arcadeBaseName))
                    {
                        if (platName.StartsWith("Softlist-", StringComparison.OrdinalIgnoreCase))
                        {
                            arcadeBaseName = "Softlist";
                            if (string.IsNullOrWhiteSpace(arcadeSuffix))
                                arcadeSuffix = platName.Substring("Softlist-".Length);
                        }
                        else if (platName.StartsWith("Arcade-", StringComparison.OrdinalIgnoreCase))
                        {
                            arcadeBaseName = "Arcade";
                            if (string.IsNullOrWhiteSpace(arcadeSuffix))
                                arcadeSuffix = platName.Substring("Arcade-".Length);
                        }
                        else
                        {
                            arcadeBaseName = platName;
                        }
                    }

                    string visibleArcadeType = arcadeBaseName.Equals("Arcade", StringComparison.OrdinalIgnoreCase)
                        ? "MAME" : arcadeBaseName;
                    if (string.Equals(existingConfig.ScannerType, "General", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(existingConfig.PlatformRole, "General", StringComparison.OrdinalIgnoreCase))
                        visibleArcadeType = "General";
                    else if (string.Equals(existingConfig.PlatformRole, "RaineRoot", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(existingConfig.ScannerType, "Raine", StringComparison.OrdinalIgnoreCase))
                        visibleArcadeType = "Raine";
                    else if (string.Equals(existingConfig.PlatformRole, "FBNeoRoot", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(existingConfig.ScannerType, "FBNeo", StringComparison.OrdinalIgnoreCase))
                        visibleArcadeType = "FBNeo";
                    var arcadeTypeItem = CboArcadeType.Items.Cast<ComboBoxItem>()
                        .FirstOrDefault(i => string.Equals(i.Tag?.ToString() ?? i.Content?.ToString(), visibleArcadeType, StringComparison.OrdinalIgnoreCase));
                    if (arcadeTypeItem != null) CboArcadeType.SelectedItem = arcadeTypeItem;
                    TxtArcadePlatformSuffix.Text = arcadeBaseName.Equals("Softlist", StringComparison.OrdinalIgnoreCase)
                        ? arcadeSuffix : platName;
                    // 修改模式禁止變更平台種類與實際平台名稱。
                    TxtArcadePlatformSuffix.IsReadOnly = true;

                    string savedIcon = Path.GetFileName(existingConfig.PlatformIcon);
                    SelectedPlatformIcon = string.IsNullOrEmpty(savedIcon) ? "series.ico" : savedIcon;
                    if (!CboPlatformIcon_Arcade.Items.Cast<object>().Any(item => string.Equals(item?.ToString(), SelectedPlatformIcon, StringComparison.OrdinalIgnoreCase)))
                        SelectedPlatformIcon = "series.ico";
                    CboPlatformIcon_Arcade.SelectedItem = SelectedPlatformIcon;
                    TxtOnlineImageSearchPlatformName_Arcade.Text = existingConfig.OnlineImageSearchPlatformName ?? string.Empty;
                    if (string.Equals(existingConfig.ScannerType, "General", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(existingConfig.PlatformRole, "General", StringComparison.OrdinalIgnoreCase))
                    {
                        LstArcadeGeneralScanFolders.Items.Clear();
                        foreach (var dir in existingConfig.ScanDirectories ?? new List<string>()) LstArcadeGeneralScanFolders.Items.Add(dir);
                        LstArcadeGeneralExtensions.Items.Clear();
                        foreach (var ext in existingConfig.AllowedExtensions ?? new List<string>()) LstArcadeGeneralExtensions.Items.Add(ext);
                        TxtArcadePlatformSuffix.Text = existingConfig.PlatformName;
                    }

                    if (this.FindName("BtnDelete") is Button btnDelete)
                    {
                        btnDelete.Visibility = Visibility.Visible;
                    }
                }
                else
                {
                    GeneralPlatform.SelectedIndex = 0; // 一般平台
                    if (this.FindName("TabGeneral") is TabItem tabGeneral)
                    {
                        tabGeneral.Visibility = Visibility.Visible; // 🎯 確保一般平台分頁標籤顯示
                    }

                    this.Title = LocalizationManager.GetString("APW_EditTitle");
                    TxtPlatformName.Text = existingConfig.PlatformName;
                    TxtPlatformName.IsReadOnly = true;

                    // 📂 載入掃描資料夾到 ListBox
                    LstScanFolders.Items.Clear();
                    if (existingConfig.ScanDirectories != null)
                    {
                        foreach (var dir in existingConfig.ScanDirectories) LstScanFolders.Items.Add(dir);
                    }

                    // 📄 載入允許副檔名到 ListBox
                    LstAllowedExtensions.Items.Clear();
                    if (existingConfig.AllowedExtensions != null)
                    {
                        foreach (var ext in existingConfig.AllowedExtensions) LstAllowedExtensions.Items.Add(ext);
                    }

                    string savedIcon = Path.GetFileName(existingConfig.PlatformIcon);
                    SelectedPlatformIcon = string.IsNullOrEmpty(savedIcon) ? "series.ico" : savedIcon;
                    if (!CboPlatformIcon.Items.Cast<object>().Any(item => string.Equals(item?.ToString(), SelectedPlatformIcon, StringComparison.OrdinalIgnoreCase)))
                        SelectedPlatformIcon = "series.ico";
                    CboPlatformIcon.SelectedItem = SelectedPlatformIcon;
                    TxtOnlineImageSearchPlatformName.Text = existingConfig.OnlineImageSearchPlatformName ?? string.Empty;

                    foreach (ComboBoxItem item in CboCategory.Items)
                    {
                        if (item.Tag?.ToString() == existingConfig.Category)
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
                // 新增平台時，依照來源節點只顯示對應的單一分頁。
                // MainWindow 已先驗證 contextTag；此處仍保留明確判斷，避免錯誤分頁被意外顯示。
                foreach (TabItem tab in GeneralPlatform.Items)
                    tab.Visibility = Visibility.Collapsed;

                contextTag ??= string.Empty;
                if (contextTag.StartsWith("CAT_", StringComparison.OrdinalIgnoreCase))
                {
                    string catName = contextTag.Substring("CAT_".Length);

                    if (catName.Equals("大型電玩", StringComparison.OrdinalIgnoreCase))
                    {
                        TabArcade.Visibility = Visibility.Visible;
                        GeneralPlatform.SelectedItem = TabArcade;
                    }
                    else
                    {
                        TabGeneral.Visibility = Visibility.Visible;
                        GeneralPlatform.SelectedItem = TabGeneral;

                        foreach (ComboBoxItem item in CboCategory.Items)
                        {
                            if (string.Equals(item.Tag?.ToString(), catName, StringComparison.OrdinalIgnoreCase))
                            {
                                CboCategory.SelectedItem = item;
                                break;
                            }
                        }
                    }
                }
                else if (_allPlatforms.Any(p =>
                             string.Equals(p.PlatformName,
                                 contextTag.StartsWith("PLAT_", StringComparison.OrdinalIgnoreCase)
                                     ? contextTag.Substring("PLAT_".Length) : contextTag,
                                 StringComparison.OrdinalIgnoreCase) &&
                             string.Equals(p.PlatformRole, "SoftlistRoot", StringComparison.OrdinalIgnoreCase)) ||
                         IsSoftlistRootName(contextTag.StartsWith("PLAT_", StringComparison.OrdinalIgnoreCase)
                             ? contextTag.Substring("PLAT_".Length) : contextTag))
                {
                    TabSoftlist.Visibility = Visibility.Visible;
                    GeneralPlatform.SelectedItem = TabSoftlist;
                    GridSoftlistRootSuffix.Visibility = Visibility.Collapsed;
                    TxtSoftlistCategory.Text = string.Empty;
                    TxtSoftlistCategory.IsReadOnly = false;
                }
                else if (contextTag.StartsWith("PLAT_", StringComparison.OrdinalIgnoreCase))
                {
                    string platName = contextTag.Substring("PLAT_".Length);
                    bool isThirdLayerContainer =
                        _allPlatforms.Any(p => string.Equals(p.PlatformName, platName, StringComparison.OrdinalIgnoreCase) &&
                            IsSoftlistCategory(p));

                    if (isThirdLayerContainer)
                    {
                        TabDevice.Visibility = Visibility.Visible;
                        GeneralPlatform.SelectedItem = TabDevice;
                        CboDeviceCategory.IsEnabled = false;
                        ChkDeviceManualSettings.IsChecked = false;
                        SetDeviceManualFieldsEnabled(false);

                        foreach (var item in CboDeviceCategory.Items)
                        {
                            if (item is SoftlistCategoryOption option &&
                                string.Equals(option.PlatformName, platName, StringComparison.OrdinalIgnoreCase))
                            {
                                CboDeviceCategory.SelectedItem = item;
                                break;
                            }
                        }
                        UpdateDeviceAutoFieldsFromXml();
                    }
                }

                // 新增平台時的預設圖示處理
                // iconFiles 是 LoadIconList() 內部的區域變數，這裡直接從 ComboBox
                // 判斷目前重新掃描後是否存在預設圖示，避免變數作用域錯誤。
                bool hasSeriesIcon = CboPlatformIcon.Items.Cast<object>()
                    .Any(item => string.Equals(item?.ToString(), "series.ico", StringComparison.OrdinalIgnoreCase));

                if (hasSeriesIcon)
                {
                    CboPlatformIcon.SelectedItem = CboPlatformIcon.Items.Cast<object>()
                        .FirstOrDefault(item => string.Equals(item?.ToString(), "series.ico", StringComparison.OrdinalIgnoreCase));
                    CboPlatformIcon_Softlist.SelectedItem = CboPlatformIcon_Softlist.Items.Cast<object>()
                        .FirstOrDefault(item => string.Equals(item?.ToString(), "series.ico", StringComparison.OrdinalIgnoreCase));
                    CboPlatformIcon_Device.SelectedItem = CboPlatformIcon_Device.Items.Cast<object>()
                        .FirstOrDefault(item => string.Equals(item?.ToString(), "series.ico", StringComparison.OrdinalIgnoreCase));
                }
                else
                {
                    CboPlatformIcon.SelectedIndex = CboPlatformIcon.Items.Count > 0 ? 0 : -1;
                    CboPlatformIcon_Softlist.SelectedIndex = CboPlatformIcon_Softlist.Items.Count > 0 ? 0 : -1;
                    CboPlatformIcon_Device.SelectedIndex = CboPlatformIcon_Device.Items.Count > 0 ? 0 : -1;
                }

                var arcadeDefaultIcon = CboPlatformIcon_Arcade.Items.Cast<object>()
                    .FirstOrDefault(item => string.Equals(item?.ToString(), "series.ico", StringComparison.OrdinalIgnoreCase));
                CboPlatformIcon_Arcade.SelectedItem = arcadeDefaultIcon ?? CboPlatformIcon_Arcade.Items.Cast<object>().FirstOrDefault();
            }

            UpdateIconPreview();
        }

        // 📂 【一般平台】掃描資料夾新增按鈕事件（連接 Windows 檔案總管選取資料夾）
        private void BtnAddFolder_Click(object sender, RoutedEventArgs e)
        {
            // FolderBrowserDialog API is annotated for Windows 6.1+.
            // GPC is a Windows desktop application; keep the analyzer and runtime guard aligned.
            if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1))
                return;

            var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = LocalizationManager.GetString("APW_SelectRomScanFolder")
            };

            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                string selectedPath = dialog.SelectedPath;
                var items = LstScanFolders.Items.Cast<string>().ToList();
                if (!items.Contains(selectedPath, StringComparer.OrdinalIgnoreCase))
                {
                    LstScanFolders.Items.Add(selectedPath);
                }
            }
        }

        // 📂 【一般平台】掃描資料夾刪除按鈕事件
        private void BtnRemoveFolder_Click(object sender, RoutedEventArgs e)
        {
            if (LstScanFolders.SelectedItem != null)
            {
                LstScanFolders.Items.Remove(LstScanFolders.SelectedItem);
            }
            else
            {
                TopmostMessageBox.Show(LocalizationManager.GetString("APW_SelectFolderToRemove"), LocalizationManager.GetString("APW_Notice"), MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        // 📄 【一般平台】允許副檔名新增按鈕事件（彈出小視窗填值）
        private void BtnAddExt_Click(object sender, RoutedEventArgs e)
        {
            Window inputWin = new Window
            {
                Title = LocalizationManager.GetString("APW_AddExtensionTitle"),
                Width = 280,
                Height = 160,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this
            };

            StackPanel panel = new StackPanel { Margin = new Thickness(15) };
            panel.Children.Add(new TextBlock { Text = LocalizationManager.GetString("APW_EnterExtensionPrompt"), Margin = new Thickness(0, 0, 0, 5) });

            TextBox txtInput = new TextBox { Height = 26, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 15) };
            panel.Children.Add(txtInput);

            Button btnOk = new Button { Content = LocalizationManager.GetString("APW_Confirm"), Width = 80, Height = 26, HorizontalAlignment = HorizontalAlignment.Right };
            btnOk.Click += (s, args) => {
                if (!string.IsNullOrWhiteSpace(txtInput.Text))
                {
                    string ext = txtInput.Text.Trim().ToLower();
                    if (!ext.StartsWith(".") && !ext.Equals("noext", StringComparison.OrdinalIgnoreCase))
                    {
                        ext = "." + ext;
                    }

                    var items = LstAllowedExtensions.Items.Cast<string>().ToList();
                    if (!items.Contains(ext, StringComparer.OrdinalIgnoreCase))
                    {
                        LstAllowedExtensions.Items.Add(ext);
                    }
                }
                inputWin.Close();
            };
            panel.Children.Add(btnOk);
            inputWin.Content = panel;

            inputWin.Loaded += (s, args) => txtInput.Focus();
            txtInput.KeyDown += (s, args) => { if (args.Key == Key.Enter) btnOk.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); };

            inputWin.ShowDialog();
        }

        // 📄 【一般平台】允許副檔名刪除按鈕事件
        private void BtnRemoveExt_Click(object sender, RoutedEventArgs e)
        {
            if (LstAllowedExtensions.SelectedItem != null)
            {
                LstAllowedExtensions.Items.Remove(LstAllowedExtensions.SelectedItem);
            }
            else
            {
                TopmostMessageBox.Show(LocalizationManager.GetString("APW_SelectExtensionToRemove"), LocalizationManager.GetString("APW_Notice"), MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void BtnArcadeGeneralAddFolder_Click(object sender, RoutedEventArgs e)
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) return;
            using var dialog = new System.Windows.Forms.FolderBrowserDialog { Description = LocalizationManager.GetString("APW_SelectRomScanFolder") };
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK &&
                !LstArcadeGeneralScanFolders.Items.Cast<string>().Contains(dialog.SelectedPath, StringComparer.OrdinalIgnoreCase))
                LstArcadeGeneralScanFolders.Items.Add(dialog.SelectedPath);
        }

        private void BtnArcadeGeneralRemoveFolder_Click(object sender, RoutedEventArgs e)
        {
            if (LstArcadeGeneralScanFolders.SelectedItem != null) LstArcadeGeneralScanFolders.Items.Remove(LstArcadeGeneralScanFolders.SelectedItem);
        }

        private void BtnArcadeGeneralAddExt_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Window { Title = LocalizationManager.GetString("APW_AddExtensionTitle"), Width = 280, Height = 160, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = this };
            var panel = new StackPanel { Margin = new Thickness(15) };
            panel.Children.Add(new TextBlock { Text = LocalizationManager.GetString("APW_EnterExtensionPrompt"), Margin = new Thickness(0, 0, 0, 5) });
            var input = new TextBox { Height = 26, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 15) };
            panel.Children.Add(input);
            var ok = new Button { Content = LocalizationManager.GetString("APW_Confirm"), Width = 80, Height = 26, HorizontalAlignment = HorizontalAlignment.Right };
            ok.Click += (_, _) => { if (!string.IsNullOrWhiteSpace(input.Text)) { string ext = input.Text.Trim().ToLowerInvariant(); if (!ext.StartsWith(".") && !ext.Equals("noext", StringComparison.OrdinalIgnoreCase)) ext = "." + ext; if (!LstArcadeGeneralExtensions.Items.Cast<string>().Contains(ext, StringComparer.OrdinalIgnoreCase)) LstArcadeGeneralExtensions.Items.Add(ext); } dialog.Close(); };
            panel.Children.Add(ok); dialog.Content = panel; dialog.Loaded += (_, _) => input.Focus(); dialog.ShowDialog();
        }

        private void BtnArcadeGeneralRemoveExt_Click(object sender, RoutedEventArgs e)
        {
            if (LstArcadeGeneralExtensions.SelectedItem != null) LstArcadeGeneralExtensions.Items.Remove(LstArcadeGeneralExtensions.SelectedItem);
        }

        private void SldTranslationFontSize_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            UpdateTranslationFontPreview();
        }

        private void UpdateTranslationFontPreview()
        {
            if (TxtTranslationFontSizeValue != null)
                TxtTranslationFontSizeValue.Text =
                    Math.Round(SldTranslationFontSize.Value).ToString();

            if (TxtTranslationFontPreview != null)
                TxtTranslationFontPreview.FontSize =
                    Math.Max(1, SldTranslationFontSize.Value);
        }

        private void LoadTranslationTargetLanguagePreview()
        {
            try
            {
                string datsFolder =
                    Path.Combine(
                        AppDataPathManager.DataDirectory);

                string aiConfigPath =
                    Path.Combine(
                        datsFolder,
                        "ai_config.json");

                string targetLanguage = string.Empty;

                if (File.Exists(aiConfigPath))
                {
                    string json = File.ReadAllText(aiConfigPath);

                    MainWindow.GameAISettings? settings =
                        System.Text.Json.JsonSerializer.Deserialize<MainWindow.GameAISettings>(json);

                    targetLanguage =
                        settings?.TranslationLanguage?.Trim() ?? string.Empty;
                }

                if (string.IsNullOrWhiteSpace(targetLanguage))
                    targetLanguage = "Chinese";

                if (TranslationFontPreviewSamples.TryGetValue(
                        targetLanguage,
                        out string? sample))
                {
                    TxtTranslationFontPreview.Text = sample;
                }
                else
                {
                    // language.txt 若日後新增語言但尚未加入範例字典，
                    // 至少仍顯示目前的目標語言名稱，不讓預覽空白。
                    TxtTranslationFontPreview.Text = targetLanguage;
                }
            }
            catch
            {
                TxtTranslationFontPreview.Text = LocalizationManager.GetString("APW_PreviewSample");
            }

            UpdateTranslationFontPreview();
        }


        private void SuggestedIconName_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Alt) != ModifierKeys.Alt ||
                sender is not TextBlock suggestedTextBlock)
            {
                return;
            }

            string fileName = Path.GetFileName(suggestedTextBlock.Text?.Trim() ?? string.Empty);
            if (string.IsNullOrWhiteSpace(fileName))
                return;

            try
            {
                // 不論下拉選單是否有此圖示，都先複製完整檔名（含 .ico）到剪貼簿。
                Clipboard.SetText(fileName);

                ComboBox? targetComboBox = suggestedTextBlock.Name switch
                {
                    nameof(TxtSuggestedIconName_Softlist) => CboPlatformIcon_Softlist,
                    nameof(TxtSuggestedIconName_Device) => CboPlatformIcon_Device,
                    _ => null
                };

                // 只有下拉選單確實存在該檔案時才更改平台專屬圖示。
                if (targetComboBox != null)
                {
                    string? matchingIcon = targetComboBox.Items
                        .Cast<object>()
                        .Select(item => item?.ToString())
                        .FirstOrDefault(item => string.Equals(item, fileName, StringComparison.OrdinalIgnoreCase));

                    if (matchingIcon != null)
                        targetComboBox.SelectedItem = matchingIcon;
                }

                e.Handled = true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("取得建議圖示名稱失敗: " + ex.Message);
            }
        }

        private static string FormatSuggestedIconName(string? iconName)
        {
            if (string.IsNullOrWhiteSpace(iconName))
                return string.Empty;

            string fileName = Path.GetFileNameWithoutExtension(iconName.Trim());
            return string.IsNullOrWhiteSpace(fileName) ? string.Empty : fileName + ".ico";
        }

        private string GetCurrentOnlineImageSearchPlatformName()
        {
            return GeneralPlatform.SelectedIndex switch
            {
                0 => TxtOnlineImageSearchPlatformName?.Text ?? string.Empty,
                1 => TxtOnlineImageSearchPlatformName_Arcade?.Text ?? string.Empty,
                2 => TxtOnlineImageSearchPlatformName_Softlist?.Text ?? string.Empty,
                3 => TxtOnlineImageSearchPlatformName_Device?.Text ?? string.Empty,
                _ => string.Empty
            };
        }

        private void ChkAutoCollapseSoftlist_Changed(object sender, RoutedEventArgs e)
        {
            UpdateSoftlistCollapseModeVisibility();
        }

        private void UpdateSoftlistCollapseModeVisibility()
        {
            if (PnlSoftlistCollapseMode == null)
                return;

            // 自動收合選項只屬於第二層 Softlist 主容器。
            // 第三層（*-SL）修改畫面即使觸發 Checked/Unchecked，
            // 也不得重新顯示收合選項。
            if (ChkAutoCollapseSoftlist == null ||
                ChkAutoCollapseSoftlist.Visibility != Visibility.Visible)
            {
                PnlSoftlistCollapseMode.Visibility = Visibility.Collapsed;
                return;
            }

            PnlSoftlistCollapseMode.Visibility =
                ChkAutoCollapseSoftlist.IsChecked == true
                    ? Visibility.Visible
                    : Visibility.Collapsed;
        }

        private void BtnOk_Click(object sender, RoutedEventArgs e)
        {
            // 儲存 Softlist 自動收合偏好；未設定過的舊設定預設為啟用。
            AutoCollapseSoftlist = ChkAutoCollapseSoftlist.IsChecked == true;
            SoftlistCollapseOneLevel = AutoCollapseSoftlist && RdoSoftlistCollapseOneLevel.IsChecked == true;

            // 儲存平台專屬的截圖翻譯字型大小。
            GameTranslationFontSize =
                Math.Clamp(
                    (int)Math.Round(SldTranslationFontSize.Value),
                    (int)TranslationFontSizeMin,
                    (int)TranslationFontSizeMax);

            // 判斷哪個分頁被選中
            if (GeneralPlatform.SelectedIndex == 0) // 一般平台
            {
                if (string.IsNullOrWhiteSpace(TxtPlatformName.Text))
                {
                    TopmostMessageBox.Show(LocalizationManager.GetString("APW_EnterPlatformName"), LocalizationManager.GetString("APW_Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                SelectedCategory = (CboCategory.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "家用主機";
                PlatformName = TxtPlatformName.Text.Trim();
                PlatformBaseName = PlatformName;
                PlatformSuffix = string.Empty;
                PlatformRole = "General";
                ParentPlatformName = string.Empty;

                // 🎯 核心傳出：傳出選中的「純檔名」
                SelectedPlatformIcon = CboPlatformIcon.SelectedItem?.ToString() ?? "series.ico";

                // 從 ListBox 讀取資料夾
                ParsedDirectories = LstScanFolders.Items.Cast<string>()
                                                    .Select(d => d.Trim())
                                                    .Where(d => Directory.Exists(d))
                                                    .ToList();

                // 從 ListBox 讀取副檔名
                ParsedExtensions = LstAllowedExtensions.Items.Cast<string>()
                                                     .Select(ext => ext.Trim().ToLower())
                                                     .Select(ext => ext.StartsWith(".") || ext.Equals("noext", StringComparison.OrdinalIgnoreCase) ? ext : "." + ext)
                                                     .ToList();

                if (ParsedDirectories.Count == 0)
                {
                    TopmostMessageBox.Show(LocalizationManager.GetString("APW_AddExistingScanFolder"), LocalizationManager.GetString("APW_Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }
            else if (GeneralPlatform.SelectedIndex == 1) // 大型電玩
            {
                SelectedCategory = "大型電玩";
                string selectedPlatformKind = (CboArcadeType.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? (CboArcadeType.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "MAME";
                bool isSoftlistKind = selectedPlatformKind.Equals("Softlist", StringComparison.OrdinalIgnoreCase);
                bool isRaineKind = selectedPlatformKind.Equals("Raine", StringComparison.OrdinalIgnoreCase);
                bool isFbNeoKind = selectedPlatformKind.Equals("FBNeo", StringComparison.OrdinalIgnoreCase);
                bool isGeneralKind = selectedPlatformKind.Equals("General", StringComparison.OrdinalIgnoreCase);
                PlatformBaseName = isSoftlistKind ? "Softlist" : (isGeneralKind ? string.Empty : "Arcade");
                if (isGeneralKind)
                {
                    string generalName = TxtArcadePlatformSuffix.Text.Trim();
                    if (string.IsNullOrWhiteSpace(generalName))
                    {
                        TopmostMessageBox.Show(LocalizationManager.GetString("APW_EnterPlatformName"), LocalizationManager.GetString("APW_Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    if (!ValidatePlatformSuffix(generalName)) return;
                    PlatformName = generalName;
                    PlatformBaseName = generalName;
                    PlatformSuffix = string.Empty;
                    PlatformRole = "General";
                    ParentPlatformName = string.Empty;
                    SelectedCategory = "大型電玩";
                    SelectedPlatformIcon = CboPlatformIcon_Arcade.SelectedItem?.ToString() ?? "series.ico";
                    ParsedDirectories = LstArcadeGeneralScanFolders.Items.Cast<string>().Select(d => d.Trim()).Where(Directory.Exists).ToList();
                    ParsedExtensions = LstArcadeGeneralExtensions.Items.Cast<string>().Select(ext => ext.Trim().ToLower()).Select(ext => ext.StartsWith(".") || ext.Equals("noext", StringComparison.OrdinalIgnoreCase) ? ext : "." + ext).ToList();
                    if (ParsedDirectories.Count == 0)
                    {
                        TopmostMessageBox.Show(LocalizationManager.GetString("APW_AddExistingScanFolder"), LocalizationManager.GetString("APW_Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    RomDirectories = ParsedDirectories;
                    RomExtensions = ParsedExtensions;
                    ChdDirectories = new List<string>();
                    ChdExtensions = new List<string>();
                }
                else if (isSoftlistKind)
                {
                    if (_isNewPlatform)
                    {
                        // SL-3.2：新版 Softlist Root 使用使用者輸入的完整名稱，不再固定加上 Softlist- 前綴。
                        // PlatformRole 是新版架構的識別依據；PlatformBaseName 保留實際名稱供既有 UI 欄位相容。
                        string rootPlatformName = TxtArcadePlatformSuffix.Text.Trim();
                        if (string.IsNullOrWhiteSpace(rootPlatformName))
                        {
                            TopmostMessageBox.Show(
                                LocalizationManager.GetString("APW_EnterPlatformName"),
                                LocalizationManager.GetString("APW_Notice"),
                                MessageBoxButton.OK,
                                MessageBoxImage.Warning);
                            return;
                        }

                        if (!ValidatePlatformSuffix(rootPlatformName))
                            return;

                        PlatformName = rootPlatformName;
                        PlatformBaseName = rootPlatformName;
                        PlatformSuffix = string.Empty;
                    }
                    else
                    {
                        // 編輯既有 Softlist Root 時維持原名稱與舊版副名稱資料，不在 SL-3.2 進行遷移。
                        PlatformSuffix = _existingConfig?.PlatformSuffix ?? string.Empty;
                        PlatformName = _existingConfig?.PlatformName ?? string.Empty;
                        PlatformBaseName = _existingConfig?.PlatformBaseName ?? "Softlist";
                    }
                    LblArcadePlatformName.Text = LocalizationManager.GetString("APW_ActualPlatformName");
                }
                else
                {
                    // MAME / Raine / FBNeo 類型使用自由平台名稱；留空時使用各自的預設名稱。
                    string defaultPlatformName = isRaineKind ? "Raine" : (isFbNeoKind ? "FBNeo" : "MAME");
                    PlatformName = _isNewPlatform
                        ? (string.IsNullOrWhiteSpace(TxtArcadePlatformSuffix.Text)
                            ? defaultPlatformName
                            : TxtArcadePlatformSuffix.Text.Trim())
                        : (_existingConfig?.PlatformName ?? TxtArcadePlatformSuffix.Text.Trim());
                    if (_isNewPlatform && !ValidatePlatformSuffix(PlatformName))
                        return;
                    PlatformSuffix = _isNewPlatform ? string.Empty : (_existingConfig?.PlatformSuffix ?? string.Empty);
                }
                if (!isGeneralKind)
                {
                    PlatformRole = isSoftlistKind ? "SoftlistRoot" :
                        (isRaineKind ? "RaineRoot" : (isFbNeoKind ? "FBNeoRoot" : "ArcadeRoot"));
                    ParentPlatformName = string.Empty;
                    SelectedPlatformIcon = CboPlatformIcon_Arcade.SelectedItem?.ToString() ?? "series.ico";
                }

                // 匯出資料到類別層級的屬性，供外部呼叫者讀取
                if (!isGeneralKind)
                {
                    SoftlistXmlDirectory = isSoftlistKind ? TxtSoftlistXmlDirectory.Text.Trim() : (_existingConfig?.SoftlistXmlDirectory ?? string.Empty);
                    RomDirectories = TxtRomDir.Text.Split(';').Select(d => d.Trim()).Where(d => Directory.Exists(d)).ToList();
                    RomExtensions = new List<string> { ".zip" };
                    ChdDirectories = (isRaineKind || isFbNeoKind) ? new List<string>() :
                        TxtChdDir.Text.Split(';').Select(d => d.Trim()).Where(d => Directory.Exists(d)).ToList();
                    ChdExtensions = (isRaineKind || isFbNeoKind) ? new List<string>() : new List<string> { ".chd" };
                }
            }
            else if (GeneralPlatform.SelectedIndex == 2) // 第三頁：Softlist 平台
            {
                string rawName = TxtSoftlistCategory.Text.Trim();
                if (string.IsNullOrWhiteSpace(rawName))
                {
                    TopmostMessageBox.Show(LocalizationManager.GetString("APW_EnterSoftlistName"), LocalizationManager.GetString("APW_Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // 修改既有平台時，必須以載入時的完整平台 metadata 判斷層級，
                // 不可只依賴 PlatformRole（此視窗的輸出屬性預設為 General），
                // 也不可假設新版 Softlist Root 一定以「Softlist」作為名稱前綴。
                // 否則自訂名稱的第二層 Root 會被誤判成第三層，儲存時被改名並斷開子平台關聯。
                bool editingSoftlistRoot =
                    !_isNewPlatform &&
                    _existingConfig != null &&
                    SoftlistPlatformResolver.IsSoftlistRoot(_existingConfig, _allPlatforms);

                if (editingSoftlistRoot)
                {
                    IsSoftlistRootPlatform = true;
                    SoftlistXmlDirectory = TxtSoftlistXmlRootDir.Text.Trim();
                    RomDirectories = TxtSoftlistRootRomDir.Text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(d => d.Trim()).Where(d => !string.IsNullOrWhiteSpace(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    ChdDirectories = TxtSoftlistRootChdDir.Text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(d => d.Trim()).Where(d => !string.IsNullOrWhiteSpace(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    // 第二層 Root 的 ROM / CHD 欄位只保存資料夾路徑，
                    // 不在這裡設定或改寫檔案副檔名。
                    if (!_isNewPlatform && _existingConfig != null)
                    {
                        // 編輯既有第二層 Root 時，完整保留原平台識別資料。
                        // UI 顯示完整平台名稱，但不得把 TxtSoftlistCategory 的固定文字「Softlist」
                        // 當成新平台名稱，也不得覆寫原本 PlatformBaseName。
                        PlatformBaseName = string.IsNullOrWhiteSpace(_existingConfig.PlatformBaseName)
                            ? (_existingConfig.PlatformName ?? _originalPlatformName)
                            : _existingConfig.PlatformBaseName;
                        PlatformSuffix = _existingConfig.PlatformSuffix ?? string.Empty;
                        PlatformName = _existingConfig.PlatformName ?? _originalPlatformName;
                    }
                    else
                    {
                        PlatformBaseName = "Softlist";
                        PlatformSuffix = TxtSoftlistRootSuffix.Text.Trim();
                        if (!ValidatePlatformSuffix(PlatformSuffix))
                            return;
                        PlatformName = BuildRootPlatformName(PlatformBaseName, PlatformSuffix);
                    }
                    PlatformRole = "SoftlistRoot";
                    ParentPlatformName = string.Empty;
                }
                else
                {
                    // 第三層分類名稱以根平台作為命名空間，避免不同 Softlist 根平台的同名分類衝突。
                    PlatformBaseName = rawName;
                    PlatformSuffix = string.Empty;
                    string parentRoot = !_isNewPlatform && !string.IsNullOrWhiteSpace(_existingConfig?.ParentPlatformName)
                        ? _existingConfig.ParentPlatformName
                        : (!string.IsNullOrWhiteSpace(_contextParentPlatformName)
                            ? _contextParentPlatformName
                            : "Softlist");
                    bool isLegacyCategory = !_isNewPlatform &&
                        string.IsNullOrWhiteSpace(_existingConfig?.PlatformRole) &&
                        (_existingConfig?.PlatformName?.EndsWith("-SL", StringComparison.OrdinalIgnoreCase) == true);

                    // 新版第三層名稱採 Root-Category；只有編輯舊版 Legacy 平台時保留原名稱。
                    PlatformName = isLegacyCategory
                        ? _existingConfig!.PlatformName
                        : $"{parentRoot}-{rawName}";
                    PlatformRole = isLegacyCategory ? (_existingConfig?.PlatformRole ?? string.Empty) : "SoftlistCategory";
                    ParentPlatformName = parentRoot;
                }
                SelectedCategory = "大型電玩";
                SelectedPlatformIcon = CboPlatformIcon_Softlist.SelectedItem?.ToString() ?? "series.ico";

                // 第三層分類不直接保存 ROM / CHD 路徑；但編輯第二層 Root 時，
                // 上方已從 Root 路徑欄位讀取設定，必須保留，不能在此清空。
                if (!editingSoftlistRoot)
                {
                    RomDirectories = new List<string>();
                    ChdDirectories = new List<string>();
                }
                RomExtensions = new List<string> { ".zip" };
                ChdExtensions = new List<string> { ".chd" };
            }
            else if (GeneralPlatform.SelectedIndex == 3) // 🌟 第四頁：裝置平台設定
            {
                if (ChkDeviceManualSettings.IsChecked != true)
                    UpdateDeviceAutoFieldsFromXml();

                string deviceName = TxtDeviceName.Text.Trim();
                string xmlPath = TxtDeviceXmlDir.Text.Trim();

                if (string.IsNullOrWhiteSpace(deviceName) || string.IsNullOrWhiteSpace(xmlPath))
                {
                    TopmostMessageBox.Show(LocalizationManager.GetString("APW_SelectDeviceXml"), LocalizationManager.GetString("APW_Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                string thirdLayerBaseName = (CboDeviceCategory.SelectedItem as SoftlistCategoryOption)?.PlatformName ?? "";
                if (string.IsNullOrWhiteSpace(thirdLayerBaseName))
                {
                    TopmostMessageBox.Show(LocalizationManager.GetString("APW_SelectDeviceCategory"), LocalizationManager.GetString("APW_Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // 第四層名稱掛在完整第三層 PlatformName 下，避免跨 Softlist 根平台重名。

                bool isLegacyDevice = !_isNewPlatform &&
                    string.IsNullOrWhiteSpace(_existingConfig?.PlatformRole) &&
                    (_existingConfig?.PlatformName?.EndsWith("-SL", StringComparison.OrdinalIgnoreCase) == true);

                // 新版第四層完整名稱直接接在第三層 PlatformName 後方，不使用 -SL 或舊版 " - " 格式。
                PlatformName = isLegacyDevice
                    ? _existingConfig!.PlatformName
                    : $"{thirdLayerBaseName}-{deviceName}";
                PlatformBaseName = deviceName;
                PlatformSuffix = string.Empty;
                PlatformRole = isLegacyDevice ? (_existingConfig?.PlatformRole ?? string.Empty) : "SoftlistDevice";
                ParentPlatformName = thirdLayerBaseName;
                var parentCategoryConfig = _allPlatforms.FirstOrDefault(p =>
                    string.Equals(p.PlatformName, thirdLayerBaseName, StringComparison.OrdinalIgnoreCase));
                SelectedCategory = parentCategoryConfig?.Category ?? "大型電玩";
                DeviceXmlPath = xmlPath;
                SelectedPlatformIcon = CboPlatformIcon_Device.SelectedItem?.ToString() ?? "series.ico";

                // Device 的 ROM / CHD 子資料夾可能尚未建立；自動組合出的路徑仍必須保存，
                // 因此此處不可用 Directory.Exists() 過濾。
                RomDirectories = TxtDeviceRomDir.Text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                                                     .Select(d => d.Trim())
                                                     .Where(d => !string.IsNullOrWhiteSpace(d))
                                                     .ToList();
                RomExtensions = new List<string> { ".zip" };

                ChdDirectories = TxtDeviceChdDir.Text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                                                       .Select(d => d.Trim())
                                                       .Where(d => !string.IsNullOrWhiteSpace(d))
                                                       .ToList();
                ChdExtensions = new List<string> { ".chd" };
            }

            // 新增與修改都檢查最終名稱重複；修改時排除目前正在編輯的設定物件。
            if (!string.IsNullOrWhiteSpace(PlatformName) &&
                _allPlatforms.Any(p =>
                    p != null &&
                    !ReferenceEquals(p, _existingConfig) &&
                    string.Equals(
                        (p.PlatformName ?? string.Empty).Trim(),
                        PlatformName.Trim(),
                        StringComparison.OrdinalIgnoreCase)))
            {
                TopmostMessageBox.Show(
                    LocalizationManager.GetString("APW_PlatformAlreadyExists"),
                    LocalizationManager.GetString("APW_Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            this.DialogResult = true;
            this.Close();
        }

        private static string ResolveContextParentPlatformNameForOption(
            CustomPlatformConfig category,
            List<CustomPlatformConfig> platforms)
        {
            if (!string.IsNullOrWhiteSpace(category.ParentPlatformName))
                return category.ParentPlatformName;
            return "Softlist";
        }

        private static bool IsSoftlistRootName(string? platformName)
        {
            if (string.IsNullOrWhiteSpace(platformName)) return false;
            return platformName.Equals("Softlist", StringComparison.OrdinalIgnoreCase) ||
                   (platformName.StartsWith("Softlist-", StringComparison.OrdinalIgnoreCase) &&
                    !platformName.EndsWith("-SL", StringComparison.OrdinalIgnoreCase));
        }

        private bool IsSoftlistCategory(CustomPlatformConfig platform)
        {
            return SoftlistPlatformResolver.IsSoftlistCategory(platform, _allPlatforms);
        }

        private static string ResolveContextParentPlatformName(string? contextTag, List<CustomPlatformConfig> platforms)
        {
            if (string.IsNullOrWhiteSpace(contextTag)) return string.Empty;
            string name = contextTag.StartsWith("PLAT_", StringComparison.OrdinalIgnoreCase)
                ? contextTag.Substring("PLAT_".Length)
                : contextTag;
            var config = platforms.FirstOrDefault(p =>
                string.Equals(p.PlatformName, name, StringComparison.OrdinalIgnoreCase));
            if (config == null) return IsSoftlistRootName(name) ? name : string.Empty;
            var resolution = SoftlistPlatformResolver.Resolve(config, platforms);
            if (resolution.PlatformLayer == SoftlistPlatformResolver.Layer.Root ||
                resolution.PlatformLayer == SoftlistPlatformResolver.Layer.Category)
                return config.PlatformName ?? string.Empty;
            return resolution.ParentPlatformName;
        }

        private static string BuildRootPlatformName(string baseName, string suffix)
        {
            string cleanBase = (baseName ?? string.Empty).Trim();
            string cleanSuffix = (suffix ?? string.Empty).Trim();
            return string.IsNullOrWhiteSpace(cleanSuffix) ? cleanBase : $"{cleanBase}-{cleanSuffix}";
        }

        private bool ValidatePlatformSuffix(string suffix)
        {
            if (string.IsNullOrWhiteSpace(suffix))
                return true;

            if (suffix == "." || suffix == ".." ||
                suffix.Contains('/') || suffix.Contains('\\') ||
                suffix.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                suffix.Contains(" - ", StringComparison.Ordinal) ||
                suffix.EndsWith(".", StringComparison.Ordinal))
            {
                TopmostMessageBox.Show(
                    LocalizationManager.GetString("APW_InvalidPlatformSuffix"),
                    LocalizationManager.GetString("APW_Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return false;
            }

            return true;
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            this.DialogResult = false;
            this.Close();
        }

        private void BtnDelete_Click(object sender, RoutedEventArgs e)
        {
            var result = TopmostMessageBox.Show(LocalizationManager.GetString("APW_DeleteConfirmMessage"), LocalizationManager.GetString("APW_DeleteConfirmTitle"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (result == MessageBoxResult.Yes)
            {
                IsDeleted = true;
                this.DialogResult = true;
                this.Close();
            }
        }

        /// <summary>
        /// 重新掃描icons/platforms 資料夾，更新所有平台圖示下拉選單。
        /// refresh 時會盡量保留目前各分頁已選取的圖示。
        /// </summary>
        private void LoadIconList()
        {
            try
            {
                string? selectedGeneral = CboPlatformIcon?.SelectedItem?.ToString();
                string? selectedArcade = CboPlatformIcon_Arcade?.SelectedItem?.ToString();
                string? selectedSoftlist = CboPlatformIcon_Softlist?.SelectedItem?.ToString();
                string? selectedDevice = CboPlatformIcon_Device?.SelectedItem?.ToString();

                string iconsDir = Path.Combine(AppDataPathManager.IconsDirectory, "platforms");
                if (!Directory.Exists(iconsDir)) Directory.CreateDirectory(iconsDir);
                if (Directory.GetFiles(iconsDir, "*.ico").Length == 0)
                    iconsDir = Path.Combine(AppDataPathManager.ProgramIconsDirectory, "platforms");
                var iconFiles = new List<string>();

                if (Directory.Exists(iconsDir))
                {
                    iconFiles = Directory.GetFiles(iconsDir, "*.ico")
                                         .Select(Path.GetFileName)
                                         .Where(f => !string.IsNullOrWhiteSpace(f))
                                         .Cast<string>()
                                         .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                                         .ToList();
                }

                // 內嵌 series.ico 永遠保留為平台預設選項，即使資料夾有其他自訂圖示。
                if (!iconFiles.Any(f => string.Equals(f, "series.ico", StringComparison.OrdinalIgnoreCase)))
                    iconFiles.Insert(0, "series.ico");

                CboPlatformIcon!.ItemsSource = iconFiles;
                CboPlatformIcon_Arcade!.ItemsSource = iconFiles;
                CboPlatformIcon_Softlist!.ItemsSource = iconFiles;
                CboPlatformIcon_Device!.ItemsSource = iconFiles;

                RestoreIconSelection(CboPlatformIcon, selectedGeneral, "series.ico");
                RestoreIconSelection(CboPlatformIcon_Arcade, selectedArcade, "series.ico");
                RestoreIconSelection(CboPlatformIcon_Softlist, selectedSoftlist, "series.ico");
                RestoreIconSelection(CboPlatformIcon_Device, selectedDevice, "series.ico");

                UpdateIconPreview();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("重新掃描 icons 失敗: " + ex.Message);
            }
        }

        private static void RestoreIconSelection(ComboBox comboBox, string? previousSelection, string defaultIcon)
        {
            if (comboBox == null || comboBox.Items.Count == 0)
                return;

            if (!string.IsNullOrWhiteSpace(previousSelection))
            {
                var match = comboBox.Items.Cast<object>()
                    .FirstOrDefault(item => string.Equals(item?.ToString(), previousSelection, StringComparison.OrdinalIgnoreCase));

                if (match != null)
                {
                    comboBox.SelectedItem = match;
                    return;
                }
            }

            var defaultMatch = comboBox.Items.Cast<object>()
                .FirstOrDefault(item => string.Equals(item?.ToString(), defaultIcon, StringComparison.OrdinalIgnoreCase));

            comboBox.SelectedItem = defaultMatch ?? comboBox.Items[0];
        }

        private void BtnRefreshIcons_Click(object sender, RoutedEventArgs e)
        {
            LoadIconList();
        }

        private void BtnOpenPlatformIconFolder_Click(object sender, RoutedEventArgs e)
        {
            string iconDirectory = Path.Combine(AppDataPathManager.IconsDirectory, "platforms");
            if (!ConfiguredFolderBrowser.Open(iconDirectory, out string errorMessage))
            {
                TopmostMessageBox.Show(
                    errorMessage,
                    LocalizationManager.GetString("DialogTitleOpenImageFolder"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void BtnOpenPlatformIconsFolder_Click(object sender, RoutedEventArgs e)
        {
            string folderPath = Path.Combine(AppDataPathManager.IconsDirectory, "platforms");
            if (!ConfiguredFolderBrowser.Open(folderPath, out string errorMessage))
            {
                MessageBox.Show(errorMessage, LocalizationManager.GetString("APW_PlatformIcon"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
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

                string selectedIcon = CboPlatformIcon_Arcade.SelectedItem?.ToString() ?? "series.ico";
                string defaultIcon = (CboArcadeType.Text == "MAME") ? "Mame.ico" : "mess.ico";

                UpdateImageSource(ImgIconPreview_Arcade, selectedIcon, defaultIcon);
            }
            else if (currentIndex == 2) // 🎯 Softlist 分頁的預覽圖示更新
            {
                if (ImgIconPreview_Softlist == null || CboPlatformIcon_Softlist == null) return;

                string selectedIcon = CboPlatformIcon_Softlist.SelectedItem?.ToString() ?? "series.ico";
                UpdateImageSource(ImgIconPreview_Softlist, selectedIcon, "series.ico");
            }
            else if (currentIndex == 3) // 🎯 裝置平台分頁的預覽圖示更新
            {
                if (ImgIconPreview_Device == null || CboPlatformIcon_Device == null) return;

                string selectedIcon = CboPlatformIcon_Device.SelectedItem?.ToString() ?? "series.ico";
                UpdateImageSource(ImgIconPreview_Device, selectedIcon, "series.ico");
            }
        }

        private void UpdateImageSource(System.Windows.Controls.Image targetImage, string? fileName, string defaultIcon)
        {
            try
            {
                string iconsFolder = Path.Combine(AppDataPathManager.IconsDirectory, "platforms");

                string localPath = string.IsNullOrEmpty(fileName)
                    ? Path.Combine(iconsFolder, defaultIcon)
                    : Path.Combine(iconsFolder, fileName);

                var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                bitmap.BeginInit();
                if (File.Exists(localPath))
                    bitmap.UriSource = new Uri(localPath);
                else
                    bitmap.UriSource = new Uri("pack://application:,,,/UI/icons/series.ico", UriKind.Absolute);
                bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                targetImage.Source = bitmap;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("無法載入圖示: " + ex.Message);
            }
        }

        private void CboArcadeType_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (GridSoftlistXmlDirectory != null)
                GridSoftlistXmlDirectory.Visibility = CboArcadeType.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            if (CboPlatformIcon_Arcade == null) return;

            string selectedKind = CboArcadeType.SelectedItem is ComboBoxItem item ? item.Tag?.ToString() ?? item.Content?.ToString() ?? "MAME" : "MAME";
            bool isSoftlistKind = selectedKind.Equals("Softlist", StringComparison.OrdinalIgnoreCase);
            bool isRaineKind = selectedKind.Equals("Raine", StringComparison.OrdinalIgnoreCase);
            bool isFbNeoKind = selectedKind.Equals("FBNeo", StringComparison.OrdinalIgnoreCase);
            bool isGeneralKind = selectedKind.Equals("General", StringComparison.OrdinalIgnoreCase);
            if (GridArcadeChdDirectory != null)
                GridArcadeChdDirectory.Visibility = (isRaineKind || isFbNeoKind) ? Visibility.Collapsed : Visibility.Visible;
            if (PnlArcadeGeneralPaths != null)
                PnlArcadeGeneralPaths.Visibility = isGeneralKind ? Visibility.Visible : Visibility.Collapsed;
            if (PnlArcadeScannerPaths != null)
                PnlArcadeScannerPaths.Visibility = isGeneralKind ? Visibility.Collapsed : Visibility.Visible;
            // MAME 與 Softlist 都使用「平台名稱」作為欄位標籤；
            // 提示文字顯示在欄位下方，不可取代欄位標籤。
            if (LblArcadePlatformName != null)
                LblArcadePlatformName.Text = LocalizationManager.GetString("APW_ActualPlatformName");

            if (TxtArcadePlatformSuffix != null)
                TxtArcadePlatformSuffix.ToolTip = LocalizationManager.GetString("APW_ActualPlatformName");

            // MAME 可留空並使用預設名稱；Softlist 必須輸入完整平台名稱。
            if (TxtArcadePlatformNameHint != null)
            {
                TxtArcadePlatformNameHint.Text = LocalizationManager.GetString(
                    isSoftlistKind ? "APW_SoftlistRootNameRequiredHint" : "APW_CustomPlatformName");
                TxtArcadePlatformNameHint.Visibility = isGeneralKind ? Visibility.Collapsed : Visibility.Visible;
            }

            string targetIcon = "series.ico";

            var match = CboPlatformIcon_Arcade.Items.Cast<object>()
                                                .FirstOrDefault(item => string.Equals(item?.ToString(), targetIcon, StringComparison.OrdinalIgnoreCase));

            if (match != null)
            {
                CboPlatformIcon_Arcade.SelectedItem = match;
            }
            else
            {
                CboPlatformIcon_Arcade.SelectedIndex = 0;
            }

            UpdateIconPreview();
        }

        private void TabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.Source is System.Windows.Controls.TabControl)
            {
                UpdateIconPreview();
            }
        }

        private void CboPlatformIcon_Device_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CboPlatformIcon_Device.SelectedItem is string selectedIcon)
            {
                SelectedPlatformIcon = selectedIcon;
                string localPath = Path.Combine(AppDataPathManager.IconsDirectory, "platforms", selectedIcon);
                if (!File.Exists(localPath))
                    localPath = Path.Combine(AppDataPathManager.ProgramIconsDirectory, "platforms", selectedIcon);

                if (!File.Exists(localPath))
                    localPath = Path.Combine(AppDataPathManager.ProgramIconsDirectory, "platforms", Path.GetFileName(localPath));
                if (File.Exists(localPath) && ImgIconPreview_Device != null)
                {
                    try
                    {
                        var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                        bitmap.BeginInit();
                        bitmap.UriSource = new Uri(localPath);
                        bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                        bitmap.EndInit();
                        ImgIconPreview_Device.Source = bitmap;
                    }
                    catch
                    {
                        // 忽略載入錯誤
                    }
                }
            }
        }

        private void SetDeviceManualFieldsEnabled(bool enabled)
        {
            TxtDeviceName.IsEnabled = enabled;
            TxtDeviceRomDir.IsEnabled = enabled;
            TxtDeviceChdDir.IsEnabled = enabled;

            // XML 位置永遠可選；手動模式只控制裝置名稱與 ROM / CHD 位置。
            if (this.FindName("BtnBrowseDeviceRomDir") is Button romButton)
                romButton.IsEnabled = enabled;
            if (this.FindName("BtnBrowseDeviceChdDir") is Button chdButton)
                chdButton.IsEnabled = enabled;
        }

        private void ChkDeviceManualSettings_Changed(object sender, RoutedEventArgs e)
        {
            bool manual = ChkDeviceManualSettings.IsChecked == true;
            SetDeviceManualFieldsEnabled(manual);

            if (!manual)
                UpdateDeviceAutoFieldsFromXml();
        }

        private void CboDeviceCategory_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ChkDeviceManualSettings != null && ChkDeviceManualSettings.IsChecked != true)
                UpdateDeviceAutoFieldsFromXml();
        }

        private void TxtDeviceXmlDir_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (ChkDeviceManualSettings != null && ChkDeviceManualSettings.IsChecked != true)
                UpdateDeviceAutoFieldsFromXml();
        }

        private CustomPlatformConfig? GetDeviceParentRootConfig()
        {
            string categoryPlatformName =
                (CboDeviceCategory.SelectedItem as SoftlistCategoryOption)?.PlatformName ?? string.Empty;
            if (string.IsNullOrWhiteSpace(categoryPlatformName))
                return null;

            var categoryConfig = _allPlatforms.FirstOrDefault(p =>
                string.Equals(p.PlatformName, categoryPlatformName, StringComparison.OrdinalIgnoreCase));
            if (categoryConfig == null)
                return null;

            string rootName = categoryConfig.ParentPlatformName ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(rootName))
            {
                var directRoot = _allPlatforms.FirstOrDefault(p =>
                    string.Equals(p.PlatformName, rootName, StringComparison.OrdinalIgnoreCase) &&
                    SoftlistPlatformResolver.IsSoftlistRoot(p, _allPlatforms));
                if (directRoot != null)
                    return directRoot;
            }

            // 舊版 metadata 缺失時，僅在能唯一辨識 Root 的情況下沿用相容路徑。
            var roots = _allPlatforms.Where(p =>
                SoftlistPlatformResolver.IsSoftlistRoot(p, _allPlatforms)).ToList();
            return roots.Count == 1 ? roots[0] : null;
        }

        private void UpdateDeviceAutoFieldsFromXml()
        {
            if (_deviceAutoFillUpdating || ChkDeviceManualSettings?.IsChecked == true)
                return;

            _deviceAutoFillUpdating = true;
            try
            {
                string xmlPath = TxtDeviceXmlDir.Text.Trim();
                string deviceName = string.IsNullOrWhiteSpace(xmlPath)
                    ? string.Empty
                    : Path.GetFileNameWithoutExtension(xmlPath);

                TxtDeviceName.Text = deviceName;

                var rootConfig = GetDeviceParentRootConfig();
                var romPaths = new List<string>();
                var chdPaths = new List<string>();
                if (!string.IsNullOrWhiteSpace(deviceName) && rootConfig != null)
                {
                    if (rootConfig.ScanDirectories != null)
                    {
                        romPaths = rootConfig.ScanDirectories
                            .Where(path => !string.IsNullOrWhiteSpace(path))
                            .Select(path => Path.Combine(path, deviceName))
                            .ToList();
                    }

                    if (rootConfig.ChdDirectories != null)
                    {
                        chdPaths = rootConfig.ChdDirectories
                            .Where(path => !string.IsNullOrWhiteSpace(path))
                            .Select(path => Path.Combine(path, deviceName))
                            .ToList();
                    }
                }

                TxtDeviceRomDir.Text = string.Join(";", romPaths);
                TxtDeviceChdDir.Text = string.Join(";", chdPaths);
            }
            finally
            {
                _deviceAutoFillUpdating = false;
            }
        }

        private void BtnBrowseDeviceXml_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFile(
                TxtDeviceXmlDir.Text,
                LocalizationManager.GetString("APW_XmlFileFilter"),
                LocalizationManager.GetString("APW_SelectDeviceXmlFile"));

            if (selectedPath != null)
            {
                TxtDeviceXmlDir.Text = selectedPath;

                string fileNameWithoutExt =
                    Path.GetFileNameWithoutExtension(selectedPath);

                TxtDeviceName.Text = fileNameWithoutExt;
            }
        }
        private void BtnBrowseSoftlistXmlRootDir_Click(object sender, RoutedEventArgs e)
        {
            string? path = PathBrowserHelper.BrowseFolder(TxtSoftlistXmlRootDir.Text, LocalizationManager.GetString("APW_SelectSoftlistXmlFolder"));
            if (path != null) TxtSoftlistXmlRootDir.Text = path;
        }
        private void BtnBrowseSoftlistRootRomDir_Click(object sender, RoutedEventArgs e)
        {
            string? path = PathBrowserHelper.BrowseFolder(TxtSoftlistRootRomDir.Text, LocalizationManager.GetString("APW_SelectArcadeRomFolder"));
            if (path != null) TxtSoftlistRootRomDir.Text = path;
        }
        private void BtnBrowseSoftlistRootChdDir_Click(object sender, RoutedEventArgs e)
        {
            string? path = PathBrowserHelper.BrowseFolder(TxtSoftlistRootChdDir.Text, LocalizationManager.GetString("APW_SelectArcadeChdFolder"));
            if (path != null) TxtSoftlistRootChdDir.Text = path;
        }

        private void BtnBrowseSoftlistXmlDirectory_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFolder(
                TxtSoftlistXmlDirectory.Text,
                LocalizationManager.GetString("APW_SelectSoftlistXmlFolder"));
            if (selectedPath != null)
                TxtSoftlistXmlDirectory.Text = selectedPath;
        }

        // 🕹️ 大型電玩 ROM 資料夾瀏覽按鈕事件
        private void BtnBrowseRomDir_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFolder(
                TxtRomDir.Text,
                LocalizationManager.GetString("APW_SelectArcadeRomFolder"));

            if (selectedPath != null)
                TxtRomDir.Text = selectedPath;
        }

        // 🕹️ 大型電玩 CHD 資料夾瀏覽按鈕事件
        private void BtnBrowseChdDir_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFolder(
                TxtChdDir.Text,
                LocalizationManager.GetString("APW_SelectArcadeChdFolder"));

            if (selectedPath != null)
                TxtChdDir.Text = selectedPath;
        }
        // 🌟 第四頁裝置平台 ROM 資料夾瀏覽按鈕事件
        private void BtnBrowseDeviceRomDir_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFolder(
                TxtDeviceRomDir.Text,
                LocalizationManager.GetString("APW_SelectDeviceRomFolder"));

            if (selectedPath != null)
                TxtDeviceRomDir.Text = selectedPath;
        }

        // 🌟 第四頁裝置平台 CHD 資料夾瀏覽按鈕事件
        private void BtnBrowseDeviceChdDir_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFolder(
                TxtDeviceChdDir.Text,
                LocalizationManager.GetString("APW_SelectDeviceChdFolder"));

            if (selectedPath != null)
                TxtDeviceChdDir.Text = selectedPath;
        }
    }
}
