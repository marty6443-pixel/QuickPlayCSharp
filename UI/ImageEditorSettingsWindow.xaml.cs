using Microsoft.Win32;
using System;
using System.IO;
using System.Windows;

namespace QuickPlayCSharp.UI
{
    public partial class ImageEditorSettingsWindow : Window
    {
        public string EditorPath { get; private set; } = string.Empty;
        public string Arguments { get; private set; } = string.Empty;

        public ImageEditorSettingsWindow(
            string editorPath = "",
            string arguments = "")
        {
            InitializeComponent();

            TxtEditorPath.Text = editorPath ?? string.Empty;
            TxtArguments.Text = arguments ?? string.Empty;
        }

        private void BtnBrowse_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "執行檔 (*.exe)|*.exe|所有檔案 (*.*)|*.*",
                Title = "請選擇圖檔編輯程式"
            };

            // =========================================================
            // ⭐ 如果目前已經有設定程式路徑
            //    瀏覽時直接進入該程式所在資料夾
            // =========================================================
            string currentPath = TxtEditorPath.Text?.Trim() ?? string.Empty;

            if (!string.IsNullOrEmpty(currentPath))
            {
                try
                {
                    if (File.Exists(currentPath))
                    {
                        string? directory = Path.GetDirectoryName(currentPath);

                        if (!string.IsNullOrEmpty(directory) &&
                            Directory.Exists(directory))
                        {
                            dialog.InitialDirectory = directory;
                        }
                    }
                    else if (Directory.Exists(currentPath))
                    {
                        dialog.InitialDirectory = currentPath;
                    }
                }
                catch
                {
                    // 路徑無效時直接使用系統預設位置
                }
            }

            if (dialog.ShowDialog() == true)
            {
                TxtEditorPath.Text = dialog.FileName;
            }
        }

        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            string editorPath = TxtEditorPath.Text?.Trim() ?? string.Empty;
            string arguments = TxtArguments.Text?.Trim() ?? string.Empty;

            if (!string.IsNullOrEmpty(editorPath) &&
                !File.Exists(editorPath))
            {
                MessageBox.Show(
                    "指定的圖檔編輯程式不存在，請重新選擇。",
                    "設定錯誤",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }

            EditorPath = editorPath;
            Arguments = arguments;

            DialogResult = true;
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}