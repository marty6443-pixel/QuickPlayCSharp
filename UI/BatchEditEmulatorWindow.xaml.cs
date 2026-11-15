using System.Collections.Generic;
using System.Windows;
using QuickPlayCSharp.Models;

using QuickPlayCSharp.Core;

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
                LocalizationManager.GetString("BEE_Title");

            TxtCount.Text =
                string.Format(LocalizationManager.GetString("BEE_SelectedCount"), selectedCount);

            TxtPlatform.Text =
                string.Format(LocalizationManager.GetString("BEE_Platform"), platformName);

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
                    LocalizationManager.GetString("BEE_SelectEmulator"),
                    LocalizationManager.GetString("BEE_Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }

            DialogResult = true;
        }
    }
}