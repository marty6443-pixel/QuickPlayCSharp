using System.IO;
using System.Windows;
using Microsoft.Win32;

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
            TxtMessInfo.Text = messInfo;
        }

        private void BtnBrowseMameInfo_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Filter = "mameinfo.dat 檔案 (mameinfo.dat)|mameinfo.dat|所有檔案 (*.*)|*.*",
                Title = "請選擇 mameinfo.dat"
            };
            if (dlg.ShowDialog() == true) TxtMameInfo.Text = dlg.FileName;
        }

        private void BtnBrowseHistory_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Filter = "history.dat 檔案 (history.dat)|history.dat|所有檔案 (*.*)|*.*",
                Title = "請選擇 history.dat"
            };
            if (dlg.ShowDialog() == true) TxtHistory.Text = dlg.FileName;
        }

        private void BtnBrowseCommand_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Filter = "command.dat 檔案 (command.dat)|command.dat|所有檔案 (*.*)|*.*",
                Title = "請選擇 command.dat"
            };
            if (dlg.ShowDialog() == true) TxtCommand.Text = dlg.FileName;
        }

        private void BtnBrowseMessInfo_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Filter = "messinfo.dat 檔案 (messinfo.dat)|messinfo.dat|所有檔案 (*.*)|*.*",
                Title = "請選擇 messinfo.dat"
            };
            if (dlg.ShowDialog() == true) TxtMessInfo.Text = dlg.FileName;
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