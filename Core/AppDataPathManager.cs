using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows;

namespace QuickPlayCSharp.Core
{
    /// <summary>統一管理 GPC 使用者資料目錄，確保一般情況只有一組有效資料。</summary>
    public static class AppDataPathManager
    {
        private static readonly string ProgramDirectory = AppDomain.CurrentDomain.BaseDirectory;
        private static readonly string LocalRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GamePowerCenter");
        private static string? _dataRoot;
        private static bool _initialized;

        public static string DataRootDirectory => _dataRoot ?? Path.Combine(ProgramDirectory, "dats");
        public static string DataDirectory => DataRootDirectory;
        public static string BackupDirectory => Path.Combine(Path.GetDirectoryName(DataRootDirectory)!, "backup");
        public static string IconsDirectory => Path.Combine(Path.GetDirectoryName(DataRootDirectory)!, "icons");
        public static string ExportsDirectory => Path.Combine(Path.GetDirectoryName(DataRootDirectory)!, "exports");
        public static string LogsDirectory => Path.Combine(Path.GetDirectoryName(DataRootDirectory)!, "logs");
        public static string ScreenshotsDirectory => Path.Combine(Path.GetDirectoryName(DataRootDirectory)!, "screenshots");
        public static string TempDirectory => Path.Combine(Path.GetDirectoryName(DataRootDirectory)!, "temp");
        public static string TranslationsDirectory => Path.Combine(Path.GetDirectoryName(DataRootDirectory)!, "translations");
        public static string ProgramIconsDirectory => Path.Combine(ProgramDirectory, "icons");
        public static string LocalDataDirectory => Path.Combine(LocalRoot, "dats");
        public static string ProgramDataDirectory => Path.Combine(ProgramDirectory, "dats");

        public static void Initialize()
        {
            if (_initialized) return;
            string programDb = Path.Combine(ProgramDataDirectory, "rom_data.sqlite3");
            string localDb = Path.Combine(LocalDataDirectory, "rom_data.sqlite3");
            bool programHasDb = File.Exists(programDb);
            bool localHasDb = File.Exists(localDb);
            bool programWritable = CanWriteDirectory(ProgramDataDirectory, create: false);
            bool localWritable = CanWriteDirectory(LocalDataDirectory, create: false);

            if (programHasDb && localHasDb && programWritable && localWritable)
            {
                MessageBoxResult choice = MessageBox.Show(
                    "偵測到 GPC 程式目錄與使用者資料目錄都存在資料庫，且兩邊都可以寫入。\n\n" +
                    "是：保留 GPC 程式目錄\n" + ProgramDataDirectory + "\n\n" +
                    "否：保留 LocalAppData\n" + LocalDataDirectory + "\n\n" +
                    "未保留的一方會先完整備份至保留位置的 backup，再刪除原 dats。",
                    "GamePowerCenter - 資料目錄衝突", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
                if (choice == MessageBoxResult.Cancel)
                    throw new OperationCanceledException("使用者取消資料目錄選擇。");

                bool keepProgram = choice == MessageBoxResult.Yes;
                string keep = keepProgram ? ProgramDataDirectory : LocalDataDirectory;
                string discard = keepProgram ? LocalDataDirectory : ProgramDataDirectory;
                if (!CreateAndVerifyBackup(discard, keep))
                    throw new IOException("另一組 dats 備份失敗或驗證失敗，原始資料均已保留，GPC 停止啟動。");
                Directory.Delete(discard, recursive: true);
                _dataRoot = keep;
            }
            else if (programHasDb && programWritable)
            {
                _dataRoot = ProgramDataDirectory;
            }
            else if (localHasDb && localWritable)
            {
                _dataRoot = LocalDataDirectory;
            }
            else if (programHasDb)
            {
                // 程式目錄有資料庫但不可寫入：先安全複製整個 dats 到 LocalAppData。
                Directory.CreateDirectory(LocalDataDirectory);
                CopyDirectory(ProgramDataDirectory, LocalDataDirectory, overwrite: false);
                if (!CanWriteDirectory(LocalDataDirectory, create: true))
                    throw new UnauthorizedAccessException("LocalAppData 資料目錄無法寫入。");
                _dataRoot = LocalDataDirectory;
            }
            else if (localHasDb && localWritable)
            {
                _dataRoot = LocalDataDirectory;
            }
            else if (localHasDb && !localWritable && !programHasDb)
            {
                throw new UnauthorizedAccessException("LocalAppData 中的 GPC 資料庫存在，但資料目錄無法寫入。為避免建立另一套空白資料，GPC 已停止啟動。");
            }
            else
            {
                if (CanWriteDirectory(ProgramDataDirectory, create: true))
                    _dataRoot = ProgramDataDirectory;
                else
                {
                    Directory.CreateDirectory(LocalDataDirectory);
                    if (!CanWriteDirectory(LocalDataDirectory, create: true))
                        throw new UnauthorizedAccessException("GPC 程式目錄與 LocalAppData 均無法建立可寫入資料目錄。");
                    _dataRoot = LocalDataDirectory;
                }
            }

            Directory.CreateDirectory(DataRootDirectory);
            Directory.CreateDirectory(BackupDirectory);
            Directory.CreateDirectory(IconsDirectory);
            Directory.CreateDirectory(ExportsDirectory);
            Directory.CreateDirectory(LogsDirectory);
            Directory.CreateDirectory(ScreenshotsDirectory);
            Directory.CreateDirectory(TempDirectory);
            Directory.CreateDirectory(TranslationsDirectory);
            _initialized = true;
        }

        private static bool CanWriteDirectory(string path, bool create)
        {
            try
            {
                if (!Directory.Exists(path))
                {
                    if (!create) return false;
                    Directory.CreateDirectory(path);
                }
                string probe = Path.Combine(path, ".gpc_write_test_" + Guid.NewGuid().ToString("N") + ".tmp");
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        private static bool CreateAndVerifyBackup(string sourceDats, string retainedDats)
        {
            try
            {
                string backupDir = Path.Combine(Path.GetDirectoryName(retainedDats)!, "backup");
                Directory.CreateDirectory(backupDir);
                string sourceName = sourceDats.Equals(ProgramDataDirectory, StringComparison.OrdinalIgnoreCase)
                    ? "ProgramDirectory" : "LocalAppData";
                string zipPath = Path.Combine(backupDir,
                    $"DataConflict_{DateTime.Now:yyyyMMdd_HHmmss}_{sourceName}.zip");
                ZipFile.CreateFromDirectory(sourceDats, zipPath, CompressionLevel.Optimal, includeBaseDirectory: true);
                using var archive = ZipFile.OpenRead(zipPath);
                foreach (var entry in archive.Entries)
                {
                    if (entry.Length == 0) continue;
                    using var stream = entry.Open();
                    byte[] buffer = new byte[81920];
                    while (stream.Read(buffer, 0, buffer.Length) > 0) { }
                }
                return archive.Entries.Count > 0;
            }
            catch { return false; }
        }

        private static void CopyDirectory(string source, string destination, bool overwrite)
        {
            Directory.CreateDirectory(destination);
            foreach (string dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(dir.Replace(source, destination));
            foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                string target = file.Replace(source, destination);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, overwrite);
            }
        }
    }
}
