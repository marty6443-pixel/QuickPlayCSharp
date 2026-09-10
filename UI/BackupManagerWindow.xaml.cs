using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace QuickPlayCSharp.UI
{
    public partial class BackupManagerWindow : Window
    {
        private readonly string _backupDir;
        private readonly string _datsDir;
        private readonly MainWindow _mainWindow;

        public BackupManagerWindow(MainWindow mainWindow)
        {
            InitializeComponent();
            _mainWindow = mainWindow;

            // 主程式根目錄下的 dats 與 backup 資料夾
            _datsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats");
            _backupDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "backup");

            // 確保 backup 資料夾存在
            if (!Directory.Exists(_backupDir))
            {
                Directory.CreateDirectory(_backupDir);
            }

            LoadBackupList();
        }

        // 每次進入視窗或異動時，讀取 backup 資料夾裡面的 ZIP 檔，符合規則的才列出
        private void LoadBackupList()
        {
            BackupListBox.Items.Clear();
            if (Directory.Exists(_backupDir))
            {
                var zipFiles = Directory.GetFiles(_backupDir, "*.zip")
                                        .OrderByDescending(File.GetCreationTime);

                foreach (var file in zipFiles)
                {
                    // 檢查副檔名與確保檔案真實存在
                    if (Path.GetExtension(file).Equals(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        string fileName = Path.GetFileName(file);
                        string displayInfo = $"{fileName} ({File.GetCreationTime(file):yyyy-MM-dd HH:mm:ss})";
                        BackupListBox.Items.Add(new BackupItem { FilePath = file, DisplayName = displayInfo });
                    }
                }
            }

            BackupListBox.DisplayMemberPath = "DisplayName";
            BtnRestore.IsEnabled = false;
            BtnDelete.IsEnabled = false;
        }

        private void BackupListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            bool hasSelection = BackupListBox.SelectedItem != null;
            BtnRestore.IsEnabled = hasSelection;
            BtnDelete.IsEnabled = hasSelection;
        }

        // 1. 產生備份：建立 backup 資料夾，把 dats 資料夾整個壓縮成 ZIP，檔名用日期與時間
        private void BtnCreate_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!Directory.Exists(_datsDir))
                {
                    MessageBox.Show("找不到 dats 資料夾，無法進行備份！", "錯誤", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (!Directory.Exists(_backupDir))
                {
                    Directory.CreateDirectory(_backupDir);
                }

                string timeStr = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string zipFileName = $"{timeStr}.zip";
                string targetZipPath = Path.Combine(_backupDir, zipFileName);

                // 將 dats 整個壓縮進 ZIP
                ZipFile.CreateFromDirectory(_datsDir, targetZipPath, CompressionLevel.Optimal, false);

                MessageBox.Show($"備份成功！\n檔名：{zipFileName}", "完成", MessageBoxButton.OK, MessageBoxImage.Information);
                LoadBackupList();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"產生備份失敗：{ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // 2. 還原備份：將選取的 ZIP 檔解開，覆蓋原本 dats 資料夾，然後重刷
        private async void BtnRestore_Click(object sender, RoutedEventArgs e)
        {
            if (BackupListBox.SelectedItem is BackupItem selectedItem)
            {
                var result = MessageBox.Show(
                    $"確定要還原備份 [{Path.GetFileName(selectedItem.FilePath)}] 嗎？\n這將會覆蓋當前的 dats 設定檔！",
                    "確認還原", MessageBoxButton.YesNo, MessageBoxImage.Warning);

                if (result == MessageBoxResult.Yes)
                {
                    try
                    {
                        // 還原前先完整清空目前的 dats 資料夾，
                        // 確保備份還原後不會殘留目前版本的舊檔案或舊資料夾。
                        if (Directory.Exists(_datsDir))
                        {
                            Directory.Delete(_datsDir, true);
                        }

                        Directory.CreateDirectory(_datsDir);

                        // 解壓縮並完整還原備份中的 dats 內容
                        using (var archive = ZipFile.OpenRead(selectedItem.FilePath))
                        {
                            foreach (var entry in archive.Entries)
                            {
                                string destinationPath = Path.Combine(_datsDir, entry.FullName);
                                Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
                                if (!string.IsNullOrEmpty(entry.Name))
                                {
                                    entry.ExtractToFile(destinationPath, true);
                                }
                            }
                        }

                        // 在 BackupManagerWindow.xaml.cs 的 BtnRestore_Click 裡面：
                        MessageBox.Show("設定檔還原成功！系統將自動重新載入。", "完成", MessageBoxButton.OK, MessageBoxImage.Information);

                        this.Close();
                        await _mainWindow.RebootMainWindow(); // 直接完美觸發 F5 轉生重載！
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"還原失敗：{ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
        }

        // 3. 移除備份：直接把選取的檔案砍掉
        private void BtnDelete_Click(object sender, RoutedEventArgs e)
        {
            if (BackupListBox.SelectedItem is BackupItem selectedItem)
            {
                var result = MessageBox.Show($"確定要刪除備份 [{Path.GetFileName(selectedItem.FilePath)}] 嗎？", "確認刪除", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (result == MessageBoxResult.Yes)
                {
                    try
                    {
                        if (File.Exists(selectedItem.FilePath))
                        {
                            File.Delete(selectedItem.FilePath);
                        }
                        LoadBackupList();
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"刪除失敗：{ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }
    }

    public class BackupItem
    {
        public string FilePath { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
    }
}