using System.Collections.Generic;
using System.Windows;
using QuickPlayCSharp.Models;

namespace QuickPlayCSharp.UI
{
    public partial class BatchEditEmulatorWindow : Window
    {
        public Emulator? SelectedEmulator =>
            CmbEmulator.SelectedItem as Emulator;

        public BatchEditEmulatorWindow(
            string platformName,
            List<Emulator> emulators,
            int selectedCount)
        {
            InitializeComponent();

            TxtTitle.Text =
                "批次修改執行模擬器";

            TxtCount.Text =
                $"已選取：{selectedCount} 款遊戲";

            TxtPlatform.Text =
                $"平台：{platformName}";

            CmbEmulator.ItemsSource =
                emulators;

            if (emulators.Count == 1)
            {
                CmbEmulator.SelectedIndex = 0;
            }
        }

        private void BtnApply_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (SelectedEmulator == null)
            {
                TopmostMessageBox.Show(
                    "請選擇執行模擬器。",
                    "提示",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }

            DialogResult = true;
        }
    }
}