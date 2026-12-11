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
        private readonly bool _isRaine;
        private readonly bool _isFBNeo;

        public MameTextSettingsWindow(string mameInfo, string history, string command, string messInfo, string platformName, bool isRaine = false, bool isFBNeo = false)
        {
            InitializeComponent();
            _isRaine = isRaine;
            _isFBNeo = isFBNeo;
            TxtCurrentPlatform.Text = string.Format(LocalizationManager.GetString("CurrentPlatformLabel"), platformName);
            if (_isRaine || _isFBNeo)
            {
                TxtMameInfoLabel.Visibility = Visibility.Collapsed;
                MameInfoRow.Visibility = Visibility.Collapsed;
                Title = LocalizationManager.GetString(_isFBNeo ? "MTS_FBNeoTitle" : "MTS_RaineTitle");
                // FBNeo 與 Raine 一樣提供 history.dat 與 command.dat 設定。
                Height = 300;
            }
            TxtMameInfo.Text = mameInfo;
            TxtHistory.Text = history;
            TxtCommand.Text = command;
            TxtMessInfo.Text = messInfo;
        }

        private void BtnBrowseMameInfo_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFile(
                TxtMameInfo.Text,
                $"{LocalizationManager.GetString("MTS_MameInfoFilter")}|mameinfo.dat|{LocalizationManager.GetString("MTS_AllFiles")}|*.*",
                LocalizationManager.GetString("MTS_SelectMameInfo"));

            if (selectedPath != null)
                TxtMameInfo.Text = selectedPath;
        }

        private void BtnBrowseHistory_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFile(
                TxtHistory.Text,
                $"{LocalizationManager.GetString("MTS_HistoryFilter")}|history.dat;history.xml|{LocalizationManager.GetString("MTS_AllFiles")}|*.*",
                LocalizationManager.GetString("MTS_SelectHistory"));

            if (selectedPath != null)
                TxtHistory.Text = selectedPath;
        }

        private void BtnBrowseCommand_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFile(
                TxtCommand.Text,
                $"{LocalizationManager.GetString("MTS_CommandFilter")}|command.dat|{LocalizationManager.GetString("MTS_AllFiles")}|*.*",
                LocalizationManager.GetString("MTS_SelectCommand"));

            if (selectedPath != null)
                TxtCommand.Text = selectedPath;
        }

        private void BtnBrowseMessInfo_Click(object sender, RoutedEventArgs e)
        {
            string? selectedPath = PathBrowserHelper.BrowseFile(
                TxtMessInfo.Text,
                $"{LocalizationManager.GetString("MTS_AllFiles")}|messinfo.dat;*.dat|{LocalizationManager.GetString("MTS_AllFiles")}|*.*",
                "Select messinfo.dat");

            if (selectedPath != null)
                TxtMessInfo.Text = selectedPath;
        }

        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            MameInfoPath = TxtMameInfo.Text.Trim();
            HistoryPath = TxtHistory.Text.Trim();
            CommandPath = TxtCommand.Text.Trim();
            MessInfoPath = TxtMessInfo.Text.Trim();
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