using Microsoft.Win32;
using QuickPlayCSharp.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static QuickPlayCSharp.UI.MainWindow;
using QuickPlayCSharp.Core;

namespace QuickPlayCSharp.UI
{
    public partial class SettingsWindow : Window
    {
        // 引用 MainWindow 傳過來的全域平台資料庫
        private List<CustomPlatformConfig> _allPlatforms;
        private CustomPlatformConfig? _selectedPlatform = null;
        private Emulator? _selectedEmulator = null;
        private readonly List<GameRom> _allScannedRoms;

        // 🌟【新增安全防線】：記錄這個視窗內有沒有發生過任何異動（包含排序、新增、刪除、修改）
        private bool _hasChanges = false;

        // 程式因儲存而重新選取同一個模擬器時，避免重複顯示「模擬器使用中」警告。
        private bool _suppressInUseSelectionWarning = false;

        public SettingsWindow(
            List<CustomPlatformConfig> platforms,
            List<GameRom> allScannedRoms,
            bool hasInitialChanges = false)
        {
            InitializeComponent();
            _allPlatforms = platforms;
            _allScannedRoms = allScannedRoms ?? new List<GameRom>();
            _hasChanges = hasInitialChanges;
            LoadPlatformComboBox();

            // ====================================================================
            // 🎯【智慧連動接收防線】：一開窗立刻解析從 MainWindow 傳來的平台名稱！
            // ====================================================================
            this.Loaded += (s, e) =>
            {
                if (this.Tag is string targetPlatformName && !string.IsNullOrEmpty(targetPlatformName))
                {
                    // 使用實際 PlatformName 比對，不移除 -SL，避免不同 Softlist 根節點
                    // 或名稱相近的平台被錯誤選取。
                    for (int i = 0; i < CboPlatformSelect.Items.Count; i++)
                    {
                        var item = CboPlatformSelect.Items[i] as ComboBoxItem;
                        string itemPlatformName = item?.Tag?.ToString()?.Trim() ?? string.Empty;
                        if (string.Equals(itemPlatformName, targetPlatformName.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            // 🚀 物理指針直接咬死！讓預設值與主視窗左側選取的平台 100% 保持一致
                            CboPlatformSelect.SelectedIndex = i;
                            break;
                        }
                    }

                    // 由左側平台樹呼叫時，平台已由呼叫端指定，不允許在此切換平台。
                    CboPlatformSelect.IsEnabled = false;
                }
            };

            // 🌟 監聽視窗關閉事件：不論玩家點右下角關閉還是右上角的 X，只要有改過東西，就強制作戰同步
            this.Closing += SettingsWindow_Closing;
        }

        // 初始化平台的下拉選單
        private void LoadPlatformComboBox()
        {
            CboPlatformSelect.Items.Clear();

            // 新版 Softlist 的 Root / Category 是容器，不提供模擬器設定；
            // 舊版 Root 維持原有行為，Category 則沿用既有隱藏規則。
            var selectablePlatforms = _allPlatforms
                .Where(p => p != null && !string.IsNullOrWhiteSpace(p.PlatformName))
                .Where(p =>
                {
                    var resolution = SoftlistPlatformResolver.Resolve(p, _allPlatforms);

                    if (resolution.Version == SoftlistPlatformResolver.Architecture.Modern &&
                        resolution.PlatformLayer == SoftlistPlatformResolver.Layer.Category)
                        return false;

                    // 舊版第三層仍維持原本不出現在模擬器設定清單的規則。
                    if (resolution.Version == SoftlistPlatformResolver.Architecture.Legacy &&
                        resolution.PlatformLayer == SoftlistPlatformResolver.Layer.Category)
                        return false;

                    return true;
                })
                .GroupBy(p => p.PlatformName.Trim(), StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(p => p.PlatformName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var platform in selectablePlatforms)
            {
                string platformName = platform.PlatformName.Trim();

                // 右側模擬器管理中心顯示完整 PlatformName，
                // 方便辨識不同 Softlist Root 底下名稱相同的 Device。
                CboPlatformSelect.Items.Add(new ComboBoxItem
                {
                    Content = platformName,
                    Tag = platformName
                });
            }

            if (CboPlatformSelect.Items.Count > 0)
            {
                CboPlatformSelect.SelectedIndex = 0;
            }
        }
        // 當切換平台類型下拉選單時
        private void CboPlatformSelect_SelectionChanged(
            object sender,
            SelectionChangedEventArgs e)
        {
            if (CboPlatformSelect.SelectedItem == null)
                return;

            string selectedPlatformName =
                (CboPlatformSelect.SelectedItem as ComboBoxItem)?.Tag?.ToString()?.Trim()
                ?? CboPlatformSelect.SelectedItem.ToString()!.Trim();

            // ============================================================
            // 🎯 只尋找目前下拉選單真正允許選擇的平台
            // ============================================================
            _selectedPlatform = _allPlatforms.Find(p =>
            {
                if (p == null ||
                    string.IsNullOrWhiteSpace(p.PlatformName))
                {
                    return false;
                }

                string platformName =
                    p.PlatformName.Trim();

                var resolution = SoftlistPlatformResolver.Resolve(p, _allPlatforms);

                if (resolution.PlatformLayer == SoftlistPlatformResolver.Layer.Category)
                    return false;

                return platformName.Equals(
                    selectedPlatformName,
                    StringComparison.OrdinalIgnoreCase);
            });

            RefreshEmulatorList();
        }
        // 刷新左下角的模擬器清單
        private void RefreshEmulatorList()
        {
            // 🎯【強制破壞性刷新】：先清空，迫使 WPF 斷開快取，才能百分之百感應到 List 內部的順序改變！
            LstEmulators.ItemsSource = null;
            if (_selectedPlatform != null)
            {
                LstEmulators.DisplayMemberPath = "EmulatorName"; // 確保繫結正確
                LstEmulators.ItemsSource = _selectedPlatform.Emulators;
            }
            GridDetails.IsEnabled = false; // 先把右邊鎖定
            ClearDetailsFields();
        }

        // 點擊清單中的模擬器項目（載入進行編輯）
        private void LstEmulators_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (LstEmulators.SelectedItem is Emulator emu)
            {
                _selectedEmulator = emu;
                GridDetails.IsEnabled = true; // 解鎖右邊表格

                // 若有遊戲仍指定此模擬器作為執行模擬器，禁止刪除及修改名稱。
                int assignedGameCount = GetAssignedGameCount(emu);
                bool isInUse = assignedGameCount > 0;
                BtnDeleteEmu.IsEnabled = !isInUse;
                TxtEmuName.IsEnabled = !isInUse;

                if (isInUse && !_suppressInUseSelectionWarning)
                {
                    TopmostMessageBox.Show(
                        string.Format(LocalizationManager.GetString("SettingsEmulatorInUse"), emu.EmulatorName, assignedGameCount),
                        LocalizationManager.GetString("SettingsConfirmTitle"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }

                // 填入右邊對照
                ChkUseShell.IsChecked = emu.UseShellExecute ?? false; // 🌟 預設勾選防線

                // 將數值填入右邊
                TxtEmuName.Text = emu.EmulatorName;
                TxtEmuPath.Text = emu.ExecutablePath;
                TxtEmuArgs.Text = emu.BaseArguments;
                ChkMount.IsChecked = emu.MountDiscBeforeRun;
                ChkUnmount.IsChecked = emu.UnmountDiscAfterExit;
                ChkUnmount.IsChecked = emu.UnmountDiscAfterExit;
                ChkJoy2Key.IsChecked = emu.LaunchJoy2Key;
                // 🎯【全新加入】：自動化命令列文字框資料回填防線
                TxtMountCommand.Text = emu.MountCommand ?? string.Empty;
                TxtUnmountCommand.Text = emu.UnmountCommand ?? string.Empty;
                TxtJoyToKeyCommand.Text = emu.JoyToKeyCommand ?? string.Empty;
                ChkUseShortcut.IsChecked = emu.UseShortcutLaunch; // 讀取狀態

                // 🎯【前導介面設定】：GameWindowName 不為空即代表使用前導介面。
                TxtGameWindowName.Text = emu.GameWindowName ?? string.Empty;
                ChkEmulatorIsLauncher.IsChecked =
                    !string.IsNullOrWhiteSpace(emu.GameWindowName);
                ChkEmulatorIsLauncher_Changed(
                    ChkEmulatorIsLauncher,
                    new RoutedEventArgs());

                // 🎯 多視窗截圖合併設定
                ChkMergeMultipleWindowsForScreenshot.IsChecked =
                    emu.MergeMultipleWindowsForScreenshot;

                // 🚨【關鍵】：手動觸發一次狀態更新，確保 UI 狀態與資料同步
                ChkUseShortcut_Changed(ChkUseShortcut, new RoutedEventArgs());
            }
            else
            {
                _selectedEmulator = null;
                GridDetails.IsEnabled = false;
                BtnDeleteEmu.IsEnabled = false;
                TxtEmuName.IsEnabled = false;
                ClearDetailsFields();
            }
        }

        // 🔼 點擊「上移」模擬器按鈕
        private void BtnMoveUp_Click(object sender, RoutedEventArgs e)
        {
            var selectedEmu = LstEmulators.SelectedItem as Emulator;
            if (selectedEmu == null || _selectedPlatform == null || _selectedPlatform.Emulators == null) return;

            int currentIndex = _selectedPlatform.Emulators.IndexOf(selectedEmu);
            if (currentIndex <= 0) return; // 已經在最頂端了

            // 實體置換順序
            _selectedPlatform.Emulators.RemoveAt(currentIndex);
            _selectedPlatform.Emulators.Insert(currentIndex - 1, selectedEmu);

            _hasChanges = true; // 標記異動

            // 強制刷新介面並維持選取狀態
            RefreshEmulatorList();
            LstEmulators.SelectedItem = selectedEmu;
            LstEmulators.Focus();
        }

        // 🔽 點擊「下移」模擬器按鈕
        private void BtnMoveDown_Click(object sender, RoutedEventArgs e)
        {
            var selectedEmu = LstEmulators.SelectedItem as Emulator;
            if (selectedEmu == null || _selectedPlatform == null || _selectedPlatform.Emulators == null) return;

            int currentIndex = _selectedPlatform.Emulators.IndexOf(selectedEmu);
            if (currentIndex < 0 || currentIndex >= _selectedPlatform.Emulators.Count - 1) return; // 已經在最底端了

            // 實體置換順序
            _selectedPlatform.Emulators.RemoveAt(currentIndex);
            _selectedPlatform.Emulators.Insert(currentIndex + 1, selectedEmu);

            _hasChanges = true; // 標記異動

            // 強制刷新介面並維持選取狀態
            RefreshEmulatorList();
            LstEmulators.SelectedItem = selectedEmu;
            LstEmulators.Focus();
        }

        // 點擊「增加模擬器」
        private void BtnAddEmu_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedPlatform == null)
            {
                TopmostMessageBox.Show(LocalizationManager.GetString("SettingsSelectPlatformRequired"));
                return;
            }

            // 新增一個乾淨的模擬器
            Emulator newEmu = new Emulator(LocalizationManager.GetString("SettingsNewEmulator"), "", "\"%ROM%\"", _selectedPlatform.PlatformName);
            _selectedPlatform.Emulators.Add(newEmu);
            newEmu.UseShellExecute = false; // 🌟 新增時預設為 true

            _hasChanges = true; // 標記異動

            RefreshEmulatorList();
            LstEmulators.SelectedItem = newEmu; // 自動選取它，讓使用者直接去右邊編輯
        }

        // 計算目前仍將指定模擬器作為執行模擬器的遊戲數量。
        private int GetAssignedGameCount(Emulator emu)
        {
            if (emu == null || _allScannedRoms == null)
                return 0;

            return _allScannedRoms.Count(rom =>
                rom?.Emulator != null &&
                (rom.Emulator.Id == emu.Id ||
                 (string.Equals(rom.Platform, emu.Platform, StringComparison.OrdinalIgnoreCase) &&
                  string.Equals(rom.Emulator.EmulatorName, emu.EmulatorName, StringComparison.OrdinalIgnoreCase))));
        }

        // 點擊「移除」模擬器
        private void BtnDeleteEmu_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedPlatform != null && LstEmulators.SelectedItem is Emulator emu)
            {
                // 刪除前先確認是否仍有遊戲將此模擬器指定為執行模擬器。
                // 優先比對 Emulator.Id；另以平台與名稱比對，兼容舊資料或尚未完成物件重新關聯的情況。
                int assignedGameCount = GetAssignedGameCount(emu);

                if (assignedGameCount > 0)
                {
                    TopmostMessageBox.Show(
                        string.Format(LocalizationManager.GetString("SettingsEmulatorInUse"), emu.EmulatorName, assignedGameCount),
                        LocalizationManager.GetString("SettingsConfirmTitle"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                var result = TopmostMessageBox.Show(string.Format(LocalizationManager.GetString("SettingsConfirmDelete"), emu.EmulatorName), LocalizationManager.GetString("SettingsConfirmTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (result == MessageBoxResult.Yes)
                {
                    _selectedPlatform.Emulators.Remove(emu);
                    _hasChanges = true; // 標記異動
                    RefreshEmulatorList();
                }
            }
        }

        // 點擊右側的「儲存此模擬器設定」
        private void BtnSaveDetails_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedEmulator == null) return;

            bool isInUse = GetAssignedGameCount(_selectedEmulator) > 0;

            // 模擬器仍被遊戲指定為執行模擬器時，只鎖定名稱與刪除功能；
            // 其他設定仍允許修改及儲存。
            if (!isInUse && string.IsNullOrWhiteSpace(TxtEmuName.Text))
            {
                TopmostMessageBox.Show(LocalizationManager.GetString("SettingsNameRequired"));
                return;
            }

            // 只有未被使用的模擬器才允許更新名稱。
            if (!isInUse)
                _selectedEmulator.EmulatorName = TxtEmuName.Text.Trim();

            // 將其餘設定回存到物件裡
            _selectedEmulator.ExecutablePath = TxtEmuPath.Text.Trim();
            _selectedEmulator.BaseArguments = TmuArgsFix(); // 修正打字誤差
            _selectedEmulator.MountDiscBeforeRun = ChkMount.IsChecked ?? false;
            _selectedEmulator.UnmountDiscAfterExit = ChkUnmount.IsChecked ?? false;
            _selectedEmulator.LaunchJoy2Key = ChkJoy2Key.IsChecked ?? false;
            _selectedEmulator.UseShellExecute = ChkUseShell.IsChecked ?? false; // 🌟 收回物件暫存

            // 🎯【全新擴充】：將三個命令列文字框的輸入內容，精準回存到物件欄位中
            _selectedEmulator.MountCommand = TxtMountCommand.Text.Trim();
            _selectedEmulator.UnmountCommand = TxtUnmountCommand.Text.Trim();
            _selectedEmulator.JoyToKeyCommand = TxtJoyToKeyCommand.Text.Trim();
            _selectedEmulator.UseShortcutLaunch = ChkUseShortcut.IsChecked ?? false; // 儲存狀態

            // 🎯【前導介面設定】：只有勾選時才儲存遊戲視窗名。
            // 未勾選時一律清空，讓 GameWindowName 是否為空直接代表
            // 是否需要走「前導介面 + 實際遊戲視窗」流程。
            _selectedEmulator.GameWindowName =
                (ChkEmulatorIsLauncher.IsChecked ?? false)
                    ? TxtGameWindowName.Text.Trim()
                    : string.Empty;

            // 🎯 只有個別模擬器勾選時，截圖才會合併雙視窗。
            _selectedEmulator.MergeMultipleWindowsForScreenshot =
                ChkMergeMultipleWindowsForScreenshot.IsChecked ?? false;

            // 未勾選時 UI 也同步清空。
            if (!(ChkEmulatorIsLauncher.IsChecked ?? false))
                TxtGameWindowName.Text = string.Empty;

            // 🎯【重大修正】：移除原本的 this.DialogResult = true; 避免視窗異常退場閃退！
            _hasChanges = true; // 標記異動

            // 刷新左邊清單的顯示名稱
            var temp = _selectedEmulator;
            _suppressInUseSelectionWarning = true;
            try
            {
                RefreshEmulatorList();
                LstEmulators.SelectedItem = temp;
            }
            finally
            {
                _suppressInUseSelectionWarning = false;
            }

            TopmostMessageBox.Show(string.Format(LocalizationManager.GetString("SettingsSavedMessage"), temp.EmulatorName), LocalizationManager.GetString("SettingsInfoTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // 🌟【鐵壁同步防線】：當視窗關閉時，只要有發生過任何變更，強制將 DialogResult 設為 true 傳回 MainWindow！
        private void SettingsWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_hasChanges)
            {
                // 新版 Softlist Root 的第一組模擬器設定必須指向 MAME 執行檔。
                // 以 ExecutablePath 判斷，不依賴使用者自訂的 EmulatorName。
                // 此處只提出提醒，不阻止儲存。
                var invalidSoftlistRoots = _allPlatforms
                    .Where(platform =>
                    {
                        var resolution = SoftlistPlatformResolver.Resolve(platform, _allPlatforms);
                        return resolution.Version == SoftlistPlatformResolver.Architecture.Modern &&
                               resolution.PlatformLayer == SoftlistPlatformResolver.Layer.Root;
                    })
                    .Where(platform => !IsMameExecutable(
                        platform.Emulators?.FirstOrDefault()?.ExecutablePath))
                    .Select(platform => platform.PlatformName)
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .ToList();

                if (invalidSoftlistRoots.Count > 0)
                {
                    string platformNames = string.Join(Environment.NewLine, invalidSoftlistRoots);
                    TopmostMessageBox.Show(
                        string.Format(LocalizationManager.GetString("SoftlistFirstEmulatorMustBeMameWarning"), platformNames),
                        LocalizationManager.GetString("DialogTitleNotice"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }

                try
                {
                    this.DialogResult = true; // 物理引導 MainWindow 執行 JSON 實體檔案覆寫
                }
                catch
                {
                    // 防止重複指派時的異常兜底
                }
            }
        }

        private static bool IsMameExecutable(string? executablePath)
        {
            if (string.IsNullOrWhiteSpace(executablePath))
                return false;

            string executableName = System.IO.Path.GetFileNameWithoutExtension(executablePath.Trim());
            return executableName.Equals("mame", StringComparison.OrdinalIgnoreCase) ||
                   executableName.Equals("mame64", StringComparison.OrdinalIgnoreCase) ||
                   executableName.StartsWith("mame_", StringComparison.OrdinalIgnoreCase) ||
                   executableName.StartsWith("mame-", StringComparison.OrdinalIgnoreCase);
        }

        private string TmuArgsFix() => TxtEmuArgs.Text.Trim();

        // 預設啟動參數欄位取得焦點時，顯示可用參數參考表。
        private void ArgumentToken_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is TextBlock textBlock &&
                textBlock.Tag is string token &&
                !string.IsNullOrWhiteSpace(token))
            {
                Clipboard.SetText(token);
                e.Handled = true;
            }
        }

        private void TxtEmuArgs_GotFocus(object sender, RoutedEventArgs e)
        {
            PopupEmuArgsReference.IsOpen = true;
        }

        // 焦點離開預設啟動參數欄位時，自動收起參考表。
        private void TxtEmuArgs_LostFocus(object sender, RoutedEventArgs e)
        {
            PopupEmuArgsReference.IsOpen = false;
        }

        private void BtnBrowse_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFile(
                TxtEmuPath.Text,
                LocalizationManager.GetString("SettingsExecutableFilter"),
                LocalizationManager.GetString("SettingsChooseExecutable"));

            if (selectedPath != null)
                TxtEmuPath.Text = selectedPath;
        }

        private void ClearDetailsFields()
        {
            TxtEmuName.Clear(); TxtEmuPath.Clear(); TxtEmuArgs.Clear();
            ChkMount.IsChecked = false; ChkUnmount.IsChecked = false; ChkJoy2Key.IsChecked = false;
            ChkUseShell.IsChecked = false; // 🌟 清空時恢復預設打勾
                                           // 🎯【全新加入】：沒選模擬器時，同步把命令列文字框洗乾淨
            TxtMountCommand.Text = string.Empty;
            TxtUnmountCommand.Text = string.Empty;
            TxtJoyToKeyCommand.Text = string.Empty;
            ChkUseShortcut.IsChecked = false; // 清空時重置

            // 🎯 前導介面欄位同步清空
            ChkEmulatorIsLauncher.IsChecked = false;
            TxtGameWindowName.Text = string.Empty;
            TxtGameWindowName.IsEnabled = false;
            ChkMergeMultipleWindowsForScreenshot.IsChecked = false;
        }
        // 🎯 前導介面設定：
        // 勾選才允許輸入「實際模擬器視窗名」；
        // 取消勾選時立即清空，避免殘留舊設定。
        private void ChkEmulatorIsLauncher_Changed(
            object sender,
            RoutedEventArgs e)
        {
            bool isLauncher =
                ChkEmulatorIsLauncher.IsChecked ?? false;

            TxtGameWindowName.IsEnabled = isLauncher;

            if (!isLauncher)
                TxtGameWindowName.Text = string.Empty;
        }

        private void ChkUseShortcut_Changed(object sender, RoutedEventArgs e)
        {
            // 根據勾選狀態，動態切換 UI 狀態
            bool isShortcut = ChkUseShortcut.IsChecked ?? false;

            // 當勾選時，停用這些欄位
            TxtEmuPath.IsEnabled = !isShortcut;
            BtnBrowse.IsEnabled = !isShortcut; // 需確認你在 XAML 中該按鈕有定義 x:Name="BtnBrowse"

            // 2. 防呆機制：若勾選捷徑，強制清空執行檔路徑，避免舊資料干擾
            if (isShortcut)
            {
                TxtEmuPath.Text = string.Empty;
            }
        }
    }
}