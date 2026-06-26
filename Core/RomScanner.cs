using QuickPlayCSharp.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static System.Net.Mime.MediaTypeNames;

namespace QuickPlayCSharp.Core
{
    public class RomScanner : IProgress<int>
    {
        private int _totalFiles;
        private int _currentFileCount;

        // 執行進度報告的事件 (保留舊架構相容性)
        public event Action<int>? ProgressChanged;

        // 執行進度報告的方法 (同時支援舊事件與現代 IProgress 呼叫)
        public void Report(int value)
        {
            ProgressChanged?.Invoke(value);
        }

        // 核心方法：遞迴掃描目錄並回傳 GameRom 清單 (已補上 progress 參數)
        public async Task<List<GameRom>> ScanDirectoryAsync(string directoryPath, List<string> allowedExtensions, string platformName, IProgress<int>? progress = null)
        {
            // 在背景執行緒計算總檔案數，避免卡住 UI
            _totalFiles = await Task.Run(() => GetTotalFiles(directoryPath, allowedExtensions));
            _currentFileCount = 0;

            var gameRoms = new List<List<GameRom>>(); // 用於集中結果

            if (_totalFiles == 0)
            {
                progress?.Report(100);
                Report(100);
                return new List<GameRom>();
            }

            // 發動高效非同步遞迴掃描
            var result = await Task.Run(() =>
            {
                var roms = new List<GameRom>();
                ProcessDirectory(directoryPath, allowedExtensions, platformName, roms, progress);
                return roms;
            });

            // 確保最後進度條完全填滿
            progress?.Report(100);
            Report(100);

            return result;
        }

        // 將原本的非同步迴圈優化為流暢的同步 IO 讀取 (因為已經包在 Task.Run 裡，不會卡死介面)
        private int GetTotalFiles(string directoryPath, List<string> allowedExtensions)
        {
            if (!Directory.Exists(directoryPath)) return 0;

            int count = 0;
            try
            {
                foreach (var file in Directory.GetFiles(directoryPath, "*.*", SearchOption.AllDirectories))
                {
                    if (allowedExtensions.Any(ext => Path.GetExtension(file).Equals(ext, StringComparison.OrdinalIgnoreCase)))
                    {
                        count++;
                    }
                }
            }
            catch (Exception)
            {
                // 防止資料夾權限問題導致崩潰
            }

            return count;
        }

        // 核心遞迴：一邊處理、一邊把進度同時彈回給舊事件與現代 Progress 機制
        private void ProcessDirectory(string directoryPath, List<string> allowedExtensions, string platformName, List<GameRom> gameRoms, IProgress<int>? progress)
        {
            if (!Directory.Exists(directoryPath)) return;

            try
            {
                // 掃描當前目錄的檔案
                foreach (var file in Directory.GetFiles(directoryPath, "*.*", SearchOption.TopDirectoryOnly))
                {
                    if (allowedExtensions.Any(ext => Path.GetExtension(file).Equals(ext, StringComparison.OrdinalIgnoreCase)))
                    {
                        _currentFileCount++;

                        // 計算百分比
                        int percentage = _currentFileCount * 100 / _totalFiles;

                        // 1. 回報給現代的 IProgress 機制
                        progress?.Report(percentage);
                        // 2. 回報給原本舊的傳統事件
                        Report(percentage);

                        var fileName = Path.GetFileNameWithoutExtension(file);
                        string ext = Path.GetExtension(file).ToLower(); // 👈 補上這一行！

                        // ⭕ 1. 先把物件建立出來
                        var newRom = new GameRom(
                            romName: fileName,
                            romPath: file,
                            extension: ext,
                            platform: platformName
                        );

                        // ⭕ 2. 將同樣「沒有副檔名」的初始名稱，永久鎖定在 RomFileName 變數中！
                        newRom.RomFileName = fileName;

                        // 3. 塞入回傳清單
                        gameRoms.Add(newRom);
                    }
                }

                // 遞迴掃描子目錄
                foreach (var subDirectory in Directory.GetDirectories(directoryPath))
                {
                    ProcessDirectory(subDirectory, allowedExtensions, platformName, gameRoms, progress);
                }
            }
            catch (Exception)
            {
                // 忽略權限受限的系統資料夾
            }
        }
    }
}