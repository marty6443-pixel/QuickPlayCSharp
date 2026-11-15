using QuickPlayCSharp.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Windows;

using QuickPlayCSharp.Core;
namespace QuickPlayCSharp.UI
{
    public partial class GameStatics : Window
    {
        private readonly List<GameRom> _allRoms;

        private readonly HashSet<string> _classicSeriesNames;
        private readonly Func<GameRom, string, bool>? _isImageTypeApplicable;
        private readonly bool _fullImageIncludeBox;
        private readonly bool _fullImageIncludeFlyer;

        public GameStatics(
            IEnumerable<GameRom> allRoms,
            IEnumerable<string>? classicSeriesNames = null,
            Func<GameRom, bool>? hasManualPdf = null,
            Func<GameRom, string, bool>? isImageTypeApplicable = null,
            bool fullImageIncludeBox = true,
            bool fullImageIncludeFlyer = true)
        {
            InitializeComponent();

            _allRoms = allRoms?
                .Where(r => r != null)
                .ToList()
                ?? new List<GameRom>();

            _isImageTypeApplicable = isImageTypeApplicable;
            _fullImageIncludeBox = fullImageIncludeBox;
            _fullImageIncludeFlyer = fullImageIncludeFlyer;

            _classicSeriesNames = new HashSet<string>(
                classicSeriesNames?
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Select(s => s.Trim())
                    ?? Enumerable.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);

            Loaded += GameStatics_Loaded;
        }

        private async void GameStatics_Loaded(
            object sender,
            RoutedEventArgs e)
        {
            Loaded -= GameStatics_Loaded;

            // 統計計算可能涉及大量遊戲資料及平台設定檔，不能在 UI
            // 執行緒同步執行，否則視窗會先顯示空白再進入「沒有回應」。
            Title = LocalizationManager.GetString("GStat_CalculatingTitle");
            IsEnabled = false;

            try
            {
                var result = await System.Threading.Tasks.Task.Run(() =>
                {
                    return BuildStatisticsData();
                });

                StatisticsDataGrid.ItemsSource = result.Statistics;
                _platformImageStatistics = result.PlatformImageStatistics;

                var platformItems = new List<string> { string.Empty };
                platformItems.AddRange(result.Platforms);
                CmbPlatformImageStatistics.ItemsSource = platformItems;
                CmbPlatformImageStatistics.SelectedIndex = 0;
                PlatformImageStatisticsDataGrid.ItemsSource = _platformImageStatistics;

                Top10DataGrid.ItemsSource = result.Top10;
                Title = LocalizationManager.GetString("GStat_Title");
            }
            catch (Exception ex)
            {
                Title = LocalizationManager.GetString("GStat_LoadFailedTitle");
                MessageBox.Show(
                    this,
                    string.Format(LocalizationManager.GetString("GStat_LoadError"), ex.Message),
                    LocalizationManager.GetString("GStat_Title"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                IsEnabled = true;
            }
        }

        private List<PlatformImageStatistic> _platformImageStatistics = new();
        private Dictionary<GameRom, HashSet<string>> _applicableImageTypes = new();

        private sealed class StatisticsBuildResult
        {
            public List<StatisticItem> Statistics { get; init; } = new();
            public List<PlatformImageStatistic> PlatformImageStatistics { get; init; } = new();
            public List<string> Platforms { get; init; } = new();
            public List<Top10Item> Top10 { get; init; } = new();
        }

        // ============================================================
        // 遊戲統計資料：純資料計算，於背景執行緒執行
        // ============================================================

        private StatisticsBuildResult BuildStatisticsData()
        {
            var statistics = new List<StatisticItem>();
            var actualGames = _allRoms.Where(r => !r.IsGroupParent).ToList();
            // 圖檔統計需要包含符合媒體種類規則的 Group Parent，因此快取涵蓋全部遊戲資料。
            BuildImageApplicabilityCache(_allRoms);
            int allGameFiles = actualGames.Count;

            statistics.Add(CreateStatistic(LocalizationManager.GetString("GStat_AllGameFiles"), allGameFiles, allGameFiles, true));
            int allGames = _allRoms.Count(r => !r.IsGroupChild);
            statistics.Add(CreateStatistic(LocalizationManager.GetString("GStat_AllGames"), allGames, allGameFiles, true));
            int groupCount = _allRoms.Count(r => r.IsGroupParent);
            statistics.Add(CreateStatistic(LocalizationManager.GetString("GStat_AllGroups"), groupCount, allGames, true));
            statistics.Add(CreateStatistic(LocalizationManager.GetString("GStat_AllPlatforms"), CountPlatforms(), 0, false));
            int nonExecutableCount = actualGames.Count(r => !r.IsExecutable);
            statistics.Add(CreateStatistic(LocalizationManager.GetString("GStat_NonExecutableGames"), nonExecutableCount, allGameFiles, true));
            int missingFileCount = actualGames.Count(r => r.IsFileMissing);
            statistics.Add(CreateStatistic(LocalizationManager.GetString("GStat_MissingGameFiles"), missingFileCount, allGameFiles, true));
            int adultCount = actualGames.Count(r => r.Is18Plus);
            statistics.Add(CreateStatistic(LocalizationManager.GetString("GStat_AdultGames"), adultCount, allGameFiles, true));
            int completedCount = actualGames.Count(r => r.IsCompleted);
            statistics.Add(CreateStatistic(LocalizationManager.GetString("GStat_CompletedGames"), completedCount, allGameFiles, true));
            int favoriteCount = actualGames.Count(r => r.IsFavorite);
            statistics.Add(CreateStatistic(LocalizationManager.GetString("GStat_FavoriteGames"), favoriteCount, allGameFiles, true));

            int classicSeriesCount = _classicSeriesNames.Count > 0
                ? _classicSeriesNames.Count
                : actualGames.Select(r => r.Series)
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Select(s => s.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase).Count();
            statistics.Add(CreateStatistic(LocalizationManager.GetString("GStat_ClassicSeries"), classicSeriesCount, 0, false));

            int classicGameCount = _classicSeriesNames.Count > 0
                ? actualGames.Count(r => !string.IsNullOrWhiteSpace(r.Series) && _classicSeriesNames.Contains(r.Series.Trim()))
                : actualGames.Count(r => !string.IsNullOrWhiteSpace(r.Series));
            statistics.Add(CreateStatistic(LocalizationManager.GetString("GStat_ClassicSeriesGames"), classicGameCount, allGameFiles, true));

            // 全圖檔完整遊戲數放在各圖檔種類統計之前。
            // 完整條件依每款遊戲的媒體種類判斷，所有適用圖種（包含 Manual）
            // 都必須有對應的 ImageExists=true 旗標。
            var fullImageStatisticGames = GetFullImageStatisticGames(_allRoms).ToList();
            int fullImageCompleteGames = CountFullImageCompleteGames(fullImageStatisticGames);
            int fullImageStatisticDenominator = fullImageStatisticGames.Count;
            statistics.Add(CreateStatisticWithPercentage(
                LocalizationManager.GetString("GStat_FullImageCompleteGames"),
                fullImageCompleteGames,
                fullImageStatisticDenominator,
                fullImageStatisticDenominator > 0 ? $"{fullImageCompleteGames * 100.0 / fullImageStatisticDenominator:0.##}%" : "0%"));

            var imageStatistics = CountImageFilesByType();
            foreach (var imageStat in imageStatistics.OrderBy(x => x.Key, StringComparer.CurrentCultureIgnoreCase))
            {
                string percentage = imageStat.Value.ScannedCount > 0
                    ? $"{imageStat.Value.ExistsCount * 100.0 / imageStat.Value.ScannedCount:0.##}%"
                    : "0%";
                statistics.Add(CreateStatisticWithPercentage(
                    string.Format(LocalizationManager.GetString("GStat_ImageCountPrefix"), imageStat.Key),
                    imageStat.Value.ExistsCount,
                    imageStat.Value.ScannedCount,
                    percentage));
            }

            var manualApplicableGames = GetGamesForImageStatistic(_allRoms, "Manual")
                .Where(rom => IsImageTypeApplicableCached(rom, "Manual"))
                .ToList();
            int manualsAvailable = manualApplicableGames.Count(rom =>
                rom.ImageExists != null && rom.ImageExists.TryGetValue("Manual", out bool exists) && exists);
            statistics.Add(CreateStatisticWithPercentage(
                LocalizationManager.GetString("GStat_ManualCountPrefix"),
                manualsAvailable,
                manualApplicableGames.Count,
                manualApplicableGames.Count > 0 ? $"{manualsAvailable * 100.0 / manualApplicableGames.Count:0.##}%" : "0%"));

            var platformStats = BuildPlatformImageStatistics();
            var platforms = _allRoms
                .Where(r => !string.IsNullOrWhiteSpace(r.Platform))
                .Select(r => r.Platform!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(p => p, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            return new StatisticsBuildResult
            {
                Statistics = statistics,
                PlatformImageStatistics = platformStats,
                Platforms = platforms,
                Top10 = BuildTop10Data()
            };
        }

        // ============================================================
        // 建立統計資料
        // ============================================================

        private StatisticItem CreateStatistic(
            string name,
            int count,
            int baselineCount,
            bool showPercentage)
        {
            string percentage =
                showPercentage
                    ? (baselineCount > 0
                        ? $"{count * 100.0 / baselineCount:0.##}%"
                        : "0%")
                    : "—";

            return new StatisticItem
            {
                Name = name,
                Count = count.ToString("N0"),
                Denominator = baselineCount > 0 ? baselineCount.ToString("N0") : "—",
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

        private void BuildImageApplicabilityCache(List<GameRom> actualGames)
        {
            _applicableImageTypes = new Dictionary<GameRom, HashSet<string>>();
            var imageTypes = actualGames
                .Where(r => r.ImageExists != null)
                .SelectMany(r => r.ImageExists!.Keys)
                .Where(type => !string.IsNullOrWhiteSpace(type))
                .Append("Manual")
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            // 適用性只取決於平台、Softlist 身分及媒體種類；同組遊戲共用結果，
            // 避免對數萬筆遊戲反覆檢查平台設定檔時間戳及設定快取鎖。
            foreach (var group in actualGames.GroupBy(
                rom => $"{rom.Platform ?? string.Empty}\u001f{rom.IsSoftlist}\u001f{rom.GameMediaType ?? "Default"}",
                StringComparer.OrdinalIgnoreCase))
            {
                GameRom representative = group.First();
                var applicable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string imageType in imageTypes)
                {
                    if (_isImageTypeApplicable?.Invoke(representative, imageType) ?? true)
                        applicable.Add(imageType);
                }

                foreach (GameRom rom in group)
                    _applicableImageTypes[rom] = applicable;
            }
        }

        private bool IsImageTypeApplicableCached(GameRom rom, string imageType)
        {
            return _applicableImageTypes.TryGetValue(rom, out var applicable)
                ? applicable.Contains(imageType)
                : (_isImageTypeApplicable?.Invoke(rom, imageType) ?? true);
        }

        // 全圖檔完整依每款遊戲的媒體種類及平台設定判斷。
        // 所有適用的圖片種類（包含 Manual）都必須有 ImageExists=true 旗標。
        // 至少須有一種適用圖片種類，避免沒有適用圖種的遊戲被視為完整。
        private int CountFullImageCompleteGames(IEnumerable<GameRom> games)
        {
            int completeCount = 0;
            foreach (GameRom rom in games)
            {
                if (!_applicableImageTypes.TryGetValue(rom, out var applicableTypes))
                    continue;

                // applicableTypes 已依 GameMediaType / 平台設定建立，
                // 因此只檢查該遊戲實際適用的圖種，並且包含 Manual。
                var imageTypes = applicableTypes
                    .Where(type => _fullImageIncludeBox || !type.Equals("Box", StringComparison.OrdinalIgnoreCase))
                    .Where(type => _fullImageIncludeFlyer || !type.Equals("Flyer", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (imageTypes.Count == 0)
                    continue;

                bool isComplete = imageTypes.All(type =>
                    rom.ImageExists != null &&
                    rom.ImageExists.TryGetValue(type, out bool exists) && exists);

                if (isComplete)
                    completeCount++;
            }

            return completeCount;
        }

        private static readonly HashSet<string> MediaTypeFilteredImageTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "Front", "Back", "Box", "Flyer", "Manual"
        };

        // Front / Back / Box / Flyer / Manual 依每一筆遊戲自己的媒體種類與群組身分篩選。
        // 不檢查 Parent 與 Child 彼此的媒體種類是否一致。
        private static bool ShouldIncludeInMediaTypeImageStatistics(GameRom rom)
        {
            bool isDefault = string.IsNullOrWhiteSpace(rom.GameMediaType) ||
                rom.GameMediaType.Equals("Default", StringComparison.OrdinalIgnoreCase);

            return isDefault
                ? !rom.IsGroupParent       // 預設：Child + 一般遊戲
                : !rom.IsGroupChild;       // 非預設：Parent + 一般遊戲
        }

        private static IEnumerable<GameRom> GetGamesForImageStatistic(
            IEnumerable<GameRom> games,
            string imageType)
        {
            return MediaTypeFilteredImageTypes.Contains(imageType)
                ? games.Where(ShouldIncludeInMediaTypeImageStatistics)
                : games.Where(r => !r.IsGroupParent);
        }

        private static IEnumerable<GameRom> GetFullImageStatisticGames(IEnumerable<GameRom> games)
        {
            // 全圖檔完整度涵蓋上述五種媒體圖檔，因此使用相同的逐筆遊戲篩選規則。
            return games.Where(ShouldIncludeInMediaTypeImageStatistics);
        }

        private Dictionary<string, ImageStatistic> CountImageFilesByType()
        {
            var result = new Dictionary<string, ImageStatistic>(StringComparer.OrdinalIgnoreCase);
            var imageTypes = _allRoms
                .Where(r => r.ImageExists != null)
                .SelectMany(r => r.ImageExists!.Keys)
                .Where(k => !string.IsNullOrWhiteSpace(k) && !k.Equals("Manual", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            imageTypes.Add("Manual");

            foreach (string imageType in imageTypes)
            {
                var applicableGames = GetGamesForImageStatistic(_allRoms, imageType)
                    .Where(r => IsImageTypeApplicableCached(r, imageType))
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

        private void RefreshPlatformImageStatistics()
        {
            if (PlatformImageStatisticsDataGrid == null)
                return;

            string selectedPlatform = CmbPlatformImageStatistics?.SelectedItem?.ToString()?.Trim() ?? string.Empty;
            PlatformImageStatisticsDataGrid.ItemsSource = string.IsNullOrWhiteSpace(selectedPlatform)
                ? _platformImageStatistics
                : _platformImageStatistics.Where(x => string.Equals(x.Platform, selectedPlatform, StringComparison.OrdinalIgnoreCase)).ToList();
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
                .Where(r => !string.IsNullOrWhiteSpace(r.Platform))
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
                    var applicableGames = GetGamesForImageStatistic(platformGroup, imageType)
                        .Where(r => IsImageTypeApplicableCached(r, imageType))
                        .ToList();
                    byType[imageType] = new ImageStatistic
                    {
                        ExistsCount = applicableGames.Count(r => r.ImageExists != null &&
                            r.ImageExists.TryGetValue(imageType, out bool exists) && exists),
                        ScannedCount = applicableGames.Count
                    };
                }

                var platformFullImageStatisticGames = GetFullImageStatisticGames(platformGroup).ToList();
                int platformFullImageCompleteGames = CountFullImageCompleteGames(platformFullImageStatisticGames);
                int platformGameFileCount = platformFullImageStatisticGames.Count;
                result.Add(new PlatformImageStatistic
                {
                    Platform = platformGroup.Key,
                    ImageType = LocalizationManager.GetString("GStat_FullImageCompleteGames"),
                    ExistsCount = platformFullImageCompleteGames.ToString("N0"),
                    ScannedCount = platformGameFileCount.ToString("N0"),
                    Percentage = platformGameFileCount > 0
                        ? $"{platformFullImageCompleteGames * 100.0 / platformGameFileCount:0.##}%"
                        : "0%"
                });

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

        private List<Top10Item> BuildTop10Data()
        {
            var top10 = _allRoms
                .Where(r => !r.IsGroupChild && r.TotalPlayTimeSeconds > 0)
                .OrderByDescending(r => r.TotalPlayTimeSeconds)
                .ThenBy(r => r.RomName, StringComparer.CurrentCultureIgnoreCase)
                .Take(10)
                .ToList();

            var items = new List<Top10Item>();
            int rank = 1;
            foreach (GameRom rom in top10)
            {
                string gameName = string.IsNullOrWhiteSpace(rom.RomName) ? LocalizationManager.GetString("GStat_UnnamedGame") : rom.RomName;
                items.Add(new Top10Item
                {
                    GameName = $"{rank}. {gameName}",
                    Platform = GetTop10PlatformName(rom),
                    PlayTime = rom.TotalPlayTimeDisplay
                });
                rank++;
            }
            return items;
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
            int denominator,
            string percentage)
        {
            return new StatisticItem
            {
                Name = name,
                Count = count.ToString("N0"),
                Denominator = denominator.ToString("N0"),
                Percentage = string.IsNullOrWhiteSpace(percentage) ? "—" : percentage
            };
        }

        private sealed class StatisticItem
        {
            public string Name { get; set; }
                = string.Empty;

            public string Count { get; set; }
                = string.Empty;

            public string Denominator { get; set; }
                = "—";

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