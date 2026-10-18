using QuickPlayCSharp.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace QuickPlayCSharp.Core
{
    public class RomScanner : IProgress<int>
    {
        private int _totalFiles;
        private int _currentFileCount;
        private int _lastReportedPercentage = -1;

        // 執行進度報告的事件（保留舊架構相容性）
        public event Action<int>? ProgressChanged;

        public void Report(int value)
        {
            ProgressChanged?.Invoke(value);
        }

        /// <summary>
        /// 在背景執行緒掃描 ROM。使用 EnumerateFiles 避免 Directory.GetFiles
        /// 一次將整個目錄樹的所有路徑載入記憶體。
        /// </summary>
        public async Task<List<GameRom>> ScanDirectoryAsync(
            string directoryPath,
            List<string> allowedExtensions,
            string platformName,
            IProgress<int>? progress = null)
        {
            if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
            {
                ReportProgress(100, progress);
                return new List<GameRom>();
            }

            // 快照副檔名清單，避免掃描期間外部修改傳入的 List。
            var extensions = new HashSet<string>(
                (allowedExtensions ?? new List<string>())
                    .Where(ext => !string.IsNullOrWhiteSpace(ext))
                    .Select(NormalizeExtension),
                StringComparer.OrdinalIgnoreCase);

            _currentFileCount = 0;
            _lastReportedPercentage = -1;

            // 保留百分比進度顯示；計數與實際掃描都在背景執行緒。
            _totalFiles = await Task.Run(() => GetTotalFiles(directoryPath, extensions))
                .ConfigureAwait(false);

            if (_totalFiles <= 0)
            {
                ReportProgress(100, progress);
                return new List<GameRom>();
            }

            var result = await Task.Run(() =>
                ProcessDirectory(directoryPath, extensions, platformName, progress))
                .ConfigureAwait(false);

            ReportProgress(100, progress);
            return result;
        }

        private static string NormalizeExtension(string extension)
        {
            string normalized = extension.Trim();
            if (normalized.Length > 0 && normalized[0] != '.')
                normalized = "." + normalized;
            return normalized;
        }

        private static int GetTotalFiles(string directoryPath, HashSet<string> allowedExtensions)
        {
            int count = 0;
            var pendingDirectories = new Stack<string>();
            pendingDirectories.Push(directoryPath);

            while (pendingDirectories.Count > 0)
            {
                string currentDirectory = pendingDirectories.Pop();

                try
                {
                    foreach (string file in Directory.EnumerateFiles(
                        currentDirectory, "*", SearchOption.TopDirectoryOnly))
                    {
                        if (allowedExtensions.Contains(Path.GetExtension(file)))
                            count++;
                    }
                }
                catch (Exception)
                {
                    // 忽略無權限或無法讀取的目錄，與原本容錯行為一致。
                }

                try
                {
                    foreach (string subDirectory in Directory.EnumerateDirectories(
                        currentDirectory, "*", SearchOption.TopDirectoryOnly))
                    {
                        pendingDirectories.Push(subDirectory);
                    }
                }
                catch (Exception)
                {
                    // 單一子目錄不可讀取時，繼續處理其他目錄。
                }
            }

            return count;
        }

        private List<GameRom> ProcessDirectory(
            string directoryPath,
            HashSet<string> allowedExtensions,
            string platformName,
            IProgress<int>? progress)
        {
            var gameRoms = new List<GameRom>();
            var pendingDirectories = new Stack<string>();
            pendingDirectories.Push(directoryPath);

            while (pendingDirectories.Count > 0)
            {
                string currentDirectory = pendingDirectories.Pop();

                try
                {
                    foreach (string file in Directory.EnumerateFiles(
                        currentDirectory, "*", SearchOption.TopDirectoryOnly))
                    {
                        if (!allowedExtensions.Contains(Path.GetExtension(file)))
                            continue;

                        _currentFileCount++;
                        int percentage = (int)Math.Min(99L, (long)_currentFileCount * 100 / Math.Max(1, _totalFiles));
                        if (percentage != _lastReportedPercentage)
                        {
                            _lastReportedPercentage = percentage;
                            ReportProgress(percentage, progress);
                        }

                        string fileName = Path.GetFileNameWithoutExtension(file);
                        string extension = Path.GetExtension(file).ToLowerInvariant();

                        var rom = new GameRom(
                            romName: fileName,
                            romPath: file,
                            extension: extension,
                            platform: platformName);

                        rom.RomFileName = fileName;
                        gameRoms.Add(rom);
                    }
                }
                catch (Exception)
                {
                    // 忽略目前目錄的讀取錯誤，繼續掃描其他目錄。
                }

                try
                {
                    foreach (string subDirectory in Directory.EnumerateDirectories(
                        currentDirectory, "*", SearchOption.TopDirectoryOnly))
                    {
                        pendingDirectories.Push(subDirectory);
                    }
                }
                catch (Exception)
                {
                    // 忽略無法列舉子目錄的錯誤。
                }
            }

            return gameRoms;
        }

        private void ReportProgress(int value, IProgress<int>? progress)
        {
            progress?.Report(value);
            Report(value);
        }
    }
}
