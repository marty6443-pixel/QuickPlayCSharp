using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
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
        private async void BtnCreate_Click(object sender, RoutedEventArgs e)
        {
            // 先詢問是否在備份前建立 / 重建一般平台基本遊戲資料。
            var buildBasicDataResult = MessageBox.Show(
                "是否要先建立平台基本遊戲資料，再進行備份？\n\n" +
                "選擇「是」會先提交 rom_cache.json，再建立平台基本遊戲資料，最後備份。\n" +
                "選擇「否」則提交 rom_cache.json 後直接備份。",
                "備份前設定",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);

            // 按下「取消」時不執行任何備份前置作業，直接留在目前視窗。
            if (buildBasicDataResult == MessageBoxResult.Cancel)
                return;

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

                // 先將目前 _allScannedRoms 的完整資料寫入 rom_cache.json。
                // 只有確認提交成功後才繼續，避免備份到尚未合併的 rom_change.json。
                bool cachePrepared = await _mainWindow.PrepareRomCacheForBackupAsync();
                if (!cachePrepared)
                {
                    MessageBox.Show(
                        "無法完成 rom_cache.json 的提交，已取消備份。請確認資料狀態後再試一次。",
                        "備份取消",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                // 使用者選「是」才建立一般平台基本遊戲資料；失敗則中止備份。
                if (buildBasicDataResult == MessageBoxResult.Yes)
                {
                    if (!_mainWindow.BuildPlatformBasicGameDataForBackup())
                    {
                        MessageBox.Show(
                            "建立平台基本遊戲資料失敗，已取消備份。",
                            "備份取消",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                        return;
                    }
                }

                string timeStr = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string zipFileName = $"{timeStr}.zip";
                string targetZipPath = Path.Combine(_backupDir, zipFileName);

                // 所有前置作業完成後，才將 dats 整個壓縮進 ZIP。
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
                        // 先解壓縮到暫存目錄，確認備份可讀後才動到目前的 dats。
                        // 暫存目錄放在程式根目錄，確保與 dats 位於同一磁碟，方便後續替換。
                        string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                        string stagingDir = Path.Combine(baseDir, $"dats_restore_{Guid.NewGuid():N}");
                        string oldDatsDir = Path.Combine(baseDir, $"dats_old_{Guid.NewGuid():N}");
                        bool oldDatsMoved = false;

                        try
                        {
                            Directory.CreateDirectory(stagingDir);

                            string stagingRoot = Path.GetFullPath(stagingDir) + Path.DirectorySeparatorChar;
                            using (var archive = ZipFile.OpenRead(selectedItem.FilePath))
                            {
                                foreach (var entry in archive.Entries)
                                {
                                    // 防止 ZIP 內含 ../ 等路徑，將檔案解壓到暫存目錄之外。
                                    string destinationPath = Path.GetFullPath(Path.Combine(stagingDir, entry.FullName));
                                    if (!destinationPath.StartsWith(stagingRoot, StringComparison.OrdinalIgnoreCase))
                                        throw new InvalidDataException($"備份檔包含不安全的路徑：{entry.FullName}");

                                    if (string.IsNullOrEmpty(entry.Name))
                                    {
                                        Directory.CreateDirectory(destinationPath);
                                    }
                                    else
                                    {
                                        string? parentDir = Path.GetDirectoryName(destinationPath);
                                        if (!string.IsNullOrEmpty(parentDir))
                                            Directory.CreateDirectory(parentDir);
                                        entry.ExtractToFile(destinationPath, true);
                                    }
                                }
                            }

                            // 先等待並重試刪除/替換，處理檔案控制代碼尚未釋放的短暫情況。
                            // 優先將舊 dats 改名保留；只有新資料夾就位後才清理舊資料。
                            if (Directory.Exists(_datsDir))
                            {
                                await MoveDirectoryWithRetryAsync(_datsDir, oldDatsDir, 30, 1000);
                                oldDatsMoved = true;
                            }

                            try
                            {
                                await MoveDirectoryWithRetryAsync(stagingDir, _datsDir, 10, 500);
                            }
                            catch
                            {
                                // 新資料夾無法就位時，盡力把原本的 dats 還原回去。
                                if (oldDatsMoved && !Directory.Exists(_datsDir) && Directory.Exists(oldDatsDir))
                                    await MoveDirectoryWithRetryAsync(oldDatsDir, _datsDir, 10, 500);
                                throw;
                            }

                            // 新 dats 已成功就位，舊資料夾只在此時才嘗試清理。
                            if (oldDatsMoved && Directory.Exists(oldDatsDir))
                                await DeleteDirectoryWithRetryAsync(oldDatsDir, 10, 500);
                        }
                        finally
                        {
                            // 若還原失敗，清理未使用的暫存資料夾；清理失敗不覆蓋主要錯誤。
                            if (Directory.Exists(stagingDir))
                            {
                                try { await DeleteDirectoryWithRetryAsync(stagingDir, 3, 500); }
                                catch { /* 保留暫存資料供排查，不遮蔽原始錯誤 */ }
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


        // 對短暫的檔案/目錄占用進行重試；不使用固定 Sleep 阻塞 UI 執行緒。
        private static async Task MoveDirectoryWithRetryAsync(string source, string destination, int attempts, int delayMs)
        {
            Exception? lastError = null;
            for (int attempt = 1; attempt <= attempts; attempt++)
            {
                try
                {
                    if (!Directory.Exists(source))
                        return;
                    Directory.Move(source, destination);
                    return;
                }
                catch (IOException ex)
                {
                    lastError = ex;
                }
                catch (UnauthorizedAccessException ex)
                {
                    lastError = ex;
                }

                if (attempt < attempts)
                    await Task.Delay(delayMs);
            }

            throw new IOException($"無法移動資料夾，已重試 {attempts} 次：{source}", lastError);
        }

        private static async Task DeleteDirectoryWithRetryAsync(string directory, int attempts, int delayMs)
        {
            Exception? lastError = null;
            for (int attempt = 1; attempt <= attempts; attempt++)
            {
                try
                {
                    if (!Directory.Exists(directory))
                        return;
                    Directory.Delete(directory, true);
                    return;
                }
                catch (IOException ex)
                {
                    lastError = ex;
                }
                catch (UnauthorizedAccessException ex)
                {
                    lastError = ex;
                }

                if (attempt < attempts)
                    await Task.Delay(delayMs);
            }

            throw new IOException($"無法刪除資料夾，已重試 {attempts} 次：{directory}", lastError);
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