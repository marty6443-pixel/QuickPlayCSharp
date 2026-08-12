using Microsoft.Win32;
using QuickPlayCSharp.Core;
using System.IO;
using System.Windows;

namespace QuickPlayCSharp.UI
{
    public partial class MameTextSettingsWindow : Window
    {
        public string MameInfoPath { get; private set; } = string.Empty;
        public string HistoryPath { get; private set; } = string.Empty;
        public string CommandPath { get; private set; } = string.Empty;
        public string MessInfoPath { get; private set; } = string.Empty;

        public MameTextSettingsWindow(string mameInfo, string history, string command, string messInfo)
        {
            InitializeComponent();
            TxtMameInfo.Text = mameInfo;
            TxtHistory.Text = history;
            TxtCommand.Text = command;
        }

        private void BtnBrowseMameInfo_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFile(
                TxtMameInfo.Text,
                "mameinfo.dat 檔案 (mameinfo.dat)|mameinfo.dat|所有檔案 (*.*)|*.*",
                "請選擇 mameinfo.dat");

            if (selectedPath != null)
                TxtMameInfo.Text = selectedPath;
        }

        private void BtnBrowseHistory_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFile(
                TxtHistory.Text,
                "History 檔案 (history.dat;history.xml)|history.dat;history.xml|所有檔案 (*.*)|*.*",
                "請選擇 History 檔案");

            if (selectedPath != null)
                TxtHistory.Text = selectedPath;
        }

        private void BtnBrowseCommand_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFile(
                TxtCommand.Text,
                "command.dat 檔案 (command.dat)|command.dat|所有檔案 (*.*)|*.*",
                "請選擇 command.dat");

            if (selectedPath != null)
                TxtCommand.Text = selectedPath;
        }

        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            MameInfoPath = TxtMameInfo.Text.Trim();
            HistoryPath = TxtHistory.Text.Trim();
            CommandPath = TxtCommand.Text.Trim();
            DialogResult = true;
            Close();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}