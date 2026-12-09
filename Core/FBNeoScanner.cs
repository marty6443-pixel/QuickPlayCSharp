using QuickPlayCSharp.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace QuickPlayCSharp.Core
{
    /// <summary>FBNeo ROM 掃描結果。ROM 掃描由 GPC 自行讀取 ZIP，不呼叫 MAME/Raine 驗證命令。</summary>
    public sealed class FBNeoScanResult
    {
        public string GameName { get; set; } = string.Empty;
        public bool Found { get; set; }
        public string RomPath { get; set; } = string.Empty;
        public string ModeUsed { get; set; } = string.Empty;
        public string Detail { get; set; } = string.Empty;
        public List<string> MissingRoms { get; set; } = new();
        public List<string> InvalidRoms { get; set; } = new();
    }

    public sealed class FBNeoScanProgress
    {
        public int Processed { get; set; }
        public int Total { get; set; }
        public int Found { get; set; }
        public string CurrentGame { get; set; } = string.Empty;
    }

    /// <summary>
    /// FBNeo 專屬 ZIP 掃描器。
    /// 0=Merge：依 ROM Merge / RomOf 關係掃描合併 ZIP。
    /// 1=Non-Merge：只掃描遊戲自己的 Set ZIP，並以 ROM Name 驗證。
    /// 2=Mix：先 Non-Merge，未完整通過才嘗試 Merge。
    /// </summary>
    public sealed class FBNeoScanner
    {
        private sealed class ZipEntryInfo
        {
            public long Length { get; init; }
            public string Crc32 { get; init; } = string.Empty;
        }

        private sealed class ZipIndex
        {
            public Dictionary<string, List<ZipEntryInfo>> Entries { get; } = new(StringComparer.OrdinalIgnoreCase);
            public string Error { get; set; } = string.Empty;
        }

        private sealed class ExpectedEntry
        {
            public string SetName { get; init; } = string.Empty;
            public string EntryName { get; init; } = string.Empty;
            public FBNeoRomInfo Rom { get; init; } = new();
        }

        private readonly Dictionary<string, string> _zipPathBySet = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ZipIndex> _zipIndexCache = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _knownSetNames;
        private readonly bool _quickMode;
        private readonly CancellationToken _cancellationToken;

        private FBNeoScanner(
            IEnumerable<FBNeoGameInfo> games,
            IEnumerable<string> directories,
            bool quickMode,
            CancellationToken cancellationToken)
        {
            _knownSetNames = new HashSet<string>(
                (games ?? Enumerable.Empty<FBNeoGameInfo>())
                    .Where(g => g != null && !string.IsNullOrWhiteSpace(g.Name))
                    .Select(g => g.Name),
                StringComparer.OrdinalIgnoreCase);
            _quickMode = quickMode;
            _cancellationToken = cancellationToken;
            BuildZipFileIndex(directories);
        }

        public static Task<Dictionary<string, FBNeoScanResult>> ScanAsync(
            IReadOnlyList<FBNeoGameInfo> games,
            IEnumerable<string> directories,
            int scanMode,
            bool quickMode,
            IProgress<FBNeoScanProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (games == null) throw new ArgumentNullException(nameof(games));
            if (directories == null) throw new ArgumentNullException(nameof(directories));
            if (scanMode < 0 || scanMode > 2) throw new ArgumentOutOfRangeException(nameof(scanMode));

            return Task.Run(() =>
            {
                var scanner = new FBNeoScanner(games, directories, quickMode, cancellationToken);
                var results = new Dictionary<string, FBNeoScanResult>(StringComparer.OrdinalIgnoreCase);
                var scanGames = games.Where(g => g != null && !g.IsBios && !string.IsNullOrWhiteSpace(g.Name)).ToList();
                int processed = 0;
                int found = 0;

                foreach (FBNeoGameInfo game in scanGames)
                {
                    scanner.ThrowIfCancellationRequested();
                    FBNeoScanResult result = scanner.ScanGame(game, scanMode);
                    results[game.Name] = result;
                    processed++;
                    if (result.Found) found++;
                    if (processed == scanGames.Count || processed % 10 == 0)
                    {
                        progress?.Report(new FBNeoScanProgress
                        {
                            Processed = processed,
                            Total = scanGames.Count,
                            Found = found,
                            CurrentGame = game.Name
                        });
                    }
                }

                return results;
            });
        }

        private void BuildZipFileIndex(IEnumerable<string> directories)
        {
            foreach (string directory in directories.Where(Directory.Exists))
            {
                ThrowIfCancellationRequested();
                try
                {
                    int indexedFiles = 0;
                    foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly))
                    {
                        if ((indexedFiles++ % 256) == 0)
                            ThrowIfCancellationRequested();
                        if (!string.Equals(Path.GetExtension(file), ".zip", StringComparison.OrdinalIgnoreCase))
                            continue;

                        string setName = Path.GetFileNameWithoutExtension(file);
                        if (!string.IsNullOrWhiteSpace(setName) && !_zipPathBySet.ContainsKey(setName))
                            _zipPathBySet[setName] = file;
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception)
                {
                    // 單一 ROM 目錄無法讀取時，繼續處理其他目錄。
                }
            }
        }

        private FBNeoScanResult ScanGame(FBNeoGameInfo game, int scanMode)
        {
            if (scanMode == 1)
                return ScanNonMerge(game);
            if (scanMode == 0)
                return ScanMerge(game);

            // Mix：完整嘗試 Non-Merge；若 ZIP 不存在或內容驗證未通過，再嘗試 Merge。
            FBNeoScanResult nonMerge = ScanNonMerge(game);
            if (nonMerge.Found)
            {
                nonMerge.ModeUsed = "Non-Merge";
                return nonMerge;
            }

            FBNeoScanResult merge = ScanMerge(game);
            if (merge.Found)
            {
                merge.ModeUsed = "Merge";
                return merge;
            }

            merge.ModeUsed = "Mix";
            merge.Detail = $"Non-Merge：{nonMerge.Detail}；Merge：{merge.Detail}";
            merge.MissingRoms.InsertRange(0, nonMerge.MissingRoms);
            merge.InvalidRoms.InsertRange(0, nonMerge.InvalidRoms);
            return merge;
        }

        private FBNeoScanResult ScanNonMerge(FBNeoGameInfo game)
        {
            var result = new FBNeoScanResult { GameName = game.Name, ModeUsed = "Non-Merge" };
            if (!TryGetZipPath(game.Name, out string zipPath))
            {
                result.Detail = $"找不到 {game.Name}.zip";
                return result;
            }

            if (_quickMode)
            {
                result.Found = true;
                result.RomPath = zipPath;
                result.Detail = "快速模式：只確認 ZIP 存在";
                return result;
            }

            var expected = (game.Roms ?? new List<FBNeoRomInfo>())
                .Where(r => r != null && !IsNoDump(r))
                .Select(r => new ExpectedEntry { SetName = game.Name, EntryName = r.Name, Rom = r })
                .ToList();

            return ValidateExpectedEntries(result, expected, zipPath);
        }

        private FBNeoScanResult ScanMerge(FBNeoGameInfo game)
        {
            var result = new FBNeoScanResult { GameName = game.Name, ModeUsed = "Merge" };
            string fallbackSet = FirstNonEmpty(game.RomOf, game.CloneOf, game.Name);
            var expected = new List<ExpectedEntry>();

            foreach (FBNeoRomInfo rom in game.Roms ?? new List<FBNeoRomInfo>())
            {
                if (rom == null || IsNoDump(rom)) continue;
                ResolveMergedEntry(game, rom, fallbackSet, out string setName, out string entryName);
                expected.Add(new ExpectedEntry { SetName = setName, EntryName = entryName, Rom = rom });
            }

            if (expected.Count == 0)
            {
                if (!TryGetZipPath(fallbackSet, out string emptySetPath))
                {
                    result.Detail = $"找不到 {fallbackSet}.zip";
                    return result;
                }
                result.Found = true;
                result.RomPath = emptySetPath;
                result.Detail = "沒有需要驗證的可用 ROM 項目";
                return result;
            }

            string primarySet = fallbackSet;
            if (!TryGetZipPath(primarySet, out string primaryPath))
            {
                // 若 ROM Merge 明確指向其他 Set，允許該 Set 成為主要路徑。
                primarySet = expected[0].SetName;
                if (!TryGetZipPath(primarySet, out primaryPath))
                {
                    result.Detail = $"找不到合併來源 {fallbackSet}.zip";
                    return result;
                }
            }

            return ValidateExpectedEntries(result, expected, primaryPath);
        }

        private void ResolveMergedEntry(FBNeoGameInfo game, FBNeoRomInfo rom, string fallbackSet,
            out string setName, out string entryName)
        {
            string merge = (rom.Merge ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(merge))
            {
                setName = fallbackSet;
                entryName = rom.Name;
                return;
            }

            // FBNeo 的 merge 有兩種形式：單純 ROM 名稱，或「SetName.RomName」。
            // 只有前綴確實是 FBNeo Set Name 時才拆開，避免把「7.j4」誤認為 Set.ROM。
            int dot = merge.IndexOf('.');
            if (dot > 0)
            {
                string possibleSet = merge.Substring(0, dot);
                if (_knownSetNames.Contains(possibleSet) ||
                    possibleSet.Equals(game.RomOf, StringComparison.OrdinalIgnoreCase) ||
                    possibleSet.Equals(game.CloneOf, StringComparison.OrdinalIgnoreCase) ||
                    possibleSet.Equals(game.Name, StringComparison.OrdinalIgnoreCase))
                {
                    setName = possibleSet;
                    entryName = merge.Substring(dot + 1);
                    return;
                }
            }

            setName = fallbackSet;
            entryName = merge;
        }

        private FBNeoScanResult ValidateExpectedEntries(FBNeoScanResult result,
            List<ExpectedEntry> expected, string primaryPath)
        {
            var bySet = expected
                .GroupBy(e => e.SetName, StringComparer.OrdinalIgnoreCase)
                .ToList();
            bool allValid = true;
            string firstPath = primaryPath;

            foreach (var setGroup in bySet)
            {
                ThrowIfCancellationRequested();
                if (!TryGetZipPath(setGroup.Key, out string zipPath))
                {
                    allValid = false;
                    result.MissingRoms.Add($"缺少 ZIP：{setGroup.Key}.zip");
                    continue;
                }
                if (string.IsNullOrWhiteSpace(firstPath)) firstPath = zipPath;

                if (_quickMode) continue;

                ZipIndex index = GetZipIndex(zipPath);
                if (!string.IsNullOrWhiteSpace(index.Error))
                {
                    allValid = false;
                    result.InvalidRoms.Add($"ZIP 無法讀取：{Path.GetFileName(zipPath)} ({index.Error})");
                    continue;
                }

                foreach (ExpectedEntry expectedEntry in setGroup)
                {
                    ThrowIfCancellationRequested();
                    string normalizedName = NormalizeEntryName(expectedEntry.EntryName);
                    if (!index.Entries.TryGetValue(normalizedName, out List<ZipEntryInfo>? candidates))
                    {
                        allValid = false;
                        result.MissingRoms.Add($"{setGroup.Key}.zip：缺少 {expectedEntry.EntryName}");
                        continue;
                    }

                    FBNeoRomInfo rom = expectedEntry.Rom;
                    bool matched = candidates.Any(entry =>
                        (rom.Size <= 0 || entry.Length == rom.Size) &&
                        (string.IsNullOrWhiteSpace(rom.CRC) || entry.Crc32.Equals(rom.CRC, StringComparison.OrdinalIgnoreCase)));
                    if (!matched)
                    {
                        allValid = false;
                        result.InvalidRoms.Add($"{setGroup.Key}.zip：{expectedEntry.EntryName} 的 Size/CRC32 不符");
                    }
                }
            }

            result.Found = allValid && !string.IsNullOrWhiteSpace(firstPath);
            result.RomPath = result.Found ? firstPath : string.Empty;
            if (result.Found)
                result.Detail = _quickMode ? "快速模式：ZIP 存在" : "ROM 名稱、Size、CRC32 驗證通過";
            else
            {
                var details = result.MissingRoms.Concat(result.InvalidRoms).Take(8).ToList();
                result.Detail = details.Count > 0 ? string.Join("；", details) : "ROM 驗證未通過";
            }
            return result;
        }

        private ZipIndex GetZipIndex(string path)
        {
            if (_zipIndexCache.TryGetValue(path, out ZipIndex? cached)) return cached;
            var index = new ZipIndex();
            try
            {
                using var archive = ZipFile.OpenRead(path);
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    if (string.IsNullOrWhiteSpace(entry.Name)) continue;
                    string key = NormalizeEntryName(entry.Name);
                    if (!index.Entries.TryGetValue(key, out List<ZipEntryInfo>? list))
                    {
                        list = new List<ZipEntryInfo>();
                        index.Entries[key] = list;
                    }
                    string crc = ComputeCrc32(entry);
                    list.Add(new ZipEntryInfo { Length = entry.Length, Crc32 = crc });
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                index.Error = ex.Message;
            }
            _zipIndexCache[path] = index;
            return index;
        }

        private string ComputeCrc32(ZipArchiveEntry entry)
        {
            uint crc = 0xFFFFFFFF;
            using Stream stream = entry.Open();
            byte[] buffer = new byte[64 * 1024];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                ThrowIfCancellationRequested();
                for (int i = 0; i < read; i++)
                    crc = Crc32Table[(int)((crc ^ buffer[i]) & 0xFF)] ^ (crc >> 8);
            }
            return (~crc).ToString("x8");
        }

        private static readonly uint[] Crc32Table = BuildCrc32Table();

        private static uint[] BuildCrc32Table()
        {
            var table = new uint[256];
            for (int i = 0; i < table.Length; i++)
            {
                uint value = (uint)i;
                for (int bit = 0; bit < 8; bit++)
                    value = (value & 1) != 0 ? 0xEDB88320 ^ (value >> 1) : value >> 1;
                table[i] = value;
            }
            return table;
        }

        private bool TryGetZipPath(string setName, out string path)
        {
            if (_zipPathBySet.TryGetValue(setName ?? string.Empty, out string? indexedPath) &&
                !string.IsNullOrWhiteSpace(indexedPath) && File.Exists(indexedPath))
            {
                path = indexedPath;
                return true;
            }

            path = string.Empty;
            return false;
        }

        private static string NormalizeEntryName(string name)
        {
            string normalized = (name ?? string.Empty).Replace('\\', '/');
            int slash = normalized.LastIndexOf('/');
            if (slash >= 0) normalized = normalized.Substring(slash + 1);
            return normalized.Trim();
        }

        private static bool IsNoDump(FBNeoRomInfo rom) =>
            string.Equals(rom.Status, "nodump", StringComparison.OrdinalIgnoreCase);

        private static string FirstNonEmpty(params string[] values) =>
            values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? string.Empty;

        private void ThrowIfCancellationRequested()
        {
            _cancellationToken.ThrowIfCancellationRequested();
        }
    }
}
