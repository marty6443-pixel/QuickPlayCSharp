using QuickPlayCSharp.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Windows;

namespace QuickPlayCSharp.UI
{
    public partial class GameStatics : Window
    {
        private readonly List<GameRom> _allRoms;

        private readonly HashSet<string> _classicSeriesNames;
        private readonly Func<GameRom, string, bool>? _isImageTypeApplicable;

        public GameStatics(
            IEnumerable<GameRom> allRoms,
            IEnumerable<string>? classicSeriesNames = null,
            Func<GameRom, bool>? hasManualPdf = null,
            Func<GameRom, string, bool>? isImageTypeApplicable = null)
        {
            InitializeComponent();

            _allRoms = allRoms?
                .Where(r => r != null)
                .ToList()
                ?? new List<GameRom>();

            _isImageTypeApplicable = isImageTypeApplicable;

            _classicSeriesNames = new HashSet<string>(
                classicSeriesNames?
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Select(s => s.Trim())
                    ?? Enumerable.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);

            Loaded += GameStatics_Loaded;
        }

        private void GameStatics_Loaded(
            object sender,
            RoutedEventArgs e)
        {
            Loaded -= GameStatics_Loaded;

            BuildStatistics();
            BuildTop10();
        }

        // ============================================================
        // 遊戲統計
        // ============================================================

        private void BuildStatistics()
        {
            var statistics =
                new List<StatisticItem>();

            // --------------------------------------------------------
            // 實際遊戲
            //
            // Group Parent 不算遊戲檔案。
            // --------------------------------------------------------

            var actualGames = _allRoms
                .Where(r => !r.IsGroupParent)
                .ToList();

            int allGameFiles =
                actualGames.Count;

            // --------------------------------------------------------
            // 1. 全部遊戲檔案數
            // --------------------------------------------------------

            statistics.Add(
                CreateStatistic(
                    "全部遊戲檔案數",
                    allGameFiles,
                    true));

            // --------------------------------------------------------
            // 2. 全部遊戲數
            //
            // Group Child 不另外增加遊戲數。
            // --------------------------------------------------------

            int allGames =
                _allRoms.Count(
                    r => !r.IsGroupChild);

            statistics.Add(
                CreateStatistic(
                    "全部遊戲數",
                    allGames,
                    true));

            // --------------------------------------------------------
            // 3. 全部群組數
            //
            // 只計 Parent
            // --------------------------------------------------------

            int groupCount =
                _allRoms.Count(
                    r => r.IsGroupParent);

            statistics.Add(
                CreateStatistic(
                    "全部群組數",
                    groupCount,
                    true));

            // --------------------------------------------------------
            // 4. 全部平台數
            //
            // 一般子平台 + Softlist 第四層
            //
            // 我的最愛 / 經典系列不屬於平台，因此不會被計入。
            // --------------------------------------------------------

            int platformCount =
                CountPlatforms();

            statistics.Add(
                CreateStatistic(
                    "全部平台數",
                    platformCount,
                    false));

            // --------------------------------------------------------
            // 5. 不能執行遊戲數
            // --------------------------------------------------------

            int nonExecutableCount =
                actualGames.Count(
                    r => !r.IsExecutable);

            statistics.Add(
                CreateStatistic(
                    "不能執行遊戲數",
                    nonExecutableCount,
                    true));

            // --------------------------------------------------------
            // 6. 遊戲檔不存在數
            // --------------------------------------------------------

            int missingFileCount =
                actualGames.Count(
                    r => r.IsFileMissing);

            statistics.Add(
                CreateStatistic(
                    "遊戲檔不存在數",
                    missingFileCount,
                    true));

            // --------------------------------------------------------
            // 7. 18+ 遊戲數
            // --------------------------------------------------------

            int adultCount =
                actualGames.Count(
                    r => r.Is18Plus);

            statistics.Add(
                CreateStatistic(
                    "18+遊戲數",
                    adultCount,
                    true));

            // --------------------------------------------------------
            // 8. 已通關遊戲數
            // --------------------------------------------------------

            int completedCount =
                actualGames.Count(
                    r => r.IsCompleted);

            statistics.Add(
                CreateStatistic(
                    "已通關遊戲數",
                    completedCount,
                    true));

            // --------------------------------------------------------
            // 9. 我的最愛遊戲數
            // --------------------------------------------------------

            int favoriteCount =
                actualGames.Count(
                    r => r.IsFavorite);

            statistics.Add(
                CreateStatistic(
                    "我的最愛遊戲數",
                    favoriteCount,
                    true));

            // --------------------------------------------------------
            // 10. 經典系列數
            // --------------------------------------------------------

            int classicSeriesCount;

            if (_classicSeriesNames.Count > 0)
            {
                classicSeriesCount =
                    _classicSeriesNames.Count;
            }
            else
            {
                classicSeriesCount =
                    actualGames
                        .Select(r => r.Series)
                        .Where(s =>
                            !string.IsNullOrWhiteSpace(s))
                        .Select(s => s.Trim())
                        .Distinct(
                            StringComparer.OrdinalIgnoreCase)
                        .Count();
            }

            statistics.Add(
                CreateStatistic(
                    "經典系列數",
                    classicSeriesCount,
                    false));

            // --------------------------------------------------------
            // 11. 經典系列遊戲總數
            // --------------------------------------------------------

            int classicGameCount;

            if (_classicSeriesNames.Count > 0)
            {
                classicGameCount =
                    actualGames.Count(
                        r =>
                            !string.IsNullOrWhiteSpace(
                                r.Series) &&
                            _classicSeriesNames.Contains(
                                r.Series.Trim()));
            }
            else
            {
                classicGameCount =
                    actualGames.Count(
                        r =>
                            !string.IsNullOrWhiteSpace(
                                r.Series));
            }

            statistics.Add(
                CreateStatistic(
                    "經典系列遊戲總數",
                    classicGameCount,
                    true));

            // --------------------------------------------------------
            // 12. 圖檔數
            // --------------------------------------------------------

            var imageStatistics =
                CountImageFilesByType();

            foreach (var imageStat in
                     imageStatistics.OrderBy(
                         x => x.Key,
                         StringComparer.CurrentCultureIgnoreCase))
            {
                // 全域圖檔統計與說明書統計使用相同母數：
                // 全部遊戲檔案數（不含 Group Parent）。
                // 即使某遊戲尚未掃描該圖片種類，也仍以同一母數計算百分比。
                string percentage =
                    imageStat.Value.ScannedCount > 0
                        ? $"{imageStat.Value.ExistsCount * 100.0 / imageStat.Value.ScannedCount:0.##}%"
                        : "0%";

                statistics.Add(
                    CreateStatisticWithPercentage(
                        $"圖檔數：{imageStat.Key}",
                        imageStat.Value.ExistsCount,
                        percentage));
            }

            // 平台圖檔統計使用同一份 ImageExists 快取，
            // 因此不會再次掃描硬碟，也能直接計算各平台的圖檔完成率。
            InitializePlatformImageStatisticsFilter();
            RefreshPlatformImageStatistics();

            // 說明書數固定放在統計清單最下方，狀態取自 rom_cache.json 的 ImageExists["Manual"]。
            var manualApplicableGames = actualGames
                .Where(rom => _isImageTypeApplicable?.Invoke(rom, "Manual") ?? true)
                .ToList();
            int manualsAvailable = manualApplicableGames.Count(rom =>
                rom.ImageExists != null && rom.ImageExists.TryGetValue("Manual", out bool exists) && exists);
            statistics.Add(CreateStatisticWithPercentage(
                "說明書數：Manual",
                manualsAvailable,
                manualApplicableGames.Count > 0 ? $"{manualsAvailable * 100.0 / manualApplicableGames.Count:0.##}%" : "0%"));

            StatisticsDataGrid.ItemsSource =
                statistics;
        }

        // ============================================================
        // 建立統計資料
        // ============================================================

        private StatisticItem CreateStatistic(
            string name,
            int count,
            bool showPercentage)
        {
            int denominator =
                _allRoms.Count(
                    r => !r.IsGroupParent);

            string percentage =
                showPercentage
                    ? (denominator > 0
                        ? $"{count * 100.0 / denominator:0.##}%"
                        : "0%")
                    : "—";

            return new StatisticItem
            {
                Name = name,
                Count = count.ToString("N0"),
                Percentage = percentage
            };
        }

        // ============================================================
        // 平台數
        // ============================================================

        private int CountPlatforms()
        {
            var normalPlatforms =
                _allRoms
                    .Where(r =>
                        !r.IsGroupParent &&
                        !r.IsSoftlist &&
                        !string.IsNullOrWhiteSpace(
                            r.Platform))
                    .Select(r =>
                        r.Platform.Trim())
                    .Distinct(
                        StringComparer.OrdinalIgnoreCase);

            var softlistPlatforms =
                _allRoms
                    .Where(r =>
                        !r.IsGroupParent &&
                        r.IsSoftlist &&
                        !string.IsNullOrWhiteSpace(
                            r.SoftlistPlatform))
                    .Select(r =>
                        r.SoftlistPlatform.Trim())
                    .Distinct(
                        StringComparer.OrdinalIgnoreCase);

            return normalPlatforms
                .Concat(softlistPlatforms)
                .Distinct(
                    StringComparer.OrdinalIgnoreCase)
                .Count();
        }

        // ============================================================
        // 圖檔統計
        //
        // 統計資料直接使用 GameRom.ImageExists，不重新掃描實體圖片。
        //
        // ImageExists：
        //   Key   = 圖片種類（Title / ScreenShot / Front / ...）
        //   true  = 此遊戲已確認有該種類圖片
        //   false = 此遊戲已掃描，但該種類圖片不存在
        //
        // 因此「圖檔數」代表「有該種類圖片的遊戲數」，而不是資料夾
        // 裡實際有幾個圖片檔。這才能與平台圖檔統計使用同一套資料。
        // ============================================================

        private Dictionary<string, ImageStatistic> CountImageFilesByType()
        {
            var result = new Dictionary<string, ImageStatistic>(StringComparer.OrdinalIgnoreCase);
            var actualGames = _allRoms.Where(r => !r.IsGroupParent).ToList();
            var imageTypes = actualGames
                .Where(r => r.ImageExists != null)
                .SelectMany(r => r.ImageExists!.Keys)
                .Where(k => !string.IsNullOrWhiteSpace(k) && !k.Equals("Manual", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            imageTypes.Add("Manual");

            foreach (string imageType in imageTypes)
            {
                var applicableGames = actualGames
                    .Where(r => _isImageTypeApplicable?.Invoke(r, imageType) ?? true)
                    .ToList();
                int existsCount = applicableGames.Count(r =>
                    r.ImageExists != null && r.ImageExists.TryGetValue(imageType, out bool exists) && exists);
                result[imageType] = new ImageStatistic
                {
                    ExistsCount = existsCount,
                    ScannedCount = applicableGames.Count
                };
            }
            return result;
        }

        // ============================================================
        // 平台圖檔統計：平台篩選
        //
        // 下拉選單第一項為空白，代表全部平台。
        // 選擇特定平台後，只顯示該平台的圖檔統計。
        // ============================================================

        private void InitializePlatformImageStatisticsFilter()
        {
            if (CmbPlatformImageStatistics == null)
                return;

            string currentPlatform =
                CmbPlatformImageStatistics.SelectedItem?.ToString()
                ?? string.Empty;

            var platforms =
                _allRoms
                    .Where(r =>
                        !r.IsGroupParent &&
                        !string.IsNullOrWhiteSpace(r.Platform))
                    .Select(r => r.Platform!.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(
                        p => p,
                        StringComparer.CurrentCultureIgnoreCase)
                    .ToList();

            var items = new List<string> { string.Empty };
            items.AddRange(platforms);

            CmbPlatformImageStatistics.ItemsSource = items;

            // 保留目前選擇；若平台已不存在則回到「全部」。
            int selectedIndex = items.FindIndex(p =>
                string.Equals(
                    p,
                    currentPlatform,
                    StringComparison.OrdinalIgnoreCase));

            CmbPlatformImageStatistics.SelectedIndex =
                selectedIndex >= 0 ? selectedIndex : 0;
        }

        private void RefreshPlatformImageStatistics()
        {
            if (PlatformImageStatisticsDataGrid == null)
                return;

            string selectedPlatform =
                CmbPlatformImageStatistics?.SelectedItem?.ToString()?.Trim()
                ?? string.Empty;

            var statistics =
                BuildPlatformImageStatistics();

            if (!string.IsNullOrWhiteSpace(selectedPlatform))
            {
                statistics = statistics
                    .Where(x =>
                        string.Equals(
                            x.Platform,
                            selectedPlatform,
                            StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }

            PlatformImageStatisticsDataGrid.ItemsSource =
                statistics;
        }

        private void CmbPlatformImageStatistics_SelectionChanged(
            object sender,
            System.Windows.Controls.SelectionChangedEventArgs e)
        {
            // 初始化 ItemsSource 時也會觸發 SelectionChanged；
            // 此時直接重新套用目前選擇即可。
            RefreshPlatformImageStatistics();
        }

        private List<PlatformImageStatistic> BuildPlatformImageStatistics()
        {
            var result =
                new List<PlatformImageStatistic>();

            foreach (var platformGroup in _allRoms
                .Where(r =>
                    !r.IsGroupParent &&
                    !string.IsNullOrWhiteSpace(r.Platform))
                .GroupBy(
                    r => r.Platform!.Trim(),
                    StringComparer.OrdinalIgnoreCase)
                .OrderBy(
                    g => g.Key,
                    StringComparer.CurrentCultureIgnoreCase))
            {
                var byType =
                    new Dictionary<string, ImageStatistic>(
                        StringComparer.OrdinalIgnoreCase);

                var platformImageTypes = platformGroup
                    .Where(r => r.ImageExists != null)
                    .SelectMany(r => r.ImageExists!.Keys)
                    .Where(k => !string.IsNullOrWhiteSpace(k) && !k.Equals("Manual", StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                platformImageTypes.Add("Manual");

                foreach (string imageType in platformImageTypes)
                {
                    var applicableGames = platformGroup
                        .Where(r => _isImageTypeApplicable?.Invoke(r, imageType) ?? true)
                        .ToList();
                    byType[imageType] = new ImageStatistic
                    {
                        ExistsCount = applicableGames.Count(r => r.ImageExists != null &&
                            r.ImageExists.TryGetValue(imageType, out bool exists) && exists),
                        ScannedCount = applicableGames.Count
                    };
                }

                foreach (var type in byType
                    .OrderBy(
                        x => x.Key,
                        StringComparer.CurrentCultureIgnoreCase))
                {
                    string percentage =
                        type.Value.ScannedCount > 0
                            ? $"{type.Value.ExistsCount * 100.0 / type.Value.ScannedCount:0.##}%"
                            : "0%";

                    result.Add(
                        new PlatformImageStatistic
                        {
                            Platform = platformGroup.Key,
                            ImageType = type.Key,
                            ExistsCount = type.Value.ExistsCount.ToString("N0"),
                            ScannedCount = type.Value.ScannedCount.ToString("N0"),
                            Percentage = percentage
                        });
                }

            }

            return result;
        }

        private sealed class ImageStatistic
        {
            public int ExistsCount { get; set; }
            public int ScannedCount { get; set; }
        }

        // ============================================================
        // Top 10
        // ============================================================

        private void BuildTop10()
        {
            // Top 10 的比較單位：
            // 1. 一般遊戲可以參加比較。
            // 2. Group Parent 可以參加比較。
            // 3. Group Child 不參加比較。
            //
            // Parent 的 TotalPlayTimeSeconds 已由 MainWindow 遊戲列表層
            // 同步為該群組所有 Child 的累計遊玩時間總和，因此這裡直接套用
            // GameRom.TotalPlayTimeSeconds，不再重算群組時間。
            var top10 =
                _allRoms
                    .Where(r =>
                        !r.IsGroupChild &&
                        r.TotalPlayTimeSeconds > 0)
                    .OrderByDescending(
                        r => r.TotalPlayTimeSeconds)
                    .ThenBy(
                        r => r.RomName,
                        StringComparer.CurrentCultureIgnoreCase)
                    .Take(10)
                    .ToList();

            var items =
                new List<Top10Item>();

            int rank = 1;

            foreach (GameRom rom in top10)
            {
                string gameName =
                    string.IsNullOrWhiteSpace(
                        rom.RomName)
                        ? "(未命名遊戲)"
                        : rom.RomName;

                items.Add(
                    new Top10Item
                    {
                        GameName =
                            $"{rank}. {gameName}",

                        Platform =
                            GetTop10PlatformName(rom),

                        PlayTime =
                            rom.TotalPlayTimeDisplay
                    });

                rank++;
            }

            Top10DataGrid.ItemsSource =
                items;
        }

        private static string GetTop10PlatformName(
            GameRom rom)
        {
            if (rom.IsSoftlist &&
                !string.IsNullOrWhiteSpace(
                    rom.SoftlistPlatform))
            {
                if (string.IsNullOrWhiteSpace(
                        rom.Platform))
                {
                    return rom.SoftlistPlatform;
                }

                return
                    $"{rom.Platform} / " +
                    $"{rom.SoftlistPlatform}";
            }

            return rom.Platform
                ?? string.Empty;
        }

        // ============================================================
        // 關閉
        // ============================================================

        private void BtnClose_Click(
            object sender,
            RoutedEventArgs e)
        {
            Close();
        }

        // ============================================================
        // 統計資料
        // ============================================================

        private StatisticItem CreateStatisticWithPercentage(
            string name,
            int count,
            string percentage)
        {
            return new StatisticItem
            {
                Name = name,
                Count = count.ToString("N0"),
                Percentage = string.IsNullOrWhiteSpace(percentage) ? "—" : percentage
            };
        }

        private sealed class StatisticItem
        {
            public string Name { get; set; }
                = string.Empty;

            public string Count { get; set; }
                = string.Empty;

            public string Percentage { get; set; }
                = string.Empty;
        }

        // ============================================================
        // Top 10 資料
        // ============================================================

        private sealed class PlatformImageStatistic
        {
            public string Platform { get; set; } = string.Empty;
            public string ImageType { get; set; } = string.Empty;
            public string ExistsCount { get; set; } = string.Empty;
            public string ScannedCount { get; set; } = string.Empty;
            public string Percentage { get; set; } = string.Empty;
        }

        private sealed class Top10Item
        {
            public string GameName { get; set; }
                = string.Empty;

            public string Platform { get; set; }
                = string.Empty;

            public string PlayTime { get; set; }
                = string.Empty;
        }
    }
}