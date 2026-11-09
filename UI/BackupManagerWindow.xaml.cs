using System;
using System.Text;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using QuickPlayCSharp.Data;

namespace QuickPlayCSharp.UI
{
    public partial class BackupManagerWindow : Window
    {
        private readonly string _backupDir;
        private readonly string _datsDir;
        private readonly MainWindow _mainWindow;
        private bool _isBackupRunning = false;
        private string _originalWindowTitle = string.Empty;

        public BackupManagerWindow(MainWindow mainWindow)
        {
            InitializeComponent();
            _mainWindow = mainWindow;
            _originalWindowTitle = Title;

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
            BtnRestore.IsEnabled = hasSelection && !_isBackupRunning;
            BtnDelete.IsEnabled = hasSelection && !_isBackupRunning;
        }

        // 1. 產生備份：建立 backup 資料夾，把 dats 資料夾整個壓縮成 ZIP，檔名用日期與時間
        private async void BtnCreate_Click(object sender, RoutedEventArgs e)
        {
            if (_isBackupRunning)
                return;

            // 從顯示確認視窗前就鎖定產生備份按鈕，避免使用者重複啟動備份流程。
            _isBackupRunning = true;
            BtnCreate.IsEnabled = false;

            // 先詢問是否在備份前建立 / 重建一般平台基本遊戲資料。
            var buildBasicDataResult = TopmostMessageBox.Show(
                "是否要先建立平台基本遊戲資料，再進行備份？\n\n" +
                "選擇「是」會先建立平台基本遊戲資料，最後備份。\n" +
                "選擇「否」則直接備份目前 dats 資料夾。",
                "備份前設定",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);

            // 按下「取消」時解除鎖定並恢復按鈕，其他備份前置作業都不執行。
            if (buildBasicDataResult == MessageBoxResult.Cancel)
            {
                _isBackupRunning = false;
                BtnCreate.IsEnabled = true;
                return;
            }

            string? partialZipPath = null;
            string? backupStagingDir = null;
            BtnRestore.IsEnabled = false;
            BtnDelete.IsEnabled = false;
            BackupListBox.IsEnabled = false;
            Title = _originalWindowTitle + " — 備份準備中…";

            try
            {
                if (!Directory.Exists(_datsDir))
                {
                    TopmostMessageBox.Show("找不到 dats 資料夾，無法進行備份！", "錯誤", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (!Directory.Exists(_backupDir))
                    Directory.CreateDirectory(_backupDir);

                // 使用者選「是」才建立一般平台基本遊戲資料；失敗則中止備份。
                if (buildBasicDataResult == MessageBoxResult.Yes)
                {
                    Title = _originalWindowTitle + " — 正在建立平台基本遊戲資料…";
                    // BuildPlatformBasicGameDataForBackup 會讀取主視窗的遊戲資料與平台集合；
                    // 這些資料可能與 WPF 綁定 / CollectionView 有關，不可直接從背景執行緒存取，
                    // 否則會發生「呼叫執行緒無法存取此物件」例外。此處回到 UI 執行緒執行，
                    // ZIP 壓縮仍維持背景執行，避免再次觸發跨執行緒例外。
                    bool basicDataBuilt = _mainWindow.BuildPlatformBasicGameDataForBackup();
                    if (!basicDataBuilt)
                    {
                        TopmostMessageBox.Show(
                            "建立平台基本遊戲資料失敗，已取消備份。",
                            "備份取消",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                        return;
                    }
                }

                // 先建立一般平台基本資料，再建立 SQLite 快照及 dats 工作目錄，
                // 確保這些備份前產生的檔案也會被納入 ZIP。
                string stagingDir = Path.Combine(Path.GetTempPath(), $"GPC_Backup_{Guid.NewGuid():N}");
                backupStagingDir = stagingDir;
                Directory.CreateDirectory(stagingDir);
                string snapshotPath = Path.Combine(stagingDir, "rom_data.sqlite3");
                bool cachePrepared;
                Window? waitingForWriteWindow = null;
                bool userCancelledWriteWait = false;

                void ShowWriteWaitingWindow(string sqlitePath)
                {
                    if (waitingForWriteWindow != null)
                        return;

                    waitingForWriteWindow = new Window
                    {
                        Title = "請稍候",
                        Owner = this,
                        Width = 390,
                        Height = 125,
                        WindowStartupLocation = WindowStartupLocation.CenterOwner,
                        ResizeMode = ResizeMode.NoResize,
                        WindowStyle = WindowStyle.ToolWindow,
                        ShowInTaskbar = false,
                        Topmost = true,
                        Content = new TextBlock
                        {
                            Text = $"背景還有資料寫入 {Path.GetFileName(sqlitePath)} 檔案，請稍等...",
                            TextWrapping = TextWrapping.Wrap,
                            VerticalAlignment = VerticalAlignment.Center,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            TextAlignment = TextAlignment.Center,
                            Margin = new Thickness(22)
                        }
                    };
                    waitingForWriteWindow.Show();
                    waitingForWriteWindow.Activate();
                }

                try
                {
                    cachePrepared = await _mainWindow.PrepareRomCacheForBackupAsync(
                        snapshotPath,
                        onWaitingForWrite: ShowWriteWaitingWindow,
                        onWaitTimeout: sqlitePath =>
                        {
                            if (waitingForWriteWindow != null)
                            {
                                waitingForWriteWindow.Close();
                                waitingForWriteWindow = null;
                            }

                            MessageBoxResult choice = TopmostMessageBox.Show(
                                $"背景資料寫入 {Path.GetFileName(sqlitePath)} 已等待超過 1 分鐘。\n\n" +
                                "要繼續等待寫入完成嗎？\n" +
                                "選擇「是」：再等待 1 分鐘，若仍未完成會再次詢問。\n" +
                                "選擇「否」：取消本次備份，讓你先檢查背景寫入狀態。",
                                "背景寫入等待時間較長",
                                MessageBoxButton.YesNo,
                                MessageBoxImage.Warning);

                            if (choice == MessageBoxResult.Yes)
                            {
                                ShowWriteWaitingWindow(sqlitePath);
                                return Task.FromResult(true);
                            }

                            userCancelledWriteWait = true;
                            return Task.FromResult(false);
                        });
                }
                finally
                {
                    if (waitingForWriteWindow != null)
                    {
                        waitingForWriteWindow.Close();
                        waitingForWriteWindow = null;
                    }
                }

                if (!cachePrepared)
                {
                    try { if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, true); } catch { }
                    if (userCancelledWriteWait)
                    {
                        TopmostMessageBox.Show(
                            "已依照你的選擇取消本次備份。背景寫入仍可能持續進行，請確認完成後再重新備份。",
                            "已取消備份", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    else
                    {
                        TopmostMessageBox.Show(
                            "ROM SQLite 快取無法建立通過驗證的一致性快照，已取消備份。請先確認資料庫狀態。",
                            "備份取消", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                    return;
                }

                try
                {
                    CopyDatsForBackup(_datsDir, stagingDir);
                }
                catch
                {
                    try { if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, true); } catch { }
                    throw;
                }

                string timeStr = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string zipFileName = $"{timeStr}.zip";
                string targetZipPath = Path.Combine(_backupDir, zipFileName);
                partialZipPath = targetZipPath + ".partial";
                Title = _originalWindowTitle + " — 正在壓縮備份，視窗仍可回應…";

                // ZIP 壓縮是 CPU / 磁碟密集工作，移到背景執行，避免凍結 WPF UI。
                // 先寫入 .partial，壓縮成功後才改成正式 .zip，避免留下看似完成的壞備份。
                try
                {
                    await Task.Run(() =>
                        ZipFile.CreateFromDirectory(stagingDir, partialZipPath, CompressionLevel.Optimal, false));
                }
                finally
                {
                    try { if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, true); } catch { }
                }

                File.Move(partialZipPath, targetZipPath);
                partialZipPath = null;

                Title = _originalWindowTitle;
                TopmostMessageBox.Show($"備份成功！\n檔名：{zipFileName}", "完成", MessageBoxButton.OK, MessageBoxImage.Information);
                LoadBackupList();
            }
            catch (Exception ex)
            {
                if (!string.IsNullOrWhiteSpace(partialZipPath))
                {
                    try { if (File.Exists(partialZipPath)) File.Delete(partialZipPath); }
                    catch { /* 清理失敗不覆蓋原始備份錯誤。 */ }
                }
                TopmostMessageBox.Show($"產生備份失敗：{ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                if (!string.IsNullOrWhiteSpace(backupStagingDir) && Directory.Exists(backupStagingDir))
                {
                    try { Directory.Delete(backupStagingDir, true); } catch { }
                }
                _isBackupRunning = false;
                Title = _originalWindowTitle;
                BtnCreate.IsEnabled = true;
                BackupListBox.IsEnabled = true;
                bool hasSelection = BackupListBox.SelectedItem != null;
                BtnRestore.IsEnabled = hasSelection;
                BtnDelete.IsEnabled = hasSelection;
            }
        }

        // 2. 安全還原：ZIP 內容就是 dats 資料夾的內容；優先使用正式 rom_data.sqlite3，
        // 同時保留舊版 rom_cache.sqlite3 備份的還原相容性。
        // 先解壓、驗證，再由外部程序等待本程式完全退出後替換，避免舊記憶體資料寫回。
        private async void BtnRestore_Click(object sender, RoutedEventArgs e)
        {
            if (!(BackupListBox.SelectedItem is BackupItem selectedItem))
                return;

            var result = TopmostMessageBox.Show(
                $"確定要還原備份 [{Path.GetFileName(selectedItem.FilePath)}] 嗎？\n\n" +
                "程式將先驗證備份，再關閉並安全替換 dats。\n" +
                "還原成功後會刪除 temp\\dats_rollback_...；若回復失敗則保留資料供救援。",
                "確認安全還原", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (result != MessageBoxResult.Yes)
                return;

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string stagingDir = Path.Combine(baseDir, $"dats_restore_{Guid.NewGuid():N}");
            string tempDir = Path.Combine(baseDir, "temp");
            Directory.CreateDirectory(tempDir);
            string rollbackDir = Path.Combine(tempDir, $"dats_rollback_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}");
            string logsDir = Path.Combine(baseDir, "logs");
            Directory.CreateDirectory(logsDir);
            string logPath = Path.Combine(logsDir, "restore_log.txt");

            try
            {
                Directory.CreateDirectory(stagingDir);
                using (var archive = ZipFile.OpenRead(selectedItem.FilePath))
                {
                    if (archive.Entries.Count == 0)
                        throw new InvalidDataException("備份 ZIP 是空的。");

                    string stagingRoot = Path.GetFullPath(stagingDir) + Path.DirectorySeparatorChar;
                    foreach (var entry in archive.Entries)
                    {
                        string destinationPath = Path.GetFullPath(Path.Combine(stagingDir, entry.FullName));
                        if (!destinationPath.StartsWith(stagingRoot, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException($"備份檔包含不安全的路徑：{entry.FullName}");

                        if (string.IsNullOrEmpty(entry.Name))
                        {
                            Directory.CreateDirectory(destinationPath);
                        }
                        else
                        {
                            string? parent = Path.GetDirectoryName(destinationPath);
                            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                            entry.ExtractToFile(destinationPath, true);
                        }
                    }
                }

                // SQLite 是唯一 ROM 主快取；新版備份使用正式 rom_data.sqlite3。
                // 舊版備份若只有 rom_cache.sqlite3，仍允許還原並由啟動流程執行既有升級。
                string stagedSqliteFileName = File.Exists(Path.Combine(stagingDir, "rom_data.sqlite3"))
                    ? "rom_data.sqlite3"
                    : "rom_cache.sqlite3";
                string stagedSqlite = Path.Combine(stagingDir, stagedSqliteFileName);
                if (!File.Exists(stagedSqlite))
                    throw new InvalidDataException(
                        "備份 ZIP 解壓後找不到 dats\\rom_data.sqlite3 或舊版 dats\\rom_cache.sqlite3。\n" +
                        "此備份不包含可還原的 SQLite ROM 快取；現有資料尚未被替換。");

                if (!RomCacheSqliteStore.IsValidDatabase(stagedSqlite))
                    throw new InvalidDataException(
                        $"備份中的 {stagedSqliteFileName} 完整性或結構驗證失敗，已拒絕還原。");

                // 由 PowerShell 外部程序等待本程式退出，再替換 dats；避免呼叫 RebootMainWindow/F5。
                string exePath = Process.GetCurrentProcess().MainModule?.FileName
                    ?? throw new InvalidOperationException("無法取得主程式執行檔路徑。");
                int currentPid = Process.GetCurrentProcess().Id;

                string ps = $@"
$ErrorActionPreference = 'Stop'
$baseDir = {PsQuote(baseDir)}
$stagingDir = {PsQuote(stagingDir)}
$rollbackDir = {PsQuote(rollbackDir)}
$tempDir = {PsQuote(tempDir)}
$exePath = {PsQuote(exePath)}
$logPath = {PsQuote(logPath)}
$logsDir = {PsQuote(logsDir)}
$pidToWait = {currentPid}
$cacheFileName = {PsQuote(stagedSqliteFileName)}
$oldMoved = $false
if (!(Test-Path -LiteralPath $logsDir)) {{ New-Item -ItemType Directory -Path $logsDir -Force | Out-Null }}
function Log([string]$message) {{ Add-Content -LiteralPath $logPath -Value ('[' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + '] ' + $message) -Encoding UTF8 }}
try {{
  Log '安全還原程序啟動，等待主程式結束。'
  try {{ Wait-Process -Id $pidToWait -Timeout 180 -ErrorAction Stop }} catch {{ if (Get-Process -Id $pidToWait -ErrorAction SilentlyContinue) {{ throw '等待主程式結束逾時。' }} }}
  if (!(Test-Path -LiteralPath (Join-Path $stagingDir $cacheFileName))) {{ throw ('暫存資料缺少 ' + $cacheFileName + '。') }}
  if (Test-Path -LiteralPath (Join-Path $baseDir 'dats')) {{ Move-Item -LiteralPath (Join-Path $baseDir 'dats') -Destination $rollbackDir; $oldMoved = $true }}
  try {{ Move-Item -LiteralPath $stagingDir -Destination (Join-Path $baseDir 'dats') }} catch {{
    if ($oldMoved -and !(Test-Path -LiteralPath (Join-Path $baseDir 'dats')) -and (Test-Path -LiteralPath $rollbackDir)) {{ Move-Item -LiteralPath $rollbackDir -Destination (Join-Path $baseDir 'dats') }}
    throw
  }}
  $installedCache = Join-Path (Join-Path $baseDir 'dats') $cacheFileName
  if (!(Test-Path -LiteralPath $installedCache) -or (Get-Item -LiteralPath $installedCache).Length -lt 100) {{ throw '還原後 SQLite 快取驗證失敗。' }}
  $installedHash = (Get-FileHash -LiteralPath $installedCache -Algorithm SHA256).Hash
  Log ('還原後 SQLite cache bytes=' + (Get-Item -LiteralPath $installedCache).Length + '; SHA256=' + $installedHash)
  Log ('SQLite ' + $cacheFileName + ' 已安裝完成；主程式已設定還原專用關閉旗標，應不會再把舊記憶體資料寫回。')
  if (Test-Path -LiteralPath $rollbackDir) {{ try {{ Remove-Item -LiteralPath $rollbackDir -Recurse -Force; Log '還原成功，已刪除 temp 中的 rollback 資料夾。' }} catch {{ Log ('刪除 rollback 資料夾失敗：' + $_.Exception.Message) }} }}
  Start-Process -FilePath $exePath -WorkingDirectory $baseDir
}} catch {{
  Log ('還原失敗：' + $_.Exception.Message)
  try {{
    $currentDats = Join-Path $baseDir 'dats'
    if ($oldMoved -and (Test-Path -LiteralPath $rollbackDir)) {{
      if (Test-Path -LiteralPath $currentDats) {{ Rename-Item -LiteralPath $currentDats -NewName ('dats_failed_' + (Get-Date -Format 'yyyyMMdd_HHmmss')) }}
      Move-Item -LiteralPath $rollbackDir -Destination $currentDats
      Log '已將原 dats 復原；rollback 已移回 dats，temp 不再保留該資料夾。'
    }}
  }} catch {{ Log ('回復原資料失敗：' + $_.Exception.Message) }}
  try {{ Start-Process -FilePath $exePath -WorkingDirectory $baseDir }} catch {{ Log ('重新啟動失敗：' + $_.Exception.Message) }}
}} finally {{
  try {{ if (Test-Path -LiteralPath $stagingDir) {{ Remove-Item -LiteralPath $stagingDir -Recurse -Force; Log '已清理還原暫存資料夾。' }} }} catch {{ Log ('清理暫存資料夾失敗：' + $_.Exception.Message) }}
}}
";

                string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(ps));
                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -ExecutionPolicy Bypass -EncodedCommand " + encoded,
                    WorkingDirectory = baseDir,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                var restoreProcess = Process.Start(psi);
                if (restoreProcess == null)
                {
                    throw new InvalidOperationException("無法啟動安全還原程序。");
                }
                restoreProcess.Dispose();
                TopmostMessageBox.Show(
                    "備份已通過初步驗證。程式即將關閉，由獨立程序在主程式完全退出後替換 dats。\n\n" +
                    "還原成功後會清除 temp\\dats_rollback_...；若回復失敗則保留以供救援。\n" +
                    "若有問題，請查看 logs\\restore_log.txt。",
                    "準備還原", MessageBoxButton.OK, MessageBoxImage.Information);

                // 明確告知主視窗這次關閉是為了還原；OnClosing 必須跳過舊 RAM 的 ROM 快取與選取狀態寫入。
                // 否則 async OnClosing 可能在外部程序替換 dats 後，將還原前的 B 再寫回 SQLite。
                _mainWindow.PrepareForBackupRestoreShutdown();
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                try { if (Directory.Exists(stagingDir)) await DeleteDirectoryWithRetryAsync(stagingDir, 3, 300); } catch { }
                TopmostMessageBox.Show(
                    $"還原未執行，現有 dats 尚未被替換。\n\n原因：{ex.Message}",
                    "安全還原已中止", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static string PsQuote(string value)
        {
            return "'" + value.Replace("'", "''") + "'";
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
                var result = TopmostMessageBox.Show($"確定要刪除備份 [{Path.GetFileName(selectedItem.FilePath)}] 嗎？", "確認刪除", MessageBoxButton.YesNo, MessageBoxImage.Question);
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
                        TopmostMessageBox.Show($"刪除失敗：{ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }

        // 複製 dats 時排除正式/舊版 SQLite 與 WAL/SHM sidecar；正式 ROM 資料庫
        // 只放入由 SQLite Online Backup API 建立並驗證過的 rom_data.sqlite3 快照。
        private static void CopyDatsForBackup(string sourceDirectory, string destinationDirectory, bool isDatsRoot = true)
        {
            Directory.CreateDirectory(destinationDirectory);
            foreach (string directory in Directory.GetDirectories(sourceDirectory))
            {
                string destination = Path.Combine(destinationDirectory, Path.GetFileName(directory));
                CopyDatsForBackup(directory, destination, false);
            }

            foreach (string file in Directory.GetFiles(sourceDirectory))
            {
                string name = Path.GetFileName(file);
                if (isDatsRoot &&
                    (name.Equals("rom_data.sqlite3", StringComparison.OrdinalIgnoreCase) ||
                     name.Equals("rom_cache.sqlite3", StringComparison.OrdinalIgnoreCase) ||
                     name.Equals("rom_data.sqlite3-wal", StringComparison.OrdinalIgnoreCase) ||
                     name.Equals("rom_data.sqlite3-shm", StringComparison.OrdinalIgnoreCase) ||
                     name.Equals("rom_data.sqlite3-journal", StringComparison.OrdinalIgnoreCase) ||
                     name.Equals("rom_cache.sqlite3-wal", StringComparison.OrdinalIgnoreCase) ||
                     name.Equals("rom_cache.sqlite3-shm", StringComparison.OrdinalIgnoreCase) ||
                     name.Equals("rom_cache.sqlite3-journal", StringComparison.OrdinalIgnoreCase)))
                    continue;

                string destination = Path.Combine(destinationDirectory, name);
                File.Copy(file, destination, true);
            }
        }
    }

    public class BackupItem
    {
        public string FilePath { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
    }
}