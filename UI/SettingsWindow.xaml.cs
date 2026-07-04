using Microsoft.Win32;
using QuickPlayCSharp.Models;
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using static QuickPlayCSharp.UI.MainWindow;

namespace QuickPlayCSharp.UI
{
    public partial class SettingsWindow : Window
    {
        // 引用 MainWindow 傳過來的全域平台資料庫
        private List<CustomPlatformConfig> _allPlatforms;
        private CustomPlatformConfig? _selectedPlatform = null;
        private Emulator? _selectedEmulator = null;

        public SettingsWindow(List<CustomPlatformConfig> platforms)
        {
            InitializeComponent();
            _allPlatforms = platforms;
            LoadPlatformComboBox();
        }

        // 初始化平台的下拉選單
        private void LoadPlatformComboBox()
        {
            CboPlatformSelect.Items.Clear();
            foreach (var p in _allPlatforms)
            {
                CboPlatformSelect.Items.Add(p.PlatformName);
            }
            if (CboPlatformSelect.Items.Count > 0) CboPlatformSelect.SelectedIndex = 0;
        }

        // 當切換平台類型下拉選單時
        private void CboPlatformSelect_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CboPlatformSelect.SelectedItem == null) return;
            string platName = CboPlatformSelect.SelectedItem.ToString()!;

            _selectedPlatform = _allPlatforms.Find(p => p.PlatformName == platName);
            RefreshEmulatorList();
        }

        // 刷新左下角的模擬器清單
        private void RefreshEmulatorList()
        {
            LstEmulators.ItemsSource = null;
            if (_selectedPlatform != null)
            {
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

                // 將數值填入右邊
                TxtEmuName.Text = emu.EmulatorName;
                TxtEmuPath.Text = emu.ExecutablePath;
                TxtEmuArgs.Text = emu.BaseArguments;
                ChkMount.IsChecked = emu.MountDiscBeforeRun;
                ChkUnmount.IsChecked = emu.UnmountDiscAfterExit;
                ChkJoy2Key.IsChecked = emu.LaunchJoy2Key;
            }
        }

        // 點擊「增加模擬器」
        private void BtnAddEmu_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedPlatform == null)
            {
                MessageBox.Show("請先選擇一個平台類型！");
                return;
            }

            // 新增一個乾淨的模擬器
            Emulator newEmu = new Emulator("新模擬器", "", "", _selectedPlatform.PlatformName);
            _selectedPlatform.Emulators.Add(newEmu);

            RefreshEmulatorList();
            LstEmulators.SelectedItem = newEmu; // 自動選取它，讓使用者直接去右邊編輯
        }

        // 點擊「移除」模擬器
        private void BtnDeleteEmu_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedPlatform != null && LstEmulators.SelectedItem is Emulator emu)
            {
                var result = MessageBox.Show($"確定要移除模擬器 【{emu.EmulatorName}】 嗎？", "確認刪除", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (result == MessageBoxResult.Yes)
                {
                    _selectedPlatform.Emulators.Remove(emu);
                    RefreshEmulatorList();
                }
            }
        }

        // 點擊右側的「儲存此模擬器設定」
        private void BtnSaveDetails_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedEmulator == null) return;

            if (string.IsNullOrWhiteSpace(TxtEmuName.Text))
            {
                MessageBox.Show("模擬器名稱不能留空！");
                return;
            }

            // 將右邊輸入框的資料回存到物件裡
            _selectedEmulator.EmulatorName = TxtEmuName.Text.Trim();
            _selectedEmulator.ExecutablePath = TxtEmuPath.Text.Trim();
            _selectedEmulator.BaseArguments = TmuArgsFix(); // 修正打字誤差
            _selectedEmulator.MountDiscBeforeRun = ChkMount.IsChecked ?? false;
            _selectedEmulator.UnmountDiscAfterExit = ChkUnmount.IsChecked ?? false;
            _selectedEmulator.LaunchJoy2Key = ChkJoy2Key.IsChecked ?? false;

            // 告訴 MainWindow 有做變更
            this.DialogResult = true;

            // 刷新左邊清單的顯示名稱
            var temp = LstEmulators.SelectedItem;
            RefreshEmulatorList();
            LstEmulators.SelectedItem = temp;

            //MessageBox.Show("資料已成功暫存，別忘了在主畫面點擊「儲存清單」進行永久寫入喔！", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private string TmuArgsFix() => TxtEmuArgs.Text.Trim();

        private void BtnBrowse_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog openFileDialog = new OpenFileDialog { Filter = "可執行檔 (*.exe)|*.exe" };
            if (openFileDialog.ShowDialog() == true) TxtEmuPath.Text = openFileDialog.FileName;
        }

        private void ClearDetailsFields()
        {
            TxtEmuName.Clear(); TxtEmuPath.Clear(); TxtEmuArgs.Clear();
            ChkMount.IsChecked = false; ChkUnmount.IsChecked = false; ChkJoy2Key.IsChecked = false;
        }
    }
}