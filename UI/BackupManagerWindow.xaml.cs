using System;
using System.Text;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.ComponentModel;
using System.Reflection;
using System.Text.Json;
using System.Windows.Input;
using System.Windows.Threading;
using QuickPlayCSharp.Data;
using QuickPlayCSharp.Core;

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
            _datsDir = Path.Combine(AppDataPathManager.DataDirectory);
            _backupDir = AppDataPathManager.BackupDirectory;

            // 確保 backup 資料夾存在
            if (!Directory.Exists(_backupDir))
            {
                Directory.CreateDirectory(_backupDir);
            }

            LoadBackupList();
        }

        // 每次進入視窗或異動時，讀取 ZIP 及其內部版本資訊。
        // 舊備份沒有 backup_info.json 時，依相容規則視為 GPC v1.0.0。
        private void LoadBackupList()
        {
            BackupListBox.Items.Clear();
            if (Directory.Exists(_backupDir))
            {
                var zipFiles = Directory.GetFiles(_backupDir, "*.zip")
                                        .OrderByDescending(File.GetCreationTime);

                foreach (var file in zipFiles)
                {
                    if (!Path.GetExtension(file).Equals(".zip", StringComparison.OrdinalIgnoreCase))
                        continue;

                    BackupMetadataInfo metadata = ReadBackupMetadata(file);
                    string displayDate = metadata.BackupDate?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")
                        ?? File.GetCreationTime(file).ToString("yyyy-MM-dd HH:mm:ss");
                    string versionText = metadata.IsValid ? $"GPC v{metadata.GpcVersion}" : "GPC 版本資訊異常";

                    BackupListBox.Items.Add(new BackupItem
                    {
                        FilePath = file,
                        FileName = Path.GetFileNameWithoutExtension(file),
                        EditFileName = Path.GetFileNameWithoutExtension(file),
                        MetadataDisplay = $"{versionText}  |  {displayDate}",
                        BackupVersionDisplay = versionText,
                        BackupTimeDisplay = displayDate,
                        GpcVersion = metadata.GpcVersion,
                        MetadataIsValid = metadata.IsValid,
                        IsLegacyBackup = metadata.IsLegacy
                    });
                }
            }

            UpdateActionButtons();
        }

        private void BackupListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateActionButtons();
        }

        private void UpdateActionButtons()
        {
            bool isEditing = BackupListBox.Items.OfType<BackupItem>().Any(item => item.IsEditing);
            bool hasSelection = BackupListBox.SelectedItem is BackupItem selected && !selected.IsEditing;

            // 編輯任何備份名稱期間，禁止啟動新的備份流程，避免檔案清單異動衝突。
            BtnCreate.IsEnabled = !isEditing && !_isBackupRunning;
            BtnRestore.IsEnabled = hasSelection && !isEditing && !_isBackupRunning;
            BtnDelete.IsEnabled = hasSelection && !isEditing && !_isBackupRunning;
        }

        private void BackupName_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_isBackupRunning || e.ClickCount != 2 || !(sender is TextBlock textBlock) ||
                !(textBlock.DataContext is BackupItem item))
                return;

            BackupListBox.SelectedItem = item;
            item.EditFileName = Path.GetFileNameWithoutExtension(item.FileName);
            item.IsEditing = true;
            UpdateActionButtons();

            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (textBlock.Parent is Grid grid)
                {
                    TextBox? editor = grid.Children.OfType<TextBox>().FirstOrDefault();
                    if (editor != null)
                    {
                        editor.Focus();
                        editor.SelectAll();
                    }
                }
            }), DispatcherPriority.Input);
            e.Handled = true;
        }

        private void BackupNameEditor_KeyDown(object sender, KeyEventArgs e)
        {
            if (!(sender is TextBox editor) || !(editor.DataContext is BackupItem item))
                return;

            if (e.Key == Key.Escape)
            {
                item.IsEditing = false;
                item.EditFileName = Path.GetFileNameWithoutExtension(item.FileName);
                UpdateActionButtons();
                e.Handled = true;
                return;
            }

            if (e.Key != Key.Enter)
                return;

            e.Handled = true;
            string newBaseName = SanitizeBackupFileName(item.EditFileName);
            if (string.IsNullOrWhiteSpace(newBaseName))
            {
                TopmostMessageBox.Show(LocalizationManager.GetString("Bkp_NameEmpty"),
                    LocalizationManager.GetString("Bkp_Error"), MessageBoxButton.OK, MessageBoxImage.Warning);
                editor.Focus();
                return;
            }

            string newFileName = newBaseName + ".zip";
            string newPath = Path.Combine(_backupDir, newFileName);
            if (newPath.Equals(item.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                item.IsEditing = false;
                item.EditFileName = newBaseName;
                UpdateActionButtons();
                return;
            }

            if (File.Exists(newPath))
            {
                TopmostMessageBox.Show(string.Format(LocalizationManager.GetString("Bkp_NameAlreadyExists"), newFileName),
                    LocalizationManager.GetString("Bkp_Error"), MessageBoxButton.OK, MessageBoxImage.Warning);
                editor.Focus();
                editor.SelectAll();
                return;
            }

            MessageBoxResult confirm = TopmostMessageBox.Show(
                string.Format(LocalizationManager.GetString("Bkp_RenameConfirm"), item.FileName, newFileName),
                LocalizationManager.GetString("Bkp_RenameConfirmTitle"),
                MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes)
            {
                item.IsEditing = false;
                item.EditFileName = Path.GetFileNameWithoutExtension(item.FileName);
                UpdateActionButtons();
                return;
            }

            try
            {
                File.Move(item.FilePath, newPath);
                item.FilePath = newPath;
                item.FileName = newFileName;
                item.EditFileName = newBaseName;
                item.IsEditing = false;
                UpdateActionButtons();
            }
            catch (Exception ex)
            {
                TopmostMessageBox.Show(string.Format(LocalizationManager.GetString("Bkp_RenameFailed"), ex.Message),
                    LocalizationManager.GetString("Bkp_Error"), MessageBoxButton.OK, MessageBoxImage.Error);
                editor.Focus();
                editor.SelectAll();
            }
        }

        private static string SanitizeBackupFileName(string? value)
        {
            string name = (value ?? string.Empty).Trim();
            if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                name = name.Substring(0, name.Length - 4);
            foreach (char invalid in Path.GetInvalidFileNameChars())
                name = name.Replace(invalid, '_');
            return name.Trim().TrimEnd('.', ' ');
        }

        private string? PromptBackupFileName(string defaultBaseName)
        {
            var dialog = new Window
            {
                Title = LocalizationManager.GetString("Bkp_NamePromptTitle"),
                Width = 430,
                Height = 165,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                ShowInTaskbar = false,
                Topmost = true
            };

            var root = new StackPanel { Margin = new Thickness(14) };
            root.Children.Add(new TextBlock
            {
                Text = LocalizationManager.GetString("Bkp_NamePromptMessage"),
                Margin = new Thickness(0, 0, 0, 8),
                TextWrapping = TextWrapping.Wrap
            });
            var textBox = new TextBox { Text = defaultBaseName, Margin = new Thickness(0, 0, 0, 12), MinWidth = 380 };
            root.Children.Add(textBox);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var okButton = new Button { Content = LocalizationManager.GetString("Bkp_NameConfirm"), MinWidth = 78, Margin = new Thickness(0, 0, 8, 0), IsDefault = true, IsEnabled = true };
            var cancelButton = new Button { Content = LocalizationManager.GetString("Bkp_NameCancel"), MinWidth = 78, IsCancel = true };
            okButton.Click += (_, __) => { dialog.DialogResult = true; };
            buttons.Children.Add(okButton);
            buttons.Children.Add(cancelButton);
            root.Children.Add(buttons);
            dialog.Content = root;
            dialog.Loaded += (_, __) => { textBox.Focus(); textBox.SelectAll(); };
            return dialog.ShowDialog() == true ? textBox.Text : null;
        }

        private static string GetCurrentGpcVersion()
        {
            Version? version = Assembly.GetEntryAssembly()?.GetName().Version
                ?? Assembly.GetExecutingAssembly().GetName().Version;
            if (version == null) return "1.0.0";
            return new Version(version.Major, Math.Max(version.Minor, 0), Math.Max(version.Build, 0)).ToString(3);
        }

        private static BackupMetadataInfo ReadBackupMetadata(string zipPath)
        {
            try
            {
                using var archive = ZipFile.OpenRead(zipPath);
                var entry = archive.Entries.FirstOrDefault(e =>
                    e.FullName.Equals("backup_info.json", StringComparison.OrdinalIgnoreCase));
                if (entry == null)
                {
                    return new BackupMetadataInfo
                    {
                        GpcVersion = "1.0.0",
                        BackupDate = File.GetCreationTime(zipPath),
                        IsLegacy = true,
                        IsValid = true
                    };
                }

                using var stream = entry.Open();
                using var reader = new StreamReader(stream, Encoding.UTF8);
                using var document = JsonDocument.Parse(reader.ReadToEnd());
                JsonElement root = document.RootElement;
                string version = root.TryGetProperty("GPCVersion", out var versionElement)
                    ? versionElement.GetString() ?? string.Empty : string.Empty;
                if (!Version.TryParse(version, out _))
                    return new BackupMetadataInfo { GpcVersion = "未知", IsValid = false };

                string dateText = root.TryGetProperty("BackupDate", out var dateElement)
                    ? dateElement.GetString() ?? string.Empty : string.Empty;
                DateTimeOffset? backupDate = DateTimeOffset.TryParse(dateText, out var parsedDate)
                    ? parsedDate : new DateTimeOffset(File.GetCreationTime(zipPath));

                string formatVersion = root.TryGetProperty("BackupFormatVersion", out var formatElement)
                    ? formatElement.GetString() ?? string.Empty : string.Empty;

                return new BackupMetadataInfo
                {
                    GpcVersion = version,
                    BackupFormatVersion = formatVersion,
                    BackupDate = backupDate,
                    IsLegacy = false,
                    IsValid = true
                };
            }
            catch
            {
                return new BackupMetadataInfo { GpcVersion = "未知", IsValid = false };
            }
        }

        // 1. 產生備份：建立 backup 資料夾，把 dats 資料夾整個壓縮成 ZIP，檔名用日期與時間
        private async void BtnCreate_Click(object sender, RoutedEventArgs e)
        {
            if (_isBackupRunning)
                return;

            // 從顯示確認視窗前就鎖定產生備份按鈕，避免使用者重複啟動備份流程。
            _isBackupRunning = true;
            var backupTimer = Stopwatch.StartNew();
            GpcDebug.WriteLine($"[Backup][Start] time={DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}; datsDir={_datsDir}; backupDir={_backupDir}; buildBasicDataPromptPending=True");
            BtnCreate.IsEnabled = false;
            BtnClose.IsEnabled = false;

            // 先詢問是否在備份前建立 / 重建一般平台基本遊戲資料。
            var buildBasicDataResult = TopmostMessageBox.Show(
                LocalizationManager.GetString("Bkp_PreBackupQuestion"),
                LocalizationManager.GetString("Bkp_PreBackupTitle"),
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);

            // 按下「取消」時解除鎖定並恢復按鈕，其他備份前置作業都不執行。
            GpcDebug.WriteLine($"[Backup][PreBackupChoice] choice={buildBasicDataResult}");
            if (buildBasicDataResult == MessageBoxResult.Cancel)
            {
                GpcDebug.WriteLine("[Backup][Cancelled] stage=pre-backup-question");
                _isBackupRunning = false;
                BtnCreate.IsEnabled = true;
                BtnClose.IsEnabled = true;
                return;
            }

            string? partialZipPath = null;
            string? backupStagingDir = null;
            string zipFileName = string.Empty;
            string targetZipPath = string.Empty;
            bool overwriteExisting = false;
            BtnRestore.IsEnabled = false;
            BtnDelete.IsEnabled = false;
            BackupListBox.IsEnabled = false;
            SetBackupStatus(LocalizationManager.GetString("Bkp_StatusPreparing"));

            try
            {
                if (!Directory.Exists(_datsDir))
                {
                    TopmostMessageBox.Show(LocalizationManager.GetString("Bkp_MissingDats"), LocalizationManager.GetString("Bkp_Error"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (!Directory.Exists(_backupDir))
                    Directory.CreateDirectory(_backupDir);

                // 預設檔名沿用舊版 yyyyMMdd_HHmmss，不加入版本號或其他字串。
                string? requestedBaseName = PromptBackupFileName(DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                if (requestedBaseName == null)
                    return;

                string safeBaseName = SanitizeBackupFileName(requestedBaseName);
                if (string.IsNullOrWhiteSpace(safeBaseName))
                {
                    TopmostMessageBox.Show(LocalizationManager.GetString("Bkp_NameEmpty"),
                        LocalizationManager.GetString("Bkp_Error"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                zipFileName = safeBaseName + ".zip";
                targetZipPath = Path.Combine(_backupDir, zipFileName);
                overwriteExisting = File.Exists(targetZipPath);
                if (overwriteExisting)
                {
                    MessageBoxResult overwriteChoice = TopmostMessageBox.Show(
                        string.Format(LocalizationManager.GetString("Bkp_NameOverwriteConfirm"), zipFileName),
                        LocalizationManager.GetString("Bkp_RenameConfirmTitle"),
                        MessageBoxButton.YesNo, MessageBoxImage.Warning);
                    if (overwriteChoice != MessageBoxResult.Yes)
                        return;
                }

                // 使用者選「是」才建立一般平台基本遊戲資料；失敗則中止備份。
                if (buildBasicDataResult == MessageBoxResult.Yes)
                {
                    SetBackupStatus(LocalizationManager.GetString("Bkp_StatusBuildingBasicData"));
                    // BuildPlatformBasicGameDataForBackup 會讀取主視窗的遊戲資料與平台集合；
                    // 這些資料可能與 WPF 綁定 / CollectionView 有關，不可直接從背景執行緒存取，
                    // 否則會發生「呼叫執行緒無法存取此物件」例外。此處回到 UI 執行緒執行，
                    // ZIP 壓縮仍維持背景執行，避免再次觸發跨執行緒例外。
                    var basicDataTimer = Stopwatch.StartNew();
                    GpcDebug.WriteLine("[Backup][PlatformBasicDB] build-start");
                    bool basicDataBuilt = _mainWindow.BuildPlatformBasicGameDataForBackup();
                    GpcDebug.WriteLine($"[Backup][PlatformBasicDB] build-finish success={basicDataBuilt}; elapsedMs={basicDataTimer.ElapsedMilliseconds}");
                    if (!basicDataBuilt)
                    {
                        TopmostMessageBox.Show(
                            LocalizationManager.GetString("Bkp_BasicDataBuildFailed"),
                            LocalizationManager.GetString("Bkp_CancelledTitle"),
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
                GpcDebug.WriteLine($"[Backup][SQLiteSnapshot] start; path={snapshotPath}");
                bool userCancelledWriteWait = false;

                void ShowWriteWaitingStatus(string sqlitePath)
                {
                    SetBackupStatus(string.Format(LocalizationManager.GetString("Bkp_StatusWaitingForWrite"), Path.GetFileName(sqlitePath)));
                    if (IsVisible) Activate();
                }

                try
                {
                    cachePrepared = await _mainWindow.PrepareRomCacheForBackupAsync(
                        snapshotPath,
                        onWaitingForWrite: ShowWriteWaitingStatus,
                        onWaitTimeout: sqlitePath =>
                        {
                            SetBackupStatus(string.Format(LocalizationManager.GetString("Bkp_StatusWriteWaitTimeout"), Path.GetFileName(sqlitePath)));
                            if (IsVisible) Activate();
                            MessageBoxResult choice = TopmostMessageBox.Show(
                                string.Format(LocalizationManager.GetString("Bkp_WriteWaitQuestion"), Path.GetFileName(sqlitePath)),
                                LocalizationManager.GetString("Bkp_WriteWaitTitle"),
                                MessageBoxButton.YesNo,
                                MessageBoxImage.Warning);
                            if (choice == MessageBoxResult.Yes)
                            {
                                ShowWriteWaitingStatus(sqlitePath);
                                return Task.FromResult(true);
                            }

                            userCancelledWriteWait = true;
                            return Task.FromResult(false);
                        });
                }
                finally
                {
                    if (IsVisible) Activate();
                }

                GpcDebug.WriteLine($"[Backup][SQLiteSnapshot] finish success={cachePrepared}; elapsedMs={backupTimer.ElapsedMilliseconds}");
                if (!cachePrepared)
                {
                    try { if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, true); } catch { }
                    if (userCancelledWriteWait)
                    {
                        TopmostMessageBox.Show(
                            LocalizationManager.GetString("Bkp_UserCancelled"),
                            LocalizationManager.GetString("Bkp_Cancelled"), MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    else
                    {
                        TopmostMessageBox.Show(
                            LocalizationManager.GetString("Bkp_SnapshotPrepareFailed"),
                            LocalizationManager.GetString("Bkp_NotCompleted"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                    return;
                }

                try
                {
                    SetBackupStatus(LocalizationManager.GetString("Bkp_StatusSnapshotCreated"));

                    // 複製 dats 可能涉及大量檔案與磁碟 I/O，移至背景執行緒，
                    // 避免阻塞 WPF UI Thread，導致備份視窗無法重繪或看似消失。
                    var copyTimer = Stopwatch.StartNew();
                    GpcDebug.WriteLine("[Backup][CopyDats] start");
                    await Task.Run(() => CopyDatsForBackup(_datsDir, stagingDir));
                    GpcDebug.WriteLine($"[Backup][CopyDats] finish elapsedMs={copyTimer.ElapsedMilliseconds}");
                }
                catch
                {
                    try { if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, true); } catch { }
                    throw;
                }

                // 備份版本資訊放在 ZIP 根目錄；還原時會略過此檔，不會寫進 dats。
                var backupMetadata = new
                {
                    GPCVersion = GetCurrentGpcVersion(),
                    BackupFormatVersion = "1.0",
                    BackupDate = DateTimeOffset.Now.ToString("o")
                };
                string metadataPath = Path.Combine(stagingDir, "backup_info.json");
                File.WriteAllText(metadataPath,
                    JsonSerializer.Serialize(backupMetadata, new JsonSerializerOptions { WriteIndented = true }),
                    new UTF8Encoding(false));

                partialZipPath = targetZipPath + ".partial";
                SetBackupStatus(LocalizationManager.GetString("Bkp_StatusCompressing"));

                // ZIP 壓縮是 CPU / 磁碟密集工作，移到背景執行，避免凍結 WPF UI。
                // 先寫入 .partial，壓縮成功後才改成正式 .zip，避免留下看似完成的壞備份。
                try
                {
                    var zipTimer = Stopwatch.StartNew();
                    GpcDebug.WriteLine($"[Backup][Compress] start; stagingDir={stagingDir}; output={partialZipPath}");
                    await Task.Run(() => ZipFile.CreateFromDirectory(stagingDir, partialZipPath, CompressionLevel.Optimal, false));
                    GpcDebug.WriteLine($"[Backup][Compress] finish elapsedMs={zipTimer.ElapsedMilliseconds}; bytes={(File.Exists(partialZipPath) ? new FileInfo(partialZipPath).Length : 0)}");
                }
                finally
                {
                    try { if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, true); } catch { }
                }

                File.Move(partialZipPath, targetZipPath, overwriteExisting);
                GpcDebug.WriteLine($"[Backup][Publish] path={targetZipPath}; overwrite={overwriteExisting}; bytes={new FileInfo(targetZipPath).Length}");
                partialZipPath = null;

                SetBackupStatus(LocalizationManager.GetString("Bkp_StatusComplete"));
                Title = _originalWindowTitle;
                TopmostMessageBox.Show(string.Format(LocalizationManager.GetString("Bkp_Success"), zipFileName), LocalizationManager.GetString("Bkp_Complete"), MessageBoxButton.OK, MessageBoxImage.Information);
                LoadBackupList();
                GpcDebug.WriteLine($"[Backup][Complete] file={zipFileName}; totalElapsedMs={backupTimer.ElapsedMilliseconds}");
            }
            catch (Exception ex)
            {
                GpcDebug.WriteLine($"[Backup][Failed] elapsedMs={backupTimer.ElapsedMilliseconds}; target={targetZipPath}; exception={ex}");
                if (!string.IsNullOrWhiteSpace(partialZipPath))
                {
                    try { if (File.Exists(partialZipPath)) File.Delete(partialZipPath); }
                    catch { /* 清理失敗不覆蓋原始備份錯誤。 */ }
                }
                TopmostMessageBox.Show(string.Format(LocalizationManager.GetString("Bkp_CreateFailed"), ex.Message), LocalizationManager.GetString("Bkp_Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                if (!string.IsNullOrWhiteSpace(backupStagingDir) && Directory.Exists(backupStagingDir))
                {
                    try { Directory.Delete(backupStagingDir, true); } catch { }
                }
                _isBackupRunning = false;
                Title = _originalWindowTitle;
                SetBackupStatus(string.Empty);
                BtnCreate.IsEnabled = true;
                BtnClose.IsEnabled = true;
                BackupListBox.IsEnabled = true;
                bool hasSelection = BackupListBox.SelectedItem != null;
                BtnRestore.IsEnabled = hasSelection;
                BtnDelete.IsEnabled = hasSelection;
            }
        }

        private string _lastBackupStatus = string.Empty;

        private void SetBackupStatus(string message)
        {
            // 狀態列同時作為備份等待訊息窗：等待 SQLite 寫入時持續顯示，
            // 不以模態視窗阻塞備份流程，避免影響 UI Dispatcher 與取消/逾時處理。
            if (!string.Equals(_lastBackupStatus, message, StringComparison.Ordinal))
            {
                _lastBackupStatus = message ?? string.Empty;
                GpcDebug.WriteLine($"[Backup][Status] {(_lastBackupStatus.Length == 0 ? "(clear)" : _lastBackupStatus)}");
            }

            if (FindName("BackupStatusText") is TextBlock statusText)
            {
                statusText.Text = message;
                statusText.Visibility = string.IsNullOrWhiteSpace(message)
                    ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        private void Window_Closing(object? sender, CancelEventArgs e)
        {
            if (_isBackupRunning)
            {
                e.Cancel = true;
                SetBackupStatus(LocalizationManager.GetString("Bkp_StatusRunningCannotClose"));
                Activate();
            }
        }

        // 2. 安全還原：ZIP 內容就是 dats 資料夾的內容；優先使用正式 rom_data.sqlite3，
        // 同時保留舊版 rom_cache.sqlite3 備份的還原相容性。
        // 先解壓、驗證，再由外部程序等待本程式完全退出後替換，避免舊記憶體資料寫回。
        private async void BtnRestore_Click(object sender, RoutedEventArgs e)
        {
            if (!(BackupListBox.SelectedItem is BackupItem selectedItem))
                return;

            BackupMetadataInfo selectedMetadata = ReadBackupMetadata(selectedItem.FilePath);
            string currentVersionText = GetCurrentGpcVersion();
            if (!selectedMetadata.IsValid)
            {
                MessageBoxResult metadataChoice = TopmostMessageBox.Show(
                    LocalizationManager.GetString("Bkp_InvalidMetadataWarning"),
                    LocalizationManager.GetString("Bkp_RestoreConfirmTitle"),
                    MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (metadataChoice != MessageBoxResult.Yes)
                    return;
            }
            else if (Version.TryParse(selectedMetadata.GpcVersion, out Version? backupVersion) &&
                     Version.TryParse(currentVersionText, out Version? currentVersion) &&
                     backupVersion < currentVersion)
            {
                MessageBoxResult olderVersionChoice = TopmostMessageBox.Show(
                    string.Format(LocalizationManager.GetString("Bkp_OlderVersionWarning"),
                        selectedMetadata.GpcVersion, currentVersionText),
                    LocalizationManager.GetString("Bkp_RestoreConfirmTitle"),
                    MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (olderVersionChoice != MessageBoxResult.Yes)
                    return;
            }

            var result = TopmostMessageBox.Show(
                string.Format(LocalizationManager.GetString("Bkp_RestoreConfirm"), Path.GetFileName(selectedItem.FilePath)) + "\n\n" + LocalizationManager.GetString("Bkp_RestoreExternalAppsWarning"),
                LocalizationManager.GetString("Bkp_RestoreConfirmTitle"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (result != MessageBoxResult.Yes)
                return;

            string appDir = AppDomain.CurrentDomain.BaseDirectory;
            string baseDir = Path.GetDirectoryName(AppDataPathManager.DataRootDirectory)!;
            string stagingDir = Path.Combine(AppDataPathManager.TempDirectory, $"dats_restore_{Guid.NewGuid():N}");
            string tempDir = AppDataPathManager.TempDirectory;
            Directory.CreateDirectory(tempDir);
            string rollbackDir = Path.Combine(tempDir, $"dats_rollback_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}");
            string logsDir = AppDataPathManager.LogsDirectory;
            Directory.CreateDirectory(logsDir);
            string logPath = Path.Combine(logsDir, "restore_log.txt");

            try
            {
                Directory.CreateDirectory(stagingDir);
                using (var archive = ZipFile.OpenRead(selectedItem.FilePath))
                {
                    if (archive.Entries.Count == 0)
                        throw new InvalidDataException(LocalizationManager.GetString("Bkp_EmptyZip"));

                    string stagingRoot = Path.GetFullPath(stagingDir) + Path.DirectorySeparatorChar;
                    foreach (var entry in archive.Entries)
                    {
                        if (entry.FullName.Equals("backup_info.json", StringComparison.OrdinalIgnoreCase))
                            continue;

                        string destinationPath = Path.GetFullPath(Path.Combine(stagingDir, entry.FullName));
                        if (!destinationPath.StartsWith(stagingRoot, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException(string.Format(LocalizationManager.GetString("Bkp_UnsafeZipPath"), entry.FullName));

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
                    throw new InvalidDataException(LocalizationManager.GetString("Bkp_MissingSqlite"));
                if (!RomCacheSqliteStore.IsValidDatabase(stagedSqlite))
                    throw new InvalidDataException(
                        string.Format(LocalizationManager.GetString("Bkp_InvalidSqlite"), stagedSqliteFileName));

                // 由 PowerShell 外部程序等待本程式退出，再替換 dats；避免呼叫 RebootMainWindow/F5。
                string exePath = Process.GetCurrentProcess().MainModule?.FileName
                    ?? throw new InvalidOperationException(LocalizationManager.GetString("Bkp_MissingExePath"));
                int currentPid = Process.GetCurrentProcess().Id;

                string ps = $@"
$ErrorActionPreference = 'Stop'
$baseDir = {PsQuote(baseDir)}
$appDir = {PsQuote(appDir)}
$stagingDir = {PsQuote(stagingDir)}
$rollbackDir = {PsQuote(rollbackDir)}
$tempDir = {PsQuote(tempDir)}
$exePath = {PsQuote(exePath)}
$logPath = {PsQuote(logPath)}
$logsDir = {PsQuote(logsDir)}
$restoreFailureTitle = {PsQuote(LocalizationManager.GetString("Bkp_RestoreFailedAfterRestartTitle"))}
$restartFailureTitle = {PsQuote(LocalizationManager.GetString("Bkp_RestartFailedAfterRestoreTitle"))}
$restartFailureMessage = {PsQuote(LocalizationManager.GetString("Bkp_RestartFailedAfterRestore"))}
$restoreFailureMessage = {PsQuote(LocalizationManager.GetString("Bkp_RestoreFailedAfterRestart"))}
$pidToWait = {currentPid}
$cacheFileName = {PsQuote(stagedSqliteFileName)}
$oldMoved = $false
$installCompleted = $false
if (!(Test-Path -LiteralPath $logsDir)) {{ New-Item -ItemType Directory -Path $logsDir -Force | Out-Null }}
function Log([string]$message) {{
  try {{
    if (!(Test-Path -LiteralPath $logsDir)) {{ New-Item -ItemType Directory -Path $logsDir -Force | Out-Null }}
    Add-Content -LiteralPath $logPath -Value ('[' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss.fff') + '] ' + $message) -Encoding UTF8
  }} catch {{ }}
}}
function Move-DirectoryWithRetry([string]$source, [string]$destination, [string]$step) {{
  $lastError = $null
  for ($attempt = 1; $attempt -le 40; $attempt++) {{
    try {{
      Move-Item -LiteralPath $source -Destination $destination -ErrorAction Stop
      Log ($step + ' 成功：' + $source + ' -> ' + $destination)
      return
    }} catch {{
      $lastError = $_.Exception.Message
      Log ($step + ' 失敗，等待重試 (' + $attempt + '/40)：source=' + $source + '; destination=' + $destination + '; error=' + $lastError)
      if ($attempt -lt 40) {{ Start-Sleep -Milliseconds 500 }}
    }}
  }}
  throw ($step + ' 重試 40 次仍失敗。source=' + $source + '; destination=' + $destination + '; error=' + $lastError)
}}
try {{
  Log '安全還原程序啟動。'
  Log ('主程式 PID=' + $pidToWait + '; EXE=' + $exePath + '; WorkingDirectory=' + $appDir)
  if (!(Test-Path -LiteralPath $exePath -PathType Leaf)) {{ throw ('找不到主程式執行檔：' + $exePath) }}
  try {{ Wait-Process -Id $pidToWait -Timeout 180 -ErrorAction Stop }} catch {{ if (Get-Process -Id $pidToWait -ErrorAction SilentlyContinue) {{ throw '等待主程式結束逾時。' }} }}
  Log '已確認主程式結束，開始檢查並替換 dats。'
  if (!(Test-Path -LiteralPath (Join-Path $stagingDir $cacheFileName))) {{ throw ('暫存資料缺少 ' + $cacheFileName + '。') }}
  if (Test-Path -LiteralPath (Join-Path $baseDir 'dats')) {{
    Move-DirectoryWithRetry (Join-Path $baseDir 'dats') $rollbackDir '移動原 dats 至 rollback'
    $oldMoved = $true
  }}
  try {{ Move-DirectoryWithRetry $stagingDir (Join-Path $baseDir 'dats') '安裝還原 dats' }} catch {{
    if ($oldMoved -and !(Test-Path -LiteralPath (Join-Path $baseDir 'dats')) -and (Test-Path -LiteralPath $rollbackDir)) {{
      Move-DirectoryWithRetry $rollbackDir (Join-Path $baseDir 'dats') '還原失敗後復原原 dats'
    }}
    throw
  }}
  $installedCache = Join-Path (Join-Path $baseDir 'dats') $cacheFileName
  if (!(Test-Path -LiteralPath $installedCache) -or (Get-Item -LiteralPath $installedCache).Length -lt 100) {{ throw '還原後 SQLite 快取驗證失敗。' }}
  $installedHash = (Get-FileHash -LiteralPath $installedCache -Algorithm SHA256).Hash
  Log ('還原後 SQLite cache bytes=' + (Get-Item -LiteralPath $installedCache).Length + '; SHA256=' + $installedHash)
  Log ('SQLite ' + $cacheFileName + ' 已安裝完成。')
  $installCompleted = $true

  # 還原與重新啟動分開處理：若 GPC 無法啟動，不回滾已安裝的備份資料，
  # 保留 rollback 供人工復原，並在 log 明確記錄啟動結果。
  try {{
    $restartProcess = Start-Process -FilePath $exePath -WorkingDirectory $appDir -PassThru -ErrorAction Stop
    if ($null -eq $restartProcess) {{ throw 'Start-Process 未回傳新 GPC 程序。' }}
    Log ('已送出 GPC 重新啟動命令；NewPID=' + $restartProcess.Id)
    Start-Sleep -Seconds 3
    $runningRestartProcess = Get-Process -Id $restartProcess.Id -ErrorAction SilentlyContinue
    if ($null -eq $runningRestartProcess) {{ throw ('GPC 新程序未持續執行；NewPID=' + $restartProcess.Id) }}
    Log ('GPC 重新啟動成功；NewPID=' + $restartProcess.Id + '; ProcessName=' + $runningRestartProcess.ProcessName)
    if (Test-Path -LiteralPath $rollbackDir) {{
      try {{ Remove-Item -LiteralPath $rollbackDir -Recurse -Force; Log 'GPC 已成功啟動，已刪除 temp 中的 rollback 資料夾。' }}
      catch {{ Log ('GPC 已啟動，但刪除 rollback 資料夾失敗：' + $_.Exception.Message) }}
    }}
  }} catch {{
    $restartErrorMessage = $_.Exception.Message
    Log ('備份資料已還原，但 GPC 重新啟動失敗：' + $restartErrorMessage)
    if (Test-Path -LiteralPath $rollbackDir) {{ Log ('原始 dats rollback 保留於：' + $rollbackDir) }}
    try {{
      $ws = New-Object -ComObject WScript.Shell
      [void]$ws.Popup(($restartFailureMessage + ""`r`n`r`n"" + $restartErrorMessage), 0, $restartFailureTitle, 0x10)
    }} catch {{ Log ('顯示重新啟動失敗通知失敗：' + $_.Exception.Message) }}
  }}
}} catch {{
  $restoreErrorMessage = $_.Exception.Message
  Log ('還原失敗：' + $restoreErrorMessage)
  if (!$installCompleted) {{
    try {{
      $currentDats = Join-Path $baseDir 'dats'
      if ($oldMoved -and (Test-Path -LiteralPath $rollbackDir)) {{
        if (Test-Path -LiteralPath $currentDats) {{ Rename-Item -LiteralPath $currentDats -NewName ('dats_failed_' + (Get-Date -Format 'yyyyMMdd_HHmmss')) }}
        Move-DirectoryWithRetry $rollbackDir $currentDats '例外處理時復原原 dats'
        Log '已將原 dats 復原；rollback 已移回 dats，temp 不再保留該資料夾。'
      }}
    }} catch {{ Log ('回復原資料失敗：' + $_.Exception.Message) }}
    try {{
      $restartProcess = Start-Process -FilePath $exePath -WorkingDirectory $appDir -PassThru -ErrorAction Stop
      Log ('還原失敗後已嘗試重新啟動原 GPC；NewPID=' + $restartProcess.Id)
      Start-Sleep -Seconds 2
      $ws = New-Object -ComObject WScript.Shell
      [void]$ws.Popup(($restoreFailureMessage + ""`r`n`r`n"" + $restoreErrorMessage), 0, $restoreFailureTitle, 0x10)
    }} catch {{ Log ('還原失敗後重新啟動或顯示通知失敗：' + $_.Exception.Message) }}
  }}
}} finally {{
  try {{ if (Test-Path -LiteralPath $stagingDir) {{ Remove-Item -LiteralPath $stagingDir -Recurse -Force; Log '已清理還原暫存資料夾。' }} }} catch {{ Log ('清理暫存資料夾失敗：' + $_.Exception.Message) }}
}}
";

                // 先由主程式寫入啟動紀錄；即使 PowerShell 無法啟動或在建立自身 log 前中止，
                // 仍能知道使用的執行檔、工作目錄、PID 與備份檔案。
                File.AppendAllText(
                    logPath,
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] 主程式已準備啟動安全還原程序；PID={currentPid}; EXE={exePath}; WorkingDirectory={appDir}; Backup={selectedItem.FilePath}{Environment.NewLine}",
                    new UTF8Encoding(false));

                string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(ps));
                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -ExecutionPolicy Bypass -EncodedCommand " + encoded,
                    WorkingDirectory = appDir,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                var restoreProcess = Process.Start(psi);
                if (restoreProcess == null)
                {
                    File.AppendAllText(logPath,
                        $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] 啟動 PowerShell 還原程序失敗：Process.Start 回傳 null。{Environment.NewLine}",
                        new UTF8Encoding(false));
                    throw new InvalidOperationException(LocalizationManager.GetString("Bkp_CannotStartRestore"));
                }
                File.AppendAllText(logPath,
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] PowerShell 還原程序已建立；PID={restoreProcess.Id}{Environment.NewLine}",
                    new UTF8Encoding(false));
                restoreProcess.Dispose();
                TopmostMessageBox.Show(
                    LocalizationManager.GetString("Bkp_RestoreLaunchInfo"),
                    LocalizationManager.GetString("Bkp_PrepareRestoreTitle"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                // 明確告知主視窗這次關閉是為了還原；OnClosing 必須跳過舊 RAM 的 ROM 快取與選取狀態寫入。
                // 否則 async OnClosing 可能在外部程序替換 dats 後，將還原前的 B 再寫回 SQLite。
                _mainWindow.PrepareForBackupRestoreShutdown();
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                try { if (Directory.Exists(stagingDir)) await DeleteDirectoryWithRetryAsync(stagingDir, 3, 300); } catch { }
                TopmostMessageBox.Show(
                    string.Format(LocalizationManager.GetString("Bkp_RestoreAborted"), ex.Message),
                    LocalizationManager.GetString("Bkp_RestoreAbortedTitle"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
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

            throw new IOException(string.Format(LocalizationManager.GetString("Bkp_MoveDirectoryFailed"), attempts, source), lastError);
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

            throw new IOException(string.Format(LocalizationManager.GetString("Bkp_DeleteDirectoryFailed"), attempts, directory), lastError);
        }

        // 3. 移除備份：直接把選取的檔案砍掉
        private void BtnDelete_Click(object sender, RoutedEventArgs e)
        {
            if (BackupListBox.SelectedItem is BackupItem selectedItem)
            {
                var result = TopmostMessageBox.Show(string.Format(LocalizationManager.GetString("Bkp_DeleteConfirm"), Path.GetFileName(selectedItem.FilePath)), LocalizationManager.GetString("Bkp_DeleteConfirmTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question);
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
                        TopmostMessageBox.Show(string.Format(LocalizationManager.GetString("Bkp_DeleteFailed"), ex.Message), LocalizationManager.GetString("Bkp_Error"), MessageBoxButton.OK, MessageBoxImage.Error);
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

    public sealed class BackupMetadataInfo
    {
        public string BackupVersionDisplay { get; set; } = "GPC v1.0.0";
        public string BackupTimeDisplay { get; set; } = string.Empty;
        public string GpcVersion { get; set; } = "1.0.0";
        public string BackupFormatVersion { get; set; } = string.Empty;
        public DateTimeOffset? BackupDate { get; set; }
        public bool IsLegacy { get; set; }
        public bool IsValid { get; set; }
    }

    public class BackupItem : INotifyPropertyChanged
    {
        private string _filePath = string.Empty;
        private string _fileName = string.Empty;
        private string _editFileName = string.Empty;
        private string _metadataDisplay = string.Empty;
        private bool _isEditing;

        public string FilePath { get => _filePath; set { _filePath = value; OnPropertyChanged(nameof(FilePath)); } }
        public string FileName { get => _fileName; set { _fileName = value; OnPropertyChanged(nameof(FileName)); } }
        public string EditFileName { get => _editFileName; set { _editFileName = value; OnPropertyChanged(nameof(EditFileName)); } }
        public string MetadataDisplay { get => _metadataDisplay; set { _metadataDisplay = value; OnPropertyChanged(nameof(MetadataDisplay)); } }
        public string BackupVersionDisplay { get; set; } = "GPC v1.0.0";
        public string BackupTimeDisplay { get; set; } = string.Empty;
        public string GpcVersion { get; set; } = "1.0.0";
        public bool MetadataIsValid { get; set; }
        public bool IsLegacyBackup { get; set; }
        public bool IsEditing { get => _isEditing; set { _isEditing = value; OnPropertyChanged(nameof(IsEditing)); } }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged(string propertyName) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}