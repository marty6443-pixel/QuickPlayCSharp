// GamePowerCenter v51 - Cross-platform search keyword logic corrected
using Microsoft.VisualBasic;
using QuickPlayCSharp.Core;
using QuickPlayCSharp.Data; // 確保有引用 Data 命名空間來使用 ConfigRepository
using QuickPlayCSharp.Models;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics; // 確保 Process 可以使用
using System.Globalization;
using System.IO;
using System.IO.Compression; // 記得在檔案上方引入此命名空間
using System.Linq; // 補上 LINQ 支援MainWindow
using System.Net.Http;
using System.Net.Http.Json;
using System.Runtime.InteropServices; // 必須在檔案最上方引用
using System.Runtime.Intrinsics.Arm;
using System.Security.Cryptography;
using System.Security.Cryptography.Xml;
using System.Security.Policy;
using System.Text;
using System.Threading; // 💥 必須引用 Threading 以發動 SemaphoreSlim
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml;
using System.Xml.Linq;

namespace QuickPlayCSharp.UI
{
    public partial class MainWindow : Window
    {
        // ⬇️ 【新增】用來儲存完整掃描結果的全域清單
        private List<GameRom> _allScannedRoms = new List<GameRom>();
        private bool _isInitializing = true; // 🎯 預設為 true，代表程式正在開機初始化中
        // ⭕ 用來暫存按下「資料編輯」那一瞬間的原始資料 JSON 備份
        private string _romsBackupJson = string.Empty;

        // 編輯工作階段的 RAM Snapshot。
        // 放棄修改時直接還原物件，不再 Serialize / Deserialize 整個 ROM 大庫。
        private Dictionary<GameRom, GameRomEditSnapshot> _editBackupRoms =
            new Dictionary<GameRom, GameRomEditSnapshot>();
        private bool _isEditingMode = false; // 紀錄目前是否為編輯状態

        // 批次修改完成後，禁止「目前 Cell 白框」的延遲回呼再次
        // ScrollIntoView 目前選取遊戲。否則 ScrollBar 會被強制拉回
        // 選取遊戲所在位置，看起來像 ScrollBar 卡住。
        // 使用者實際點擊遊戲或 ScrollBar 後再解除。
        private bool _suppressDataGridAutoScrollAfterBatch = false;
        // 使用者是否實際操作過 DataGrid 的 ScrollBar。只要使用者拉動 ScrollBar，
        // 本次操作完成後就不得再把畫面自動捲回選取遊戲。
        private bool _dataGridScrollBarUserInteracted = false;
        // 每次操作完成後的自動定位都有自己的世代編號。新的操作或使用者
        // 開始操作 ScrollBar 時，舊的 Dispatcher 回呼立即失效，避免多個
        // 延遲 ScrollIntoView 疊在一起搶奪 ScrollBar。
        private long _dataGridAutoRestoreGeneration = 0;
        private string _editingCellOriginalValue = string.Empty; // 🎯 記憶體防線：點擊進入儲存格時，用來暫存那一格的原始字串

        // ⭐ 編輯模式目前 Cell 的白色框提示
        private System.Windows.Controls.DataGridCell? _highlightedCurrentCell;
        private bool _currentCellHighlightStyleInstalled = false;
        private static readonly DependencyProperty GpcCurrentCellProperty =
            DependencyProperty.RegisterAttached(
                "GpcCurrentCell",
                typeof(bool),
                typeof(MainWindow),
                new PropertyMetadata(false));

        // ====================================================================
        // 💾【中央防撞寫入排隊隔離艙】：隔離任何多執行緒互撞的黃金神盾
        // ====================================================================
        private static readonly SemaphoreSlim _writeLock = new SemaphoreSlim(1, 1); // 🔒 萬能鋼鐵排隊鎖

        // 💾【存檔安全防護】每次完整快取提交都取得新的世代編號。
        // 避免較舊的背景工作在時序異常時覆蓋較新的資料。
        private static long _cacheSaveGeneration = 0;

        private static string GetRomCachePath()
        {
            return Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                "dats",
                "rom_cache.json");
        }

        private static bool IsValidRomCacheJson(string path)
        {
            try
            {
                if (!File.Exists(path) || new FileInfo(path).Length == 0)
                    return false;

                using var stream = File.OpenRead(path);
                using var document = System.Text.Json.JsonDocument.Parse(stream);

                return document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array;
            }
            catch
            {
                return false;
            }
        }

        private static void CommitRomCacheAtomically(
            string tempPath,
            string cachePath,
            string backupPath)
        {
            // 絕對禁止空白或無法解析的 JSON 成為正式 cache。
            if (!File.Exists(tempPath) || new FileInfo(tempPath).Length == 0)
                throw new IOException("拒絕以空白暫存檔覆蓋 rom_cache.json。");

            if (!IsValidRomCacheJson(tempPath))
                throw new IOException("拒絕以無效 JSON 暫存檔覆蓋 rom_cache.json。");

            if (File.Exists(cachePath))
            {
                // 先保留目前可用版本，作為最後一道復原防線。
                File.Copy(cachePath, backupPath, true);
                File.Replace(tempPath, cachePath, null);
            }
            else
            {
                File.Move(tempPath, cachePath);
            }

            // Replace / Move 完成後再確認一次正式檔案。
            if (!IsValidRomCacheJson(cachePath))
                throw new IOException("rom_cache.json 提交後驗證失敗。");
        }
        private bool _isSavingToDisk = false; // 💾 硬碟防撞安全鎖：當正在寫入硬碟快取時，此值為 true
        // 🚦 Startup Full Save 會在背景執行，但所有後續寫入仍必須經過
        // _writeLock；因此同一時間最多只有一個寫入者。

        // ⭕ 存放從 type.txt 讀取出來的所有遊戲類型
        private List<string> _gameTypes = new List<string>();
        // ⭕ 存放從 language.txt 讀取出來的所有語言種類
        private List<string> _languages = new List<string>();
        // 🌟 改成靜態全域快取，這樣整個 App 都能共用這份記憶體資料
        private static Dictionary<string, List<GameRom>> _memoryCache = new Dictionary<string, List<GameRom>>(StringComparer.OrdinalIgnoreCase);
        public List<string> GameTypes => _gameTypes;
        public List<string> Languages => _languages;
        // 1. 在 MainWindow 類別內宣告一個用來記錄「目前使用者新增了哪些自訂平台」的清單
        private List<CustomPlatformConfig> _customPlatforms = new List<CustomPlatformConfig>();
        // ⭕ 用來持久化紀錄最後選擇遊戲的路徑檔（放到軟體執行目錄下）
        private readonly string _lastSelectedRomPathFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "last_selected_rom.txt");
        // ⭕ 連續按鍵搜尋緩衝區
        private string _searchPrefixBuffer = string.Empty;
        // ⭕ 用來倒數清空緩衝區的計時器
        private System.Windows.Threading.DispatcherTimer? _searchResetTimer;
        // 為了方便 JSON 記憶儲存，我們定義一個簡單的結構（可以放在 MainWindow.xaml.cs 最下面或獨立檔案）
        private List<CustomSeriesConfig> _customSeries = new List<CustomSeriesConfig>();
        private readonly string _seriesConfigPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "series_configs.json");
        // 🌟【全域變數宣告】：加上完整前綴，劃清界線
        private System.Windows.Forms.NotifyIcon? _notifyIcon;
        // 🎯 記住當前是否處於搜尋模式，以及當時的搜尋條件
        private bool _isSearching = false;
        private string _currentSearchKeyword = "";
        // 🌟【新增】全域排序鎖定器
        private string _activeSortPropertyName = "SortWeight"; // 預設：遊戲名稱
        private System.ComponentModel.ListSortDirection _activeSortDirection = System.ComponentModel.ListSortDirection.Ascending;
        // F5 重啟時才從 last_selected_rom.txt 還原排序；一般重新開啟程式固定從遊戲名稱開始。
        private bool _restoreSortFromLastFile = false;
        private bool _isSyncingCardSortControls = false;
        // 在 MainWindow 類別中加入
        private string _currentSearchCriteria = "GameNameComposite"; // 預設模式
        private System.Windows.Threading.DispatcherTimer? _searchDebounceTimer;

        // ⭐ 跨平台搜尋：改用既有「關鍵字」搜尋機制，不另做模糊相似度掃描。
        // 右鍵操作只負責決定「全部遊戲」範圍、定位原遊戲，以及產生最多四個單字的關鍵字。
        private bool _isCrossPlatformKeywordSearch = false;
        private SelectionState? _crossPlatformKeywordSearchSourceSelection = null;
        private bool _suppressSearchTextChanged = false;
        private string? _focusedRomPath; // 用於記憶編輯前選中的遊戲路徑
                                         // 狀態標記：系統自動監控遊戲運行狀態
                                         // 🌟【新增】用來常駐記錄 AI 與遊戲名稱設定的全域變數
        private bool _isDataDirty = false; // 標記記憶體資料是否被修改過但尚未寫入硬碟
        // Scan 的 Full Save 若仍有未成功移植的 rom_changes，絕對不能把 Delta 清掉。
        private bool _preserveRomChangesAfterFullSave = false;
        private readonly string _romChangesPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "rom_changes.json");
        private readonly Dictionary<string, string> _romBaselineFingerprints = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // 🔹 Delta Change：保存「基準快照」的可追蹤欄位，用來找出真正改變的欄位。
        //    不保存整個 GameRom，因此 rom_changes.json 不再複製完整 ROM。
        private readonly Dictionary<string, Dictionary<string, string>> _romBaselineSnapshots =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, RomChangeRecord> _pendingRomChanges =
            new Dictionary<string, RomChangeRecord>(StringComparer.OrdinalIgnoreCase);

        private bool _romChangeBaselineReady = false;
        private bool _isMergingRomChanges = false;

        private sealed class RomChangeRecord
        {
            public string Action { get; set; } = "Update";
            public string Key { get; set; } = string.Empty;

            // 舊版相容：舊 rom_changes.json 仍可能包含完整 GameRom。
            // 新版寫入時不再使用 Rom。
            public GameRom? Rom { get; set; }

            // 新版：只保存真正變更的欄位。
            public Dictionary<string, System.Text.Json.JsonElement>? Changes { get; set; }
        }
        private string _pendingLastSelectedContent = string.Empty;
        private GameAISettings? _cachedGameAISettings = null;

        // ⭐ AI 搜尋畫面追蹤世代。
        // 每次新的單筆 AI 搜尋都會取得新世代；舊的非同步結果不能再把
        // DataGrid 選取/捲動覆蓋成較早的遊戲。
        private long _aiTrackingGeneration = 0;

        private readonly string _aiConfigPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "ai_config.json");
        private System.Windows.Threading.DispatcherTimer? _previewDebounceTimer;
        private GameRom? _pendingPreviewRom = null;
        private List<GameRom> _allFilteredGames = new List<GameRom>(); // 儲存目前過濾後的完整清單
        private int _currentPage = 1;

        // =========================================================
        // ⭐ 卡片模式動態分頁
        //
        // 原本固定：6 × 3 = 18
        // 現在改成：Columns × Rows
        // =========================================================

        private int _pageColumns = 6;
        private int _pageRows = 3;

        private int _pageSize = 18;

        private int _totalPages = 1;
        private DispatcherTimer? _cardResizeTimer;

        private bool _isRecalculatingCardLayout = false;
        private GameRom? _selectedGame = null;
        private string _lastSelectedImageType = "Title"; // 記錄最後選擇的圖片類型，預設為 Title
        private bool _isRestoringState = false; // 🛡️ 開機還原防護鎖
        private bool _isRebuildingPlatformTreeView = false;  // 🔒 重建 PlatformTreeView 時，暫時禁止 SelectedItemChanged 處理
        private bool _isSyncingCardImageType = false;  // 🔒 程式在同步卡片圖片種類時，禁止 SelectionChanged 啟動第二次圖片載入

        // ⌨️ F1~F12 原生訊息層快捷鍵防線。
        // 透過既有 MainWindow 的 WndProc/HwndSourceHook 攔截 WM_KEYDOWN，
        // 不依賴目前焦點落在哪個 WPF 控制項，因此 TextBox / DataGrid / ComboBox
        // 不會把功能鍵吃掉。
        private bool _functionShortcutBusy = false;
        // ROM 掃描期間禁止切換平台
        private bool _isScanningRoms = false;
        // 掃描重建平台期間 _allScannedRoms 可能暫時不完整，
        // 此期間禁止產生 rom_changes Delta，避免誤判大量 Delete。
        private bool _isRomScanningForDeltaProtection = false;

        private bool _isRestoringScanLockedPlatformSelection = false;
        private string _scanLockedPlatformTag = string.Empty;
        private bool _isUpdatingRightPanelPreview = false;
        private sealed class SelectionState
        {
            public string? RomPath { get; init; }
            public string? MameName { get; init; }
            public string? Platform { get; init; }
            // Parent / Child 可能共用同一個 RomPath / MameName，
            // 因此恢復選取時必須保留群組角色與 GroupId。
            public string? GroupId { get; init; }
            public bool IsGroupParent { get; init; }
            public bool IsGroupChild { get; init; }
        }
        // 🔒 清除搜尋關鍵字時，先保存真正選中的遊戲。
        // 清除搜尋會重新建立整個清單；此快照用來避免卡片模式先跳第 1 頁，
        // 以及傳統模式最後停在第 1 筆。
        private SelectionState? _pendingSearchClearSelection;

        // ⭐ 卡片模式非同步載入世代。只允許最新一次載入回寫 ItemsSource。
        private long _cardLoadGeneration = 0;
        // 僅用於平台切換時的群組展開保護；排序已不再受群組展開狀態限制。
        private bool HasAnyGroupExpanded()
        {
            if (_allScannedRoms == null) return false;
            return _allScannedRoms.Any(r => r.IsGroupParent && r.IsGroupExpanded);
        }
        public class GameAISettings
        {
            public string TargetLanguage { get; set; } = "English";
            public string RenameAction { get; set; } = "KeepName"; // "KeepName" 或 "ChangeToLangName"
            public string SelectedService { get; set; } = "Gemini";
            public string GeminiKey { get; set; } = string.Empty;
            public string GroqKey { get; set; } = string.Empty;
            public string OpenRouterKey { get; set; } = string.Empty;

            // 🌟 為三個 AI 服務個別獨立設定模型名稱與預設值
            public string GeminiModelName { get; set; } = "gemini-2.5-flash";
            public string GroqModelName { get; set; } = "llama-3.3-70b-versatile";
            public string OpenRouterModelName { get; set; } = "openrouter/free";
        }
        private bool IsGameRunning { get; set; } = false;
        // 使用屬性確保它是唯讀且不為 Null
        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        private static extern bool DeleteObject(IntPtr hObject);
        private System.Windows.Threading.DispatcherTimer SearchDebounceTimer =>
            _searchDebounceTimer ??= CreateSearchTimer();
        // =========================================================
        // Windows Shell：開啟資料夾並直接選取指定檔案
        // =========================================================

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHParseDisplayName(
            string pszName,
            IntPtr pbc,
            out IntPtr ppidl,
            uint sfgaoIn,
            out uint psfgaoOut);

        [DllImport("shell32.dll")]
        private static extern int SHBindToParent(
            IntPtr pidl,
            ref Guid riid,
            out IntPtr ppv,
            out IntPtr ppidlLast);

        [DllImport("shell32.dll")]
        private static extern int SHOpenFolderAndSelectItems(
            IntPtr pidlFolder,
            uint cidl,
            IntPtr[] apidl,
            uint dwFlags);
        private System.Windows.Threading.DispatcherTimer CreateSearchTimer()
        {
            var timer = new System.Windows.Threading.DispatcherTimer();
            timer.Interval = TimeSpan.FromMilliseconds(200);
            timer.Tick += (s, e) =>
            {
                _searchDebounceTimer?.Stop();
                string keyword = TxtSearchKey.Text.Trim();
                FilterRomList(_currentSearchCriteria, keyword);
            };
            return timer;
        }
        /// <summary>
        /// 協助向上查找視覺樹，找到指定型別的父容器
        /// </summary>
        private T? FindVisualParent<T>(DependencyObject? obj) where T : DependencyObject
        {
            while (obj != null && !(obj is T))
                obj = System.Windows.Media.VisualTreeHelper.GetParent(obj);
            return obj as T;
        }
        public class CustomPlatformConfig
        {
            public string Category { get; set; } = string.Empty;     // 四大大類之一
            public string PlatformName { get; set; } = string.Empty; // 平台名稱 (例如: NES)

            // ⭕ 【升級】支援多個掃描資料夾與多個允許的副檔名
            public List<string> ScanDirectories { get; set; } = new List<string>();
            public List<string> AllowedExtensions { get; set; } = new List<string>();

            public List<string> ChdDirectories { get; set; } = new List<string>();
            public List<string> ChdExtensions { get; set; } = new List<string>();

            // 平台下擁有的多個模擬器清單
            public List<QuickPlayCSharp.Models.Emulator> Emulators { get; set; } = new List<QuickPlayCSharp.Models.Emulator>();
            public string DefaultEmulatorId { get; set; } = string.Empty;
            // 🎯 新增：儲存該平台專屬的圖示路徑，預設為 series.ico
            public string PlatformIcon { get; set; } = "UI/icons/series.ico";
            public string? DeviceXmlPath { get; set; }
        }
        public class CustomSeriesConfig
        {
            public string SeriesName { get; set; } = string.Empty; // 系列名稱
            public string SeriesIcon { get; set; } = "UI/icons/series.ico"; // 系列圖示，預設為 series.ico
            // 🌟【新增】系列代表圖片與詳細說明
            public string SeriesImagePath { get; set; } = string.Empty;
            public string SeriesDescription { get; set; } = string.Empty;
        }

        // ====================================================================
        // 🗃️ 一般平台「基本遊戲資料庫」
        //
        // 這不是 rom_cache.json 的替代品。
        // 保存「實際遊戲」的基本資料，以及換資料夾後仍需要恢復的
        // 使用者狀態（目前包含我的最愛、經典系列）。
        // 不保存路徑與群組本體；Group 定義另存於 .groups.json。
        // Group Parent 不建立獨立資料列；Parent 是 Anchor A 的容器。
        // ====================================================================
        private sealed class PlatformBasicGameDatabase
        {
            public int Version { get; set; } = 1;
            public string PlatformName { get; set; } = string.Empty;
            public List<PlatformBasicGameRecord> Games { get; set; } = new List<PlatformBasicGameRecord>();
        }

        private sealed class PlatformBasicGameRecord
        {
            public string RomFileName { get; set; } = string.Empty;
            public string RomName { get; set; } = string.Empty;
            public string AlternativeName { get; set; } = string.Empty;
            public string GameType { get; set; } = string.Empty;
            public string Language { get; set; } = string.Empty;
            public string Company { get; set; } = string.Empty;
            public string PublishYear { get; set; } = string.Empty;
            public int MaxPlayers { get; set; }
            public bool Is18Plus { get; set; }
            public string Comment { get; set; } = string.Empty;
            public string Parameters { get; set; } = string.Empty;

            // 使用者狀態：一般平台換資料夾後也必須保留。
            // 這兩項不是 ROM 基本資料，但 Platform Database 需要保存，
            // 否則新路徑無法再靠舊 cache 對回來時，最愛 / 經典系列會遺失。
            public bool IsFavorite { get; set; }
            public string Series { get; set; } = string.Empty;
        }

        // ====================================================================
        // 🔗 一般平台群組恢復資料
        //
        // Group Parent 不是實際遊戲，因此不能只靠 rom_cache 在「群組解散」後
        // 還原。這份檔案只保存「群組定義」，讓 A 日後回來時可以重新建組。
        // 它與平台基本資料庫完全分離；Scan 可以更新它，不能修改基本資料庫。
        // ====================================================================
        private sealed class PlatformGroupRecoveryDatabase
        {
            public int Version { get; set; } = 1;
            public string PlatformName { get; set; } = string.Empty;
            public List<PlatformGroupRecoveryRecord> Groups { get; set; } = new List<PlatformGroupRecoveryRecord>();
        }

        private sealed class PlatformGroupRecoveryRecord
        {
            public string GroupId { get; set; } = string.Empty;
            public string AnchorRomFileName { get; set; } = string.Empty;
            public string ParentRomName { get; set; } = string.Empty;
            public string ParentAlternativeName { get; set; } = string.Empty;
            public bool ParentIsGroupExpanded { get; set; }
            public bool ParentForceShowChildIcon { get; set; }
            public List<string> MemberRomFileNames { get; set; } = new List<string>();
        }
        // ⭕ 用來記錄轉生前，使用者到底點在左邊樹狀圖的哪一個節點 Tag 上
        private string _savedTargetTag = string.Empty;

        public class WindowSettings
        {
            public double Width { get; set; } = 1024;  // 預設寬度
            public double Height { get; set; } = 768;   // 預設高度
            public double Left { get; set; } = 100;    // 預設左邊界
            public double Top { get; set; } = 100;     // 預設上邊界
            public WindowState State { get; set; } = WindowState.Normal; // 視窗狀態
            public string TargetScreenDeviceName { get; set; } = string.Empty; // 🎯【新增】記錄所在螢幕的裝置名稱
        }
        private Dictionary<string, List<GameRom>> _groupMap = new Dictionary<string, List<GameRom>>();
        private static Dictionary<string, Dictionary<string, string>>? _datStructuredCache;

        public class MameTextConfig
        {
            public string MameInfoPath { get; set; } = string.Empty;
            public string HistoryPath { get; set; } = string.Empty;
            public string CommandPath { get; set; } = string.Empty;
            public string MessInfoPath { get; set; } = string.Empty;
        }

        public class ImageEditorConfig
        {
            public string EditorPath { get; set; } = string.Empty;
            public string Arguments { get; set; } = string.Empty;
        }

        private readonly string _imageEditorConfigPath =
            Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                "dats",
                "image_editor_config.json");

        private ImageEditorConfig _imageEditorConfig =
            new ImageEditorConfig();

        private readonly string _mameTextConfigPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "mame_text_config.json");
        private void BuildGroupIndex()
        {
            // 🎯【平台隔離防線】：結合 Platform 與 GroupId，避免 Softlist 與 Arcade 的同名群組互相干擾崩潰
            _groupMap = _allScannedRoms
                .Where(r => r.IsGroupChild && !string.IsNullOrEmpty(r.GroupId))
                .GroupBy(r => $"{r.Platform}_{r.GroupId}", StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key!, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        }
        // ================================================================
        //  可編輯「類型／語言」ComboBox：進入編輯儲存格後，直接把鍵盤焦點
        //  交給 ComboBox 內部的 PART_EditableTextBox，避免第一次點擊只取得
        //  ComboBox 焦點、還要再點一次才能輸入。
        // ================================================================
        private void EditableGameComboBox_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is not ComboBox comboBox || !comboBox.IsEditable)
                return;

            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!comboBox.IsKeyboardFocusWithin)
                    comboBox.Focus();

                if (comboBox.Template.FindName("PART_EditableTextBox", comboBox) is TextBox textBox)
                {
                    textBox.Focus();

                    // 如果「類型／語言」原本已有值，第一次進入編輯時直接全選，
                    // 方便使用者直接輸入新內容覆蓋；空白時則維持一般游標行為。
                    if (!string.IsNullOrWhiteSpace(textBox.Text))
                    {
                        textBox.SelectAll();
                    }
                    else
                    {
                        textBox.CaretIndex = 0;
                    }
                }
            }), System.Windows.Threading.DispatcherPriority.Input);
        }

        public MainWindow()
        {
            InitializeComponent();

            this.Closing += (s, e) => _windowClosingOrClosed = true;
            this.Closed += (s, e) => _windowClosingOrClosed = true;

            // ⭐ 遊戲執行期間，阻止 Windows 工作列 / 釘選 Icon
            //    對「目前這個已 Hide 的 MainWindow」重新啟用 UI。
            //    這裡直接監聽 WPF 的 Activated / IsVisibleChanged / StateChanged，
            //    不處理第二個程式實例，也不使用 Mutex。
            this.Activated += MainWindow_Activated;
            this.IsVisibleChanged += MainWindow_IsVisibleChanged;
            this.StateChanged += MainWindow_StateChanged;

            this.DataContext = this;

            // 直接從 AboutWindow 讀取統一的版本號來設定標題
            this.Title = $"GamePowerCenter - 復古遊戲管理前端 - v{QuickPlayCSharp.UI.AboutWindow.AppVersion}";

            // ⭐ 卡片模式視窗縮放監聽
            this.SizeChanged += MainWindow_SizeChanged;

            // 💡【全新加入】：開機立刻還原上一次的視窗大小與位置
            LoadWindowSettings();

            // ⬇️ 【新增】綁定左邊 TreeView 的點擊事件
            PlatformTreeView.SelectedItemChanged += PlatformTreeView_SelectedItemChanged;
            RomDataGrid.CellEditEnding += RomDataGrid_CellEditEnding;
            RomDataGrid.PreviewKeyDown += RomDataGrid_PreviewKeyDown;
            RomDataGrid.PreviewKeyDown += RomDataGrid_HorizontalPreviewKeyDown;
            RomDataGrid.PreviewTextInput += RomDataGrid_PreviewTextInput;
            // ⭐ Window 層再接一次：F5 / 重啟後若鍵盤焦點暫時不在 DataGrid，
            // 仍能讓「選格後直接打字」進入目前 Cell，而不是落到搜尋。
            this.PreviewTextInput += MainWindow_PreviewTextInput;
            RomDataGrid.CurrentCellChanged += RomDataGrid_CurrentCellChanged;
            RomDataGrid.PreviewMouseLeftButtonDown += RomDataGrid_PreviewMouseLeftButtonDown;
            // 🖱️ 滑鼠中鍵：任何模式都可直接回到目前選擇的遊戲。
            this.PreviewMouseDown += MainWindow_PreviewMouseDown;
            this.Loaded += MainWindow_EditNavigationLoaded;
            // ⭕ 全新監聽：當右邊表格選取的遊戲改變時，立刻紀錄
            RomDataGrid.SelectionChanged += RomDataGrid_SelectionChanged;
            GameImageTabControl.SelectionChanged += GameImageTabControl_SelectionChanged;
            // ⭕ 全域註冊：只要在這個視窗內，不管是選中樹狀圖還是表格，按鍵事件都會先給我們攔截
            this.PreviewKeyDown += MainWindow_PreviewKeyDown;
            this.PreviewKeyUp += MainWindow_PreviewKeyUp;
            this.KeyDown += MainWindow_KeyDown;
            // ⭕ 全新綁定：當使用者在右邊遊戲區域按下鍵盤按鍵時觸發
            RomDataGrid.KeyDown += RomDataGrid_KeyDown;
            // ⭕ 初始化計時器：1 秒內沒有再按鍵，就自動把搜尋字串洗掉，重新開始計數
            _searchResetTimer = new System.Windows.Threading.DispatcherTimer();
            _searchResetTimer.Interval = TimeSpan.FromSeconds(1.0); // 緩衝時間可自由調整（如 1.0 秒或 0.8 秒）
            PlatformTreeView.PreviewMouseRightButtonDown += PlatformTreeView_PreviewMouseRightButtonDown;
            _searchResetTimer.Tick += (s, e) =>
            {
                _searchPrefixBuffer = string.Empty; // 倒數結束，清空緩衝
                _searchResetTimer.Stop();           // 關閉計時
            };
            // ==========================================================
            // 🌟【核心常駐】：初始化右下角通知區域 Icon
            // ==========================================================
            InitNotifyIcon();

        }
        // 🌟 記錄開機時要強行指定的螢幕坐標與狀態
        // F5 重啟時，舊 MainWindow 可能已經 Close()，但其 async 初始化仍在等待 Dispatcher。
        // 若初始化完成後再碰 Visibility / Activate，就會拋出 InvalidOperationException。
        private bool _windowClosingOrClosed = false;

        private double? _initLeft = null;
        private double? _initTop = null;
        private double? _initWidth = null;
        private double? _initHeight = null;
        private WindowState? _initWindowState = null;

        // 🎯 加上預設參數，這樣不管是呼叫 new MainWindow(tag) 還是 new MainWindow(tag, left, top, state) 都能完美對應！
        // 🎯 帶參數的重啟建構子：【絕對不要呼叫 : this()，避免 LoadWindowSettings 覆寫座標】
        public MainWindow(string savedTag, double? left = null, double? top = null, double? width = null, double? height = null, WindowState? state = null, bool restoreSortFromLastFile = false)
        {
            InitializeComponent();

            this.Closing += (s, e) => _windowClosingOrClosed = true;
            this.Closed += (s, e) => _windowClosingOrClosed = true;

            // ⭐ 遊戲執行期間，阻止 Windows 工作列 / 釘選 Icon
            //    對「目前這個已 Hide 的 MainWindow」重新啟用 UI。
            //    這裡直接監聽 WPF 的 Activated / IsVisibleChanged / StateChanged，
            //    不處理第二個程式實例，也不使用 Mutex。
            this.Activated += MainWindow_Activated;
            this.IsVisibleChanged += MainWindow_IsVisibleChanged;
            this.StateChanged += MainWindow_StateChanged;
            this.DataContext = this;
            this.Title = $"GamePowerCenter - 復古遊戲管理前端 - v{QuickPlayCSharp.UI.AboutWindow.AppVersion}";

            this.SizeChanged += MainWindow_SizeChanged;

            _savedTargetTag = savedTag;
            _initLeft = left;
            _initTop = top;
            _initWidth = width;
            _initHeight = height;
            _initWindowState = state;
            _restoreSortFromLastFile = restoreSortFromLastFile;

            // 將事件註冊與初始化搬過來，確保重啟時也能正常運作
            PlatformTreeView.SelectedItemChanged += PlatformTreeView_SelectedItemChanged;
            RomDataGrid.CellEditEnding += RomDataGrid_CellEditEnding;
            RomDataGrid.PreviewKeyDown += RomDataGrid_PreviewKeyDown;
            RomDataGrid.PreviewKeyDown += RomDataGrid_HorizontalPreviewKeyDown;
            RomDataGrid.PreviewTextInput += RomDataGrid_PreviewTextInput;
            // ⭐ Window 層再接一次：F5 / 重啟後若鍵盤焦點暫時不在 DataGrid，
            // 仍能讓「選格後直接打字」進入目前 Cell，而不是落到搜尋。
            this.PreviewTextInput += MainWindow_PreviewTextInput;
            RomDataGrid.CurrentCellChanged += RomDataGrid_CurrentCellChanged;
            RomDataGrid.PreviewMouseLeftButtonDown += RomDataGrid_PreviewMouseLeftButtonDown;
            // 🖱️ 滑鼠中鍵：任何模式都可直接回到目前選擇的遊戲。
            this.PreviewMouseDown += MainWindow_PreviewMouseDown;
            this.Loaded += MainWindow_EditNavigationLoaded;
            RomDataGrid.SelectionChanged += RomDataGrid_SelectionChanged;
            GameImageTabControl.SelectionChanged += GameImageTabControl_SelectionChanged;
            // ⭕ F5 建立的新 MainWindow 也必須註冊 PreviewKeyDown，
            // 否則新視窗雖然有 KeyDown，F1～F12 的總攔截器卻不會執行。
            this.PreviewKeyDown += MainWindow_PreviewKeyDown;
            this.PreviewKeyUp += MainWindow_PreviewKeyUp;
            this.KeyDown += MainWindow_KeyDown;
            RomDataGrid.KeyDown += RomDataGrid_KeyDown;

            _searchResetTimer = new System.Windows.Threading.DispatcherTimer();
            _searchResetTimer.Interval = TimeSpan.FromSeconds(1.0);
            PlatformTreeView.PreviewMouseRightButtonDown += PlatformTreeView_PreviewMouseRightButtonDown;
            _searchResetTimer.Tick += (s, e) =>
            {
                _searchPrefixBuffer = string.Empty;
                _searchResetTimer.Stop();
            };

            InitNotifyIcon();
        }

        // =========================================================
        // ⭐【統一群組排序鍵】
        //
        // SortWeight：遊戲名稱排序專用。
        //   一般遊戲 / Group Parent = RomName + Platform
        //   Group Child              = ParentName + Platform + RomName
        //
        // Sort*：除「遊戲名稱」之外，每一個可排序欄位各自都有排序鍵。
        //   一般遊戲 / Group Parent = 自己的欄位值
        //   Group Child              = Group Parent 的欄位值
        //
        // 第二順位固定使用 SortWeight，因此不管第一順位是公司、類型、
        // 平台、年份或其他欄位，Child 都會緊跟在自己的 Group Parent 後面。
        // =========================================================
        private static string BuildSortWeight(
            string? romName,
            string? platform,
            string? parentName = null)
        {
            string name = romName ?? string.Empty;
            string plat = platform ?? string.Empty;

            if (parentName != null)
            {
                return $"{parentName}{plat}{name}";
            }

            return $"{name}{plat}";
        }

        private static string GetSortPlatformValue(string? platform)
        {
            return platform?.Replace("-SL", "", StringComparison.OrdinalIgnoreCase) ?? string.Empty;
        }

        private static string NormalizeSortPropertyName(string? propertyName)
        {
            string value = propertyName?.Trim() ?? string.Empty;

            // 舊版 last_selected_rom.txt / 舊版記憶體狀態相容轉換。
            return value switch
            {
                "GameType" => "SortGameType",
                "Language" => "SortLanguage",
                "PublishYear" => "SortPublishYear",
                "Company" => "SortCompany",
                "DisplayPlatform" => "SortPlatform",
                "Platform" => "SortPlatform",
                "MaxPlayers" => "SortMaxPlayers",
                "RomPath" => "SortRomPath",
                "Is18Plus" => "SortIs18Plus",
                "Emulator" => "SortEmulator",
                "Emulator.EmulatorName" => "SortEmulator",
                "Parameters" => "SortParameters",
                "IsCompleted" => "SortIsCompleted",
                "Comment" => "SortComment",
                "AlternativeName" => "SortAlternativeName",
                "SortWeight" => "SortWeight",
                "SortGameType" => "SortGameType",
                "SortLanguage" => "SortLanguage",
                "SortPublishYear" => "SortPublishYear",
                "SortCompany" => "SortCompany",
                "SortPlatform" => "SortPlatform",
                "SortMaxPlayers" => "SortMaxPlayers",
                "SortRomPath" => "SortRomPath",
                "SortIs18Plus" => "SortIs18Plus",
                "SortEmulator" => "SortEmulator",
                "SortParameters" => "SortParameters",
                "SortIsCompleted" => "SortIsCompleted",
                "SortComment" => "SortComment",
                "SortAlternativeName" => "SortAlternativeName",
                _ => "SortWeight"
            };
        }

        // ⭐ Window_Loaded / 掃描後 / 名稱或欄位修改後，統一重建全部排序鍵。
        private void RebuildAllSortWeights()
        {
            if (_allScannedRoms == null || _allScannedRoms.Count == 0)
                return;

            // Parent 查找同時使用 Platform + GroupId，避免混合平台中
            // 相同 GroupId 的群組互相污染。
            var parentLookup = _allScannedRoms
                .Where(r => r.IsGroupParent && !string.IsNullOrEmpty(r.GroupId))
                .GroupBy(
                    r => (Platform: r.Platform ?? string.Empty, GroupId: r.GroupId!),
                    EqualityComparer<(string Platform, string GroupId)>.Default)
                .ToDictionary(
                    g => g.Key,
                    g => g.First(),
                    EqualityComparer<(string Platform, string GroupId)>.Default);

            foreach (var rom in _allScannedRoms)
            {
                GameRom sortSource = rom;
                string parentName = string.Empty;

                if (rom.IsGroupChild && !string.IsNullOrEmpty(rom.GroupId))
                {
                    var key = (Platform: rom.Platform ?? string.Empty, GroupId: rom.GroupId!);

                    if (parentLookup.TryGetValue(key, out var parent))
                    {
                        sortSource = parent;
                        parentName = parent.RomName ?? string.Empty;
                    }
                    else if (!string.IsNullOrEmpty(rom.ParentGroupName))
                    {
                        // 找不到 Parent 時，至少保留舊快取中的 Parent 名稱。
                        parentName = rom.ParentGroupName!;
                    }
                }

                // 「遊戲名稱」的特殊排序鍵仍保留 Child 的 RomName，
                // 以 ParentName + Platform + ChildName 形成穩定群組順序。
                if (rom.IsGroupChild)
                {
                    rom.SortWeight = BuildSortWeight(
                        rom.RomName,
                        rom.Platform,
                        parentName);
                    rom.DisplayMargin = "24,0,0,0";
                }
                else
                {
                    rom.SortWeight = BuildSortWeight(
                        rom.RomName,
                        rom.Platform);

                    if (rom.IsGroupParent)
                        rom.DisplayMargin = "0,0,0,0";
                }

                // 除遊戲名稱之外，所有排序欄位都使用同一個「排序來源」。
                // Child 的排序來源就是 Parent，因此任何第一順位排序都能
                // 讓 Child 與 Parent 保持在同一組。
                rom.SortGameType = sortSource.GameType ?? string.Empty;
                rom.SortLanguage = sortSource.Language ?? string.Empty;
                rom.SortPublishYear = sortSource.PublishYear ?? string.Empty;
                rom.SortCompany = sortSource.Company ?? string.Empty;
                rom.SortPlatform = GetSortPlatformValue(sortSource.Platform);
                rom.SortMaxPlayers = sortSource.MaxPlayers;
                rom.SortRomPath = sortSource.RomPath ?? string.Empty;
                rom.SortIs18Plus = sortSource.Is18Plus;
                rom.SortEmulator = sortSource.Emulator?.EmulatorName ?? string.Empty;
                rom.SortParameters = sortSource.Parameters ?? string.Empty;
                rom.SortIsCompleted = sortSource.IsCompleted;
                rom.SortComment = sortSource.Comment ?? string.Empty;
                rom.SortAlternativeName = sortSource.AlternativeName ?? string.Empty;
            }
        }

        // ====================================================================
        // 🗃️ 一般平台基本資料 / 群組恢復工具
        // ====================================================================
        private static string NormalizePlatformGameFileName(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            // RomFileName 是「無副檔名的檔名」，但檔名本身可以合法包含 '.'。
            // 因此這裡絕對不能再呼叫 Path.GetFileNameWithoutExtension()，
            // 否則例如「Chase H.Q.」會被錯誤截成「Chase H」。
            // 真正從檔案路徑取得 key 時，請使用 GetGeneralPlatformRomFileKey()。
            return value.Trim();
        }

        private static string GetGeneralPlatformRomFileKey(GameRom? rom)
        {
            if (rom == null)
                return string.Empty;

            // ★ RomFileName 才是 GameRom 目前既有的「實際檔名（無副檔名）」欄位。
            // 這個欄位同時被圖片系統及 rom_cache 使用；例如：
            //   RomName     = Chase H.Q.
            //   RomPath     = ...\Chase H.Q. - TAITO (1988).rom
            //   RomFileName = Chase H.Q. - TAITO (1988)
            // 建立 Platform Database 時必須忠實使用 RomFileName，不能從 RomName 推導，
            // 也不能因為 RomPath 中的「.」而重新猜測 GameRom 的檔名。
            // 只有舊資料缺少 RomFileName 時，才從 RomPath 作為 fallback。
            if (!string.IsNullOrWhiteSpace(rom.RomFileName))
                return NormalizePlatformGameFileName(rom.RomFileName);

            return GetGeneralPlatformRomFileKeyFromPath(rom.RomPath);
        }

        private static string GetGeneralPlatformRomFileKeyFromPath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return string.Empty;

            try
            {
                return NormalizePlatformGameFileName(Path.GetFileNameWithoutExtension(path));
            }
            catch
            {
                return string.Empty;
            }
        }

        private static bool IsGeneralPlatformForBasicDatabase(CustomPlatformConfig platform)
        {
            if (platform == null)
                return false;

            if (string.Equals(platform.Category, "大型電玩", StringComparison.OrdinalIgnoreCase))
                return false;

            if (!string.IsNullOrWhiteSpace(platform.DeviceXmlPath))
                return false;

            if ((platform.PlatformName ?? string.Empty).EndsWith("-SL", StringComparison.OrdinalIgnoreCase))
                return false;

            return true;
        }

        private static string GetPlatformBasicDatabasePath(string platformName)
        {
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "platforms");
            Directory.CreateDirectory(folder);

            string safeName = platformName ?? string.Empty;
            foreach (char invalid in Path.GetInvalidFileNameChars())
                safeName = safeName.Replace(invalid, '_');

            return Path.Combine(folder, $"{safeName}.json");
        }

        private static string GetPlatformGroupRecoveryPath(string platformName)
        {
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "platforms");
            Directory.CreateDirectory(folder);

            string safeName = platformName ?? string.Empty;
            foreach (char invalid in Path.GetInvalidFileNameChars())
                safeName = safeName.Replace(invalid, '_');

            return Path.Combine(folder, $"{safeName}.groups.json");
        }

        private static PlatformBasicGameDatabase LoadPlatformBasicGameDatabase(string platformName)
        {
            string path = GetPlatformBasicDatabasePath(platformName);
            if (!File.Exists(path))
                return new PlatformBasicGameDatabase { PlatformName = platformName ?? string.Empty };

            try
            {
                return System.Text.Json.JsonSerializer.Deserialize<PlatformBasicGameDatabase>(
                           File.ReadAllText(path),
                           new System.Text.Json.JsonSerializerOptions
                           {
                               PropertyNameCaseInsensitive = true
                           })
                       ?? new PlatformBasicGameDatabase { PlatformName = platformName ?? string.Empty };
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[PlatformBasicDB] 讀取失敗：{platformName} / {ex.Message}");
                return new PlatformBasicGameDatabase { PlatformName = platformName ?? string.Empty };
            }
        }

        private static PlatformGroupRecoveryDatabase LoadPlatformGroupRecoveryDatabase(string platformName)
        {
            string path = GetPlatformGroupRecoveryPath(platformName);
            if (!File.Exists(path))
                return new PlatformGroupRecoveryDatabase { PlatformName = platformName ?? string.Empty };

            try
            {
                return System.Text.Json.JsonSerializer.Deserialize<PlatformGroupRecoveryDatabase>(
                           File.ReadAllText(path),
                           new System.Text.Json.JsonSerializerOptions
                           {
                               PropertyNameCaseInsensitive = true
                           })
                       ?? new PlatformGroupRecoveryDatabase { PlatformName = platformName ?? string.Empty };
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[PlatformGroupRecovery] 讀取失敗：{platformName} / {ex.Message}");
                return new PlatformGroupRecoveryDatabase { PlatformName = platformName ?? string.Empty };
            }
        }

        private static void SavePlatformGroupRecoveryDatabase(PlatformGroupRecoveryDatabase database)
        {
            string path = GetPlatformGroupRecoveryPath(database.PlatformName);
            string tempPath = path + ".tmp";

            string json = System.Text.Json.JsonSerializer.Serialize(
                database,
                new System.Text.Json.JsonSerializerOptions { WriteIndented = true });

            File.WriteAllText(tempPath, json);
            if (File.Exists(path))
                File.Replace(tempPath, path, null);
            else
                File.Move(tempPath, path);
        }

        private static PlatformBasicGameRecord ToPlatformBasicGameRecord(GameRom rom)
        {
            // Database 的 key 使用 GameRom.RomFileName。
            // RomFileName 已經是實際檔案的無副檔名名稱；例如：
            //   RomName     = Chase H.Q.
            //   RomPath     = ...\Chase H.Q. - TAITO (1988).rom
            //   RomFileName = Chase H.Q. - TAITO (1988)
            // 不可用 RomName 取代，也不可重新對 RomFileName 做副檔名切割。
            string databaseKey = GetGeneralPlatformRomFileKey(rom);

            return new PlatformBasicGameRecord
            {
                RomFileName = databaseKey,
                RomName = rom.RomName ?? string.Empty,
                AlternativeName = rom.AlternativeName ?? string.Empty,
                GameType = rom.GameType ?? string.Empty,
                Language = rom.Language ?? string.Empty,
                Company = rom.Company ?? string.Empty,
                PublishYear = rom.PublishYear ?? string.Empty,
                MaxPlayers = rom.MaxPlayers,
                Is18Plus = rom.Is18Plus,
                Comment = rom.Comment ?? string.Empty,
                Parameters = rom.Parameters ?? string.Empty,

                // ★ 一般平台搬家時也要保留使用者狀態。
                // 「我的最愛」與「經典系列」都是跟著實際遊戲走，不應因 RomPath 改變而遺失。
                IsFavorite = rom.IsFavorite,
                Series = rom.Series ?? string.Empty
            };
        }

        private static void ApplyPlatformBasicGameRecord(GameRom rom, PlatformBasicGameRecord record)
        {
            if (record == null)
                return;

            if (!string.IsNullOrWhiteSpace(record.RomName)) rom.RomName = record.RomName;
            rom.AlternativeName = record.AlternativeName ?? string.Empty;
            rom.GameType = record.GameType ?? string.Empty;
            rom.Language = record.Language ?? string.Empty;
            rom.Company = record.Company ?? string.Empty;
            rom.PublishYear = record.PublishYear ?? string.Empty;
            rom.MaxPlayers = record.MaxPlayers;
            rom.Is18Plus = record.Is18Plus;
            rom.Comment = record.Comment ?? string.Empty;
            rom.Parameters = record.Parameters ?? string.Empty;

            // ★ Platform Database 也保存一般平台的使用者狀態。
            // 如果舊 cache 找不到（例如整個遊戲資料夾已搬家），
            // 這裡仍可直接恢復「我的最愛」與「經典系列」。
            rom.IsFavorite = record.IsFavorite;
            rom.Series = record.Series ?? string.Empty;
        }

        // 只把「使用者 / 本機狀態」從舊 cache 帶到新掃描結果。
        //
        // ⚠️ 重要：基本資料（RomName / Company / Language / Year / GameType ...）
        // 不可以再由舊 cache 整批覆蓋。舊 cache 可能是早期建立、資料不完整，
        // 一旦拿空白值覆蓋 Platform Basic Database，就會出現「明明 Database 有資料，
        // Scan 後卻只剩空白」的情況。
        //
        // 基本資料的使用者修改，現在由 rom_changes.json 的 Delta 負責恢復；
        // 這裡只保留不屬於 Platform Basic Database 的使用者 / UI 狀態。
        private static void PreserveGeneralPlatformUserState(GameRom target, GameRom old)
        {
            target.Series = old.Series ?? string.Empty;
            target.IsFavorite = old.IsFavorite;
            target.IsExecutable = old.IsExecutable;
            target.IsCompleted = old.IsCompleted;
            target.IsNameExchanged = old.IsNameExchanged;
            target.ForceShowChildIcon = old.ForceShowChildIcon;

            // 使用者可能已經指定過該平台的實際 Emulator；搬家不應把它洗掉。
            if (old.Emulator != null)
                target.Emulator = old.Emulator;
        }

        private sealed class GeneralPlatformOldGroup
        {
            public string GroupId { get; set; } = string.Empty;
            public string AnchorRomFileName { get; set; } = string.Empty;
            public string ParentRomName { get; set; } = string.Empty;
            public string ParentAlternativeName { get; set; } = string.Empty;
            public bool ParentIsGroupExpanded { get; set; }
            public bool ParentForceShowChildIcon { get; set; }
            public List<string> MemberRomFileNames { get; set; } = new List<string>();
        }

        private static List<GeneralPlatformOldGroup> CaptureGeneralPlatformGroups(List<GameRom> oldPlatformRoms)
        {
            var result = new List<GeneralPlatformOldGroup>();

            var parentGroups = oldPlatformRoms
                .Where(r => r.IsGroupParent && !string.IsNullOrWhiteSpace(r.GroupId))
                .GroupBy(r => r.GroupId!, StringComparer.OrdinalIgnoreCase);

            foreach (var group in parentGroups)
            {
                GameRom parent = group.First();
                Debug.WriteLine(
                    $"[GeneralPlatformGroup] Capture GroupId={group.Key}, ParentRomName={parent.RomName}, ParentRomFileName={parent.RomFileName}, ParentPath={parent.RomPath}");
                var children = oldPlatformRoms
                    .Where(r => r.IsGroupChild &&
                                string.Equals(r.GroupId, group.Key, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                var memberKeys = children
                    .Select(GetGeneralPlatformRomFileKey)
                    .Where(k => !string.IsNullOrWhiteSpace(k))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                // Parent 是 clone A 的容器，Parent.RomPath 與 A 指向同一個實際檔案。
                // 因此 Anchor key 一律優先從 Parent.RomPath 取得，避免舊 RomFileName 錯誤。
                string anchorKey = GetGeneralPlatformRomFileKey(parent);

                // 正常 Group Parent 一定是 clone A，因此 Parent.RomFileName == A.RomFileName。
                // 舊版資料若沒有這個值，退回從 Child 找第一個可用成員，避免舊資料完全失去恢復能力。
                if (string.IsNullOrWhiteSpace(anchorKey) && memberKeys.Count > 0)
                    anchorKey = memberKeys[0];

                if (string.IsNullOrWhiteSpace(anchorKey) || memberKeys.Count == 0)
                    continue;

                result.Add(new GeneralPlatformOldGroup
                {
                    GroupId = group.Key,
                    AnchorRomFileName = anchorKey,
                    ParentRomName = parent.RomName ?? string.Empty,
                    ParentAlternativeName = parent.AlternativeName ?? string.Empty,
                    ParentIsGroupExpanded = parent.IsGroupExpanded,
                    ParentForceShowChildIcon = parent.ForceShowChildIcon,
                    MemberRomFileNames = memberKeys
                });
            }

            return result;
        }

        private static void ClearGroupStateForGeneralRom(GameRom rom)
        {
            rom.IsGroupParent = false;
            rom.IsGroupChild = false;
            rom.GroupId = null;
            rom.ParentGroupName = string.Empty;
            rom.IsVisibleOnList = true;
            rom.DisplayMargin = "0,0,0,0";
            rom.SortWeight = BuildSortWeight(rom.RomName, rom.Platform);
        }

        private static GameRom CreateGeneralPlatformGroupParent(
            GameRom anchor,
            GeneralPlatformOldGroup definition)
        {
            // Group Parent 是 clone A 的容器：基本資料、RomFileName、RomPath 都以 A 為準。
            // 唯一刻意保留 Parent 自己名稱的欄位是 RomName / AlternativeName。
            var parent = new GameRom
            {
                RomName = string.IsNullOrWhiteSpace(definition.ParentRomName)
                    ? (anchor.RomName ?? string.Empty)
                    : definition.ParentRomName,
                AlternativeName = string.IsNullOrWhiteSpace(definition.ParentAlternativeName)
                    ? (anchor.AlternativeName ?? string.Empty)
                    : definition.ParentAlternativeName,
                RomPath = anchor.RomPath ?? string.Empty,
                RomFileName = anchor.RomFileName ?? string.Empty,
                MameName = anchor.MameName ?? string.Empty,
                PublishYear = anchor.PublishYear ?? string.Empty,
                Company = anchor.Company ?? string.Empty,
                GameType = anchor.GameType ?? string.Empty,
                Language = anchor.Language ?? string.Empty,
                Series = anchor.Series ?? string.Empty,
                Comment = anchor.Comment ?? string.Empty,
                MaxPlayers = anchor.MaxPlayers,
                IsFavorite = anchor.IsFavorite,
                IsExecutable = anchor.IsExecutable,
                Is18Plus = anchor.Is18Plus,
                IsCompleted = anchor.IsCompleted,
                Parameters = anchor.Parameters ?? string.Empty,
                Platform = anchor.Platform ?? string.Empty,
                Emulator = anchor.Emulator,
                ForceShowChildIcon = definition.ParentForceShowChildIcon,
                IsFileMissing = false,
                IsSoftlist = false,
                SoftlistPlatform = string.Empty,
                IsNameExchanged = anchor.IsNameExchanged,
                IsGroupParent = true,
                IsGroupChild = false,
                GroupId = definition.GroupId,
                IsGroupExpanded = definition.ParentIsGroupExpanded,
                IsVisibleOnList = true,
                DisplayMargin = "0,0,0,0",
                ParentGroupName = string.Empty
            };

            parent.SortWeight = BuildSortWeight(parent.RomName, parent.Platform);
            return parent;
        }

        private static void RebuildGeneralPlatformGroups(
            List<GameRom> platformRoms,
            List<GeneralPlatformOldGroup> oldGroups,
            PlatformGroupRecoveryDatabase recoveryDatabase)
        {
            // 先移除本次掃描結果中的任何舊 Group 標記；一般平台掃描只會帶入實際檔案。
            foreach (var rom in platformRoms)
                ClearGroupStateForGeneralRom(rom);

            var byFileName = platformRoms
                .GroupBy(r => NormalizePlatformGameFileName(r.RomFileName), StringComparer.OrdinalIgnoreCase)
                .Where(g => !string.IsNullOrWhiteSpace(g.Key))
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            // 舊 cache 的 Group 定義優先；如果某組曾經因 A 消失而解散，
            // recoveryDatabase 會保留它，讓日後 A 回來時可以重新建組。
            var definitions = new Dictionary<string, GeneralPlatformOldGroup>(StringComparer.OrdinalIgnoreCase);

            foreach (var oldGroup in oldGroups)
            {
                definitions[oldGroup.GroupId] = oldGroup;
            }

            foreach (var saved in recoveryDatabase.Groups)
            {
                if (string.IsNullOrWhiteSpace(saved.GroupId)) continue;

                if (!definitions.ContainsKey(saved.GroupId))
                {
                    definitions[saved.GroupId] = new GeneralPlatformOldGroup
                    {
                        GroupId = saved.GroupId,
                        AnchorRomFileName = NormalizePlatformGameFileName(saved.AnchorRomFileName),
                        ParentRomName = saved.ParentRomName ?? string.Empty,
                        ParentAlternativeName = saved.ParentAlternativeName ?? string.Empty,
                        ParentIsGroupExpanded = saved.ParentIsGroupExpanded,
                        ParentForceShowChildIcon = saved.ParentForceShowChildIcon,
                        MemberRomFileNames = saved.MemberRomFileNames
                            .Select(NormalizePlatformGameFileName)
                            .Where(k => !string.IsNullOrWhiteSpace(k))
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToList()
                    };
                }
            }

            // Recovery 必須保留「歷史群組定義」，不能只保存目前畫面上仍存在的群組。
            // 否則規則 1 / 3 解散群組後，A 日後回來時就無法重建。
            var newRecovery = new PlatformGroupRecoveryDatabase
            {
                PlatformName = recoveryDatabase.PlatformName
            };

            foreach (var definition in definitions.Values)
            {
                // 先保留完整原始成員名單；目前缺少的 Child 不從 Recovery 刪除。
                // 這正是日後 A / Child 補回來時可以重新建組的依據。
                var preservedRecovery = new PlatformGroupRecoveryRecord
                {
                    GroupId = definition.GroupId,
                    AnchorRomFileName = definition.AnchorRomFileName,
                    ParentRomName = definition.ParentRomName ?? string.Empty,
                    ParentAlternativeName = definition.ParentAlternativeName ?? string.Empty,
                    ParentIsGroupExpanded = definition.ParentIsGroupExpanded,
                    ParentForceShowChildIcon = definition.ParentForceShowChildIcon,
                    MemberRomFileNames = definition.MemberRomFileNames
                        .Select(NormalizePlatformGameFileName)
                        .Where(k => !string.IsNullOrWhiteSpace(k))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList()
                };
                newRecovery.Groups.Add(preservedRecovery);

                if (string.IsNullOrWhiteSpace(definition.AnchorRomFileName))
                    continue;

                bool anchorFound = byFileName.ContainsKey(definition.AnchorRomFileName);

                var foundMembers = definition.MemberRomFileNames
                    .Select(key => byFileName.TryGetValue(key, out var rom) ? rom : null)
                    .Where(rom => rom != null)
                    .Cast<GameRom>()
                    .GroupBy(r => NormalizePlatformGameFileName(r.RomFileName), StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.First())
                    .ToList();

                Debug.WriteLine(
                    $"[GeneralPlatformGroup] Evaluate GroupId={definition.GroupId}, Anchor={definition.AnchorRomFileName}, AnchorFound={anchorFound}, Members={definition.MemberRomFileNames.Count}, FoundMembers={foundMembers.Count}");

                // 規則 1：A 不存在 → 群組解散，所有現存 Child 變普通遊戲。
                if (!anchorFound)
                {
                    foreach (var rom in foundMembers)
                        ClearGroupStateForGeneralRom(rom);
                }
                // 規則 3：A 存在，但最後只剩 1 個實際遊戲 → 群組解散。
                else if (foundMembers.Count <= 1)
                {
                    foreach (var rom in foundMembers)
                        ClearGroupStateForGeneralRom(rom);
                }
                // 規則 2 / 4：A 存在，而且實際 Child 數量 > 1 → 保留 / 重建群組。
                else
                {
                    GameRom anchor = byFileName[definition.AnchorRomFileName];
                    var parent = CreateGeneralPlatformGroupParent(anchor, definition);

                    foreach (var child in foundMembers)
                    {
                        child.IsGroupParent = false;
                        child.IsGroupChild = true;
                        child.GroupId = definition.GroupId;
                        child.ParentGroupName = parent.RomName ?? string.Empty;
                        child.IsVisibleOnList = parent.IsGroupExpanded;
                        child.DisplayMargin = "24,0,0,0";
                        child.SortWeight = BuildSortWeight(
                            child.RomName,
                            child.Platform,
                            parent.RomName ?? string.Empty);
                    }

                    platformRoms.Add(parent);

                    // 更新已保留的 Recovery 記錄中的 Parent 顯示狀態；完整成員名單仍保留。
                    var preserved = newRecovery.Groups.FirstOrDefault(g =>
                        string.Equals(g.GroupId, definition.GroupId, StringComparison.OrdinalIgnoreCase));
                    if (preserved != null)
                    {
                        preserved.ParentRomName = parent.RomName ?? preserved.ParentRomName;
                        preserved.ParentAlternativeName = parent.AlternativeName ?? preserved.ParentAlternativeName;
                        preserved.ParentIsGroupExpanded = parent.IsGroupExpanded;
                        preserved.ParentForceShowChildIcon = parent.ForceShowChildIcon;
                    }
                }
            }

            // 將目前掃描結果中的「新建 / 新出現群組」也加入 Recovery。
            // 已存在的歷史群組則保留原始完整成員名單，不因本次缺檔而刪除。
            foreach (var rom in platformRoms.Where(r => r.IsGroupChild && !string.IsNullOrWhiteSpace(r.GroupId)))
            {
                if (newRecovery.Groups.Any(g =>
                        string.Equals(g.GroupId, rom.GroupId, StringComparison.OrdinalIgnoreCase)))
                    continue;

                var sameGroupChildren = platformRoms
                    .Where(r => r.IsGroupChild && string.Equals(r.GroupId, rom.GroupId, StringComparison.OrdinalIgnoreCase))
                    .Select(r => NormalizePlatformGameFileName(r.RomFileName))
                    .Where(k => !string.IsNullOrWhiteSpace(k))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (sameGroupChildren.Count > 1)
                {
                    var parent = platformRoms.FirstOrDefault(r =>
                        r.IsGroupParent &&
                        string.Equals(r.GroupId, rom.GroupId, StringComparison.OrdinalIgnoreCase));

                    if (parent != null)
                    {
                        newRecovery.Groups.Add(new PlatformGroupRecoveryRecord
                        {
                            GroupId = parent.GroupId ?? string.Empty,
                            AnchorRomFileName = NormalizePlatformGameFileName(parent.RomFileName),
                            ParentRomName = parent.RomName ?? string.Empty,
                            ParentAlternativeName = parent.AlternativeName ?? string.Empty,
                            ParentIsGroupExpanded = parent.IsGroupExpanded,
                            ParentForceShowChildIcon = parent.ForceShowChildIcon,
                            MemberRomFileNames = sameGroupChildren
                        });
                    }
                }
            }

            recoveryDatabase.Groups = newRecovery.Groups;
        }

        // ====================================================================
        // 🔁 一般平台搬家時的 rom_changes.json Delta 移植
        //
        // rom_changes 的 Key 原本包含完整 RomPath，所以遊戲資料夾搬家後，
        // 直接用原 Key 無法命中新的 GameRom。
        // 這裡改用：Platform + 舊 RomPath 的「無副檔名檔名」重新定位，
        // 再把 Changes 套到新掃描到的 ROM。
        //
        // Group Parent 與 Child 可能共享同一個 RomFileName，因此 kind 會參與
        // 定位：Child 優先找 Child，Parent 優先找 Parent。
        // ====================================================================
        private void ApplyMigratedRomChangesToGeneralPlatform(
            string currentPlatform,
            List<GameRom> platformRoms)
        {
            // 每次 Scan 重新計算；只要本次平台仍有無法定位的 Delta，
            // 後面的 Full Save 就不能清掉 rom_changes.json。
            _preserveRomChangesAfterFullSave = false;

            if (!File.Exists(_romChangesPath))
                return;

            try
            {
                string json = File.ReadAllText(_romChangesPath);
                var records = System.Text.Json.JsonSerializer.Deserialize<List<RomChangeRecord>>(
                    json,
                    new System.Text.Json.JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true,
                        ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles
                    });

                if (records == null || records.Count == 0)
                    return;

                int migrated = 0;
                var unmigratedRelevantKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var record in records)
                {
                    if (!string.Equals(record.Action, "Update", StringComparison.OrdinalIgnoreCase) ||
                        string.IsNullOrWhiteSpace(record.Key))
                        continue;

                    if (record.Rom == null &&
                        (record.Changes == null || record.Changes.Count == 0))
                        continue;

                    string[] parts = record.Key.Split('|');
                    if (parts.Length < 5)
                    {
                        // 無法解析的 Update 不能被 Full Save 靜默吃掉。
                        unmigratedRelevantKeys.Add(record.Key);
                        continue;
                    }

                    string recordPlatform = parts[0];
                    string oldPath = parts[1];
                    string kind = parts[4];

                    // Platform 空白代表尚未建立平台資料的孤兒 Delta。
                    // 這類資料必須允許在本次 Scan 被接管。
                    if (!string.IsNullOrWhiteSpace(recordPlatform) &&
                        !string.Equals(recordPlatform, currentPlatform, StringComparison.OrdinalIgnoreCase))
                        continue;

                    unmigratedRelevantKeys.Add(record.Key);

                    string fileName = string.Empty;
                    try
                    {
                        fileName = NormalizePlatformGameFileName(
                            Path.GetFileNameWithoutExtension(oldPath));
                    }
                    catch { }

                    if (string.IsNullOrWhiteSpace(fileName))
                        continue;

                    GameRom? target = null;

                    // 第一優先：完整舊路徑。
                    string normalizedOldPath = string.Empty;
                    try
                    {
                        if (!string.IsNullOrWhiteSpace(oldPath))
                            normalizedOldPath = Path.GetFullPath(oldPath);
                    }
                    catch { }

                    if (!string.IsNullOrWhiteSpace(normalizedOldPath))
                    {
                        target = platformRoms.FirstOrDefault(r =>
                        {
                            if (string.IsNullOrWhiteSpace(r.RomPath))
                                return false;

                            try
                            {
                                return string.Equals(
                                    Path.GetFullPath(r.RomPath),
                                    normalizedOldPath,
                                    StringComparison.OrdinalIgnoreCase);
                            }
                            catch
                            {
                                return false;
                            }
                        });
                    }

                    // 第二優先：依 Group Kind + 實際檔名。
                    if (target == null)
                    {
                        if (string.Equals(kind, "Parent", StringComparison.OrdinalIgnoreCase))
                        {
                            target = platformRoms.FirstOrDefault(r =>
                                r.IsGroupParent &&
                                string.Equals(
                                    NormalizePlatformGameFileName(r.RomFileName),
                                    fileName,
                                    StringComparison.OrdinalIgnoreCase));
                        }
                        else if (string.Equals(kind, "Child", StringComparison.OrdinalIgnoreCase))
                        {
                            target = platformRoms.FirstOrDefault(r =>
                                r.IsGroupChild &&
                                string.Equals(
                                    NormalizePlatformGameFileName(r.RomFileName),
                                    fileName,
                                    StringComparison.OrdinalIgnoreCase));
                        }
                        else
                        {
                            target = platformRoms.FirstOrDefault(r =>
                                !r.IsGroupParent && !r.IsGroupChild &&
                                string.Equals(
                                    NormalizePlatformGameFileName(r.RomFileName),
                                    fileName,
                                    StringComparison.OrdinalIgnoreCase));
                        }
                    }

                    // 第三優先：目前尚未建立 Group 狀態時，退回所有實際遊戲。
                    if (target == null)
                    {
                        target = platformRoms.FirstOrDefault(r =>
                            !r.IsGroupParent &&
                            string.Equals(
                                NormalizePlatformGameFileName(r.RomFileName),
                                fileName,
                                StringComparison.OrdinalIgnoreCase));
                    }

                    if (target == null)
                    {
                        Debug.WriteLine(
                            $"[GeneralPlatformRescan][Delta] 找不到目標 Platform={currentPlatform}, File={fileName}, Kind={kind}");
                        continue;
                    }

                    if (record.Rom != null)
                    {
                        // 舊格式完整 GameRom：移植資料，但保留本次 Scan 的
                        // RomPath / RomFileName / Platform。
                        string keepPath = target.RomPath ?? string.Empty;
                        string keepFileName = target.RomFileName ?? string.Empty;

                        target.RomName = record.Rom.RomName;
                        target.AlternativeName = record.Rom.AlternativeName;
                        target.MameName = record.Rom.MameName;
                        target.PublishYear = record.Rom.PublishYear;
                        target.Company = record.Rom.Company;
                        target.GameType = record.Rom.GameType;
                        target.Language = record.Rom.Language;
                        target.Series = record.Rom.Series;
                        target.Comment = record.Rom.Comment;
                        target.MaxPlayers = record.Rom.MaxPlayers;
                        target.IsFavorite = record.Rom.IsFavorite;
                        target.IsExecutable = record.Rom.IsExecutable;
                        target.Is18Plus = record.Rom.Is18Plus;
                        target.IsCompleted = record.Rom.IsCompleted;
                        target.Parameters = record.Rom.Parameters;
                        if (record.Rom.Emulator != null)
                            target.Emulator = record.Rom.Emulator;
                        target.IsGroupParent = record.Rom.IsGroupParent;
                        target.IsGroupChild = record.Rom.IsGroupChild;
                        target.GroupId = record.Rom.GroupId;
                        target.ParentGroupName = record.Rom.ParentGroupName;
                        target.IsGroupExpanded = record.Rom.IsGroupExpanded;
                        target.IsVisibleOnList = record.Rom.IsVisibleOnList;
                        target.DisplayMargin = record.Rom.DisplayMargin;
                        target.ForceShowChildIcon = record.Rom.ForceShowChildIcon;
                        target.IsFileMissing = false;
                        target.IsSoftlist = record.Rom.IsSoftlist;
                        target.SoftlistPlatform = record.Rom.SoftlistPlatform;
                        target.IsNameExchanged = record.Rom.IsNameExchanged;
                        target.SortWeight = record.Rom.SortWeight;
                        target.SortGameType = record.Rom.SortGameType;
                        target.SortLanguage = record.Rom.SortLanguage;
                        target.SortPublishYear = record.Rom.SortPublishYear;
                        target.SortCompany = record.Rom.SortCompany;

                        target.RomPath = keepPath;
                        target.RomFileName = keepFileName;
                        target.Platform = currentPlatform ?? string.Empty;
                    }
                    else
                    {
                        if (record.Changes == null || record.Changes.Count == 0)
                            continue;

                        foreach (var change in record.Changes)
                        {
                            var property = typeof(GameRom).GetProperty(change.Key);
                            if (property == null || !property.CanWrite)
                                continue;

                            // 路徑 / FileName / Platform 永遠使用本次 Scan 的值。
                            if (string.Equals(change.Key, nameof(GameRom.RomPath), StringComparison.Ordinal) ||
                                string.Equals(change.Key, nameof(GameRom.RomFileName), StringComparison.Ordinal) ||
                                string.Equals(change.Key, nameof(GameRom.Platform), StringComparison.Ordinal))
                                continue;

                            try
                            {
                                object? value = System.Text.Json.JsonSerializer.Deserialize(
                                    change.Value.GetRawText(),
                                    property.PropertyType,
                                    new System.Text.Json.JsonSerializerOptions
                                    {
                                        ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles
                                    });
                                property.SetValue(target, value);
                            }
                            catch (Exception ex)
                            {
                                Debug.WriteLine(
                                    $"[GeneralPlatformRescan][Delta] 套用失敗 File={fileName}, Property={change.Key}: {ex.Message}");
                            }
                        }
                    }

                    migrated++;
                    unmigratedRelevantKeys.Remove(record.Key);
                }

                // 只有「本次平台的所有相關 Delta 都成功定位」才允許 Full Save 清除
                // rom_changes.json。否則必須留下，下一次 Scan / F5 還能繼續救回。
                _preserveRomChangesAfterFullSave = unmigratedRelevantKeys.Count > 0;

                Debug.WriteLine(
                    $"[GeneralPlatformRescan][Delta] Platform={currentPlatform}, Migrated={migrated}, PreserveDelta={_preserveRomChangesAfterFullSave}");
            }
            catch (Exception ex)
            {
                _preserveRomChangesAfterFullSave = true;
                Debug.WriteLine($"[GeneralPlatformRescan][Delta] 讀取 / 移植失敗：{ex}");
            }
        }

        private async Task<bool> LoadAndApplyGeneralPlatformDataAsync(
            string currentPlatform,
            List<GameRom> platformRoms,
            List<GameRom> oldPlatformRoms,
            List<GeneralPlatformOldGroup> oldGroups)
        {
            try
            {
                var database = LoadPlatformBasicGameDatabase(currentPlatform);
                var databaseLookup = database.Games
                    .Where(g => !string.IsNullOrWhiteSpace(g.RomFileName))
                    .GroupBy(g => NormalizePlatformGameFileName(g.RomFileName), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

                // 舊 cache 只用「實際遊戲 / Child」建立移植索引；Group Parent 是容器，不能搶走 A 的 key。
                var oldLookup = oldPlatformRoms
                    .Where(r => !r.IsGroupParent)
                    .Select(r => new
                    {
                        Rom = r,
                        Key = GetGeneralPlatformRomFileKey(r)
                    })
                    .Where(x => !string.IsNullOrWhiteSpace(x.Key))
                    .GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First().Rom, StringComparer.OrdinalIgnoreCase);

                // ============================================================
                // ⭐ 舊 rom_cache 中「尚未分配 Platform」的孤兒資料
                //
                // 這類資料不是 oldPlatformRoms 的成員，因為 oldPlatformRoms
                // 是用 Platform == currentPlatform 篩出的。
                // 但它們仍然可能已經保存完整的 Company / Language /
                // RomName / Favorite / Series / 使用者修改資料。
                //
                // 重新 Scan 時如果只建立新的 GameRom，這些資料就會被
                // 當成「全新檔案」而遺失。
                //
                // 因此建立兩層索引：
                //   ① 完整 RomPath
                //   ② Platform 空白 + 實際檔名
                // ============================================================
                var orphanCacheByPath = _allScannedRoms
                    .Where(r => string.IsNullOrWhiteSpace(r.Platform) &&
                                !string.IsNullOrWhiteSpace(r.RomPath))
                    .GroupBy(r => r.RomPath, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

                var orphanCacheByFileName = _allScannedRoms
                    .Where(r => string.IsNullOrWhiteSpace(r.Platform) &&
                                !r.IsGroupParent)
                    .Select(r => new
                    {
                        Rom = r,
                        Key = GetGeneralPlatformRomFileKey(r)
                    })
                    .Where(x => !string.IsNullOrWhiteSpace(x.Key))
                    .GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First().Rom, StringComparer.OrdinalIgnoreCase);

                // 記錄本次已經成功移植的孤兒資料；掃描完成後會從
                // _allScannedRoms 移除原本 Platform 空白的舊副本，避免重複。
                var migratedOrphanPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var rom in platformRoms)
                {
                    // 重新掃描時，真正的檔案路徑才是最可靠的 key。
                    // RomFileName 可能是舊 cache 遺留值，不能反過來影響 Database 比對。
                    string key = GetGeneralPlatformRomFileKey(rom);

                    // ① 先套平台基本 Database。
                    if (databaseLookup.TryGetValue(key, out var basic))
                        ApplyPlatformBasicGameRecord(rom, basic);

                    // ② 再套舊 cache。
                    //
                    // ⭐ 關鍵修正：
                    // 如果目前平台還沒有建立 {Platform}.json，舊 cache 就是目前
                    // 唯一的基本資料來源，不能只呼叫 PreserveGeneralPlatformUserState()。
                    // 否則第一次 Scan 後雖然資料已成功寫入 rom_cache.json，第二次 Scan
                    // 時它已經屬於 oldPlatformRoms，便不再走下面的 orphan 分支，
                    // RomName / Company / Language / Year / GameType / Comment ...
                    // 就會被新建的空白 GameRom 洗掉。
                    //
                    // 因此：
                    //   有 Platform Basic DB  → DB + 使用者狀態 + rom_changes Delta
                    //   沒有 Platform Basic DB → 舊 cache 整筆基本資料 + 使用者狀態 + Delta
                    if (oldLookup.TryGetValue(key, out var old))
                    {
                        if (!databaseLookup.ContainsKey(key))
                        {
                            string keepPath = rom.RomPath ?? string.Empty;
                            string keepFileName = rom.RomFileName ?? string.Empty;

                            rom.RomName = old.RomName;
                            rom.AlternativeName = old.AlternativeName;
                            rom.MameName = old.MameName;
                            rom.PublishYear = old.PublishYear;
                            rom.Company = old.Company;
                            rom.GameType = old.GameType;
                            rom.Language = old.Language;
                            rom.Series = old.Series;
                            rom.Comment = old.Comment;
                            rom.MaxPlayers = old.MaxPlayers;
                            rom.IsFavorite = old.IsFavorite;
                            rom.IsExecutable = old.IsExecutable;
                            rom.Is18Plus = old.Is18Plus;
                            rom.IsCompleted = old.IsCompleted;
                            rom.Parameters = old.Parameters;
                            if (old.Emulator != null)
                                rom.Emulator = old.Emulator;

                            rom.IsGroupParent = old.IsGroupParent;
                            rom.IsGroupChild = old.IsGroupChild;
                            rom.GroupId = old.GroupId;
                            rom.ParentGroupName = old.ParentGroupName;
                            rom.IsGroupExpanded = old.IsGroupExpanded;
                            rom.IsVisibleOnList = old.IsVisibleOnList;
                            rom.DisplayMargin = old.DisplayMargin;
                            rom.ForceShowChildIcon = old.ForceShowChildIcon;
                            rom.IsFileMissing = false;
                            rom.IsSoftlist = old.IsSoftlist;
                            rom.SoftlistPlatform = old.SoftlistPlatform;
                            rom.IsNameExchanged = old.IsNameExchanged;
                            rom.SortWeight = old.SortWeight;
                            rom.SortGameType = old.SortGameType;
                            rom.SortLanguage = old.SortLanguage;
                            rom.SortPublishYear = old.SortPublishYear;
                            rom.SortCompany = old.SortCompany;

                            // 路徑 / 實際檔名 / Platform 永遠使用本次 Scan 的值。
                            rom.RomPath = keepPath;
                            rom.RomFileName = keepFileName;
                            rom.Platform = currentPlatform ?? string.Empty;
                        }
                        else
                        {
                            // 有 Platform Basic Database 時，基本資料由 DB 提供；
                            // 舊 cache 只負責非 DB 的使用者 / UI 狀態，最後再由
                            // ApplyMigratedRomChangesToGeneralPlatform() 套用 Delta。
                            PreserveGeneralPlatformUserState(rom, old);
                        }
                    }
                    else
                    {
                        // --------------------------------------------------------
                        // ⭐ 如果目前平台沒有舊資料，再嘗試找「Platform 空白」
                        // 的既有 cache 記錄。
                        // --------------------------------------------------------
                        GameRom? orphan = null;

                        if (!string.IsNullOrWhiteSpace(rom.RomPath))
                            orphanCacheByPath.TryGetValue(rom.RomPath, out orphan);

                        if (orphan == null &&
                            orphanCacheByFileName.TryGetValue(key, out var orphanByName))
                        {
                            orphan = orphanByName;
                        }

                        if (orphan != null)
                        {
                            // ========================================================
                            // ⭐ 沒有 Platform Basic Database 的孤兒 cache，
                            // 必須保留整筆既有 GameRom 資料。
                            //
                            // 以前只呼叫 PreserveGeneralPlatformUserState()，
                            // 只會保留 Series / Favorite / Completed 等少數欄位；
                            // Company / Language / RomName / Comment / Year ...
                            // 會因為沒有 {Platform}.json 而被新的 GameRom 空值覆蓋。
                            // ========================================================
                            if (!databaseLookup.ContainsKey(key))
                            {
                                string keepPath = rom.RomPath ?? string.Empty;
                                string keepFileName = rom.RomFileName ?? string.Empty;
                                string keepPlatform = currentPlatform ?? string.Empty;

                                rom.RomName = orphan.RomName;
                                rom.AlternativeName = orphan.AlternativeName;
                                rom.MameName = orphan.MameName;
                                rom.PublishYear = orphan.PublishYear;
                                rom.Company = orphan.Company;
                                rom.GameType = orphan.GameType;
                                rom.Language = orphan.Language;
                                rom.Series = orphan.Series;
                                rom.Comment = orphan.Comment;
                                rom.MaxPlayers = orphan.MaxPlayers;
                                rom.IsFavorite = orphan.IsFavorite;
                                rom.IsExecutable = orphan.IsExecutable;
                                rom.Is18Plus = orphan.Is18Plus;
                                rom.IsCompleted = orphan.IsCompleted;
                                rom.Parameters = orphan.Parameters;
                                rom.Emulator = orphan.Emulator ?? rom.Emulator;
                                rom.IsGroupParent = orphan.IsGroupParent;
                                rom.IsGroupChild = orphan.IsGroupChild;
                                rom.GroupId = orphan.GroupId;
                                rom.ParentGroupName = orphan.ParentGroupName;
                                rom.IsGroupExpanded = orphan.IsGroupExpanded;
                                rom.IsVisibleOnList = orphan.IsVisibleOnList;
                                rom.DisplayMargin = orphan.DisplayMargin;
                                rom.ForceShowChildIcon = orphan.ForceShowChildIcon;
                                rom.IsFileMissing = false;
                                rom.IsSoftlist = orphan.IsSoftlist;
                                rom.SoftlistPlatform = orphan.SoftlistPlatform;
                                rom.IsNameExchanged = orphan.IsNameExchanged;
                                rom.SortWeight = orphan.SortWeight;
                                rom.SortGameType = orphan.SortGameType;
                                rom.SortLanguage = orphan.SortLanguage;
                                rom.SortPublishYear = orphan.SortPublishYear;
                                rom.SortCompany = orphan.SortCompany;

                                rom.RomPath = keepPath;
                                rom.RomFileName = keepFileName;
                                rom.Platform = keepPlatform;
                            }
                            else
                            {
                                // 有 Platform Basic Database 時，仍維持原本設計：
                                // 基本資料交給 Database / rom_changes，這裡只保留
                                // 使用者狀態，避免舊 cache 空白值覆蓋基本資料。
                                PreserveGeneralPlatformUserState(rom, orphan);
                            }

                            if (!string.IsNullOrWhiteSpace(orphan.RomPath))
                                migratedOrphanPaths.Add(orphan.RomPath);

                            Debug.WriteLine(
                                $"[GeneralPlatformRescan] Migrated orphan cache: " +
                                $"File={key}, HasPlatformDatabase={databaseLookup.ContainsKey(key)}, " +
                                $"OldPlatform='{orphan.Platform}', NewPlatform='{currentPlatform}'");
                        }
                    }

                    // 路徑與實際檔名永遠以這次 Scan 為準。
                    rom.RomPath = rom.RomPath ?? string.Empty;
                    string scannedFileName = string.Empty;
                    try
                    {
                        scannedFileName = Path.GetFileNameWithoutExtension(rom.RomPath);
                    }
                    catch { }

                    // 一般平台的唯一比對基準是「實際檔案的無副檔名檔名」。
                    // 不沿用 RomScanner 可能產生的其他 RomFileName，避免 Database 明明
                    // 有資料卻因 key 不一致而配對失敗。
                    if (!string.IsNullOrWhiteSpace(scannedFileName))
                        rom.RomFileName = scannedFileName;
                    else if (string.IsNullOrWhiteSpace(rom.RomFileName))
                        rom.RomFileName = key;
                    rom.Platform = currentPlatform ?? string.Empty;
                    rom.IsFileMissing = false;
                    rom.IsSoftlist = false;
                    rom.SoftlistPlatform = string.Empty;
                }

                var recovery = LoadPlatformGroupRecoveryDatabase(currentPlatform ?? string.Empty);
                RebuildGeneralPlatformGroups(platformRoms, oldGroups, recovery);
                SavePlatformGroupRecoveryDatabase(recovery);

                // 群組已經依新掃描結果完成後，再把舊 rom_changes.json 的使用者 Delta
                // 以「平台 + 無副檔名檔名」移植過來。這樣資料夾搬家時 Company /
                // Language / RomName 等使用者修改也不會因舊 RomPath 改變而遺失。
                ApplyMigratedRomChangesToGeneralPlatform(currentPlatform ?? string.Empty, platformRoms);

                // ============================================================
                // ⭐ 孤兒 cache 已經成功移植到本次 Scan 的 GameRom 後，
                // 移除 _allScannedRoms 中原本 Platform 空白的舊副本。
                // 否則同一個檔案會同時存在：
                //     舊：Platform = ""
                //     新：Platform = currentPlatform
                // ============================================================
                if (migratedOrphanPaths.Count > 0)
                {
                    _allScannedRoms.RemoveAll(r =>
                        string.IsNullOrWhiteSpace(r.Platform) &&
                        !string.IsNullOrWhiteSpace(r.RomPath) &&
                        migratedOrphanPaths.Contains(r.RomPath));

                    Debug.WriteLine(
                        $"[GeneralPlatformRescan] Removed migrated orphan cache records: {migratedOrphanPaths.Count}");
                }

                Debug.WriteLine(
                    $"[GeneralPlatformRescan] Platform={currentPlatform}, Scan={platformRoms.Count}, Old={oldPlatformRoms.Count}, OldGroups={oldGroups.Count}, Recovery={recovery.Groups.Count}, MigratedOrphans={migratedOrphanPaths.Count}");

                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[GeneralPlatformRescan] {currentPlatform} 套用資料失敗：{ex}");
                throw;
            }
        }

        private static string GetMenuHeaderText(object? value)
        {
            if (value == null)
                return string.Empty;

            if (value is string text)
                return text.Trim();

            if (value is TextBlock textBlock)
                return textBlock.Text?.Trim() ?? string.Empty;

            if (value is ContentControl contentControl)
                return GetMenuHeaderText(contentControl.Content);

            if (value is Panel panel)
            {
                var parts = panel.Children
                    .OfType<UIElement>()
                    .Select(child => GetMenuHeaderText(child))
                    .Where(textPart => !string.IsNullOrWhiteSpace(textPart));
                return string.Join(" ", parts);
            }

            return value.ToString()?.Trim() ?? string.Empty;
        }

        private static MenuItem? FindMenuItemByHeader(DependencyObject root, string header)
        {
            if (root is MenuItem current)
            {
                string currentHeader = GetMenuHeaderText(current.Header);
                if (string.Equals(currentHeader, header, StringComparison.OrdinalIgnoreCase) ||
                    currentHeader.Contains(header, StringComparison.OrdinalIgnoreCase))
                    return current;
            }

            if (root is ItemsControl itemsControl)
            {
                foreach (object child in itemsControl.Items)
                {
                    if (child is DependencyObject dependencyChild)
                    {
                        var found = FindMenuItemByHeader(dependencyChild, header);
                        if (found != null)
                            return found;
                    }
                }
            }

            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                if (child is DependencyObject dependencyChild)
                {
                    var found = FindMenuItemByHeader(dependencyChild, header);
                    if (found != null)
                        return found;
                }
            }

            return null;
        }

        private void MenuBuildPlatformBasicGameData_Click(object sender, RoutedEventArgs e)
        {
            string message =
                "這個功能會根據目前各個「一般平台」的遊戲資料，建立 / 重建平台基本遊戲資料庫。\n\n" +
                "資料庫會以遊戲檔案的「無副檔名檔名」作為比對依據，保存遊戲名稱、別名、類型、語言、公司、年份、玩家數等基本資料。\n\n" +
                "日後一般平台重新掃描時，只要找到相同檔名，就可以重新套用這些基本資料。\n\n" +
                "MAME 與 Softlist 不會使用這個資料庫。\n\n" +
                "Group Parent 不是獨立遊戲；建立資料庫時會使用其 clone A 的資料，Parent 自己的 RomName 不會拿來覆蓋 A。\n\n" +
                "注意：只有按下這個功能時才會建立或修改平台基本資料庫，平常掃描不會修改資料庫。\n\n" +
                "確定要建立嗎？";

            var result = MessageBox.Show(
                message,
                "建立平台基本遊戲資料",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Information);

            if (result != MessageBoxResult.OK)
                return;

            try
            {
                string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "platforms");
                Directory.CreateDirectory(folder);

                int platformCount = 0;
                int gameCount = 0;

                foreach (var platform in _customPlatforms.Where(IsGeneralPlatformForBasicDatabase))
                {
                    var sourceGames = _allScannedRoms
                        .Where(r => string.Equals(r.Platform, platform.PlatformName, StringComparison.OrdinalIgnoreCase))
                        // Group Parent 是容器，不是實際遊戲；只用實際遊戲 / Child 建立基本資料。
                        .Where(r => !r.IsGroupParent)
                        .Select(r => new
                        {
                            Rom = r,
                            Key = GetGeneralPlatformRomFileKey(r)
                        })
                        .Where(x => !string.IsNullOrWhiteSpace(x.Key))
                        // Database 的唯一 key 是「實際檔案的無副檔名檔名」。
                        .GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                        .Select(g => g.First().Rom)
                        .OrderBy(r => GetGeneralPlatformRomFileKey(r), StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    var database = new PlatformBasicGameDatabase
                    {
                        Version = 1,
                        PlatformName = platform.PlatformName,
                        Games = sourceGames.Select(ToPlatformBasicGameRecord).ToList()
                    };

                    Debug.WriteLine(
                        $"[PlatformBasicDB][Build] Platform={platform.PlatformName}, SourceGames={sourceGames.Count}, " +
                        $"FirstKeys={string.Join(" | ", sourceGames.Take(10).Select(r => $"{r.RomName} => {r.RomFileName}"))}");

                    string path = GetPlatformBasicDatabasePath(platform.PlatformName);
                    string tempPath = path + ".tmp";
                    string json = System.Text.Json.JsonSerializer.Serialize(
                        database,
                        new System.Text.Json.JsonSerializerOptions { WriteIndented = true });

                    File.WriteAllText(tempPath, json);
                    if (File.Exists(path))
                        File.Replace(tempPath, path, null);
                    else
                        File.Move(tempPath, path);

                    // 同一次「建立平台基本遊戲資料」也建立 / 重建 Group Recovery。
                    // 這裡直接從目前已經存在的 Group Parent + Child 取得完整群組定義，
                    // 因此第一次建立 Database 時 .groups.json 不會再是空的。
                    var capturedGroups = CaptureGeneralPlatformGroups(
                        _allScannedRoms
                            .Where(r => string.Equals(
                                r.Platform,
                                platform.PlatformName,
                                StringComparison.OrdinalIgnoreCase))
                            .ToList());

                    var groupRecovery = new PlatformGroupRecoveryDatabase
                    {
                        Version = 1,
                        PlatformName = platform.PlatformName
                    };

                    foreach (var oldGroup in capturedGroups)
                    {
                        groupRecovery.Groups.Add(new PlatformGroupRecoveryRecord
                        {
                            GroupId = oldGroup.GroupId,
                            AnchorRomFileName = oldGroup.AnchorRomFileName,
                            ParentRomName = oldGroup.ParentRomName,
                            ParentAlternativeName = oldGroup.ParentAlternativeName,
                            ParentIsGroupExpanded = oldGroup.ParentIsGroupExpanded,
                            ParentForceShowChildIcon = oldGroup.ParentForceShowChildIcon,
                            MemberRomFileNames = oldGroup.MemberRomFileNames
                                .Select(NormalizePlatformGameFileName)
                                .Where(k => !string.IsNullOrWhiteSpace(k))
                                .Distinct(StringComparer.OrdinalIgnoreCase)
                                .ToList()
                        });
                    }

                    SavePlatformGroupRecoveryDatabase(groupRecovery);

                    Debug.WriteLine(
                        $"[PlatformBasicDB] Platform={platform.PlatformName}, Games={database.Games.Count}, Groups={groupRecovery.Groups.Count}, " +
                        $"GroupIds={string.Join(" | ", groupRecovery.Groups.Select(g => $"{g.GroupId}:{g.AnchorRomFileName}[{string.Join(",", g.MemberRomFileNames)}]"))}");

                    platformCount++;
                    gameCount += database.Games.Count;
                }

                TxtStatus.Text =
                    $"🗃️ 已建立 {platformCount} 個一般平台的基本遊戲資料，共 {gameCount} 筆。";

                MessageBox.Show(
                    "平台基本遊戲資料建立完成。",
                    "完成",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"建立平台基本遊戲資料時發生錯誤：\n\n{ex.Message}",
                    "建立失敗",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        // 🎯【終極核心開機引擎】：完美融合群組磁鐵排序與經典系列開機防線
        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            // =========================================================
            // 🎯【F5 視窗狀態還原】
            // 如果有傳入初始視窗資訊，直接使用 F5 當下抓到的
            // Left / Top / Width / Height / WindowState。
            // 不讓 XAML 預設值或 Windows 預設值介入。
            // =========================================================
            if (_initLeft.HasValue &&
                _initTop.HasValue)
            {
                this.WindowStartupLocation = WindowStartupLocation.Manual;

                // ⭐ 先設定尺寸
                // 這樣後面的卡片模式初始化拿到的就是正確視窗大小
                if (_initWidth.HasValue)
                {
                    this.Width = _initWidth.Value;
                }

                if (_initHeight.HasValue)
                {
                    this.Height = _initHeight.Value;
                }

                // ⭐ 再設定視窗位置
                this.Left = _initLeft.Value;
                this.Top = _initTop.Value;

                // ⭐ 最後設定 WindowState
                // F5 最大化時，此處收到的是 Normal，
                // 真正 Maximized 仍由 RebootMainWindow 的 Loaded 事件處理。
                if (_initWindowState.HasValue)
                {
                    this.WindowState = _initWindowState.Value;
                }
            }
            // 🎯 1. 把欄位寬度的初始化與還原提到最前面執行，避免畫面渲染時突兀跳動
            InitColumnWidthTracking();

            LoadCachedGameAISettings();

            var loader = Application.Current.Windows.OfType<LoadingWindow>().FirstOrDefault() ?? new LoadingWindow();
            loader.Owner = this; // 🌟 綁定所有權
            if (!loader.IsVisible) loader.Show();

            IProgress<int> progress = new Progress<int>(value => { loader.PbLoading.Value = value; });

            string datsFolder = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats");
            if (!System.IO.Directory.Exists(datsFolder)) System.IO.Directory.CreateDirectory(datsFolder);

            // 🖼️ 載入圖檔編輯程式設定
            LoadImageEditorConfig();
            // 1. 載入基本資料與配置
            try
            {
                string typeFilePath = System.IO.Path.Combine(datsFolder, "type.txt");
                _gameTypes = System.IO.File.Exists(typeFilePath) ? System.IO.File.ReadAllLines(typeFilePath).Select(l => l.Trim()).Where(l => !string.IsNullOrEmpty(l)).OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList() : new List<string> { "Action", "Adventure", "Platform", "RPG", "Shooter" };
                _gameTypes.Insert(0, "");

                string languageFilePath = System.IO.Path.Combine(datsFolder, "language.txt");
                _languages = System.IO.File.Exists(languageFilePath) ? System.IO.File.ReadAllLines(languageFilePath).Select(l => l.Trim()).Where(l => !string.IsNullOrEmpty(l)).OrderBy(l => l, StringComparer.OrdinalIgnoreCase).ToList() : new List<string> { "Chinese", "English", "Japanese", "Korean" };
                _languages.Insert(0, "");

                string configPath = System.IO.Path.Combine(datsFolder, "platform_configs.json");
                if (System.IO.File.Exists(configPath))
                    _customPlatforms = System.Text.Json.JsonSerializer.Deserialize<List<CustomPlatformConfig>>(System.IO.File.ReadAllText(configPath)) ?? new List<CustomPlatformConfig>();

                progress.Report(20);

                if (File.Exists(_seriesConfigPath))
                    _customSeries = System.Text.Json.JsonSerializer.Deserialize<List<CustomSeriesConfig>>(File.ReadAllText(_seriesConfigPath)) ?? new List<CustomSeriesConfig>();

                UpdatePlatformTreeView();
                progress.Report(40);
            }
            catch (Exception ex) { MessageBox.Show($"初始化失敗: {ex.Message}"); }

            await LoadAllCachesIntoMemoryAsync();
            // 建立模擬器快速查找索引 (效能優化)
            var emuLookup = new Dictionary<string, Emulator>(StringComparer.OrdinalIgnoreCase);
            if (_customPlatforms != null)
            {
                foreach (var p in _customPlatforms.Where(p => p.Emulators != null))
                    foreach (var emu in p.Emulators) emuLookup[$"{p.PlatformName}|{emu.EmulatorName}"] = emu;

                //RomEmulatorComboBoxColumn.ItemsSource = _customPlatforms.SelectMany(p => p.Emulators ?? new List<Emulator>()).ToList();
            }
            // 2. 載入並處理 ROM 快取 (效能優化區)
            string cachePath = System.IO.Path.Combine(datsFolder, "rom_cache.json");
            if (System.IO.File.Exists(cachePath))
            {
                try
                {
                    var loadedRoms = System.Text.Json.JsonSerializer.Deserialize<List<GameRom>>(System.IO.File.ReadAllText(cachePath));
                    if (loadedRoms != null)
                    {
                        _allScannedRoms = loadedRoms;
                        foreach (var rom in _allScannedRoms)
                        {
                            // 檔名補正
                            if (string.IsNullOrEmpty(rom.RomFileName)) rom.RomFileName = !string.IsNullOrEmpty(rom.RomPath) ? System.IO.Path.GetFileNameWithoutExtension(rom.RomPath) : rom.RomName;

                            // 模擬器對齊 (使用快速索引)
                            if (rom.Emulator != null && !string.IsNullOrEmpty(rom.Platform))
                                if (emuLookup.TryGetValue($"{rom.Platform}|{rom.Emulator.EmulatorName}", out var matchedEmu)) rom.Emulator = matchedEmu;

                            // 群組邏輯初始化
                            if (rom.IsGroupParent) { rom.IsGroupExpanded = false; rom.IsVisibleOnList = true; rom.IconPath = "UI\\icons\\507.ico"; }
                            else if (rom.IsGroupChild) { rom.IsVisibleOnList = false; rom.DisplayMargin = "24,0,0,0"; }
                        }
                        progress.Report(60);
                        _allScannedRoms.Sort((x, y) => string.Compare(x.SortWeight, y.SortWeight, StringComparison.CurrentCulture));
                    }
                }
                catch (Exception ex) { MessageBox.Show($"載入快取失敗: {ex.Message}"); }
            }

            bool hadRomChanges = await MergeRomChangesIntoMemoryAsync();
            bool romFileNameChanged = SynchronizeRomFileNamesFromRomPath();

            // 🎯 名稱互換完成後，統一重新建立 SortWeight。
            // 這裡刻意放在 Window_Loaded，確保舊版快取裡的舊 SortWeight
            // 也會在每次啟動 / F5 時立即修正。
            if (_cachedGameAISettings != null &&
                _cachedGameAISettings.RenameAction == "ChangeToLangName")
            {
                string targetNameLang =
                    _cachedGameAISettings.TargetLanguage;

                foreach (var rom in _allScannedRoms)
                {
                    bool hasLangDiff =
                        !string.IsNullOrWhiteSpace(rom.AlternativeName) &&
                        (
                            string.IsNullOrWhiteSpace(rom.Language) ||
                            !string.Equals(
                                rom.Language,
                                targetNameLang,
                                StringComparison.OrdinalIgnoreCase)
                        );

                    if (hasLangDiff && !rom.IsNameExchanged)
                    {
                        string temp = rom.RomName ?? string.Empty;
                        rom.RomName = rom.AlternativeName;
                        rom.AlternativeName = temp;
                        rom.IsNameExchanged = true;
                    }
                }
            }

            // ⭐ 開機只在群組血緣清洗完成後重建一次 SortWeight。
            // SanitizeAndFixGroups() 會先修正 ParentGroupName，最後統一呼叫
            // RebuildAllSortWeights()；避免 F5 同一批資料重建兩次。
            BuildGroupIndex();
            SanitizeAndFixGroups();
            BuildGroupIndex();

            // ================================================================
            // 🚀 開機 Merge 完成後，不再等待大型 rom_cache.json 回寫。
            //
            // 以前這裡：
            //
            //     await SaveRomCacheToDiskAsync(fullSave: true);
            //
            // 會讓 Window_Loaded 卡在完整序列化 / 寫檔完成後，才繼續
            // UpdatePlatformTreeView()、選取還原與畫面顯示。
            //
            // 現在改成：
            //
            //     1. rom_change.json 已經 Merge 到記憶體
            //     2. 立即繼續建立 / 顯示 UI
            //     3. rom_cache.json 在背景慢慢完整回寫
            //
            // _writeLock + _isSavingToDisk 仍然保留，因此任何後續需要
            // 寫入的工作都不能與這次 Full Save 同時寫檔；會排隊等待。
            // Full Save 完成後才會 ClearRomChangesFile()。
            // ================================================================
            if (hadRomChanges || romFileNameChanged)
            {
                Debug.WriteLine(
                    "[rom_cache] Startup merge complete; schedule background full save.");

                _ = SaveRomCacheToDiskAsync(fullSave: true)
                    .ContinueWith(
                        t =>
                        {
                            if (t.IsFaulted)
                            {
                                Debug.WriteLine(
                                    $"[rom_cache] Background startup save failed: {t.Exception}");
                            }
                            else
                            {
                                Debug.WriteLine(
                                    $"[rom_cache] Background startup save completed: {t.Result}");
                            }
                        },
                        TaskScheduler.Default);
            }
            else
            {
                RebuildRomChangeBaseline();
            }

            // ⭐ 不等待背景 Full Save，立即繼續 UI 初始化。
            progress.Report(80);
            UpdatePlatformTreeView();
            _isInitializing = false;

            // 3. 焦點還原與最後 UI 設定
            _isRestoringState = true; // 🔒 保持上鎖
            await Dispatcher.InvokeAsync(async () =>
            {
                string targetTag = !string.IsNullOrEmpty(_savedTargetTag) ? _savedTargetTag : "ALL_GAMES";
                string savedPath = string.Empty;
                string savedMameName = string.Empty;
                string savedMode = string.Empty;
                string savedImageType = string.Empty;
                string savedSelectionType = string.Empty;
                string savedGroupId = string.Empty;
                string savedPlatform = string.Empty;
                try
                {
                    if (File.Exists(_lastSelectedRomPathFile))
                    {
                        var lines = File.ReadAllLines(_lastSelectedRomPathFile);
                        if (lines.Length >= 1) savedPath = lines[0].Trim();
                        if (lines.Length >= 2) targetTag = lines[1].Trim();
                        if (lines.Length >= 3) savedMameName = lines[2].Trim();
                        if (lines.Length >= 4) savedMode = lines[3].Trim();
                        if (lines.Length >= 5) savedImageType = lines[4].Trim();
                        if (lines.Length >= 6) savedSelectionType = lines[5].Trim();
                        if (lines.Length >= 8) savedGroupId = lines[7].Trim();
                        if (lines.Length >= 9) savedPlatform = lines[8].Trim();

                        // ⭐ 只要 last_selected_rom.txt 有排序紀錄，就還原上一次排序。
                        //    F5 / Reboot 與一般重新開啟程式使用完全相同的規則。
                        //    若沒有第 7 行，才使用預設的「遊戲名稱 ↑」。
                        if (lines.Length >= 7)
                        {
                            string savedSort = lines[6].Trim();
                            if (!string.IsNullOrWhiteSpace(savedSort))
                            {
                                string[] parts = savedSort.Split('|');
                                if (parts.Length >= 1 && !string.IsNullOrWhiteSpace(parts[0]))
                                {
                                    string loadedProperty = parts[0].Trim();
                                    _activeSortPropertyName = NormalizeSortPropertyName(loadedProperty);
                                }

                                if (parts.Length >= 2 &&
                                    parts[1].Equals("Desc", StringComparison.OrdinalIgnoreCase))
                                {
                                    _activeSortDirection = System.ComponentModel.ListSortDirection.Descending;
                                }
                                else
                                {
                                    _activeSortDirection = System.ComponentModel.ListSortDirection.Ascending;
                                }
                            }
                        }
                    }
                }
                catch { }

                // 1. 先把模式與圖片種類定好
                if (!string.IsNullOrEmpty(savedMode))
                {
                    if (savedMode.Equals("Modern", StringComparison.OrdinalIgnoreCase))
                    {
                        _isModernCardView = true;
                        SwitchToModernCardView(savedImageType);
                    }
                    else
                    {
                        _isModernCardView = false;
                    }
                }

                if (!string.IsNullOrEmpty(savedImageType))
                {
                    _lastSelectedImageType = savedImageType;
                }

                if (!string.IsNullOrEmpty(savedPath) ||
                    !string.IsNullOrEmpty(savedMameName) ||
                    !string.IsNullOrEmpty(savedGroupId) ||
                    !string.IsNullOrEmpty(savedPlatform))
                {
                    _focusedRomPath = savedPath;

                    // =========================================================
                    // ⭐ F5 開機還原核心：
                    // 如果上次選中的是 Group Child，
                    // 必須在第一次載入平台清單「之前」就先展開 Parent。
                    // =========================================================

                    GameRom? savedTargetRom = null;

                    // =========================================================
                    // ⭐ 優先依照「選取類型」找回真正的 Parent / Child
                    //
                    // Parent / Child 可能共用相同的 MameName / RomPath，
                    // 所以不能只靠 MameName / RomPath 判斷。
                    // =========================================================

                    // 一般平台手動建立的 Group Parent 可能沒有 MameName / RomPath。
                    // 這類 Parent 優先使用 GroupId 還原。
                    if (!string.IsNullOrEmpty(savedGroupId))
                    {
                        savedTargetRom = _allScannedRoms.FirstOrDefault(r =>
                            string.Equals(r.GroupId, savedGroupId, StringComparison.OrdinalIgnoreCase) &&
                            ((savedSelectionType.Equals("Parent", StringComparison.OrdinalIgnoreCase) && r.IsGroupParent) ||
                             (savedSelectionType.Equals("Child", StringComparison.OrdinalIgnoreCase) && r.IsGroupChild)) &&
                            (targetTag == "ALL_GAMES" ||
                             targetTag.StartsWith("CAT_", StringComparison.OrdinalIgnoreCase) ||
                             (targetTag.StartsWith("PLAT_", StringComparison.OrdinalIgnoreCase) &&
                              string.Equals(r.Platform, targetTag.Substring(5), StringComparison.OrdinalIgnoreCase))) &&
                            (string.IsNullOrWhiteSpace(savedPlatform) ||
                             string.Equals(r.Platform, savedPlatform, StringComparison.OrdinalIgnoreCase)) &&
                            // GroupId 只能定位到「群組」，Child 還必須用 MameName / RomPath 定位到真正的 Child。
                            (!savedSelectionType.Equals("Child", StringComparison.OrdinalIgnoreCase) ||
                             (string.IsNullOrWhiteSpace(savedMameName) ||
                              string.Equals(r.MameName, savedMameName, StringComparison.OrdinalIgnoreCase)) &&
                             (string.IsNullOrWhiteSpace(savedPath) ||
                              string.Equals(r.RomPath, savedPath, StringComparison.OrdinalIgnoreCase))));
                    }

                    if (savedTargetRom == null && !string.IsNullOrEmpty(savedMameName))
                    {
                        if (savedSelectionType.Equals(
                                "Child",
                                StringComparison.OrdinalIgnoreCase))
                        {
                            savedTargetRom = _allScannedRoms.FirstOrDefault(r =>
                                r.IsGroupChild &&
                                !string.IsNullOrEmpty(r.MameName) &&
                                r.MameName.Equals(
                                    savedMameName,
                                    StringComparison.OrdinalIgnoreCase) &&
                                (string.IsNullOrWhiteSpace(savedPlatform) ||
                                 string.Equals(r.Platform, savedPlatform, StringComparison.OrdinalIgnoreCase)) &&
                                string.Equals(
                                    r.RomPath,
                                    savedPath,
                                    StringComparison.OrdinalIgnoreCase) &&
                                (string.IsNullOrWhiteSpace(savedPlatform) ||
                                 string.Equals(r.Platform, savedPlatform, StringComparison.OrdinalIgnoreCase)));
                        }
                        else if (savedSelectionType.Equals(
                                     "Parent",
                                     StringComparison.OrdinalIgnoreCase))
                        {
                            savedTargetRom = _allScannedRoms.FirstOrDefault(r =>
                                r.IsGroupParent &&
                                !string.IsNullOrEmpty(r.MameName) &&
                                r.MameName.Equals(
                                    savedMameName,
                                    StringComparison.OrdinalIgnoreCase) &&
                                (string.IsNullOrWhiteSpace(savedPlatform) ||
                                 string.Equals(r.Platform, savedPlatform, StringComparison.OrdinalIgnoreCase)) &&
                                string.Equals(
                                    r.RomPath,
                                    savedPath,
                                    StringComparison.OrdinalIgnoreCase) &&
                                (string.IsNullOrWhiteSpace(savedPlatform) ||
                                 string.Equals(r.Platform, savedPlatform, StringComparison.OrdinalIgnoreCase)));
                        }
                        else
                        {
                            // 一般遊戲
                            savedTargetRom = _allScannedRoms.FirstOrDefault(r =>
                                !r.IsGroupChild &&
                                !r.IsGroupParent &&
                                !string.IsNullOrEmpty(r.MameName) &&
                                r.MameName.Equals(
                                    savedMameName,
                                    StringComparison.OrdinalIgnoreCase) &&
                                (string.IsNullOrWhiteSpace(savedPlatform) ||
                                 string.Equals(r.Platform, savedPlatform, StringComparison.OrdinalIgnoreCase)) &&
                                string.Equals(
                                    r.RomPath,
                                    savedPath,
                                    StringComparison.OrdinalIgnoreCase) &&
                                (string.IsNullOrWhiteSpace(savedPlatform) ||
                                 string.Equals(r.Platform, savedPlatform, StringComparison.OrdinalIgnoreCase)));
                        }
                    }

                    // =========================================================
                    // ⭐ 舊版 last_selected_rom.txt 沒有第 6 行時，
                    //    保留原本的 fallback 行為。
                    // =========================================================

                    if (savedTargetRom == null &&
                        !string.IsNullOrEmpty(savedMameName))
                    {
                        savedTargetRom = _allScannedRoms.FirstOrDefault(r =>
                            !string.IsNullOrEmpty(r.MameName) &&
                            r.MameName.Equals(
                                savedMameName,
                                StringComparison.OrdinalIgnoreCase) &&
                            (string.IsNullOrWhiteSpace(savedPlatform) ||
                             string.Equals(r.Platform, savedPlatform, StringComparison.OrdinalIgnoreCase)));
                    }

                    // 明確記錄為 Parent 時，RomPath 不得 fallback 到 Child。
                    // Parent 的 RomPath 可能只是其所屬 Child 的檔案路徑。
                    if (savedTargetRom == null &&
                        !string.IsNullOrEmpty(savedPath) &&
                        !savedSelectionType.Equals("Parent", StringComparison.OrdinalIgnoreCase))
                    {
                        savedTargetRom = _allScannedRoms.FirstOrDefault(r =>
                            string.Equals(
                                r.RomPath,
                                savedPath,
                                StringComparison.OrdinalIgnoreCase) &&
                            (string.IsNullOrWhiteSpace(savedPlatform) ||
                             string.Equals(r.Platform, savedPlatform, StringComparison.OrdinalIgnoreCase)));
                    }

                    // 只有「上次明確選的是 Child」才允許為還原 Child 而展開 Parent。
                    if (savedSelectionType.Equals("Child", StringComparison.OrdinalIgnoreCase) &&
                        savedTargetRom != null &&
                        savedTargetRom.IsGroupChild &&
                        !string.IsNullOrEmpty(savedTargetRom.GroupId))
                    {
                        var savedParentRom = _allScannedRoms.FirstOrDefault(r =>
                            r.IsGroupParent &&
                            r.GroupId == savedTargetRom.GroupId &&
                            r.Platform == savedTargetRom.Platform);

                        if (savedParentRom != null)
                        {
                            savedParentRom.IsGroupExpanded = true;

                            string mapKey =
                                $"{savedParentRom.Platform}_{savedParentRom.GroupId}";

                            if (_groupMap.TryGetValue(mapKey, out var children))
                            {
                                foreach (var child in children)
                                {
                                    child.IsVisibleOnList = true;
                                }
                            }
                        }
                    }
                }

                // 2. 🎯【關鍵修正順序】：
                // 我們先不要讓 TreeView 亂點擊發動事件，而是直接透過「目標 Tag」把對應的遊戲範圍找出來並直接載入分頁！
                // 這樣可以確保現代模式第一次渲染出來的「就是正確的那一頁」，完全不會有中間閃到別的遊戲的問題。

                // 找出對應節點並設定選中（但因為此時 _isRestoringState = true，事件會被我們的防護罩安全攔截不亂跑）
                SelectTreeViewItemByTag(PlatformTreeView.Items, targetTag);

                // ================================================================
                // ⭐ Startup 顯示定錨
                //
                // 原本開機時 TreeView 的重建 / 還原都刻意鎖住
                // PlatformTreeView_SelectedItemChanged，因此選到 targetTag
                // 並不會自動呼叫 RefreshCurrentListCore()。
                //
                // 之前「await Full Save」的流程剛好讓後續 UI 事件有時間完成，
                // 改成背景寫入後，這個偶然的時序消失，造成：
                //
                //     TreeView 有資料
                //     DataGrid ItemsSource 卻仍是空的
                //
                // 因此這裡明確在 targetTag 設定完成後，主動建立一次目前
                // TreeView 範圍的 DataGrid ItemsSource。
                //
                // preserveSelection=true：
                //     不清除後續要還原的遊戲選取。
                //
                // _isRestoringState=true：
                //     Traditional 模式只建立清單，不會提前改右側預覽；
                //     Modern 模式也不會提前 LoadPagedGamesAsync，仍由下面
                //     原本的 F5 還原流程負責分頁 / 圖片類型。
                // ================================================================
                RefreshCurrentListCore(true);

                // 如果是現代模式，直接根據 savedPath 所在的範圍載入正確分頁與目標遊戲
                if (_isModernCardView)
                {
                    var currentScope = GetBaseScopeRoms()
                        .Where(r => !r.IsGroupChild || r.IsVisibleOnList)
                        .ToList();

                    if (currentScope != null && currentScope.Count > 0)
                    {
                        // ⭐ 卡片模式 F5 / 重啟時，必須沿用 last_selected_rom.txt
                        //    所記錄的目前排序。
                        //
                        //    其他排序邏輯完全不動；只是原本這裡直接使用
                        //    currentScope，沒有經過 ApplyActiveSort()，
                        //    所以卡片模式重啟後會回到原始資料順序。
                        _allFilteredGames = ApplyActiveSort(currentScope);

                        // ⭐ F5 還原時，這裡才是圖片種類清單真正準備好的時機
                        UpdateCardImageTypesDropdown(_allFilteredGames);

                        // ⭐ ComboBox 建立完成後，再強制選回 last_selected_rom.txt 第 5 行
                        if (!string.IsNullOrWhiteSpace(savedImageType) &&
                            CmbCardImageType != null)
                        {
                            _isSyncingCardImageType = true;

                            try
                            {
                                foreach (ComboBoxItem item in CmbCardImageType.Items)
                                {
                                    string itemText =
                                        item.Content?.ToString()?.Trim() ?? string.Empty;

                                    if (string.Equals(
                                            itemText,
                                            savedImageType.Trim(),
                                            StringComparison.OrdinalIgnoreCase))
                                    {
                                        CmbCardImageType.SelectedItem = item;
                                        break;
                                    }
                                }
                            }
                            finally
                            {
                                _isSyncingCardImageType = false;
                            }
                        }

                        // 找出上次選中的遊戲在第幾頁，直接定位該頁！
                        GameRom? targetRom = null;

                        // =========================================================
                        // ⭐ Modern 模式：同樣依 Parent / Child 類型找真正目標
                        // =========================================================

                        if (!string.IsNullOrEmpty(savedGroupId))
                        {
                            if (savedSelectionType.Equals("Parent", StringComparison.OrdinalIgnoreCase))
                            {
                                targetRom = currentScope.FirstOrDefault(r =>
                                    r.IsGroupParent &&
                                    string.Equals(r.GroupId, savedGroupId, StringComparison.OrdinalIgnoreCase) &&
                                    (string.IsNullOrWhiteSpace(savedPlatform) ||
                                     string.Equals(r.Platform, savedPlatform, StringComparison.OrdinalIgnoreCase)));
                            }
                            else if (savedSelectionType.Equals("Child", StringComparison.OrdinalIgnoreCase))
                            {
                                targetRom = currentScope.FirstOrDefault(r =>
                                    r.IsGroupChild &&
                                    string.Equals(r.GroupId, savedGroupId, StringComparison.OrdinalIgnoreCase) &&
                                    (string.IsNullOrWhiteSpace(savedPlatform) ||
                                     string.Equals(r.Platform, savedPlatform, StringComparison.OrdinalIgnoreCase)) &&
                                    (string.IsNullOrEmpty(savedMameName) ||
                                     string.Equals(r.MameName, savedMameName, StringComparison.OrdinalIgnoreCase)) &&
                                    (string.IsNullOrEmpty(savedPath) ||
                                     string.Equals(r.RomPath, savedPath, StringComparison.OrdinalIgnoreCase)));
                            }
                        }

                        if (targetRom == null && !string.IsNullOrEmpty(savedMameName))
                        {
                            if (savedSelectionType.Equals(
                                    "Child",
                                    StringComparison.OrdinalIgnoreCase))
                            {
                                targetRom = currentScope.FirstOrDefault(r =>
                                    r.IsGroupChild &&
                                    !string.IsNullOrEmpty(r.MameName) &&
                                    r.MameName.Equals(
                                        savedMameName,
                                        StringComparison.OrdinalIgnoreCase) &&
                                    (string.IsNullOrWhiteSpace(savedPlatform) ||
                                     string.Equals(r.Platform, savedPlatform, StringComparison.OrdinalIgnoreCase)) &&
                                    string.Equals(
                                        r.RomPath,
                                        savedPath,
                                        StringComparison.OrdinalIgnoreCase));
                            }
                            else if (savedSelectionType.Equals(
                                         "Parent",
                                         StringComparison.OrdinalIgnoreCase))
                            {
                                targetRom = currentScope.FirstOrDefault(r =>
                                    r.IsGroupParent &&
                                    !string.IsNullOrEmpty(r.MameName) &&
                                    r.MameName.Equals(
                                        savedMameName,
                                        StringComparison.OrdinalIgnoreCase) &&
                                    (string.IsNullOrWhiteSpace(savedPlatform) ||
                                     string.Equals(r.Platform, savedPlatform, StringComparison.OrdinalIgnoreCase)) &&
                                    string.Equals(
                                        r.RomPath,
                                        savedPath,
                                        StringComparison.OrdinalIgnoreCase));
                            }
                            else
                            {
                                targetRom = currentScope.FirstOrDefault(r =>
                                    !r.IsGroupChild &&
                                    !r.IsGroupParent &&
                                    !string.IsNullOrEmpty(r.MameName) &&
                                    r.MameName.Equals(
                                        savedMameName,
                                        StringComparison.OrdinalIgnoreCase) &&
                                    (string.IsNullOrWhiteSpace(savedPlatform) ||
                                     string.Equals(r.Platform, savedPlatform, StringComparison.OrdinalIgnoreCase)) &&
                                    string.Equals(
                                        r.RomPath,
                                        savedPath,
                                        StringComparison.OrdinalIgnoreCase));
                            }
                        }

                        // =========================================================
                        // ⭐ 舊版 5 行檔案的 fallback
                        // =========================================================

                        if (targetRom == null &&
                            !string.IsNullOrEmpty(savedMameName))
                        {
                            targetRom = currentScope.FirstOrDefault(r =>
                                !string.IsNullOrEmpty(r.MameName) &&
                                r.MameName.Equals(
                                    savedMameName,
                                    StringComparison.OrdinalIgnoreCase) &&
                                (string.IsNullOrWhiteSpace(savedPlatform) ||
                                 string.Equals(r.Platform, savedPlatform, StringComparison.OrdinalIgnoreCase)));
                        }

                        if (targetRom == null &&
                            !string.IsNullOrEmpty(savedPath))
                        {
                            targetRom = currentScope.FirstOrDefault(r =>
                                string.Equals(
                                    r.RomPath,
                                    savedPath,
                                    StringComparison.OrdinalIgnoreCase) &&
                                (string.IsNullOrWhiteSpace(savedPlatform) ||
                                 string.Equals(r.Platform, savedPlatform, StringComparison.OrdinalIgnoreCase)));
                        }
                        if (targetRom != null)
                        {
                            _selectedGame = targetRom;
                            int index = _allFilteredGames.IndexOf(targetRom);
                            _currentPage = (index >= 0) ? (index / _pageSize) + 1 : 1;
                        }
                        else
                        {
                            _currentPage = 1;
                        }

                        // 載入正確頁面資料
                        await LoadPagedGamesAsync(_allFilteredGames, savedImageType);

                        // 點亮並滾動到該遊戲
                        if (targetRom != null && RomCardListBox != null)
                        {
                            RomCardListBox.SelectedItem = targetRom;
                            RomCardListBox.ScrollIntoView(targetRom);
                        }
                    }
                }
                else
                {
                    // 傳統模式的還原保持原本的 FocusAndScrollToRomSmart
                    if (!string.IsNullOrEmpty(savedPath) ||
                        !string.IsNullOrEmpty(savedMameName) ||
                        !string.IsNullOrEmpty(savedGroupId))
                    {
                        try
                        {
                            await Task.Delay(150);
                            await FocusAndScrollToRomSmart(savedMameName, savedPath, savedSelectionType, savedGroupId, savedPlatform);

                            // =========================================================
                            // ⭐ Parent 最終選取保護
                            //
                            // FocusAndScrollToRomSmart 主要負責定位 / 滾動。
                            // 開機還原時若 Group Parent 沒有自己的 RomPath，
                            // 或其 RomPath 與 Child 共用，不能再讓一般 Selection
                            // 邏輯用 RomPath 猜測目標。
                            // 這裡在最後一個 UI cycle 明確依「選取類型 + GroupId」
                            // 再選一次真正的 Parent。
                            // =========================================================
                            if (savedSelectionType.Equals("Parent", StringComparison.OrdinalIgnoreCase))
                            {
                                await Dispatcher.InvokeAsync(() =>
                                {
                                    GameRom? parentToSelect = null;

                                    // 第一優先：GroupId + Parent
                                    if (!string.IsNullOrWhiteSpace(savedGroupId))
                                    {
                                        parentToSelect = RomDataGrid.Items
                                            .OfType<GameRom>()
                                            .FirstOrDefault(r =>
                                                r.IsGroupParent &&
                                                string.Equals(r.GroupId, savedGroupId, StringComparison.OrdinalIgnoreCase) &&
                                                (string.IsNullOrWhiteSpace(savedPlatform) ||
                                                 string.Equals(r.Platform, savedPlatform, StringComparison.OrdinalIgnoreCase)));
                                    }

                                    // 舊版記錄沒有 GroupId：先由 RomPath 找 Child，再取得同 Group 的 Parent。
                                    if (parentToSelect == null && !string.IsNullOrWhiteSpace(savedPath))
                                    {
                                        var childForParent = _allScannedRoms.FirstOrDefault(r =>
                                            r.IsGroupChild &&
                                            string.Equals(r.RomPath, savedPath, StringComparison.OrdinalIgnoreCase) &&
                                            (string.IsNullOrWhiteSpace(savedPlatform) ||
                                             string.Equals(r.Platform, savedPlatform, StringComparison.OrdinalIgnoreCase)));

                                        if (childForParent != null && !string.IsNullOrWhiteSpace(childForParent.GroupId))
                                        {
                                            parentToSelect = RomDataGrid.Items
                                                .OfType<GameRom>()
                                                .FirstOrDefault(r =>
                                                    r.IsGroupParent &&
                                                    string.Equals(r.GroupId, childForParent.GroupId, StringComparison.OrdinalIgnoreCase) &&
                                                    string.Equals(r.Platform, childForParent.Platform, StringComparison.OrdinalIgnoreCase));
                                        }
                                    }

                                    if (parentToSelect != null)
                                    {
                                        // ⭐ Startup 還原期間 SelectionChanged 被鎖住，
                                        // 所以這裡必須同步 _selectedGame。
                                        // 否則 DataGrid 看起來已經選中 Parent，
                                        // 但圖檔編輯仍會判定沒有選取遊戲。
                                        _selectedGame = parentToSelect;

                                        // Parent 本身必須保持收合；這裡只負責選取，不展開。
                                        RomDataGrid.SelectedItem = parentToSelect;
                                        RomDataGrid.SelectedIndex = RomDataGrid.Items.IndexOf(parentToSelect);
                                        RomDataGrid.ScrollIntoView(parentToSelect);
                                    }
                                }, DispatcherPriority.Loaded);
                            }

                            // 🌟【關鍵修正】：在傳統模式對焦完成後，強制手動觸發一次右側預覽面板更新！
                            UpdateRightPanelPreview(savedImageType);
                        }
                        catch { }
                    }
                }

                // 🔓 解鎖
                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    _isRestoringState = false;
                }), System.Windows.Threading.DispatcherPriority.Loaded);

            }, System.Windows.Threading.DispatcherPriority.Background);
            // 🎯 開機 / F5 還原時，前面已從 last_selected_rom.txt 載入
            // _activeSortPropertyName / _activeSortDirection。
            // 這裡不能再呼叫 ApplyDefaultSort()，否則會把使用者上次的排序
            // （例如 SortWeight|Asc）覆蓋成預設排序。
            //
            // 一般首次啟動沒有保存排序時，載入流程本身會維持既有預設值。
            if (!_isRestoringState)
            {
                ApplyDefaultSort();
            }

            // 🛡️ F5 重啟競速保護：
            // 舊視窗在 RebootMainWindow() 中可能已經 Close()，
            // 但這個 async 初始化流程仍可能從 Dispatcher 回來。
            // 此時絕對不能再設定 Visibility / Activate。
            if (_windowClosingOrClosed ||
                Dispatcher.HasShutdownStarted ||
                Dispatcher.HasShutdownFinished)
            {
                return;
            }

            this.Visibility = Visibility.Visible;
            this.Activate();

            InstallCurrentCellHighlightStyle();
            UpdateCurrentCellHighlight();
            if (_isEditingMode || !RomDataGrid.IsReadOnly)
            {
                _ = Dispatcher.BeginInvoke(
                    new Action(FocusCurrentCellForEditNavigation),
                    DispatcherPriority.Input);
            }

            // ⭐ 傳統模式水平 ScrollBar 箭號：一次移動一個欄位。
            //    此時 DataGrid 的 ScrollViewer / ScrollBar Template 已經建立完成。
            InitTraditionalHorizontalScrollBarArrowHandling();

            loader.Close();

        }

        // ⭕ 手動點擊「掃描 ROM」按鈕
        private async void BtnScan_Click(object sender, RoutedEventArgs e)
        {
            // 🛡️【讀寫安全撞車防線】：如果此時大庫正在寫入硬碟中，強制全面中斷操作！
            if (_isSavingToDisk)
            {
                MessageBox.Show("系統正在安全寫入大庫快取中，請稍候再進行掃描！", "防撞鎖定", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var selectedNode = PlatformTreeView.SelectedItem as TreeViewItem;
            string nodeTag = selectedNode?.Tag?.ToString() ?? "";

            // 1. 確認選中的平台
            if (selectedNode == null || !nodeTag.StartsWith("PLAT_"))
            {
                MessageBox.Show("請先從左側樹狀圖選中一個你想掃描的具體平台！", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string currentPlatform = nodeTag.Replace("PLAT_", "");
            var targetPlatformConfig = _customPlatforms.Find(p => p.PlatformName.Equals(currentPlatform, StringComparison.OrdinalIgnoreCase));

            if (targetPlatformConfig == null || targetPlatformConfig.ScanDirectories.Count == 0)
            {
                MessageBox.Show("該平台尚未配置任何有效的掃描路徑，請先點擊「修改平台」設定資料夾。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 2. 檢查模擬器配置數量
            if (targetPlatformConfig.Emulators == null || targetPlatformConfig.Emulators.Count == 0)
            {
                MessageBox.Show("該平台目前沒有設定任何模擬器！請先至設定中心增加模擬器再進行掃描。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            await ExecuteRomScanAsync(targetPlatformConfig, currentPlatform);

            // ====================================================================
            // 🎯【終極狀態定錨】：掃描完美落幕！立刻發動維持搜尋模式刷新
            // ====================================================================
            RefreshListKeepSearchMode();
        }

        private void UpdatePlatformTreeView()
        {
            // ====================================================================
            // 🔒【TreeView 重建保護】
            //
            // UpdatePlatformTreeView() 會執行：
            //
            //     PlatformTreeView.Items.Clear()
            //
            // WPF 在 Clear() / 重新建立節點 / RestoreTreeViewSelectionByTag()
            // 過程中可能自動觸發 SelectedItemChanged。
            //
            // 這些都是「重建 TreeView 所產生的暫時事件」，
            // 不是使用者真的切換平台。
            //
            // 因此整個重建期間都暫停 PlatformTreeView_SelectedItemChanged。
            // ====================================================================
            _isRebuildingPlatformTreeView = true;

            try
            {
                // ====================================================================
                // 🔒【鋼鐵防線】：搜尋模式下就地刷洗
                // ====================================================================
                if (_isSearching && !string.IsNullOrEmpty(_currentSearchKeyword))
                {
                    int favoriteCount = _allScannedRoms.FindAll(r => r.IsFavorite).Count;
                    int allGamesCount = _allScannedRoms.Count(r => !r.IsGroupChild);

                    foreach (var rootItem in PlatformTreeView.Items)
                    {
                        if (rootItem is TreeViewItem rootNode && rootNode.Tag != null)
                        {
                            string tagStr = rootNode.Tag.ToString()!;

                            if (tagStr == "FAVORITE_GAMES" && rootNode.Header is StackPanel favStack)
                            {
                                var tb = favStack.Children.OfType<TextBlock>().FirstOrDefault();
                                if (tb != null)
                                    tb.Text = $"我的最愛 ({favoriteCount})";
                            }
                            else if (tagStr == "ALL_GAMES" && rootNode.Header is StackPanel allStack)
                            {
                                var tb = allStack.Children.OfType<TextBlock>().FirstOrDefault();
                                if (tb != null)
                                    tb.Text = $"全部遊戲 ({allGamesCount})";
                            }
                        }
                    }

                    return;
                }

                // ====================================================================
                // ⬇️ 普通重繪邏輯
                // ====================================================================
                string? savedSelectedTag =
                    (PlatformTreeView.SelectedItem as TreeViewItem)?.Tag?.ToString();

                // ====================================================================
                // 重要：
                // 這裡會觸發 TreeView 的 SelectedItemChanged，
                // 但現在 _isRebuildingPlatformTreeView == true，
                // 所以 PlatformTreeView_SelectedItemChanged() 會直接 return。
                // ====================================================================
                PlatformTreeView.Items.Clear();

                // ====================================================================
                // 1. 我的最愛
                // ====================================================================
                int normalFavoriteCount =
                    _allScannedRoms.FindAll(r => r.IsFavorite).Count;

                var favoriteNode =
                    CreateIconicTreeViewItem(
                        $"我的最愛 ({normalFavoriteCount})",
                        "FAVORITE_GAMES",
                        "UI/icons/44.ico");

                PlatformTreeView.Items.Add(favoriteNode);

                // ====================================================================
                // 2. 全部遊戲
                // ====================================================================
                int normalAllGamesCount =
                    _allScannedRoms.Count(r => !r.IsGroupChild);

                var allGamesNode =
                    CreateIconicTreeViewItem(
                        $"全部遊戲 ({normalAllGamesCount})",
                        "ALL_GAMES",
                        "UI/icons/All.ico");

                PlatformTreeView.Items.Add(allGamesNode);

                // ====================================================================
                // 3. 四大分類
                // ====================================================================
                var categories = new List<string>
        {
            "大型電玩",
            "家用主機",
            "掌上型主機",
            "個人電腦"
        };

                var categoryIcons = new Dictionary<string, string>
        {
            { "大型電玩", "UI/icons/arcade.ico" },
            { "家用主機", "UI/icons/console.ico" },
            { "掌上型主機", "UI/icons/handheld.ico" },
            { "個人電腦", "UI/icons/pc.ico" }
        };

                var safePlatforms =
                    _customPlatforms ?? new List<CustomPlatformConfig>();

                bool hasSoftlistContainer =
                    safePlatforms.Any(p =>
                        (p.Category ?? string.Empty)
                            .Equals("大型電玩", StringComparison.OrdinalIgnoreCase) &&
                        (p.PlatformName ?? string.Empty)
                            .Equals("Softlist", StringComparison.OrdinalIgnoreCase));

                foreach (var cat in categories)
                {
                    if (cat == "大型電玩")
                    {
                        var platsInCat = safePlatforms.FindAll(p =>
                        {
                            string name = p.PlatformName ?? string.Empty;
                            string category = p.Category ?? string.Empty;

                            if (!category.Equals(
                                    cat,
                                    StringComparison.OrdinalIgnoreCase))
                            {
                                return false;
                            }

                            if (hasSoftlistContainer)
                            {
                                return
                                    !name.Equals(
                                        "Softlist",
                                        StringComparison.OrdinalIgnoreCase) &&
                                    !name.EndsWith(
                                        "-SL",
                                        StringComparison.OrdinalIgnoreCase) &&
                                    !category.Equals(
                                        "SoftlistContainer",
                                        StringComparison.OrdinalIgnoreCase);
                            }
                            else
                            {
                                return !name.EndsWith(
                                    "-SL",
                                    StringComparison.OrdinalIgnoreCase);
                            }
                        });

                        var platNamesInCat =
                            platsInCat
                                .Select(p => p.PlatformName ?? string.Empty)
                                .ToList();

                        // 🎯【修正 1：大型電玩大類計數】
                        int regularCatCount =
                            _allScannedRoms.FindAll(rom =>
                                platNamesInCat.Any(name =>
                                    name.Equals(
                                        rom.Platform ?? string.Empty,
                                        StringComparison.OrdinalIgnoreCase)) &&
                                !rom.IsGroupChild)
                            .Count;

                        // 加上 Softlist 的總數
                        int softlistTotalCount =
                            _allScannedRoms.FindAll(rom =>
                                !rom.IsGroupChild &&
                                safePlatforms.Any(sp =>
                                    sp.PlatformName.Equals(
                                        rom.Platform,
                                        StringComparison.OrdinalIgnoreCase) &&
                                    sp.PlatformName.EndsWith(
                                        "-SL",
                                        StringComparison.OrdinalIgnoreCase)))
                            .Count;

                        int catGameCount =
                            regularCatCount + softlistTotalCount;

                        string catIcon =
                            categoryIcons.ContainsKey(cat)
                                ? categoryIcons[cat]
                                : "UI/icons/series.ico";

                        var catNode =
                            CreateIconicTreeViewItem(
                                $"{cat} ({catGameCount})",
                                $"CAT_{cat}",
                                catIcon);

                        catNode.IsExpanded = true;

                        var softlistContainerConfig =
                            safePlatforms.FirstOrDefault(p =>
                                (p.Category ?? string.Empty)
                                    .Equals(
                                        cat,
                                        StringComparison.OrdinalIgnoreCase) &&
                                (p.PlatformName ?? string.Empty)
                                    .Equals(
                                        "Softlist",
                                        StringComparison.OrdinalIgnoreCase));

                        string slIconName =
                            string.IsNullOrWhiteSpace(
                                softlistContainerConfig?.PlatformIcon)
                                ? "mess.ico"
                                : Path.GetFileName(
                                    softlistContainerConfig.PlatformIcon);

                        string localSlIconPath =
                            Path.Combine(
                                AppDomain.CurrentDomain.BaseDirectory,
                                "icons",
                                slIconName);

                        string slIconUri =
                            File.Exists(localSlIconPath)
                                ? new Uri(localSlIconPath).AbsoluteUri
                                : "UI/icons/mess.ico";

                        foreach (var plat in
                            platsInCat.OrderBy(
                                p => p.PlatformName ?? string.Empty,
                                StringComparer.OrdinalIgnoreCase))
                        {
                            int platGameCount =
                                _allScannedRoms.FindAll(r =>
                                    (r.Platform ?? string.Empty)
                                        .Equals(
                                            plat.PlatformName ?? string.Empty,
                                            StringComparison.OrdinalIgnoreCase) &&
                                    !r.IsGroupChild)
                                .Count;

                            string iconName =
                                string.IsNullOrWhiteSpace(plat.PlatformIcon)
                                    ? "series.ico"
                                    : Path.GetFileName(plat.PlatformIcon);

                            string localDiskPath =
                                Path.Combine(
                                    AppDomain.CurrentDomain.BaseDirectory,
                                    "icons",
                                    iconName);

                            string platIconPath =
                                File.Exists(localDiskPath)
                                    ? new Uri(localDiskPath).AbsoluteUri
                                    : "UI/icons/series.ico";

                            var platNode =
                                CreateIconicTreeViewItem(
                                    $"{plat.PlatformName} ({platGameCount})",
                                    $"PLAT_{plat.PlatformName}",
                                    platIconPath);

                            catNode.Items.Add(platNode);
                        }

                        // ==========================================================
                        // 🎯【條件式 Softlist 渲染與向上加總】
                        // ==========================================================
                        if (hasSoftlistContainer)
                        {
                            var softlistPlatforms =
                                safePlatforms.FindAll(p =>
                                    (p.PlatformName ?? string.Empty)
                                        .EndsWith(
                                            "-SL",
                                            StringComparison.OrdinalIgnoreCase));

                            var softlistMainNode =
                                CreateIconicTreeViewItem(
                                    $"Softlist ({softlistTotalCount})",
                                    "PLAT_Softlist",
                                    slIconUri);

                            softlistMainNode.IsExpanded = false;

                            var thirdLayerSoftlists =
                                softlistPlatforms
                                    .Where(p =>
                                        !p.PlatformName!.Contains(" - "))
                                    .ToList();

                            foreach (var softPlat in
                                thirdLayerSoftlists.OrderBy(
                                    p => p.PlatformName ?? string.Empty,
                                    StringComparer.OrdinalIgnoreCase))
                            {
                                string baseNameWithoutSl =
                                    softPlat.PlatformName!.Replace("-SL", "");

                                var childDevicePlatforms =
                                    softlistPlatforms.Where(p =>
                                        p.PlatformName!.StartsWith(
                                            baseNameWithoutSl + " - ",
                                            StringComparison.OrdinalIgnoreCase))
                                    .ToList();

                                bool hasChildren =
                                    childDevicePlatforms.Count > 0;

                                int subPlatGameCount = 0;

                                if (!hasChildren)
                                {
                                    subPlatGameCount =
                                        _allScannedRoms.FindAll(r =>
                                            (r.Platform ?? string.Empty)
                                                .Equals(
                                                    softPlat.PlatformName ??
                                                        string.Empty,
                                                    StringComparison.OrdinalIgnoreCase) &&
                                            !r.IsGroupChild)
                                        .Count;
                                }
                                else
                                {
                                    // 🎯【修正 2：第三層 Softlist 計數】
                                    subPlatGameCount =
                                        _allScannedRoms.FindAll(r =>
                                            childDevicePlatforms.Any(dev =>
                                                (r.Platform ?? string.Empty)
                                                    .Equals(
                                                        dev.PlatformName ??
                                                            string.Empty,
                                                        StringComparison.OrdinalIgnoreCase)) &&
                                            !r.IsGroupChild)
                                        .Count;
                                }

                                string iconName =
                                    string.IsNullOrWhiteSpace(
                                        softPlat.PlatformIcon)
                                        ? "series.ico"
                                        : Path.GetFileName(
                                            softPlat.PlatformIcon);

                                string localDiskPath =
                                    Path.Combine(
                                        AppDomain.CurrentDomain.BaseDirectory,
                                        "icons",
                                        iconName);

                                string subIconPath =
                                    File.Exists(localDiskPath)
                                        ? new Uri(localDiskPath).AbsoluteUri
                                        : "UI/icons/series.ico";

                                // 顯示時去掉 -SL
                                var platNode =
                                    CreateIconicTreeViewItem(
                                        $"{baseNameWithoutSl} ({subPlatGameCount})",
                                        $"PLAT_{softPlat.PlatformName}",
                                        subIconPath);

                                foreach (var devicePlat in
                                    childDevicePlatforms.OrderBy(
                                        p => p.PlatformName ?? string.Empty,
                                        StringComparer.OrdinalIgnoreCase))
                                {
                                    int deviceGameCount =
                                        _allScannedRoms.FindAll(r =>
                                            (r.Platform ?? string.Empty)
                                                .Equals(
                                                    devicePlat.PlatformName ??
                                                        string.Empty,
                                                    StringComparison.OrdinalIgnoreCase) &&
                                            !r.IsGroupChild)
                                        .Count;

                                    string devIconName =
                                        string.IsNullOrWhiteSpace(
                                            devicePlat.PlatformIcon)
                                            ? "series.ico"
                                            : Path.GetFileName(
                                                devicePlat.PlatformIcon);

                                    string devLocalPath =
                                        Path.Combine(
                                            AppDomain.CurrentDomain.BaseDirectory,
                                            "icons",
                                            devIconName);

                                    string devIconPath =
                                        File.Exists(devLocalPath)
                                            ? new Uri(devLocalPath).AbsoluteUri
                                            : "UI/icons/series.ico";

                                    string fullDevName =
                                        devicePlat.PlatformName ?? "";

                                    string devDisplayName =
                                        fullDevName;

                                    int lastDashIndex =
                                        fullDevName.LastIndexOf(" - ");

                                    if (lastDashIndex >= 0)
                                    {
                                        devDisplayName =
                                            fullDevName
                                                .Substring(lastDashIndex + 3)
                                                .Replace("-SL", "");
                                    }

                                    // 第四層裝置平台顯示乾淨名稱
                                    var devNode =
                                        CreateIconicTreeViewItem(
                                            $"{devDisplayName} ({deviceGameCount})",
                                            $"PLAT_{devicePlat.PlatformName}",
                                            devIconPath);

                                    platNode.Items.Add(devNode);
                                }

                                softlistMainNode.Items.Add(platNode);
                            }

                            catNode.Items.Add(softlistMainNode);
                        }

                        PlatformTreeView.Items.Add(catNode);
                    }
                    else
                    {
                        var platsInCat =
                            safePlatforms.FindAll(p =>
                                (p.Category ?? string.Empty)
                                    .Equals(
                                        cat,
                                        StringComparison.OrdinalIgnoreCase));

                        var platNamesInCat =
                            platsInCat
                                .Select(p => p.PlatformName ?? string.Empty)
                                .ToList();

                        int catGameCount =
                            _allScannedRoms.FindAll(rom =>
                                platNamesInCat.Any(name =>
                                    name.Equals(
                                        rom.Platform ?? string.Empty,
                                        StringComparison.OrdinalIgnoreCase)) &&
                                !rom.IsGroupChild)
                            .Count;

                        string catIcon =
                            categoryIcons.ContainsKey(cat)
                                ? categoryIcons[cat]
                                : "UI/icons/series.ico";

                        var catNode =
                            CreateIconicTreeViewItem(
                                $"{cat} ({catGameCount})",
                                $"CAT_{cat}",
                                catIcon);

                        catNode.IsExpanded = true;

                        foreach (var plat in
                            platsInCat.OrderBy(
                                p => p.PlatformName ?? string.Empty,
                                StringComparer.OrdinalIgnoreCase))
                        {
                            int platGameCount =
                                _allScannedRoms.FindAll(r =>
                                    (r.Platform ?? string.Empty)
                                        .Equals(
                                            plat.PlatformName ?? string.Empty,
                                            StringComparison.OrdinalIgnoreCase) &&
                                    !r.IsGroupChild)
                                .Count;

                            string iconName =
                                string.IsNullOrWhiteSpace(plat.PlatformIcon)
                                    ? "series.ico"
                                    : Path.GetFileName(plat.PlatformIcon);

                            string localDiskPath =
                                Path.Combine(
                                    AppDomain.CurrentDomain.BaseDirectory,
                                    "icons",
                                    iconName);

                            string platIconPath =
                                File.Exists(localDiskPath)
                                    ? new Uri(localDiskPath).AbsoluteUri
                                    : "UI/icons/series.ico";

                            var platNode =
                                CreateIconicTreeViewItem(
                                    $"{plat.PlatformName} ({platGameCount})",
                                    $"PLAT_{plat.PlatformName}",
                                    platIconPath);

                            catNode.Items.Add(platNode);
                        }

                        PlatformTreeView.Items.Add(catNode);
                    }
                }

                // ====================================================================
                // 4. 經典系列
                // ====================================================================
                var mainSeriesNode =
                    CreateIconicTreeViewItem(
                        "經典系列",
                        "MAIN_SERIES",
                        "UI/icons/series.ico");

                mainSeriesNode.IsExpanded = true;

                // =========================================================
                // 📚 經典系列根節點右鍵選單
                // =========================================================

                var seriesContextMenu = new ContextMenu();

                var addSeriesMenuItem = new MenuItem
                {
                    Header = "➕ 新增經典系列"
                };

                // 直接連動既有的 BtnAddSeries_Click
                addSeriesMenuItem.Click += BtnAddSeries_Click;

                seriesContextMenu.Items.Add(addSeriesMenuItem);

                mainSeriesNode.ContextMenu = seriesContextMenu;

                foreach (var series in
            _customSeries.OrderBy(
                s => s.SeriesName,
                StringComparer.OrdinalIgnoreCase))
                {
                    int seriesGameCount =
                        _allScannedRoms.Count(r =>
                            !string.IsNullOrEmpty(r.Series) &&
                            r.Series.Equals(
                                series.SeriesName,
                                StringComparison.OrdinalIgnoreCase));

                    string localDiskPath =
                        Path.Combine(
                            AppDomain.CurrentDomain.BaseDirectory,
                            series.SeriesIcon);

                    string seriesIconPath =
                        File.Exists(localDiskPath)
                            ? new Uri(localDiskPath).AbsoluteUri
                            : "UI/icons/series.ico";

                    var subSeriesNode =
                        CreateIconicTreeViewItem(
                            $"{series.SeriesName} ({seriesGameCount})",
                            $"SERIES_{series.SeriesName}",
                            seriesIconPath);

                    mainSeriesNode.Items.Add(subSeriesNode);
                }

                PlatformTreeView.Items.Add(mainSeriesNode);

                // ====================================================================
                // 5. 如果沒有 Softlist Container，移除相關虛擬節點
                // ====================================================================
                if (!hasSoftlistContainer)
                {
                    for (int i = PlatformTreeView.Items.Count - 1; i >= 0; i--)
                    {
                        if (PlatformTreeView.Items[i] is TreeViewItem tvItem)
                        {
                            string tagStr =
                                tvItem.Tag?.ToString() ?? "";

                            string headerStr =
                                tvItem.Header?.ToString() ?? "";

                            if (tagStr == "MAIN_SOFTLIST" ||
                                tagStr == "PLAT_Softlist" ||
                                tagStr.Equals(
                                    "Softlist",
                                    StringComparison.OrdinalIgnoreCase) ||
                                headerStr.Contains("Softlist"))
                            {
                                PlatformTreeView.Items.RemoveAt(i);
                            }
                        }
                    }
                }

                // ====================================================================
                // 6. 恢復原本 TreeView 的選取節點
                //
                // 這裡也可能觸發 SelectedItemChanged。
                // 但目前仍然處於：
                //
                //     _isRebuildingPlatformTreeView == true
                //
                // 所以事件會被安全忽略。
                // ====================================================================
                if (!string.IsNullOrEmpty(savedSelectedTag))
                {
                    RestoreTreeViewSelectionByTag(
                        PlatformTreeView.Items,
                        savedSelectedTag);
                }
            }
            finally
            {
                // ====================================================================
                // 🔓 TreeView 重建完成
                //
                // 從這裡開始，真正的使用者 TreeView 點擊才恢復正常處理。
                // ====================================================================
                _isRebuildingPlatformTreeView = false;

                //Debug.WriteLine(
                //   "🔓 UpdatePlatformTreeView 完成，解除 TreeView 重建鎖定");
            }
        }
        private TreeViewItem CreateIconicTreeViewItem(string headerText, string tagValue, string iconRelativePath)
        {
            var item = new TreeViewItem { Tag = tagValue };
            var stack = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };

            try
            {
                var img = new System.Windows.Controls.Image
                {
                    Width = 24,
                    Height = 24,
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };

                if (iconRelativePath.StartsWith("file://", StringComparison.OrdinalIgnoreCase) ||
                    iconRelativePath.Contains(":") ||
                    System.IO.Path.IsPathRooted(iconRelativePath))
                {
                    var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new Uri(iconRelativePath);
                    bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    img.Source = bitmap;
                }
                else
                {
                    img.Source = new System.Windows.Media.Imaging.BitmapImage(new Uri($"pack://application:,,,/{iconRelativePath}"));
                }

                stack.Children.Add(img);
            }
            catch { /* 圖片加載失敗時直接略過 */ }

            var textBlock = new TextBlock
            {
                Text = headerText,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12
            };
            stack.Children.Add(textBlock);

            item.Header = stack;

            // ==========================================
            // 🎯【右鍵選單配置】：根據 Tag 類型動態繫結對應功能
            // ==========================================
            ContextMenu menu = new ContextMenu();
            bool hasMenu = false;

            // 1. 大類節點：「大型電玩」、「家用主機」、「掌上型主機」、「個人電腦」
            if (tagValue.StartsWith("CAT_"))
            {
                string catName = tagValue.Replace("CAT_", "");
                if (catName == "家用主機" || catName == "掌上型主機" || catName == "個人電腦" || catName == "大型電玩")
                {
                    var mnuAdd = new MenuItem { Header = "➕ 新增平台" };
                    mnuAdd.Click += (s, e) =>
                    {
                        item.IsSelected = true;
                        BtnAddPlatform_Click(s, e);
                    };
                    menu.Items.Add(mnuAdd);
                    hasMenu = true;
                }
            }
            // 2. Softlist 第二層容器 ("PLAT_Softlist") 與 第三層 (-SL 平台)
            else if (tagValue.Equals("PLAT_Softlist", StringComparison.OrdinalIgnoreCase) ||
                     (tagValue.StartsWith("PLAT_") && tagValue.EndsWith("-SL", StringComparison.OrdinalIgnoreCase) && !tagValue.Contains(" - ")))
            {
                var mnuAdd = new MenuItem { Header = "➕ 新增平台" };
                mnuAdd.Click += (s, e) =>
                {
                    item.IsSelected = true;
                    BtnAddPlatform_Click(s, e);
                };
                menu.Items.Add(mnuAdd);

                var mnuEdit = new MenuItem { Header = "✏️ 修改平台" };
                mnuEdit.Click += (s, e) =>
                {
                    item.IsSelected = true;
                    BtnEditPlatform_Click(s, e);
                };
                menu.Items.Add(mnuEdit);

                hasMenu = true;
            }
            // 3. 一般具體平台與第四層裝置平台（排除 Softlist 第二/三層）
            else if (tagValue.StartsWith("PLAT_") && !tagValue.Equals("PLAT_Softlist", StringComparison.OrdinalIgnoreCase))
            {
                var mnuEdit = new MenuItem { Header = "✏️ 修改平台" };
                mnuEdit.Click += (s, e) =>
                {
                    item.IsSelected = true;
                    BtnEditPlatform_Click(s, e);
                };
                menu.Items.Add(mnuEdit);

                var mnuEmu = new MenuItem { Header = "🎮 設定模擬器" };
                mnuEmu.Click += (s, e) =>
                {
                    item.IsSelected = true;
                    BtnSettings_Click(s, e);
                };
                menu.Items.Add(mnuEmu);

                // 🎯【新增】如果是 Arcade 平台，額外加入「分析 MAME.XML」
                if (tagValue.Equals("PLAT_Arcade", StringComparison.OrdinalIgnoreCase) ||
                    (item.Header?.ToString()?.Contains("Arcade") == true))
                {
                    var mnuMame = new MenuItem { Header = "🔎 分析 MAME.XML" };
                    mnuMame.Click += (s, e) =>
                    {
                        item.IsSelected = true;
                        BtnOpenMameParser_Click(s, e);
                    };
                    menu.Items.Add(mnuMame);

                    var mnuScan = new MenuItem { Header = "🔎 掃描 ROM" };
                    mnuScan.Click += (s, e) =>
                    {
                        item.IsSelected = true;
                        BtnScan_Click(s, e);
                    };
                    menu.Items.Add(mnuScan);
                }
                else if (!tagValue.EndsWith("-SL", StringComparison.OrdinalIgnoreCase) && !tagValue.Contains(" - "))
                {
                    var mnuScan = new MenuItem { Header = "🔎 掃描 ROM" };
                    mnuScan.Click += (s, e) =>
                    {
                        item.IsSelected = true;
                        BtnScan_Click(s, e);
                    };
                    menu.Items.Add(mnuScan);

                    // 🎯【新增】一般平台加入「匯入舊版 INI」
                    var mnuIni = new MenuItem { Header = "📥 匯入舊版 INI" };
                    mnuIni.Click += (s, e) =>
                    {
                        item.IsSelected = true;
                        BtnImportIni_Click(s, e);
                    };
                    menu.Items.Add(mnuIni);
                }
                else
                {
                    var mnuScan = new MenuItem { Header = "🔎 掃描 ROM" };
                    mnuScan.Click += (s, e) =>
                    {
                        item.IsSelected = true;
                        BtnScan_Click(s, e);
                    };
                    menu.Items.Add(mnuScan);
                }
                var mnuImageSettings = new MenuItem { Header = "⚙️ 設定圖檔位置" };
                mnuImageSettings.Click += (s, e) =>
                {
                    item.IsSelected = true;
                    BtnImageSettings_Click(s, e);
                };
                menu.Items.Add(mnuImageSettings);

                var mnuClearList = new MenuItem { Header = "🗑️ 清空列表" };
                mnuClearList.Click += (s, e) =>
                {
                    item.IsSelected = true;
                    BtnClearList_Click(s, e);
                };
                menu.Items.Add(mnuClearList);

                var mnuBatchSearchAlias = new MenuItem { Header = "🔍 批次搜尋平台遊戲別名/譯名" };
                mnuBatchSearchAlias.Click += (s, e) =>
                {
                    item.IsSelected = true;
                    MenuBatchSearchPlatformAlias_Click(s, e);
                };
                menu.Items.Add(mnuBatchSearchAlias);

                hasMenu = true;
            }
            // 4. 「經典系列」裡面的子系列
            else if (tagValue.StartsWith("SERIES_"))
            {
                var mnuEditSeries = new MenuItem { Header = "✏️ 修改系列" };
                mnuEditSeries.Click += (s, e) =>
                {
                    item.IsSelected = true;
                    BtnEditSeries_Click(s, e);
                };
                menu.Items.Add(mnuEditSeries);

                hasMenu = true;
            }

            if (hasMenu)
            {
                item.ContextMenu = menu;
            }

            return item;
        }
        private bool RestoreTreeViewSelectionByTag(ItemCollection items, string targetTag)
        {
            if (items == null ||
                string.IsNullOrWhiteSpace(targetTag))
            {
                return false;
            }


            // =========================================================
            // 遞迴搜尋 TreeView
            //
            // ⭐ 重要：
            // 即使父 TreeViewItem 目前 IsExpanded = false，
            // Items 裡面的子節點仍然可能已經存在。
            //
            // 所以搜尋時「不要因為父節點收合就停止」。
            //
            // 找到目標後，再把從根節點到目標的父節點展開。
            // =========================================================

            bool SearchItems(
                ItemCollection currentItems,
                List<TreeViewItem> ancestors)
            {
                foreach (TreeViewItem item in currentItems)
                {
                    string itemTag =
                        item.Tag?.ToString() ?? string.Empty;


                    // =====================================================
                    // 1. 找到目標
                    // =====================================================

                    if (string.Equals(
                            itemTag,
                            targetTag,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        // -------------------------------------------------
                        // 找到目標之前經過的所有父節點
                        // -------------------------------------------------

                        foreach (TreeViewItem parent in ancestors)
                        {
                            parent.IsExpanded = true;
                        }


                        // -------------------------------------------------
                        // 目標本身不需要展開
                        // 只需要選取
                        // -------------------------------------------------

                        item.IsSelected = true;

                        item.Focus();

                        return true;
                    }


                    // =====================================================
                    // 2. 繼續搜尋子節點
                    //
                    // ⭐ 注意：
                    // 這裡故意「不管 item.IsExpanded」
                    //
                    // 因為我們現在就是要找：
                    //
                    // Softlist
                    //   └─ NES-SL
                    //       └─ nes-SL
                    //
                    // 即使 Softlist = false，
                    // 子節點仍然可能存在於 Items。
                    // =====================================================

                    if (item.Items.Count > 0)
                    {
                        ancestors.Add(item);

                        if (SearchItems(
                                item.Items,
                                ancestors))
                        {
                            return true;
                        }

                        ancestors.RemoveAt(
                            ancestors.Count - 1);
                    }
                }

                return false;
            }


            // =========================================================
            // 開始搜尋
            // =========================================================

            bool found =
                SearchItems(
                    items,
                    new List<TreeViewItem>());


            // =========================================================
            // 如果找到：
            //
            // TreeView 現在已經重新建立完成，
            // 讓 UI 有機會更新展開狀態後再滾動到選取項目。
            // =========================================================

            if (found)
            {
                Dispatcher.BeginInvoke(
                    new Action(() =>
                    {
                        if (PlatformTreeView?.SelectedItem
                            is TreeViewItem selectedItem)
                        {
                            selectedItem.BringIntoView();
                        }
                    }),
                    DispatcherPriority.Loaded);
            }


            return found;
        }

        private void PlatformTreeView_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            // =========================================================
            // 🔒 PlatformTreeView 正在重建時，
            // 忽略 WPF 自動產生的暫時性 SelectedItemChanged 事件
            // =========================================================

            if (_isRebuildingPlatformTreeView)
            {
                return;
            }

            // ROM 掃描期間禁止切換平台。
            // SelectedItemChanged 發生後才會進入這裡，所以恢復原平台。
            if (_isScanningRoms &&
                !_isRestoringScanLockedPlatformSelection)
            {
                string blockedTag =
                    (e.NewValue as TreeViewItem)?.Tag?.ToString()
                    ?? string.Empty;

                if (blockedTag.StartsWith(
                        "PLAT_",
                        StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show(
                        "目前正在掃描 ROM，尤其是 MAME 掃描可能需要較長時間。" +
                        "請等待掃描完成後，再切換平台。",
                        "掃描進行中",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);

                    if (!string.IsNullOrWhiteSpace(_scanLockedPlatformTag))
                    {
                        try
                        {
                            _isRestoringScanLockedPlatformSelection = true;
                            SelectTreeViewItemByTag(
                                PlatformTreeView.Items,
                                _scanLockedPlatformTag);
                        }
                        finally
                        {
                            _isRestoringScanLockedPlatformSelection = false;
                        }
                    }

                    return;
                }
            }


            // =========================================================
            // 🔒 系統正在寫入資料
            // =========================================================

            if (_isSavingToDisk)
            {
                TxtStatus.Text =
                    "⚠️ 系統正安全寫入快取檔案中，請稍候再進行平台切換！";

                return;
            }


            // =========================================================
            // 取得目前真正選取的 TreeViewItem
            // =========================================================

            if (PlatformTreeView.SelectedItem
                is not TreeViewItem selectedNode)
            {
                return;
            }


            // =========================================================
            // 取得目前平台 Tag
            //
            // 例如：
            //
            // PLAT_Nintendo Entertainment System-SL
            // PLAT_Nintendo Entertainment System - nes-SL
            //
            // Softlist 平台的 Tag 以 "-SL" 結尾。
            // =========================================================

            string tagStr =
                selectedNode.Tag?.ToString()
                ?? string.Empty;


            // =========================================================
            // ⭐ 判斷目前是否為 Softlist 平台
            // =========================================================

            bool isSoftlistPlatform =
                tagStr.EndsWith(
                    "-SL",
                    StringComparison.OrdinalIgnoreCase);


            // =========================================================
            // ⭐ 如果目前選擇「不是 Softlist 平台」
            //
            // 就把 Softlist 主節點收合。
            //
            // 這樣：
            //
            // Softlist 第四層平台
            //     → 保持展開
            //
            // 一般平台
            //     → Softlist 自動收合
            //
            // =========================================================

            if (!isSoftlistPlatform)
            {
                CollapseSoftlistTreeNodes(
                    PlatformTreeView.Items);
            }


            // =========================================================
            // 原本的搜尋狀態處理
            // =========================================================

            _isSearching = false;


            if (TxtSearchKey != null &&
                !string.IsNullOrEmpty(TxtSearchKey.Text))
            {
                TxtSearchKey.Text = "";
            }


            // =========================================================
            // 初始化期間不進行清單刷新
            // =========================================================

            if (_isInitializing)
            {
                return;
            }


            // =========================================================
            // 更新目前遊戲清單
            // =========================================================

            RefreshCurrentListCore(false);
        }
        private void CollapseSoftlistTreeNodes(ItemCollection items)
        {
            foreach (TreeViewItem item in items)
            {
                string tag =
                    item.Tag?.ToString() ?? string.Empty;

                bool isSoftlist =
                    tag.Equals(
                        "MAIN_SOFTLIST",
                        StringComparison.OrdinalIgnoreCase)
                    ||
                    tag.Equals(
                        "PLAT_Softlist",
                        StringComparison.OrdinalIgnoreCase)
                    ||
                    tag.Equals(
                        "Softlist",
                        StringComparison.OrdinalIgnoreCase);

                if (isSoftlist)
                {
                    item.IsExpanded = false;
                    continue;
                }

                if (item.Items.Count > 0)
                {
                    CollapseSoftlistTreeNodes(
                        item.Items);
                }
            }
        }
        private void RefreshCurrentListCore(bool preserveSelection)
        {
            if (PlatformTreeView == null)
                return;

            if (PlatformTreeView.SelectedItem is not TreeViewItem selectedNode ||
                selectedNode.Tag == null)
            {
                return;
            }

            string tagStr = selectedNode.Tag.ToString()!;

            List<GameRom>? filteredScope = null;
            string statusText = "";

            var safePlatforms = _customPlatforms ?? new List<CustomPlatformConfig>();

            // 🌟 判斷是否為「我的最愛」或「系列」平鋪檢視
            bool isFlatView =
                tagStr == "FAVORITE_GAMES" ||
                tagStr.StartsWith("SERIES_");

            // ====================================================================
            // 1. 經典系列根目錄
            // ====================================================================
            if (tagStr == "MAIN_SERIES")
            {
                filteredScope = new List<GameRom>();

                statusText =
                    "當前檢視：經典系列根目錄（請點擊下方展開並選擇具體的子系列）。";
            }

            // ====================================================================
            // 2. 經典系列
            // ====================================================================
            else if (tagStr.StartsWith("SERIES_"))
            {
                string pureSeriesName = tagStr.Replace("SERIES_", "");

                filteredScope = _allScannedRoms.FindAll(r =>
                    !string.IsNullOrEmpty(r.Series) &&
                    r.Series.Equals(
                        pureSeriesName,
                        StringComparison.OrdinalIgnoreCase));

                var fullScope = filteredScope;

                statusText =
                    $"已載入經典系列 【{pureSeriesName}】 的遊戲，共 " +
                    $"{filteredScope.Count} 款遊戲 " +
                    $"({GetFileCountForScope(fullScope)}個遊戲檔案)。";
            }

            // ====================================================================
            // 3. 我的最愛
            // ====================================================================
            else if (tagStr == "FAVORITE_GAMES")
            {
                filteredScope =
                    _allScannedRoms.FindAll(r => r.IsFavorite);

                var fullScope = filteredScope;

                statusText =
                    $"★ 目前已載入「我的最愛」歷史遊戲，共 " +
                    $"{filteredScope.Count} 款遊戲 " +
                    $"({GetFileCountForScope(fullScope)}個遊戲檔案)。";
            }

            // ====================================================================
            // 4. 全部遊戲
            // ====================================================================
            else if (tagStr == "ALL_GAMES")
            {
                filteredScope =
                    _allScannedRoms.FindAll(r =>
                        !r.IsGroupChild || r.IsVisibleOnList);

                statusText =
                    $"當前檢視：全部遊戲，總共載入 " +
                    $"{filteredScope.Count} 款遊戲 " +
                    $"({GetFileCountForScope(_allScannedRoms)}個遊戲檔案)。";
            }

            // ====================================================================
            // 5. 分類
            // ====================================================================
            else if (tagStr.StartsWith("CAT_"))
            {
                string currentCategory =
                    tagStr.Replace("CAT_", "");

                var platsInCat =
                    safePlatforms
                        .FindAll(p =>
                            p.Category.Equals(
                                currentCategory,
                                StringComparison.OrdinalIgnoreCase) &&
                            !p.PlatformName.EndsWith(
                                "-SL",
                                StringComparison.OrdinalIgnoreCase))
                        .Select(p => p.PlatformName)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);

                bool isArcadeCategory =
                    currentCategory.Equals(
                        "大型電玩",
                        StringComparison.OrdinalIgnoreCase);

                if (isArcadeCategory)
                {
                    var slPlats =
                        safePlatforms
                            .Where(p =>
                                (p.PlatformName ?? string.Empty)
                                    .EndsWith(
                                        "-SL",
                                        StringComparison.OrdinalIgnoreCase))
                            .Select(p => p.PlatformName);

                    foreach (var sl in slPlats)
                    {
                        platsInCat.Add(sl);
                    }
                }

                filteredScope =
                    _allScannedRoms.FindAll(rom =>
                    {
                        if (!platsInCat.Contains(rom.Platform))
                            return false;

                        if (!isArcadeCategory &&
                            (rom.Platform.EndsWith(
                                "-SL",
                                StringComparison.OrdinalIgnoreCase) ||
                             rom.Platform.Contains(" - ")))
                        {
                            return false;
                        }

                        return !rom.IsGroupChild ||
                               rom.IsVisibleOnList;
                    });

                var fullScope =
                    _allScannedRoms.FindAll(rom =>
                    {
                        if (!platsInCat.Contains(rom.Platform))
                            return false;

                        if (!isArcadeCategory &&
                            (rom.Platform.EndsWith(
                                "-SL",
                                StringComparison.OrdinalIgnoreCase) ||
                             rom.Platform.Contains(" - ")))
                        {
                            return false;
                        }

                        return true;
                    });

                statusText =
                    $"當前檢視大類：【{currentCategory}】，旗下總共包含 " +
                    $"{filteredScope.Count} 款遊戲 " +
                    $"({GetFileCountForScope(fullScope)}個遊戲檔案)。";
            }

            // ====================================================================
            // 6. 平台
            // ====================================================================
            else if (tagStr.StartsWith("PLAT_"))
            {
                string currentPlatform =
                    tagStr.Replace("PLAT_", "");

                // ----------------------------------------------------------------
                // Softlist 總節點
                // ----------------------------------------------------------------
                if (currentPlatform.Equals(
                    "Softlist",
                    StringComparison.OrdinalIgnoreCase))
                {
                    var softlistPlatNames =
                        safePlatforms
                            .Where(p =>
                                (p.PlatformName ?? string.Empty)
                                    .EndsWith(
                                        "-SL",
                                        StringComparison.OrdinalIgnoreCase))
                            .Select(p => p.PlatformName)
                            .ToHashSet(StringComparer.OrdinalIgnoreCase);

                    filteredScope =
                        _allScannedRoms.FindAll(rom =>
                            softlistPlatNames.Contains(rom.Platform) &&
                            (!rom.IsGroupChild ||
                             rom.IsVisibleOnList));

                    statusText =
                        $"已載入全部 Softlist 平台遊戲，共 " +
                        $"{filteredScope.Count} 款遊戲。";
                }
                else
                {
                    string baseNameWithoutSl =
                        currentPlatform.Replace("-SL", "");

                    var childDevicePlatforms =
                        safePlatforms
                            .Where(p =>
                                (p.PlatformName ?? string.Empty)
                                    .StartsWith(
                                        baseNameWithoutSl + " - ",
                                        StringComparison.OrdinalIgnoreCase))
                            .Select(p => p.PlatformName)
                            .ToHashSet(StringComparer.OrdinalIgnoreCase);

                    bool isActuallySoftlistParent =
                        currentPlatform.EndsWith(
                            "-SL",
                            StringComparison.OrdinalIgnoreCase);

                    // ----------------------------------------------------------------
                    // Softlist 父平台
                    // ----------------------------------------------------------------
                    if (isActuallySoftlistParent &&
                        childDevicePlatforms.Count > 0)
                    {
                        childDevicePlatforms.Add(currentPlatform);

                        filteredScope =
                            _allScannedRoms.FindAll(rom =>
                                childDevicePlatforms.Contains(rom.Platform) &&
                                (!rom.IsGroupChild ||
                                 rom.IsVisibleOnList));

                        statusText =
                            $"已載入 Softlist 平台 【{baseNameWithoutSl}】 " +
                            $"及其所有裝置遊戲，共 " +
                            $"{filteredScope.Count} 款遊戲。";
                    }
                    else
                    {
                        filteredScope =
                            _allScannedRoms.FindAll(rom =>
                                rom.Platform.Equals(
                                    currentPlatform,
                                    StringComparison.OrdinalIgnoreCase) &&
                                (!rom.IsGroupChild ||
                                 rom.IsVisibleOnList));

                        var fullScope =
                            _allScannedRoms.FindAll(r =>
                                r.Platform.Equals(
                                    currentPlatform,
                                    StringComparison.OrdinalIgnoreCase));

                        string displayName =
                            currentPlatform.Replace("-SL", "");

                        statusText =
                            $"已載入平台 【{displayName}】 的遊戲，共 " +
                            $"{filteredScope.Count} 款遊戲 " +
                            $"({GetFileCountForScope(fullScope)}個遊戲檔案)。";
                    }
                }
            }

            // ====================================================================
            // 7. MAIN_SOFTLIST
            // ====================================================================
            else if (tagStr == "MAIN_SOFTLIST")
            {
                var softPlatNames =
                    safePlatforms
                        .Where(p =>
                            p.PlatformName.EndsWith(
                                "-SL",
                                StringComparison.OrdinalIgnoreCase))
                        .Select(p => p.PlatformName)
                        .ToList();

                filteredScope =
                    _allScannedRoms.FindAll(r =>
                        softPlatNames.Contains(r.Platform) &&
                        (!r.IsGroupChild ||
                         r.IsVisibleOnList));

                statusText =
                    $"當前檢視：所有 Softlist 平台遊戲，共 " +
                    $"{filteredScope.Count} 款遊戲。";
            }

            // ====================================================================
            // 沒有找到有效範圍
            // ====================================================================
            if (filteredScope == null)
                return;

            // ====================================================================
            // 8. 檢查 ROM 檔案 + 顯示縮排
            // ====================================================================
            foreach (var rom in filteredScope)
            {
                if (string.IsNullOrWhiteSpace(rom.RomPath) ||
                    !System.IO.File.Exists(rom.RomPath))
                {
                    rom.IsFileMissing = true;
                }
                else
                {
                    rom.IsFileMissing = false;
                }

                if (isFlatView)
                {
                    rom.ForceShowChildIcon = true;
                    rom.DisplayMargin = "0";
                }
                else
                {
                    rom.ForceShowChildIcon = true;

                    if (rom.IsGroupChild)
                    {
                        rom.DisplayMargin = "24,0,0,0";
                    }
                    else
                    {
                        rom.DisplayMargin = "0";
                    }
                }
            }

            // ====================================================================
            // 9. 排序：傳統 / 卡片模式共用同一套 WPF CollectionView 排序規則
            //    這樣中文字、英文字、數字的排列順序會完全一致。
            // ====================================================================
            filteredScope = ApplyActiveSort(filteredScope);

            // ====================================================================
            // 10. 根據目前模式更新清單
            // ====================================================================
            if (_isModernCardView)
            {
                // =========================================================
                // ⭐ 清除搜尋後不要無條件回到第 1 頁。
                //
                // ExecuteActualRefresh() 會重新建立 filteredScope，
                // 而 TxtSearchKey_TextChanged() 已經在清除搜尋前保存
                // _pendingSearchClearSelection。
                //
                // 這裡才是「真正決定卡片第一次顯示哪一頁」的地方。
                // 必須在 LoadPagedGamesAsync() 之前依照目標遊戲重新計算
                // _currentPage，否則即使後面的 RestoreCardSelection()
                // 找到了正確遊戲，畫面仍然只會停留在第 1 頁。
                // =========================================================
                GameRom? pendingCardTarget = null;

                if (_pendingSearchClearSelection != null)
                {
                    var state = _pendingSearchClearSelection;

                    pendingCardTarget = filteredScope.FirstOrDefault(r =>
                        string.Equals(
                            r.RomPath ?? string.Empty,
                            state.RomPath ?? string.Empty,
                            StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(
                            r.MameName ?? string.Empty,
                            state.MameName ?? string.Empty,
                            StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(
                            r.Platform ?? string.Empty,
                            state.Platform ?? string.Empty,
                            StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(
                            r.GroupId ?? string.Empty,
                            state.GroupId ?? string.Empty,
                            StringComparison.OrdinalIgnoreCase) &&
                        r.IsGroupParent == state.IsGroupParent &&
                        r.IsGroupChild == state.IsGroupChild);
                }

                if (pendingCardTarget == null && _selectedGame != null)
                {
                    pendingCardTarget = filteredScope.FirstOrDefault(r =>
                        ReferenceEquals(r, _selectedGame));
                }

                if (pendingCardTarget != null)
                {
                    int targetIndex = filteredScope.IndexOf(pendingCardTarget);

                    _currentPage = targetIndex >= 0
                        ? (targetIndex / Math.Max(1, _pageSize)) + 1
                        : 1;

                    _selectedGame = pendingCardTarget;
                }
                else
                {
                    _currentPage = 1;
                }

                UpdateCardImageTypesDropdown(filteredScope);

                // ⭐ F5 還原期間，不要在這裡提前載入 Modern 卡片。
                // Window_Loaded 最後會依照 savedImageType
                // 執行正確的 LoadPagedGamesAsync(..., savedImageType)。
                if (!_isRestoringState)
                {
                    _ = LoadPagedGamesAsync(filteredScope);
                }
            }
            else
            {
                var view =
                    new System.Windows.Data.ListCollectionView(filteredScope);

                string sortPath = GetActiveSortPath();
                view.SortDescriptions.Clear();
                view.SortDescriptions.Add(
                    new System.ComponentModel.SortDescription(
                        sortPath,
                        _activeSortDirection));

                // 非「遊戲名稱」排序時，第二順位固定使用「遊戲名稱」
                // 作為穩定的次排序，讓傳統 / 卡片模式的順序完全一致。
                if (!string.Equals(_activeSortPropertyName, "SortWeight", StringComparison.OrdinalIgnoreCase))
                {
                    view.SortDescriptions.Add(
                        new System.ComponentModel.SortDescription(
                            "SortWeight",
                            System.ComponentModel.ListSortDirection.Ascending));
                }

                RomDataGrid.ItemsSource = null;
                RomDataGrid.ItemsSource = view;

                // =========================================================
                // ⭐ F5 / 啟動時避免「第一筆 → 上次遊戲」的閃爍
                //
                // DataGrid 在 ItemsSource 第一次指定後，WPF 可能會先把
                // CurrentItem / 第一筆當成暫時選取狀態。
                //
                // 如果目前正處於 F5 / 啟動還原，而且已經知道上次遊戲，
                // 必須在同一個 UI 呼叫堆疊中立即指定真正的目標，
                // 不能等 Dispatcher 或 150ms timer 才還原。
                //
                // 這樣畫面第一次 Render 時就會直接是「上次的遊戲」。
                // =========================================================
                if (_isRestoringState &&
                    !string.IsNullOrWhiteSpace(_focusedRomPath))
                {
                    var startupTarget =
                        filteredScope.FirstOrDefault(r =>
                            !string.IsNullOrWhiteSpace(r.RomPath) &&
                            string.Equals(
                                r.RomPath,
                                _focusedRomPath,
                                StringComparison.OrdinalIgnoreCase));

                    if (startupTarget != null)
                    {
                        _selectedGame = startupTarget;
                        RomDataGrid.SelectedItem = startupTarget;
                        RomDataGrid.SelectedIndex =
                            RomDataGrid.Items.IndexOf(startupTarget);
                    }
                    else
                    {
                        // 還原目標尚未出現在目前範圍時，維持真正的無選取狀態。
                        RomDataGrid.SelectedItem = null;
                        RomDataGrid.SelectedIndex = -1;
                    }
                }
                else if (!preserveSelection)
                {
                    // 一般切換平台 / 一般刷新：預設完全不選遊戲。
                    RomDataGrid.SelectedItem = null;
                    RomDataGrid.SelectedIndex = -1;
                }

                UpdateCardImageTypesDropdown(filteredScope);
            }

            // ====================================================================
            // 11. 模擬器下拉選單
            // ====================================================================
            if (tagStr.StartsWith("PLAT_"))
            {
                string currentPlatformName =
                    tagStr.Replace("PLAT_", "");

                var targetPlatConfig =
                    _customPlatforms?.FirstOrDefault(p =>
                        p?.PlatformName != null &&
                        p.PlatformName.Equals(
                            currentPlatformName,
                            StringComparison.OrdinalIgnoreCase));

                if (targetPlatConfig != null &&
                    RomEmulatorComboBoxColumn != null)
                {
                    RomEmulatorComboBoxColumn.ItemsSource =
                        targetPlatConfig.Emulators;
                }
            }
            else if (RomEmulatorComboBoxColumn != null &&
                     _customPlatforms != null)
            {
                RomEmulatorComboBoxColumn.ItemsSource =
                    _customPlatforms
                        .Where(p =>
                            p != null &&
                            p.Emulators != null)
                        .SelectMany(p => p.Emulators!)
                        .Distinct()
                        .ToList();
            }

            // ====================================================================
            // 12. 狀態列
            // ====================================================================
            TxtStatus.Text = statusText;

            // ====================================================================
            // 13. 傳統「真正切換平台」時才清除選取
            //
            // preserveSelection == true：
            //     RefreshCurrentList() 使用
            //     → 不清除目前遊戲
            //     → 不直接更新右側預覽
            //
            // preserveSelection == false：
            //     真正點擊 TreeView 平台
            //     → 保持原本行為
            // ====================================================================
            if (!preserveSelection)
            {
                RomDataGrid.SelectedItem = null;
                RomDataGrid.SelectedIndex = -1;
            }

            // ====================================================================
            // 14. 初始化時的特殊定位
            // ====================================================================
            if (_isInitializing &&
                !_isRestoringState &&
                !string.IsNullOrEmpty(_focusedRomPath))
            {
                var targetRomPath = _focusedRomPath;

                Dispatcher.BeginInvoke(
                    new Action(async () =>
                    {
                        var targetRom =
                            filteredScope.FirstOrDefault(
                                r => r.RomPath == targetRomPath);

                        if (targetRom != null)
                        {
                            RomDataGrid.SelectedItem = targetRom;
                            RomDataGrid.ScrollIntoView(targetRom);

                            if (RomDataGrid.ItemContainerGenerator
                                    .ContainerFromItem(targetRom)
                                is System.Windows.Controls.DataGridRow row)
                            {
                                row.Focus();
                            }
                        }
                    }),
                    System.Windows.Threading.DispatcherPriority.Loaded);
            }

            // ====================================================================
            // 15. 只有真正切換 TreeView 平台時，才直接更新右側預覽
            //
            // RefreshCurrentList(true) 不執行這裡，
            // 避免切換模式過程中又出現平台圖。
            // ====================================================================
            if (!preserveSelection)
            {
                UpdateRightPanelPreview();
                ApplyDefaultSort();

                // =========================================================
                // ⭐ 傳統模式真正切換平台後，清除遊戲選取的同時，
                //    也要把 DataGrid 的垂直 ScrollBar 拉回最上方。
                //
                //    注意：這裡不能使用 ScrollIntoView(firstItem)，
                //    因為那會讓第一筆遊戲重新成為選取目標。
                //    我們只操作 ScrollViewer 的垂直 Offset，
                //    不碰 SelectedItem / SelectedIndex。
                // =========================================================
                Dispatcher.BeginInvoke(
                    new Action(() =>
                    {
                        if (RomDataGrid == null)
                            return;

                        var scrollViewer =
                            GetDescendantByType<ScrollViewer>(RomDataGrid);

                        scrollViewer?.ScrollToVerticalOffset(0);
                    }),
                    System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }
        private string GetActiveSortPath()
        {
            return NormalizeSortPropertyName(_activeSortPropertyName);
        }

        /// <summary>
        /// 使用與 WPF DataGrid / CollectionView 相同的排序機制，
        /// 讓傳統模式與卡片模式的文字排序（尤其中文 / 英文 / 數字）完全一致。
        /// </summary>
        private List<GameRom> ApplyActiveSort(IEnumerable<GameRom> source)
        {
            var list = (source ?? Enumerable.Empty<GameRom>()).Where(g => g != null).ToList();
            if (list.Count <= 1) return list;

            var view = new System.Windows.Data.ListCollectionView(list);
            view.SortDescriptions.Clear();
            view.SortDescriptions.Add(
                new System.ComponentModel.SortDescription(
                    GetActiveSortPath(),
                    _activeSortDirection));

            // 非「遊戲名稱」排序時，第二順位固定使用「遊戲名稱」。
            // 遊戲名稱本身排序時不重複加入。
            if (!string.Equals(_activeSortPropertyName, "SortWeight", StringComparison.OrdinalIgnoreCase))
            {
                view.SortDescriptions.Add(
                    new System.ComponentModel.SortDescription(
                        "SortWeight",
                        System.ComponentModel.ListSortDirection.Ascending));
            }

            view.Refresh();

            return view.Cast<GameRom>().ToList();
        }

        private void SyncCardSortControls()
        {
            if (CmbCardSort == null || BtnCardSortDirection == null)
                return;

            _isSyncingCardSortControls = true;
            try
            {
                foreach (ComboBoxItem item in CmbCardSort.Items)
                {
                    string tag = NormalizeSortPropertyName(item.Tag?.ToString());
                    if (tag.Equals(_activeSortPropertyName, StringComparison.OrdinalIgnoreCase))
                    {
                        CmbCardSort.SelectedItem = item;
                        break;
                    }
                }

                bool descending =
                    _activeSortDirection == System.ComponentModel.ListSortDirection.Descending;

                BtnCardSortDirection.Content = descending ? "↓" : "↑";
                BtnCardSortDirection.ToolTip = descending ? "目前：遞減，點擊切換為遞增" : "目前：遞增，點擊切換為遞減";
            }
            finally
            {
                _isSyncingCardSortControls = false;
            }
        }

        private async void CmbCardSort_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isSyncingCardSortControls || !_isModernCardView || CmbCardSort.SelectedItem is not ComboBoxItem item)
                return;

            string sortProperty = NormalizeSortPropertyName(item.Tag?.ToString());
            if (string.IsNullOrWhiteSpace(sortProperty))
                return;

            // 群組展開時仍允許排序。
            // SortWeight 已包含 RomName + Platform（Child 則為 ParentName + Platform + RomName），
            // 因此排序不會再因群組展開而造成資料結構混亂。
            // ⭐ 更換排序前先記住目前選中的遊戲。
            // 排序後如果遊戲跑到其他頁面，仍要自動跳到它所在的位置。
            GameRom? selectedGame =
                RomCardListBox?.SelectedItem as GameRom ?? _selectedGame;

            _activeSortPropertyName = sortProperty;
            _allFilteredGames = ApplyActiveSort(_allFilteredGames);

            // 依照排序後遊戲的新位置重新計算頁碼，而不是固定回第 1 頁。
            if (selectedGame != null)
            {
                int selectedIndex = _allFilteredGames.IndexOf(selectedGame);
                _currentPage = selectedIndex >= 0
                    ? (selectedIndex / _pageSize) + 1
                    : 1;
            }
            else
            {
                _currentPage = 1;
            }

            SyncCardSortControls();
            SaveCurrentSortToPendingLastSelectedState();

            await LoadPagedGamesAsync(_allFilteredGames);

            // ⭐ 排序完成後恢復選取，並把卡片捲到目前選中的遊戲。
            if (selectedGame != null && RomCardListBox != null &&
                RomCardListBox.Items.Contains(selectedGame))
            {
                RomCardListBox.SelectedItem = selectedGame;
                _selectedGame = selectedGame;
                RomCardListBox.ScrollIntoView(selectedGame);
            }
        }

        private async void BtnCardSortDirection_Click(object sender, RoutedEventArgs e)
        {
            if (!_isModernCardView) return;

            // 群組展開時仍允許切換排序方向。
            _activeSortDirection =
                _activeSortDirection == System.ComponentModel.ListSortDirection.Ascending
                    ? System.ComponentModel.ListSortDirection.Descending
                    : System.ComponentModel.ListSortDirection.Ascending;

            // ⭐ 更換排序前先記住目前選中的遊戲。
            GameRom? selectedGame =
                RomCardListBox?.SelectedItem as GameRom ?? _selectedGame;

            _allFilteredGames = ApplyActiveSort(_allFilteredGames);

            // 重新計算選中遊戲排序後所在的頁面。
            if (selectedGame != null)
            {
                int selectedIndex = _allFilteredGames.IndexOf(selectedGame);
                _currentPage = selectedIndex >= 0
                    ? (selectedIndex / _pageSize) + 1
                    : 1;
            }
            else
            {
                _currentPage = 1;
            }

            SyncCardSortControls();
            SaveCurrentSortToPendingLastSelectedState();

            await LoadPagedGamesAsync(_allFilteredGames);

            // ⭐ 排序完成後回到原本選中的卡片。
            if (selectedGame != null && RomCardListBox != null &&
                RomCardListBox.Items.Contains(selectedGame))
            {
                RomCardListBox.SelectedItem = selectedGame;
                _selectedGame = selectedGame;
                RomCardListBox.ScrollIntoView(selectedGame);
            }
        }

        private void SaveCurrentSortToPendingLastSelectedState()
        {
            _activeSortPropertyName = NormalizeSortPropertyName(_activeSortPropertyName);

            string sortLine =
                $"{_activeSortPropertyName}|" +
                (_activeSortDirection == System.ComponentModel.ListSortDirection.Descending ? "Desc" : "Asc");

            string[] lines = string.IsNullOrEmpty(_pendingLastSelectedContent)
                ? Array.Empty<string>()
                : _pendingLastSelectedContent.Replace("\r", "").Split('\n');

            // 即使目前沒有選取遊戲，也要能單獨保存排序設定。
            if (lines.Length == 0 && File.Exists(_lastSelectedRomPathFile))
            {
                try
                {
                    lines = File.ReadAllLines(_lastSelectedRomPathFile);
                }
                catch { }
            }

            var output = lines.ToList();
            while (output.Count < 6) output.Add(string.Empty);
            if (output.Count >= 7) output[6] = sortLine;
            else output.Add(sortLine);

            _pendingLastSelectedContent = string.Join("\n", output);

            // 排序改變後立即寫入，確保 F5 一定能讀到最新排序。
            try
            {
                string cacheDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats");
                Directory.CreateDirectory(cacheDir);
                File.WriteAllText(Path.Combine(cacheDir, "last_selected_rom.txt"), _pendingLastSelectedContent);
            }
            catch { }
        }

        private void ApplyDefaultSort()
        {
            // 群組展開時也必須套用目前排序。
            // SortWeight 已能穩定區分不同平台與群組項目。
            string sortPath = GetActiveSortPath();

            if (RomDataGrid.ItemsSource != null)
            {
                var view =
                    System.Windows.Data.CollectionViewSource.GetDefaultView(
                        RomDataGrid.ItemsSource);

                if (view != null)
                {
                    view.SortDescriptions.Clear();
                    view.SortDescriptions.Add(
                        new System.ComponentModel.SortDescription(
                            sortPath,
                            _activeSortDirection));

                    // 非「遊戲名稱」排序時，第二順位固定使用「遊戲名稱」。
                    if (!string.Equals(_activeSortPropertyName, "SortWeight", StringComparison.OrdinalIgnoreCase))
                    {
                        view.SortDescriptions.Add(
                            new System.ComponentModel.SortDescription(
                                "SortWeight",
                                System.ComponentModel.ListSortDirection.Ascending));
                    }

                    view.Refresh();
                }

                DataGridColumn? targetColumn = null;
                foreach (var col in RomDataGrid.Columns)
                {
                    if (NormalizeSortPropertyName(col.SortMemberPath) == sortPath)
                    {
                        targetColumn = col;
                        break;
                    }
                }

                foreach (var col in RomDataGrid.Columns)
                {
                    col.SortDirection = col == targetColumn ? _activeSortDirection : null;
                }
            }

            SyncCardSortControls();
        }
        // ================================================================
        // ⭐ 傳統模式：編輯中的方向鍵 / Enter 行為
        //
        // 重要原則：
        // 1. 只有「真正正在編輯的 DataGridCell」才視為編輯狀態。
        //    不使用 _isEditingMode 判斷，因為它代表的是整體資料編輯模式，
        //    Enter 確定後它通常仍然是 true。
        // 2. 編輯 TextBox 時，← / → 必須交給 TextBox，讓它移動文字游標。
        // 3. 編輯時 ↑ / ↓ 也不由這裡攔截，保留 WPF 編輯器原生行為。
        // 4. Enter 只提交目前 Cell / Row，不允許 DataGrid 自動跳到下一列。
        // 5. Enter 確定後仍停在原本的 Cell；此時再按 ← / →，才換 DataGrid 格子。
        //
        // 非編輯模式則維持原本的 ↑ / ↓ 快速換列行為。
        // ================================================================
        private void RomDataGrid_PreviewKeyDown(object? sender, System.Windows.Input.KeyEventArgs e)
        {
            if (RomDataGrid.ItemsSource == null || RomDataGrid.Items.Count == 0)
                return;

            // 批次修改後，真正的鍵盤導航代表使用者主動操作資料列；
            // ScrollBar 本身不會經過這條路徑，因此不會解除抑制。
            if (_suppressDataGridAutoScrollAfterBatch &&
                (e.Key == System.Windows.Input.Key.Up ||
                 e.Key == System.Windows.Input.Key.Down ||
                 e.Key == System.Windows.Input.Key.Left ||
                 e.Key == System.Windows.Input.Key.Right ||
                 e.Key == System.Windows.Input.Key.Home ||
                 e.Key == System.Windows.Input.Key.End ||
                 e.Key == System.Windows.Input.Key.PageUp ||
                 e.Key == System.Windows.Input.Key.PageDown))
            {
                _suppressDataGridAutoScrollAfterBatch = false;
                _dataGridScrollBarUserInteracted = false;
            }

            // 只有真正的 DataGridCell 正在編輯時，方向鍵才交給文字編輯器。
            // _isEditingMode 代表「整體資料編輯模式」，不能拿來判斷目前 Cell 是否正在輸入。
            var editingCell = FindVisualParent<System.Windows.Controls.DataGridCell>(
                e.OriginalSource as DependencyObject);
            bool isCellEditing = editingCell?.IsEditing == true;

            // ------------------------------------------------------------
            // 編輯中的 Home / End：必須交給 TextBox / ComboBox 編輯器。
            // Home → 文字最前端；End → 文字最後端。
            // 只有離開 Cell 編輯狀態後，Home / End 才由 DataGrid
            // 解讀為第一筆 / 最後一筆。
            // ------------------------------------------------------------
            if (isCellEditing &&
                (e.Key == System.Windows.Input.Key.Home ||
                 e.Key == System.Windows.Input.Key.End))
            {
                return;
            }

            // ------------------------------------------------------------
            // 編輯中的 Enter：只確定目前 Cell / Row，絕對不跳下一列。
            // ------------------------------------------------------------
            if (isCellEditing && e.Key == System.Windows.Input.Key.Enter)
            {
                bool cellCommitted = RomDataGrid.CommitEdit(
                    System.Windows.Controls.DataGridEditingUnit.Cell,
                    true);

                if (cellCommitted)
                {
                    RomDataGrid.CommitEdit(
                        System.Windows.Controls.DataGridEditingUnit.Row,
                        true);
                }

                // Commit 後 WPF 可能把焦點狀態更新到 CurrentCell；同步我們自己的選取錨點。
                SyncSelectionToCurrentCell();

                // Enter 只做「確定」，不做任何上下左右導航，也不啟動遊戲。
                e.Handled = true;
                return;
            }

            // ------------------------------------------------------------
            // 編輯中的方向鍵：全部交給 TextBox / ComboBox 編輯器。
            // 尤其 ← / → 必須移動「文字游標」，不能換 DataGrid 格子。
            // ------------------------------------------------------------
            if (isCellEditing &&
                (e.Key == System.Windows.Input.Key.Up ||
                 e.Key == System.Windows.Input.Key.Down ||
                 e.Key == System.Windows.Input.Key.Left ||
                 e.Key == System.Windows.Input.Key.Right))
            {
                return;
            }

            // ------------------------------------------------------------
            // 非 Cell 編輯狀態：↑ ↓ ← → 都用來移動 DataGrid 的「目前格子」。
            // _isEditingMode == true 時，移到新格子後仍然停留在選取狀態，
            // 不自動 BeginEdit；接著直接打字，PreviewTextInput 會幫你進入編輯。
            // ------------------------------------------------------------
            if (e.Key == System.Windows.Input.Key.Up ||
                e.Key == System.Windows.Input.Key.Down ||
                e.Key == System.Windows.Input.Key.Left ||
                e.Key == System.Windows.Input.Key.Right)
            {
                // 如果事件其實來自 TextBox / ComboBox，不能把方向鍵拿走。
                if (e.OriginalSource is System.Windows.Controls.TextBox ||
                    e.OriginalSource is System.Windows.Controls.ComboBox)
                    return;

                int maxRowIndex = RomDataGrid.Items.Count - 1;
                if (maxRowIndex < 0)
                    return;

                GameRom? currentRom =
                    RomDataGrid.CurrentCell.Item as GameRom
                    ?? RomDataGrid.SelectedItem as GameRom
                    ?? _selectedGame;

                int currentRowIndex = currentRom != null
                    ? RomDataGrid.Items.IndexOf(currentRom)
                    : RomDataGrid.SelectedIndex;

                if (currentRowIndex < 0)
                {
                    currentRowIndex =
                        (e.Key == System.Windows.Input.Key.Up ||
                         e.Key == System.Windows.Input.Key.Left)
                        ? maxRowIndex
                        : 0;
                }

                // 先決定目前欄位。
                int currentColumnIndex = -1;
                if (RomDataGrid.CurrentColumn != null)
                    currentColumnIndex = RomDataGrid.Columns.IndexOf(RomDataGrid.CurrentColumn);

                if (currentColumnIndex < 0 ||
                    currentColumnIndex >= RomDataGrid.Columns.Count ||
                    RomDataGrid.Columns[currentColumnIndex].Visibility != Visibility.Visible)
                {
                    currentColumnIndex = RomDataGrid.Columns
                        .Select((column, index) => new { column, index })
                        .FirstOrDefault(x => x.column.Visibility == Visibility.Visible)?.index ?? -1;
                }

                if (currentColumnIndex < 0)
                    return;

                int targetRowIndex = currentRowIndex;
                int targetColumnIndex = currentColumnIndex;

                switch (e.Key)
                {
                    case System.Windows.Input.Key.Up:
                        targetRowIndex = Math.Max(0, currentRowIndex - 1);
                        break;

                    case System.Windows.Input.Key.Down:
                        targetRowIndex = Math.Min(maxRowIndex, currentRowIndex + 1);
                        break;

                    case System.Windows.Input.Key.Left:
                        targetColumnIndex = Math.Max(0, currentColumnIndex - 1);
                        break;

                    case System.Windows.Input.Key.Right:
                        targetColumnIndex = Math.Min(
                            RomDataGrid.Columns.Count - 1,
                            currentColumnIndex + 1);
                        break;
                }

                // 不跳到隱藏欄位。
                if (targetColumnIndex >= 0 &&
                    targetColumnIndex < RomDataGrid.Columns.Count &&
                    RomDataGrid.Columns[targetColumnIndex].Visibility != Visibility.Visible)
                {
                    int step =
                        (e.Key == System.Windows.Input.Key.Left ||
                         e.Key == System.Windows.Input.Key.Up) ? -1 : 1;

                    int scan = targetColumnIndex;
                    while (scan >= 0 && scan < RomDataGrid.Columns.Count &&
                           RomDataGrid.Columns[scan].Visibility != Visibility.Visible)
                    {
                        scan += step;
                    }

                    if (scan < 0 || scan >= RomDataGrid.Columns.Count)
                        return;

                    targetColumnIndex = scan;
                }

                if (targetRowIndex == currentRowIndex &&
                    targetColumnIndex == currentColumnIndex)
                {
                    e.Handled = true;
                    return;
                }

                if (targetRowIndex < 0 || targetRowIndex >= RomDataGrid.Items.Count ||
                    targetColumnIndex < 0 || targetColumnIndex >= RomDataGrid.Columns.Count)
                    return;

                var targetItem = RomDataGrid.Items[targetRowIndex] as GameRom;
                var targetColumn = RomDataGrid.Columns[targetColumnIndex];
                if (targetItem == null || targetColumn.Visibility != Visibility.Visible)
                    return;

                // 如果之前有殘留 Cell 編輯狀態，先確定它；正常情況這裡不會觸發。
                RomDataGrid.CommitEdit(
                    System.Windows.Controls.DataGridEditingUnit.Cell,
                    true);

                RomDataGrid.SelectedItem = targetItem;
                RomDataGrid.SelectedIndex = targetRowIndex;
                _selectedGame = targetItem;

                RomDataGrid.CurrentCell =
                    new System.Windows.Controls.DataGridCellInfo(
                        targetItem,
                        targetColumn);

                RomDataGrid.ScrollIntoView(targetItem, targetColumn);
                RomDataGrid.UpdateLayout();

                // 把鍵盤焦點留在 DataGrid，而不是讓字母鍵落到搜尋欄。
                Dispatcher.BeginInvoke(
                    new Action(() =>
                    {
                        try
                        {
                            if (RomDataGrid.ItemContainerGenerator.ContainerFromItem(targetItem)
                                is System.Windows.Controls.DataGridRow row)
                            {
                                row.Focus();
                            }

                            RomDataGrid.CurrentCell =
                                new System.Windows.Controls.DataGridCellInfo(
                                    targetItem,
                                    targetColumn);
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine($"[DataGridKeyboard] Focus failed: {ex.Message}");
                        }
                    }),
                    DispatcherPriority.Input);

                e.Handled = true;
                return;
            }

            if (e.Key == System.Windows.Input.Key.Delete)
            {
                if (e.OriginalSource is System.Windows.Controls.TextBox)
                    return;

                e.Handled = true;
                DeleteSelectedGames();
                return;
            }

            // 非編輯狀態的 Enter：維持原本「啟動遊戲」功能。
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                if (e.OriginalSource is System.Windows.Controls.TextBox)
                    return;

                // 在「資料編輯模式」中，如果目前沒有正在編輯 Cell，
                // Enter 不應該啟動遊戲；它的用途是開始編輯目前 Cell。
                if (_isEditingMode)
                {
                    e.Handled = true;
                    Dispatcher.BeginInvoke(
                        new Action(() =>
                        {
                            try
                            {
                                RomDataGrid.BeginEdit();
                            }
                            catch (Exception ex)
                            {
                                Debug.WriteLine($"[DataGridKeyboard] BeginEdit failed: {ex.Message}");
                            }
                        }),
                        DispatcherPriority.Input);
                    return;
                }

                var selectedRom = GetCurrentSelectedGame();

                if (selectedRom == null)
                {
                    e.Handled = true;
                    return;
                }

                if (!ReferenceEquals(RomDataGrid.SelectedItem, selectedRom))
                {
                    RomDataGrid.SelectedItem = selectedRom;
                    RomDataGrid.ScrollIntoView(selectedRom);
                }

                e.Handled = true;
                LaunchGameWithDefaultEmulator(selectedRom);
                return;
            }

            if (e.Key == System.Windows.Input.Key.Home)
            {
                if (RomDataGrid.Items.Count > 0)
                {
                    RomDataGrid.SelectedIndex = 0;
                    RomDataGrid.ScrollIntoView(RomDataGrid.Items[0]);

                    if (RomDataGrid.ItemContainerGenerator.ContainerFromIndex(0)
                        is System.Windows.Controls.DataGridRow row)
                    {
                        row.Focus();
                    }

                    e.Handled = true;
                }
            }
            else if (e.Key == System.Windows.Input.Key.End)
            {
                if (RomDataGrid.Items.Count > 0)
                {
                    int lastIndex = RomDataGrid.Items.Count - 1;
                    RomDataGrid.SelectedIndex = lastIndex;
                    RomDataGrid.ScrollIntoView(RomDataGrid.Items[lastIndex]);

                    if (RomDataGrid.ItemContainerGenerator.ContainerFromIndex(lastIndex)
                        is System.Windows.Controls.DataGridRow row)
                    {
                        row.Focus();
                    }

                    e.Handled = true;
                }
            }
        }

        // ================================================================
        // ⭐ 編輯模式：選中 DataGrid Cell 後直接打字
        //
        // 問題：原本 RomDataGrid_KeyDown 會把字母 / 數字視為「連續搜尋」，
        // 因此即使使用者已經開啟「資料編輯模式」，按鍵仍然跑去搜尋。
        //
        // 現在改成：
        //   1. 目前沒有正在編輯 Cell + _isEditingMode = true
        //   2. 使用者直接輸入文字
        //   3. 立刻 BeginEdit 目前 CurrentCell
        //   4. 把這次輸入的文字放進編輯器，並選取原值後取代
        //
        // 這樣操作就和一般表格的「選格 → 直接打字」一致。
        // ================================================================
        // ================================================================
        // ⭐ 編輯模式目前 Cell 視覺提示
        //
        // 藍底代表 DataGrid 的選取；白色框代表「真正可以開始編輯的目前 Cell」。
        // 滑鼠點選、↑↓←→ 移動、F5 / 開機還原都會重新同步。
        // ================================================================
        private void InstallCurrentCellHighlightStyle()
        {
            if (_currentCellHighlightStyleInstalled || RomDataGrid == null)
                return;

            try
            {
                var originalStyle = RomDataGrid.CellStyle;
                var style = originalStyle != null
                    ? new System.Windows.Style(typeof(System.Windows.Controls.DataGridCell), originalStyle)
                    : new System.Windows.Style(typeof(System.Windows.Controls.DataGridCell));

                // ⭐【v21】取消 WPF DataGridCell 原生的 FocusVisual 黑框。
                // 同時處理「滑鼠點擊 ReadOnly Cell 後仍出現黑框」的情況：
                // IsKeyboardFocusWithin 的原生邊框也一律隱藏。
                // 編輯模式的白框由後面的 GpcCurrentCell Trigger 單獨負責。
                style.Setters.Add(
                    new System.Windows.Setter(
                        System.Windows.Controls.DataGridCell.FocusVisualStyleProperty,
                        null));

                var keyboardFocusTrigger = new System.Windows.Trigger
                {
                    Property = System.Windows.Controls.DataGridCell.IsKeyboardFocusWithinProperty,
                    Value = true
                };
                keyboardFocusTrigger.Setters.Add(
                    new System.Windows.Setter(
                        System.Windows.Controls.DataGridCell.BorderBrushProperty,
                        System.Windows.Media.Brushes.Transparent));
                keyboardFocusTrigger.Setters.Add(
                    new System.Windows.Setter(
                        System.Windows.Controls.DataGridCell.BorderThicknessProperty,
                        new Thickness(0)));
                style.Triggers.Add(keyboardFocusTrigger);

                // ⭐【v21】目前選取列的文字固定保持白色。
                // 避免從編輯模式切回 ReadOnly 時，因失去鍵盤焦點而被 WPF
                // 套用系統預設的黑色文字。
                var selectedForegroundTrigger = new System.Windows.Trigger
                {
                    Property = System.Windows.Controls.DataGridCell.IsSelectedProperty,
                    Value = true
                };
                selectedForegroundTrigger.Setters.Add(
                    new System.Windows.Setter(
                        System.Windows.Controls.DataGridCell.ForegroundProperty,
                        System.Windows.Media.Brushes.White));
                style.Triggers.Add(selectedForegroundTrigger);

                var trigger = new System.Windows.Trigger
                {
                    Property = GpcCurrentCellProperty,
                    Value = true
                };
                trigger.Setters.Add(
                    new System.Windows.Setter(
                        System.Windows.Controls.DataGridCell.BorderBrushProperty,
                        System.Windows.Media.Brushes.White));
                trigger.Setters.Add(
                    new System.Windows.Setter(
                        System.Windows.Controls.DataGridCell.BorderThicknessProperty,
                        new Thickness(2)));

                style.Triggers.Add(trigger);
                RomDataGrid.CellStyle = style;
                _currentCellHighlightStyleInstalled = true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[DataGridKeyboard] Install cell highlight failed: {ex.Message}");
            }
        }

        private void RomDataGrid_CurrentCellChanged(object? sender, EventArgs e)
        {
            UpdateCurrentCellHighlight();
        }

        private void UpdateCurrentCellHighlight()
        {
            if (RomDataGrid == null)
                return;

            InstallCurrentCellHighlightStyle();

            if (_highlightedCurrentCell != null)
            {
                _highlightedCurrentCell.SetValue(GpcCurrentCellProperty, false);
                _highlightedCurrentCell = null;
            }

            // ⭐ 只有真正的資料編輯模式才顯示白框。
            // 離開編輯模式後，即使 DataGrid 仍然保有 CurrentCell，
            // 也不能重新套用任何目前 Cell 框線。
            if (!_isEditingMode || RomDataGrid.IsReadOnly || RomDataGrid.Items.Count == 0)
                return;

            // 批次修改後不要再啟動任何自動定位。
            // 使用者點擊遊戲或 ScrollBar 後才解除這個防線。
            if (_suppressDataGridAutoScrollAfterBatch)
                return;

            GameRom? currentRom =
                RomDataGrid.CurrentCell.Item as GameRom
                ?? RomDataGrid.SelectedItem as GameRom
                ?? _selectedGame;

            if (currentRom == null || !RomDataGrid.Items.Contains(currentRom))
                return;

            DataGridColumn? currentColumn = RomDataGrid.CurrentColumn;
            if (currentColumn == null || currentColumn.Visibility != Visibility.Visible)
            {
                currentColumn = RomDataGrid.Columns.FirstOrDefault(
                    c => c.Visibility == Visibility.Visible);
            }

            if (currentColumn == null)
                return;

            // 開機 / F5 / Refresh 後 Cell 尚未產生時，下一個 UI cycle 再試一次。
            Dispatcher.BeginInvoke(
                new Action(() =>
                {
                    try
                    {
                        // 這個回呼可能在批次修改完成後才真正執行。
                        // 再檢查一次，避免它把 ScrollBar 強制捲回選取列。
                        if (_suppressDataGridAutoScrollAfterBatch)
                            return;

                        if (!_isEditingMode || RomDataGrid.IsReadOnly)
                            return;

                        var cell = FindDataGridCell(currentRom, currentColumn);
                        if (cell == null)
                        {
                            RomDataGrid.ScrollIntoView(currentRom, currentColumn);
                            Dispatcher.BeginInvoke(
                                new Action(UpdateCurrentCellHighlight),
                                DispatcherPriority.Render);
                            return;
                        }

                        _highlightedCurrentCell = cell;
                        cell.SetValue(GpcCurrentCellProperty, true);
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[DataGridKeyboard] Update cell highlight failed: {ex.Message}");
                    }
                }),
                DispatcherPriority.Render);
        }

        private void MainWindow_EditNavigationLoaded(object? sender, RoutedEventArgs e)
        {
            InstallCurrentCellHighlightStyle();
            UpdateCurrentCellHighlight();

            // F5 / 重啟後，如果目前仍是可編輯狀態，強制把鍵盤焦點放回目前 Cell。
            if (_isEditingMode || !RomDataGrid.IsReadOnly)
            {
                _ = Dispatcher.BeginInvoke(
                    new Action(FocusCurrentCellForEditNavigation),
                    DispatcherPriority.Input);
            }
        }

        private void RomDataGrid_SelectionChangedForEditVisual(object? sender, SelectionChangedEventArgs e)
        {
            UpdateCurrentCellHighlight();
        }

        private void FocusCurrentCellForEditNavigation()
        {
            if (RomDataGrid == null || RomDataGrid.Items.Count == 0)
                return;

            if (_suppressDataGridAutoScrollAfterBatch)
                return;

            GameRom? currentRom =
                RomDataGrid.CurrentCell.Item as GameRom
                ?? RomDataGrid.SelectedItem as GameRom
                ?? _selectedGame;

            if (currentRom == null || !RomDataGrid.Items.Contains(currentRom))
                return;

            DataGridColumn? column = RomDataGrid.CurrentColumn;
            if (column == null || column.Visibility != Visibility.Visible)
                column = RomDataGrid.Columns.FirstOrDefault(c => c.Visibility == Visibility.Visible);

            if (column == null)
                return;

            RomDataGrid.SelectedItem = currentRom;
            RomDataGrid.CurrentCell = new DataGridCellInfo(currentRom, column);
            RomDataGrid.ScrollIntoView(currentRom, column);
            RomDataGrid.UpdateLayout();

            if (FindDataGridCell(currentRom, column) is DataGridCell cell)
            {
                cell.Focus();
                Keyboard.Focus(cell);
                _highlightedCurrentCell = cell;
                cell.SetValue(GpcCurrentCellProperty, true);
            }
        }

        private void MainWindow_PreviewTextInput(object? sender, System.Windows.Input.TextCompositionEventArgs e)
        {
            if ((!_isEditingMode && RomDataGrid.IsReadOnly) || RomDataGrid.Items.Count == 0)
                return;

            // 已在編輯器內：不要接管文字，讓 TextBox / ComboBox 正常輸入.
            var editingCell = FindVisualParent<DataGridCell>(e.OriginalSource as DependencyObject);
            if (editingCell?.IsEditing == true)
                return;

            // 只處理真正來自 DataGrid 的輸入，避免搜尋框也被我們吃掉。
            if (!IsDescendantOf(e.OriginalSource as DependencyObject, RomDataGrid))
                return;

            HandleDirectCellTextInput(e.Text ?? string.Empty, e);
        }

        private static bool IsDescendantOf(DependencyObject? source, DependencyObject parent)
        {
            DependencyObject? current = source;
            while (current != null)
            {
                if (ReferenceEquals(current, parent))
                    return true;
                current = VisualTreeHelper.GetParent(current);
            }
            return false;
        }

        private void HandleDirectCellTextInput(string inputText, System.Windows.Input.TextCompositionEventArgs e)
        {
            if (string.IsNullOrEmpty(inputText))
                return;

            GameRom? currentRom =
                RomDataGrid.CurrentCell.Item as GameRom
                ?? RomDataGrid.SelectedItem as GameRom
                ?? _selectedGame;

            DataGridColumn? currentColumn = RomDataGrid.CurrentColumn;
            if (currentRom == null || currentColumn == null ||
                currentColumn.Visibility != Visibility.Visible)
                return;

            e.Handled = true;

            RomDataGrid.SelectedItem = currentRom;
            RomDataGrid.CurrentCell = new DataGridCellInfo(currentRom, currentColumn);
            RomDataGrid.ScrollIntoView(currentRom, currentColumn);

            Dispatcher.BeginInvoke(
                new Action(() =>
                {
                    try
                    {
                        RomDataGrid.UpdateLayout();
                        if (!RomDataGrid.BeginEdit())
                            return;

                        var cell = FindDataGridCell(currentRom, currentColumn);
                        if (cell == null)
                            return;

                        TextBox? textBox =
                            cell.Content as TextBox
                            ?? FindVisualChild<TextBox>(cell);

                        if (textBox != null)
                        {
                            textBox.SelectAll();
                            textBox.Text = inputText;
                            textBox.CaretIndex = textBox.Text.Length;
                            textBox.Focus();
                            Keyboard.Focus(textBox);
                        }
                        else
                        {
                            cell.Focus();
                            Keyboard.Focus(cell);
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[DataGridKeyboard] Direct edit failed: {ex.Message}");
                    }
                }),
                DispatcherPriority.Input);
        }

        private void RomDataGrid_PreviewTextInput(object? sender, System.Windows.Input.TextCompositionEventArgs e)
        {
            if (!_isEditingMode ||
                RomDataGrid.ItemsSource == null ||
                RomDataGrid.Items.Count == 0)
                return;

            var editingCell = FindVisualParent<System.Windows.Controls.DataGridCell>(
                e.OriginalSource as DependencyObject);

            // 已經在編輯時，讓真正的 TextBox / ComboBox 自己處理文字輸入。
            if (editingCell?.IsEditing == true)
                return;

            if (RomDataGrid.CurrentCell.Item is not GameRom currentRom)
                return;

            var currentColumn = RomDataGrid.CurrentColumn;
            if (currentColumn == null || currentColumn.Visibility != Visibility.Visible)
                return;

            string inputText = e.Text ?? string.Empty;
            if (string.IsNullOrEmpty(inputText))
                return;

            // 先讓 DataGrid 進入目前 Cell 的編輯狀態。
            bool started = RomDataGrid.BeginEdit();
            if (!started)
                return;

            // 這個事件的原始鍵值不能再交給「連續搜尋」處理。
            e.Handled = true;

            Dispatcher.BeginInvoke(
                new Action(() =>
                {
                    try
                    {
                        var cell = FindDataGridCell(currentRom, currentColumn);
                        if (cell == null)
                            return;

                        // DataGridTextColumn / 可編輯 ComboBox 最終都會有 TextBox。
                        TextBox? textBox =
                            cell.Content as TextBox
                            ?? FindVisualChild<TextBox>(cell);

                        if (textBox != null)
                        {
                            // 第一次直接打字：取代原內容，只留下這次輸入的字元。
                            textBox.SelectAll();
                            textBox.Text = inputText;
                            textBox.CaretIndex = textBox.Text.Length;
                            textBox.Focus();
                            return;
                        }

                        // 如果該欄位不是 TextBox（例如某些 Template），
                        // 至少把鍵盤焦點放到 Cell，讓控制項自行接手後續輸入。
                        cell.Focus();
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[DataGridKeyboard] Direct text edit failed: {ex.Message}");
                    }
                }),
                DispatcherPriority.Input);
        }

        private System.Windows.Controls.DataGridCell? FindDataGridCell(
            GameRom item,
            System.Windows.Controls.DataGridColumn column)
        {
            if (RomDataGrid.ItemContainerGenerator.ContainerFromItem(item)
                is not System.Windows.Controls.DataGridRow row)
                return null;

            int columnIndex = RomDataGrid.Columns.IndexOf(column);
            if (columnIndex < 0)
                return null;

            var presenter = FindVisualChild<System.Windows.Controls.Primitives.DataGridCellsPresenter>(row);
            if (presenter == null)
                return null;

            return presenter.ItemContainerGenerator.ContainerFromIndex(columnIndex)
                as System.Windows.Controls.DataGridCell;
        }

        // ================================================================
        // ⭐ 編輯模式方向鍵導航
        // ================================================================
        private void NavigateEditingCellWithArrowKey(System.Windows.Input.Key key)
        {
            if (RomDataGrid.Items.Count == 0)
                return;

            // 優先使用 CurrentCell.Item，因為 Enter 後它才是 WPF 真正的
            // 鍵盤焦點所在列；SelectedItem 可能仍停在上一列。
            GameRom? currentRom =
                RomDataGrid.CurrentCell.Item as GameRom
                ?? RomDataGrid.SelectedItem as GameRom;

            if (currentRom == null)
                return;

            int currentRowIndex = RomDataGrid.Items.IndexOf(currentRom);
            if (currentRowIndex < 0)
                currentRowIndex = RomDataGrid.SelectedIndex;

            if (currentRowIndex < 0)
                return;

            int targetRowIndex = currentRowIndex;
            int targetColumnIndex =
                RomDataGrid.CurrentColumn != null
                    ? RomDataGrid.Columns.IndexOf(RomDataGrid.CurrentColumn)
                    : 0;

            if (targetColumnIndex < 0)
                targetColumnIndex = 0;

            if (key == System.Windows.Input.Key.Up)
            {
                targetRowIndex = Math.Max(0, currentRowIndex - 1);
            }
            else if (key == System.Windows.Input.Key.Down)
            {
                targetRowIndex = Math.Min(
                    RomDataGrid.Items.Count - 1,
                    currentRowIndex + 1);
            }
            else if (key == System.Windows.Input.Key.Left)
            {
                targetColumnIndex = Math.Max(0, targetColumnIndex - 1);
            }
            else if (key == System.Windows.Input.Key.Right)
            {
                targetColumnIndex = Math.Min(
                    RomDataGrid.Columns.Count - 1,
                    targetColumnIndex + 1);
            }

            if (targetRowIndex == currentRowIndex &&
                targetColumnIndex ==
                    RomDataGrid.Columns.IndexOf(RomDataGrid.CurrentColumn))
            {
                return;
            }

            if (targetRowIndex < 0 || targetRowIndex >= RomDataGrid.Items.Count)
                return;

            if (targetColumnIndex < 0 ||
                targetColumnIndex >= RomDataGrid.Columns.Count)
                return;

            // 先提交目前編輯值，避免移動後仍把資料寫回舊 Cell。
            RomDataGrid.CommitEdit(
                System.Windows.Controls.DataGridEditingUnit.Cell,
                true);

            var targetItem = RomDataGrid.Items[targetRowIndex] as GameRom;
            if (targetItem == null)
                return;

            var targetColumn = RomDataGrid.Columns[targetColumnIndex];

            // ⭐ 四個狀態一起更新，確保「畫面 Cell」與「程式錨點」完全一致。
            RomDataGrid.SelectedItem = targetItem;
            RomDataGrid.SelectedIndex = targetRowIndex;
            _selectedGame = targetItem;

            RomDataGrid.CurrentCell =
                new System.Windows.Controls.DataGridCellInfo(
                    targetItem,
                    targetColumn);

            RomDataGrid.ScrollIntoView(targetItem, targetColumn);
            RomDataGrid.UpdateLayout();

            // 保持編輯模式：移動到的新 Cell 立即進入編輯狀態，
            // 使用者接著輸入的文字就會寫入「目前選中的新遊戲」。
            if (_isEditingMode)
            {
                Dispatcher.BeginInvoke(
                    new Action(() =>
                    {
                        try
                        {
                            RomDataGrid.CurrentCell =
                                new System.Windows.Controls.DataGridCellInfo(
                                    targetItem,
                                    targetColumn);

                            RomDataGrid.BeginEdit();
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine(
                                $"[DataGridKeyboard] BeginEdit failed: {ex.Message}");
                        }
                    }),
                    System.Windows.Threading.DispatcherPriority.Input);
            }
        }

        // ================================================================
        // ⭐ Enter / WPF 原生導航後，把 SelectedItem 錨點同步到 CurrentCell
        // ================================================================
        private void SyncSelectionToCurrentCell()
        {
            if (RomDataGrid.CurrentCell.Item is not GameRom currentRom)
                return;

            if (!ReferenceEquals(RomDataGrid.SelectedItem, currentRom))
            {
                RomDataGrid.SelectedItem = currentRom;
            }

            int index = RomDataGrid.Items.IndexOf(currentRom);
            if (index >= 0 && RomDataGrid.SelectedIndex != index)
            {
                RomDataGrid.SelectedIndex = index;
            }

            _selectedGame = currentRom;
        }

        // ====================================================================
        // 💾【模組加固點 1】：模擬器配置設定存檔
        // ====================================================================
        private async void BtnSettings_Click(object sender, RoutedEventArgs e)
        {
            var sortedPlatforms = _customPlatforms
                .OrderBy(p => p.PlatformName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            // 🎯【全新智慧連動防線】：物理偵測左側樹狀圖目前選取了哪一個平台
            string? autoSelectedPlatformName = null;
            if (PlatformTreeView.SelectedItem is TreeViewItem selectedNode && selectedNode.Tag != null)
            {
                string nodeTag = selectedNode.Tag.ToString()!;
                if (nodeTag.StartsWith("PLAT_"))
                {
                    // 精準剝離前綴，抓出純平台名稱 (例如: MSX, NES-SL)
                    autoSelectedPlatformName = nodeTag.Replace("PLAT_", "");
                }
            }

            // 🛑【防呆攔截機制】：如果點到的是第二層 Softlist 容器，或是帶有 -SL 且底下有第四層裝置平台的第三層平台，直接擋下！
            if (!string.IsNullOrEmpty(autoSelectedPlatformName))
            {
                bool isSoftlistContainer = autoSelectedPlatformName.Equals("Softlist", StringComparison.OrdinalIgnoreCase);

                // 💡 關鍵修復：必須「名稱本身帶有 -SL」才可能是 Softlist 父節點，一般平台絕對不予誤殺！
                bool isSoftlistParentNode = autoSelectedPlatformName.EndsWith("-SL", StringComparison.OrdinalIgnoreCase);

                bool hasChildDevices = isSoftlistParentNode && _customPlatforms.Any(p =>
                    p.PlatformName != null && p.PlatformName.StartsWith(autoSelectedPlatformName.Replace("-SL", "") + " - ", StringComparison.OrdinalIgnoreCase));

                if (isSoftlistContainer || hasChildDevices)
                {
                    MessageBox.Show("請至最後裝置設定模擬器！", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                    return; // 🛑 攔截成功，不開啟設定視窗
                }
            }

            SettingsWindow settingsWin = new SettingsWindow(sortedPlatforms);
            settingsWin.Owner = this;

            // 🎯【密碼灌注】：如果左側此時正停留在某個具體平台，直接將名字藏在子視窗的 Tag 傳遞過去
            if (!string.IsNullOrEmpty(autoSelectedPlatformName))
            {
                settingsWin.Tag = autoSelectedPlatformName;
            }

            if (settingsWin.ShowDialog() == true)
            {
                await _writeLock.WaitAsync(); // 🔒 閘門關閉
                try
                {
                    _isSavingToDisk = true;
                    string datsFolder = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats");
                    if (!System.IO.Directory.Exists(datsFolder)) System.IO.Directory.CreateDirectory(datsFolder);

                    string configPath = System.IO.Path.Combine(datsFolder, "platform_configs.json");
                    string json = System.Text.Json.JsonSerializer.Serialize(_customPlatforms);

                    await System.IO.File.WriteAllTextAsync(configPath, json);
                    TxtStatus.Text = "全平台多模擬器配置已成功更新並寫入設定檔！";
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"更新模擬器設定檔失敗: {ex.Message}", "警報", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                finally
                {
                    _isSavingToDisk = false;
                    _writeLock.Release(); // 🔓 閘門開啟
                }
            }
            //RefreshListKeepSearchMode();
        }
        // ====================================================================
        // 💾【模組加固點 2】：新增平台與路徑存檔
        // ====================================================================
        private async void BtnAddPlatform_Click(object sender, RoutedEventArgs e)
        {
            // 🎯 取得目前左側樹狀圖選中的節點 Tag
            var selectedNode = PlatformTreeView.SelectedItem as TreeViewItem;
            string currentTag = selectedNode?.Tag?.ToString() ?? "";

            // 將 currentTag 傳入 AddPlatformWindow
            AddPlatformWindow addWin = new AddPlatformWindow(null, _customPlatforms, currentTag);
            addWin.Owner = this;

            if (addWin.ShowDialog() == true)
            {
                var newPlat = new CustomPlatformConfig
                {
                    Category = addWin.SelectedCategory,
                    PlatformName = addWin.PlatformName,
                    ScanDirectories = addWin.ParsedDirectories,
                    AllowedExtensions = addWin.ParsedExtensions,
                    PlatformIcon = addWin.SelectedPlatformIcon
                };

                // 🎯 判斷如果是大型電玩、第三層 Softlist 或第四層裝置平台，統一對應其專屬路徑結構
                if (newPlat.Category == "大型電玩" || addWin.GeneralPlatform.SelectedIndex == 1 || addWin.GeneralPlatform.SelectedIndex == 2 || addWin.GeneralPlatform.SelectedIndex == 3)
                {
                    newPlat.ScanDirectories = addWin.RomDirectories; // 統一對應共用的 ROM 路徑
                    newPlat.AllowedExtensions = addWin.RomExtensions;
                    newPlat.ChdDirectories = addWin.ChdDirectories;  // 統一對應共用的 CHD 路徑
                    newPlat.ChdExtensions = addWin.ChdExtensions;
                }

                // 🎯 如果是第四層裝置平台，把 DeviceXmlPath 帶進去
                if (addWin.GeneralPlatform.SelectedIndex == 3)
                {
                    newPlat.DeviceXmlPath = addWin.DeviceXmlPath;
                }

                _customPlatforms.RemoveAll(p => p.PlatformName.Equals(newPlat.PlatformName, StringComparison.OrdinalIgnoreCase));
                _customPlatforms.Add(newPlat);

                await _writeLock.WaitAsync(); // 🔒 閘門關閉
                try
                {
                    _isSavingToDisk = true;
                    string datsFolder = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats");
                    if (!System.IO.Directory.Exists(datsFolder)) System.IO.Directory.CreateDirectory(datsFolder);

                    string configPath = System.IO.Path.Combine(datsFolder, "platform_configs.json");
                    string json = System.Text.Json.JsonSerializer.Serialize(_customPlatforms, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });

                    await System.IO.File.WriteAllTextAsync(configPath, json);
                    UpdatePlatformTreeView();
                    TxtStatus.Text = $"成功建立平台：{newPlat.PlatformName}，設定已成功寫入硬碟設定檔！";
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"寫入設定檔失敗！錯誤訊息: {ex.Message}", "存檔失敗", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                finally
                {
                    _isSavingToDisk = false;
                    _writeLock.Release(); // 🔓 閘門開啟
                }
            }
            RefreshListKeepSearchMode();
        }        // ====================================================================
                 // 💾【模組加固點 3】：修改或物理刪除平台與對應 cache 快取存檔
                 // ====================================================================
        private async void BtnEditPlatform_Click(object sender, RoutedEventArgs e)
        {
            var selectedNode = PlatformTreeView.SelectedItem as TreeViewItem;
            string nodeTag = selectedNode?.Tag?.ToString() ?? "";

            if (nodeTag.StartsWith("CAT_") || nodeTag == "FAVORITE_GAMES" || nodeTag == "ALL_GAMES" || nodeTag == "MAIN_SERIES")
            {
                MessageBox.Show("請點選具體的平台或 Softlist 容器進行修改喔！", "系統提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (selectedNode != null && nodeTag.StartsWith("PLAT_"))
            {
                string platName = nodeTag.Replace("PLAT_", ""); // 這裡的 platName 已經包含完整的名稱（例如 "Nintendo Entertainment System-SL" 或 "Softlist"）

                // 🎯 絕對精準對應：直接用完整名稱去尋找設定物件，避免模糊搜尋抓錯
                var targetConfig = _customPlatforms.Find(p =>
                    p.PlatformName != null && p.PlatformName.Equals(platName, StringComparison.OrdinalIgnoreCase));

                // 如果找不到，才嘗試做一次智慧相容備份尋找
                if (targetConfig == null)
                {
                    targetConfig = _customPlatforms.Find(p =>
                        p.PlatformName != null && (
                            p.PlatformName.Equals(platName + "-SL", StringComparison.OrdinalIgnoreCase) ||
                            p.PlatformName.Equals(platName.Replace("-SL", ""), StringComparison.OrdinalIgnoreCase)
                        ));
                }

                if (targetConfig != null)
                {
                    AddPlatformWindow editWin = new AddPlatformWindow(targetConfig, _customPlatforms);
                    editWin.Owner = this;

                    // ⭐ 先記住修改前的平台名稱。
                    // AddPlatformWindow 關閉後 targetConfig.PlatformName 可能已經被更新，
                    // 因此不能事後才回頭取得舊名稱。
                    string originalPlatformName = targetConfig.PlatformName ?? string.Empty;

                    if (editWin.ShowDialog() == true)
                    {
                        await _writeLock.WaitAsync();
                        try
                        {
                            _isSavingToDisk = true;
                            if (editWin.IsDeleted)
                            {
                                bool isSoftlistContainer = targetConfig.PlatformName!.Equals("Softlist", StringComparison.OrdinalIgnoreCase);

                                if (isSoftlistContainer)
                                {
                                    var allSlPlatforms = _customPlatforms.FindAll(p =>
                                        (p.PlatformName ?? string.Empty).EndsWith("-SL", StringComparison.OrdinalIgnoreCase));

                                    _customPlatforms.Remove(targetConfig);
                                    foreach (var slPlat in allSlPlatforms)
                                    {
                                        _customPlatforms.Remove(slPlat);

                                        string cacheFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, $"cache_{slPlat.PlatformName}.json");
                                        if (File.Exists(cacheFile)) File.Delete(cacheFile);

                                        string cacheFileRaw = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, $"cache_{slPlat.PlatformName.Replace("-SL", "")}.json");
                                        if (File.Exists(cacheFileRaw)) File.Delete(cacheFileRaw);
                                    }

                                    _allScannedRoms.RemoveAll(r => r.IsSoftlist == true);

                                    string mainCache = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "cache_Softlist.json");
                                    if (File.Exists(mainCache)) File.Delete(mainCache);
                                }
                                else
                                {
                                    _customPlatforms.Remove(targetConfig);

                                    bool isSoftlist = targetConfig.PlatformName!.EndsWith("-SL", StringComparison.OrdinalIgnoreCase);
                                    _allScannedRoms.RemoveAll(r =>
                                        (r.Platform.Equals(targetConfig.PlatformName, StringComparison.OrdinalIgnoreCase) ||
                                         r.Platform.Equals(targetConfig.PlatformName.Replace("-SL", ""), StringComparison.OrdinalIgnoreCase)) &&
                                        (isSoftlist ? r.IsSoftlist == true : (!r.IsSoftlist || r.IsSoftlist == false)));

                                    string cacheFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, $"cache_{targetConfig.PlatformName}.json");
                                    if (File.Exists(cacheFilePath)) File.Delete(cacheFilePath);

                                    string cacheFilePathRaw = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, $"cache_{targetConfig.PlatformName.Replace("-SL", "")}.json");
                                    if (File.Exists(cacheFilePathRaw)) File.Delete(cacheFilePathRaw);
                                }
                            }
                            else
                            {
                                // 🌟【更新一般與共用欄位】
                                targetConfig.Category = editWin.SelectedCategory;
                                targetConfig.PlatformName = editWin.PlatformName;
                                targetConfig.PlatformIcon = editWin.SelectedPlatformIcon;

                                // ⭐ 如果平台改名，同步目前記憶體中的 ROM Platform。
                                // 這樣不需要 Reboot / 重新載入 rom_cache，就能立即使用新平台名稱。
                                if (!string.Equals(
                                        originalPlatformName,
                                        targetConfig.PlatformName,
                                        StringComparison.OrdinalIgnoreCase))
                                {
                                    foreach (var rom in _allScannedRoms)
                                    {
                                        if (string.Equals(
                                                rom.Platform,
                                                originalPlatformName,
                                                StringComparison.OrdinalIgnoreCase))
                                        {
                                            rom.Platform = targetConfig.PlatformName;
                                        }
                                    }
                                }

                                // ============================================================
                                // ⭐ 路徑 / 副檔名依平台類型正確取得
                                // ============================================================
                                if (editWin.GeneralPlatform.SelectedIndex == 0)
                                {
                                    // 一般平台
                                    targetConfig.ScanDirectories =
                                        editWin.ParsedDirectories;

                                    targetConfig.AllowedExtensions =
                                        editWin.ParsedExtensions;

                                    targetConfig.ChdDirectories =
                                        new List<string>();

                                    targetConfig.ChdExtensions =
                                        new List<string>();

                                    targetConfig.DeviceXmlPath = null;
                                }
                                else
                                {
                                    // 大型電玩 / Softlist / 第四層裝置
                                    targetConfig.ScanDirectories =
                                        editWin.RomDirectories;

                                    targetConfig.AllowedExtensions =
                                        editWin.RomExtensions;

                                    targetConfig.ChdDirectories =
                                        editWin.ChdDirectories;

                                    targetConfig.ChdExtensions =
                                        editWin.ChdExtensions;

                                    if (editWin.GeneralPlatform.SelectedIndex == 3)
                                    {
                                        targetConfig.DeviceXmlPath =
                                            editWin.DeviceXmlPath;
                                    }
                                    else
                                    {
                                        targetConfig.DeviceXmlPath = null;
                                    }
                                }

                                // ============================================================
                                // ⭐ 防止空白項目與重複項目進入設定檔
                                // ============================================================
                                targetConfig.ScanDirectories =
                                    targetConfig.ScanDirectories?
                                        .Where(d => !string.IsNullOrWhiteSpace(d))
                                        .Select(d => d.Trim())
                                        .Distinct(StringComparer.OrdinalIgnoreCase)
                                        .ToList()
                                    ?? new List<string>();

                                targetConfig.AllowedExtensions =
                                    targetConfig.AllowedExtensions?
                                        .Where(e => !string.IsNullOrWhiteSpace(e))
                                        .Select(e => e.Trim().ToLowerInvariant())
                                        .Distinct(StringComparer.OrdinalIgnoreCase)
                                        .ToList()
                                    ?? new List<string>();

                                targetConfig.ChdDirectories =
                                    targetConfig.ChdDirectories?
                                        .Where(d => !string.IsNullOrWhiteSpace(d))
                                        .Select(d => d.Trim())
                                        .Distinct(StringComparer.OrdinalIgnoreCase)
                                        .ToList()
                                    ?? new List<string>();

                                targetConfig.ChdExtensions =
                                    targetConfig.ChdExtensions?
                                        .Where(e => !string.IsNullOrWhiteSpace(e))
                                        .Select(e => e.Trim().ToLowerInvariant())
                                        .Distinct(StringComparer.OrdinalIgnoreCase)
                                        .ToList()
                                    ?? new List<string>();
                            }

                            string configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "platform_configs.json");
                            string json = System.Text.Json.JsonSerializer.Serialize(_customPlatforms, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
                            await File.WriteAllTextAsync(configPath, json);
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show($"修改寫入硬碟失敗: {ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
                        }
                        finally
                        {
                            _isSavingToDisk = false;
                            _writeLock.Release();
                        }

                        // ============================================================
                        // ⭐ 儲存完成後直接刷新，不再 Reboot MainWindow。
                        // ============================================================
                        // UpdatePlatformTreeView() 會重建左側樹狀圖；
                        // 完成後再用新的平台 Tag 選回剛剛修改的平台。
                        // 整個 MainWindow 不會被關閉，也不會重新載入大型 ROM cache。

                        UpdatePlatformTreeView();

                        if (editWin.IsDeleted)
                        {
                            // 刪除平台後回到全部遊戲。
                            SelectTreeViewItemByTag(PlatformTreeView.Items, "ALL_GAMES");
                        }
                        else
                        {
                            // 平台可能已經改名，所以不能再使用舊的 nodeTag。
                            string newPlatformTag = $"PLAT_{editWin.PlatformName}";
                            SelectTreeViewItemByTag(PlatformTreeView.Items, newPlatformTag);
                        }

                        // 使用既有 Refresh 管線更新目前遊戲列表。
                        RefreshListKeepSearchMode();

                        TxtStatus.Text = editWin.IsDeleted
                            ? "✅ 自訂平台已刪除並即時刷新畫面！"
                            : "✅ 自訂平台已更新並即時刷新畫面！";
                    }
                }
            }
            else
            {
                MessageBox.Show("請先從左側樹狀圖點選你想修改的「具體平台」，再按此按鈕喔！", "系統提示", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            //RefreshListKeepSearchMode();
        }
        private async System.Threading.Tasks.Task ExecuteRomScanAsync(CustomPlatformConfig targetPlatformConfig, string currentPlatform)
        {
            // --- 🚨 【排查點/修正點】：清理舊平台殘留的孤兒 ROM ---
            var validPlatforms = _customPlatforms.Select(p => p.PlatformName).ToHashSet(StringComparer.OrdinalIgnoreCase);

            int removedCount = _allScannedRoms.RemoveAll(r => !validPlatforms.Contains(r.Platform));
            if (removedCount > 0)
            {
                System.Diagnostics.Debug.WriteLine($"發現並移除了 {removedCount} 個殘留的孤兒 ROM。");
            }
            // ---------------------------------------------------

            var advancedScanWin = new AdvancedScanWindow(targetPlatformConfig);
            advancedScanWin.Owner = this;

            if (advancedScanWin.ShowDialog() != true) return;

            // 從這裡開始是真正的 ROM 掃描流程。
            _isScanningRoms = true;
            _isRomScanningForDeltaProtection = true;
            _scanLockedPlatformTag =
                "PLAT_" + (currentPlatform ?? string.Empty);

            // 🔒 掃描期間直接停用左側平台樹狀圖。
            // 不再讓使用者實際點選其他平台，因此不會發生
            // SelectedItemChanged → 切換平台 → 還原平台的來回流程。
            // 原本的 _isScanningRoms / 警告防護仍保留，作為程式內部的第二層保護。
            PlatformTreeView.IsEnabled = false;

            // 📢 掃描期間在下方狀態列持續告知使用者：左側平台樹狀圖暫時鎖定。
            TxtStatus.Text =
                "🔒 目前正在掃描 ROM，尤其是 MAME 掃描可能需要較長時間。請等待掃描完成後，再切換平台。";

            // 🎯 判斷是否為第四層 Softlist 裝置平台
            bool isSoftlistDevice = !string.IsNullOrEmpty(targetPlatformConfig.DeviceXmlPath);
            var isArcade = (targetPlatformConfig.Category == "大型電玩") && !isSoftlistDevice;

            List<string> activeFoldersToScan = advancedScanWin.TargetScanDirectories;
            QuickPlayCSharp.Models.Emulator assignedEmu = advancedScanWin.SelectedEmulator;
            List<string> customExtensions = advancedScanWin.FilteredExtensions;
            bool isMerge = advancedScanWin.IsMergeType;

            BtnScan.IsEnabled = false;
            ScanProgressBar.Visibility = Visibility.Visible;
            ScanProgressBar.Value = 0;

            try
            {
                // 🎯 效能優化第一步：只在全域清單中有任何項目的 SortWeight 為空時才執行補權重
                if (_allScannedRoms.Any(r => string.IsNullOrEmpty(r.SortWeight)))
                {
                    foreach (var rom in _allScannedRoms)
                    {
                        if (string.IsNullOrEmpty(rom.SortWeight))
                        {
                            if (rom.IsGroupParent)
                            {
                                rom.SortWeight = BuildSortWeight(rom.RomName, rom.Platform);
                            }
                            else if (rom.IsGroupChild && !string.IsNullOrEmpty(rom.GroupId))
                            {
                                var parent = _allScannedRoms.FirstOrDefault(p => p.IsGroupParent && p.GroupId == rom.GroupId);
                                string parentName = parent != null ? (parent.RomName ?? string.Empty) : (rom.ParentGroupName ?? string.Empty);
                                rom.SortWeight = BuildSortWeight(rom.RomName, rom.Platform, parentName);
                                rom.DisplayMargin = "24,0,0,0"; // 確保子項目的排版邊距正確
                            }
                            else
                            {
                                rom.SortWeight = BuildSortWeight(rom.RomName, rom.Platform);
                            }
                        }
                    }
                }
                // ====================================================================
                // 🌟【全新第四層 Softlist XML 掃描通道】
                // ====================================================================
                if (isSoftlistDevice)
                {
                    // ====================================================================
                    // 🌟【極速批次優化版】Softlist 完美對齊 MAME 架構
                    // ====================================================================
                    TxtStatus.Text = "🔒 正在解析 Softlist XML 軟體清單...（掃描中，請等待掃描完成後再切換平台）";
                    var softwareList = ParseSoftlistXml(targetPlatformConfig.DeviceXmlPath!);
                    string fileNameWithoutExt = Path.GetFileNameWithoutExtension(targetPlatformConfig.DeviceXmlPath!);

                    // 1. 建立高效率 O(1) 字典快取
                    var softGameDict = softwareList.ToDictionary(g => g.Name, StringComparer.OrdinalIgnoreCase);

                    HashSet<string> parentNamesToFlag = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    int foundCount = 0;
                    int totalDbCount = softwareList.Count;

                    string lostFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "Softlist", $"{fileNameWithoutExt}_lost.txt");
                    List<string> lostList = new List<string>();

                    // 2. 移除該平台舊的資料，避免重複累積。
                    // 注意：Softlist Scan 是「重建該平台」而不是增量追加，
                    // 因此不能在移除舊資料前建立 existingMameNames 再拿來跳過掃描。
                    // 否則原本已有資料時，所有既有 Softlist 都會被 continue，
                    // platformRoms 最後變成空清單，導致掃描後該平台被清空。
                    _allScannedRoms.RemoveAll(r => r.Platform.Equals(currentPlatform, StringComparison.OrdinalIgnoreCase));

                    List<GameRom> platformRoms = new List<GameRom>();

                    // 🎯 取得是否開啟合併模式
                    bool isSoftlistMerge = advancedScanWin.IsMergeType;

                    // 3. 第一階段：極速檔案配對迴圈 (使用暫存清單，不直接碰觸大庫)
                    foreach (var soft in softwareList)
                    {
                        string foundPath = "";

                        // 核心判斷邏輯
                        if (string.IsNullOrEmpty(soft.DiskName))
                        {
                            // 先找自身代號的 zip
                            foundPath = FindFileInDirectories(advancedScanWin.ArcadeRomDirectories, $"{soft.Name}.zip");

                            // 如果找不到，且「有開啟 isMerge 且有 ParentName」，才嘗試去抓 Parent 的 zip
                            if (string.IsNullOrEmpty(foundPath) && isSoftlistMerge && !string.IsNullOrEmpty(soft.ParentName))
                            {
                                foundPath = FindFileInDirectories(advancedScanWin.ArcadeRomDirectories, $"{soft.ParentName}.zip");
                            }

                            // 副檔名容錯比對
                            if (string.IsNullOrEmpty(foundPath) && customExtensions != null)
                            {
                                foreach (var ext in customExtensions)
                                {
                                    foundPath = FindFileInDirectories(advancedScanWin.ArcadeRomDirectories, $"{soft.Name}{ext}");
                                    if (!string.IsNullOrEmpty(foundPath)) break;
                                }
                            }

                            if (string.IsNullOrEmpty(foundPath))
                            {
                                foundPath = assignedEmu.ExecutablePath;
                            }
                        }
                        else
                        {
                            // 帶有 DiskName（需要 CHD 光碟/磁碟支援）
                            foundPath = FindFileInDirectories(advancedScanWin.ArcadeRomDirectories, $"{soft.Name}.zip");
                            if (string.IsNullOrEmpty(foundPath) && isSoftlistMerge && !string.IsNullOrEmpty(soft.ParentName))
                            {
                                foundPath = FindFileInDirectories(advancedScanWin.ArcadeRomDirectories, $"{soft.ParentName}.zip");
                            }

                            if (string.IsNullOrEmpty(foundPath))
                            {
                                List<string> targetChdPaths = new List<string>();

                                foreach (var baseDir in advancedScanWin.ArcadeChdDirectories)
                                {
                                    string selfFolder = Path.Combine(baseDir, soft.Name ?? string.Empty);
                                    if (Directory.Exists(selfFolder))
                                    {
                                        targetChdPaths.Add(selfFolder);
                                    }

                                    if (isSoftlistMerge && !string.IsNullOrEmpty(soft.ParentName))
                                    {
                                        string parentFolder = Path.Combine(baseDir, soft.ParentName);
                                        if (Directory.Exists(parentFolder) && !targetChdPaths.Contains(parentFolder))
                                        {
                                            targetChdPaths.Add(parentFolder);
                                        }
                                    }
                                }

                                foundPath = FindFileInDirectories(targetChdPaths, $"{soft.DiskName}.chd");

                                if (string.IsNullOrEmpty(foundPath))
                                {
                                    foundPath = assignedEmu.ExecutablePath;
                                }
                            }
                        }

                        // 配對成功後的處理
                        if (!string.IsNullOrEmpty(foundPath))
                        {
                            var newRom = new GameRom
                            {
                                RomName = string.IsNullOrEmpty(soft.Title) ? soft.Name ?? string.Empty : soft.Title,
                                RomPath = foundPath,
                                RomFileName = soft.Name ?? string.Empty,
                                MameName = soft.Name ?? string.Empty,
                                PublishYear = soft.Year ?? string.Empty,
                                Company = soft.Company ?? string.Empty,
                                AlternativeName = soft.AltTitle ?? string.Empty,
                                Platform = currentPlatform ?? string.Empty,
                                Emulator = assignedEmu,
                                IsSoftlist = true,
                                SoftlistPlatform = fileNameWithoutExt ?? string.Empty,
                            };

                            if (!string.IsNullOrEmpty(soft.ParentName))
                            {
                                parentNamesToFlag.Add(soft.ParentName);
                            }

                            platformRoms.Add(newRom);
                            foundCount++;
                        }
                        else
                        {
                            lostList.Add(soft.Name ?? string.Empty);
                        }
                    }

                    // 4. 掃描完成後立即依目前「遊戲名稱管理」設定套用名稱互換。
                    //    Window_Loaded 時才套用會造成：F5/重啟前看起來沒有互換。
                    //    Softlist 新建立的 GameRom 預設 IsNameExchanged=false，
                    //    因此這裡必須在加入總資料庫前直接套用。
                    if (_cachedGameAISettings != null &&
                        _cachedGameAISettings.RenameAction == "ChangeToLangName")
                    {
                        foreach (var rom in platformRoms)
                        {
                            bool hasLangDiff =
                                !string.IsNullOrWhiteSpace(rom.AlternativeName) &&
                                (
                                    string.IsNullOrWhiteSpace(rom.Language) ||
                                    !string.Equals(
                                        rom.Language,
                                        _cachedGameAISettings.TargetLanguage,
                                        StringComparison.OrdinalIgnoreCase)
                                );

                            if (hasLangDiff && !rom.IsNameExchanged)
                            {
                                string temp = rom.RomName ?? string.Empty;
                                rom.RomName = rom.AlternativeName;
                                rom.AlternativeName = temp;
                                rom.IsNameExchanged = true;
                            }
                        }
                    }

                    // 5. 輸出遺漏清單
                    try
                    {
                        string softlistDatsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "Softlist");
                        if (!Directory.Exists(softlistDatsDir))
                        {
                            Directory.CreateDirectory(softlistDatsDir);
                        }

                        if (!string.IsNullOrEmpty(targetPlatformConfig.DeviceXmlPath))
                        {
                            await File.WriteAllLinesAsync(lostFilePath, lostList);
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[Softlist Lost 檔寫入失敗]: {ex.Message}");
                    }

                    // 5. 第二階段：如果開啟自動分組，在記憶體中建立 Parent/Child 結構與容器
                    if (advancedScanWin.IsAutoGroupEnabled)
                    {
                        List<GameRom> finalProcessedRoms = new List<GameRom>();
                        List<GameRom> newContainers = new List<GameRom>();

                        // 找出有哪些 Parent 實際存在於這次掃到的清單中
                        var activeParents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var rom in platformRoms)
                        {
                            if (softGameDict.TryGetValue(rom.MameName, out var sInfo) && !string.IsNullOrEmpty(sInfo.ParentName))
                            {
                                activeParents.Add(sInfo.ParentName);
                            }
                        }

                        foreach (var rom in platformRoms)
                        {
                            bool isParentGroup = activeParents.Contains(rom.MameName ?? string.Empty);

                            if (isParentGroup)
                            {
                                // A. 將其升格為群組老大 (Parent)
                                rom.IsGroupParent = true;
                                rom.IsGroupChild = false;
                                rom.GroupId = rom.MameName;
                                rom.IsVisibleOnList = true;
                                rom.DisplayMargin = "0,0,0,0";
                                rom.RomFileName = rom.MameName ?? string.Empty;
                                rom.SortWeight = BuildSortWeight(rom.RomName, rom.Platform);
                                finalProcessedRoms.Add(rom);

                                // B. 同時複製一份作為群組內的子項目 (Child)，確保數量不漏勾
                                if (softGameDict.TryGetValue(rom.MameName ?? string.Empty, out var pInfo))
                                {
                                    var parentAsChild = new GameRom
                                    {
                                        RomName = rom.RomName ?? string.Empty,
                                        RomPath = rom.RomPath ?? string.Empty,
                                        MameName = rom.MameName ?? string.Empty,
                                        RomFileName = pInfo.Name ?? string.Empty,
                                        PublishYear = rom.PublishYear ?? string.Empty,
                                        Company = rom.Company ?? string.Empty,
                                        Language = rom.Language ?? string.Empty,
                                        GameType = rom.GameType ?? string.Empty,
                                        Emulator = rom.Emulator,
                                        Platform = rom.Platform ?? string.Empty,
                                        IsGroupChild = true,
                                        GroupId = rom.MameName ?? string.Empty,
                                        ParentGroupName = pInfo.Title ?? pInfo.Name ?? string.Empty,
                                        IsVisibleOnList = false,
                                        DisplayMargin = "24,0,0,0",
                                        SortWeight = BuildSortWeight(rom.RomName, rom.Platform, pInfo.Title ?? pInfo.Name ?? string.Empty)
                                    };
                                    finalProcessedRoms.Add(parentAsChild);
                                }
                            }
                            else if (softGameDict.TryGetValue(rom.MameName ?? string.Empty, out var childInfo) && !string.IsNullOrEmpty(childInfo.ParentName))
                            {
                                // C. 一般的 Clone 子項目
                                rom.IsGroupChild = true;
                                rom.GroupId = childInfo.ParentName;
                                rom.IsGroupParent = false;
                                rom.IsVisibleOnList = false;
                                rom.DisplayMargin = "24,0,0,0";
                                rom.RomFileName = childInfo.ParentName;

                                string parentTitle = childInfo.ParentName;
                                if (softGameDict.TryGetValue(childInfo.ParentName, out var parentGameInfo))
                                {
                                    parentTitle = string.IsNullOrEmpty(parentGameInfo.Title) ? parentGameInfo.Name : parentGameInfo.Title;
                                }

                                rom.ParentGroupName = parentTitle;
                                rom.SortWeight = BuildSortWeight(rom.RomName, rom.Platform, parentTitle);
                                finalProcessedRoms.Add(rom);
                            }
                            else
                            {
                                // D. 獨立遊戲
                                rom.IsGroupParent = false;
                                rom.IsGroupChild = false;
                                rom.IsVisibleOnList = true;
                                rom.DisplayMargin = "0,0,0,0";
                                rom.SortWeight = BuildSortWeight(rom.RomName, rom.Platform);
                                finalProcessedRoms.Add(rom);
                            }
                        }

                        platformRoms = finalProcessedRoms;
                    }
                    else
                    {
                        // 未開自動分組時的預設權重
                        foreach (var rom in platformRoms)
                        {
                            rom.IsVisibleOnList = true;
                            rom.DisplayMargin = "0,0,0,0";
                            rom.SortWeight = BuildSortWeight(rom.RomName, rom.Platform);
                        }
                    }

                    // 6. 批次加入總大庫並排序
                    _allScannedRoms.AddRange(platformRoms);
                    _allScannedRoms.Sort((x, y) => string.Compare(x.SortWeight ?? string.Empty, y.SortWeight ?? string.Empty, StringComparison.CurrentCulture));
                    BuildGroupIndex();
                    // 7. 完成掃描資料整理後，再一次完整寫入快取。
                    SanitizeAndFixGroups(); // 🎯 新增這行：掃描完畢立刻清洗；此方法已完整重建 SortWeight
                    BuildGroupIndex();
                    await SaveRomCacheToDiskAsync(fullSave: true);

                    ApplyDefaultSort();

                    /*RomDataGrid.ItemsSource = null;
                    RomDataGrid.ItemsSource = _allScannedRoms.FindAll(rom => rom.Platform.Equals(currentPlatform, StringComparison.OrdinalIgnoreCase));
                    RomDataGrid.Items.Refresh();
                    UpdatePlatformTreeView();
                    ReSelectPlatformNode(currentPlatform ?? string.Empty);*/

                    int missingCount = totalDbCount - foundCount;
                    string cleanPlatformName = (currentPlatform ?? string.Empty).Replace("-SL", "", StringComparison.OrdinalIgnoreCase);

                    MessageBox.Show($"[掃描診斷報告]\n" +
                                    $"平台類型：Softlist 裝置平台 ({cleanPlatformName})\n" +
                                    $"- XML 總共解析出：{totalDbCount} 筆\n" +
                                    $"- 實際成功配對並加入清單：{foundCount} 筆\n" +
                                    $"- 未能找到檔案的遺漏清單已存至：dats/Softlist 目錄",
                                    "掃描完成", MessageBoxButton.OK, MessageBoxImage.Information);

                    TxtStatus.Text = $"🔍 【Softlist XML 掃描】完畢！成功配對出 {foundCount} 款遊戲檔案，遺漏清單已輸出！";
                }
                else if (isArcade)
                {
                    string dbPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "mame_db.json");

                    var dbRoot = System.Text.Json.JsonSerializer.Deserialize<MameDbRoot>(File.ReadAllText(dbPath));
                    var mameGames = dbRoot?.Games ?? new List<MameGameInfo>();

                    // 1. 建立高效率 O(1) 字典快取
                    var mameGameDict = mameGames.ToDictionary(g => g.Name, StringComparer.OrdinalIgnoreCase);

                    int foundCount = 0;
                    int totalDbCount = mameGames.Count(g => !g.IsBios && !g.IsDevice && g.IsRunnable);

                    string lostFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "mame_lost.txt");
                    List<string> lostlist = new List<string>();

                    var existingPaths = new HashSet<string>(_allScannedRoms.Select(r => r.RomPath), StringComparer.OrdinalIgnoreCase);
                    var existingMameNames = new HashSet<string>(_allScannedRoms.Where(r => r.Platform.Equals(currentPlatform, StringComparison.OrdinalIgnoreCase)).Select(r => r.MameName), StringComparer.OrdinalIgnoreCase);

                    // 2. 移除該平台舊的資料，避免重複累積
                    _allScannedRoms.RemoveAll(r => r.Platform.Equals(currentPlatform, StringComparison.OrdinalIgnoreCase));

                    List<GameRom> platformRoms = new List<GameRom>();

                    // 3. 第一階段：極速檔案配對迴圈 (完全避開慢速搜尋)
                    foreach (var game in mameGames)
                    {
                        if (game.IsBios || game.IsDevice || !game.IsRunnable) continue;

                        string foundPath = "";
                        string targetName = (isMerge && game.Source != "") ? game.Source : game.Name;

                        if (game.NoROMDISK)
                        {
                            foundPath = assignedEmu.ExecutablePath;
                        }
                        else if (string.IsNullOrEmpty(game.DiskName))
                        {
                            foundPath = FindFileInDirectories(advancedScanWin.ArcadeRomDirectories, $"{targetName}.zip");
                            if (string.IsNullOrEmpty(foundPath) && game.IsAllNoDump)
                            {
                                foundPath = assignedEmu.ExecutablePath;
                            }
                        }
                        else
                        {
                            foundPath = FindFileInDirectories(advancedScanWin.ArcadeRomDirectories, $"{targetName}.zip");

                            if (string.IsNullOrEmpty(foundPath))
                            {
                                List<string> targetChdPaths = new List<string>();
                                foreach (var baseDir in advancedScanWin.ArcadeChdDirectories)
                                {
                                    string subFolder = (advancedScanWin.IsChdMergeType && !string.IsNullOrEmpty(game.Source))
                                                        ? game.Source
                                                        : game.Name;

                                    string fullChdPath = Path.Combine(baseDir, subFolder);
                                    if (Directory.Exists(fullChdPath))
                                    {
                                        targetChdPaths.Add(fullChdPath);
                                    }
                                }

                                foundPath = FindFileInDirectories(targetChdPaths, $"{game.DiskName}.chd");
                                if (string.IsNullOrEmpty(foundPath) && game.IsAllNoDump)
                                {
                                    foundPath = assignedEmu.ExecutablePath;
                                }
                            }
                        }

                        if (!string.IsNullOrEmpty(foundPath))
                        {
                            var newRom = new GameRom
                            {
                                RomName = game.Title,
                                RomPath = foundPath,
                                MameName = game.Name,
                                RomFileName = !string.IsNullOrEmpty(game.ParentName) ? game.ParentName : game.Name,
                                PublishYear = game.Year,
                                Company = game.Company,
                                Language = game.Language,
                                GameType = game.Type,
                                Emulator = assignedEmu,
                                Platform = currentPlatform ?? string.Empty
                            };

                            platformRoms.Add(newRom);
                            foundCount++;
                        }
                        else
                        {
                            lostlist.Add(game.Name);
                        }
                    }
                    File.WriteAllLines(lostFilePath, lostlist);

                    // 4. 第二階段：如果開啟自動分組，利用 O(1) 字典在記憶體中瞬間完成血緣建構
                    if (advancedScanWin.IsAutoGroupEnabled)
                    {
                        // 建立本平台 MameName -> Rom 物件的對應字典

                        // 找出有哪些 Parent 代號實際存在於這次掃到的清單中
                        var activeParents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var rom in platformRoms)
                        {
                            if (mameGameDict.TryGetValue(rom.MameName, out var gInfo) && !string.IsNullOrEmpty(gInfo.ParentName))
                            {
                                activeParents.Add(gInfo.ParentName);
                            }
                        }

                        List<GameRom> finalProcessedRoms = new List<GameRom>();

                        foreach (var rom in platformRoms)
                        {
                            // 檢查這款遊戲是否為某個群組的 Parent (老大)
                            bool isParentGroup = activeParents.Contains(rom.MameName ?? string.Empty);

                            if (isParentGroup)
                            {
                                // A. 將其升格為群組老大
                                rom.IsGroupParent = true;
                                rom.IsGroupChild = false;
                                rom.GroupId = rom.MameName;
                                rom.IsVisibleOnList = true;
                                rom.DisplayMargin = "0,0,0,0";
                                rom.RomFileName = rom.MameName ?? string.Empty;
                                rom.SortWeight = BuildSortWeight(rom.RomName, rom.Platform);
                                finalProcessedRoms.Add(rom);

                                // B. 同時複製一份作為群組內的子項目 (Child)，確保數量不漏勾
                                if (mameGameDict.TryGetValue(rom.MameName ?? string.Empty, out var pInfo))
                                {
                                    var parentAsChild = new GameRom
                                    {
                                        RomName = rom.RomName ?? string.Empty,
                                        RomPath = rom.RomPath ?? string.Empty,
                                        MameName = rom.MameName ?? string.Empty,
                                        RomFileName = pInfo.Name ?? string.Empty,
                                        PublishYear = rom.PublishYear,
                                        Company = rom.Company ?? string.Empty,
                                        Language = rom.Language ?? string.Empty,
                                        GameType = rom.GameType ?? string.Empty,
                                        Emulator = rom.Emulator,
                                        Platform = rom.Platform ?? string.Empty,
                                        IsGroupChild = true,
                                        GroupId = rom.MameName ?? string.Empty,
                                        ParentGroupName = pInfo.Title ?? string.Empty,
                                        IsVisibleOnList = false,
                                        DisplayMargin = "24,0,0,0",
                                        SortWeight = BuildSortWeight(rom.RomName, rom.Platform, pInfo.Title ?? string.Empty)
                                    };
                                    finalProcessedRoms.Add(parentAsChild);
                                }
                            }
                            else if (mameGameDict.TryGetValue(rom.MameName ?? string.Empty, out var childInfo) && !string.IsNullOrEmpty(childInfo.ParentName))
                            {
                                // C. 一般的 Clone 子項目
                                rom.IsGroupChild = true;
                                rom.GroupId = childInfo.ParentName;
                                rom.IsGroupParent = false;
                                rom.IsVisibleOnList = false;
                                rom.DisplayMargin = "24,0,0,0";
                                rom.RomFileName = childInfo.ParentName;

                                // 嘗試從字典找出老大的標題
                                string parentTitle = childInfo.ParentName;
                                if (mameGameDict.TryGetValue(childInfo.ParentName, out var parentGameInfo))
                                {
                                    parentTitle = parentGameInfo.Title;
                                }

                                rom.ParentGroupName = parentTitle;
                                rom.SortWeight = BuildSortWeight(rom.RomName, rom.Platform, parentTitle);
                                finalProcessedRoms.Add(rom);
                            }
                            else
                            {
                                // D. 獨立遊戲
                                rom.IsGroupParent = false;
                                rom.IsGroupChild = false;
                                rom.IsVisibleOnList = true;
                                rom.DisplayMargin = "0,0,0,0";
                                rom.SortWeight = BuildSortWeight(rom.RomName, rom.Platform);
                                finalProcessedRoms.Add(rom);
                            }
                        }

                        platformRoms = finalProcessedRoms;
                    }
                    else
                    {
                        // 未開自動分組時的預設權重
                        foreach (var rom in platformRoms)
                        {
                            rom.IsVisibleOnList = true;
                            rom.DisplayMargin = "0,0,0,0";
                            rom.SortWeight = BuildSortWeight(rom.RomName, rom.Platform);
                        }
                    }

                    // 5. 批次加入總大庫並排序
                    _allScannedRoms.AddRange(platformRoms);
                    _allScannedRoms.Sort((x, y) => string.Compare(x.SortWeight ?? string.Empty, y.SortWeight ?? string.Empty, StringComparison.CurrentCulture));
                    BuildGroupIndex();

                    // 6. 完成掃描資料整理後，再一次完整寫入快取。
                    SanitizeAndFixGroups(); // 🎯 新增這行：掃描完畢立刻清洗；此方法已完整重建 SortWeight
                    BuildGroupIndex();
                    await SaveRomCacheToDiskAsync(fullSave: true);

                    ApplyDefaultSort();

                    /*RomDataGrid.ItemsSource = null;
                    RomDataGrid.ItemsSource = _allScannedRoms.FindAll(rom => rom.Platform.Equals(currentPlatform, StringComparison.OrdinalIgnoreCase));
                    RomDataGrid.Items.Refresh();
                    UpdatePlatformTreeView();
                    ReSelectPlatformNode(currentPlatform);*/

                    int missingCount = totalDbCount - foundCount;
                    TxtStatus.Text = $"🔒 資料庫有 {totalDbCount} 款遊戲，掃描出 {foundCount} 款遊戲，有 {missingCount} 款遊戲未能找到遊戲檔。（掃描中，請等待掃描完成後再切換平台）";

                    string cleanPlatformName = (currentPlatform ?? string.Empty).Replace("-SL", "", StringComparison.OrdinalIgnoreCase);

                    MessageBox.Show($"[掃描診斷報告]\n" +
                                    $"平台類型：大型電玩 Arcade ({cleanPlatformName})\n" +
                                    $"- 資料庫總遊戲數：{totalDbCount} 筆\n" +
                                    $"- 實際成功配對並加入清單：{foundCount} 筆\n" +
                                    $"- 未能找到檔案的遺漏清單已存至：dats/mame_lost.txt",
                                    "掃描完成", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    // ====================================================================
                    // 🌟 一般平台：重新掃描採「資料移植」模式
                    //
                    // 使用者只是搬動 / 更換遊戲資料夾，不應該因為 RomPath 改變而
                    // 把 Favorite、Series、Completed、使用者修改資料與 Group 全部洗掉。
                    //
                    // 這裡先保存本平台舊資料，再重新掃描實際檔案；最後依：
                    //   ① Platform Basic DB
                    //   ② 舊 GameRom（使用者狀態）
                    //   ③ Group Recovery
                    // 重建本平台。
                    // ====================================================================
                    var oldPlatformRoms = _allScannedRoms
                        .Where(r => string.Equals(r.Platform, currentPlatform, StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    var oldGroups = CaptureGeneralPlatformGroups(oldPlatformRoms);
                    var recoveryBeforeScan = LoadPlatformGroupRecoveryDatabase(currentPlatform ?? string.Empty);

                    // 本次掃描的「新增數量」要以掃描前的 _allScannedRoms 為準。
                    // existingPlatformPaths：原本就存在的實際 ROM 路徑，只用來判斷是否為新遊戲。
                    // scannedPaths：本次掃描內部去重，避免同一檔案被多個資料夾 / 掃描規則加入兩次。
                    var existingPlatformPaths = new HashSet<string>(
                        oldPlatformRoms
                            .Where(r => !string.IsNullOrWhiteSpace(r.RomPath))
                            .Select(r => r.RomPath),
                        StringComparer.OrdinalIgnoreCase);
                    var scannedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var scannedPlatformRoms = new List<GameRom>();
                    int newCount = 0;
                    int skipCount = 0;

                    if (advancedScanWin.IsManualMode)
                    {
                        // ====================================================================
                        // ⭐ 手動增加 ROM：增量加入，不是「重建平台」
                        //
                        // 手動模式的用途是「在目前平台保留舊資料的前提下，再加入指定遊戲」。
                        // 因此先把目前平台的舊資料完整帶入本次結果，再只加入真正不存在的新檔案。
                        //
                        // 這樣按「確定新增」時：
                        //   ① 舊遊戲全部保留。
                        //   ② 已存在的 ROM 直接 bypass。
                        //   ③ 新 ROM 才建立 GameRom 並計入 newCount。
                        //   ④ 後續仍走既有 Platform Basic DB / 使用者資料 / Group Recovery。
                        // ====================================================================
                        TxtStatus.Text = $"🔒 正在手動裝填選取的【{advancedScanWin.SelectedManualRomPaths.Count}】款遊戲檔案...（掃描中，請等待掃描完成後再切換平台）";
                        ScanProgressBar.Value = 20;

                        // 先保留目前平台所有舊資料。
                        // Group Parent 雖然是容器，也必須一併保留，後面的 Group Recovery 會重新整理其狀態。
                        scannedPlatformRoms.AddRange(oldPlatformRoms);

                        // 舊平台已有的實際路徑視為「已存在」，手動再次選到時直接 bypass。
                        foreach (var oldRom in oldPlatformRoms)
                        {
                            if (!string.IsNullOrWhiteSpace(oldRom.RomPath))
                                scannedPaths.Add(oldRom.RomPath);
                        }

                        foreach (string file in advancedScanWin.SelectedManualRomPaths)
                        {
                            if (!File.Exists(file))
                                continue;

                            if (!scannedPaths.Add(file))
                            {
                                // 這個檔案已存在於目前平台，或本次手動清單重複選取。
                                skipCount++;
                                continue;
                            }

                            var fileName = Path.GetFileNameWithoutExtension(file);
                            string ext = Path.GetExtension(file).ToLower();

                            if (string.IsNullOrEmpty(fileName)) fileName = Path.GetFileName(file);

                            var newRom = new GameRom(
                                romName: fileName,
                                romPath: file,
                                extension: ext,
                                platform: currentPlatform ?? string.Empty);
                            newRom.RomFileName = fileName;
                            newRom.Emulator = assignedEmu;
                            newRom.GameType = "";
                            newRom.Language = "";

                            scannedPlatformRoms.Add(newRom);
                            newCount++;
                        }
                        ScanProgressBar.Value = 100;
                    }
                    else
                    {
                        RomScanner scanner = new RomScanner();

                        foreach (var directory in activeFoldersToScan)
                        {
                            TxtStatus.Text = $"🔒 正在全自動掃描目錄: {directory}...（掃描中，請等待掃描完成後再切換平台）";
                            var folderRoms = await scanner.ScanDirectoryAsync(
                                directory,
                                customExtensions ?? new List<string>(),
                                currentPlatform ?? string.Empty);

                            foreach (var rom in folderRoms)
                            {
                                if (!scannedPaths.Add(rom.RomPath))
                                {
                                    skipCount++;
                                    continue;
                                }

                                rom.Emulator = assignedEmu;
                                scannedPlatformRoms.Add(rom);
                                if (!existingPlatformPaths.Contains(rom.RomPath))
                                    newCount++;
                            }

                            if (customExtensions != null &&
                                customExtensions.Any(ext =>
                                    string.IsNullOrWhiteSpace(ext) ||
                                    ext == "." ||
                                    ext.Equals("noext", StringComparison.OrdinalIgnoreCase)))
                            {
                                try
                                {
                                    if (Directory.Exists(directory))
                                    {
                                        var allFiles = Directory.GetFiles(
                                            directory,
                                            "*.*",
                                            SearchOption.AllDirectories);

                                        foreach (var file in allFiles)
                                        {
                                            if (!string.IsNullOrEmpty(Path.GetExtension(file)))
                                                continue;

                                            if (!scannedPaths.Add(file))
                                            {
                                                skipCount++;
                                                continue;
                                            }

                                            string fileName = Path.GetFileName(file);
                                            if (string.IsNullOrEmpty(fileName))
                                                continue;

                                            var newRom = new GameRom(
                                                romName: fileName,
                                                romPath: file,
                                                extension: "",
                                                platform: currentPlatform ?? string.Empty);
                                            newRom.RomFileName = fileName;
                                            newRom.Emulator = assignedEmu;

                                            scannedPlatformRoms.Add(newRom);
                                            if (!existingPlatformPaths.Contains(file))
                                                newCount++;
                                        }
                                    }
                                }
                                catch (Exception ex)
                                {
                                    Debug.WriteLine($"[無副檔名掃描容錯]: {ex.Message}");
                                }
                            }
                        }
                    }

                    // ====================================================================
                    // 🌟 重新掃描後的資料移植
                    // ====================================================================
                    await LoadAndApplyGeneralPlatformDataAsync(
                        currentPlatform ?? string.Empty,
                        scannedPlatformRoms,
                        oldPlatformRoms,
                        oldGroups);

                    // recoveryBeforeScan 只是確保舊版「已解散群組」仍然可被合併；
                    // LoadAndApplyGeneralPlatformDataAsync 會重新載入並更新正式 recovery。
                    _ = recoveryBeforeScan;

                    // 本平台正式替換；其他平台完全不動。
                    // 一般平台自動掃描採「增量合併」：本次掃描結果必須包含掃描前
                    // 的所有舊資料，再追加新掃描到的 ROM。這裡再做最後一道防護，
                    // 避免任何掃描分支漏掉舊資料而造成「只剩本次掃到的檔案」。
                    if (!advancedScanWin.IsManualMode)
                    {
                        var mergedPaths = new HashSet<string>(
                            scannedPlatformRoms
                                .Where(r => !string.IsNullOrWhiteSpace(r.RomPath))
                                .Select(r => r.RomPath),
                            StringComparer.OrdinalIgnoreCase);

                        foreach (var oldRom in oldPlatformRoms)
                        {
                            if (string.IsNullOrWhiteSpace(oldRom.RomPath) ||
                                mergedPaths.Contains(oldRom.RomPath))
                                continue;

                            scannedPlatformRoms.Add(oldRom);
                            mergedPaths.Add(oldRom.RomPath);
                        }
                    }

                    _allScannedRoms.RemoveAll(r =>
                        string.Equals(r.Platform, currentPlatform, StringComparison.OrdinalIgnoreCase));
                    _allScannedRoms.AddRange(scannedPlatformRoms);

                    SanitizeAndFixGroups();
                    EnsureSortWeights();
                    BuildGroupIndex();

                    _allScannedRoms.Sort((x, y) =>
                        string.Compare(
                            x.SortWeight ?? string.Empty,
                            y.SortWeight ?? string.Empty,
                            StringComparison.CurrentCulture));

                    await SaveRomCacheToDiskAsync(fullSave: true);
                    ApplyDefaultSort();

                    string scanTypeStr =
                        advancedScanWin.IsManualMode
                            ? "精準手動挑選"
                            : "資料夾全自動掃描";

                    // 與目前平台狀態列使用相同的計數來源：
                    // fullScope 包含所有 Child（不論展開/收合），
                    // GetFileCountForScope 只扣除 Group Parent。
                    int scanFoundCount = GetFileCountForScope(
                        _allScannedRoms.FindAll(r =>
                            r.Platform.Equals(
                                currentPlatform,
                                StringComparison.OrdinalIgnoreCase)));

                    MessageBox.Show(
                        $"[掃描診斷報告]\n" +
                        $"平台名稱：{currentPlatform}\n" +
                        $" - 掃描模式：{scanTypeStr}\n" +
                        $" - 本次掃描找到：{scanFoundCount} 筆\n" +
                        $" - 本次新增遊戲：{newCount} 筆\n" +
                        $" - 掃描過程跳過重複檔案：{skipCount} 筆\n" +
                        $" - 已套用平台基本資料 / 舊使用者資料 / 群組恢復規則。",
                        "掃描完成",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);

                    TxtStatus.Text =
                        $"🔍 【{scanTypeStr}】完畢！本次新增 {newCount} 筆遊戲，跳過重複 {skipCount} 筆，並已依檔名自動恢復既有資料與群組。";

                    RefreshListKeepSearchMode();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"掃描或新增時發生錯誤: {ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnScan.IsEnabled = true;
                ScanProgressBar.Visibility = Visibility.Collapsed;

                // 掃描完成、失敗或例外後解除平台切換鎖。
                _isScanningRoms = false;
                _isRomScanningForDeltaProtection = false;
                _scanLockedPlatformTag = string.Empty;
                _isRestoringScanLockedPlatformSelection = false;

                // 🔓 掃描結束後重新啟用左側平台樹狀圖。
                PlatformTreeView.IsEnabled = true;
            }
        }
        private void EnsureSortWeights()
        {
            // ⭐ SortWeight 現在有統一格式，任何需要補正的地方都直接完整重建。
            RebuildAllSortWeights();
        }
        private async void CheckBox_Click(object? sender, RoutedEventArgs e)
        {
            await SaveRomCacheToDiskAsync();
        }

        private async void RomDataGrid_CellEditEnding(object? sender, System.Windows.Controls.DataGridCellEditEndingEventArgs e)
        {
            if (System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.Escape))
            {
                var activeTextBox = e.EditingElement as System.Windows.Controls.TextBox
                                    ?? FindVisualChild<System.Windows.Controls.TextBox>(e.EditingElement);

                if (activeTextBox != null) activeTextBox.Text = _editingCellOriginalValue;

                TxtStatus.Text = "↩️ 偵測到您按下 ESC，已透過記憶體雙重快取物理還原原始數值！";
                return;
            }

            // 🎯【新增】精準攔截「遊戲名稱」欄位被清空時的邏輯
            if (e.Column.Header?.ToString() == "遊戲名稱" && e.Row.Item is GameRom editingRom)
            {
                var activeTextBox = e.EditingElement as System.Windows.Controls.TextBox
                                    ?? FindVisualChild<System.Windows.Controls.TextBox>(e.EditingElement);

                if (activeTextBox != null && string.IsNullOrWhiteSpace(activeTextBox.Text))
                {
                    if (!editingRom.IsNameExchanged)
                    {
                        // 情況 A：IsNameExchanged == false，從暫存的原始字串（或備份）回復原本文字
                        editingRom.RomName = !string.IsNullOrEmpty(_editingCellOriginalValue)
                            ? _editingCellOriginalValue
                            : editingRom.RomName; // 保險防線

                        activeTextBox.Text = editingRom.RomName;
                        TxtStatus.Text = "⚠️ 遊戲名稱不可為空白，已自動為您回復原本的文字。";
                    }
                    else
                    {
                        // 情況 B：IsNameExchanged == true，將 RomName 填成 AlternativeName，AlternativeName 清空，IsNameExchanged 改成 false
                        editingRom.RomName = editingRom.AlternativeName;
                        editingRom.AlternativeName = string.Empty;
                        editingRom.IsNameExchanged = false;

                        activeTextBox.Text = editingRom.RomName;
                        TxtStatus.Text = "🔄 偵測到名稱清單已切換，已自動將備用名稱扶正為主要名稱。";
                    }
                }

                // 🎯【排序鍵統一重建】
                // 名稱、公司、類型、平台、模擬器等任何欄位修改後，
                // 都重新計算 Parent / Child 的全部 Sort*，避免排序鍵殘留舊值。
                RebuildAllSortWeights();
            }
            if (e.Column.Header?.ToString() == "檔案路徑" && e.Row.Item is GameRom pathEditingRom)
            {
                string romFileNameTemp =
                    Path.GetFileNameWithoutExtension(pathEditingRom.RomPath);

                if (!string.IsNullOrWhiteSpace(romFileNameTemp))
                {
                    pathEditingRom.RomFileName = romFileNameTemp;
                }
            }

            if (_isEditingMode) return;

            await Dispatcher.InvokeAsync(async () =>
            {
                await SaveRomCacheToDiskAsync();

                if (RomDataGrid.ItemsSource != null)
                {
                    foreach (var rom in _allScannedRoms)
                    {
                        if (rom.IsGroupParent)
                        {
                            var children = _allScannedRoms.Where(c => c.GroupId == rom.GroupId && c.IsGroupChild);
                            foreach (var child in children)
                            {
                                child.IsVisibleOnList = rom.IsGroupExpanded;
                            }
                        }
                    }

                    // 編輯資料後維持目前使用者的排序方式，不再強制跳回「遊戲名稱」。
                    ApplyDefaultSort();
                }
            });
        }

        // ====================================================================
        // 💾【中央萬能存檔隔離核心】：全專案唯一最高權限寫入大門
        // ====================================================================
        private string GetRomChangeKey(GameRom rom)
        {
            string kind = rom.IsGroupChild ? "Child" : rom.IsGroupParent ? "Parent" : "Game";
            return string.Join("|", rom.Platform ?? string.Empty, rom.RomPath ?? string.Empty, rom.MameName ?? string.Empty, rom.GroupId ?? string.Empty, kind);
        }

        private string ComputeRomFingerprint(GameRom rom)
        {
            // ================================================================
            // 💾 rom_changes 第一階段修正：Fingerprint 只追蹤「真正資料」
            //
            // 以前把 UI / 排序衍生欄位也放進 Fingerprint：
            //   IsGroupExpanded
            //   IsVisibleOnList
            //   DisplayMargin
            //   SortWeight / SortGameType / SortLanguage / ...
            //
            // 這些欄位會因為排序、Refresh、Group 展開狀態等正常 UI
            // 操作而改變。只改少數 ROM 時，這會讓整個平台大量 ROM
            // 被誤判成 Update，進而全部寫進 rom_changes.json。
            //
            // 本階段只移除這些「UI / Sort 衍生欄位」，暫時不改
            // RomChangeRecord 的完整 Rom 儲存格式。
            // ================================================================

            // 名稱互換只是 UI 顯示狀態；Fingerprint 一律使用「實際語意」的
            // RomName / AlternativeName，避免開啟「遊戲名稱與譯名互換」後，
            // 編輯畫面上的譯名被誤認成 RomName 的資料修改。
            string semanticRomName = rom.IsNameExchanged
                ? (rom.AlternativeName ?? string.Empty)
                : (rom.RomName ?? string.Empty);
            string semanticAlternativeName = rom.IsNameExchanged
                ? (rom.RomName ?? string.Empty)
                : (rom.AlternativeName ?? string.Empty);

            string value = string.Join("\u001F",
                semanticRomName,
                semanticAlternativeName,
                rom.RomPath ?? string.Empty,
                rom.RomFileName ?? string.Empty,
                rom.MameName ?? string.Empty,
                rom.PublishYear ?? string.Empty,
                rom.Company ?? string.Empty,
                rom.GameType ?? string.Empty,
                rom.Language ?? string.Empty,
                rom.Series ?? string.Empty,
                rom.Comment ?? string.Empty,
                rom.MaxPlayers.ToString(),
                rom.IsFavorite,
                rom.IsExecutable,
                rom.Is18Plus,
                rom.IsCompleted,
                rom.Parameters ?? string.Empty,
                rom.Platform ?? string.Empty,
                rom.Emulator?.EmulatorName ?? string.Empty,
                rom.IsGroupParent,
                rom.IsGroupChild,
                rom.GroupId ?? string.Empty,
                rom.ParentGroupName ?? string.Empty,
                rom.IsFileMissing,
                rom.IsSoftlist,
                rom.SoftlistPlatform ?? string.Empty);

            return Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        }

        // 只追蹤與 ComputeRomFingerprint 相同的真正資料欄位。
        // UI / Sort 欄位刻意不列入 Delta。
        private static readonly string[] RomChangeTrackedProperties =
        {
            nameof(GameRom.RomName),
            nameof(GameRom.AlternativeName),
            nameof(GameRom.RomPath),
            nameof(GameRom.RomFileName),
            nameof(GameRom.MameName),
            nameof(GameRom.PublishYear),
            nameof(GameRom.Company),
            nameof(GameRom.GameType),
            nameof(GameRom.Language),
            nameof(GameRom.Series),
            nameof(GameRom.Comment),
            nameof(GameRom.MaxPlayers),
            nameof(GameRom.IsFavorite),
            nameof(GameRom.IsExecutable),
            nameof(GameRom.Is18Plus),
            nameof(GameRom.IsCompleted),
            nameof(GameRom.Parameters),
            nameof(GameRom.Platform),
            nameof(GameRom.Emulator),
            nameof(GameRom.IsGroupParent),
            nameof(GameRom.IsGroupChild),
            nameof(GameRom.GroupId),
            nameof(GameRom.ParentGroupName),
            nameof(GameRom.IsFileMissing),
            nameof(GameRom.IsSoftlist),
            nameof(GameRom.SoftlistPlatform),
            nameof(GameRom.IsNameExchanged)
        };

        private static string SerializeTrackedPropertyValue(object? value)
        {
            return System.Text.Json.JsonSerializer.Serialize(
                value,
                new System.Text.Json.JsonSerializerOptions
                {
                    ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles
                });
        }

        private static Dictionary<string, string> CaptureRomChangeSnapshot(GameRom rom)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (string propertyName in RomChangeTrackedProperties)
            {
                var property = typeof(GameRom).GetProperty(propertyName);
                if (property == null || !property.CanRead)
                    continue;

                result[propertyName] =
                    SerializeTrackedPropertyValue(property.GetValue(rom));
            }

            return result;
        }

        private static Dictionary<string, System.Text.Json.JsonElement> BuildRomDelta(
            GameRom rom,
            Dictionary<string, string> baseline)
        {
            var changes =
                new Dictionary<string, System.Text.Json.JsonElement>(StringComparer.OrdinalIgnoreCase);

            // ================================================================
            // ⭐ 名稱互換模式的 Delta 必須以「語意欄位」比較
            //
            // UI 開啟「遊戲名稱與譯名互換」時：
            //     記憶體 RomName         = 譯名（顯示中的遊戲名稱）
            //     記憶體 AlternativeName  = 原始遊戲名稱
            //
            // 使用者編輯「遊戲名稱」其實是在修改 AlternativeName。
            // 如果直接用目前記憶體屬性比較，就會把它寫成 RomName 變更。
            // F5 Merge 後便可能再次套用名稱交換，造成兩邊名稱錯亂。
            //
            // 因此這裡先把 current / baseline 都還原成固定語意：
            //     RomName        = 原始遊戲名稱
            //     AlternativeName = 譯名/別名
            // 再產生 Delta。
            // IsNameExchanged 是 UI 狀態，不寫入 rom_changes.json。
            // ================================================================

            string currentRomName = rom.IsNameExchanged
                ? (rom.AlternativeName ?? string.Empty)
                : (rom.RomName ?? string.Empty);
            string currentAlternativeName = rom.IsNameExchanged
                ? (rom.RomName ?? string.Empty)
                : (rom.AlternativeName ?? string.Empty);

            foreach (string propertyName in RomChangeTrackedProperties)
            {
                if (string.Equals(propertyName, nameof(GameRom.IsNameExchanged),
                    StringComparison.OrdinalIgnoreCase))
                {
                    // 名稱互換只由 GameNameSettings 決定，不保存到 Delta。
                    continue;
                }

                var property = typeof(GameRom).GetProperty(propertyName);
                if (property == null || !property.CanRead)
                    continue;

                string currentJson;
                if (string.Equals(propertyName, nameof(GameRom.RomName),
                    StringComparison.OrdinalIgnoreCase))
                {
                    currentJson = SerializeTrackedPropertyValue(currentRomName);
                }
                else if (string.Equals(propertyName, nameof(GameRom.AlternativeName),
                    StringComparison.OrdinalIgnoreCase))
                {
                    currentJson = SerializeTrackedPropertyValue(currentAlternativeName);
                }
                else
                {
                    currentJson = SerializeTrackedPropertyValue(property.GetValue(rom));
                }

                string baselineJson;
                if (string.Equals(propertyName, nameof(GameRom.RomName),
                    StringComparison.OrdinalIgnoreCase))
                {
                    string baselineRomName = baseline.TryGetValue(
                        nameof(GameRom.RomName), out var rawRomName)
                        ? DeserializeTrackedString(rawRomName)
                        : string.Empty;
                    string baselineAlternativeName = baseline.TryGetValue(
                        nameof(GameRom.AlternativeName), out var rawAlternativeName)
                        ? DeserializeTrackedString(rawAlternativeName)
                        : string.Empty;
                    bool baselineExchanged = baseline.TryGetValue(
                        nameof(GameRom.IsNameExchanged), out var rawExchanged) &&
                        DeserializeTrackedBool(rawExchanged);

                    string semanticBaselineRomName = baselineExchanged
                        ? baselineAlternativeName
                        : baselineRomName;
                    baselineJson = SerializeTrackedPropertyValue(semanticBaselineRomName);
                }
                else if (string.Equals(propertyName, nameof(GameRom.AlternativeName),
                    StringComparison.OrdinalIgnoreCase))
                {
                    string baselineRomName = baseline.TryGetValue(
                        nameof(GameRom.RomName), out var rawRomName)
                        ? DeserializeTrackedString(rawRomName)
                        : string.Empty;
                    string baselineAlternativeName = baseline.TryGetValue(
                        nameof(GameRom.AlternativeName), out var rawAlternativeName)
                        ? DeserializeTrackedString(rawAlternativeName)
                        : string.Empty;
                    bool baselineExchanged = baseline.TryGetValue(
                        nameof(GameRom.IsNameExchanged), out var rawExchanged) &&
                        DeserializeTrackedBool(rawExchanged);

                    string semanticBaselineAlternativeName = baselineExchanged
                        ? baselineRomName
                        : baselineAlternativeName;
                    baselineJson = SerializeTrackedPropertyValue(semanticBaselineAlternativeName);
                }
                else if (!baseline.TryGetValue(propertyName, out string? storedBaselineJson))
                {
                    baselineJson = string.Empty;
                }
                else
                {
                    baselineJson = storedBaselineJson;
                }

                if (!string.Equals(currentJson, baselineJson, StringComparison.Ordinal))
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(currentJson);
                    changes[propertyName] = doc.RootElement.Clone();
                }
            }

            return changes;
        }

        private static string DeserializeTrackedString(string json)
        {
            try
            {
                return System.Text.Json.JsonSerializer.Deserialize<string>(json) ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static bool DeserializeTrackedBool(string json)
        {
            try
            {
                return System.Text.Json.JsonSerializer.Deserialize<bool>(json);
            }
            catch
            {
                return false;
            }
        }

        private void RebuildRomChangeBaseline()
        {
            _romBaselineFingerprints.Clear();
            _romBaselineSnapshots.Clear();

            foreach (var rom in _allScannedRoms)
            {
                string key = GetRomChangeKey(rom);
                _romBaselineFingerprints[key] = ComputeRomFingerprint(rom);
                _romBaselineSnapshots[key] = CaptureRomChangeSnapshot(rom);
            }

            _pendingRomChanges.Clear();
            _romChangeBaselineReady = true;
        }

        private void ClearRomChangesFile()
        {
            try { if (File.Exists(_romChangesPath)) File.Delete(_romChangesPath); } catch (Exception ex) { Debug.WriteLine($"[rom_changes] 刪除失敗：{ex.Message}"); }
        }

        private async Task<bool> WriteRomChangesAsync()
        {
            string tempPath = _romChangesPath + ".tmp";
            string backupPath = _romChangesPath + ".bak";

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_romChangesPath)!);

                // 先把 Dictionary 複製成 snapshot，背景序列化期間不再直接讀取
                // 可能同時被 UI 修改的 _pendingRomChanges。
                var recordsSnapshot = _pendingRomChanges.Values
                    .Select(r => new RomChangeRecord
                    {
                        Action = r.Action,
                        Key = r.Key,
                        Rom = r.Rom,
                        Changes = r.Changes == null
                            ? null
                            : new Dictionary<string, System.Text.Json.JsonElement>(r.Changes)
                    })
                    .ToList();

                string json = await Task.Run(() =>
                    System.Text.Json.JsonSerializer.Serialize(
                        recordsSnapshot,
                        new System.Text.Json.JsonSerializerOptions
                        {
                            WriteIndented = true,
                            ReferenceHandler =
                                System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles,
                            DefaultIgnoreCondition =
                                System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
                        }));

                if (string.IsNullOrWhiteSpace(json))
                    throw new IOException("rom_changes 序列化結果為空。");

                await File.WriteAllTextAsync(tempPath, json, Encoding.UTF8);

                if (!IsValidRomCacheJson(tempPath))
                    throw new IOException("rom_changes 暫存檔 JSON 驗證失敗。");

                // 舊版 delta 仍保留一份備份。
                if (File.Exists(_romChangesPath))
                    File.Copy(_romChangesPath, backupPath, true);

                if (File.Exists(_romChangesPath))
                    File.Replace(tempPath, _romChangesPath, null);
                else
                    File.Move(tempPath, _romChangesPath);

                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[rom_changes] 安全寫入失敗，保留舊檔：{ex}");

                try
                {
                    if (!File.Exists(_romChangesPath) &&
                        File.Exists(backupPath) &&
                        new FileInfo(backupPath).Length > 0)
                    {
                        File.Copy(backupPath, _romChangesPath, true);
                    }
                }
                catch (Exception restoreEx)
                {
                    Debug.WriteLine($"[rom_changes] 備份復原失敗：{restoreEx}");
                }

                try
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
                catch { }

                return false;
            }
        }

        private async Task<bool> MergeRomChangesIntoMemoryAsync()
        {
            if (!File.Exists(_romChangesPath)) return false;

            try
            {
                _isMergingRomChanges = true;

                string json = await File.ReadAllTextAsync(_romChangesPath);
                var records = System.Text.Json.JsonSerializer.Deserialize<List<RomChangeRecord>>(
                    json,
                    new System.Text.Json.JsonSerializerOptions
                    {
                        ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles
                    });

                if (records == null || records.Count == 0)
                    return false;

                bool appliedAny = false;

                foreach (var record in records)
                {
                    if (string.IsNullOrWhiteSpace(record.Key))
                        continue;

                    if (string.Equals(record.Action, "Delete", StringComparison.OrdinalIgnoreCase))
                    {
                        int removed = _allScannedRoms.RemoveAll(
                            r => string.Equals(
                                GetRomChangeKey(r),
                                record.Key,
                                StringComparison.OrdinalIgnoreCase));

                        appliedAny |= removed > 0;
                        continue;
                    }

                    int index = _allScannedRoms.FindIndex(
                        r => string.Equals(
                            GetRomChangeKey(r),
                            record.Key,
                            StringComparison.OrdinalIgnoreCase));

                    // --------------------------------------------------------
                    // 舊格式相容：
                    // record.Rom != null → 使用舊版完整 GameRom。
                    // 新格式不再寫 Rom。
                    // --------------------------------------------------------
                    if (record.Rom != null)
                    {
                        if (index >= 0)
                            _allScannedRoms[index] = record.Rom;
                        else
                            _allScannedRoms.Add(record.Rom);

                        appliedAny = true;
                        continue;
                    }

                    // --------------------------------------------------------
                    // 新格式 Delta：
                    // 找到原始 ROM，只套用 Changes，不替換整個 GameRom。
                    // --------------------------------------------------------
                    if (record.Changes == null || record.Changes.Count == 0)
                        continue;

                    if (index < 0)
                        continue;

                    GameRom targetRom = _allScannedRoms[index];

                    foreach (var change in record.Changes)
                    {
                        var property = typeof(GameRom).GetProperty(change.Key);
                        if (property == null || !property.CanWrite)
                            continue;

                        try
                        {
                            // JsonElement.Deserialize(...) 是 extension method。
                            // 目前檔案沒有引用 System.Text.Json namespace，
                            // 因此改用 JsonSerializer.Deserialize(...)，避免 CS1061。
                            object? value =
                                System.Text.Json.JsonSerializer.Deserialize(
                                    change.Value.GetRawText(),
                                    property.PropertyType,
                                    new System.Text.Json.JsonSerializerOptions
                                    {
                                        ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles
                                    });

                            property.SetValue(targetRom, value);
                        }
                        catch (Exception propertyEx)
                        {
                            Debug.WriteLine(
                                $"[rom_changes] Delta 套用失敗 Key={record.Key}, Property={change.Key}: {propertyEx}");
                        }
                    }

                    appliedAny = true;
                }

                return appliedAny;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[rom_changes] 合併失敗：{ex}");
                return false;
            }
            finally
            {
                _isMergingRomChanges = false;
            }
        }

        private async Task<bool> SaveRomCacheToDiskAsync(bool fullSave = false)
        {
            // ================================================================
            // 🔒 編輯模式暫存規則
            //
            // 「資料鎖定」才是編輯交易的 Commit 點。
            //
            // 編輯模式中即使批次修改、刪除、改名等流程呼叫
            // SaveRomCacheToDiskAsync()，也只能留在記憶體中，
            // 不可以提前產生 / 更新 rom_changes.json。
            //
            // 當 BtnToggleEdit_Click() 按下「資料鎖定」後，
            // _isEditingMode 已設為 false，再由同一流程呼叫本方法，
            // 才會真正寫入 rom_changes.json。
            // ================================================================
            if (_isEditingMode && !fullSave)
            {
                Debug.WriteLine(
                    "[rom_changes] EditSession: deferred until 資料鎖定.");
                return true;
            }

            _isDataDirty = true;
            if (fullSave) return await FlushRomCacheToDiskRealAsync(true);
            if (!_romChangeBaselineReady || _isMergingRomChanges) return true;
            // 掃描中 _allScannedRoms 可能暫時不完整，禁止 Delta 計算。
            if (_isRomScanningForDeltaProtection && !fullSave)
                return true;

            await _writeLock.WaitAsync();
            try
            {
                _isSavingToDisk = true;

                var currentKeys =
                    new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // ============================================================
                // 🔑 目前存在的完整 Change Key
                // ============================================================
                foreach (var rom in _allScannedRoms)
                {
                    string key = GetRomChangeKey(rom);
                    currentKeys.Add(key);

                    string fp = ComputeRomFingerprint(rom);

                    if (_romBaselineFingerprints.TryGetValue(key, out var baseFp) &&
                        string.Equals(baseFp, fp, StringComparison.Ordinal))
                    {
                        // 回復到原始基準 → 這筆 Delta 不再需要保存。
                        _pendingRomChanges.Remove(key);
                        continue;
                    }

                    if (_romBaselineSnapshots.TryGetValue(key, out var baselineSnapshot))
                    {
                        var delta = BuildRomDelta(rom, baselineSnapshot);

                        if (delta.Count == 0)
                        {
                            _pendingRomChanges.Remove(key);
                        }
                        else
                        {
                            _pendingRomChanges[key] = new RomChangeRecord
                            {
                                Action = "Update",
                                Key = key,
                                Changes = delta
                            };
                        }
                    }
                }

                // ============================================================
                // 🛡️ Delete 判斷修正
                //
                // GetRomChangeKey() 的最後一段包含：
                //     Parent / Child / Game
                //
                // 因此「取消群組」時：
                //
                //     舊：Platform|Path|Mame|GroupId|Child
                //     新：Platform|Path|Mame||Game
                //
                // 雖然 Change Key 不同，但其實是同一個實體 ROM。
                // 舊版只比較完整 Key，會錯誤產生：
                //     Action = Delete
                //     Key = ...|Child
                //
                // 這筆 Delete 在 F5 時又會被 MergeRomChangesIntoMemoryAsync()
                // 真正執行，造成取消群組後 Child 消失。
                //
                // 本版只在「舊 Key 是 Child / Game」時做實體 ROM 身分
                // 判斷；Parent 仍然必須正常產生 Delete。
                //
                // 實體身分使用 Key 的前三段：
                //     Platform | RomPath | MameName
                //
                // 不改 GetRomChangeKey()，因此仍保留 Parent / Child / Game
                // 的 collision 防護。
                // ============================================================
                foreach (var key in _romBaselineFingerprints.Keys.ToList())
                {
                    if (currentKeys.Contains(key))
                        continue;

                    // --------------------------------------------------------
                    // 解析舊 Key 的最後一段 Kind。
                    // --------------------------------------------------------
                    string oldKind = string.Empty;
                    string oldPhysicalIdentity = string.Empty;

                    string[] oldParts = key.Split('|');

                    if (oldParts.Length >= 3)
                    {
                        oldPhysicalIdentity = string.Join("|", oldParts.Take(3));
                    }

                    if (oldParts.Length >= 1)
                    {
                        oldKind = oldParts[oldParts.Length - 1];
                    }

                    // --------------------------------------------------------
                    // Parent 是虛擬群組容器。
                    //
                    // Parent 與 Child 可能共用相同的 Platform / RomPath /
                    // MameName，所以不能因為同一實體仍存在就把 Parent 的
                    // Delete 吃掉。
                    // --------------------------------------------------------
                    bool isChildOrGame =
                        string.Equals(oldKind, "Child", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(oldKind, "Game", StringComparison.OrdinalIgnoreCase);

                    if (isChildOrGame && !string.IsNullOrWhiteSpace(oldPhysicalIdentity))
                    {
                        // ----------------------------------------------------
                        // 尋找目前是否仍存在相同「實體 ROM」的 Key。
                        // 只要前三段相同，就代表不是實體檔案 / 遊戲消失，
                        // 而只是 Group 狀態或 GroupId 改變。
                        // ----------------------------------------------------
                        bool physicalRomStillExists = false;
                        string? newKeyForSameRom = null;

                        foreach (string currentKey in currentKeys)
                        {
                            string[] currentParts = currentKey.Split('|');

                            if (currentParts.Length < 3)
                                continue;

                            string currentPhysicalIdentity =
                                string.Join("|", currentParts.Take(3));

                            if (string.Equals(
                                    oldPhysicalIdentity,
                                    currentPhysicalIdentity,
                                    StringComparison.OrdinalIgnoreCase))
                            {
                                physicalRomStillExists = true;
                                newKeyForSameRom = currentKey;
                                break;
                            }
                        }

                        if (physicalRomStillExists)
                        {
                            Debug.WriteLine(
                                $"[rom_changes] Group identity transition detected; " +
                                $"NOT Delete. OldKey={key}, NewKey={newKeyForSameRom}, " +
                                $"OldKind={oldKind}, Identity={oldPhysicalIdentity}");

                            // ------------------------------------------------
                            // ⭐ 關鍵：
                            //
                            // 舊 Child/Game Key 消失，但實體 ROM 仍存在。
                            // 這是 Group 狀態轉換，不是 ROM Delete。
                            //
                            // 如果新的 Key 已經在前面的迴圈產生 Update，保留它。
                            // 舊 Key 絕對不能留下 Delete。
                            // ------------------------------------------------
                            _pendingRomChanges.Remove(key);
                            continue;
                        }
                    }

                    // ========================================================
                    // 到這裡才是真正 Delete：
                    //
                    // 1. Parent 被移除
                    // 2. Child / Game 的實體 ROM 也真的不存在
                    // 3. 其他任何 Baseline Key 消失
                    // ========================================================
                    _pendingRomChanges[key] = new RomChangeRecord
                    {
                        Action = "Delete",
                        Key = key
                    };
                }

                bool ok =
                    _pendingRomChanges.Count == 0
                        ? true
                        : await WriteRomChangesAsync();

                if (_pendingRomChanges.Count == 0)
                    ClearRomChangesFile();

                if (ok)
                {
                    _isDataDirty = false;
                    TxtStatus.Text = "💾 變更已寫入增量快取。";
                }

                return ok;
            }
            finally
            {
                _isSavingToDisk = false;
                _writeLock.Release();
            }
        }

        private async Task<bool> FlushRomCacheToDiskRealAsync(bool forceFullSave = false)
        {
            if (!_isDataDirty && !forceFullSave)
                return true;

            await _writeLock.WaitAsync();

            long saveGeneration =
                Interlocked.Increment(ref _cacheSaveGeneration);

            try
            {
                _isSavingToDisk = true;

                string cachePath = GetRomCachePath();
                string tempPath = cachePath + ".tmp";
                string backupPath = cachePath + ".bak";

                Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);

                // ================================================================
                // 💾【核心防護】先建立完整、獨立的 snapshot。
                //
                // 原本背景 Task 會直接 foreach _allScannedRoms。
                // 如果 UI 同時掃描 / 編輯 / 清除 / 重建群組，
                // 背景 Serialize 就可能讀到中途狀態。
                //
                // 現在：
                //     UI 資料 → snapshot → 背景 Serialize snapshot
                // ================================================================
                var romSnapshot = _allScannedRoms
                    .Select(rom => CloneRomForDiskSnapshot(rom))
                    .ToList();

                string cacheJson = await Task.Run(() =>
                {
                    var parentLookup =
                        new Dictionary<string, string>(
                            StringComparer.OrdinalIgnoreCase);

                    foreach (var parentRom in romSnapshot)
                    {
                        if (!parentRom.IsGroupParent ||
                            string.IsNullOrEmpty(parentRom.GroupId))
                            continue;

                        string parentKey = string.Concat(
                            parentRom.Platform ?? string.Empty,
                            "\u001F",
                            parentRom.GroupId);

                        if (!parentLookup.ContainsKey(parentKey))
                        {
                            parentLookup[parentKey] =
                                parentRom.RomName ?? string.Empty;
                        }
                    }

                    var dataToSerialize = romSnapshot.Select(rom =>
                    {
                        string finalDiskRomName =
                            rom.RomName ?? string.Empty;

                        if (rom.IsNameExchanged)
                        {
                            string temp = rom.RomName ?? string.Empty;
                            rom.RomName = rom.AlternativeName;
                            rom.AlternativeName = temp;
                            finalDiskRomName =
                                rom.RomName ?? string.Empty;
                        }

                        rom.IsNameExchanged = false;

                        if (rom.IsGroupChild &&
                            !string.IsNullOrEmpty(rom.GroupId))
                        {
                            string parentName =
                                rom.ParentGroupName ?? string.Empty;

                            string parentKey = string.Concat(
                                rom.Platform ?? string.Empty,
                                "\u001F",
                                rom.GroupId);

                            if (parentLookup.TryGetValue(
                                parentKey,
                                out var indexedParentName))
                            {
                                parentName = indexedParentName;
                            }

                            rom.SortWeight = BuildSortWeight(
                                finalDiskRomName,
                                rom.Platform,
                                parentName);
                        }
                        else
                        {
                            rom.SortWeight = BuildSortWeight(
                                finalDiskRomName,
                                rom.Platform);
                        }

                        return rom;
                    }).ToList();

                    return System.Text.Json.JsonSerializer.Serialize(
                        dataToSerialize,
                        new System.Text.Json.JsonSerializerOptions
                        {
                            WriteIndented = true
                        });
                });

                // 如果未來有新的完整儲存要求在此期間產生，
                // 舊世代不能再覆蓋較新的儲存結果。
                if (saveGeneration !=
                    Volatile.Read(ref _cacheSaveGeneration))
                {
                    Debug.WriteLine(
                        $"[rom_cache] Save generation {saveGeneration} superseded; commit skipped.");
                    return false;
                }

                if (string.IsNullOrWhiteSpace(cacheJson))
                    throw new IOException(
                        "rom_cache 序列化結果為空。");

                await File.WriteAllTextAsync(
                    tempPath,
                    cacheJson,
                    Encoding.UTF8);

                // ================================================================
                // 💾【原子提交】
                // temp 必須：
                //     1. 非 0 bytes
                //     2. JSON 可以 Parse
                //     3. Root 必須是 Array
                // 才允許取代正式 rom_cache.json。
                // ================================================================
                CommitRomCacheAtomically(
                    tempPath,
                    cachePath,
                    backupPath);

                _isDataDirty = false;

                // ⭐ 只有正式 cache 已經安全提交、而且本次 Scan 沒有
                // 未成功移植的 Delta，才可以清除 rom_changes.json。
                // 若仍有無法定位的資料，必須保留 Delta，避免「Scan 一次
                // 就把原有使用者資料永久清空」。
                if (_preserveRomChangesAfterFullSave)
                {
                    Debug.WriteLine(
                        "[rom_cache] Preserve rom_changes.json because some Scan Delta was not migrated.");
                }
                else
                {
                    ClearRomChangesFile();
                }

                RebuildRomChangeBaseline();

                Debug.WriteLine(
                    $"[rom_cache] Full save committed safely. Generation={saveGeneration}, Roms={romSnapshot.Count}");

                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[rom_cache] 完整寫入失敗，正式快取保持不變：{ex}");

                try
                {
                    string cachePath = GetRomCachePath();
                    string backupPath = cachePath + ".bak";

                    if ((!File.Exists(cachePath) ||
                         new FileInfo(cachePath).Length == 0) &&
                        IsValidRomCacheJson(backupPath))
                    {
                        File.Copy(
                            backupPath,
                            cachePath,
                            true);

                        Debug.WriteLine(
                            "[rom_cache] 已從 .bak 復原有效快取。");
                    }
                }
                catch (Exception restoreEx)
                {
                    Debug.WriteLine(
                        $"[rom_cache] .bak 復原失敗：{restoreEx}");
                }

                // 注意：這裡故意不 ClearRomChangesFile()，
                // 讓下一次啟動仍可從 delta 恢復。
                return false;
            }
            finally
            {
                try
                {
                    string tempPath =
                        GetRomCachePath() + ".tmp";

                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
                catch (Exception cleanupEx)
                {
                    Debug.WriteLine(
                        $"[rom_cache] temp 清理失敗：{cleanupEx.Message}");
                }

                _isSavingToDisk = false;
                _writeLock.Release();
            }
        }

        private static GameRom CloneRomForDiskSnapshot(GameRom rom)
        {
            return new GameRom
            {
                RomPath = rom.RomPath,
                RomFileName = rom.RomFileName,
                RomName = rom.RomName,
                AlternativeName = rom.AlternativeName,
                MameName = rom.MameName,
                PublishYear = rom.PublishYear,
                Company = rom.Company,
                GameType = rom.GameType,
                Language = rom.Language,
                Series = rom.Series,
                Comment = rom.Comment,
                MaxPlayers = rom.MaxPlayers,
                IsFavorite = rom.IsFavorite,
                IsExecutable = rom.IsExecutable,
                Is18Plus = rom.Is18Plus,
                IsCompleted = rom.IsCompleted,
                Parameters = rom.Parameters,
                Platform = rom.Platform,
                Emulator = rom.Emulator,
                IsGroupParent = rom.IsGroupParent,
                IsGroupChild = rom.IsGroupChild,
                GroupId = rom.GroupId,
                ParentGroupName = rom.ParentGroupName,
                IsGroupExpanded = rom.IsGroupExpanded,
                IsVisibleOnList = rom.IsVisibleOnList,
                DisplayMargin = rom.DisplayMargin,
                ForceShowChildIcon = rom.ForceShowChildIcon,
                IsFileMissing = rom.IsFileMissing,
                IsSoftlist = rom.IsSoftlist,
                SoftlistPlatform = rom.SoftlistPlatform,
                IsNameExchanged = rom.IsNameExchanged,
                SortWeight = rom.SortWeight,
                SortGameType = rom.SortGameType,
                SortLanguage = rom.SortLanguage,
                SortPublishYear = rom.SortPublishYear,
                SortCompany = rom.SortCompany,
                SortPlatform = rom.SortPlatform,
                SortMaxPlayers = rom.SortMaxPlayers,
                SortRomPath = rom.SortRomPath,
                SortIs18Plus = rom.SortIs18Plus,
                SortEmulator = rom.SortEmulator,
                SortParameters = rom.SortParameters,
                SortIsCompleted = rom.SortIsCompleted,
                SortComment = rom.SortComment,
                SortAlternativeName = rom.SortAlternativeName
            };
        }

        private void RomDataGrid_HorizontalPreviewKeyDown(object? sender, System.Windows.Input.KeyEventArgs e)
        {
            if (RomDataGrid.ItemsSource == null || RomDataGrid.Items.Count == 0)
                return;

            // 鍵盤 ← / → 現在由 RomDataGrid_PreviewKeyDown 統一處理「換目前格子」。
            // 這個事件保留給其他既有水平捲動邏輯，不再攔截鍵盤方向鍵，
            // 避免「換格」與「水平捲動」互相打架。
            return;
        }

        // ================================================================
        // ⭐ 傳統模式：水平 ScrollBar 左右「箭號」一次移動一個欄位
        //
        // WPF DataGrid 原生的 ScrollBar 箭號只會移動固定像素，
        // 因此即使鍵盤 ← / → 已經能一次對齊一欄，
        // 滑鼠按 ScrollBar 左右箭號仍可能停在欄位中間。
        //
        // 這裡直接攔截 Horizontal ScrollBar 的 LineLeft / LineRight
        // Button，改成使用和鍵盤 ← / → 完全相同的欄位邊界計算。
        // ================================================================
        private void InitTraditionalHorizontalScrollBarArrowHandling()
        {
            if (RomDataGrid == null)
                return;

            // 目前只需要在傳統模式處理。
            if (_isModernCardView)
                return;

            var scrollViewer = GetDescendantByType<ScrollViewer>(RomDataGrid);
            if (scrollViewer == null)
            {
                // Loaded 當下若 Template 尚未完成，下一個 Render 再試一次。
                Dispatcher.BeginInvoke(
                    new Action(InitTraditionalHorizontalScrollBarArrowHandling),
                    DispatcherPriority.Render);
                return;
            }

            var horizontalScrollBar = FindHorizontalScrollBar(scrollViewer);
            if (horizontalScrollBar == null)
            {
                Dispatcher.BeginInvoke(
                    new Action(InitTraditionalHorizontalScrollBarArrowHandling),
                    DispatcherPriority.Render);
                return;
            }

            // 避免同一個 ScrollBar 重複綁定。
            horizontalScrollBar.PreviewMouseLeftButtonDown -=
                RomDataGrid_HorizontalScrollBarArrowPreviewMouseDown;
            horizontalScrollBar.PreviewMouseLeftButtonDown +=
                RomDataGrid_HorizontalScrollBarArrowPreviewMouseDown;

            // 點擊 ScrollBar 空白區域（PageLeft / PageRight）也改成一次一欄。
            // 拖曳 Thumb 則在放開滑鼠時吸附到最近的欄位邊界。
            horizontalScrollBar.PreviewMouseLeftButtonUp -=
                RomDataGrid_HorizontalScrollBarPreviewMouseUp;
            horizontalScrollBar.PreviewMouseLeftButtonUp +=
                RomDataGrid_HorizontalScrollBarPreviewMouseUp;
        }

        private System.Windows.Controls.Primitives.ScrollBar? FindHorizontalScrollBar(
            ScrollViewer scrollViewer)
        {
            foreach (var child in GetDescendants(scrollViewer))
            {
                if (child is System.Windows.Controls.Primitives.ScrollBar scrollBar &&
                    scrollBar.Orientation == Orientation.Horizontal)
                {
                    return scrollBar;
                }
            }

            return null;
        }

        private IEnumerable<DependencyObject> GetDescendants(DependencyObject root)
        {
            if (root == null)
                yield break;

            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                yield return child;

                foreach (var descendant in GetDescendants(child))
                    yield return descendant;
            }
        }

        private void RomDataGrid_HorizontalScrollBarArrowPreviewMouseDown(
            object sender,
            System.Windows.Input.MouseButtonEventArgs e)
        {
            // 卡片模式完全不處理。
            if (_isModernCardView)
                return;

            if (RomDataGrid.ItemsSource == null || RomDataGrid.Items.Count == 0)
                return;

            if (sender is not System.Windows.Controls.Primitives.ScrollBar scrollBar ||
                scrollBar.Orientation != Orientation.Horizontal)
                return;

            // =========================================================
            // ⭐ 不再依賴 ScrollBar Template 裡的按鈕名稱。
            // 不同 WPF Theme / Windows Theme 可能使用不同的
            // RepeatButton Name，因此之前用 PART_PageRightButton 等
            // 名稱判斷，會造成「點左右空白區」仍走 WPF 原生 PageScroll。
            //
            // 現在直接依照滑鼠位置與 Thumb 的實際位置判斷：
            //   Thumb 本身       → 放行，交給拖曳 / MouseUp 吸附
            //   Thumb 左側空白   → 一欄向左
            //   Thumb 右側空白   → 一欄向右
            //
            // 左右箭頭本身也位於 Thumb 左右兩側，因此同樣會
            // 統一成「一次一欄」。
            // =========================================================

            DependencyObject? source = e.OriginalSource as DependencyObject;
            if (source == null)
                return;

            // 如果真正點到的是 Thumb（或 Thumb 裡面的視覺元素），
            // 不要在 MouseDown 攔截，讓使用者正常拖曳。
            if (FindVisualParent<System.Windows.Controls.Primitives.Thumb>(source) != null)
                return;

            var scrollViewer = GetDescendantByType<ScrollViewer>(RomDataGrid);
            if (scrollViewer == null)
                return;

            var track = GetDescendantByType<System.Windows.Controls.Primitives.Track>(scrollBar);
            var thumb = FindHorizontalScrollBarThumb(scrollBar);

            if (track == null || thumb == null)
                return;

            // 把滑鼠位置轉換成 Track 的座標。
            System.Windows.Point mousePoint = e.GetPosition(track);

            // 把 Thumb 左上角轉換成 Track 座標。
            System.Windows.Point thumbPoint = thumb.TranslatePoint(new System.Windows.Point(0, 0), track);

            double thumbLeft = thumbPoint.X;
            double thumbRight = thumbLeft + thumb.ActualWidth;

            bool moveRight;

            if (mousePoint.X < thumbLeft)
            {
                // Thumb 左側：一次向左一欄。
                moveRight = false;
            }
            else if (mousePoint.X > thumbRight)
            {
                // Thumb 右側：一次向右一欄。
                moveRight = true;
            }
            else
            {
                // 理論上已經被上面的 Thumb ancestor 判斷攔截，
                // 這裡只是額外保護。
                return;
            }

            // ⭐ 阻止 WPF 原生 Line/Page Scroll 行為。
            e.Handled = true;

            ScrollTraditionalDataGridOneColumn(moveRight);
        }

        private System.Windows.Controls.Primitives.Thumb? FindHorizontalScrollBarThumb(
            System.Windows.Controls.Primitives.ScrollBar scrollBar)
        {
            foreach (var child in GetDescendants(scrollBar))
            {
                if (child is System.Windows.Controls.Primitives.Thumb thumb)
                    return thumb;
            }

            return null;
        }

        // ================================================================
        // ⭐ 傳統模式：水平 ScrollBar 完整操作統一
        //
        // 1. 左右箭號       → 一次一欄
        // 2. 左右空白區域   → 一次一欄
        // 3. 拖曳 Thumb      → 放開時吸附到最近欄位邊界
        // 4. 鍵盤 ← / →      → 一次一欄（由 PreviewKeyDown 處理）
        // ================================================================
        private void RomDataGrid_HorizontalScrollBarPreviewMouseUp(
            object sender,
            System.Windows.Input.MouseButtonEventArgs e)
        {
            if (_isModernCardView)
                return;

            if (sender is not System.Windows.Controls.Primitives.ScrollBar scrollBar ||
                scrollBar.Orientation != Orientation.Horizontal)
                return;

            // 只有真正拖曳 Thumb 時才需要在 MouseUp 吸附。
            // Page / Line 按鈕已在 MouseDown 時直接處理。
            DependencyObject? current = e.OriginalSource as DependencyObject;
            bool fromThumb = false;

            while (current != null && current != scrollBar)
            {
                if (current is System.Windows.Controls.Primitives.Thumb)
                {
                    fromThumb = true;
                    break;
                }

                current = VisualTreeHelper.GetParent(current);
            }

            if (!fromThumb)
                return;

            SnapTraditionalDataGridHorizontalOffset();
        }

        private void SnapTraditionalDataGridHorizontalOffset()
        {
            var scrollViewer = GetDescendantByType<ScrollViewer>(RomDataGrid);
            if (scrollViewer == null)
                return;

            double currentOffset = scrollViewer.HorizontalOffset;
            double nearestOffset = 0;
            double nearestDistance = double.MaxValue;
            double accumulatedWidth = 0;

            foreach (var column in RomDataGrid.Columns)
            {
                if (column == RomDataGrid.Columns[0])
                    continue;

                double colWidth =
                    column.ActualWidth > 0
                        ? column.ActualWidth
                        : (column.Width.IsAbsolute ? column.Width.Value : 0);

                if (colWidth <= 0)
                    continue;

                accumulatedWidth += colWidth;

                double distance = Math.Abs(accumulatedWidth - currentOffset);
                if (distance < nearestDistance)
                {
                    nearestDistance = distance;
                    nearestOffset = accumulatedWidth;
                }
            }

            // 最前端也是合法的欄位邊界。
            if (Math.Abs(currentOffset) < nearestDistance)
            {
                nearestOffset = 0;
                nearestDistance = Math.Abs(currentOffset);
            }

            if (nearestDistance > 0.5)
                scrollViewer.ScrollToHorizontalOffset(nearestOffset);
        }

        // 與鍵盤 ← / → 共用相同的欄位邊界計算。
        private void ScrollTraditionalDataGridOneColumn(bool moveRight)
        {
            var scrollViewer = GetDescendantByType<ScrollViewer>(RomDataGrid);
            if (scrollViewer == null)
                return;

            double currentOffset = scrollViewer.HorizontalOffset;
            double targetOffset = currentOffset;
            double accumulatedWidth = 0;

            foreach (var column in RomDataGrid.Columns)
            {
                // 第一欄為 FrozenColumn，不參與水平捲動。
                if (column == RomDataGrid.Columns[0])
                    continue;

                double colWidth =
                    column.ActualWidth > 0
                        ? column.ActualWidth
                        : (column.Width.IsAbsolute
                            ? column.Width.Value
                            : 0);

                if (colWidth <= 0)
                    continue;

                if (moveRight)
                {
                    accumulatedWidth += colWidth;

                    if (accumulatedWidth > currentOffset + 1)
                    {
                        targetOffset = accumulatedWidth;
                        break;
                    }
                }
                else
                {
                    if (accumulatedWidth + colWidth >= currentOffset - 1)
                    {
                        targetOffset = accumulatedWidth;
                        break;
                    }

                    accumulatedWidth += colWidth;
                }
            }

            // 避免浮點誤差造成極小位移。
            if (Math.Abs(targetOffset - currentOffset) > 0.5)
                scrollViewer.ScrollToHorizontalOffset(targetOffset);
            else if (moveRight)
                scrollViewer.ScrollToHorizontalOffset(targetOffset);
        }

        private T? GetDescendantByType<T>(DependencyObject element) where T : DependencyObject
        {
            if (element == null) return null;
            if (element is T target) return target;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            {
                var child = VisualTreeHelper.GetChild(element, i);
                var result = GetDescendantByType<T>(child);
                if (result != null) return result;
            }
            return null;
        }

        private void RomDataGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (_isEditingMode)
            {
                e.Handled = true;
                return;
            }

            var dependencyObject = e.OriginalSource as DependencyObject;

            while (dependencyObject != null &&
                   !(dependencyObject is System.Windows.Controls.DataGridRow))
            {
                if (dependencyObject is
                    System.Windows.Controls.Primitives.DataGridColumnHeader)
                {
                    return;
                }

                dependencyObject = VisualTreeHelper.GetParent(dependencyObject);
            }

            if (dependencyObject == null)
                return;

            if (RomDataGrid.SelectedItem is GameRom selectedRom)
            {
                e.Handled = true;
                LaunchGameWithDefaultEmulator(selectedRom);
            }
        }
        private async void BtnToggleEdit_Click(object sender, RoutedEventArgs e)
        {
            if (!_isEditingMode)
            {
                // =====================================================
                // 進入編輯模式
                // =====================================================

                RomDataGrid.CommitEdit(
                    DataGridEditingUnit.Row,
                    true);

                _focusedRomPath =
                    (RomDataGrid.SelectedItem as GameRom)?.RomPath;


                // -----------------------------------------------------
                // 建立編輯前 RAM Snapshot
                //
                // 不再把 4~5 萬筆資料 Serialize 成巨大 JSON。
                // 這份 Snapshot 只存在本次編輯工作階段的記憶體中。
                // -----------------------------------------------------
                await Task.Run(() =>
                {
                    _editBackupRoms =
                        _allScannedRoms
                            .Where(r => r != null)
                            .ToDictionary(
                                r => r,
                                r => CreateGameRomEditSnapshot(r));
                });

                RomDataGrid.IsReadOnly = false;
                _isEditingMode = true;

                InstallCurrentCellHighlightStyle();
                _ = Dispatcher.BeginInvoke(
                    new Action(FocusCurrentCellForEditNavigation),
                    DispatcherPriority.Input);

                BtnToggleEdit.Content = " 🔓 資料鎖定 ";

                BtnToggleEdit.Background =
                    new System.Windows.Media.SolidColorBrush(
                        System.Windows.Media.Color.FromRgb(
                            255,
                            180,
                            0));

                BtnCancelEdit.Visibility =
                    Visibility.Visible;


                // -----------------------------------------------------
                // 隱藏其他 UI
                // -----------------------------------------------------

                ToggleEditModeUI(false);

                PlatformTreeView.IsEnabled = false;

                TxtStatus.Text =
                    "⚠️ 已解鎖安全防線！您可以自由修改遊戲內容，若想還原請點擊【放棄修改】。";
            }
            else
            {
                // =====================================================
                // 退出編輯模式
                // =====================================================
                //
                // 🔎 在任何排序 / 群組重建 / Refresh 之前，先記住目前
                // 使用者真正選中的 ROM。
                //
                // 因為「資料鎖定」後會重建 SortWeight，原本那一筆
                // 可能換到很後面；如果等 Refresh 完才 Capture，
                // SelectedItem 有機會已經被清掉或跑到別的位置。
                // =====================================================
                SelectionState selectionBeforeLock =
                    CaptureCurrentSelection();

                RomDataGrid.CommitEdit(
                    DataGridEditingUnit.Cell,
                    true);

                RomDataGrid.CommitEdit(
                    DataGridEditingUnit.Row,
                    true);

                // =====================================================
                // ⭐ 資料鎖定時立即套用「譯名 / 遊戲名稱互換」
                //
                // 編輯模式中修改 AlternativeName 時，只先留在記憶體。
                // CommitEdit 完成後才依目前「遊戲名稱管理」設定交換，
                // 因此不需要等 F5 / 重啟才能看到交換結果。
                // =====================================================
                ApplyNameExchangeSettingNow();

                RomDataGrid.IsReadOnly = true;

                _isEditingMode = false;
                _suppressDataGridAutoScrollAfterBatch = false;

                // ⭐【v21】離開編輯模式立即移除「目前 Cell」白框。
                // 即使 CurrentCell / KeyboardFocus 尚未在同一個 UI cycle 更新，
                // 也不能留下任何編輯模式框線。
                if (_highlightedCurrentCell != null)
                {
                    _highlightedCurrentCell.SetValue(GpcCurrentCellProperty, false);
                    _highlightedCurrentCell = null;
                }
                UpdateCurrentCellHighlight();

                BtnToggleEdit.Content =
                    " 🔒 資料編輯 ";

                BtnToggleEdit.Background =
                    new System.Windows.Media.SolidColorBrush(
                        System.Windows.Media.Color.FromRgb(
                            224,
                            224,
                            224));

                BtnCancelEdit.Visibility =
                    Visibility.Collapsed;


                // =====================================================
                // 恢復 UI
                // =====================================================

                ToggleEditModeUI(true);

                PlatformTreeView.IsEnabled = true;


                TxtStatus.Text =
                    "⏳ 正在同步群組關係並儲存快取...";


                // =====================================================
                // 使用索引字典進行 O(N) 的群組關係同步
                // =====================================================

                await Task.Run(() =>
                {
                    foreach (var rom in _allScannedRoms)
                    {
                        if (rom.IsGroupParent &&
                            _groupMap.TryGetValue(
                                rom.GroupId ?? "",
                                out var children))
                        {
                            foreach (var child in children)
                            {
                                child.ParentGroupName =
                                    rom.RomName;

                                child.IsVisibleOnList =
                                    rom.IsGroupExpanded;
                            }
                        }
                    }
                });


                // =====================================================
                // 群組資料清洗
                // =====================================================

                SanitizeAndFixGroups();


                // =====================================================
                // ⭐ 重新建立名稱相關衍生資料
                //
                // 確保：
                //   - 一般遊戲
                //   - Group Parent
                //   - Group Child
                //
                // 的 SortWeight 全部正確。
                // =====================================================

                RebuildSortWeightsAfterNameChange();


                // =====================================================
                // ⭐ 群組索引重新同步
                // =====================================================

                BuildGroupIndex();

                // 完成編輯：只寫入本次變動的 rom_changes.json。
                await SaveRomCacheToDiskAsync();


                // =====================================================
                // ⭐ 不再使用 RebootMainWindow()
                //
                // 名稱、譯名、群組、排序等全部直接刷新。
                // =====================================================

                RefreshListKeepSearchMode();

                // =====================================================
                // ⭐ 鎖定後自動追蹤原本選中的遊戲
                //
                // RefreshListKeepSearchMode() 使用 80ms debounce，
                // 而且鎖定時又可能重新排序 / 建立群組。
                //
                // 因此不能在 RefreshListKeepSearchMode() 後立刻
                // ScrollIntoView；要等實際 Refresh 完成後，再用
                // 鎖定前保存的 SelectionState 找回原本的 ROM。
                // =====================================================
                if (!string.IsNullOrEmpty(selectionBeforeLock.RomPath) ||
                    !string.IsNullOrEmpty(selectionBeforeLock.MameName))
                {
                    await Task.Delay(160);

                    if (RomDataGrid != null)
                    {
                        RestoreSelection(selectionBeforeLock);

                        // 再確保 DataGrid 將目標列帶進可視區域。
                        if (RomDataGrid.SelectedItem is GameRom restoredRom)
                        {
                            RomDataGrid.ScrollIntoView(restoredRom);
                        }
                    }
                }

                TxtStatus.Text =
                    "🔒 資料已重新鎖定，儲存完畢！";
            }
        }        // 輔助方法：統一管理 UI 顯示狀態，讓代碼更乾淨
        private void ToggleEditModeUI(bool isVisible)
        {
            var visibility = isVisible ? Visibility.Visible : Visibility.Collapsed;
            BtnAddPlatform.Visibility = visibility;
            BtnEditPlatform.Visibility = visibility;
            if (BtnAddSeries != null) BtnAddSeries.Visibility = visibility;
            if (BtnEditSeries != null) BtnEditSeries.Visibility = visibility;
            BtnSettings.Visibility = visibility;
            BtnClearList.Visibility = visibility;
            if (BtnImportIni != null) BtnImportIni.Visibility = visibility;
            BtnLaunchGame.Visibility = visibility;
            BtnBackupManager.Visibility = visibility;
            BtnImageSettings.Visibility = visibility;
            // 🎯 在這裡加入「分析 MAME XML」按鈕的同步隱藏/顯示控制
            if (BtnOpenMameParser != null)
                BtnOpenMameParser.Visibility = visibility;
        }
        // ============================================================
        // 編輯工作階段 Snapshot
        //
        // 這裡不再對每一筆 GameRom 做 JSON Serialize / Deserialize。
        // Snapshot 直接保存 GameRom 的可寫入屬性值，因此：
        //   進入編輯：一次建立 RAM Snapshot
        //   放棄修改：直接把值寫回原物件
        //
        // _allScannedRoms 裡的 GameRom 物件參考完全不變。
        // ============================================================

        private sealed class GameRomEditSnapshot
        {
            public Dictionary<System.Reflection.PropertyInfo, object?> Values { get; } =
                new Dictionary<System.Reflection.PropertyInfo, object?>();

            public Dictionary<System.Reflection.FieldInfo, object?> Fields { get; } =
                new Dictionary<System.Reflection.FieldInfo, object?>();
        }

        private static readonly System.Reflection.PropertyInfo[] _gameRomSnapshotProperties =
            typeof(GameRom)
                .GetProperties(
                    System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.Instance)
                .Where(p => p.CanRead && p.CanWrite &&
                            p.GetIndexParameters().Length == 0)
                .ToArray();

        private static readonly System.Reflection.FieldInfo[] _gameRomSnapshotFields =
            typeof(GameRom)
                .GetFields(
                    System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.Instance)
                .Where(f => !f.IsInitOnly && !f.IsLiteral)
                .ToArray();

        private GameRomEditSnapshot CreateGameRomEditSnapshot(GameRom source)
        {
            var snapshot = new GameRomEditSnapshot();

            foreach (var property in _gameRomSnapshotProperties)
            {
                try
                {
                    var value = property.GetValue(source);

                    // 字串、數值、bool、enum 等 immutable/value 類型可直接保存。
                    // Emulator 是 ComboBox ItemsSource 中的共用設定物件，
                    // 不能 JSON clone 成新的參考，否則 Rollback 後 SelectedItem
                    // 無法對應到 _customPlatforms 裡的原始 Emulator 物件。
                    if (property.Name == "Emulator")
                        snapshot.Values[property] = value;
                    else
                        snapshot.Values[property] = CloneSnapshotValue(value);
                }
                catch
                {
                    // 個別特殊屬性失敗不影響其他欄位。
                }
            }

            foreach (var field in _gameRomSnapshotFields)
            {
                try
                {
                    snapshot.Fields[field] = CloneSnapshotValue(field.GetValue(source));
                }
                catch
                {
                }
            }

            return snapshot;
        }

        private object? CloneSnapshotValue(object? value)
        {
            if (value == null)
                return null;

            var type = value.GetType();

            if (type.IsValueType || value is string)
                return value;

            // 常見 immutable / framework reference type 直接保留。
            if (value is Uri ||
                value is Type ||
                value is System.Windows.Media.Brush)
                return value;

            // 對真正可能被編輯的 reference value 做單欄位 clone。
            try
            {
                var options = new System.Text.Json.JsonSerializerOptions
                {
                    ReferenceHandler =
                        System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles
                };

                var json = System.Text.Json.JsonSerializer.Serialize(value, type, options);
                return System.Text.Json.JsonSerializer.Deserialize(json, type, options);
            }
            catch
            {
                return value;
            }
        }

        private void RestoreGameRomFromEditBackup(
            GameRom target,
            GameRomEditSnapshot snapshot)
        {
            foreach (var pair in snapshot.Values)
            {
                try
                {
                    pair.Key.SetValue(target, pair.Value);
                }
                catch
                {
                }
            }

            foreach (var pair in snapshot.Fields)
            {
                try
                {
                    pair.Key.SetValue(target, pair.Value);
                }
                catch
                {
                }
            }
        }

        private async void BtnCancelEdit_Click(object sender, RoutedEventArgs e)
        {
            var boxResult = MessageBox.Show(
                "確定要放棄本次所有的資料修改，並將大庫還原至修改前的狀態嗎？",
                "放棄修改確認",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (boxResult != MessageBoxResult.Yes)
                return;

            PlatformTreeView.IsEnabled = false;
            TxtStatus.Text =
                "🔒 正在放棄修改並還原資料，請稍候，暫時無法切換平台。";

            if (RomDataGrid.SelectedItem is GameRom selectedRom)
                _focusedRomPath = selectedRom.RomPath;

            try
            {
                // ============================================================
                // ⭐ RAM Rollback
                //
                // 這裡不讀檔、不寫檔、不 Serialize、不 Deserialize。
                //
                // ⚠️ 重要：不能用 Task.Run() 還原 GameRom。
                // GameRom 是 DataGrid 的 Binding 來源，在背景執行緒修改
                // 會觸發 PropertyChanged / CollectionView / DataGrid
                // 的跨執行緒問題，可能造成 UI 整個卡住。
                //
                // 所以改成 UI 執行緒分批還原，每批完成後讓 Dispatcher
                // 讓出控制權，避免 4~5 萬筆資料一次把 UI 鎖死。
                // ============================================================

                // 先取消目前正在編輯的 Cell / Row，避免 TextBox Binding
                // 在還原 GameRom 時又把尚未 Commit 的值寫回去。
                RomDataGrid.CancelEdit(
                    DataGridEditingUnit.Cell);

                RomDataGrid.CancelEdit(
                    DataGridEditingUnit.Row);

                const int rollbackBatchSize = 300;
                int rollbackCount = 0;

                foreach (var rom in _allScannedRoms)
                {
                    if (rom == null || string.IsNullOrWhiteSpace(rom.RomPath))
                        continue;

                    // ⭐ 直接以同一個 GameRom 物件取回 Snapshot。
                    // 不再用 RomPath，避免 Parent / Child 共用 RomPath 時
                    // 發生錯誤對應。
                    if (_editBackupRoms.TryGetValue(rom, out var backup))
                    {
                        RestoreGameRomFromEditBackup(rom, backup);
                        rollbackCount++;

                        if (rollbackCount % rollbackBatchSize == 0)
                        {
                            TxtStatus.Text =
                                $"🔄 正在還原編輯前資料... {rollbackCount:N0} / {_editBackupRoms.Count:N0}";

                            await Dispatcher.Yield(
                                System.Windows.Threading.DispatcherPriority.Background);
                        }
                    }
                }

                // 編輯模式中不應該留下任何待 Commit 的 Delta。
                _pendingRomChanges.Clear();

                // Snapshot 本身就是本次編輯開始前的狀態，
                // 不需要重新建立 Baseline。
                RebuildAllSortWeights();

                _isEditingMode = false;
                _suppressDataGridAutoScrollAfterBatch = false;
                RomDataGrid.IsReadOnly = true;

                // ⭐【v21】放棄修改離開編輯模式時同樣立即移除白框。
                if (_highlightedCurrentCell != null)
                {
                    _highlightedCurrentCell.SetValue(GpcCurrentCellProperty, false);
                    _highlightedCurrentCell = null;
                }
                UpdateCurrentCellHighlight();

                BtnCancelEdit.Visibility = Visibility.Collapsed;
                BtnToggleEdit.Content = " 🔒 資料編輯 ";

                // 與「資料鎖定」正常退出編輯模式保持完全相同的外觀。
                // 這裡不能使用 SteelBlue；那會讓按鈕看起來像仍被選取。
                BtnToggleEdit.Background =
                    new System.Windows.Media.SolidColorBrush(
                        System.Windows.Media.Color.FromRgb(
                            224,
                            224,
                            224));

                ToggleEditModeUI(true);
                PlatformTreeView.IsEnabled = true;

                // 清除本次編輯 Snapshot，避免下一次誤用。
                _editBackupRoms.Clear();
                _romsBackupJson = string.Empty;

                ExecuteActualRefresh();

                // ============================================================
                // ⭐ 還原放棄修改前的焦點
                //
                // 有選遊戲：
                //   回到原本那一筆遊戲，並讓 DataGrid 聚焦。
                //
                // 沒有選遊戲：
                //   不把焦點留在「編輯模式」按鈕，
                //   改回目前所選的平台 TreeView。
                // ============================================================
                if (!string.IsNullOrWhiteSpace(_focusedRomPath))
                {
                    var restoredSelection = _allScannedRoms.FirstOrDefault(
                        r => string.Equals(
                            r.RomPath,
                            _focusedRomPath,
                            StringComparison.OrdinalIgnoreCase));

                    if (restoredSelection != null)
                    {
                        RomDataGrid.SelectedItem = restoredSelection;
                        RomDataGrid.ScrollIntoView(restoredSelection);
                        // 回到原本選中的遊戲，並讓 DataGrid 保持鍵盤焦點。
                        Keyboard.Focus(RomDataGrid);
                    }
                }
                else
                {
                    // 原本沒有選遊戲 → 恢復到目前所選的平台。
                    Keyboard.Focus(PlatformTreeView);

                    if (PlatformTreeView.SelectedItem is TreeViewItem selectedPlatformNode)
                    {
                        selectedPlatformNode.Focus();
                        selectedPlatformNode.BringIntoView();
                    }
                }

                TxtStatus.Text =
                    "↩️ 已放棄修改，資料已從記憶體快照快速還原。";
            }
            catch (Exception ex)
            {
                PlatformTreeView.IsEnabled = true;
                _isEditingMode = false;
                RomDataGrid.IsReadOnly = true;
                BtnCancelEdit.Visibility = Visibility.Collapsed;
                ToggleEditModeUI(true);

                MessageBox.Show(
                    $"放棄修改時發生錯誤：\n{ex.Message}",
                    "還原失敗",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }


        // =========================================================
        // 🖱️【滑鼠中鍵：回到目前選擇的遊戲】
        //
        // 約定：不管傳統模式或卡片模式，只要按一下滑鼠中鍵，
        // 就把畫面帶回「目前真正選中的遊戲」。
        //
        // Traditional：遊戲本身就在目前 DataGrid 清單中，直接定位。
        // Modern Card：依目前完整過濾清單計算遊戲所在頁，先切頁，
        //               等卡片載入完成後再選取並 ScrollIntoView。
        //
        // 這個功能是「使用者主動要求定位」，因此不受編輯模式下的
        // ScrollBar 自動定位保護限制；但它只在中鍵按下的這一刻主動
        // 定位一次，不會持續干涉後續 ScrollBar 操作。
        // =========================================================
        private async void MainWindow_PreviewMouseDown(
            object sender,
            System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.ChangedButton != System.Windows.Input.MouseButton.Middle)
                return;

            GameRom? target = _isModernCardView
                ? (RomCardListBox?.SelectedItem as GameRom ?? _selectedGame)
                : GetCurrentSelectedGame();

            if (target == null)
                return;

            e.Handled = true;

            try
            {
                if (_isModernCardView)
                {
                    if (RomCardListBox == null || _allFilteredGames == null ||
                        _allFilteredGames.Count == 0)
                        return;

                    // 優先用 ReferenceEquals，因為同一個 GameRom 物件才是
                    // 目前畫面與 _selectedGame 真正共用的選取來源。
                    int targetIndex = _allFilteredGames.FindIndex(
                        game => ReferenceEquals(game, target));

                    // 若資料重建後物件參考已經換掉，再用穩定欄位尋找一次。
                    if (targetIndex < 0)
                    {
                        targetIndex = _allFilteredGames.FindIndex(game =>
                            string.Equals(game.RomPath ?? string.Empty,
                                target.RomPath ?? string.Empty,
                                StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(game.MameName ?? string.Empty,
                                target.MameName ?? string.Empty,
                                StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(game.Platform ?? string.Empty,
                                target.Platform ?? string.Empty,
                                StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(game.GroupId ?? string.Empty,
                                target.GroupId ?? string.Empty,
                                StringComparison.OrdinalIgnoreCase) &&
                            game.IsGroupParent == target.IsGroupParent &&
                            game.IsGroupChild == target.IsGroupChild);
                    }

                    if (targetIndex < 0)
                        return;

                    int targetPage =
                        (targetIndex / Math.Max(1, _pageSize)) + 1;

                    _currentPage = Math.Max(1,
                        Math.Min(_totalPages > 0 ? _totalPages : 1, targetPage));

                    // 中鍵是使用者主動要求定位，因此這一次必須允許
                    // ScrollIntoView，不受編輯模式的自動定位抑制影響。
                    _suppressDataGridAutoScrollAfterBatch = false;

                    await LoadPagedGamesAsync(_allFilteredGames);

                    if (RomCardListBox.Items.Contains(target))
                    {
                        _selectedGame = target;
                        RomCardListBox.SelectedItem = target;
                        RomCardListBox.ScrollIntoView(target);
                    }
                }
                else
                {
                    if (!RomDataGrid.Items.Contains(target))
                        return;

                    // 使用者主動按中鍵，這一次允許定位。
                    _suppressDataGridAutoScrollAfterBatch = false;
                    _selectedGame = target;
                    RomDataGrid.SelectedItem = target;
                    RomDataGrid.UpdateLayout();
                    RomDataGrid.ScrollIntoView(target);
                    UpdateRightPanelPreview();

                    // 定位完成後重新禁止其他背景 / 延遲回呼偷偷再捲動，
                    // 但不影響使用者之後正常拖 ScrollBar。
                    _suppressDataGridAutoScrollAfterBatch = true;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[MiddleClickRestore] Restore selected game failed: {ex.Message}");
            }
        }

        private async void MainWindow_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            // ⭐ F10 在部分 Windows / WPF 情況下可能以 Key.System 傳遞，
            // 實際按鍵會放在 SystemKey，因此不能只檢查 e.Key。
            // 先統一取得真正的功能鍵。
            System.Windows.Input.Key actualKey =
                e.Key == System.Windows.Input.Key.System
                    ? e.SystemKey
                    : e.Key;

            // F1～F12 統一在 WPF Window 的 PreviewKeyDown 處理。
            // PreviewKeyDown 是 Tunnel 路徑，會先於 DataGrid / TextBox / ComboBox
            // 等子控制項取得按鍵，因此不需要再透過 WndProc 走第二條快捷鍵路徑。
            // 這也避免 F5 重建 MainWindow 時，新舊視窗各自收到一次 F5。
            if (actualKey >= System.Windows.Input.Key.F1 &&
                actualKey <= System.Windows.Input.Key.F12)
            {
                e.Handled = true;

                // F5 的「按住/連按」防護由 static gate + KeyUp 控制。
                if (actualKey == System.Windows.Input.Key.F5)
                {
                    Interlocked.Exchange(ref _f5KeyDown, 1);

                    if (Volatile.Read(ref _suppressF5UntilKeyUp) != 0 ||
                        Volatile.Read(ref _f5RebootInProgress) != 0)
                        return;

                    Interlocked.Exchange(ref _suppressF5UntilKeyUp, 1);
                }

                _ = RunFunctionShortcutFromPreviewAsync(actualKey);
                return;
            }

            // =========================================================
            // ⭐ 卡片模式分頁快捷鍵
            // Home      → 第一頁
            // End       → 最後一頁
            // Page Up   → 上一頁
            // Page Down → 下一頁
            //
            // 只在卡片模式作用；傳統列表模式的 Home / End 保持原邏輯。
            // =========================================================
            if (_isModernCardView &&
                e.OriginalSource is not System.Windows.Controls.TextBox &&
                e.OriginalSource is not System.Windows.Controls.ComboBox)
            {
                int targetPage = _currentPage;
                bool handledPageKey = false;

                switch (actualKey)
                {
                    case System.Windows.Input.Key.Home:
                        targetPage = 1;
                        handledPageKey = true;
                        break;

                    case System.Windows.Input.Key.End:
                        targetPage = _totalPages;
                        handledPageKey = true;
                        break;

                    case System.Windows.Input.Key.PageUp:
                        targetPage = Math.Max(1, _currentPage - 1);
                        handledPageKey = true;
                        break;

                    case System.Windows.Input.Key.PageDown:
                        targetPage = Math.Min(_totalPages, _currentPage + 1);
                        handledPageKey = true;
                        break;
                }

                if (handledPageKey)
                {
                    e.Handled = true;

                    if (targetPage != _currentPage)
                    {
                        _currentPage = targetPage;
                        await LoadPagedGamesAsync(_allFilteredGames);
                    }

                    return;
                }
            }

            if (actualKey != System.Windows.Input.Key.Enter)
                return;

            if (_isEditingMode)
                return;

            if (e.OriginalSource is System.Windows.Controls.TextBox)
                return;

            if (e.OriginalSource is System.Windows.Controls.ComboBox)
                return;

            GameRom? selectedRom = _isModernCardView
                ? RomCardListBox.SelectedItem as GameRom
                : GetCurrentSelectedGame();

            if (selectedRom == null)
            {
                e.Handled = true;
                return;
            }

            if (!_isModernCardView &&
                !ReferenceEquals(RomDataGrid.SelectedItem, selectedRom))
            {
                RomDataGrid.SelectedItem = selectedRom;
                RomDataGrid.ScrollIntoView(selectedRom);
            }

            e.Handled = true;
            LaunchGameWithDefaultEmulator(selectedRom);
        }

        private bool _isRebootingByF5 = false;

        // F5 是「跨 MainWindow」的重啟操作。F5 建立新 MainWindow 後，
        // 新視窗的 instance 欄位會重新初始化，因此單純使用 instance bool
        // 無法阻止「舊視窗排隊的 F5」在新視窗出現後再次觸發重啟。
        // 以下狀態刻意做成 process-wide static，並配合 F5 KeyUp 解鎖。
        private static int _f5RebootInProgress = 0;
        private static int _f5KeyDown = 0;
        private static int _suppressF5UntilKeyUp = 0;

        // F5 重啟完成後不要立刻解除 process-wide gate。
        // 快速連按時，後續輸入可能已排在 Dispatcher queue；若 Show() 後立即解鎖，
        // 這些輸入可能被新的 MainWindow 接手，造成第二次 Reboot。
        // 先等 ContextIdle，再等 ApplicationIdle，讓目前排隊的輸入消化完。
        private static void ReleaseF5RebootGateAfterInputDrain(
            System.Windows.Threading.Dispatcher dispatcher)
        {
            if (dispatcher == null)
                return;

            dispatcher.BeginInvoke(
                new Action(() =>
                {
                    dispatcher.BeginInvoke(
                        new Action(() =>
                        {
                            Interlocked.Exchange(ref _f5RebootInProgress, 0);

                            if (Volatile.Read(ref _f5KeyDown) == 0)
                                Interlocked.Exchange(ref _suppressF5UntilKeyUp, 0);
                        }),
                        System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                }),
                System.Windows.Threading.DispatcherPriority.ContextIdle);
        }

        private async Task RunFunctionShortcutFromPreviewAsync(System.Windows.Input.Key key)
        {
            if (_functionShortcutBusy)
                return;

            _functionShortcutBusy = true;
            try
            {
                await HandleFunctionShortcutAsync(key);
            }
            catch (Exception ex)
            {
                try
                {
                    TxtStatus.Text = $"⚠️ 快捷鍵 {key} 執行失敗：{ex.Message}";
                }
                catch
                {
                }
            }
            finally
            {
                _functionShortcutBusy = false;
            }
        }

        private void MainWindow_PreviewKeyUp(object sender, System.Windows.Input.KeyEventArgs e)
        {
            System.Windows.Input.Key actualKey =
                e.Key == System.Windows.Input.Key.System
                    ? e.SystemKey
                    : e.Key;

            if (actualKey == System.Windows.Input.Key.F5)
            {
                Interlocked.Exchange(ref _f5KeyDown, 0);
                Interlocked.Exchange(ref _suppressF5UntilKeyUp, 0);
            }
        }

        private async Task HandleFunctionShortcutAsync(System.Windows.Input.Key key)
        {
            switch (key)
            {
                case System.Windows.Input.Key.F1:
                    // F1：快速功能鍵說明
                    MenuShortcutHelp_Click(this, new RoutedEventArgs());
                    break;

                case System.Windows.Input.Key.F2:
                    // F2：搜尋模式直接循環，不開啟 ContextMenu。
                    CycleSearchMode();
                    break;

                case System.Windows.Input.Key.F3:
                    // F3：全選搜尋文字
                    BtnSelectAllSearch_Click(this, new RoutedEventArgs());
                    break;

                case System.Windows.Input.Key.F4:
                    // F4：清除搜尋
                    BtnClearSearch_Click(this, new RoutedEventArgs());
                    break;

                case System.Windows.Input.Key.F5:
                    // F5：完全保留原本的重啟流程。
                    // 這裡只處理「重複 F5」防護，不改變 RebootMainWindow 的核心流程。
                    if (_isSavingToDisk)
                    {
                        TxtStatus.Text =
                            "⚠️ 系統正在安全寫入硬碟快取中，請等提示完成後再按 F5 重載！";
                        return;
                    }

                    // 跨 MainWindow 的原子閘門：同一時間整個 GPC process 只允許一個 F5 reboot。
                    if (Interlocked.CompareExchange(ref _f5RebootInProgress, 1, 0) != 0)
                        return;

                    // 保留 instance 狀態供既有流程使用，但真正防重入以 static gate 為準。
                    _isRebootingByF5 = true;
                    Interlocked.Exchange(ref _suppressF5UntilKeyUp, 1);

                    try
                    {
                        await RebootMainWindow();
                    }
                    catch
                    {
                        // RebootMainWindow 既有 catch 會處理錯誤；這裡只確保 gate 不會卡死。
                        Interlocked.Exchange(ref _f5RebootInProgress, 0);
                        if (Volatile.Read(ref _f5KeyDown) == 0)
                            Interlocked.Exchange(ref _suppressF5UntilKeyUp, 0);
                        throw;
                    }
                    break;

                case System.Windows.Input.Key.F6:
                    // F6：傳統 / 卡片模式
                    await BtnToggleViewMode_ClickAsyncWrapper();
                    break;

                case System.Windows.Input.Key.F7:
                    // F7：卡片模式 → 循環切換卡片圖片種類；傳統模式 → 編輯模式。
                    if (_isModernCardView)
                        await CycleCardImageTypeByShortcutAsync();
                    else
                        await InvokeAsyncHandler(BtnToggleEdit_Click);
                    break;

                case System.Windows.Input.Key.F8:
                    // F8：卡片模式 → 循環切換排序；傳統模式 → 放棄目前修改。
                    if (_isModernCardView)
                        await CycleCardSortByShortcutAsync();
                    else if (_isEditingMode)
                        await InvokeAsyncHandler(BtnCancelEdit_Click);
                    break;

                case System.Windows.Input.Key.F9:
                    // F9：清空目前列表
                    await InvokeAsyncHandler(BtnClearList_Click);
                    break;

                case System.Windows.Input.Key.F10:
                    // F10：掃描 ROM
                    await InvokeAsyncHandler(BtnScan_Click);
                    break;

                case System.Windows.Input.Key.F11:
                    // F11：展開所有群組
                    await InvokeAsyncHandler(BtnExpandAllGroups_Click);
                    break;

                case System.Windows.Input.Key.F12:
                    // F12：收合所有群組
                    await InvokeAsyncHandler(BtnCollapseAllGroups_Click);
                    break;
            }
        }

        private static int GetNextShortcutComboIndex(ComboBox comboBox)
        {
            if (comboBox == null || comboBox.Items.Count == 0)
                return -1;

            int currentIndex = comboBox.SelectedIndex;
            if (currentIndex < 0)
                return 0;

            return (currentIndex + 1) % comboBox.Items.Count;
        }

        private async Task CycleCardImageTypeByShortcutAsync()
        {
            if (!_isModernCardView ||
                CmbCardImageType == null ||
                CmbCardImageType.Items.Count == 0)
                return;

            int nextIndex = GetNextShortcutComboIndex(CmbCardImageType);
            if (nextIndex < 0)
                return;

            CmbCardImageType.SelectedIndex = nextIndex;

            await Dispatcher.InvokeAsync(
                () => { },
                DispatcherPriority.ContextIdle);
        }

        private async Task CycleCardSortByShortcutAsync()
        {
            if (!_isModernCardView ||
                CmbCardSort == null ||
                CmbCardSort.Items.Count == 0)
                return;

            int nextIndex = GetNextShortcutComboIndex(CmbCardSort);
            if (nextIndex < 0)
                return;

            CmbCardSort.SelectedIndex = nextIndex;

            await Dispatcher.InvokeAsync(
                () => { },
                DispatcherPriority.ContextIdle);
        }

        private async void RunFunctionShortcutFromNativeMessage(System.Windows.Input.Key key)
        {
            if (_functionShortcutBusy)
                return;

            _functionShortcutBusy = true;
            try
            {
                await HandleFunctionShortcutAsync(key);
            }
            catch (Exception ex)
            {
                try
                {
                    TxtStatus.Text = $"⚠️ 快捷鍵 {key} 執行失敗：{ex.Message}";
                }
                catch
                {
                }
            }
            finally
            {
                _functionShortcutBusy = false;
            }
        }

        // WPF 的既有按鈕事件是 async void，這裡只負責觸發，
        // 不改動原本按鈕事件本身。
        private async Task InvokeAsyncHandler(
            Action<object, RoutedEventArgs> handler)
        {
            handler(this, new RoutedEventArgs());

            await Dispatcher.InvokeAsync(
                () => { },
                System.Windows.Threading.DispatcherPriority.ContextIdle);
        }

        // F6 的既有事件是 async void，因此以同樣方式觸發，
        // 不修改原本 BtnToggleViewMode_Click 的實作。
        private async Task BtnToggleViewMode_ClickAsyncWrapper()
        {
            BtnToggleViewMode_Click(this, new RoutedEventArgs());

            await Dispatcher.InvokeAsync(() => { },
                System.Windows.Threading.DispatcherPriority.ContextIdle);
        }

        // F2：依照目前搜尋選項循環：
        // 綜合搜尋 → 遊戲名稱 → 發行公司 → 發行年份 → 遊戲類型 → 綜合搜尋
        private void CycleSearchMode()
        {
            string[] modes =
            {
                "GameNameComposite",
                "RomName",
                "Company",
                "Year",
                "Type"
            };

            int currentIndex = Array.FindIndex(
                modes,
                m => string.Equals(
                    m,
                    _currentSearchCriteria,
                    StringComparison.OrdinalIgnoreCase));

            int nextIndex = currentIndex < 0
                ? 0
                : (currentIndex + 1) % modes.Length;

            string nextCriteria = modes[nextIndex];

            _currentSearchCriteria = nextCriteria;
            UpdateSearchButtonLabel(nextCriteria);

            // 已經有關鍵字時，切換搜尋模式後立即重新搜尋。
            // 沒有關鍵字時，只切換模式，不會跳出任何選單，也不會啟動搜尋。
            string keyword = TxtSearchKey?.Text?.Trim() ?? string.Empty;

            if (!string.IsNullOrWhiteSpace(keyword))
            {
                FilterRomList(nextCriteria, keyword, true);
            }
        }

        private async void MainWindow_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            // F1～F12 已由 MainWindow_PreviewKeyDown 統一處理。
            // 保留此事件供其他既有鍵盤流程使用。
        }

        private void RomDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateCurrentCellHighlight();
            if (_isRestoringState) return; // 🛡️ 還原中，禁止覆寫記錄
                                           // 🎯 Modern → Traditional 切換期間，
                                           // RefreshListKeepSearchMode() 可能讓 DataGrid 暫時選到第一筆。
                                           // 此時絕對不能覆寫真正要恢復的 _selectedGame。
            if (_isSwitchingViewMode) return;
            if (_isModernCardView) return; // 現代模式下隔離傳統 DataGrid

            // 🎯 記錄目前選中的遊戲，供切換模式時雙向對應使用
            if (RomDataGrid.SelectedItem is GameRom selectedRom)
            {
                _selectedGame = selectedRom;

                {
                    try
                    {
                        string currentTag = "ALL_GAMES";
                        if (PlatformTreeView.SelectedItem is TreeViewItem selectedNode && selectedNode.Tag != null)
                        {
                            currentTag = selectedNode.Tag.ToString()!;
                        }

                        string mameNameLine = !string.IsNullOrEmpty(selectedRom.MameName) ? selectedRom.MameName : string.Empty;
                        // 🌟 假設我們取得當前模式與圖片種類的變數或屬性：
                        string currentMode = _isModernCardView ? "Modern" : "Traditional";
                        string currentImageType = _lastSelectedImageType ?? "Title";

                        string selectionType = selectedRom.IsGroupChild ? "Child" : selectedRom.IsGroupParent ? "Parent" : "Normal";

                        _pendingLastSelectedContent = $"{selectedRom.RomPath}\n{currentTag}\n{mameNameLine}\n{currentMode}\n{currentImageType}\n{selectionType}\n{NormalizeSortPropertyName(_activeSortPropertyName)}|{(_activeSortDirection == System.ComponentModel.ListSortDirection.Descending ? "Desc" : "Asc")}\n{selectedRom.GroupId ?? string.Empty}\n{selectedRom.Platform ?? string.Empty}";
                    }
                    catch { }
                }
            }
            // 🎯【效能優化】：改用防抖動計時器，避免快速點擊時頻繁觸發重度讀檔與畫面渲染
            _pendingPreviewRom = RomDataGrid.SelectedItem as GameRom;

            if (_previewDebounceTimer == null)
            {
                _previewDebounceTimer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(150) // 150ms 內如果持續切換就不執行，直到停下
                };
                _previewDebounceTimer.Tick += (s, args) =>
                {
                    _previewDebounceTimer.Stop();
                    // 真正執行原本繁重的右側面板更新
                    UpdateRightPanelPreview();
                };
            }

            _previewDebounceTimer.Stop();
            _previewDebounceTimer.Start();
        }
        private async Task FocusAndScrollToRomSmart(
            string targetMameName,
            string targetRomPath,
            string savedSelectionType = "",
            string savedGroupId = "",
            string savedPlatform = "")
        {
            if (RomDataGrid == null)
                return;

            // =========================================================
            // 1. 找目標遊戲
            //
            // ⭐ 最重要的修正：
            // 優先使用 RomPath。
            //
            // 因為開機儲存檔第一行就是 RomPath，
            // RomPath 才是這次「到底是哪一個 Child」的唯一定位依據。
            //
            // MameName 只能當第二順位。
            // =========================================================

            GameRom? targetRom = null;

            // 一般平台手動建立的 Group Parent 可能沒有 MameName / RomPath。
            // 優先使用 GroupId + 選取類型。
            if (!string.IsNullOrEmpty(savedGroupId))
            {
                targetRom = _allScannedRoms.FirstOrDefault(r =>
                    string.Equals(r.GroupId, savedGroupId, StringComparison.OrdinalIgnoreCase) &&
                    ((savedSelectionType.Equals("Parent", StringComparison.OrdinalIgnoreCase) && r.IsGroupParent) ||
                     (savedSelectionType.Equals("Child", StringComparison.OrdinalIgnoreCase) && r.IsGroupChild)) &&
                    (string.IsNullOrWhiteSpace(savedPlatform) ||
                     string.Equals(r.Platform, savedPlatform, StringComparison.OrdinalIgnoreCase)) &&
                    (!savedSelectionType.Equals("Child", StringComparison.OrdinalIgnoreCase) ||
                     (string.IsNullOrWhiteSpace(targetMameName) ||
                      string.Equals(r.MameName, targetMameName, StringComparison.OrdinalIgnoreCase)) &&
                     (string.IsNullOrWhiteSpace(targetRomPath) ||
                      string.Equals(r.RomPath, targetRomPath, StringComparison.OrdinalIgnoreCase))));
            }

            // =========================================================
            // 1. 優先用 MameName 找
            //
            // MAME Merge 模式下 Parent / Child 的 RomPath 可能相同，
            // 所以這裡必須讓 MameName 優先。
            // =========================================================

            if (targetRom == null && !string.IsNullOrEmpty(targetMameName))
            {
                targetRom = _allScannedRoms.FirstOrDefault(r =>
                    !string.IsNullOrEmpty(r.MameName) &&
                    r.MameName.Equals(
                        targetMameName,
                        StringComparison.OrdinalIgnoreCase) &&
                    (string.IsNullOrWhiteSpace(savedPlatform) ||
                     string.Equals(r.Platform, savedPlatform, StringComparison.OrdinalIgnoreCase)) &&
                    (string.IsNullOrWhiteSpace(savedSelectionType) ||
                     (savedSelectionType.Equals("Parent", StringComparison.OrdinalIgnoreCase) && r.IsGroupParent) ||
                     (savedSelectionType.Equals("Child", StringComparison.OrdinalIgnoreCase) && r.IsGroupChild) ||
                     (savedSelectionType.Equals("Normal", StringComparison.OrdinalIgnoreCase) && !r.IsGroupParent && !r.IsGroupChild)));
            }

            // =========================================================
            // 2. MameName 找不到，再退回 RomPath
            // =========================================================

            // Parent 的 RomPath 可能實際屬於 Child。
            // savedSelectionType 已明確是 Parent 時，不能用 RomPath 把 Child 找回來。
            if (targetRom == null &&
                !string.IsNullOrEmpty(targetRomPath) &&
                !savedSelectionType.Equals("Parent", StringComparison.OrdinalIgnoreCase))
            {
                targetRom = _allScannedRoms.FirstOrDefault(r =>
                    !string.IsNullOrEmpty(r.RomPath) &&
                    string.Equals(
                        r.RomPath,
                        targetRomPath,
                        StringComparison.OrdinalIgnoreCase) &&
                    (string.IsNullOrWhiteSpace(savedPlatform) ||
                     string.Equals(r.Platform, savedPlatform, StringComparison.OrdinalIgnoreCase)));
            }

            if (targetRom == null)
                return;

            // =========================================================
            // 2. 如果目標是 Group Child
            //    先找到 Parent
            // =========================================================

            GameRom? parentRom = null;

            if (targetRom.IsGroupChild &&
                !string.IsNullOrEmpty(targetRom.GroupId))
            {
                parentRom = _allScannedRoms.FirstOrDefault(r =>
                    r.IsGroupParent &&
                    string.Equals(
                        r.GroupId,
                        targetRom.GroupId,
                        StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(
                        r.Platform,
                        targetRom.Platform,
                        StringComparison.OrdinalIgnoreCase));
            }


            // =========================================================
            // 3. 必要時展開 Group
            // =========================================================

            bool groupWasExpanded = false;

            if (parentRom != null &&
                !parentRom.IsGroupExpanded)
            {
                parentRom.IsGroupExpanded = true;
                groupWasExpanded = true;

                string mapKey =
                    $"{parentRom.Platform}_{parentRom.GroupId}";

                if (_groupMap.TryGetValue(
                        mapKey,
                        out var children))
                {
                    foreach (var child in children)
                    {
                        child.IsVisibleOnList = true;

                        // ⭐ 保持 Child 原本的圖示狀態
                        child.ForceShowChildIcon = true;
                        child.DisplayMargin = "24,0,0,0";
                    }
                }
            }


            // =========================================================
            // 4. ⭐ 如果剛剛展開 Group
            //
            // 不自己建立 ItemsSource。
            //
            // 直接使用原本的 FilterRomList，
            // 讓它按照既有邏輯重新建立列表。
            // =========================================================

            if (groupWasExpanded)
            {
                FilterRomList(
                    _currentSearchCriteria,
                    _currentSearchKeyword);

                // FilterRomList 會立即重建 ItemsSource，
                // 但讓 WPF 有一個 UI cycle 建立 DataGrid container。
                await Dispatcher.InvokeAsync(
                    () => { },
                    DispatcherPriority.Loaded);

                RomDataGrid.UpdateLayout();
            }


            // =========================================================
            // 5. ⭐ 再從「目前 DataGrid 裡面」
            //    找真正要選取的物件
            //
            // 絕對不要直接假設 targetRom 就是 ItemsSource 中
            // 的同一個 Item。
            // =========================================================

            GameRom? gridTarget = null;

            // =========================================================
            // ⭐ 目前 DataGrid 中尋找真正的目標
            //
            // MAME Merge 模式：
            // Parent / Child RomPath 可能相同。
            // 所以這裡也必須 MameName 優先。
            // =========================================================

            if (!string.IsNullOrEmpty(targetRom.GroupId))
            {
                gridTarget = RomDataGrid.Items
                    .OfType<GameRom>()
                    .FirstOrDefault(r =>
                        string.Equals(r.GroupId, targetRom.GroupId, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(r.Platform, targetRom.Platform, StringComparison.OrdinalIgnoreCase) &&
                        ((savedSelectionType.Equals("Parent", StringComparison.OrdinalIgnoreCase) && r.IsGroupParent) ||
                         (savedSelectionType.Equals("Child", StringComparison.OrdinalIgnoreCase) && r.IsGroupChild) ||
                         (savedSelectionType.Equals("Normal", StringComparison.OrdinalIgnoreCase) && !r.IsGroupParent && !r.IsGroupChild)) &&
                        (!savedSelectionType.Equals("Child", StringComparison.OrdinalIgnoreCase) ||
                         (string.IsNullOrWhiteSpace(targetRom.MameName) ||
                          string.Equals(r.MameName, targetRom.MameName, StringComparison.OrdinalIgnoreCase)) &&
                         (string.IsNullOrWhiteSpace(targetRom.RomPath) ||
                          string.Equals(r.RomPath, targetRom.RomPath, StringComparison.OrdinalIgnoreCase))));
            }

            if (gridTarget == null && !string.IsNullOrEmpty(targetRom.MameName))
            {
                gridTarget = RomDataGrid.Items
                    .OfType<GameRom>()
                    .FirstOrDefault(r =>
                        !string.IsNullOrEmpty(r.MameName) &&
                        r.MameName.Equals(
                            targetRom.MameName,
                            StringComparison.OrdinalIgnoreCase) &&
                        (string.IsNullOrWhiteSpace(savedSelectionType) ||
                         (savedSelectionType.Equals("Parent", StringComparison.OrdinalIgnoreCase) && r.IsGroupParent) ||
                         (savedSelectionType.Equals("Child", StringComparison.OrdinalIgnoreCase) && r.IsGroupChild) ||
                         (savedSelectionType.Equals("Normal", StringComparison.OrdinalIgnoreCase) && !r.IsGroupParent && !r.IsGroupChild)));
            }

            // =========================================================
            // MameName 找不到才用 RomPath
            // =========================================================

            if (gridTarget == null &&
                !string.IsNullOrEmpty(targetRom.RomPath))
            {
                var pathMatches = RomDataGrid.Items
                    .OfType<GameRom>()
                    .Where(r =>
                        !string.IsNullOrEmpty(r.RomPath) &&
                        string.Equals(
                            r.RomPath,
                            targetRom.RomPath,
                            StringComparison.OrdinalIgnoreCase))
                    .ToList();

                // 只有真的只有一筆時，才可以安全使用 RomPath
                if (pathMatches.Count == 1)
                {
                    gridTarget = pathMatches[0];
                }
            }


            // =========================================================
            // 6. 如果 Child 還沒進 DataGrid
            //    再等一次 Loaded
            // =========================================================

            if (gridTarget == null)
            {
                await Dispatcher.InvokeAsync(
                    () => { },
                    DispatcherPriority.Render);

                RomDataGrid.UpdateLayout();

                // 先用 MameName
                if (gridTarget == null && !string.IsNullOrEmpty(targetRom.GroupId))
                {
                    gridTarget = RomDataGrid.Items
                        .OfType<GameRom>()
                        .FirstOrDefault(r =>
                            string.Equals(r.GroupId, targetRom.GroupId, StringComparison.OrdinalIgnoreCase) &&
                            ((savedSelectionType.Equals("Parent", StringComparison.OrdinalIgnoreCase) && r.IsGroupParent) ||
                             (savedSelectionType.Equals("Child", StringComparison.OrdinalIgnoreCase) && r.IsGroupChild) ||
                             (savedSelectionType.Equals("Normal", StringComparison.OrdinalIgnoreCase) && !r.IsGroupParent && !r.IsGroupChild)));
                }

                if (gridTarget == null && !string.IsNullOrEmpty(targetRom.MameName))
                {
                    gridTarget = RomDataGrid.Items
                        .OfType<GameRom>()
                        .FirstOrDefault(r =>
                            !string.IsNullOrEmpty(r.MameName) &&
                            r.MameName.Equals(
                                targetRom.MameName,
                                StringComparison.OrdinalIgnoreCase));
                }

                // 最後才用唯一 RomPath
                if (gridTarget == null &&
                    !string.IsNullOrEmpty(targetRom.RomPath))
                {
                    var pathMatches = RomDataGrid.Items
                        .OfType<GameRom>()
                        .Where(r =>
                            !string.IsNullOrEmpty(r.RomPath) &&
                            string.Equals(
                                r.RomPath,
                                targetRom.RomPath,
                                StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    if (pathMatches.Count == 1)
                    {
                        gridTarget = pathMatches[0];
                    }
                }
            }

            if (gridTarget == null)
                return;


            // =========================================================
            // 7. ⭐ 精準選取 Child
            // =========================================================

            // ⭐ 開機 / F5 還原時 _isRestoringState 會暫時攔截
            // RomDataGrid_SelectionChanged，因此不能只靠 SelectionChanged
            // 來同步 _selectedGame。否則畫面雖然已經選到遊戲，
            // 但圖檔編輯等功能仍會認為「沒有選取遊戲」。
            _selectedGame = gridTarget;

            RomDataGrid.SelectedItem = null;
            RomDataGrid.SelectedIndex = -1;

            RomDataGrid.SelectedItem = gridTarget;
            RomDataGrid.SelectedIndex =
                RomDataGrid.Items.IndexOf(gridTarget);

            RomDataGrid.ScrollIntoView(gridTarget);


            // =========================================================
            // 8. ⭐⭐⭐ 真正把 Keyboard Focus 搶回 DataGrid
            //
            // 注意：
            //
            // 之前只 row.Focus() 不夠。
            // TreeViewItem 在開機還原時明確呼叫了 Focus()，
            // 所以鍵盤焦點可能仍然停在 TreeView。
            //
            // 這裡最後明確把 Keyboard Focus 指向 DataGrid。
            // =========================================================

            await Dispatcher.InvokeAsync(
                () =>
                {
                    RomDataGrid.UpdateLayout();

                    RomDataGrid.Focus();
                    Keyboard.Focus(RomDataGrid);

                    if (RomDataGrid.ItemContainerGenerator
                            .ContainerFromItem(gridTarget)
                        is DataGridRow row)
                    {
                        row.Focus();

                        // ⭐ Row Focus 後再強制一次 Keyboard Focus
                        Keyboard.Focus(row);

                        // ⭐ 最終再確保 DataGrid 是鍵盤焦點的作用範圍
                        FocusManager.SetFocusedElement(
                            this,
                            row);
                    }
                    else
                    {
                        RomDataGrid.Focus();
                        Keyboard.Focus(RomDataGrid);

                        FocusManager.SetFocusedElement(
                            this,
                            RomDataGrid);
                    }
                },
                DispatcherPriority.Input);


            // =========================================================
            // 9. 最後更新預覽
            // =========================================================

            UpdateRightPanelPreview();
        }
        private async Task FocusAndScrollToRom(string targetRomPath)
        {
            if (string.IsNullOrEmpty(targetRomPath) || RomDataGrid.ItemsSource == null) return;

            var foundRom = _allScannedRoms.FirstOrDefault(r => r.RomPath == targetRomPath);
            if (foundRom == null) return;

            // 單純做好選取；編輯模式下若目前正在保護 ScrollBar，
            // 絕對不能因為群組建立 / 解除群組等後續定位再次捲動。
            RomDataGrid.SelectedItem = foundRom;

            if (_suppressDataGridAutoScrollAfterBatch)
                return;

            RomDataGrid.ScrollIntoView(foundRom);
        }
        private T? GetDescendantByType<T>(Visual element) where T : Visual
        {
            if (element == null) return null;
            if (element is T) return (T)element;
            T? foundElement = null;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            {
                Visual child = (Visual)VisualTreeHelper.GetChild(element, i);
                foundElement = GetDescendantByType<T>(child);
                if (foundElement != null) break;
            }
            return foundElement;
        }

        // ============================================================
        // 取得目前真正選中的遊戲
        //
        // Traditional 模式有時畫面上的選取狀態已經恢復，
        // 但 RomDataGrid.SelectedItem 暫時沒有同步。
        // 優先使用 SelectedItem；若沒有，再使用 _selectedGame，
        // 但必須確認它仍存在於目前 DataGrid。
        // ============================================================
        private GameRom? GetCurrentSelectedGame()
        {
            if (RomDataGrid.SelectedItem is GameRom selectedRom)
                return selectedRom;

            if (_selectedGame != null &&
                RomDataGrid.Items.Contains(_selectedGame))
            {
                return _selectedGame;
            }

            return null;
        }

        private async void RomDataGrid_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.OriginalSource is System.Windows.Controls.TextBox) return;

            // 🔒 資料編輯模式下，字母 / 數字不能再被這個事件拿去做遊戲搜尋。
            // PreviewTextInput 會先負責「選格後直接打字 → 進入 Cell 編輯」。
            if (_isEditingMode)
                return;

            char targetChar = '\0';
            string pressedKey = e.Key.ToString();
            if (pressedKey.Length == 1 && char.IsLetter(pressedKey[0]))
            {
                targetChar = char.ToUpper(pressedKey[0]);
            }
            else if (pressedKey.Length == 2 && pressedKey.StartsWith("D") && char.IsDigit(pressedKey[1]))
            {
                targetChar = pressedKey[1];
            }
            else if (pressedKey.StartsWith("NumPad") && pressedKey.Length == 7 && char.IsDigit(pressedKey[6]))
            {
                targetChar = pressedKey[6];
            }
            if (RomDataGrid.ItemsSource == null) return;

            if (targetChar != '\0')
            {
                _searchResetTimer?.Stop();
                _searchPrefixBuffer += targetChar;
                _searchResetTimer?.Start();

                string searchPattern = _searchPrefixBuffer;
                TxtStatus.Text = $"🔍 正在尋找開頭為 \"{searchPattern}\" 的遊戲...";

                GameRom? targetRom = null;
                foreach (var item in RomDataGrid.ItemsSource)
                {
                    if (item is GameRom rom && !string.IsNullOrEmpty(rom.RomName))
                    {
                        string cleanName = rom.RomName.TrimStart();
                        if (cleanName.StartsWith(searchPattern, StringComparison.OrdinalIgnoreCase))
                        {
                            targetRom = rom;
                            break;
                        }
                    }
                }

                if (targetRom != null && !string.IsNullOrEmpty(targetRom.RomPath))
                {
                    e.Handled = true;
                    await FocusAndScrollToRom(targetRom.RomPath);
                }
            }
        }

        private void BtnLaunchGame_Click(object sender, RoutedEventArgs e)
        {
            // =========================================================
            // ⭐ 取得目前真正選中的遊戲
            //
            // 傳統模式 → RomDataGrid.SelectedItem
            // 卡片模式 → RomCardListBox.SelectedItem
            // =========================================================
            GameRom? selectedRom = null;

            if (_isModernCardView)
            {
                selectedRom = RomCardListBox?.SelectedItem as GameRom;
            }
            else
            {
                selectedRom = RomDataGrid?.SelectedItem as GameRom;
            }

            if (selectedRom == null)
            {
                MessageBox.Show("請先從右側列表中選擇一款你想遊玩的遊戲！", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (string.IsNullOrWhiteSpace(selectedRom.RomPath) || !System.IO.File.Exists(selectedRom.RomPath))
            {
                TxtStatus.Text = $"❌ 啟動失敗！檔案已不存在：{selectedRom.RomPath}，禁止執行遊戲！";
                System.Media.SystemSounds.Hand.Play();
                return;
            }

            if (string.IsNullOrEmpty(selectedRom.Platform))
            {
                MessageBox.Show("該遊戲未指定平台，無法對應模擬器！", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var platformConfig = _customPlatforms.Find(p => p.PlatformName.Equals(selectedRom.Platform, StringComparison.OrdinalIgnoreCase));

            if (platformConfig == null || platformConfig.Emulators == null || platformConfig.Emulators.Count == 0)
            {
                MessageBox.Show($"目前平台【{selectedRom.Platform}】尚未設定任何模擬器！\n請先到「修改平台」中綁定模擬器核心。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 🎯 執行啟動的共用輔助函式
            void LaunchSelectedEmulator(Emulator emu)
            {
                // 統一呼叫檢查哨，若未通過則直接返回
                if (!ValidateEmulatorLaunch(emu)) return;

                ExecuteRomWithEmulator(selectedRom, emu);
            }

            if (platformConfig.Emulators.Count == 1)
            {
                LaunchSelectedEmulator(platformConfig.Emulators[0]);
            }
            else
            {
                ContextMenu emuMenu = new ContextMenu();
                foreach (var emu in platformConfig.Emulators)
                {
                    var currentEmu = emu;
                    MenuItem item = new MenuItem();
                    item.Header = $"▶ 使用 {currentEmu.EmulatorName} 執行";
                    // 這裡改用包裝好的 LaunchSelectedEmulator
                    item.Click += (s, args) => { LaunchSelectedEmulator(currentEmu); };
                    emuMenu.Items.Add(item);
                }

                emuMenu.PlacementTarget = sender as Button;
                emuMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                emuMenu.IsOpen = true;
            }
        }

        private void BtnLaunchGame_RightClick(object sender, RoutedEventArgs e)
        {
            GameRom? selectedRom = null;

            // Modern 卡片模式：從卡片清單取得目前選中的遊戲
            if (_isModernCardView)
            {
                selectedRom = RomCardListBox.SelectedItem as GameRom;
            }
            // Traditional 傳統模式：維持原本的 DataGrid 選取流程
            else
            {
                selectedRom = RomDataGrid.SelectedItem as GameRom;
            }

            if (selectedRom == null)
            {
                MessageBox.Show(
                    "請先從右側列表中選擇一款你想遊玩的遊戲！",
                    "提示",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }

            if (string.IsNullOrEmpty(selectedRom.Platform))
            {
                MessageBox.Show("該遊戲未指定平台，無法對應模擬器！", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var platformConfig = _customPlatforms.Find(p => p.PlatformName.Equals(selectedRom.Platform, StringComparison.OrdinalIgnoreCase));

            if (platformConfig == null || platformConfig.Emulators == null || platformConfig.Emulators.Count == 0)
            {
                MessageBox.Show($"目前平台【{selectedRom.Platform}】尚未設定任何模擬器！\n請先到「修改平台」中綁定模擬器核心。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 取得預設模擬器
            var defaultEmu = platformConfig.Emulators[0];

            // 🎯【檢查哨】：右鍵啟動同樣需要驗證模擬器有效性
            if (!ValidateEmulatorLaunch(defaultEmu))
            {
                return; // 若路徑無效或捷徑缺失，直接終止啟動，並由檢查哨發出警告
            }

            ExecuteRomWithEmulator(selectedRom, defaultEmu);
        }
        private async void ExecuteRomWithEmulator(GameRom rom, Emulator emu)
        {
            if (rom == null || emu == null) return;

            try
            {
                string fullRomPath = rom.RomPath;
                string pureRomName = !string.IsNullOrEmpty(rom.RomFileName)
                    ? rom.RomFileName
                    : System.IO.Path.GetFileNameWithoutExtension(fullRomPath);

                string romNoExtPath = string.IsNullOrWhiteSpace(fullRomPath)
                    ? ""
                    : System.IO.Path.ChangeExtension(fullRomPath, null);
                string romMameName = string.IsNullOrWhiteSpace(rom.MameName)
                    ? ""
                    : System.IO.Path.ChangeExtension(rom.MameName, null);

                TxtStatus.Text = $"正在整備自動化環境，準備啟動遊戲【{rom.RomName}】...";

                if (emu.LaunchJoy2Key && !string.IsNullOrWhiteSpace(emu.JoyToKeyCommand))
                {
                    try
                    {
                        string j2kCmd = emu.JoyToKeyCommand
                            .Replace("%ROM%", fullRomPath)
                            .Replace("%ROMNAME%", pureRomName)
                            .Replace("{rom_path}", fullRomPath)
                            .Trim();

                        ExecuteCommandHidden(j2kCmd);
                        TxtStatus.Text = "🕹️ JoyToKey 已發動，等待搖桿環境就緒...";
                        await System.Threading.Tasks.Task.Delay(400);
                    }
                    catch (Exception ex)
                    {
                        TxtStatus.Text = $"⚠️ JoyToKey 啟動失敗: {ex.Message}";
                    }
                }

                if (emu.MountDiscBeforeRun && !string.IsNullOrWhiteSpace(emu.MountCommand))
                {
                    try
                    {
                        string mountCmd = emu.MountCommand
                            .Replace("%ROMNOEXT%", romNoExtPath)
                            .Replace("%ROM%", fullRomPath)
                            .Replace("%ROMNAME%", pureRomName)
                            .Replace("{rom_path}", fullRomPath)
                            .Trim();

                        ExecuteCommandHidden(mountCmd);
                        TxtStatus.Text = "💿 虛擬光碟掛載命令已送出，等待 Windows 檔案系統載入磁碟...";
                        await System.Threading.Tasks.Task.Delay(1800);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"虛擬光碟掛載失敗，模擬器仍將嘗試開啟：\n{ex.Message}", "自動化警告", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }

                // 啟動前：更新圖示提示文字
                if (_notifyIcon != null)
                {
                    string status = $"正在運行 {rom.Platform} 平台的 {rom.RomName} 遊戲";
                    if (status.Length > 63)
                    {
                        status = status.Substring(0, 60) + "..."; // 截斷並補上省略號
                    }
                    _notifyIcon.Text = status; // 確保指派的文字在合法範圍內
                }
                // 遊戲啟動前：鎖定狀態
                IsGameRunning = true;
                TxtStatus.Text = $"▶ 模擬器啟動中：【{rom.RomName}】";
                // ⭐ 模擬器執行期間，GPC 主視窗完全隱藏，連工作列上的 GPC 按鈕也移除。
                //    避免使用者誤點工作列 GPC icon 時，Windows 將隱藏中的主視窗重新顯示。
                this.ShowInTaskbar = false;
                this.Hide();

                // 2. 核心啟動邏輯重構
                System.Diagnostics.Process? gameProcess = null;

                if (emu.UseShortcutLaunch)
                {
                    // 捷徑模式：使用 Shell 啟動
                    var startInfo = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = $"\"{fullRomPath}\"", // 這裡 fullRomPath 就是 .lnk 檔案的路徑
                        UseShellExecute = true
                    };
                    gameProcess = System.Diagnostics.Process.Start(startInfo);
                }
                else
                {
                    // 原生模擬器模式：組裝參數
                    string arguments = BuildEmulatorArguments(emu, rom, fullRomPath, romNoExtPath, pureRomName, romMameName);
                    var startInfo = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = emu.ExecutablePath,
                        Arguments = arguments,
                        UseShellExecute = emu.UseShellExecute ?? false,
                        WorkingDirectory = System.IO.Path.GetDirectoryName(emu.ExecutablePath)
                    };
                    gameProcess = System.Diagnostics.Process.Start(startInfo);
                }

                // 3. 監控邏輯：無論是哪種啟動方式，統一等待
                if (gameProcess != null)
                {
                    await WaitForGameExit(gameProcess, emu, rom, fullRomPath);
                }
                // 遊戲結束後：解鎖狀態
                IsGameRunning = false;

                // 如果使用者在遊戲期間從通知區右鍵選擇「關閉程式」，
                // 就不要再把已關閉的主視窗重新顯示出來。
                if (_windowClosingOrClosed || Application.Current?.Dispatcher.HasShutdownStarted == true)
                    return;

                // 遊戲結束後恢復工作列按鈕。
                this.ShowInTaskbar = true;

                // 結束後：恢復預設提示文字
                if (_notifyIcon != null)
                {
                    _notifyIcon.Text = "Game Power Center - 復古遊戲管理前端";
                }
                this.Show();
                this.Focus();
                TxtStatus.Text = $"🎮 遊戲【{rom.RomName}】執行結束，主視窗已還原。";

                if (emu.UnmountDiscAfterExit && !string.IsNullOrWhiteSpace(emu.UnmountCommand))
                {
                    try
                    {
                        TxtStatus.Text = "♻️ 正在執行光碟退場機制，清理虛擬光碟機...";

                        string unmountCmd = emu.UnmountCommand
                            .Replace("%ROMNOEXT%", romNoExtPath)
                            .Replace("%ROM%", fullRomPath)
                            .Replace("%ROMNAME%", pureRomName)
                            .Replace("{rom_path}", fullRomPath)
                            .Trim();

                        ExecuteCommandHidden(unmountCmd);
                    }
                    catch (Exception ex)
                    {
                        TxtStatus.Text = $"⚠️ 虛擬光碟卸載失敗: {ex.Message}";
                    }
                }
            }
            catch (Exception ex)
            {
                // 若發生錯誤，確保恢復文字
                if (_notifyIcon != null)
                    _notifyIcon.Text = "Game Power Center - 復古遊戲管理前端";

                if (!_windowClosingOrClosed && Application.Current?.Dispatcher.HasShutdownStarted != true)
                {
                    this.ShowInTaskbar = true;
                    this.Show();
                    MessageBox.Show($"遊戲啟動鏈結崩潰: {ex.Message}", "執行錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
        // 🎯 這是你需要的「監控哨」，處理兩種不同的等待模式
        // 🎯 第一層模擬器穩定監控
        private async Task WaitForGameExit(System.Diagnostics.Process? initialProcess, Emulator emu, GameRom rom, string romPath)
        {
            if (!emu.UseShortcutLaunch)
            {
                // =========================================================
                // 🎯 第一層模擬器穩定監控
                //
                // initialProcess 就是 Process.Start() 回傳的第一層模擬器。
                //
                // 不掃描所有 Process
                // 不找 Parent PID
                // 不找 Child PID
                // 不建立 Process Tree
                // =========================================================

                TxtStatus.Text = "🔍 正在整備監控環境...";

                if (initialProcess == null)
                {
                    TxtStatus.Text = "⚠️ 無法取得模擬器進程。";
                    return;
                }

                int emulatorPid = initialProcess.Id;

                string emulatorName;

                try
                {
                    emulatorName = initialProcess.ProcessName;
                }
                catch
                {
                    emulatorName =
                        Path.GetFileNameWithoutExtension(
                            emu.ExecutablePath);
                }

                TxtStatus.Text =
                    $"👁️ 監控中：{emulatorName} (PID {emulatorPid})";

                //System.Diagnostics.Debug.WriteLine(
                //    $"[GAME TRACKER] FIRST LAYER = {emulatorName}");

                //System.Diagnostics.Debug.WriteLine(
                //    $"[GAME TRACKER] PID = {emulatorPid}");

                // =========================================================
                // ⭐ 核心：
                // 直接等待第一層模擬器結束
                // =========================================================

                try
                {
                    await initialProcess.WaitForExitAsync();
                }
                catch (InvalidOperationException)
                {
                    // Process 已經結束 / Handle 無效
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    // Windows 無法再取得 Process 狀態
                }

                TxtStatus.Text =
                    $"🎮 模擬器已結束：{emulatorName}";
            }
            else
            {
                // =========================================================
                // 🎯 捷徑模式監控
                //
                // Explorer 只是負責開啟 .lnk，
                // 真正的遊戲 Process 不會是 initialProcess。
                //
                // 因此：
                // 1. 啟動前記錄所有 PID
                // 2. 等待捷徑所啟動的遊戲出現
                // 3. 找出「新的 PID」
                // 4. 鎖定該 Process
                // 5. 直接等待該 Process 結束
                //
                // ⭐ 不使用 Parent PID
                // ⭐ 不建立 Process Tree
                // ⭐ 不掃描遊戲目錄
                // =========================================================

                TxtStatus.Text = "🔍 正在監控捷徑啟動的遊戲...";

                var launcherExclusions = new HashSet<string>(
                    StringComparer.OrdinalIgnoreCase)
    {
        "explorer",
        "steam",
        "steamwebhelper",
        "epicgameslauncher",
        "epicwebhelper"
    };

                // ---------------------------------------------------------
                // 1. 記錄啟動前所有 Process PID
                // ---------------------------------------------------------

                var beforeProcessIds = new HashSet<int>();

                try
                {
                    foreach (var p in System.Diagnostics.Process.GetProcesses())
                    {
                        try
                        {
                            beforeProcessIds.Add(p.Id);
                        }
                        catch
                        {
                            // Process 在列舉期間剛好結束
                        }
                        finally
                        {
                            try
                            {
                                p.Dispose();
                            }
                            catch
                            {
                            }
                        }
                    }
                }
                catch
                {
                }

                //System.Diagnostics.Debug.WriteLine(
                //    $"[GAME TRACKER] SHORTCUT BEFORE PID COUNT = {beforeProcessIds.Count}");

                // ---------------------------------------------------------
                // 2. 等待遊戲啟動
                //
                // 保留原本 8 秒的冷靜期，避免遊戲啟動器尚未完成。
                // ---------------------------------------------------------

                await Task.Delay(8000);

                // ---------------------------------------------------------
                // 3. 找出啟動後新增的 Process
                // ---------------------------------------------------------

                System.Diagnostics.Process? targetProcess = null;

                try
                {
                    foreach (var p in System.Diagnostics.Process.GetProcesses())
                    {
                        try
                        {
                            // 啟動前已經存在的 PID 不考慮
                            if (beforeProcessIds.Contains(p.Id))
                                continue;

                            string processName = p.ProcessName;

                            // 排除我們知道不是遊戲本體的 Process
                            if (launcherExclusions.Contains(processName))
                                continue;

                            // 找到第一個新的 Process
                            targetProcess = p;

                            //System.Diagnostics.Debug.WriteLine(
                            //    $"[GAME TRACKER] SHORTCUT NEW PROCESS = {processName}");

                            //System.Diagnostics.Debug.WriteLine(
                            //    $"[GAME TRACKER] SHORTCUT PID = {p.Id}");

                            break;
                        }
                        catch
                        {
                            // Process 可能在掃描期間剛好結束
                            try
                            {
                                p.Dispose();
                            }
                            catch
                            {
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"[GAME TRACKER] SHORTCUT SCAN ERROR = {ex.Message}");
                }

                // ---------------------------------------------------------
                // 4. 找不到新的 Process
                // ---------------------------------------------------------

                if (targetProcess == null)
                {
                    System.Diagnostics.Debug.WriteLine(
                        "[GAME TRACKER] SHORTCUT 找不到新的 Process");

                    TxtStatus.Text =
                        "⚠️ 無法偵測捷徑啟動的遊戲進程。";

                    // 這裡不要再使用不可靠的 ProcessName fallback
                    // 否則可能誤判其他 Process。
                }
                else
                {
                    // -----------------------------------------------------
                    // 5. 鎖定遊戲 Process
                    // -----------------------------------------------------

                    string targetProcessName;

                    try
                    {
                        targetProcessName = targetProcess.ProcessName;
                    }
                    catch
                    {
                        targetProcessName = "未知遊戲";
                    }

                    int targetPid = targetProcess.Id;

                    TxtStatus.Text =
                        $"👁️ 監控中：{targetProcessName} (PID {targetPid})";

                    //System.Diagnostics.Debug.WriteLine(
                    //    $"[GAME TRACKER] SHORTCUT TRACKING = {targetProcessName}");

                    //System.Diagnostics.Debug.WriteLine(
                    //    $"[GAME TRACKER] SHORTCUT TRACKING PID = {targetPid}");

                    // -----------------------------------------------------
                    // 6. 直接等待這個 Process 結束
                    //
                    // 不再：
                    // - 每 3 秒 GetProcessesByName()
                    // - 掃描整台電腦
                    // - 重新尋找同名 Process
                    //
                    // 這樣可以避免同名遊戲 Process 被誤判。
                    // -----------------------------------------------------

                    try
                    {
                        await targetProcess.WaitForExitAsync();

                        //System.Diagnostics.Debug.WriteLine(
                        //    $"[GAME TRACKER] SHORTCUT EXIT = {targetProcessName}");

                        TxtStatus.Text =
                            $"🎮 遊戲已結束：{targetProcessName}";
                    }
                    catch (InvalidOperationException)
                    {
                        System.Diagnostics.Debug.WriteLine(
                            "[GAME TRACKER] SHORTCUT Process 已失效");
                    }
                    catch (System.ComponentModel.Win32Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine(
                            $"[GAME TRACKER] SHORTCUT Win32Exception = {ex.Message}");
                    }
                    finally
                    {
                        try
                        {
                            targetProcess.Dispose();
                        }
                        catch
                        {
                        }
                    }
                }
            }
            // =========================================================
            // JoyToKey 清理
            // =========================================================

            if (emu.LaunchJoy2Key &&
                !string.IsNullOrWhiteSpace(emu.JoyToKeyCommand))
            {
                var jtkProcesses =
                    System.Diagnostics.Process
                        .GetProcessesByName("JoyToKey");

                foreach (var p in jtkProcesses)
                {
                    try
                    {
                        p.Kill();
                        await p.WaitForExitAsync();
                    }
                    catch
                    {
                    }
                }

                TxtStatus.Text =
                    "🎮 遊戲結束，JoyToKey 已卸載。";
            }
        }

        // 🎯 輔助：將參數組裝邏輯獨立出來，讓 ExecuteRomWithEmulator 更簡潔
        private string BuildEmulatorArguments(Emulator emu, GameRom rom, string fullRomPath, string romNoExtPath, string pureRomName, string romMame)
        {
            string args = "";
            if (!string.IsNullOrWhiteSpace(emu.BaseArguments))
            {
                args = emu.BaseArguments
                    .Replace("%ROMNOEXT%", romNoExtPath)
                    .Replace("%ROM%", fullRomPath)
                    .Replace("%ROMNAME%", pureRomName)
                    .Replace("%ROMMAMENAME%", romMame)
                    .Replace("{rom_path}", fullRomPath);
            }
            else
            {
                args = $"\"{fullRomPath}\"";
            }

            if (!string.IsNullOrWhiteSpace(rom.Parameters))
            {
                args = $"{args.Trim()} {rom.Parameters.Trim()}";
            }
            return args;
        }
        private void ExecuteCommandHidden(string fullCommand)
        {
            if (string.IsNullOrWhiteSpace(fullCommand)) return;

            try
            {
                string exePath = string.Empty;
                string arguments = string.Empty;

                if (fullCommand.StartsWith("\""))
                {
                    int nextQuote = fullCommand.IndexOf("\"", 1);
                    if (nextQuote > 0)
                    {
                        exePath = fullCommand.Substring(1, nextQuote - 1);
                        arguments = fullCommand.Substring(nextQuote + 1).Trim();
                    }
                }
                else
                {
                    int firstSpace = fullCommand.IndexOf(" ");
                    if (firstSpace > 0)
                    {
                        exePath = fullCommand.Substring(0, firstSpace);
                        arguments = fullCommand.Substring(firstSpace + 1).Trim();
                    }
                    else
                    {
                        exePath = fullCommand;
                    }
                }

                if (string.IsNullOrWhiteSpace(exePath)) return;

                var startInfo = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = arguments,
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
                };

                using (var proc = System.Diagnostics.Process.Start(startInfo)) { }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[自動化命令發動失敗]: {ex.Message}");
            }
        }

        private void RomContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            var selectedItems = RomDataGrid?.SelectedItems.Cast<GameRom>().ToList()
                ?? new List<GameRom>();
            if (selectedItems.Count == 0) return;

            var selectedRom = selectedItems.First();

            // =========================================================
            // 🔍 跨平台搜尋相似遊戲
            // 編輯模式時不提供此功能；離開編輯模式後恢復顯示。
            // =========================================================
            if (MenuSearchCrossPlatformSimilar != null)
            {
                MenuSearchCrossPlatformSimilar.Visibility =
                    _isEditingMode
                        ? Visibility.Collapsed
                        : Visibility.Visible;
            }

            if (_cachedGameAISettings != null)
            {
                string targetNameLang = _cachedGameAISettings.TargetLanguage;

                // 🎯 核心修正：精準過濾出多選清單中「真正符合條件」的遊戲
                var eligibleGames = selectedItems.Where(rom =>
                    !string.IsNullOrWhiteSpace(rom.Language) &&
                    !string.Equals(rom.Language, targetNameLang, StringComparison.OrdinalIgnoreCase)
                ).ToList();

                if (eligibleGames.Count > 0)
                {
                    if (eligibleGames.Count == 1)
                    {
                        // 💡 如果過濾後「實際符合的只有 1 款」（就算你勾了多款，但只有1款能查），就顯示單選選單！
                        if (MenuSearchAlias != null && MenuSeparatorAlias != null)
                        {
                            MenuSearchAlias.Visibility = Visibility.Visible;
                            MenuSeparatorAlias.Visibility = Visibility.Visible;
                        }
                        if (MenuSearchAliasBatch != null && MenuSeparatorAlias != null)
                        {
                            MenuSeparatorAlias.Visibility = Visibility.Collapsed;
                            MenuSearchAliasBatch.Visibility = Visibility.Collapsed;
                        }
                    }
                    else
                    {
                        // 💡 如果過濾後有 2 款以上真正符合，才顯示批次選單，並在括號內正確顯示「實際符合的數量」
                        if (MenuSearchAlias != null && MenuSeparatorAlias != null)
                        {
                            MenuSearchAlias.Visibility = Visibility.Collapsed;
                            MenuSeparatorAlias.Visibility = Visibility.Collapsed;
                        }
                        if (MenuSearchAliasBatch != null && MenuSeparatorAlias != null)
                        {
                            MenuSeparatorAlias.Visibility = Visibility.Visible;
                            MenuSearchAliasBatch.Visibility = Visibility.Visible;
                            MenuSearchAliasBatch.Header = $"🔍 批次搜尋遊戲別名/譯名 ({eligibleGames.Count} 款)";
                        }
                    }
                }
                else
                {
                    HideAllAliasMenus();
                }
            }
            else
            {
                HideAllAliasMenus();
            }
            if (string.IsNullOrWhiteSpace(selectedRom.RomPath) || !System.IO.File.Exists(selectedRom.RomPath))
            {
                e.Handled = true;
                if (sender is ContextMenu errorMenu)
                {
                    errorMenu.IsOpen = false;
                }
                TxtStatus.Text = $"⚠️ 檔案已不存在：{selectedRom.RomPath}，右鍵選單已安全封鎖。";
                System.Media.SystemSounds.Hand.Play();
                return;
            }

            if (sender is ContextMenu menu)
            {
                var itemCreateGroup = menu.Items.Cast<Control>().FirstOrDefault(i => i.Name == "MenuCreateGroup") as MenuItem;
                var itemUngroup = menu.Items.Cast<Control>().FirstOrDefault(i => i.Name == "MenuUngroup") as MenuItem;
                var itemToggleGroup = menu.Items.Cast<Control>().FirstOrDefault(i => i.Name == "MenuToggleGroup") as MenuItem;

                // =========================================================
                // 🛠️ 批次修改選單
                // =========================================================
                var itemBatchEdit =
                    menu.Items
                        .OfType<MenuItem>()
                        .FirstOrDefault(i => i.Name == "MenuBatchEdit");

                var itemBatchEditSeparator =
                    menu.Items
                        .OfType<Separator>()
                        .FirstOrDefault(i => i.Name == "MenuBatchEditSeparator");

                var itemBatchEditEmulator =
                    menu.Items
                        .OfType<MenuItem>()
                        .FirstOrDefault(i => i.Name == "MenuBatchEditEmulator");

                if (itemBatchEdit != null && itemBatchEditSeparator != null)
                {
                    // 預設隱藏
                    itemBatchEdit.Visibility = Visibility.Collapsed;
                    itemBatchEditSeparator.Visibility = Visibility.Collapsed;

                    // 只有「資料編輯模式」才允許批次修改
                    if (_isEditingMode && selectedItems.Count > 1)
                    {
                        itemBatchEdit.Visibility = Visibility.Visible;
                        itemBatchEditSeparator.Visibility = Visibility.Visible;

                        itemBatchEdit.Header =
                            $"🛠️ 批次修改 ({selectedItems.Count} 款)";

                        // -------------------------------------------------
                        // 執行模擬器：
                        // 只有所有選取遊戲都是同一個 Platform 才出現
                        // -------------------------------------------------
                        bool isSinglePlatform =
                            selectedItems
                                .Select(r => r.Platform ?? string.Empty)
                                .Distinct(StringComparer.OrdinalIgnoreCase)
                                .Count() == 1;

                        if (itemBatchEditEmulator != null)
                        {
                            itemBatchEditEmulator.Visibility =
                                isSinglePlatform
                                    ? Visibility.Visible
                                    : Visibility.Collapsed;
                        }
                    }
                }

                if (selectedItems.Count > 1)
                {
                    if (itemCreateGroup != null) itemCreateGroup.Visibility = Visibility.Visible;
                    if (itemUngroup != null) itemUngroup.Visibility = Visibility.Collapsed;
                    if (itemToggleGroup != null) itemToggleGroup.Visibility = Visibility.Collapsed;
                    if (MenuExeFav != null) MenuExeFav.Visibility = Visibility.Visible;
                }
                else
                {
                    if (selectedRom.IsGroupParent)
                    {
                        if (itemCreateGroup != null) itemCreateGroup.Visibility = Visibility.Collapsed;
                        if (itemUngroup != null) itemUngroup.Visibility = Visibility.Visible;
                        if (itemToggleGroup != null)
                        {
                            itemToggleGroup.Visibility = Visibility.Visible;
                            itemToggleGroup.Header = selectedRom.IsGroupExpanded ? "📁 收合群組" : "📂 展開群組";
                        }
                        if (MenuExeFav != null) MenuExeFav.Visibility = Visibility.Visible;
                    }
                    else
                    {
                        if (itemCreateGroup != null) itemCreateGroup.Visibility = Visibility.Collapsed;
                        if (itemUngroup != null) itemUngroup.Visibility = Visibility.Collapsed;
                        if (itemToggleGroup != null) itemToggleGroup.Visibility = Visibility.Collapsed;
                        if (MenuExeFav != null) MenuExeFav.Visibility = Visibility.Collapsed;
                    }
                }

                var itemLaunch = menu.Items.Cast<Control>().FirstOrDefault(i => i.Name == "MenuDirectLaunch") as MenuItem;
                var itemLaunchWith = menu.Items.Cast<Control>().FirstOrDefault(i => i.Name == "MenuLaunchWith") as MenuItem;

                if (_isEditingMode)
                {
                    if (itemLaunch != null) itemLaunch.Visibility = Visibility.Collapsed;
                    if (itemLaunchWith != null) itemLaunchWith.Visibility = Visibility.Collapsed;
                    if (MenuSeparatorGroup != null) MenuSeparatorGroup.Visibility = Visibility.Collapsed;
                }
                else
                {
                    if (selectedItems.Count > 1 || selectedRom.IsGroupChild)
                    {
                        if (itemLaunch != null) itemLaunch.Visibility = Visibility.Collapsed;
                        if (itemLaunchWith != null) itemLaunchWith.Visibility = Visibility.Collapsed;
                        if (MenuSeparatorGroup != null) MenuSeparatorGroup.Visibility = Visibility.Collapsed;
                    }
                    else
                    {
                        if (itemLaunch != null) itemLaunch.Visibility = Visibility.Visible;
                        if (itemLaunchWith != null) itemLaunchWith.Visibility = Visibility.Visible;
                        if (MenuSeparatorGroup != null) MenuSeparatorGroup.Visibility = Visibility.Visible;

                        if (itemLaunchWith != null)
                        {
                            BuildEmulatorLaunchMenu(itemLaunchWith, selectedRom);
                        }
                    }
                }
                if (MenuDeleteGame != null)
                {
                    MenuDeleteGame.Visibility =
                        _isEditingMode
                            ? Visibility.Visible
                            : Visibility.Collapsed;
                }

                if (MenuSeparatorDelete != null)
                {
                    MenuSeparatorDelete.Visibility =
                        _isEditingMode
                            ? Visibility.Visible
                            : Visibility.Collapsed;
                }
                var itemExec = menu.Items.Cast<Control>().FirstOrDefault(i => i.Name == "MenuToggleExecutable") as MenuItem;
                if (itemExec != null)
                {
                    itemExec.Visibility = selectedItems.Count > 1 ? Visibility.Collapsed : Visibility.Visible;
                    itemExec.Header = selectedRom.IsExecutable ? "❌ 標記為不可執行" : "⭕ 恢復為可執行";
                    if (MenuFavSeries != null) MenuFavSeries.Visibility = Visibility.Visible;
                }

                var itemFav = menu.Items.Cast<Control>().FirstOrDefault(i => i.Name == "MenuToggleFavorite") as MenuItem;
                if (itemFav != null)
                {
                    // 🎯 支援多選：不再用 Count > 1 隱藏，讓單選與多選都能顯示！
                    itemFav.Visibility = Visibility.Visible;

                    // 💡 智慧判斷標題：
                    // 如果選中的項目中（包含群組展開後的子項目）有任何一個還不是最愛，顯示「加入」；否則顯示「移出」
                    bool hasUnfavorite = selectedItems.Any(item =>
                    {
                        if (item.IsGroupParent && !string.IsNullOrEmpty(item.GroupId) && _groupMap.TryGetValue(item.GroupId, out var children) && children != null)
                        {
                            return children.Any(c => !c.IsFavorite);
                        }
                        return !item.IsFavorite;
                    });

                    if (selectedItems.Count > 1)
                    {
                        itemFav.Header = hasUnfavorite ? $"⭐ 批次加入我的最愛 ({selectedItems.Count} 款)" : $"❌ 批次移出我的最愛 ({selectedItems.Count} 款)";
                    }
                    else
                    {
                        itemFav.Header = selectedRom.IsFavorite ? "❌ 移出我的最愛" : "⭐ 加入我的最愛";
                    }

                    if (MenuFavSeries != null) MenuFavSeries.Visibility = Visibility.Visible;
                }

                var itemAddToSeries = menu.Items.Cast<Control>().FirstOrDefault(i => i.Name == "MenuAddToSeries") as MenuItem;
                var itemRemoveFromSeries = menu.Items.Cast<Control>().FirstOrDefault(i => i.Name == "MenuRemoveFromSeries") as MenuItem;

                if (itemAddToSeries != null)
                {
                    itemAddToSeries.Items.Clear();

                    if (_customSeries.Count == 0)
                    {
                        var noSeriesItem = new MenuItem { Header = "(目前尚未建立任何系列)", IsEnabled = false };
                        itemAddToSeries.Items.Add(noSeriesItem);
                    }
                    else
                    {
                        foreach (var series in _customSeries)
                        {
                            var subItem = new MenuItem { Header = $"⭐ {series.SeriesName}", Tag = series.SeriesName };
                            subItem.Click += async (subSender, subE) =>
                            {
                                if (subSender is MenuItem clickItem && clickItem.Tag != null)
                                {
                                    string targetSeries = clickItem.Tag.ToString()!;

                                    // 🌟【關鍵優化】：收集所有要真正加入該系列的清單（自動濾除或展開 Parent）
                                    var targetRomsToAssign = new List<GameRom>();

                                    foreach (var item in selectedItems)
                                    {
                                        if (item.IsGroupParent)
                                        {
                                            // 如果選中含有 Parent，自動將其底下的所有 Child 全部加入系列！
                                            if (!string.IsNullOrEmpty(item.GroupId) && _groupMap.TryGetValue(item.GroupId, out var children) && children != null)
                                            {
                                                foreach (var child in children)
                                                {
                                                    if (!targetRomsToAssign.Contains(child))
                                                        targetRomsToAssign.Add(child);
                                                }
                                            }
                                        }
                                        else
                                        {
                                            // 一般單機遊戲或獨立 Child 直接加入
                                            if (!targetRomsToAssign.Contains(item))
                                                targetRomsToAssign.Add(item);
                                        }
                                    }

                                    if (targetRomsToAssign.Count == 0)
                                    {
                                        TxtStatus.Text = "⚠️ 沒有可加入經典系列的有效遊戲項目。";
                                        return;
                                    }

                                    TxtStatus.Text = $"📦 正在將【{targetRomsToAssign.Count}】款項目加入經典系列【{targetSeries}】...";

                                    // 批次賦予 Series
                                    foreach (var rom in targetRomsToAssign)
                                    {
                                        rom.Series = targetSeries;
                                    }

                                    await SaveRomCacheToDiskAsync();
                                    RefreshListKeepSearchMode();
                                    //UpdatePlatformTreeView();

                                    TxtStatus.Text = $"✅ 已將【{targetRomsToAssign.Count}】款項目成功加入經典系列：{targetSeries}，並維持當前視野。";
                                }
                            };
                            itemAddToSeries.Items.Add(subItem);
                        }
                    }
                }
                if (itemRemoveFromSeries != null)
                {
                    bool anyHasSeries = selectedItems.Any(r => !string.IsNullOrEmpty(r.Series));
                    itemRemoveFromSeries.Visibility = anyHasSeries ? Visibility.Visible : Visibility.Collapsed;
                }
            }
        }
        private void DeleteSelectedGames()
        {
            // =========================================================
            // 1. 必須處於編輯模式
            // =========================================================

            if (!_isEditingMode)
            {
                TxtStatus.Text =
                    "🔒 目前為「唯讀模式」，欲移除遊戲清單請先開啟「資料編輯模式」。";

                return;
            }


            // =========================================================
            // 2. 取得目前選取項目
            // =========================================================

            var selectedRoms =
                RomDataGrid.SelectedItems
                    .OfType<GameRom>()
                    .ToList();

            if (selectedRoms.Count == 0)
            {
                TxtStatus.Text =
                    "⚠️ 請先在右邊遊戲格子中選取要移除的遊戲項目。";

                return;
            }


            // =========================================================
            // 3. 找出被選取的 Group Parent
            // =========================================================

            var selectedParents =
                selectedRoms
                    .Where(r => r.IsGroupParent)
                    .ToList();


            // =========================================================
            // 4. 如果有選取 Group Parent
            //    必須確認「整個群組一起刪除」
            // =========================================================

            if (selectedParents.Count > 0)
            {
                int totalChildCount = 0;

                foreach (var parent in selectedParents)
                {
                    if (string.IsNullOrEmpty(parent.GroupId))
                        continue;

                    string mapKey =
                        $"{parent.Platform}_{parent.GroupId}";

                    if (_groupMap.TryGetValue(
                            mapKey,
                            out var children))
                    {
                        totalChildCount += children.Count;
                    }
                }

                string parentNames =
                    string.Join(
                        "、",
                        selectedParents.Select(p => p.RomName));

                string warningMessage =
                    selectedParents.Count == 1
                        ? $"⚠️ 遊戲【{parentNames}】是群組容器。\n\n" +
                          $"若直接刪除群組，將一併刪除群組內的 {totalChildCount} 款子遊戲。\n\n" +
                          "確定要刪除整個群組嗎？"
                        : $"⚠️ 您選取了 {selectedParents.Count} 個群組容器。\n\n" +
                          $"刪除群組將一併刪除這些群組內的 {totalChildCount} 款子遊戲。\n\n" +
                          "確定要刪除整個群組嗎？";

                MessageBoxResult groupResult =
                    MessageBox.Show(
                        warningMessage,
                        "刪除群組確認",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Warning);

                if (groupResult != MessageBoxResult.Yes)
                    return;
            }
            else
            {
                // =====================================================
                // 5. 一般遊戲 / Child 的一般確認
                // =====================================================

                string normalMessage =
                    selectedRoms.Count == 1
                        ? $"確定要將遊戲【{selectedRoms[0].RomName}】自目前的顯示清單中移除嗎？"
                        : $"確定要將選中的【{selectedRoms.Count}】款遊戲自目前的顯示清單中整批移除嗎？";

                MessageBoxResult normalResult =
                    MessageBox.Show(
                        normalMessage +
                        "\n\n(注意：此動作目前僅在編輯模式中暫存，按下「資料鎖定」後才會真正寫入硬碟快取。)",
                        "移除遊戲確認",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question);

                if (normalResult != MessageBoxResult.Yes)
                    return;
            }


            try
            {
                // =====================================================
                // 6. 結束目前 DataGrid 編輯
                // =====================================================

                RomDataGrid.CancelEdit(
                    DataGridEditingUnit.Cell);

                RomDataGrid.CancelEdit(
                    DataGridEditingUnit.Row);


                // =====================================================
                // 7. 建立真正要刪除的集合
                // =====================================================

                var deleteSet =
                    new HashSet<GameRom>();


                // =====================================================
                // 8. 處理每一個選取項目
                // =====================================================

                foreach (var selectedRom in selectedRoms)
                {
                    // -------------------------------------------------
                    // A. Group Parent
                    // -------------------------------------------------

                    if (selectedRom.IsGroupParent)
                    {
                        deleteSet.Add(selectedRom);

                        if (!string.IsNullOrEmpty(selectedRom.GroupId))
                        {
                            string mapKey =
                                $"{selectedRom.Platform}_{selectedRom.GroupId}";

                            if (_groupMap.TryGetValue(
                                    mapKey,
                                    out var children))
                            {
                                foreach (var child in children)
                                {
                                    deleteSet.Add(child);
                                }
                            }
                        }

                        continue;
                    }


                    // -------------------------------------------------
                    // B. 一般遊戲
                    // -------------------------------------------------

                    if (!selectedRom.IsGroupChild)
                    {
                        deleteSet.Add(selectedRom);
                        continue;
                    }


                    // -------------------------------------------------
                    // C. Group Child
                    // -------------------------------------------------

                    if (string.IsNullOrEmpty(selectedRom.GroupId))
                    {
                        // 防呆：
                        // 標記為 Child 但沒有 GroupId，
                        // 直接當一般遊戲刪除。
                        deleteSet.Add(selectedRom);
                        continue;
                    }


                    string childMapKey =
                        $"{selectedRom.Platform}_{selectedRom.GroupId}";

                    if (!_groupMap.TryGetValue(
                            childMapKey,
                            out var groupChildren))
                    {
                        // 防呆：
                        // 找不到群組索引，直接刪除該 Child。
                        deleteSet.Add(selectedRom);
                        continue;
                    }


                    // -------------------------------------------------
                    // 找 Parent
                    // -------------------------------------------------

                    var parentRom =
                        _allScannedRoms.FirstOrDefault(r =>
                            r.IsGroupParent &&
                            string.Equals(
                                r.Platform,
                                selectedRom.Platform,
                                StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(
                                r.GroupId,
                                selectedRom.GroupId,
                                StringComparison.OrdinalIgnoreCase));


                    // -------------------------------------------------
                    // 計算刪除後還剩多少 Child
                    // -------------------------------------------------

                    int remainingChildren =
                        groupChildren.Count(c =>
                            !deleteSet.Contains(c) &&
                            !selectedRoms.Contains(c));


                    if (remainingChildren == 1 &&
                        parentRom != null)
                    {
                        // =================================================
                        // ⭐ 關鍵規則
                        //
                        // 刪掉 Child 後只剩最後一個 Child：
                        // → 解散整個群組
                        // → 刪掉 Parent
                        // → 最後一個 Child 恢復成普通遊戲
                        // =================================================

                        var lastChild =
                            groupChildren.FirstOrDefault(c =>
                                !deleteSet.Contains(c) &&
                                !selectedRoms.Contains(c) &&
                                !ReferenceEquals(c, selectedRom));

                        if (lastChild != null)
                        {
                            // 刪除 Parent
                            deleteSet.Add(parentRom);

                            // 將最後一個 Child 還原成普通遊戲
                            lastChild.IsGroupChild = false;
                            lastChild.GroupId = null;
                            lastChild.ParentGroupName = null;
                            lastChild.IsVisibleOnList = true;
                            lastChild.IsGroupExpanded = false;
                            lastChild.DisplayMargin = "0,0,0,0";
                            lastChild.SortWeight =
                                BuildSortWeight(lastChild.RomName, lastChild.Platform);
                            lastChild.ForceShowChildIcon = false;
                        }
                    }


                    // 最後把目前這個 Child 加入刪除集合
                    deleteSet.Add(selectedRom);
                }


                // =====================================================
                // 9. 真正從總清單移除
                // =====================================================

                int deletedCount = deleteSet.Count;

                _allScannedRoms.RemoveAll(
                    rom => deleteSet.Contains(rom));


                // =====================================================
                // 10. 重新建立群組索引
                // =====================================================

                BuildGroupIndex();


                // =====================================================
                // 11. 修正剩餘群組狀態
                // =====================================================

                foreach (var parent in _allScannedRoms)
                {
                    if (!parent.IsGroupParent ||
                        string.IsNullOrEmpty(parent.GroupId))
                    {
                        continue;
                    }

                    string mapKey =
                        $"{parent.Platform}_{parent.GroupId}";

                    if (!_groupMap.TryGetValue(
                            mapKey,
                            out var children))
                    {
                        continue;
                    }

                    foreach (var child in children)
                    {
                        child.ParentGroupName =
                            parent.RomName;

                        child.IsVisibleOnList =
                            parent.IsGroupExpanded;

                        child.ForceShowChildIcon = true;
                        child.DisplayMargin = "24,0,0,0";
                    }
                }


                // =====================================================
                // 12. 重建所有排序鍵
                // =====================================================
                RebuildAllSortWeights();

                // =====================================================
                // 13. 排序
                // =====================================================

                _allScannedRoms.Sort(
                    (x, y) =>
                        string.Compare(
                            x.SortWeight,
                            y.SortWeight,
                            StringComparison.CurrentCulture));


                // =====================================================
                // 13. 重新整理目前 DataGrid
                // =====================================================

                RefreshListKeepSearchMode();


                // =====================================================
                // 14. 顯示結果
                // =====================================================

                TxtStatus.Text =
                    $"❌ 【暫存修改】已移除 {deletedCount} 個遊戲項目。" +
                    "您可以按「資料鎖定」儲存，或按「放棄修改」還原！";
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"移除遊戲時發生錯誤：{ex.Message}",
                    "錯誤",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }
        private void MenuDeleteGame_Click(object sender, RoutedEventArgs e)
        {
            DeleteSelectedGames();
        }
        private static void SaveManualPlatformGroupRecovery(
            GameRom groupParent,
            IEnumerable<GameRom> selectedRoms)
        {
            if (groupParent == null ||
                string.IsNullOrWhiteSpace(groupParent.Platform) ||
                string.IsNullOrWhiteSpace(groupParent.GroupId))
            {
                return;
            }

            try
            {
                string anchorKey =
                    NormalizePlatformGameFileName(groupParent.RomFileName);

                if (string.IsNullOrWhiteSpace(anchorKey))
                    anchorKey = GetGeneralPlatformRomFileKey(groupParent);

                var memberKeys = selectedRoms
                    .Where(r =>
                        r != null &&
                        r.IsGroupChild &&
                        string.Equals(
                            r.GroupId,
                            groupParent.GroupId,
                            StringComparison.OrdinalIgnoreCase))
                    .Select(GetGeneralPlatformRomFileKey)
                    .Where(k => !string.IsNullOrWhiteSpace(k))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                // Group Parent 本身就是 Anchor A 的容器，不重複加入 Member。
                if (memberKeys.Count == 0 || string.IsNullOrWhiteSpace(anchorKey))
                {
                    Debug.WriteLine(
                        $"[PlatformGroupRecovery] 手動建立群組失敗：" +
                        $"Platform={groupParent.Platform}, GroupId={groupParent.GroupId}, " +
                        $"Anchor={anchorKey}, Members={memberKeys.Count}");
                    return;
                }

                var database =
                    LoadPlatformGroupRecoveryDatabase(groupParent.Platform);

                database.PlatformName = groupParent.Platform ?? string.Empty;

                // 同 GroupId 只保留一份最新定義。
                database.Groups.RemoveAll(g =>
                    string.Equals(
                        g.GroupId,
                        groupParent.GroupId,
                        StringComparison.OrdinalIgnoreCase));

                database.Groups.Add(
                    new PlatformGroupRecoveryRecord
                    {
                        GroupId = groupParent.GroupId ?? string.Empty,
                        AnchorRomFileName = anchorKey,
                        ParentRomName = groupParent.RomName ?? string.Empty,
                        ParentAlternativeName = groupParent.AlternativeName ?? string.Empty,
                        ParentIsGroupExpanded = groupParent.IsGroupExpanded,
                        ParentForceShowChildIcon = groupParent.ForceShowChildIcon,
                        MemberRomFileNames = memberKeys
                    });

                SavePlatformGroupRecoveryDatabase(database);

                Debug.WriteLine(
                    $"[PlatformGroupRecovery] 手動建立群組已保存：" +
                    $"Platform={database.PlatformName}, GroupId={groupParent.GroupId}, " +
                    $"Anchor={anchorKey}, Members={memberKeys.Count}");
            }
            catch (Exception ex)
            {
                // Recovery 寫入失敗不能阻止 rom_cache 的 Full Save；
                // 但必須留下明確診斷訊息。
                Debug.WriteLine(
                    $"[PlatformGroupRecovery] 手動建立群組保存失敗：{ex}");
            }
        }

        private async void MenuCreateGroup_Click(object sender, RoutedEventArgs e)
        {
            var selectedRoms = RomDataGrid.SelectedItems.Cast<GameRom>().ToList();
            if (selectedRoms.Count < 2)
            {
                MessageBox.Show(
                    "建立群組至少需要選取 2 個遊戲。",
                    "建立群組",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            GroupWindow diag = new GroupWindow(selectedRoms);
            diag.Owner = this;

            if (diag.ShowDialog() == true && diag.GroupResult != null)
            {
                GameRom groupParent = diag.GroupResult;

                // ============================================================
                // 1. 新群組 Parent 的顯示 / 排序資料
                // ============================================================
                groupParent.SortWeight =
                    BuildSortWeight(
                        groupParent.RomName,
                        groupParent.Platform);
                groupParent.DisplayMargin = "0,0,0,0";

                // ============================================================
                // 2. 確保 GroupWindow 產生的 Child 具有正確排序資料
                // ============================================================
                if (!string.IsNullOrWhiteSpace(groupParent.GroupId))
                {
                    foreach (var child in selectedRoms)
                    {
                        if (child.IsGroupChild &&
                            string.Equals(
                                child.GroupId,
                                groupParent.GroupId,
                                StringComparison.OrdinalIgnoreCase))
                        {
                            child.SortWeight =
                                BuildSortWeight(
                                    child.RomName,
                                    child.Platform,
                                    groupParent.RomName ?? string.Empty);
                            child.DisplayMargin = "24,0,0,0";
                            child.IsVisibleOnList = groupParent.IsGroupExpanded;
                            child.ParentGroupName = groupParent.RomName ?? string.Empty;
                        }
                    }
                }

                // ============================================================
                // 3. 加入目前記憶體清單
                // ============================================================
                _allScannedRoms.Add(groupParent);

                BuildGroupIndex();
                RebuildAllSortWeights();

                // ============================================================
                // 4. ⭐⭐⭐ 關鍵修正：群組建立不是普通 Delta Update
                //
                // 建立群組會同時造成：
                //     Game   → Child
                //     新增   → Parent
                //
                // 這些新 Key 不存在舊 Baseline，單靠 SaveRomCacheToDiskAsync()
                // 無法可靠記錄完整的 Group 結構。
                //
                // 因此這裡直接 Full Save，把「目前所有編輯內容 + 新群組」
                // 一次寫入 rom_cache.json，並重新建立 Delta Baseline。
                //
                // ⭐ 即使使用者是在「資料編輯模式」中先修改資料、再建立群組，
                // fullSave:true 也會直接保存目前 RAM 的最終狀態，避免：
                //     編輯資料 + 建立群組 → F5 後兩者一起消失。
                // ============================================================
                bool saved =
                    await SaveRomCacheToDiskAsync(fullSave: true);

                if (!saved)
                {
                    TxtStatus.Text =
                        "⚠️ 群組已建立於目前記憶體，但快取寫入失敗，請勿立即重啟。";

                    MessageBox.Show(
                        "群組已建立，但 rom_cache.json 尚未安全寫入。\n\n" +
                        "請先確認磁碟 / 權限後再重試，避免重啟造成未儲存資料遺失。",
                        "群組儲存失敗",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                // ============================================================
                // 6. Full Save 成功後再保存 Group Recovery。
                //
                // rom_cache.json 與 Recovery 必須盡量維持一致：
                //   ① 先確定目前完整 RAM 狀態已安全寫入
                //   ② 再保存 Scan 時用來重建群組的 Recovery 定義
                // ============================================================
                SaveManualPlatformGroupRecovery(
                    groupParent,
                    selectedRoms);

                if (!_isModernCardView && _isEditingMode)
                    _suppressDataGridAutoScrollAfterBatch = true;

                RefreshListKeepSearchMode();

                TxtStatus.Text =
                    $"🎉 成功建立群組【{groupParent.RomName}】，群組與目前編輯資料均已完整保存。";

                if (!string.IsNullOrWhiteSpace(groupParent.RomPath))
                {
                    await FocusAndScrollToRom(groupParent.RomPath);
                    RestoreSelectedGameViewAfterOperation();
                }
            }
        }


        private static void RemovePlatformGroupRecovery(string? platformName, string? groupId)
        {
            if (string.IsNullOrWhiteSpace(platformName) || string.IsNullOrWhiteSpace(groupId))
                return;

            try
            {
                var database = LoadPlatformGroupRecoveryDatabase(platformName);
                int before = database.Groups.Count;
                database.Groups.RemoveAll(g =>
                    string.Equals(g.GroupId, groupId, StringComparison.OrdinalIgnoreCase));

                if (database.Groups.Count != before)
                    SavePlatformGroupRecoveryDatabase(database);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[PlatformGroupRecovery] 手動解除群組時清除 Recovery 失敗：{ex.Message}");
            }
        }

        private async void MenuUngroup_Click(object sender, RoutedEventArgs e)
        {
            if (RomDataGrid.SelectedItem is GameRom parentRom && parentRom.IsGroupParent)
            {
                var result = MessageBox.Show($"確定要解除「{parentRom.RomName}」的群組關係嗎？\n解除後內部的遊戲將重新獨立顯示。", "確認取消群組", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (result == MessageBoxResult.Yes)
                {
                    TxtStatus.Text = "🔓 正在解散遊戲群組並恢復獨立檔案血緣...";

                    // ============================================================
                    // 🎯 先記住「原本 Parent 所代表的 Anchor Child」。
                    //
                    // Group Parent 本身就是 Anchor Child 的容器；建立 / 恢復群組時
                    // Parent 的 RomPath / RomFileName 都以 Anchor 為準。
                    // 因此取消群組後，不應再無條件選第一筆遊戲，而是回到原本
                    // Parent 所參考的那一個 Child。
                    // ============================================================
                    string anchorRomPath = parentRom.RomPath ?? string.Empty;
                    string anchorRomFileName = parentRom.RomFileName ?? string.Empty;

                    var children = _allScannedRoms
                        .Where(r =>
                            r.GroupId == parentRom.GroupId &&
                            r.IsGroupChild)
                        .ToList();

                    // 優先依 Parent 的 RomPath 找 Anchor；若舊資料沒有路徑，
                    // 再依 RomFileName 找。
                    GameRom? anchorChild = null;

                    if (!string.IsNullOrWhiteSpace(anchorRomPath))
                    {
                        anchorChild = children.FirstOrDefault(r =>
                            string.Equals(
                                r.RomPath ?? string.Empty,
                                anchorRomPath,
                                StringComparison.OrdinalIgnoreCase));
                    }

                    if (anchorChild == null &&
                        !string.IsNullOrWhiteSpace(anchorRomFileName))
                    {
                        anchorChild = children.FirstOrDefault(r =>
                            string.Equals(
                                r.RomFileName ?? string.Empty,
                                anchorRomFileName,
                                StringComparison.OrdinalIgnoreCase));
                    }

                    foreach (var child in children)
                    {
                        child.IsGroupChild = false;
                        child.GroupId = null;
                        child.IsVisibleOnList = true;
                        child.DisplayMargin = "0,0,0,0";

                        // 🎯【SortWeight 權重還原】：群組解散後，將子項目的 SortWeight 恢復為獨立遊戲自身的名稱權重
                        child.SortWeight = BuildSortWeight(child.RomName, child.Platform);
                    }

                    _allScannedRoms.Remove(parentRom);

                    // 使用者是「手動解除群組」，不是 Scan 過程暫時缺檔。
                    // 因此必須同步刪掉 Recovery 定義，避免下一次重新 Scan 又自動復原。
                    RemovePlatformGroupRecovery(parentRom.Platform, parentRom.GroupId);

                    BuildGroupIndex();
                    RebuildAllSortWeights();

                    // 手動解除群組後，Child → 一般 Game 是「實際快取狀態」的變更。
                    // 不能只寫 rom_changes.json：新的 Game Key 並不存在於舊 Baseline，
                    // F5 時無法靠 Delta 把舊 Child Key 轉成新的 Game Key。
                    // 因此這裡必須做一次完整快取提交，讓 rom_cache.json 立即保存
                    // IsGroupChild=false / GroupId=null 等最終狀態。
                    if (!_isModernCardView && _isEditingMode)
                        _suppressDataGridAutoScrollAfterBatch = true;

                    await SaveRomCacheToDiskAsync(fullSave: true);
                    RefreshListKeepSearchMode();

                    TxtStatus.Text = $"🔓 成功解除群組「{parentRom.RomName}」！子遊戲已全部獨立，且完美維持當前搜尋與編輯視野。";

                    // ============================================================
                    // 🎯 取消群組後回到「原 Parent 對應的 Anchor Child」。
                    //
                    // 不再使用 Items[0]，因為排序 / 搜尋 / 篩選改變後第一筆
                    // 不一定就是原本 Parent 所代表的遊戲。
                    // ============================================================
                    if (anchorChild != null &&
                        !string.IsNullOrWhiteSpace(anchorChild.RomPath))
                    {
                        await FocusAndScrollToRom(anchorChild.RomPath);
                        RestoreSelectedGameViewAfterOperation();
                    }
                    else
                    {
                        // 舊資料若沒有可靠 Anchor，才退回第一筆作為安全 fallback。
                        if (RomDataGrid.Items.Count > 0 &&
                            RomDataGrid.Items[0] is GameRom firstRom &&
                            !string.IsNullOrWhiteSpace(firstRom.RomPath))
                        {
                            await FocusAndScrollToRom(firstRom.RomPath);
                        }

                        RestoreSelectedGameViewAfterOperation();
                    }
                }
            }
        }        // 建立一個字典，鍵為 GroupId，值為該群組下所有子項目的清單

        private void MenuToggleGroup_Click(object sender, RoutedEventArgs e)
        {
            if (RomDataGrid.SelectedItem is not GameRom parentRom ||
                !parentRom.IsGroupParent)
            {
                return;
            }

            // =========================================================
            // ⭐ 編輯模式下「單一群組展開 / 收合」也會重新建立
            //    DataGrid Row / CurrentCell。
            //
            //    與「展開所有群組」相同，這些重新建立過程可能排入
            //    延遲的 ScrollIntoView()，導致使用者拖 ScrollBar 後
            //    又被拉回目前選取遊戲。
            //
            //    因此單一群組操作也必須進入同一個 auto-scroll 抑制狀態。
            // =========================================================
            if (_isEditingMode)
            {
                ReleaseDataGridAfterBatchEdit();
            }

            parentRom.IsGroupExpanded = !parentRom.IsGroupExpanded;

            string mapKey =
                $"{parentRom.Platform}_{parentRom.GroupId}";

            if (_groupMap.TryGetValue(mapKey, out var children))
            {
                foreach (var child in children)
                {
                    child.IsVisibleOnList =
                        parentRom.IsGroupExpanded;

                    if (child.IsGroupChild)
                    {
                        child.ForceShowChildIcon = true;
                        child.DisplayMargin = "24,0,0,0";
                    }
                }
            }

            // 局部展開 / 收合：
            // 永遠直接刷新，不 Reboot。
            ExecuteActualRefresh();

            if (parentRom.IsGroupExpanded)
            {
                TxtStatus.Text =
                    $"已展開群組【{parentRom.RomName}】。" +
                    "（⚠️ 畫面上已有群組展開，左側平台切換仍維持鎖定；排序可正常使用）";
            }
            else
            {
                TxtStatus.Text =
                    $"已收合群組【{parentRom.RomName}】。";
            }
        }
        private async void MenuToggleExecutable_Click(
            object sender,
            RoutedEventArgs e)
        {
            // =========================================================
            // ⭐ 取得目前真正被操作的遊戲
            //
            // 傳統模式 → RomDataGrid.SelectedItem
            // 卡片模式 → RomCardListBox.SelectedItem
            // =========================================================
            GameRom? selectedRom = null;

            if (_isModernCardView)
            {
                selectedRom = RomCardListBox.SelectedItem as GameRom;
            }
            else
            {
                selectedRom = RomDataGrid.SelectedItem as GameRom;
            }

            if (selectedRom == null)
                return;

            // =========================================================
            // 切換可執行狀態
            // =========================================================
            selectedRom.IsExecutable = !selectedRom.IsExecutable;

            if (!selectedRom.IsExecutable)
            {
                TxtStatus.Text =
                    $"⚠️ 遊戲【{selectedRom.RomName}】已被標記為損壞/不可執行。";
            }
            else
            {
                TxtStatus.Text =
                    $"✅ 遊戲【{selectedRom.RomName}】已重新恢復為可執行狀態。";
            }

            // 儲存
            await SaveRomCacheToDiskAsync();

            // 重新整理目前清單
            RefreshListKeepSearchMode();
        }

        private async void MenuToggleFavorite_Click(object sender, RoutedEventArgs e)
        {
            // =========================================================
            // 1. 取得目前選中的遊戲
            //
            // 傳統模式：
            //     RomDataGrid.SelectedItems
            //
            // 卡片模式：
            //     RomCardListBox.SelectedItem
            //
            // =========================================================

            List<GameRom> selectedItems;

            if (_isModernCardView)
            {
                if (RomCardListBox?.SelectedItem is not GameRom selectedRom)
                    return;

                selectedItems = new List<GameRom>
        {
            selectedRom
        };
            }
            else
            {
                selectedItems = RomDataGrid.SelectedItems
                    .Cast<GameRom>()
                    .ToList();

                if (selectedItems.Count == 0)
                    return;
            }


            // =========================================================
            // 2. 收集真正要加入 / 移除最愛的遊戲
            //
            // Group Parent：
            //     → 自動包含所有 Child
            //
            // 一般遊戲 / Child：
            //     → 只處理自己
            //
            // =========================================================

            var targetRoms = new List<GameRom>();

            foreach (var item in selectedItems)
            {
                if (item.IsGroupParent)
                {
                    // -------------------------------------------------
                    // Group Parent → 所有 Child
                    // -------------------------------------------------

                    if (!string.IsNullOrEmpty(item.GroupId) &&
                        _groupMap.TryGetValue(
                            item.GroupId,
                            out var children) &&
                        children != null)
                    {
                        foreach (var child in children)
                        {
                            if (!targetRoms.Contains(child))
                                targetRoms.Add(child);
                        }
                    }
                }
                else
                {
                    // -------------------------------------------------
                    // 一般遊戲 / Child
                    // -------------------------------------------------

                    if (!targetRoms.Contains(item))
                        targetRoms.Add(item);
                }
            }


            if (targetRoms.Count == 0)
                return;


            // =========================================================
            // 3. 智慧判斷要加入還是移除
            //
            // 只要其中一款尚未加入最愛
            // → 整批加入
            //
            // 如果全部都已經是最愛
            // → 整批移除
            //
            // =========================================================

            bool targetFavoriteState =
                targetRoms.Any(r => !r.IsFavorite);


            // =========================================================
            // 4. 執行狀態變更
            // =========================================================

            foreach (var rom in targetRoms)
            {
                rom.IsFavorite = targetFavoriteState;
            }


            // =========================================================
            // 5. 狀態列提示
            // =========================================================

            if (selectedItems.Count == 1 &&
                selectedItems[0].IsGroupParent)
            {
                string groupName =
                    selectedItems[0].RomName;

                if (targetFavoriteState)
                {
                    TxtStatus.Text =
                        $"⭐ 已將群組【{groupName}】底下的 " +
                        $"{targetRoms.Count} 款遊戲全部加入我的最愛！";
                }
                else
                {
                    TxtStatus.Text =
                        $"💔 已將群組【{groupName}】底下的遊戲全部移出我的最愛。";
                }
            }
            else
            {
                if (targetFavoriteState)
                {
                    TxtStatus.Text =
                        targetRoms.Count == 1
                            ? $"⭐ 已將遊戲【{targetRoms[0].RomName}】加入我的最愛！"
                            : $"⭐ 已將選中的【{targetRoms.Count}】款遊戲整批加入我的最愛！";
                }
                else
                {
                    TxtStatus.Text =
                        targetRoms.Count == 1
                            ? $"💔 已將遊戲【{targetRoms[0].RomName}】移出我的最愛。"
                            : $"💔 已將選中的【{targetRoms.Count}】款遊戲整批移出我的最愛。";
                }
            }


            // =========================================================
            // 6. 儲存
            // =========================================================

            await SaveRomCacheToDiskAsync();


            // =========================================================
            // 7. 重新整理目前清單
            // =========================================================

            RefreshListKeepSearchMode();


            // =========================================================
            // 8. 更新左側「我的最愛」數量
            // =========================================================

            UpdateFavoriteNodeHeader();
        }
        private void UpdateFavoriteNodeHeader()
        {
            int favCount = _allScannedRoms.FindAll(r => r.IsFavorite).Count;
            foreach (var item in PlatformTreeView.Items)
            {
                if (item is TreeViewItem node && node.Tag?.ToString() == "FAVORITE_GAMES")
                {
                    // 🌟 用 StackPanel 重新包裝圖示與文字，確保圖示永遠都在！
                    var stackPanel = new System.Windows.Controls.StackPanel
                    {
                        Orientation = System.Windows.Controls.Orientation.Horizontal,
                        VerticalAlignment = System.Windows.VerticalAlignment.Center
                    };

                    // 1. 加上原本的星星圖示 (44.ico)
                    var icon = new System.Windows.Controls.Image
                    {
                        Width = 24,
                        Height = 24,
                        Margin = new System.Windows.Thickness(0, 0, 6, 0),
                        Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/UI/icons/44.ico", UriKind.Absolute)),
                        VerticalAlignment = VerticalAlignment.Center
                    };

                    // 2. 加上文字（帶有即時更新的數量）
                    var textBlock = new System.Windows.Controls.TextBlock
                    {
                        Text = $"我的最愛 ({favCount})",
                        VerticalAlignment = System.Windows.VerticalAlignment.Center
                    };

                    stackPanel.Children.Add(icon);
                    stackPanel.Children.Add(textBlock);

                    // 指定回 Header
                    node.Header = stackPanel;
                    break;
                }
            }
        }

        private async void BtnClearList_Click(object sender, RoutedEventArgs e)
        {
            string currentTag = "ALL_GAMES";
            string platformDisplayName = "【全部遊戲】";

            if (PlatformTreeView.SelectedItem is TreeViewItem selectedNode && selectedNode.Tag != null)
            {
                currentTag = selectedNode.Tag.ToString()!;
                string headerStr = selectedNode.Header?.ToString() ?? "";
                if (headerStr.Contains(" ("))
                {
                    platformDisplayName = "【" + headerStr.Substring(0, headerStr.LastIndexOf(" (")) + "】";
                }
                else
                {
                    platformDisplayName = $"【{headerStr}】";
                }
            }

            MessageBoxResult result = MessageBox.Show(
                $"⚠️【嚴重警告】確定要清空目前在 {platformDisplayName} 分類下的所有遊戲快取嗎？\n\n這會直接將變動寫入硬碟，該分類的遊戲將會歸零！\n(注意：此動作不會刪除您硬碟裡的實體遊戲 ROM 檔案。)",
                "分流清除列表確認",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result != MessageBoxResult.Yes)
                return;

            // ================================================================
            // 🚀【清空優化】：先處理 RAM / UI，再寫大型 rom_cache.json
            //
            // 清空本身只是從 _allScannedRoms 移除資料，這個動作非常快。
            // 舊版在這裡先取得 _writeLock，再 Serialize 整個大庫並
            // File.WriteAllText，導致畫面必須等 rom_cache.json 寫完才清空。
            //
            // 現在改成：
            //   1. 先從記憶體移除指定範圍。
            //   2. 立即更新 DataGrid / TreeView / 卡片畫面。
            //   3. 再呼叫既有 SaveRomCacheToDiskAsync(fullSave:true)。
            //      大型 JSON 序列化 / 寫檔在背景 Task 執行，UI 不被卡住。
            //   4. SaveRomCacheToDiskAsync 仍使用 _writeLock，並且
            //      _isSavingToDisk 會阻止下一個寫入 / 掃描 / 平台切換撞車。
            //
            // 注意：不在這裡手動 ClearRomChangesFile / RebuildBaseline，
            // 因為完整 Save 成功後本身就會處理這兩件事。
            // ================================================================
            if (_isSavingToDisk)
            {
                MessageBox.Show(
                    "系統正在安全寫入大庫快取中，請稍候再進行清空！",
                    "防撞鎖定",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            try
            {
                RomDataGrid.CancelEdit(DataGridEditingUnit.Cell);
                RomDataGrid.CancelEdit(DataGridEditingUnit.Row);

                // ============================================================
                // 1. 先快速從記憶體移除指定範圍
                // ============================================================
                if (currentTag == "FAVORITE_GAMES")
                    _allScannedRoms.RemoveAll(r => r.IsFavorite);
                else if (currentTag == "ALL_GAMES")
                    _allScannedRoms.Clear();
                else if (currentTag.StartsWith("CAT_"))
                {
                    string currentCategory = currentTag.Replace("CAT_", "");
                    var platsInCat = _customPlatforms
                        .FindAll(p => p.Category == currentCategory)
                        .Select(p => p.PlatformName)
                        .ToList();
                    _allScannedRoms.RemoveAll(
                        rom => platsInCat.Contains(rom.Platform, StringComparer.OrdinalIgnoreCase));
                }
                else if (currentTag.StartsWith("PLAT_"))
                {
                    string purePlatName = currentTag.Replace("PLAT_", "");
                    _allScannedRoms.RemoveAll(
                        rom => rom.Platform.Equals(purePlatName, StringComparison.OrdinalIgnoreCase));
                }

                Debug.WriteLine(
                    $"[ClearList] RAM clear complete. Tag={currentTag}, RemainingRoms={_allScannedRoms.Count}");

                // ============================================================
                // 2. 立即更新畫面，不等待 rom_cache.json
                // ============================================================
                if (currentTag == "FAVORITE_GAMES")
                    RomDataGrid.ItemsSource = _allScannedRoms.FindAll(r => r.IsFavorite);
                else if (currentTag == "ALL_GAMES")
                    RomDataGrid.ItemsSource = null;
                else if (currentTag.StartsWith("CAT_"))
                {
                    string currentCategory = currentTag.Replace("CAT_", "");
                    var platsInCat = _customPlatforms
                        .FindAll(p => p.Category == currentCategory)
                        .Select(p => p.PlatformName)
                        .ToList();
                    RomDataGrid.ItemsSource = _allScannedRoms.FindAll(
                        rom => platsInCat.Contains(rom.Platform, StringComparer.OrdinalIgnoreCase));
                }
                else if (currentTag.StartsWith("PLAT_"))
                {
                    string purePlatName = currentTag.Replace("PLAT_", "");
                    RomDataGrid.ItemsSource = _allScannedRoms.FindAll(
                        r => r.Platform.Equals(purePlatName, StringComparison.OrdinalIgnoreCase));
                }

                RomDataGrid.SelectedItem = null;
                RomDataGrid.Items.Refresh();

                // =========================================================
                // ⭐ 卡片模式同步刷新
                // =========================================================
                if (_isModernCardView)
                {
                    RomCardListBox.ItemsSource = null;
                    RomCardListBox.Items.Refresh();
                    RefreshCurrentList();
                }

                UpdatePlatformTreeView();
                ApplyDefaultSort();

                // 不再為了 _romsBackupJson 在 UI 執行緒重新 Serialize 整個大庫。
                // 進入編輯模式時會重新建立當下的 Backup，因此這裡不需要更新。
                _romsBackupJson = string.Empty;

                TxtStatus.Text =
                    $"🗑️ {platformDisplayName} 已從記憶體清空，正在背景寫入 rom_cache.json…";

                Debug.WriteLine(
                    $"[ClearList] UI clear complete. Start full cache save. Tag={currentTag}");

                // ============================================================
                // 3. UI 已先完成，再完整寫入 rom_cache.json
                //
                // await 不會阻塞 WPF UI；SaveRomCacheToDiskAsync 內部會把
                // 大型 Serialize 放到 Task.Run，並透過 _writeLock 防止
                // 同時間發生第二個硬碟寫入。
                // ============================================================
                bool saved = await SaveRomCacheToDiskAsync(fullSave: true);

                if (!saved)
                {
                    TxtStatus.Text =
                        $"⚠️ {platformDisplayName} 已從畫面清空，但 rom_cache.json 寫入失敗，請稍後重試。";
                    MessageBox.Show(
                        $"{platformDisplayName} 已先從畫面清空，但寫入 rom_cache.json 時發生錯誤。\n\n實體遊戲檔案不受影響。",
                        "快取寫入失敗",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                TxtStatus.Text =
                    $"🗑️ 已成功清空 {platformDisplayName}，並完成 rom_cache.json 寫入！";
                MessageBox.Show(
                    $"{platformDisplayName} 列表快取已成功清除完畢！",
                    "分流清除成功",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ClearList] 清空列表失敗：{ex}");
                MessageBox.Show(
                    $"分流清除列表時發生錯誤：{ex.Message}",
                    "錯誤",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private WindowSettings _currentWindowSettings = new WindowSettings();

        private string GetWindowSettingsPath()
        {
            string datsFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats");
            if (!Directory.Exists(datsFolder)) Directory.CreateDirectory(datsFolder);
            return Path.Combine(datsFolder, "window_settings.json");
        }

        private void LoadWindowSettings()
        {
            try
            {
                string settingsPath = GetWindowSettingsPath();
                if (File.Exists(settingsPath))
                {
                    string json = File.ReadAllText(settingsPath);
                    var settings = System.Text.Json.JsonSerializer.Deserialize<WindowSettings>(json);

                    if (settings != null)
                    {
                        _currentWindowSettings = settings;

                        // 🎯 多螢幕智慧對齊防線
                        bool positioned = false;
                        if (!string.IsNullOrEmpty(settings.TargetScreenDeviceName))
                        {
                            foreach (var screen in System.Windows.Forms.Screen.AllScreens)
                            {
                                if (screen.DeviceName.Equals(settings.TargetScreenDeviceName, StringComparison.OrdinalIgnoreCase))
                                {
                                    // 確保儲存的 Left/Top 有落在那個螢幕的工作區域或 Bounds 內
                                    if (settings.Left >= screen.WorkingArea.Left - 200 &&
                                        settings.Top >= screen.WorkingArea.Top - 200 &&
                                        settings.Left < screen.WorkingArea.Right)
                                    {
                                        this.Left = settings.Left;
                                        this.Top = settings.Top;
                                        positioned = true;
                                        break;
                                    }
                                }
                            }
                        }

                        // 如果找不到原螢幕或坐標超出，才走原本的安全驗證
                        if (!positioned)
                        {
                            if (settings.Left >= 0 && settings.Top >= 0 &&
                                settings.Left < SystemParameters.VirtualScreenWidth &&
                                settings.Top < SystemParameters.VirtualScreenHeight)
                            {
                                this.Left = settings.Left;
                                this.Top = settings.Top;
                            }
                        }

                        this.Width = settings.Width;
                        this.Height = settings.Height;
                        this.WindowState = settings.State;
                    }
                }
            }
            catch { /* 安全放行 */ }
        }
        private void SaveWindowSettings()
        {
            try
            {
                var settings = new WindowSettings();

                // 🎯 抓取目前視窗所在的螢幕
                var interopHelper = new System.Windows.Interop.WindowInteropHelper(this);
                var screen = System.Windows.Forms.Screen.FromHandle(interopHelper.Handle);
                if (screen != null)
                {
                    settings.TargetScreenDeviceName = screen.DeviceName;
                }

                if (this.WindowState == WindowState.Maximized)
                {
                    settings.Width = this.RestoreBounds.Width;
                    settings.Height = this.RestoreBounds.Height;
                    settings.Left = this.RestoreBounds.Left;
                    settings.Top = this.RestoreBounds.Top;
                    settings.State = WindowState.Maximized;
                }
                else
                {
                    settings.Width = this.Width;
                    settings.Height = this.Height;
                    settings.Left = this.Left;
                    settings.Top = this.Top;
                    settings.State = WindowState.Normal;
                }

                string json = System.Text.Json.JsonSerializer.Serialize(settings, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(GetWindowSettingsPath(), json);
            }
            catch { /* 安全放行 */ }
        }
        // ====================================================================
        // 🔒【終極退場機制保護令】：就算關閉程式，也要等所有寫入 100% 完成！
        // ====================================================================
        protected override async void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            // ================================================================
            // 🔒 編輯模式的變更尚未 Commit
            //
            // 使用者如果：
            //   解鎖資料 → 修改 ROM → 沒有按「資料鎖定」→ 直接關閉程式
            //
            // 這些修改只能存在於目前記憶體中的編輯工作階段，
            // 絕對不能在關閉時被 FlushRomCacheToDiskRealAsync()
            // 寫進 rom_cache.json。
            //
            // 因此編輯模式下直接關閉 = 放棄尚未鎖定的修改。
            // 不做任何資料 Flush。
            // ================================================================
            if (_isEditingMode)
            {
                Debug.WriteLine(
                    "[EditSession] Application closing before 資料鎖定; discard uncommitted edits.");
            }
            else if (_isDataDirty)
            {
                // 非編輯模式的既有資料異動，仍維持原本的安全寫入行為。
                await FlushRomCacheToDiskRealAsync();
            }

            // 2. 🎯【新增】：在關閉程式前夕，將最後選中的遊戲記錄寫入檔案
            if (!string.IsNullOrEmpty(_pendingLastSelectedContent))
            {
                try
                {
                    string cacheDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats");
                    if (!Directory.Exists(cacheDir)) Directory.CreateDirectory(cacheDir);

                    string lastRomFile = Path.Combine(cacheDir, "last_selected_rom.txt");
                    File.WriteAllText(lastRomFile, _pendingLastSelectedContent);
                }
                catch { }
            }
            // 如果正在存檔，我們發出警示，但給予使用者選擇
            if (_isSavingToDisk)
            {
                MessageBox.Show("系統正在完成最後的資料寫入，視窗即將關閉，請稍候片刻直到處理程序完全結束。",
                                        "背景寫入中", MessageBoxButton.OK, MessageBoxImage.Information);
            }

            if (!_isRebootingByF5)
            {
                SaveWindowSettings();
            }

            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
            }

            base.OnClosing(e);
        }

        private void BtnSearchRom_Click(object sender, RoutedEventArgs e)
        {
            // 移除阻擋空字串的 return 邏輯，讓選單無論如何都會彈出
            ContextMenu searchMenu = new ContextMenu();

            MenuItem mName = new MenuItem { Header = "以「遊戲名稱 / 檔案路徑 / 別名譯名」搜尋" };
            mName.Click += (s, ex) =>
            {
                _currentSearchCriteria = "GameNameComposite";
                UpdateSearchButtonLabel("GameNameComposite");
                if (!string.IsNullOrWhiteSpace(TxtSearchKey.Text))
                    FilterRomList("GameNameComposite", TxtSearchKey.Text.Trim(), true);
            };
            searchMenu.Items.Add(mName);

            MenuItem mRomName = new MenuItem { Header = "以「遊戲名稱」搜尋" };
            mRomName.Click += (s, ex) =>
            {
                _currentSearchCriteria = "RomName";
                UpdateSearchButtonLabel("RomName");
                if (!string.IsNullOrWhiteSpace(TxtSearchKey.Text))
                    FilterRomList("RomName", TxtSearchKey.Text.Trim(), true);
            };
            searchMenu.Items.Add(mRomName);

            MenuItem mCompany = new MenuItem { Header = "以「發行公司」搜尋" };
            mCompany.Click += (s, ex) =>
            {
                _currentSearchCriteria = "Company";
                UpdateSearchButtonLabel("Company");
                if (!string.IsNullOrWhiteSpace(TxtSearchKey.Text))
                    FilterRomList("Company", TxtSearchKey.Text.Trim(), true);
            };
            searchMenu.Items.Add(mCompany);

            MenuItem mYear = new MenuItem { Header = "以「發行年份」搜尋" };
            mYear.Click += (s, ex) =>
            {
                _currentSearchCriteria = "Year";
                UpdateSearchButtonLabel("Year");
                if (!string.IsNullOrWhiteSpace(TxtSearchKey.Text))
                    FilterRomList("Year", TxtSearchKey.Text.Trim(), true);
            };
            searchMenu.Items.Add(mYear);

            MenuItem mType = new MenuItem { Header = "以「遊戲類型」搜尋" };
            mType.Click += (s, ex) =>
            {
                _currentSearchCriteria = "Type";
                UpdateSearchButtonLabel("Type");
                if (!string.IsNullOrWhiteSpace(TxtSearchKey.Text))
                    FilterRomList("Type", TxtSearchKey.Text.Trim(), true);
            };
            searchMenu.Items.Add(mType);

            searchMenu.PlacementTarget = sender as Button;
            searchMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            searchMenu.IsOpen = true;
        }
        private void FilterRomList(string criteria, string keyword, bool transferFocus = false)
        {
            _isSearching = true;
            _currentSearchCriteria = criteria;
            _currentSearchKeyword = keyword;

            // 1. 預先建立父項查找表，供 O(1) 快速對應
            var parentMap = _allScannedRoms
                .Where(r => r.IsGroupParent && !string.IsNullOrEmpty(r.GroupId))
                .GroupBy(r => r.GroupId!)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            // 2. 定義基礎篩選範圍
            List<GameRom> baseScopeRoms = GetBaseScopeRoms();
            if (baseScopeRoms == null || baseScopeRoms.Count == 0) return;

            List<GameRom> finalFiltered;

            if (string.IsNullOrEmpty(keyword))
            {
                // --- 瀏覽模式 ---
                finalFiltered = baseScopeRoms.Where(rom =>
                {
                    if (!rom.IsGroupChild) { rom.IsVisibleOnList = true; return true; }
                    var p = parentMap.TryGetValue(rom.GroupId ?? "", out var parent) ? parent : null;
                    rom.IsVisibleOnList = p != null && p.IsGroupExpanded;
                    return rom.IsVisibleOnList;
                }).ToList();
            }
            else // 搜尋模式
            {
                // 🌟【核心修正】：如果群組已經展開，我們在搜尋時必須允許使用者能直接透過關鍵字檢索到「已展開群組內部的子項目」
                // 因此先抓出所有符合關鍵字的項目
                var matches = baseScopeRoms.Where(rom => IsMatch(rom, criteria, keyword)).ToHashSet();

                var visibleSet = new HashSet<GameRom>();

                foreach (var match in matches)
                {
                    if (match.IsGroupParent)
                    {
                        // 1. 如果符合關鍵字的是父群組，把父群組及其底下「已展開」的所有子項目全部納入顯示
                        visibleSet.Add(match);
                        if (match.IsGroupExpanded && _groupMap.TryGetValue(match.GroupId ?? "", out var children))
                        {
                            foreach (var child in children) visibleSet.Add(child);
                        }
                    }
                    else if (match.IsGroupChild)
                    {
                        // 2. 如果符合關鍵字的是子項目：
                        // 檢查其所屬的父群組是否存在，且必須該父群組目前處於「已展開」狀態才顯示
                        if (parentMap.TryGetValue(match.GroupId ?? "", out var p) && p.IsGroupExpanded)
                        {
                            visibleSet.Add(match); // 納入符合條件的子項目
                            visibleSet.Add(p);     // 同時強制把父群組帶出來，維持畫面樹狀完整
                        }
                    }
                    else
                    {
                        // 3. 獨立遊戲直接加入
                        visibleSet.Add(match);
                    }
                }

                // 輸出結果：確保只有在 visibleSet 內的項目才會被呈現
                finalFiltered = baseScopeRoms.Where(rom => visibleSet.Contains(rom)).ToList();
            }

            // 3. 更新 UI
            if (_isModernCardView)
            {
                _allFilteredGames = ApplyActiveSort(finalFiltered);

                // ⭐ 清除搜尋時不要先把卡片頁碼重設為第 1 頁。
                // 先依「清除搜尋前真正選中的遊戲」計算目標頁，
                // 再第一次載入卡片，避免畫面先閃到第 1 頁。
                GameRom? pendingTarget = null;
                if (_isCrossPlatformKeywordSearch && _crossPlatformKeywordSearchSourceSelection != null)
                {
                    pendingTarget = FindCrossPlatformKeywordSearchTarget(_allFilteredGames);
                }
                if (pendingTarget == null && _pendingSearchClearSelection != null)
                {
                    var state = _pendingSearchClearSelection;
                    pendingTarget = _allFilteredGames.FirstOrDefault(r =>
                        string.Equals(r.RomPath ?? string.Empty,
                            state.RomPath ?? string.Empty,
                            StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(r.MameName ?? string.Empty,
                            state.MameName ?? string.Empty,
                            StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(r.Platform ?? string.Empty,
                            state.Platform ?? string.Empty,
                            StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(r.GroupId ?? string.Empty,
                            state.GroupId ?? string.Empty,
                            StringComparison.OrdinalIgnoreCase) &&
                        r.IsGroupParent == state.IsGroupParent &&
                        r.IsGroupChild == state.IsGroupChild);
                }

                if (pendingTarget != null)
                {
                    int targetIndex = _allFilteredGames.IndexOf(pendingTarget);
                    _currentPage = targetIndex >= 0
                        ? (targetIndex / Math.Max(1, _pageSize)) + 1
                        : 1;
                    _selectedGame = pendingTarget;
                }
                else if (_selectedGame != null &&
                         _allFilteredGames.Contains(_selectedGame))
                {
                    int selectedIndex = _allFilteredGames.IndexOf(_selectedGame);
                    _currentPage = selectedIndex >= 0
                        ? (selectedIndex / Math.Max(1, _pageSize)) + 1
                        : 1;
                }
                else
                {
                    _currentPage = 1;

                    if (_selectedGame != null &&
                        !_allFilteredGames.Contains(_selectedGame))
                    {
                        _selectedGame = null;
                    }
                }

                UpdateCardImageTypesDropdown(
                    _allFilteredGames);

                _ = LoadPagedGamesAsync(
                    _allFilteredGames);

                return;
            }

            RomDataGrid.ItemsSource = null;
            var sortedFiltered = ApplyActiveSort(finalFiltered);

            RomDataGrid.ItemsSource = sortedFiltered;
            ApplySortVisualSync();

            // ⭐ 跨平台關鍵字搜尋：一般關鍵字篩選完成後，將選取點放回原遊戲。
            if (_isCrossPlatformKeywordSearch && _crossPlatformKeywordSearchSourceSelection != null)
            {
                var targetRom = FindCrossPlatformKeywordSearchTarget(sortedFiltered);
                if (targetRom != null)
                {
                    RomDataGrid.SelectedItem = targetRom;
                    RomDataGrid.SelectedIndex = RomDataGrid.Items.IndexOf(targetRom);
                    _selectedGame = targetRom;

                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (!_isCrossPlatformKeywordSearch || RomDataGrid.SelectedItem != targetRom)
                            return;
                        RomDataGrid.UpdateLayout();
                        RomDataGrid.ScrollIntoView(targetRom);
                        UpdateRightPanelPreview();
                    }), DispatcherPriority.Loaded);
                }
            }

            if (transferFocus && RomDataGrid.Items.Count > 0)
            {
                // ⚠️ 不要因為需要把 DataGrid Focus 起來，就先選第一筆。
                // F5 / 啟動時會另外由 RestoreSelection() 還原上次的遊戲。
                // 這裡只負責讓 DataGrid 取得 Focus，不建立「第一筆遊戲」的假選取。
                var firstItem = RomDataGrid.Items[0];

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    RomDataGrid.Focus();

                    if (RomDataGrid.ItemContainerGenerator.ContainerFromItem(firstItem) is System.Windows.Controls.DataGridRow row)
                    {
                        row.Focus();
                    }
                }), System.Windows.Threading.DispatcherPriority.Loaded);
            }
            else
            {
                // 預設狀態：完全不選遊戲。
                // 若有之前選中的遊戲，呼叫端的 RestoreSelection()
                // 會在此之後直接恢復該遊戲。
                RomDataGrid.SelectedItem = null;
                RomDataGrid.SelectedIndex = -1;
            }

            TxtStatus.Text = $"於當前範圍內搜尋【{keyword}】，找到 {finalFiltered.Count} 款相符的遊戲。";

            // 一般搜尋預設不選任何遊戲；跨平台關鍵字搜尋則保留原本遊戲的選取點。
            if (!(_isCrossPlatformKeywordSearch && _crossPlatformKeywordSearchSourceSelection != null &&
                  FindCrossPlatformKeywordSearchTarget(sortedFiltered) != null))
            {
                RomDataGrid.SelectedItem = null;
                RomDataGrid.SelectedIndex = -1;
            }
        }
        private List<GameRom> GetBaseScopeRoms()
        {
            // 如果沒有選中任何節點，預設回傳全部遊戲
            if (!(PlatformTreeView.SelectedItem is TreeViewItem selectedNode))
            {
                return _allScannedRoms;
            }

            string currentTag = selectedNode.Tag?.ToString() ?? "ALL_GAMES";

            if (currentTag == "ALL_GAMES")
            {
                return _allScannedRoms;
            }
            else if (currentTag == "FAVORITE_GAMES")
            {
                return _allScannedRoms.Where(r => r.IsFavorite).ToList();
            }
            else if (currentTag.StartsWith("CAT_"))
            {
                string catName = currentTag.Replace("CAT_", "");
                // 取得該分類下所有的平台名稱
                var platNamesInCat = _customPlatforms
                    .Where(p => p.Category == catName)
                    .Select(p => p.PlatformName)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                return _allScannedRoms.Where(rom => platNamesInCat.Contains(rom.Platform)).ToList();
            }
            else if (currentTag.StartsWith("PLAT_"))
            {
                string platName = currentTag.Replace("PLAT_", "");
                return _allScannedRoms.Where(rom => rom.Platform.Equals(platName, StringComparison.OrdinalIgnoreCase)).ToList();
            }

            return _allScannedRoms;
        }
        // 輔助方法：搜尋比對邏輯 (建議抽離)
        private bool IsMatch(GameRom rom, string criteria, string keyword)
        {
            // ⭐ 跨平台搜尋是特殊的 GameNameComposite：
            // 只比對「遊戲名稱、譯名、ROM 檔名（去除副檔名）」；
            // 不把完整 RomPath 的資料夾路徑拿來比對，避免因資料夾名稱相同
            // 而產生與遊戲名稱無關的結果。
            if (_isCrossPlatformKeywordSearch &&
                string.Equals(criteria, "GameNameComposite", StringComparison.OrdinalIgnoreCase))
            {
                string filenameWithoutExtension = string.Empty;
                if (!string.IsNullOrWhiteSpace(rom.RomPath))
                {
                    try
                    {
                        filenameWithoutExtension =
                            Path.GetFileNameWithoutExtension(rom.RomPath);
                    }
                    catch
                    {
                        filenameWithoutExtension = string.Empty;
                    }
                }

                return
                    (rom.RomName?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (rom.AlternativeName?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    filenameWithoutExtension.Contains(keyword, StringComparison.OrdinalIgnoreCase);
            }

            return criteria switch
            {
                "RomName" => rom.RomName?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false,
                "GameNameComposite" => (rom.RomName + rom.RomPath + rom.AlternativeName).Contains(keyword, StringComparison.OrdinalIgnoreCase),
                "Company" => rom.Company?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false,
                "Year" => rom.PublishYear?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false,
                "Type" => rom.GameType?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false,
                _ => false
            };
        }

        // ====================================================================
        // 💾【模組加固點 9】：客製化經典系列設定存檔
        // ====================================================================
        private async Task SaveSeriesConfigToDisk()
        {
            await _writeLock.WaitAsync(); // 🔒 非同步排隊鎖
            try
            {
                // 1. 將序列化搬到背景執行緒，避免大資料量卡住 UI
                string json = await Task.Run(() =>
                    System.Text.Json.JsonSerializer.Serialize(_customSeries, new System.Text.Json.JsonSerializerOptions { WriteIndented = true })
                );

                // 2. 非同步寫入硬碟
                await File.WriteAllTextAsync(_seriesConfigPath, json);
            }
            catch (Exception ex)
            {
                TxtStatus.Text = $"儲存系列設定失敗: {ex.Message}";
            }
            finally
            {
                _writeLock.Release();
            }
        }

        private async void BtnAddSeries_Click(object sender, RoutedEventArgs e)
        {
            SeriesWindow win = new SeriesWindow();
            win.Owner = this;
            if (win.ShowDialog() == true)
            {
                if (_customSeries.Any(s => s.SeriesName.Equals(win.SeriesNameResult, StringComparison.OrdinalIgnoreCase)))
                {
                    MessageBox.Show("此系列名稱已經存在了！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                _customSeries.Add(new CustomSeriesConfig
                {
                    SeriesName = win.SeriesNameResult,
                    SeriesIcon = $"icons/{win.SeriesIconResult}",
                    // 🌟【新增】寫入系列代表圖片路徑與說明
                    SeriesImagePath = win.SeriesImagePathResult,
                    SeriesDescription = win.SeriesDescriptionResult
                });

                await SaveSeriesConfigToDisk();
                UpdatePlatformTreeView();
                TxtStatus.Text = $"🎉 成功建立經典系列：{win.SeriesNameResult}";
            }
            //RefreshListKeepSearchMode();
        }

        private async void BtnEditSeries_Click(object sender, RoutedEventArgs e)
        {
            var selectedNode = PlatformTreeView.SelectedItem as TreeViewItem;
            string nodeTag = selectedNode?.Tag?.ToString() ?? "";

            if (selectedNode == null || !nodeTag.StartsWith("SERIES_"))
            {
                MessageBox.Show("請先從左側樹狀圖點選你想修改或刪除的「經典系列」！", "系統提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string targetSeriesName = nodeTag.Replace("SERIES_", "");
            var targetConfig = _customSeries.Find(s => s.SeriesName.Equals(targetSeriesName, StringComparison.OrdinalIgnoreCase));

            if (targetConfig != null)
            {
                SeriesWindow editWin = new SeriesWindow(targetConfig);
                editWin.Owner = this;

                if (editWin.ShowDialog() == true)
                {
                    if (editWin.IsDeleted)
                    {
                        _customSeries.Remove(targetConfig);
                        foreach (var rom in _allScannedRoms)
                        {
                            if (rom.Series != null && rom.Series.Equals(targetSeriesName, StringComparison.OrdinalIgnoreCase))
                                rom.Series = string.Empty;
                        }
                        TxtStatus.Text = $"❌ 經典系列【{targetSeriesName}】已成功刪除。";
                    }
                    else
                    {
                        string newName = editWin.SeriesNameResult;
                        if (!targetSeriesName.Equals(newName, StringComparison.OrdinalIgnoreCase))
                        {
                            foreach (var rom in _allScannedRoms)
                            {
                                if (rom.Series != null && rom.Series.Equals(targetSeriesName, StringComparison.OrdinalIgnoreCase))
                                    rom.Series = newName;
                            }
                        }

                        targetConfig.SeriesName = newName;
                        targetConfig.SeriesIcon = $"icons/{editWin.SeriesIconResult}";

                        // 🌟【新增】更新修改後的代表圖片路徑與說明
                        targetConfig.SeriesImagePath = editWin.SeriesImagePathResult;
                        targetConfig.SeriesDescription = editWin.SeriesDescriptionResult;

                        TxtStatus.Text = $"✏️ 經典系列【{newName}】更新完畢。";
                    }

                    await SaveSeriesConfigToDisk();
                    await SaveRomCacheToDiskAsync();

                    UpdatePlatformTreeView();

                    foreach (var item in PlatformTreeView.Items)
                    {
                        if (item is TreeViewItem rootNode && rootNode.Tag?.ToString() == "ALL_GAMES")
                        {
                            rootNode.IsSelected = true;
                            rootNode.Focus();
                            break;
                        }
                    }

                    var dummyArgs = new RoutedPropertyChangedEventArgs<object>(new object(), new object());
                    PlatformTreeView_SelectedItemChanged(PlatformTreeView, dummyArgs);
                }
            }
            //RefreshListKeepSearchMode();
        }

        private async void MenuRemoveFromSeries_Click(object sender, RoutedEventArgs e)
        {
            var selectedItems = RomDataGrid?.SelectedItems.Cast<GameRom>().ToList()
                ?? new List<GameRom>();
            if (selectedItems.Count == 0) return;

            TxtStatus.Text = $"❌ 正在將【{selectedItems.Count}】款項目自經典系列中移出...";

            foreach (var rom in selectedItems) rom.Series = string.Empty;

            await SaveRomCacheToDiskAsync();
            RefreshListKeepSearchMode();
            //UpdatePlatformTreeView();

            TxtStatus.Text = $"❌ 已成功將【{selectedItems.Count}】款項目自經典系列中移出，並維持當前視野。";
        }

        private async void BtnImportIni_Click(object sender, RoutedEventArgs e)
        {
            var openFileDialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "QuickPlay 匯出檔 (*.ini)|*.ini|所有檔案 (*.*)|*.*",
                Title = "請選擇原本 QuickPlay 匯出的 INI 檔案"
            };

            if (openFileDialog.ShowDialog() != true) return;

            string iniPath = openFileDialog.FileName;
            TxtStatus.Text = "正在解析 INI 檔案結構中...";

            try
            {
                var iniData = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
                string currentSection = string.Empty;
                var lines = await File.ReadAllLinesAsync(iniPath);

                foreach (var rawLine in lines)
                {
                    string line = rawLine.Trim();
                    if (string.IsNullOrEmpty(line) || line.StartsWith(";") || line.StartsWith("#")) continue;

                    if (line.StartsWith("[") && line.EndsWith("]"))
                    {
                        currentSection = line.Substring(1, line.Length - 2).Trim();
                        if (!iniData.ContainsKey(currentSection))
                        {
                            iniData[currentSection] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        }
                    }
                    else if (!string.IsNullOrEmpty(currentSection) && line.Contains("="))
                    {
                        int idx = line.IndexOf('=');
                        string key = line.Substring(0, idx).Trim();
                        string val = line.Substring(idx + 1).Trim();

                        iniData[currentSection][key] = val;
                    }
                }

                int matchCount = 0;
                foreach (var rom in _allScannedRoms)
                {
                    if (!string.IsNullOrEmpty(rom.RomFileName) && iniData.TryGetValue(rom.RomFileName, out var iniFields))
                    {
                        // ====================================================================
                        // 🔒【群組名稱鋼鐵防線】：只有當這款項目「不是群組老大」時，才允許覆寫 RomName！
                        // 如此一來，不論 INI 如何沖刷比對，你手動建立的群組外殼名稱都絕對不會變動！
                        // ====================================================================
                        if (!rom.IsGroupParent)
                        {
                            if (iniFields.TryGetValue("Name", out var nameVal) && !string.IsNullOrWhiteSpace(nameVal))
                                rom.RomName = nameVal;
                        }

                        // 💡 以下其他歷史詮釋資料不影響群組名稱結構，維持正常匯入升級
                        if (iniFields.TryGetValue("Company", out var compVal))
                            rom.Company = compVal;

                        if (iniFields.TryGetValue("Type", out var typeVal))
                            rom.GameType = typeVal;

                        if (iniFields.TryGetValue("Language", out var langVal))
                            rom.Language = langVal;

                        if (iniFields.TryGetValue("Year", out var yearVal))
                            rom.PublishYear = yearVal;

                        if (iniFields.TryGetValue("Players", out var playVal))
                        {
                            if (int.TryParse(playVal, out int parsedPlayers))
                            {
                                rom.MaxPlayers = parsedPlayers;
                            }
                        }

                        if (iniFields.TryGetValue("Comment", out var commentVal))
                        {
                            rom.Comment = commentVal;
                        }

                        matchCount++;
                    }
                }

                if (matchCount > 0)
                {
                    RomDataGrid.Items.Refresh();
                    UpdatePlatformTreeView();

                    if (PlatformTreeView.SelectedItem is TreeViewItem currentNode && currentNode.Tag != null)
                    {
                        var dummyArgs = new RoutedPropertyChangedEventArgs<object>(new object(), new object());
                        PlatformTreeView_SelectedItemChanged(PlatformTreeView, dummyArgs);
                    }

                    await SaveRomCacheToDiskAsync();
                    ApplyDefaultSort();

                    MessageBox.Show($"🎉 匯入成功！共比對並升級了 【{matchCount}】 款遊戲的歷史詮釋資料！", "匯入成功", MessageBoxButton.OK, MessageBoxImage.Information);
                    TxtStatus.Text = $"📥 INI 匯入完成，成功為 {matchCount} 款遊戲注入舊版 QuickPlay 詮釋資料。";
                }
                else
                {
                    MessageBox.Show("INI 匯入完成，但目前的遊戲清單中，沒有任何遊戲的 RomFileName 與 INI 內的區段名稱相符。", "比對結果為0", MessageBoxButton.OK, MessageBoxImage.Warning);
                    TxtStatus.Text = "⚠️ INI 匯入未套用任何資料（比對相符項目為 0 筆）。";
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"匯入 INI 檔案時發生未預期的錯誤：\n{ex.Message}", "匯入失敗", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            RefreshListKeepSearchMode();
        }
        private void InitNotifyIcon()
        {
            try
            {
                _notifyIcon = new System.Windows.Forms.NotifyIcon();
                try
                {
                    var uri = new Uri("pack://application:,,,/UI/icons/All.ico");
                    var streamInfo = System.Windows.Application.GetResourceStream(uri);
                    if (streamInfo != null && streamInfo.Stream != null)
                    {
                        _notifyIcon.Icon = new System.Drawing.Icon(streamInfo.Stream);
                    }
                }
                catch
                {
                    string localIconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "icons", "All.ico");
                    if (File.Exists(localIconPath))
                    {
                        _notifyIcon.Icon = new System.Drawing.Icon(localIconPath);
                    }
                    else
                    {
                        _notifyIcon.Icon = System.Drawing.SystemIcons.Information;
                    }
                }

                _notifyIcon.Text = "GamePowerCenter - 復古遊戲管理前端";

                // ⭐ 通知區域右鍵選單：提供「關閉程式」。
                //    使用 ContextMenuStrip 可直接由 NotifyIcon 顯示標準 Windows 右鍵選單。
                var trayMenu = new System.Windows.Forms.ContextMenuStrip();
                var exitMenuItem = new System.Windows.Forms.ToolStripMenuItem("關閉程式");
                exitMenuItem.Click += (s, e) =>
                {
                    // 先隱藏通知圖示，避免 Shutdown 過程中留下殘影。
                    try
                    {
                        if (_notifyIcon != null)
                        {
                            _notifyIcon.Visible = false;
                            _notifyIcon.Dispose();
                            _notifyIcon = null;
                        }
                    }
                    catch { }

                    // 關閉整個 WPF 應用程式。
                    try
                    {
                        Application.Current?.Shutdown();
                    }
                    catch { }
                };
                trayMenu.Items.Add(exitMenuItem);
                _notifyIcon.ContextMenuStrip = trayMenu;
                _notifyIcon.Visible = true;

                _notifyIcon.DoubleClick += (s, e) =>
                {
                    // 增加一個狀態檢查：如果遊戲正在執行中，我們就完全忽略這次點擊
                    if (IsGameRunning)
                    {
                        // 什麼都不做，直接返回，這樣使用者雙擊圖示就不會有任何反應
                        return;
                    }
                    /*不需要用通知欄喚醒，因為我們已經在主視窗中處理了 Alt+Tab 的焦點問題
                    this.Dispatcher.Invoke(() =>
                    {
                        this.Show();
                        this.WindowState = WindowState.Normal;
                        this.Activate();
                    });*/
                };
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"通知區域圖示初始化失敗: {ex.Message}");
            }
        }

        private string _searchBuffer = "";
        private DateTime _lastSearchTime = DateTime.MinValue;
        private void RomDataGrid_PreparingCellForEdit(object sender, System.Windows.Controls.DataGridPreparingCellForEditEventArgs e)
        {
            var activeTextBox = e.EditingElement as System.Windows.Controls.TextBox
                                ?? FindVisualChild<System.Windows.Controls.TextBox>(e.EditingElement);

            if (activeTextBox != null)
            {
                _editingCellOriginalValue = activeTextBox.Text ?? string.Empty;
            }
            if (e.Column.Header?.ToString() == "遊戲名稱")
            {
                var textBox = e.EditingElement as System.Windows.Controls.TextBox
                              ?? FindVisualChild<System.Windows.Controls.TextBox>(e.EditingElement);

                if (textBox != null)
                {
                    Dispatcher.InvokeAsync(() =>
                    {
                        textBox.Focus();
                        textBox.SelectAll();
                    }, System.Windows.Threading.DispatcherPriority.Background);
                }
                return;
            }

            if (e.Column.Header?.ToString() == "執行模擬器")
            {
                if (e.Row.Item is GameRom currentRom)
                {
                    if (e.EditingElement is System.Windows.Controls.ComboBox comboBox)
                    {
                        var targetPlatform = _customPlatforms.Find(p =>
                            p.PlatformName.Equals(currentRom.Platform, StringComparison.OrdinalIgnoreCase));

                        if (targetPlatform != null && targetPlatform.Emulators != null)
                        {
                            comboBox.ItemsSource = targetPlatform.Emulators;
                        }

                        comboBox.PreviewKeyDown -= ComboBox_ManualSearch_PreviewKeyDown;
                        comboBox.PreviewKeyDown += ComboBox_ManualSearch_PreviewKeyDown;

                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            comboBox.Focus();
                            System.Windows.Input.Keyboard.Focus(comboBox);
                        }), System.Windows.Threading.DispatcherPriority.Input);
                    }
                }
                return;
            }

            if (e.Column.Header?.ToString() == "類型" || e.Column.Header?.ToString() == "語言")
            {
                if (e.EditingElement is System.Windows.Controls.ComboBox comboBox)
                {
                    comboBox.PreviewKeyDown -= ComboBox_ManualSearch_PreviewKeyDown;
                    comboBox.PreviewKeyDown += ComboBox_ManualSearch_PreviewKeyDown;

                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        comboBox.Focus();
                        System.Windows.Input.Keyboard.Focus(comboBox);
                    }), System.Windows.Threading.DispatcherPriority.Input);
                }
                return;
            }

            if (e.Column.Header?.ToString() == "檔案路徑")
            {
                if (e.EditingElement is System.Windows.Controls.TextBox textBox)
                {
                    Dispatcher.InvokeAsync(() =>
                    {
                        string fullPath = textBox.Text;
                        if (string.IsNullOrEmpty(fullPath)) return;

                        try
                        {
                            string fileNameWithoutExt = System.IO.Path.GetFileNameWithoutExtension(fullPath);
                            int startIndex = fullPath.IndexOf(fileNameWithoutExt);

                            if (startIndex >= 0)
                            {
                                textBox.Focus();
                                textBox.Select(startIndex, fileNameWithoutExt.Length);
                            }
                        }
                        catch
                        {
                            textBox.SelectAll();
                        }
                    }, System.Windows.Threading.DispatcherPriority.Background);
                }
            }
        }

        private void ComboBox_ManualSearch_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (sender is System.Windows.Controls.ComboBox comboBox && comboBox.IsDropDownOpen)
            {
                if (e.Key == System.Windows.Input.Key.Enter ||
                    e.Key == System.Windows.Input.Key.Escape ||
                    e.Key == System.Windows.Input.Key.Tab ||
                    e.Key == System.Windows.Input.Key.Up ||
                    e.Key == System.Windows.Input.Key.Down)
                {
                    _searchBuffer = "";
                    return;
                }

                if ((e.Key >= System.Windows.Input.Key.A && e.Key <= System.Windows.Input.Key.Z) ||
                    (e.Key >= System.Windows.Input.Key.D0 && e.Key <= System.Windows.Input.Key.D9) ||
                    (e.Key >= System.Windows.Input.Key.NumPad0 && e.Key <= System.Windows.Input.Key.NumPad9))
                {
                    e.Handled = true;

                    string pressedChar = "";
                    if (e.Key >= System.Windows.Input.Key.A && e.Key <= System.Windows.Input.Key.Z)
                    {
                        pressedChar = e.Key.ToString().ToUpper();
                    }
                    else if (e.Key >= System.Windows.Input.Key.D0 && e.Key <= System.Windows.Input.Key.D9)
                    {
                        pressedChar = (e.Key - System.Windows.Input.Key.D0).ToString();
                    }
                    else if (e.Key >= System.Windows.Input.Key.NumPad0 && e.Key <= System.Windows.Input.Key.NumPad9)
                    {
                        pressedChar = (e.Key - System.Windows.Input.Key.NumPad0).ToString();
                    }

                    if (string.IsNullOrEmpty(pressedChar)) return;

                    DateTime now = DateTime.Now;
                    if ((now - _lastSearchTime).TotalMilliseconds > 1000)
                    {
                        _searchBuffer = pressedChar;
                    }
                    else
                    {
                        _searchBuffer += pressedChar;
                    }
                    _lastSearchTime = now;

                    TxtStatus.Text = $"⌨️ 欄位快速盲打特搜中:「{_searchBuffer}」";

                    if (comboBox.ItemsSource != null)
                    {
                        int targetIndex = -1;
                        int index = 0;

                        foreach (var item in comboBox.ItemsSource)
                        {
                            string itemText = "";

                            if (item is QuickPlayCSharp.Models.Emulator emu)
                            {
                                itemText = emu.EmulatorName ?? "";
                            }
                            else
                            {
                                itemText = item?.ToString() ?? "";
                            }

                            if (itemText.Trim().StartsWith(_searchBuffer, StringComparison.OrdinalIgnoreCase))
                            {
                                targetIndex = index;
                                break;
                            }
                            index++;
                        }

                        if (targetIndex >= 0)
                        {
                            comboBox.SelectedIndex = targetIndex;
                        }
                    }
                }
            }
        }
        private void ComboBox_Search_PreviewTextInput(object sender, System.Windows.Input.TextCompositionEventArgs e)
        {
            if (sender is System.Windows.Controls.ComboBox comboBox && comboBox.IsDropDownOpen)
            {
                e.Handled = true;

                var textSearch = typeof(System.Windows.Controls.ComboBox)
                    .GetMethod("OnTextInput", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

                if (textSearch != null)
                {
                    var dummyArgs = new System.Windows.Input.TextCompositionEventArgs(e.Device, e.TextComposition)
                    {
                        RoutedEvent = System.Windows.Input.TextCompositionManager.TextInputEvent
                    };
                    textSearch.Invoke(comboBox, new object[] { dummyArgs });
                }
            }
        }
        private async void BtnExpandAllGroups_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // ⭐ 先記住目前真正選中的遊戲。
                //    RefreshListKeepSearchMode() 有 80ms debounce，若等到刷新核心才抓選取，
                //    DataGrid 在大量群組重新建立時可能已經改變視覺位置。
                GameRom? selectionBeforeExpand = null;
                if (!_isModernCardView)
                    selectionBeforeExpand = RomDataGrid?.SelectedItem as GameRom;
                else
                    selectionBeforeExpand = RomCardListBox?.SelectedItem as GameRom;

                // ⭐ 編輯模式展開全部群組時，重新建立 DataGrid Row / CurrentCell
                //    會觸發多個延遲的 CurrentCell / Focus 回呼。
                //    這些回呼若再次 ScrollIntoView(目前選取遊戲)，使用者剛拖動
                //    ScrollBar 就會被立即拉回原本選取列。
                //    先沿用既有的 auto-scroll 抑制機制，讓這次「展開全部」
                //    完成後由使用者自己決定 ScrollBar 位置。
                if (!_isModernCardView && _isEditingMode)
                    _suppressDataGridAutoScrollAfterBatch = true;

                try
                {
                    foreach (var rom in _allScannedRoms)
                    {
                        if (rom.IsGroupParent)
                        {
                            rom.IsGroupExpanded = true;
                        }
                        rom.IsVisibleOnList = true;
                    }

                    RefreshListKeepSearchMode();

                    // ⭐ RefreshListKeepSearchMode() 不是立即刷新，而是 80ms 後才執行。
                    //    再等一小段時間，等 DataGrid 完成 Layout，再把原本選中的遊戲
                    //    強制選回並 ScrollIntoView，避免遊戲跑到畫面外。
                    await RestoreSelectionAfterGroupViewChangedAsync(selectionBeforeExpand);
                    RestoreSelectedGameViewAfterOperation();

                    TxtStatus.Text = "🔓 已成功物理展開顯示清單中的所有遊戲群組！（⚠️ 畫面上已有群組展開，左側平台切換仍維持鎖定；排序可正常使用）";
                }
                finally
                {

                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"展開所有群組時發生錯誤：{ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }


        // 🎯 收合所有群組前：如果目前選中的是 Child，先把選取轉移到對應 Parent。
        //    這樣超過 10,000 筆而需要 RebootMainWindow() 時，F5 還原不會因為
        //    Child 必須自動展開 Parent 而把「全部收合」又重新打開。
        private void MoveSelectionFromChildToParentBeforeCollapse()
        {
            GameRom? selectedRom = null;

            if (_isModernCardView)
                selectedRom = RomCardListBox?.SelectedItem as GameRom;
            else
                selectedRom = RomDataGrid?.SelectedItem as GameRom;

            if (selectedRom == null || !selectedRom.IsGroupChild ||
                string.IsNullOrWhiteSpace(selectedRom.GroupId))
                return;

            var parentRom = _allScannedRoms.FirstOrDefault(r =>
                r.IsGroupParent &&
                string.Equals(r.GroupId, selectedRom.GroupId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(r.Platform, selectedRom.Platform, StringComparison.OrdinalIgnoreCase));

            if (parentRom == null)
                return;

            _selectedGame = parentRom;

            if (_isModernCardView)
            {
                if (RomCardListBox != null)
                {
                    RomCardListBox.SelectedItem = parentRom;
                    RomCardListBox.ScrollIntoView(parentRom);
                }
            }
            else
            {
                if (RomDataGrid != null)
                {
                    RomDataGrid.SelectedItem = parentRom;
                    // 編輯模式下不要在「收合全部」的操作途中定位。
                    // 統一交給操作完成後的一次性還原，避免搶 ScrollBar。
                    if (!_isEditingMode)
                        RomDataGrid.ScrollIntoView(parentRom);
                }
            }
        }

        private async void BtnCollapseAllGroups_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // 🎯 收合前先處理 Child：若目前選中的是 Child，立即改選對應 Parent。
                //    Parent 是收合後唯一仍然存在於畫面的群組代表。
                MoveSelectionFromChildToParentBeforeCollapse();

                // ⭐ 保存「收合後應該追蹤的目標」。
                //    MoveSelectionFromChildToParentBeforeCollapse() 可能已把 Child 轉成 Parent。
                GameRom? selectionAfterCollapse = null;
                if (!_isModernCardView)
                    selectionAfterCollapse = RomDataGrid?.SelectedItem as GameRom;
                else
                    selectionAfterCollapse = RomCardListBox?.SelectedItem as GameRom;

                // 🎯 取得目前畫面顯示清單中的所有項目數量
                var currentItemsSource = RomDataGrid?.ItemsSource as System.Collections.IEnumerable;
                int visibleCount = currentItemsSource != null ? currentItemsSource.Cast<object>().Count() : _allScannedRoms.Count;

                if (visibleCount == 0) return;

                // 將目前範圍內的群組狀態與子項目設為收合
                foreach (var rom in _allScannedRoms)
                {
                    if (rom.IsGroupParent)
                    {
                        rom.IsGroupExpanded = false;
                    }
                    if (rom.IsGroupChild)
                    {
                        rom.IsVisibleOnList = false;
                    }
                }

                // 🛡️ 門檻判斷：根據「畫面實際項目數」超過 10,000 筆才執行 Reboot，秒殺卡頓
                if (visibleCount > 10000)
                {
                    TxtStatus.Text = $"目前畫面項目共 {visibleCount} 筆 (超過 10,000 門檻)，正在重置介面...";
                    await RebootMainWindow();

                    // Reboot 已經有自己的選取還原流程；若仍有目標，再補一次最終追蹤。
                    await RestoreSelectionAfterGroupViewChangedAsync(selectionAfterCollapse);
                    RestoreSelectedGameViewAfterOperation();
                }
                else
                {
                    // 5000 筆以下直接局部刷新，不寫入硬碟
                    RefreshListKeepSearchMode();
                    await RestoreSelectionAfterGroupViewChangedAsync(selectionAfterCollapse);
                    RestoreSelectedGameViewAfterOperation();
                    TxtStatus.Text = $"🔒 已成功將顯示清單中的所有遊戲群組完美收合！(共 {visibleCount} 項)";
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"收合所有群組時發生錯誤：{ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ⭐ 群組全部展開 / 收合後的最終選取追蹤。
        // RefreshListKeepSearchMode() 使用 80ms debounce，因此不能只在呼叫後立即 ScrollIntoView。
        private async Task RestoreSelectionAfterGroupViewChangedAsync(GameRom? targetRom)
        {
            if (targetRom == null)
                return;

            // 等待 debounce + WPF DataGrid Layout 完成。
            await Task.Delay(160);

            if (_isModernCardView)
            {
                if (RomCardListBox == null)
                    return;

                RomCardListBox.SelectedItem = targetRom;
                _selectedGame = targetRom;
                RomCardListBox.UpdateLayout();
                RomCardListBox.ScrollIntoView(targetRom);
                return;
            }

            if (RomDataGrid == null)
                return;

            // 目標必須仍存在於目前 ItemsSource，避免收合後追蹤到已隱藏 Child。
            bool exists = RomDataGrid.Items
                .Cast<object>()
                .OfType<GameRom>()
                .Any(r => ReferenceEquals(r, targetRom));

            if (!exists)
                return;

            _selectedGame = targetRom;
            RomDataGrid.SelectedItem = targetRom;

            // ⭐ 編輯模式展開/重建群組後，如果 auto-scroll 正在被抑制，
            //    只恢復「選取」，絕對不要 ScrollIntoView。
            //    否則即使第一次沒有捲動，下面的 Dispatcher 回呼仍會把
            //    ScrollBar 強制拉回目前選取遊戲。
            if (_suppressDataGridAutoScrollAfterBatch)
            {
                await Dispatcher.InvokeAsync(
                    () =>
                    {
                        if (RomDataGrid == null)
                            return;

                        RomDataGrid.SelectedItem = targetRom;
                        _selectedGame = targetRom;
                        UpdateRightPanelPreview();
                    },
                    System.Windows.Threading.DispatcherPriority.Input);

                // 到這裡群組展開 / 收合的刷新已完成。
                // 沒有拉 ScrollBar 就把選取遊戲重新帶回畫面；
                // 有拉 ScrollBar 則保持使用者位置。
                RestoreSelectedGameViewAfterOperation();
                return;
            }

            RomDataGrid.UpdateLayout();
            RomDataGrid.ScrollIntoView(targetRom);

            // 再補一次 Dispatcher Input 優先級，確保大量項目重新生成 Row 後仍停在目標。
            await Dispatcher.InvokeAsync(
                () =>
                {
                    RomDataGrid.UpdateLayout();
                    RomDataGrid.SelectedItem = targetRom;
                    RomDataGrid.ScrollIntoView(targetRom);
                    UpdateRightPanelPreview();
                },
                System.Windows.Threading.DispatcherPriority.Input);
        }
        private void RefreshCurrentViewData()
        {
            _allScannedRoms.Sort((x, y) => string.Compare(x.SortWeight, y.SortWeight, StringComparison.CurrentCulture));
            UpdatePlatformTreeView();

            var dummyArgs = new RoutedPropertyChangedEventArgs<object>(new object(), new object());
            PlatformTreeView_SelectedItemChanged(PlatformTreeView, dummyArgs);
        }
        private T? FindVisualChild<T>(DependencyObject obj) where T : DependencyObject
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(obj); i++)
            {
                DependencyObject child = System.Windows.Media.VisualTreeHelper.GetChild(obj, i);
                if (child != null && child is T t) return t;

                T? childOfChild = FindVisualChild<T>(child!);
                if (childOfChild != null) return childOfChild;
            }
            return null;
        }
        /// <summary>
        /// 🎯 全專案中央控制器：完美維持「搜尋視野」+「排序鎖定」
        /// </summary>
        // 🌟【新增】用來緩衝重新整理的計時器
        private System.Windows.Threading.DispatcherTimer? _refreshDebounceTimer;

        private async Task RestoreSelectionAfterNameRefreshAsync(
            SelectionState state,
            long? aiGeneration = null)
        {
            if (string.IsNullOrEmpty(state.RomPath) &&
                string.IsNullOrEmpty(state.MameName))
                return;

            // RefreshListKeepSearchMode() 有 80ms debounce，而且大型清單重新
            // 建立 DataGrid ItemsSource 所需時間可能遠超過 160ms。
            // 不再固定只等一次 160ms，而是等「真正的目標遊戲出現在目前
            // ItemsSource」後再定位；最多等待 3 秒。
            const int pollIntervalMs = 50;
            const int maxWaitMs = 3000;
            int waitedMs = 0;

            // ⭐ AI 名稱更新後，RefreshListKeepSearchMode() 會先經過 80ms debounce。
            // 若立刻開始 RestoreSelectionAfterNameRefreshAsync()，大型清單可能仍是
            // 「刷新前的排序」，此時 FindTargetRom() 會先找到舊列並立即 ScrollIntoView，
            // 接著真正 Refresh 完成後排序改變，畫面就可能停在錯的位置。
            //
            // 先讓 debounce 有機會啟動真正的 Refresh。大型清單若 Refresh 本身較久，
            // UI 執行緒會阻塞此 continuation；等 Refresh 完成後才會繼續，因此不會
            // 固定依賴 160ms 這種不可靠的等待時間。
            await Task.Delay(120);

            while (waitedMs < maxWaitMs)
            {
                // 若這是 AI 搜尋，新的 AI 搜尋已經開始，就放棄舊追蹤，
                // 避免舊結果把最新遊戲的位置覆蓋掉。
                if (aiGeneration.HasValue &&
                    aiGeneration.Value != System.Threading.Interlocked.Read(ref _aiTrackingGeneration))
                    return;

                if (RomDataGrid != null && RomDataGrid.Items.Count > 0)
                {
                    bool targetExists = FindTargetRom(state) != null;

                    if (targetExists)
                    {
                        RestoreSelection(state);

                        if (RomDataGrid.SelectedItem is GameRom restoredRom)
                        {
                            // 編輯模式的批次刷新若正在保護 ScrollBar，
                            // 只恢復選取，不做任何自動捲動。
                            if (_suppressDataGridAutoScrollAfterBatch)
                            {
                                _selectedGame = restoredRom;
                                UpdateRightPanelPreview();
                                return;
                            }

                            RomDataGrid.UpdateLayout();
                            RomDataGrid.ScrollIntoView(restoredRom);
                            _selectedGame = restoredRom;
                            UpdateRightPanelPreview();

                            // 再補一個 Loaded/Input cycle，處理大量資料時
                            // Row 尚未完全生成的情況。
                            await Dispatcher.InvokeAsync(
                                () =>
                                {
                                    if (aiGeneration.HasValue &&
                                        aiGeneration.Value != System.Threading.Interlocked.Read(ref _aiTrackingGeneration))
                                        return;

                                    if (RomDataGrid.Items.Contains(restoredRom))
                                    {
                                        RomDataGrid.SelectedItem = restoredRom;
                                        RomDataGrid.ScrollIntoView(restoredRom);
                                        _selectedGame = restoredRom;
                                        UpdateRightPanelPreview();
                                    }
                                },
                                DispatcherPriority.Input);

                            return;
                        }
                    }
                }

                await Task.Delay(pollIntervalMs);
                waitedMs += pollIntervalMs;
            }

            // 超時後最後再嘗試一次，但仍受 AI 世代保護。
            if (aiGeneration.HasValue &&
                aiGeneration.Value != System.Threading.Interlocked.Read(ref _aiTrackingGeneration))
                return;

            if (RomDataGrid != null && RomDataGrid.Items.Count > 0)
            {
                RestoreSelection(state);

                if (RomDataGrid.SelectedItem is GameRom restoredRom)
                {
                    _selectedGame = restoredRom;
                    UpdateRightPanelPreview();

                    if (_suppressDataGridAutoScrollAfterBatch)
                        return;

                    RomDataGrid.UpdateLayout();
                    RomDataGrid.ScrollIntoView(restoredRom);
                }
            }
        }

        private void RefreshListKeepSearchMode()
        {
            if (RomDataGrid == null) return;

            // 如果計時器尚未初始化，建立一個 80ms 的防抖動計時器
            if (_refreshDebounceTimer == null)
            {
                _refreshDebounceTimer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(80)
                };
                _refreshDebounceTimer.Tick += (s, e) =>
                {
                    _refreshDebounceTimer.Stop();
                    ExecuteActualRefresh();
                };
            }

            // 每次呼叫時先重置計時器（過濾掉短時間內的重複呼叫）
            _refreshDebounceTimer.Stop();
            _refreshDebounceTimer.Start();
        }
        /// <summary>
        /// 如果目標遊戲位於已收合的 Clone Group，則自動展開群組。
        /// </summary>
        private void ExpandGroupIfNeeded(GameRom targetRom)
        {
            // 開機 / F5 還原期間，群組展開由開機還原核心統一處理。
            // RestoreSelection() 只有 RomPath / MameName，對 Group Parent 而言
            // RomPath 可能指向 Child；此時若再執行這裡的自動展開，就會把
            // 「上次選 Parent」誤判成「目前要還原 Child」。
            if (_isRestoringState)
                return;

            if (!targetRom.IsGroupChild)
                return;

            if (string.IsNullOrEmpty(targetRom.GroupId))
                return;

            var parentRom = RomDataGrid.Items
                .Cast<GameRom>()
                .FirstOrDefault(r =>
                    r.IsGroupParent &&
                    r.GroupId == targetRom.GroupId &&
                    r.Platform == targetRom.Platform);

            if (parentRom == null)
                return;

            if (parentRom.IsGroupExpanded)
                return;

            parentRom.IsGroupExpanded = true;

            string mapKey = $"{parentRom.Platform}_{parentRom.GroupId}";

            if (_groupMap.TryGetValue(mapKey, out var children))
            {
                foreach (var child in children)
                {
                    child.IsVisibleOnList = true;
                }
            }

            // 展開後重新套用目前的搜尋結果
            FilterRomList(_currentSearchCriteria, _currentSearchKeyword);
        }
        private SelectionState CaptureCurrentSelection()
        {
            // ⭐ 卡片模式的真正選取來源是 RomCardListBox。
            // 不可再只讀 RomDataGrid，否則清除搜尋時會抓不到目前卡片，
            // _currentPage 便會維持搜尋結果的第 1 頁。
            if (_isModernCardView && RomCardListBox?.SelectedItem is GameRom cardRom)
            {
                return new SelectionState
                {
                    RomPath = cardRom.RomPath,
                    MameName = cardRom.MameName,
                    Platform = cardRom.Platform,
                    GroupId = cardRom.GroupId,
                    IsGroupParent = cardRom.IsGroupParent,
                    IsGroupChild = cardRom.IsGroupChild
                };
            }

            if (RomDataGrid?.SelectedItem is GameRom rom)
            {
                return new SelectionState
                {
                    RomPath = rom.RomPath,
                    MameName = rom.MameName,
                    Platform = rom.Platform,
                    GroupId = rom.GroupId,
                    IsGroupParent = rom.IsGroupParent,
                    IsGroupChild = rom.IsGroupChild
                };
            }

            return new SelectionState();
        }
        private void RefreshCurrentList()
        {
            BuildGroupIndex();

            if (_isSearching)
            {
                FilterRomList(
                    _currentSearchCriteria,
                    _currentSearchKeyword);

                return;
            }


            // 🔒 這裡不再直接呼叫
            // PlatformTreeView_SelectedItemChanged()
            //
            // 而是直接呼叫真正的刷新核心。
            //
            // true = 保留目前遊戲選取狀態，
            //        不直接顯示平台預覽。
            RefreshCurrentListCore(true);

        }
        private GameRom? FindTargetRom(SelectionState state)
        {
            IEnumerable<GameRom> candidates = RomDataGrid.Items
                .Cast<GameRom>();

            if (!string.IsNullOrWhiteSpace(state.Platform))
            {
                candidates = candidates.Where(r =>
                    string.Equals(r.Platform, state.Platform, StringComparison.OrdinalIgnoreCase));
            }

            // Parent / Child 可能共用 RomPath / MameName。
            // 先用 GroupId + 角色鎖定真正的那一筆，避免 Parent 還原成 Child。
            if (!string.IsNullOrWhiteSpace(state.GroupId))
            {
                var roleTarget = candidates.FirstOrDefault(r =>
                    string.Equals(r.GroupId, state.GroupId, StringComparison.OrdinalIgnoreCase) &&
                    r.IsGroupParent == state.IsGroupParent &&
                    r.IsGroupChild == state.IsGroupChild &&
                    (!string.IsNullOrWhiteSpace(state.RomPath)
                        ? string.Equals(r.RomPath, state.RomPath, StringComparison.OrdinalIgnoreCase)
                        : string.Equals(r.MameName, state.MameName, StringComparison.OrdinalIgnoreCase)));

                if (roleTarget != null)
                    return roleTarget;
            }

            // 沒有 GroupId 時仍然用角色區分，避免一般 Game 與特殊資料誤配。
            if (!string.IsNullOrWhiteSpace(state.RomPath))
            {
                var roleTarget = candidates.FirstOrDefault(r =>
                    string.Equals(r.RomPath, state.RomPath, StringComparison.OrdinalIgnoreCase) &&
                    r.IsGroupParent == state.IsGroupParent &&
                    r.IsGroupChild == state.IsGroupChild &&
                    (string.IsNullOrWhiteSpace(state.MameName) ||
                     string.Equals(r.MameName, state.MameName, StringComparison.OrdinalIgnoreCase)));

                if (roleTarget != null)
                    return roleTarget;
            }

            if (!string.IsNullOrWhiteSpace(state.MameName))
            {
                return candidates.FirstOrDefault(r =>
                    string.Equals(r.MameName, state.MameName, StringComparison.OrdinalIgnoreCase) &&
                    r.IsGroupParent == state.IsGroupParent &&
                    r.IsGroupChild == state.IsGroupChild);
            }

            return null;
        }

                private void RestoreSelection(SelectionState state)
        {
            if (RomDataGrid == null)
                return;

            // =========================================================
            // ⭐ 先套用最終排序，再找目標、再 ScrollIntoView。
            //
            // 舊順序是：
            //     找目標 → ScrollIntoView → ApplyDefaultSort()
            //
            // WPF 在排序後會重新建立視覺項目，前面的 ScrollIntoView
            // 可能因此失效，導致清除搜尋後仍停在第 1 頁。
            // =========================================================
            ApplyDefaultSort();

            if (RomDataGrid.Items.Count == 0)
            {
                RomDataGrid.SelectedItem = null;
                RomDataGrid.SelectedIndex = -1;
                return;
            }

            if (string.IsNullOrEmpty(state.RomPath) &&
                string.IsNullOrEmpty(state.MameName))
            {
                RomDataGrid.SelectedItem = null;
                RomDataGrid.SelectedIndex = -1;
                return;
            }

            GameRom? targetRom = FindTargetRom(state);

            if (targetRom != null)
            {
                // 如果目標是 Child，必要時展開群組。
                // 清除搜尋後的目標定位也必須保留 Parent / Child 身分。
                ExpandGroupIfNeeded(targetRom);

                _selectedGame = targetRom;
                RomDataGrid.SelectedItem = targetRom;
                RomDataGrid.SelectedIndex =
                    RomDataGrid.Items.IndexOf(targetRom);

                // 編輯模式下的資料刷新可能重建 Row。
                // 若目前處於「使用者自行控制 ScrollBar」狀態，
                // 只恢復選取，不得再次 ScrollIntoView。
                if (_suppressDataGridAutoScrollAfterBatch)
                    return;

                // 排序完成後再更新 Layout，確保 ScrollIntoView 針對的是
                // 最終排序下的 DataGridRow。
                RomDataGrid.UpdateLayout();
                RomDataGrid.ScrollIntoView(targetRom);
            }
            else
            {
                RomDataGrid.SelectedItem = null;
                RomDataGrid.SelectedIndex = -1;
            }
        }

        // 實際執行的核心重新整理邏輯
                private async void ExecuteActualRefresh()
        {
            if (RomDataGrid == null)
                return;

            // 先在真正刷新前保存目前選取。
            SelectionState selection = CaptureCurrentSelection();

            // 清除搜尋時，TextChanged 已經在刷新前保存了選取。
            // 優先使用那份快照，避免清單重建過程中 SelectedItem 被 WPF 改成第一筆。
            if (_pendingSearchClearSelection != null)
                selection = _pendingSearchClearSelection;

            bool restoreCardSelection =
                _isModernCardView &&
                (!string.IsNullOrEmpty(selection.RomPath ?? string.Empty) ||
                 !string.IsNullOrEmpty(selection.MameName ?? string.Empty));

            // =========================================================
            // ⭐ 編輯模式的所有「資料刷新」統一進入 ScrollBar 保護狀態。
            //
            // 不只批次修改 / 群組操作，排序、最愛、系列、可執行狀態、
            // AI 名稱更新等都可能重建 DataGrid Row / CurrentCell。
            // 若不在 Refresh 前先封鎖，延遲的 ScrollIntoView 仍可能把
            // 使用者正在拖動的 ScrollBar 拉回選取遊戲。
            //
            // 使用者真正點擊遊戲列或使用鍵盤導航後，既有事件會解除此狀態。
            // =========================================================
            if (!_isModernCardView && _isEditingMode)
                _suppressDataGridAutoScrollAfterBatch = true;

            RefreshCurrentList();

            RomDataGrid.IsReadOnly = !_isEditingMode;

            if (_isModernCardView)
            {
                // 卡片模式的頁碼已在 RefreshCurrentListCore() 中依照
                // pending selection 計算，因此這裡只等待目標卡片真正產生。
                if (restoreCardSelection)
                    await RestoreCardSelectionAfterRefreshAsync(selection);
            }
            else
            {
                // 傳統模式必須在 ItemsSource / 最終排序完成後才 ScrollIntoView。
                RestoreSelection(selection);
            }

            _pendingSearchClearSelection = null;

            UpdatePlatformTreeView();

            // ⭐ 所有傳統編輯模式的 Refresh 到這裡才算真正完成。
            // 沒有碰 ScrollBar → 把目前選取遊戲捲回畫面；
            // 使用者已拉 ScrollBar → 完全尊重使用者的視野。
            RestoreSelectedGameViewAfterOperation();
        }

        private async Task RestoreCardSelectionAfterRefreshAsync(SelectionState state)
        {
            const int pollIntervalMs = 30;
            const int maxWaitMs = 3000;
            int waitedMs = 0;

            while (waitedMs < maxWaitMs)
            {
                if (RomCardListBox != null &&
                    RomCardListBox.Items.Count > 0)
                {
                    GameRom? target = _allFilteredGames
                        .FirstOrDefault(r =>
                            string.Equals(r.RomPath ?? string.Empty,
                                state.RomPath ?? string.Empty,
                                StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(r.MameName ?? string.Empty,
                                state.MameName ?? string.Empty,
                                StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(r.Platform ?? string.Empty,
                                state.Platform ?? string.Empty,
                                StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(r.GroupId ?? string.Empty,
                                state.GroupId ?? string.Empty,
                                StringComparison.OrdinalIgnoreCase) &&
                            r.IsGroupParent == state.IsGroupParent &&
                            r.IsGroupChild == state.IsGroupChild);

                    if (target != null &&
                        RomCardListBox.Items.Contains(target))
                    {
                        _selectedGame = target;
                        RomCardListBox.SelectedItem = target;
                        RomCardListBox.ScrollIntoView(target);
                        return;
                    }
                }

                await Task.Delay(pollIntervalMs);
                waitedMs += pollIntervalMs;
            }

            // 最後再依目前清單做一次角色安全的尋找。
            if (RomCardListBox == null)
                return;

            GameRom? finalTarget = _allFilteredGames
                .FirstOrDefault(r =>
                    string.Equals(r.RomPath ?? string.Empty,
                        state.RomPath ?? string.Empty,
                        StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(r.MameName ?? string.Empty,
                        state.MameName ?? string.Empty,
                        StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(r.Platform ?? string.Empty,
                        state.Platform ?? string.Empty,
                        StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(r.GroupId ?? string.Empty,
                        state.GroupId ?? string.Empty,
                        StringComparison.OrdinalIgnoreCase) &&
                    r.IsGroupParent == state.IsGroupParent &&
                    r.IsGroupChild == state.IsGroupChild);

            if (finalTarget != null &&
                RomCardListBox.Items.Contains(finalTarget))
            {
                _selectedGame = finalTarget;
                RomCardListBox.SelectedItem = finalTarget;
                RomCardListBox.ScrollIntoView(finalTarget);
            }
        }

        private void TxtSearchKey_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressSearchTextChanged)
                return;

            string keyword = TxtSearchKey.Text.Trim();

            if (string.IsNullOrEmpty(keyword))
            {
                // ⭐ 清除搜尋前先保存真正選中的遊戲。
                // WPF 在重新指定 ItemsSource 時可能暫時選到第一筆；
                // 後續刷新一律以這份快照定位。
                _pendingSearchClearSelection = CaptureCurrentSelection();

                // ⭐ 清除搜尋的瞬間淘汰舊搜尋卡片載入，避免舊工作晚一步
                // 完成後把畫面重新覆蓋成搜尋結果的第 1 頁。
                if (_isModernCardView)
                {
                    System.Threading.Interlocked.Increment(ref _cardLoadGeneration);
                }

                _searchDebounceTimer?.Stop();
                _isSearching = false;
                _isCrossPlatformKeywordSearch = false;
                _crossPlatformKeywordSearchSourceSelection = null;
                
                _currentSearchKeyword = string.Empty;
                RefreshListKeepSearchMode();
                BtnClearSearch.Visibility = Visibility.Collapsed;
                return;
            }
            /*----考慮效率，當關鍵字有兩個字元以上才搜尋
            else if (keyword.Length < 2)
            {
                BtnClearSearch.Visibility = Visibility.Visible;
                return;
            }
            -----*/
            BtnClearSearch.Visibility = Visibility.Visible;

            // 使用者開始一般文字搜尋時，離開跨平台相似搜尋特殊模式。
            _isCrossPlatformKeywordSearch = false;
            _crossPlatformKeywordSearchSourceSelection = null;
            

            // 這裡存取 SearchDebounceTimer 屬性，第一次會自動呼叫 CreateSearchTimer()
            SearchDebounceTimer.Stop();
            SearchDebounceTimer.Start();
        }

        private void BtnClearSearch_Click(object sender, RoutedEventArgs e)
        {
            // ⭐ 只讓 TextChanged 統一處理清除搜尋與刷新。
            // 舊版這裡又手動呼叫 PlatformTreeView_SelectedItemChanged，
            // 會造成「一次按鈕 → 兩次刷新」：卡片先到第 1 頁，再跳回目標頁。
            _pendingSearchClearSelection = CaptureCurrentSelection();

            _isSearching = false;
            _isCrossPlatformKeywordSearch = false;
            _crossPlatformKeywordSearchSourceSelection = null;
            
            TxtSearchKey.Text = "";

            BtnClearSearch.Visibility = Visibility.Collapsed;
            TxtStatus.Text = "🧹 已清空關鍵字並還原遊戲清單。";
        }
        private void RomDataGrid_Sorting(object sender, DataGridSortingEventArgs e)
        {
            // ⭐ 群組展開時也允許手動點擊表頭排序。
            // SortWeight 已提供穩定的第二順位，不再需要因群組展開而鎖定排序。
            //
            // ⭐【v19 修正】：完全由我們自己的全域排序狀態控制方向。
            // 不再依賴 e.Column.SortDirection，因為本方法會設定 e.Handled = true，
            // WPF 原生排序不會替我們更新該欄位的 SortDirection。
            //
            // 規則：
            //   1. 第一次點某個新欄位 → 遞增 ↑
            //   2. 再次點目前相同欄位 → 遞減 ↓
            //   3. 再點一次 → 再次反轉
            string clickedProperty =
                NormalizeSortPropertyName(e.Column.SortMemberPath);

            if (string.IsNullOrWhiteSpace(clickedProperty))
            {
                e.Handled = true;
                return;
            }

            if (string.Equals(
                    clickedProperty,
                    _activeSortPropertyName,
                    StringComparison.OrdinalIgnoreCase))
            {
                // 同一欄位再次點擊：遞增 ↔ 遞減
                _activeSortDirection =
                    _activeSortDirection == System.ComponentModel.ListSortDirection.Ascending
                        ? System.ComponentModel.ListSortDirection.Descending
                        : System.ComponentModel.ListSortDirection.Ascending;
            }
            else
            {
                // 換到新的欄位：第一次固定從遞增開始
                _activeSortPropertyName = clickedProperty;
                _activeSortDirection = System.ComponentModel.ListSortDirection.Ascending;
            }

            // ⭐ 完全接管傳統模式排序。
            // 不讓 DataGrid 內建排序覆蓋我們的「第二順位＝遊戲名稱」規則。
            e.Handled = true;

            // ⭐ 編輯模式排序也屬於「結構性刷新」。
            // 先進入 ScrollBar 保護狀態，避免排序完成後的延遲回呼
            // 把使用者正在拖動的 ScrollBar 拉回目前選取遊戲。
            if (_isEditingMode)
                _suppressDataGridAutoScrollAfterBatch = true;

            // ⭐ 排序前先記住目前選中的遊戲。
            // 排序會改變 DataGrid 的列順序，因此排序完成後要把它重新捲回可視範圍。
            GameRom? selectedGame = RomDataGrid.SelectedItem as GameRom;

            // 依照目前的全域排序狀態重新套用：
            //   第一順位 = 使用者選擇的欄位 / 方向
            //   第二順位 = 遊戲名稱（SortWeight，固定遞增）
            ApplyDefaultSort();

            // ⭐ 排序完成後恢復原本選中的遊戲並捲到該列。
            if (selectedGame != null)
            {
                Dispatcher.BeginInvoke(
                    new Action(() =>
                    {
                        if (RomDataGrid.Items.Contains(selectedGame))
                        {
                            RomDataGrid.SelectedItem = selectedGame;
                            _selectedGame = selectedGame;

                            if (!_suppressDataGridAutoScrollAfterBatch)
                                RomDataGrid.ScrollIntoView(selectedGame);
                        }
                    }),
                    DispatcherPriority.Loaded);
            }

            // 排序完成後的視野最終還原。
            // 使用者若已開始拖 ScrollBar，旗標會阻止這次自動捲回。
            RestoreSelectedGameViewAfterOperation();

            // 傳統模式點欄位排序後，立即同步卡片模式的排序控制，並寫入第 7 行。
            SyncCardSortControls();
            SaveCurrentSortToPendingLastSelectedState();
        }
        /// <summary>
        /// 🌟 強制將全域排序狀態同步回 DataGrid 欄位視覺箭頭
        /// </summary>
        private void ApplySortVisualSync()
        {
            if (RomDataGrid == null) return;

            foreach (var col in RomDataGrid.Columns)
            {
                // 如果該欄位的成員路徑與我們鎖定的排序屬性一致，就強行補上箭頭
                if (NormalizeSortPropertyName(col.SortMemberPath) == _activeSortPropertyName)
                {
                    col.SortDirection = _activeSortDirection;
                }
                else
                {
                    col.SortDirection = null; // 清除其他欄位的箭頭
                }
            }
        }
        private void RomDataGrid_PreviewMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            // 只在 Shift 被按下時接管
            if (System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.LeftShift) ||
                System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.RightShift))
            {
                // 查找點擊到的行
                var row = FindVisualParent<DataGridRow>(e.OriginalSource as DependencyObject);
                if (row != null && RomDataGrid.SelectedItem is GameRom startRom)
                {
                    var endRom = row.Item as GameRom;
                    if (endRom != null)
                    {
                        int startIndex = RomDataGrid.Items.IndexOf(startRom);
                        int endIndex = RomDataGrid.Items.IndexOf(endRom);

                        if (startIndex != -1 && endIndex != -1)
                        {
                            // 執行範圍選取
                            RomDataGrid.SelectedItems.Clear();
                            int min = Math.Min(startIndex, endIndex);
                            int max = Math.Max(startIndex, endIndex);

                            for (int i = min; i <= max; i++)
                            {
                                RomDataGrid.SelectedItems.Add(RomDataGrid.Items[i]);
                            }

                            e.Handled = true; // 告訴 WPF 這件事我處理了，不需要你的預設引擎介入
                        }
                    }
                }
            }
        }
        // 1. 攔截 Enter 鍵，強制彈出選單取代原本的直接搜尋
        private void TxtSearchKey_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            // 當按下 Enter 時
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                // 1. 停止防抖動計時器，避免還沒處理完就又觸發搜尋
                _searchDebounceTimer?.Stop();

                // 2. 取得當前關鍵字
                string keyword = TxtSearchKey.Text.Trim();

                // 3. 直接呼叫 FilterRomList 並傳入 transferFocus = true
                // 這樣既會篩選，也會把焦點轉移給 DataGrid，且不會彈出任何選單
                FilterRomList(_currentSearchCriteria, keyword, true);

                // 4. 阻止預設行為 (例如 TextBox 換行)
                e.Handled = true;
            }
        }
        private bool ValidateEmulatorLaunch(Emulator emu)
        {
            // 1. 基本空值防呆
            if (emu == null)
            {
                MessageBox.Show("模擬器設定無效，無法啟動遊戲。", "設定錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            // 捷徑模式：此處不需要再檢查 ROM 路徑，只需確保路徑不為空即可
            if (emu.UseShortcutLaunch) return true;

            // 3. 一般模擬器模式檢查
            if (string.IsNullOrWhiteSpace(emu.ExecutablePath))
            {
                MessageBox.Show("尚未設定模擬器執行檔路徑。", "設定錯誤", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            if (!System.IO.File.Exists(emu.ExecutablePath))
            {
                MessageBox.Show($"找不到模擬器執行檔：\n{emu.ExecutablePath}\n請檢查路徑設定是否正確。", "找不到檔案", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            return true;
        }
        // 在 FilterRomList 方法開頭加入
        private void UpdateSearchButtonLabel(string criteria)
        {
            string label = criteria switch
            {
                "RomName" => "🔍 遊戲名稱",
                "GameNameComposite" => "🔍 綜合搜尋",
                "Company" => "🔍 發行公司",
                "Year" => "🔍 發行年份",
                "Type" => "🔍 遊戲類型",
                _ => "🔍 搜尋"
            };
            BtnSearch.Content = $" {label} ";
        }
        private void TxtSearchKey_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                // 停止計時器避免重複觸發
                _searchDebounceTimer?.Stop();

                string keyword = TxtSearchKey.Text.Trim();

                // 傳入 true，告訴 FilterRomList：我打完字了，請幫我把焦點送去 DataGrid 第一行！
                FilterRomList(_currentSearchCriteria, keyword, true);

                // 防止這聲「咚」的錯誤音效
                e.Handled = true;
            }
        }
        private void BtnSelectAllSearch_Click(object sender, RoutedEventArgs e)
        {
            // 1. 強制讓搜尋框取得焦點
            TxtSearchKey.Focus();

            // 2. 執行全選，這會無視中間的空格或符號
            TxtSearchKey.SelectAll();
        }
        // =========================================================
        // ⭐ 遊戲執行期間的「Hide → Show」防護
        //
        // 重點不是阻止新的 MainWindow，而是阻止 Windows Shell / 工作列
        // 點擊目前 GPC 的 Icon 後，把同一個已 Hide 的 Window 再次叫回來。
        //
        // Activated：工作列 / 釘選 Icon 點擊後最直接的 WPF 層事件。
        // IsVisibleChanged：如果 Shell 已經把 Visibility 改成 Visible，立即收回。
        // StateChanged：避免 Shell 在啟用過程中同步改變 WindowState。
        // =========================================================
        private void MainWindow_Activated(object? sender, EventArgs e)
        {
            if (!IsGameRunning || _windowClosingOrClosed)
                return;

            // 不讓工作列 / 釘選 Icon 的啟用動作把 GPC 帶回前景。
            this.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (IsGameRunning && !_windowClosingOrClosed)
                    this.Hide();
            }), System.Windows.Threading.DispatcherPriority.Send);
        }

        private void MainWindow_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (!IsGameRunning || _windowClosingOrClosed)
                return;

            if (e.NewValue is bool visible && visible)
            {
                // 這裡只處理「遊戲執行期間被外部叫醒」的情況。
                // 遊戲結束後 IsGameRunning=false，因此正常 Show() 完全不受影響。
                this.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (IsGameRunning && !_windowClosingOrClosed && this.IsVisible)
                        this.Hide();
                }), System.Windows.Threading.DispatcherPriority.Send);
            }
        }

        private void MainWindow_StateChanged(object? sender, EventArgs e)
        {
            if (!IsGameRunning || _windowClosingOrClosed)
                return;

            // 如果工作列操作讓狀態回到 Normal / Activated，維持隱藏。
            if (this.IsVisible)
            {
                this.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (IsGameRunning && !_windowClosingOrClosed)
                        this.Hide();
                }), System.Windows.Threading.DispatcherPriority.Send);
            }
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            // 檢查轉換結果是否為 null
            if (PresentationSource.FromVisual(this) is HwndSource source)
            {
                source.AddHook(WndProc);
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_SYSCOMMAND = 0x0112;
            const int SC_RESTORE = 0xF120;

            // F1～F12 不在 WndProc 處理。
            // 快捷鍵統一由 Window.PreviewKeyDown 處理，避免原生訊息層與 WPF
            // 事件層同時觸發，並避免 F5 重建 MainWindow 時產生重複 Reboot。

            if (msg == WM_SYSCOMMAND)
            {
                int command = wParam.ToInt32() & 0xFFF0;

                // 如果遊戲正在運行，攔截所有的「還原視窗」指令
                if (IsGameRunning && command == SC_RESTORE)
                {
                    handled = true;
                    return IntPtr.Zero;
                }
            }

            return IntPtr.Zero;
        }
        private void BtnOpenMameParser_Click(object sender, RoutedEventArgs e)
        {
            var parserWin = new MameXmlParserWindow();
            parserWin.Owner = this;
            parserWin.ShowDialog();
        }
        private int GetFileCountForScope(List<GameRom> scopeRoms)
        {
            // 總數量 - 群組老大數量 = 實際遊戲個體數
            int total = scopeRoms.Count;
            int parents = scopeRoms.Count(r => r.IsGroupParent);
            return total - parents;
        }
        // 輔助搜尋方法
        private string FindFileInDirectories(IEnumerable<string> directories, string fileName)
        {
            foreach (var dir in directories)
            {
                string fullPath = Path.Combine(dir, fileName);
                if (File.Exists(fullPath)) return fullPath;
            }
            return string.Empty;
        }
        // 🎯【全域記憶體預載入引擎】：開機一次把所有平台的 cache 讀進記憶體，實現零延遲切換
        private async Task LoadAllCachesIntoMemoryAsync()
        {
            _memoryCache.Clear();
            string datsFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats");

            // 收集所有需要預載的平台名稱
            var targetNames = new List<string> { "Softlist" };
            if (_customPlatforms != null)
            {
                foreach (var p in _customPlatforms)
                {
                    if (!string.IsNullOrEmpty(p.PlatformName))
                    {
                        targetNames.Add(p.PlatformName);
                        targetNames.Add(p.PlatformName.Replace("-SL", "")); // 相容不帶 -SL 的名稱
                    }
                }
            }

            foreach (var name in targetNames.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string cachePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, $"cache_{name}.json");
                if (File.Exists(cachePath))
                {
                    try
                    {
                        string json = await File.ReadAllTextAsync(cachePath);
                        var roms = System.Text.Json.JsonSerializer.Deserialize<List<GameRom>>(json);
                        if (roms != null)
                        {
                            _memoryCache[name] = roms;
                        }
                    }
                    catch { /* 略過解析失敗的檔案 */ }
                }
            }
        }
        private List<SoftwareInfo> ParseSoftlistXml(string xmlPath)
        {
            var list = new List<SoftwareInfo>();
            if (string.IsNullOrEmpty(xmlPath) || !File.Exists(xmlPath)) return list;

            try
            {
                // 忽略 DTD 避免驗證錯誤
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore };
                using var reader = XmlReader.Create(xmlPath, settings);
                var doc = XDocument.Load(reader);

                foreach (var sw in doc.Descendants("software"))
                {
                    var software = new SoftwareInfo
                    {
                        Name = sw.Attribute("name")?.Value ?? string.Empty,
                        ParentName = sw.Attribute("cloneof")?.Value ?? string.Empty,
                        Title = sw.Element("description")?.Value ?? string.Empty,
                        Year = sw.Element("year")?.Value ?? string.Empty,
                        Company = sw.Element("publisher")?.Value ?? string.Empty
                    };

                    // 抓取 alt_title
                    var altTitleElem = sw.Elements("info")
                                         .FirstOrDefault(e => e.Attribute("name")?.Value == "alt_title");
                    if (altTitleElem != null)
                    {
                        software.AltTitle = altTitleElem.Attribute("value")?.Value ?? string.Empty;
                    }

                    // 🎯【新增】：解析 <disk name="xxx"> 標籤，取得 CHD 檔名
                    var diskElem = sw.Descendants("disk").FirstOrDefault();
                    if (diskElem != null)
                    {
                        software.DiskName = diskElem.Attribute("name")?.Value ?? string.Empty;
                    }
                    list.Add(software);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Softlist XML 解析失敗]: {ex.Message}");
            }

            return list;
        }
        private bool SelectTreeViewItemByTag(ItemCollection items, string targetTag)
        {
            foreach (object obj in items)
            {
                if (obj is TreeViewItem item)
                {
                    if (item.Tag?.ToString() == targetTag)
                    {
                        item.IsSelected = true;
                        item.Focus();
                        return true;
                    }

                    if (item.Items.Count > 0)
                    {
                        // 遞迴深入子層
                        if (SelectTreeViewItemByTag(item.Items, targetTag))
                        {
                            item.IsExpanded = true; // 自動展開父節點
                            return true;
                        }
                    }
                }
            }
            return false;
        }
        private void PlatformTreeView_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            // 取得滑鼠右鍵點擊當下的目標 TreeViewItem
            var treeViewItem = VisualUpwardSearch(e.OriginalSource as DependencyObject);
            if (treeViewItem != null)
            {
                treeViewItem.IsSelected = true;
                treeViewItem.Focus();
                e.Handled = false; // 讓右鍵選單 (ContextMenu) 順利彈出
            }
        }

        // 輔助函式：向上尋找點擊到的 TreeViewItem
        private TreeViewItem? VisualUpwardSearch(DependencyObject? source)
        {
            while (source != null && !object.ReferenceEquals(source, typeof(TreeViewItem)))
            {
                if (source is TreeViewItem treeViewItem)
                    return treeViewItem;
                source = VisualTreeHelper.GetParent(source);
            }
            return null;
        }
        private void BtnImageSettings_Click(object sender, RoutedEventArgs e)
        {
            if (PlatformTreeView.SelectedItem is TreeViewItem selectedNode && selectedNode.Tag != null)
            {
                string tagStr = selectedNode.Tag.ToString()!;

                // 1. 攔截大類 (第二層，例如 CAT_大型電玩) 或 總 Softlist 容器
                if (tagStr.StartsWith("CAT_") || tagStr == "MAIN_SOFTLIST" || tagStr == "PLAT_Softlist")
                {
                    MessageBox.Show("請至最後裝置設定圖檔位置！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (tagStr.StartsWith("PLAT_"))
                {
                    string currentPlatform = tagStr.Replace("PLAT_", "");
                    var safePlatforms = _customPlatforms ?? new List<CustomPlatformConfig>();

                    // 2. 嚴格檢查這是不是「第三層 Softlist 平台」
                    string baseNameWithoutSl = currentPlatform.Replace("-SL", "");
                    bool isSoftlistParentNode = currentPlatform.EndsWith("-SL", StringComparison.OrdinalIgnoreCase);

                    var childDevicePlatforms = safePlatforms
                        .Where(p => (p.PlatformName ?? string.Empty).StartsWith(baseNameWithoutSl + " - ", StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    if (isSoftlistParentNode && childDevicePlatforms.Count > 0)
                    {
                        MessageBox.Show("請至最後裝置設定圖檔位置！", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                        return;
                    }

                    // 3. 通過檢驗，開啟設定視窗（💡 確保傳入非 Null 的清單）
                    var imageSettingsWin = new ImageSettingsWindow(safePlatforms, currentPlatform);
                    imageSettingsWin.Owner = this;
                    imageSettingsWin.ShowDialog();
                }
            }
            else
            {
                MessageBox.Show("請先在左側選取一個有效的平台！", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        // 🎯 核心：當右側遊戲選取改變，或者左側切換平台時觸發面板更新
        // 🎯 核心：動態切換右側面板（未選遊戲時顯現平台圖與說明；選中遊戲時切換為依照設定順序的圖檔分頁）
        private void UpdateRightPanelPreview(string? imageTypeOverride = null)
        {
            if (_customPlatforms == null) return;

            _isUpdatingRightPanelPreview = true;

            try
            {

                // 🌟【模式切換】：如果目前是現代模式，則呼叫現代模式專屬的預覽更新邏輯
                if (_isModernCardView)
                {
                    UpdateModernCardPreview();
                    return;
                }

                // ---------------------------------------------------------
                // 以下為原有的【傳統模式】完整處理邏輯
                // ---------------------------------------------------------
                string currentPlatformName = string.Empty;
                CustomSeriesConfig? activeSeriesConfig = null;

                // 1. 如果右側有選中遊戲，優先用遊戲的平台
                if (RomDataGrid.SelectedItem is GameRom selectedRom && !string.IsNullOrEmpty(selectedRom.Platform))
                {
                    currentPlatformName = selectedRom.Platform;
                }

                // 2. 如果沒有選中遊戲，則從左側 TreeView 抓取
                if (string.IsNullOrEmpty(currentPlatformName))
                {
                    DependencyObject? curr = PlatformTreeView.SelectedItem as DependencyObject;
                    TreeViewItem? targetItem = null;

                    List<TreeViewItem> parentChain = new List<TreeViewItem>();

                    while (curr != null)
                    {
                        if (curr is TreeViewItem tvi)
                        {
                            if (targetItem == null) targetItem = tvi;
                            parentChain.Add(tvi);
                        }
                        curr = VisualTreeHelper.GetParent(curr);
                    }

                    if (targetItem?.Tag != null)
                    {
                        string tagStr = targetItem.Tag.ToString()!;

                        if (tagStr == "MAIN_SERIES")
                        {
                            activeSeriesConfig = new CustomSeriesConfig
                            {
                                SeriesName = "經典系列",
                                SeriesDescription = "歡迎來到經典系列總目錄。"
                            };
                        }
                        else if (tagStr.StartsWith("SERIES_"))
                        {
                            string seriesName = tagStr.Replace("SERIES_", "");
                            activeSeriesConfig = _customSeries.FirstOrDefault(s => s.SeriesName.Equals(seriesName, StringComparison.OrdinalIgnoreCase));
                        }
                        else
                        {
                            // 1. 排除大分類、我的最愛、全部遊戲等虛擬標籤
                            bool isInvalidTag =
                                tagStr.Equals("PLAT_Softlist", StringComparison.OrdinalIgnoreCase) ||
                                tagStr.StartsWith("CAT_") ||
                                tagStr == "ALL_GAMES" ||
                                tagStr == "FAVORITES" ||
                                tagStr == "SERIES";

                            // 2. 🎯 核心條件：排除第三層
                            bool isThirdLayer = (parentChain.Count == 3);

                            if (!isInvalidTag && !isThirdLayer && tagStr.StartsWith("PLAT_"))
                            {
                                currentPlatformName = tagStr.Replace("PLAT_", "");
                            }
                        }
                    }
                }

                PlatformImageConfig? platImageCfg = null;

                // 3. 確保這個平台名稱真的存在於實體平台清單中
                bool isRealPlatform = !string.IsNullOrEmpty(currentPlatformName) &&
                    _customPlatforms.Any(p => string.Equals(p.PlatformName, currentPlatformName, StringComparison.OrdinalIgnoreCase) ||
                                              string.Equals(p.PlatformName, currentPlatformName.Replace("-SL", ""), StringComparison.OrdinalIgnoreCase));

                if (isRealPlatform && activeSeriesConfig == null)
                {
                    platImageCfg = LoadSinglePlatformConfig(currentPlatformName);
                    if (platImageCfg == null && currentPlatformName.EndsWith("-SL", StringComparison.OrdinalIgnoreCase))
                    {
                        string cleanName = currentPlatformName.Substring(0, currentPlatformName.Length - 3);
                        platImageCfg = LoadSinglePlatformConfig(cleanName);
                    }
                }

                if ((string.IsNullOrEmpty(currentPlatformName) || !isRealPlatform) && activeSeriesConfig == null)
                {
                    platImageCfg = null;
                }

                GameRom? selectedGame = RomDataGrid.SelectedItem as GameRom;
                bool hasSelectedGame = selectedGame != null && !string.IsNullOrEmpty(selectedGame.RomPath);

                bool showInfoPanel = !hasSelectedGame && (platImageCfg != null || activeSeriesConfig != null);

                if (showInfoPanel)
                {
                    GameImageTabControl.Visibility = Visibility.Collapsed;
                    PlatformInfoPanel.Visibility = Visibility.Visible;

                    bool hasImage = false;
                    bool hasDesc = false;

                    // 情況 A：顯示系列圖文
                    if (activeSeriesConfig != null)
                    {
                        GrpPlatformDesc.Header = "系列說明";

                        if (!string.IsNullOrEmpty(activeSeriesConfig.SeriesImagePath) && File.Exists(activeSeriesConfig.SeriesImagePath))
                        {
                            try
                            {
                                var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                                bitmap.BeginInit();
                                bitmap.UriSource = new Uri(activeSeriesConfig.SeriesImagePath);
                                bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                                bitmap.EndInit();
                                ImgPlatformLogo.Source = bitmap;
                                hasImage = true;
                            }
                            catch { ImgPlatformLogo.Source = null; }
                        }
                        else
                        {
                            ImgPlatformLogo.Source = null;
                        }

                        if (!string.IsNullOrWhiteSpace(activeSeriesConfig.SeriesDescription))
                        {
                            TxtPlatformDescriptionView.Text = activeSeriesConfig.SeriesDescription;
                            hasDesc = true;
                        }
                        else
                        {
                            TxtPlatformDescriptionView.Text = string.Empty;
                        }
                    }
                    // 情況 B：顯示原本的平台圖文
                    else if (platImageCfg != null)
                    {
                        GrpPlatformDesc.Header = "平台說明";

                        if (!string.IsNullOrEmpty(platImageCfg.PlatformImageRootPath) && File.Exists(platImageCfg.PlatformImageRootPath))
                        {
                            try
                            {
                                var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                                bitmap.BeginInit();
                                bitmap.UriSource = new Uri(platImageCfg.PlatformImageRootPath);
                                bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                                bitmap.EndInit();
                                ImgPlatformLogo.Source = bitmap;
                                hasImage = true;
                            }
                            catch { ImgPlatformLogo.Source = null; }
                        }
                        else
                        {
                            ImgPlatformLogo.Source = null;
                        }

                        if (!string.IsNullOrWhiteSpace(platImageCfg.PlatformDescription))
                        {
                            TxtPlatformDescriptionView.Text = platImageCfg.PlatformDescription;
                            hasDesc = true;
                        }
                        else
                        {
                            TxtPlatformDescriptionView.Text = string.Empty;
                        }
                    }

                    ImgPlatformLogo.Visibility = hasImage ? Visibility.Visible : Visibility.Collapsed;
                    GrpPlatformDesc.Visibility = hasDesc ? Visibility.Visible : Visibility.Collapsed;
                }
                else
                {
                    PlatformInfoPanel.Visibility = Visibility.Collapsed;
                    GameImageTabControl.Visibility = Visibility.Visible;

                    // 🌟【關鍵修復】：如果此時根本沒有選中遊戲，直接返回或清空面板
                    if (selectedGame == null)
                    {
                        GameImageTabControl.Items.Clear();
                        return;
                    }

                    string selectedTabHeader = string.Empty;

                    // ⭐ 如果呼叫端明確指定圖片種類，就優先使用指定值。
                    //    例如 F5 從 last_selected_rom.txt 還原 Screenshot。
                    if (!string.IsNullOrWhiteSpace(imageTypeOverride))
                    {
                        selectedTabHeader = imageTypeOverride.Trim();
                    }
                    else if (GameImageTabControl.SelectedItem is TabItem currentSelectedTab &&
                             currentSelectedTab.Header != null)
                    {
                        selectedTabHeader = currentSelectedTab.Header.ToString() ?? string.Empty;
                    }

                    GameImageTabControl.Items.Clear();

                    string romFileNameWithoutExt = string.Empty;

                    bool isArcadePlatform = !string.IsNullOrEmpty(currentPlatformName) &&
                        (currentPlatformName.Equals("Arcade", StringComparison.OrdinalIgnoreCase) ||
                         currentPlatformName.Contains("Arcade"));

                    if (isArcadePlatform && !string.IsNullOrEmpty(selectedGame!.MameName))
                    {
                        romFileNameWithoutExt = selectedGame!.MameName;
                    }
                    else
                    {
                        romFileNameWithoutExt = !string.IsNullOrEmpty(selectedGame!.RomFileName)
                            ? selectedGame!.RomFileName
                            : Path.GetFileNameWithoutExtension(selectedGame!.RomPath);
                    }

                    // 1. 先載入圖片分頁
                    if (platImageCfg != null && platImageCfg.ImageTypes != null && platImageCfg.ImageTypes.Count > 0)
                    {
                        string[] priorityExtensions = new[] { ".jpg", ".jpeg", ".png", ".gif", ".bmp" };

                        foreach (var imgType in platImageCfg.ImageTypes)
                        {
                            byte[]? imageBytes = null;

                            if (platImageCfg.TypeDetails != null)
                            {
                                var matchedPair = platImageCfg.TypeDetails.FirstOrDefault(kv =>
                                    kv.Key.Trim().Equals(imgType.Trim(), StringComparison.OrdinalIgnoreCase));

                                if (!string.IsNullOrEmpty(matchedPair.Key))
                                {
                                    var detail = matchedPair.Value;

                                    string targetFolder = string.Empty;
                                    var propFolder = detail.GetType().GetProperty("FolderPath");
                                    if (propFolder != null) targetFolder = propFolder.GetValue(detail)?.ToString() ?? string.Empty;

                                    if (string.IsNullOrEmpty(targetFolder))
                                    {
                                        var propZip = detail.GetType().GetProperty("ZipPath");
                                        if (propZip != null) targetFolder = propZip.GetValue(detail)?.ToString() ?? string.Empty;
                                    }
                                    if (string.IsNullOrEmpty(targetFolder))
                                    {
                                        var propPath = detail.GetType().GetProperty("Path");
                                        if (propPath != null) targetFolder = propPath.GetValue(detail)?.ToString() ?? string.Empty;
                                    }
                                    string targetDir = targetFolder;

                                    if (!string.IsNullOrEmpty(targetDir))
                                    {
                                        string zipFilePath = targetDir.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                                            ? targetDir
                                            : targetDir + ".zip";

                                        if (File.Exists(zipFilePath) && zipFilePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                                        {
                                            try
                                            {
                                                using (var archive = System.IO.Compression.ZipFile.OpenRead(zipFilePath))
                                                {
                                                    foreach (var ext in priorityExtensions)
                                                    {
                                                        string targetEntryName = romFileNameWithoutExt + ext;
                                                        var entry = archive.Entries.FirstOrDefault(e =>
                                                            e.FullName.Equals(targetEntryName, StringComparison.OrdinalIgnoreCase) ||
                                                            e.Name.Equals(targetEntryName, StringComparison.OrdinalIgnoreCase));

                                                        if (entry != null)
                                                        {
                                                            using (var stream = entry.Open())
                                                            using (var ms = new MemoryStream())
                                                            {
                                                                stream.CopyTo(ms);
                                                                imageBytes = ms.ToArray();
                                                            }
                                                            break;
                                                        }
                                                    }
                                                }
                                            }
                                            catch { }
                                        }
                                        else if (Directory.Exists(targetDir))
                                        {
                                            foreach (var ext in priorityExtensions)
                                            {
                                                string candidatePath = Path.Combine(targetDir, romFileNameWithoutExt + ext);
                                                if (File.Exists(candidatePath))
                                                {
                                                    try
                                                    {
                                                        imageBytes = File.ReadAllBytes(candidatePath);
                                                        break;
                                                    }
                                                    catch (Exception ex)
                                                    {
                                                        System.Diagnostics.Debug.WriteLine($"❌ 讀取實體檔案失敗 [{candidatePath}]: {ex.Message}");
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                            }

                            var tabItem = new TabItem { Header = imgType };

                            var imgBox = new System.Windows.Controls.Image
                            {
                                Stretch = System.Windows.Media.Stretch.Uniform,
                                Margin = new Thickness(5),

                                // ⭐ 記住這張圖片所代表的圖片種類
                                // 例如：Title / Screenshot / Marquee ...
                                Tag = imgType
                            };


                            // =========================================================
                            // ⭐ 傳統模式右側圖片右鍵選單
                            //
                            // 每一張圖片都有自己的圖片種類 Tag。
                            // 因此右鍵哪一張圖片，就操作哪一張圖片。
                            // =========================================================
                            var imageContextMenu = new ContextMenu();

                            var editImageItem = new MenuItem
                            {
                                Header = "🖼️ 圖檔編輯"
                            };

                            editImageItem.Click += TraditionalImageMenuEdit_Click;


                            var openImageFolderItem = new MenuItem
                            {
                                Header = "📁 開啟圖片資料夾"
                            };

                            openImageFolderItem.Click += TraditionalImageMenuOpenFolder_Click;


                            imageContextMenu.Items.Add(editImageItem);
                            imageContextMenu.Items.Add(openImageFolderItem);

                            imgBox.ContextMenu = imageContextMenu;

                            Dispatcher.Invoke(() =>
                            {
                                try
                                {
                                    if (imageBytes != null && imageBytes.Length > 0)
                                    {
                                        using (var ms = new MemoryStream(imageBytes))
                                        using (var drawingBmp = new System.Drawing.Bitmap(ms))
                                        {
                                            var hBitmap = drawingBmp.GetHbitmap();
                                            try
                                            {
                                                var wpfBitmap = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                                                    hBitmap,
                                                    IntPtr.Zero,
                                                    System.Windows.Int32Rect.Empty,
                                                    System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());

                                                wpfBitmap.Freeze();
                                                imgBox.Source = wpfBitmap;
                                            }
                                            finally
                                            {
                                                DeleteObject(hBitmap);
                                            }
                                        }
                                    }
                                    else
                                    {
                                        var fallbackBitmap = new System.Windows.Media.Imaging.BitmapImage();
                                        fallbackBitmap.BeginInit();
                                        fallbackBitmap.UriSource = new Uri("pack://application:,,,/UI/images/No_Photo_Available.png", UriKind.Absolute);
                                        fallbackBitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                                        fallbackBitmap.EndInit();
                                        fallbackBitmap.Freeze();
                                        imgBox.Source = fallbackBitmap;
                                    }
                                }
                                catch (Exception ex)
                                {
                                    System.Diagnostics.Debug.WriteLine($"❌ 圖片解碼失敗 [{romFileNameWithoutExt}]: {ex.Message}");

                                    try
                                    {
                                        var fallbackBitmap = new System.Windows.Media.Imaging.BitmapImage();
                                        fallbackBitmap.BeginInit();
                                        fallbackBitmap.UriSource = new Uri("pack://application:,,,/UI/images/No_Photo_Available.png", UriKind.Absolute);
                                        fallbackBitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                                        fallbackBitmap.EndInit();
                                        fallbackBitmap.Freeze();
                                        imgBox.Source = fallbackBitmap;
                                    }
                                    catch { }
                                }
                            });

                            tabItem.Content = imgBox;
                            GameImageTabControl.Items.Add(tabItem);
                        }
                        // =========================================================
                        // ⭐⭐⭐ Traditional 模式：重新建立 Tab 後恢復原本選擇
                        // =========================================================

                        if (!string.IsNullOrWhiteSpace(selectedTabHeader) &&
                            GameImageTabControl.Items.Count > 0)
                        {
                            var targetTab =
                                GameImageTabControl.Items
                                    .Cast<TabItem>()
                                    .FirstOrDefault(t =>
                                        string.Equals(
                                            t.Header?.ToString()?.Trim(),
                                            selectedTabHeader.Trim(),
                                            StringComparison.OrdinalIgnoreCase));

                            if (targetTab != null)
                            {
                                GameImageTabControl.SelectedItem = targetTab;
                            }
                            else
                            {
                                // 原本圖片種類已經不存在時，
                                // 才退回 Title
                                var titleTab =
                                    GameImageTabControl.Items
                                        .Cast<TabItem>()
                                        .FirstOrDefault(t =>
                                            string.Equals(
                                                t.Header?.ToString()?.Trim(),
                                                "Title",
                                                StringComparison.OrdinalIgnoreCase));

                                if (titleTab != null)
                                {
                                    GameImageTabControl.SelectedItem = titleTab;
                                }
                            }
                        }
                    }

                    // 2. 🎯 MAME / History 結構化快取
                    var mameConfig = LoadMameTextConfig();

                    string datsDir =
                        Path.Combine(
                            AppDomain.CurrentDomain.BaseDirectory,
                            "dats");

                    string mameInfoPath =
                        (!string.IsNullOrEmpty(mameConfig.MameInfoPath) &&
                         File.Exists(mameConfig.MameInfoPath))
                            ? mameConfig.MameInfoPath
                            : Path.Combine(datsDir, "mameinfo.dat");

                    string historyPath =
                        (!string.IsNullOrEmpty(mameConfig.HistoryPath) &&
                         File.Exists(mameConfig.HistoryPath))
                            ? mameConfig.HistoryPath
                            : Path.Combine(datsDir, "history.dat");

                    string commandPath =
                        (!string.IsNullOrEmpty(mameConfig.CommandPath) &&
                         File.Exists(mameConfig.CommandPath))
                            ? mameConfig.CommandPath
                            : Path.Combine(datsDir, "command.dat");

                    if (_datStructuredCache == null)
                    {
                        _datStructuredCache =
                            new Dictionary<string, Dictionary<string, string>>(
                                StringComparer.OrdinalIgnoreCase);
                    }


                    // ============================================================
                    // 原本的 DAT Parser
                    // history.dat / mameinfo.dat / command.dat 都繼續使用
                    // ============================================================

                    string GetRawDatContent(
                        string datPath,
                        string gameKey)
                    {
                        if (string.IsNullOrEmpty(datPath) ||
                            !File.Exists(datPath) ||
                            string.IsNullOrEmpty(gameKey))
                        {
                            return string.Empty;
                        }

                        if (!_datStructuredCache!.ContainsKey(datPath))
                        {
                            var dict =
                                new Dictionary<string, string>(
                                    StringComparer.OrdinalIgnoreCase);

                            try
                            {
                                var lines = File.ReadAllLines(datPath);

                                var currentKeys =
                                    new List<string>();

                                var sb =
                                    new System.Text.StringBuilder();

                                foreach (var line in lines)
                                {
                                    if (line.StartsWith(
                                            "$info=",
                                            StringComparison.OrdinalIgnoreCase))
                                    {
                                        if (currentKeys.Count > 0 &&
                                            sb.Length > 0)
                                        {
                                            string sectionContent =
                                                sb.ToString().Trim();

                                            foreach (var k in currentKeys)
                                            {
                                                dict[k] = sectionContent;
                                            }

                                            sb.Clear();
                                        }

                                        currentKeys.Clear();

                                        string rawLine =
                                            line.Substring(6).Trim();

                                        var parts =
                                            rawLine.Split(',');

                                        foreach (var p in parts)
                                        {
                                            string trimmedKey =
                                                p.Trim();

                                            if (!string.IsNullOrEmpty(trimmedKey))
                                            {
                                                currentKeys.Add(trimmedKey);
                                            }
                                        }
                                    }
                                    else if (line.Equals(
                                                 "$end",
                                                 StringComparison.OrdinalIgnoreCase))
                                    {
                                        if (currentKeys.Count > 0 &&
                                            sb.Length > 0)
                                        {
                                            string sectionContent =
                                                sb.ToString().Trim();

                                            foreach (var k in currentKeys)
                                            {
                                                dict[k] = sectionContent;
                                            }

                                            sb.Clear();
                                        }

                                        currentKeys.Clear();
                                    }
                                    else
                                    {
                                        if (currentKeys.Count > 0 &&
                                            !line.StartsWith("$"))
                                        {
                                            sb.AppendLine(line);
                                        }
                                    }
                                }

                                // 防止最後一個 section 沒有 $end
                                if (currentKeys.Count > 0 &&
                                    sb.Length > 0)
                                {
                                    string sectionContent =
                                        sb.ToString().Trim();

                                    foreach (var k in currentKeys)
                                    {
                                        dict[k] = sectionContent;
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                System.Diagnostics.Debug.WriteLine(
                                    $"❌ DAT 解析失敗 [{datPath}]: {ex.Message}");
                            }

                            _datStructuredCache[datPath] = dict;
                        }

                        if (_datStructuredCache[datPath]
                            .TryGetValue(
                                gameKey,
                                out string? content))
                        {
                            return content;
                        }

                        return string.Empty;
                    }


                    // ============================================================
                    // 原本的 Softlist DAT Parser
                    // ============================================================

                    string GetRawSoftlistDatContent(
                        string datPath,
                        string gameKey,
                        string? softlistPlatform)
                    {
                        if (string.IsNullOrEmpty(datPath) ||
                            !File.Exists(datPath) ||
                            string.IsNullOrEmpty(gameKey))
                        {
                            return string.Empty;
                        }

                        string softlistCacheKey =
                            datPath + "|softlist";

                        if (!_datStructuredCache!.ContainsKey(
                                softlistCacheKey))
                        {
                            var dict =
                                new Dictionary<string, string>(
                                    StringComparer.OrdinalIgnoreCase);

                            try
                            {
                                var lines =
                                    File.ReadAllLines(datPath);

                                string? currentSoftlist = null;

                                var currentKeys =
                                    new List<string>();

                                var sb =
                                    new System.Text.StringBuilder();

                                foreach (var line in lines)
                                {
                                    if (line.StartsWith(
                                            "$softlist=",
                                            StringComparison.OrdinalIgnoreCase))
                                    {
                                        currentSoftlist =
                                            line.Substring(10).Trim();

                                        currentKeys.Clear();
                                        sb.Clear();

                                        continue;
                                    }

                                    if (line.StartsWith(
                                            "$info=",
                                            StringComparison.OrdinalIgnoreCase))
                                    {
                                        if (currentKeys.Count > 0 &&
                                            sb.Length > 0 &&
                                            !string.IsNullOrEmpty(
                                                currentSoftlist))
                                        {
                                            string sectionContent =
                                                sb.ToString().Trim();

                                            foreach (var k in currentKeys)
                                            {
                                                string cacheKey =
                                                    $"{currentSoftlist}_{k}"
                                                    .ToLowerInvariant();

                                                dict[cacheKey] =
                                                    sectionContent;
                                            }

                                            sb.Clear();
                                        }

                                        currentKeys.Clear();

                                        string rawLine =
                                            line.Substring(6).Trim();

                                        var parts =
                                            rawLine.Split(',');

                                        foreach (var p in parts)
                                        {
                                            string trimmedKey =
                                                p.Trim();

                                            if (!string.IsNullOrEmpty(
                                                    trimmedKey))
                                            {
                                                currentKeys.Add(
                                                    trimmedKey);
                                            }
                                        }

                                        continue;
                                    }

                                    if (line.Equals(
                                            "$end",
                                            StringComparison.OrdinalIgnoreCase))
                                    {
                                        if (currentKeys.Count > 0 &&
                                            sb.Length > 0 &&
                                            !string.IsNullOrEmpty(
                                                currentSoftlist))
                                        {
                                            string sectionContent =
                                                sb.ToString().Trim();

                                            foreach (var k in currentKeys)
                                            {
                                                string cacheKey =
                                                    $"{currentSoftlist}_{k}"
                                                    .ToLowerInvariant();

                                                dict[cacheKey] =
                                                    sectionContent;
                                            }
                                        }

                                        currentKeys.Clear();
                                        sb.Clear();

                                        continue;
                                    }

                                    if (currentKeys.Count > 0 &&
                                        !line.StartsWith("$"))
                                    {
                                        sb.AppendLine(line);
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                System.Diagnostics.Debug.WriteLine(
                                    $"❌ Softlist DAT 解析失敗 [{datPath}]: {ex.Message}");
                            }

                            _datStructuredCache[
                                softlistCacheKey] = dict;
                        }

                        if (!string.IsNullOrEmpty(
                                softlistPlatform))
                        {
                            string targetKey =
                                $"{softlistPlatform}_{gameKey}"
                                .ToLowerInvariant();

                            if (_datStructuredCache[
                                    softlistCacheKey]
                                .TryGetValue(
                                    targetKey,
                                    out string? matchedContent))
                            {
                                return matchedContent;
                            }
                        }

                        foreach (var kvp in
                                 _datStructuredCache[
                                     softlistCacheKey])
                        {
                            if (kvp.Key.EndsWith(
                                    "_" + gameKey.ToLowerInvariant()))
                            {
                                return kvp.Value;
                            }
                        }

                        return string.Empty;
                    }


                    // ============================================================
                    // ⭐ 新增：History.xml Parser
                    //
                    // 一次讀完整個 XML，建立兩個 Dictionary：
                    //
                    //   systems:
                    //       pacman → history
                    //
                    //   software:
                    //       nes|mario → history
                    //
                    // 注意：不使用 game="yes/no" 作為過濾條件。
                    // 因為你提供的實際 history.xml 有些 item 沒有 game 屬性。
                    // ============================================================

                    void EnsureHistoryXmlCache(
                        string xmlPath)
                    {
                        if (string.IsNullOrWhiteSpace(xmlPath) ||
                            !File.Exists(xmlPath))
                        {
                            return;
                        }

                        string systemsCacheKey =
                            xmlPath + "|history_xml_systems";

                        string softwareCacheKey =
                            xmlPath + "|history_xml_software";

                        // 已經解析過
                        if (_datStructuredCache!.ContainsKey(
                                systemsCacheKey) &&
                            _datStructuredCache.ContainsKey(
                                softwareCacheKey))
                        {
                            return;
                        }

                        var systemsDict =
                            new Dictionary<string, string>(
                                StringComparer.OrdinalIgnoreCase);

                        var softwareDict =
                            new Dictionary<string, string>(
                                StringComparer.OrdinalIgnoreCase);

                        try
                        {
                            Debug.WriteLine(
                                $"[History XML] 開始建立快取：{xmlPath}");

                            var settings =
                                new System.Xml.XmlReaderSettings
                                {
                                    IgnoreComments = true,
                                    IgnoreWhitespace = false
                                };

                            using var reader =
                                System.Xml.XmlReader.Create(
                                    xmlPath,
                                    settings);

                            int entryCount = 0;
                            int systemCount = 0;
                            int softwareCount = 0;

                            while (reader.Read())
                            {
                                if (reader.NodeType !=
                                    System.Xml.XmlNodeType.Element)
                                {
                                    continue;
                                }

                                if (!reader.Name.Equals(
                                        "entry",
                                        StringComparison.OrdinalIgnoreCase))
                                {
                                    continue;
                                }

                                using var subtree =
                                    reader.ReadSubtree();

                                var entry =
                                    System.Xml.Linq.XElement.Load(
                                        subtree);

                                entryCount++;

                                // ====================================================
                                // 取得 history text
                                // ====================================================

                                string content =
                                    entry.Element("text")?.Value.Trim()
                                    ?? string.Empty;

                                if (string.IsNullOrWhiteSpace(
                                        content))
                                {
                                    continue;
                                }

                                // ====================================================
                                // 1. MAME / Systems
                                // ====================================================

                                var systems =
                                    entry.Element("systems")?
                                         .Elements("system");

                                if (systems != null)
                                {
                                    foreach (var system in systems)
                                    {
                                        string? name =
                                            system.Attribute("name")?.Value;

                                        if (string.IsNullOrWhiteSpace(
                                                name))
                                        {
                                            continue;
                                        }

                                        name = name.Trim();

                                        // 不判斷 game="yes/no"
                                        //
                                        // 你的 history.xml 裡：
                                        // game="yes"
                                        // game="no"
                                        // 都可能存在有效 history。
                                        systemsDict[name] =
                                            content;

                                        systemCount++;
                                    }
                                }

                                // ====================================================
                                // 2. Softlist / Software
                                // ====================================================

                                var software =
                                    entry.Element("software")?
                                         .Elements("item");

                                if (software != null)
                                {
                                    foreach (var item in software)
                                    {
                                        string? list =
                                            item.Attribute("list")?.Value;

                                        string? name =
                                            item.Attribute("name")?.Value;

                                        if (string.IsNullOrWhiteSpace(
                                                list) ||
                                            string.IsNullOrWhiteSpace(
                                                name))
                                        {
                                            continue;
                                        }

                                        list = list.Trim();
                                        name = name.Trim();

                                        string key =
                                            $"{list}|{name}";

                                        softwareDict[key] =
                                            content;

                                        softwareCount++;
                                    }
                                }
                            }

                            Debug.WriteLine(
                                $"[History XML] Entry = {entryCount}");

                            Debug.WriteLine(
                                $"[History XML] Systems = {systemCount}");

                            Debug.WriteLine(
                                $"[History XML] Software = {softwareCount}");
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine(
                                $"❌ [History XML] 解析失敗：{ex}");

                            TxtStatus.Text =
                                $"❌ History.xml 解析失敗：{ex.Message}";
                        }

                        _datStructuredCache[
                            systemsCacheKey] =
                            systemsDict;

                        _datStructuredCache[
                            softwareCacheKey] =
                            softwareDict;
                    }


                    // ============================================================
                    // History.xml：MAME System 查詢
                    // ============================================================

                    string GetRawHistoryXmlSystemContent(
                        string xmlPath,
                        string gameKey)
                    {
                        if (string.IsNullOrWhiteSpace(
                                xmlPath) ||
                            string.IsNullOrWhiteSpace(
                                gameKey) ||
                            !File.Exists(xmlPath))
                        {
                            return string.Empty;
                        }

                        EnsureHistoryXmlCache(xmlPath);

                        string cacheKey =
                            xmlPath + "|history_xml_systems";

                        if (_datStructuredCache!.TryGetValue(
                                cacheKey,
                                out var dict))
                        {
                            if (dict.TryGetValue(
                                    gameKey,
                                    out string? content))
                            {
                                return content;
                            }
                        }

                        return string.Empty;
                    }


                    // ============================================================
                    // History.xml：Softlist Software 查詢
                    // ============================================================

                    string GetRawHistoryXmlSoftwareContent(
                        string xmlPath,
                        string softlist,
                        string softwareName)
                    {
                        if (string.IsNullOrWhiteSpace(
                                xmlPath) ||
                            string.IsNullOrWhiteSpace(
                                softlist) ||
                            string.IsNullOrWhiteSpace(
                                softwareName) ||
                            !File.Exists(xmlPath))
                        {
                            return string.Empty;
                        }

                        EnsureHistoryXmlCache(xmlPath);

                        string cacheKey =
                            xmlPath + "|history_xml_software";

                        string lookupKey =
                            $"{softlist.Trim()}|{softwareName.Trim()}";

                        if (_datStructuredCache!.TryGetValue(
                                cacheKey,
                                out var dict))
                        {
                            if (dict.TryGetValue(
                                    lookupKey,
                                    out string? content))
                            {
                                return content;
                            }
                        }

                        return string.Empty;
                    }


                    // ============================================================
                    // DAT：主項目 → Parent fallback
                    // ============================================================

                    string GetCachedDatContentWithParent(
                        string datPath,
                        string primaryKey,
                        string? parentKey)
                    {
                        if (!string.IsNullOrEmpty(primaryKey))
                        {
                            string content =
                                GetRawDatContent(
                                    datPath,
                                    primaryKey);

                            if (!string.IsNullOrEmpty(content))
                            {
                                return content;
                            }
                        }

                        if (!string.IsNullOrEmpty(parentKey) &&
                            !parentKey.Equals(
                                primaryKey,
                                StringComparison.OrdinalIgnoreCase))
                        {
                            string content =
                                GetRawDatContent(
                                    datPath,
                                    parentKey);

                            if (!string.IsNullOrEmpty(content))
                            {
                                return content;
                            }
                        }

                        return string.Empty;
                    }


                    // ============================================================
                    // ⭐ 開始取得目前遊戲的 History
                    // ============================================================

                    string lookupKey =
                        !string.IsNullOrEmpty(
                            selectedGame!.MameName)
                                ? selectedGame.MameName
                                : romFileNameWithoutExt;

                    string? parentKey =
                        selectedGame.GroupId;

                    bool isSoftlistPlatform =
                        !string.IsNullOrEmpty(
                            selectedGame.SoftlistPlatform);


                    // ============================================================
                    // Arcade
                    // ============================================================

                    if (isArcadePlatform)
                    {
                        // --------------------------------------------------------
                        // mameinfo.dat
                        // --------------------------------------------------------

                        string c1 =
                            GetCachedDatContentWithParent(
                                mameInfoPath,
                                lookupKey,
                                parentKey);

                        if (!string.IsNullOrEmpty(c1))
                        {
                            var txtBox =
                                new TextBox
                                {
                                    Text = c1,
                                    IsReadOnly = true,
                                    AcceptsReturn = true,
                                    TextWrapping =
                                        TextWrapping.Wrap,
                                    VerticalScrollBarVisibility =
                                        ScrollBarVisibility.Auto,
                                    FontFamily =
                                        new System.Windows.Media.FontFamily(
                                            "Consolas"),
                                    FontSize = 12,
                                    Padding = new Thickness(5)
                                };

                            GameImageTabControl.Items.Add(
                                new TabItem
                                {
                                    Header = "mameinfo",
                                    Content = txtBox
                                });
                        }


                        // --------------------------------------------------------
                        // ⭐ history
                        //
                        // .xml → History XML Parser
                        // .dat → 原本 DAT Parser
                        // --------------------------------------------------------

                        string c2;

                        if (Path.GetExtension(historyPath)
                            .Equals(
                                ".xml",
                                StringComparison.OrdinalIgnoreCase))
                        {
                            c2 =
                                GetRawHistoryXmlSystemContent(
                                    historyPath,
                                    lookupKey);

                            // XML 沒有 DAT 那種 $info Parent 結構，
                            // 但 MAME clone 仍然可以嘗試 GroupId。
                            if (string.IsNullOrEmpty(c2) &&
                                !string.IsNullOrEmpty(parentKey) &&
                                !parentKey.Equals(
                                    lookupKey,
                                    StringComparison.OrdinalIgnoreCase))
                            {
                                c2 =
                                    GetRawHistoryXmlSystemContent(
                                        historyPath,
                                        parentKey);
                            }
                        }
                        else
                        {
                            c2 =
                                GetCachedDatContentWithParent(
                                    historyPath,
                                    lookupKey,
                                    parentKey);
                        }

                        if (!string.IsNullOrEmpty(c2))
                        {
                            var txtBox =
                                new TextBox
                                {
                                    Text = c2,
                                    IsReadOnly = true,
                                    AcceptsReturn = true,
                                    TextWrapping =
                                        TextWrapping.Wrap,
                                    VerticalScrollBarVisibility =
                                        ScrollBarVisibility.Auto,
                                    FontFamily =
                                        new System.Windows.Media.FontFamily(
                                            "Consolas"),
                                    FontSize = 12,
                                    Padding = new Thickness(5)
                                };

                            GameImageTabControl.Items.Add(
                                new TabItem
                                {
                                    Header = "history",
                                    Content = txtBox
                                });
                        }


                        // --------------------------------------------------------
                        // command.dat
                        // --------------------------------------------------------

                        string c3 =
                            GetCachedDatContentWithParent(
                                commandPath,
                                lookupKey,
                                parentKey);

                        if (!string.IsNullOrEmpty(c3))
                        {
                            var txtBox =
                                new TextBox
                                {
                                    Text = c3,
                                    IsReadOnly = true,
                                    AcceptsReturn = true,
                                    TextWrapping =
                                        TextWrapping.Wrap,
                                    VerticalScrollBarVisibility =
                                        ScrollBarVisibility.Auto,
                                    FontFamily =
                                        new System.Windows.Media.FontFamily(
                                            "Consolas"),
                                    FontSize = 12,
                                    Padding = new Thickness(5)
                                };

                            GameImageTabControl.Items.Add(
                                new TabItem
                                {
                                    Header = "command",
                                    Content = txtBox
                                });
                        }
                    }


                    // ============================================================
                    // Softlist
                    // ============================================================

                    else if (isSoftlistPlatform)
                    {
                        string softlistPlatform =
                            selectedGame.SoftlistPlatform;

                        string softlistContent;

                        // --------------------------------------------------------
                        // history.xml
                        // --------------------------------------------------------

                        if (Path.GetExtension(historyPath)
                            .Equals(
                                ".xml",
                                StringComparison.OrdinalIgnoreCase))
                        {
                            softlistContent =
                                GetRawHistoryXmlSoftwareContent(
                                    historyPath,
                                    softlistPlatform,
                                    lookupKey);
                        }

                        // --------------------------------------------------------
                        // history.dat
                        // --------------------------------------------------------

                        else
                        {
                            softlistContent =
                                GetRawSoftlistDatContent(
                                    historyPath,
                                    lookupKey,
                                    softlistPlatform);
                        }

                        if (!string.IsNullOrEmpty(
                                softlistContent))
                        {
                            var txtBox =
                                new TextBox
                                {
                                    Text = softlistContent,
                                    IsReadOnly = true,
                                    AcceptsReturn = true,
                                    TextWrapping =
                                        TextWrapping.Wrap,
                                    VerticalScrollBarVisibility =
                                        ScrollBarVisibility.Auto,
                                    FontFamily =
                                        new System.Windows.Media.FontFamily(
                                            "Consolas"),
                                    FontSize = 12,
                                    Padding = new Thickness(5)
                                };

                            GameImageTabControl.Items.Add(
                                new TabItem
                                {
                                    Header = "history",
                                    Content = txtBox
                                });
                        }
                    }
                }
            }
            finally
            {
                _isUpdatingRightPanelPreview = false;
            }
        }
        private void TraditionalImageMenuEdit_Click(object sender, RoutedEventArgs e)
        {
            // =========================================================
            // 1. 取得目前真正選中的遊戲
            // =========================================================
            if (_selectedGame == null)
            {
                MessageBox.Show(
                    "請先選擇一款遊戲。",
                    "圖檔編輯",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }


            // =========================================================
            // 2. 取得右鍵點擊的圖片種類
            //
            // MenuItem
            //     ↓
            // ContextMenu
            //     ↓
            // Image(Tag = imgType)
            // =========================================================
            if (sender is not MenuItem menuItem ||
                menuItem.Parent is not ContextMenu contextMenu ||
                contextMenu.PlacementTarget is not System.Windows.Controls.Image image)
            {
                return;
            }

            string imageType =
                image.Tag?.ToString()?.Trim()
                ?? string.Empty;

            if (string.IsNullOrWhiteSpace(imageType))
                return;


            // =========================================================
            // 3. 找出實際圖片
            // =========================================================
            if (!TryGetTraditionalImagePath(
                    _selectedGame,
                    imageType,
                    out string imagePath,
                    out string folderPath))
            {
                MessageBox.Show(
                    $"目前遊戲【{_selectedGame.RomName}】的圖片種類【{imageType}】沒有找到實體圖片檔。\n\n" +
                    $"預期位置：\n{folderPath}",
                    "圖檔編輯",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }


            // =========================================================
            // 4. 取得圖檔編輯程式
            // =========================================================
            string editorPath =
                _imageEditorConfig?.EditorPath?.Trim()
                ?? string.Empty;

            if (string.IsNullOrWhiteSpace(editorPath))
            {
                MessageBox.Show(
                    "尚未設定圖檔編輯程式。\n\n" +
                    "請先至「系統與管理 → 圖檔編輯程式設定」進行設定。",
                    "圖檔編輯",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }

            if (!File.Exists(editorPath))
            {
                MessageBox.Show(
                    $"找不到設定的圖檔編輯程式：\n\n{editorPath}",
                    "圖檔編輯",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            // =========================================================
            // 5. 組合參數
            //
            // {image} → 實際圖片完整路徑
            // 沒有 {image} → 自動加在最後
            // =========================================================
            string arguments =
                _imageEditorConfig?.Arguments
                ?? string.Empty;

            string quotedImagePath =
                $"\"{imagePath}\"";

            if (arguments.Contains(
                "{image}",
                StringComparison.OrdinalIgnoreCase))
            {
                arguments =
                    arguments.Replace(
                        "{image}",
                        quotedImagePath,
                        StringComparison.OrdinalIgnoreCase);
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(arguments))
                    arguments += " ";

                arguments += quotedImagePath;
            }


            // =========================================================
            // 6. 啟動圖檔編輯程式
            // =========================================================
            // ⭐ 記錄編輯前的檔案狀態
            DateTime oldWriteTime =
                File.GetLastWriteTimeUtc(imagePath);

            long oldFileSize =
                new FileInfo(imagePath).Length;


            // ⭐ 啟動圖檔編輯程式
            Process.Start(
                new ProcessStartInfo
                {
                    FileName = editorPath,
                    Arguments = arguments,
                    UseShellExecute = true
                });


            // ⭐ 背景監控圖片是否被修改
            _ = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        await Task.Delay(1000);

                        if (!File.Exists(imagePath))
                            continue;

                        DateTime newWriteTime =
                            File.GetLastWriteTimeUtc(imagePath);

                        long newFileSize =
                            new FileInfo(imagePath).Length;

                        if (newWriteTime != oldWriteTime ||
                            newFileSize != oldFileSize)
                        {
                            break;
                        }
                    }

                    // 等待編輯器完成最後寫入
                    await Task.Delay(500);

                    await Dispatcher.InvokeAsync(() =>
                    {
                        // 確認使用者仍然是同一款遊戲
                        if (_selectedGame == null)
                        {
                            return;
                        }

                        // ⭐ 傳統模式只刷新右側圖片
                        UpdateRightPanelPreview();

                        // ⭐ 恢復原本正在看的圖片種類
                        if (GameImageTabControl != null)
                        {
                            var targetTab =
                                GameImageTabControl.Items
                                    .Cast<TabItem>()
                                    .FirstOrDefault(t =>
                                        string.Equals(
                                            t.Header?.ToString(),
                                            imageType,
                                            StringComparison.OrdinalIgnoreCase));

                            if (targetTab != null)
                            {
                                GameImageTabControl.SelectedItem =
                                    targetTab;
                            }
                        }

                        TxtStatus.Text =
                            $"🖼️【{_selectedGame.RomName}】的【{imageType}】圖片已更新。";
                    });
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(
                        $"[Traditional Image Refresh] {ex.Message}");
                }
            });
        }
        private void TraditionalImageMenuOpenFolder_Click(object sender, RoutedEventArgs e)
        {
            // =========================================================
            // 1. 取得目前真正選中的遊戲
            // =========================================================
            if (_selectedGame == null)
            {
                MessageBox.Show(
                    "請先選擇一款遊戲。",
                    "開啟圖片資料夾",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }


            // =========================================================
            // 2. 取得右鍵點擊的圖片種類
            // =========================================================
            if (sender is not MenuItem menuItem ||
                menuItem.Parent is not ContextMenu contextMenu ||
                contextMenu.PlacementTarget is not System.Windows.Controls.Image image)
            {
                return;
            }

            string imageType =
                image.Tag?.ToString()?.Trim()
                ?? string.Empty;

            if (string.IsNullOrWhiteSpace(imageType))
                return;


            // =========================================================
            // 3. 找實際圖片
            // =========================================================
            if (!TryGetTraditionalImagePath(
                    _selectedGame,
                    imageType,
                    out string imagePath,
                    out string folderPath))
            {
                // 找不到圖片，但資料夾存在
                if (Directory.Exists(folderPath))
                {
                    try
                    {
                        Process.Start(
                            new ProcessStartInfo
                            {
                                FileName = "explorer.exe",
                                Arguments = $"\"{folderPath}\"",
                                UseShellExecute = true
                            });

                        TxtStatus.Text =
                            $"📂 已開啟【{imageType}】圖片資料夾，但找不到目前遊戲的圖片。";
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(
                            $"無法開啟圖片資料夾：\n\n{ex.Message}",
                            "開啟圖片資料夾失敗",
                            MessageBoxButton.OK,
                            MessageBoxImage.Error);
                    }

                    return;
                }

                MessageBox.Show(
                    $"找不到圖片資料夾：\n\n{folderPath}",
                    "開啟圖片資料夾",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            // =========================================================
            // 4. 開啟 Explorer 並選取目前圖片
            // =========================================================
            // =========================================================
            // 開啟圖片資料夾，並直接選取指定圖片
            // 【傳統模式】
            // =========================================================
            try
            {
                string fullPath = Path.GetFullPath(imagePath);

                if (!File.Exists(fullPath))
                {
                    MessageBox.Show(
                        "指定的圖片檔案不存在。\n\n" + fullPath,
                        "開啟圖片資料夾",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);

                    return;
                }

                if (string.IsNullOrEmpty(folderPath))
                {
                    MessageBox.Show(
                        "無法取得圖片所在資料夾。",
                        "開啟圖片資料夾",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);

                    return;
                }

                // =====================================================
                // 1. 取得圖片完整路徑的 PIDL
                // =====================================================
                int hr = SHParseDisplayName(
                    fullPath,
                    IntPtr.Zero,
                    out IntPtr filePidl,
                    0,
                    out _);

                if (hr != 0 || filePidl == IntPtr.Zero)
                {
                    MessageBox.Show(
                        "無法解析圖片檔案路徑。\n\n" + fullPath,
                        "開啟圖片資料夾",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);

                    return;
                }

                try
                {
                    // =================================================
                    // 2. 從完整 PIDL 取得：
                    //
                    //    Parent Folder
                    //    Child Item
                    // =================================================
                    Guid iidShellFolder =
                        new Guid("000214E6-0000-0000-C000-000000000046");

                    hr = SHBindToParent(
                        filePidl,
                        ref iidShellFolder,
                        out IntPtr shellFolder,
                        out IntPtr childPidl);

                    if (hr != 0 ||
                        shellFolder == IntPtr.Zero ||
                        childPidl == IntPtr.Zero)
                    {
                        MessageBox.Show(
                            "無法取得圖片所在資料夾資訊。",
                            "開啟圖片資料夾",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);

                        return;
                    }

                    try
                    {
                        // =================================================
                        // 3. 取得圖片所在資料夾的 PIDL
                        // =================================================
                        hr = SHParseDisplayName(
                            folderPath,
                            IntPtr.Zero,
                            out IntPtr folderPidl,
                            0,
                            out _);

                        if (hr != 0 || folderPidl == IntPtr.Zero)
                        {
                            MessageBox.Show(
                                "無法解析圖片所在資料夾。\n\n" + folderPath,
                                "開啟圖片資料夾",
                                MessageBoxButton.OK,
                                MessageBoxImage.Warning);

                            return;
                        }

                        try
                        {
                            // =================================================
                            // 4. 直接開啟資料夾並選取圖片
                            // =================================================
                            IntPtr[] items =
                            {
                    childPidl
                };

                            hr = SHOpenFolderAndSelectItems(
                                folderPidl,
                                1,
                                items,
                                0);

                            if (hr != 0)
                            {
                                throw new Win32Exception(hr);
                            }
                        }
                        finally
                        {
                            Marshal.FreeCoTaskMem(folderPidl);
                        }
                    }
                    finally
                    {
                        Marshal.Release(shellFolder);
                    }
                }
                finally
                {
                    Marshal.FreeCoTaskMem(filePidl);
                }
                TxtStatus.Text =
                    $"📂 已開啟【{imageType}】圖片資料夾，並選取【{Path.GetFileName(imagePath)}】。";
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"無法開啟圖片資料夾：\n\n{ex.Message}",
                    "開啟圖片資料夾失敗",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }
        private bool TryGetTraditionalImagePath(GameRom selectedRom, string imageType, out string imagePath, out string folderPath)
        {
            imagePath = string.Empty;
            folderPath = string.Empty;


            // =========================================================
            // 1. 平台
            // =========================================================
            string currentPlatformName =
                selectedRom.Platform ?? string.Empty;

            if (string.IsNullOrWhiteSpace(currentPlatformName))
                return false;


            // =========================================================
            // 2. 載入平台圖片設定
            // =========================================================
            var platImageCfg =
                LoadSinglePlatformConfig(currentPlatformName);


            // Softlist 使用母平台設定
            if (platImageCfg == null &&
                currentPlatformName.EndsWith(
                    "-SL",
                    StringComparison.OrdinalIgnoreCase))
            {
                string cleanName =
                    currentPlatformName.Substring(
                        0,
                        currentPlatformName.Length - 3);

                platImageCfg =
                    LoadSinglePlatformConfig(cleanName);
            }


            if (platImageCfg == null ||
                platImageCfg.TypeDetails == null)
            {
                return false;
            }


            // =========================================================
            // 3. 找圖片種類設定
            // =========================================================
            var targetPair =
                platImageCfg.TypeDetails
                    .FirstOrDefault(t =>
                        string.Equals(
                            t.Key,
                            imageType,
                            StringComparison.OrdinalIgnoreCase)
                        ||
                        string.Equals(
                            t.Value?
                                .GetType()
                                .GetProperty("TypeName")?
                                .GetValue(t.Value)?
                                .ToString(),
                            imageType,
                            StringComparison.OrdinalIgnoreCase));


            var targetDetail =
                targetPair.Value;

            if (targetDetail == null)
                return false;


            // =========================================================
            // 4. 取得圖片資料夾
            // =========================================================
            folderPath =
                targetDetail.GetType()
                    .GetProperty("FolderPath")?
                    .GetValue(targetDetail)?
                    .ToString()
                    ?? string.Empty;


            if (string.IsNullOrWhiteSpace(folderPath))
                return false;


            // =========================================================
            // 5. 決定圖片檔名
            // =========================================================
            string romFileNameWithoutExt;

            bool isArcadePlatform =
                currentPlatformName.Equals(
                    "Arcade",
                    StringComparison.OrdinalIgnoreCase)
                ||
                currentPlatformName.Contains(
                    "Arcade",
                    StringComparison.OrdinalIgnoreCase);


            if (isArcadePlatform &&
                !string.IsNullOrEmpty(selectedRom.MameName))
            {
                romFileNameWithoutExt =
                    selectedRom.MameName;
            }
            else
            {
                romFileNameWithoutExt =
                    !string.IsNullOrEmpty(selectedRom.RomFileName)
                        ? selectedRom.RomFileName
                        : Path.GetFileNameWithoutExtension(
                            selectedRom.RomPath);
            }


            // =========================================================
            // 6. 搜尋實際圖片
            // =========================================================
            if (!Directory.Exists(folderPath))
                return false;


            string[] extensions =
            {
        ".png",
        ".jpg",
        ".jpeg",
        ".bmp",
        ".gif"
    };


            foreach (string ext in extensions)
            {
                string candidate =
                    Path.Combine(
                        folderPath,
                        romFileNameWithoutExt + ext);

                if (File.Exists(candidate))
                {
                    imagePath = candidate;
                    return true;
                }
            }


            return false;
        }
        // 🌟【請依您的現代模式介面實作此函式】：
        private void UpdateModernCardPreview()
        {
            // 1. 取得現代模式下 ListBox 當前選中的遊戲物件
            var selectedGame = RomCardListBox?.SelectedItem as GameRom;
            if (selectedGame == null) return;

            // 2. 取得目前選中的平台名稱
            string currentPlatformName = selectedGame.Platform ?? string.Empty;
            if (string.IsNullOrEmpty(currentPlatformName)) return;

            // 3. 載入該平台的圖片設定組態
            var platImageCfg = LoadSinglePlatformConfig(currentPlatformName);
            if (platImageCfg == null && currentPlatformName.EndsWith("-SL", StringComparison.OrdinalIgnoreCase))
            {
                string cleanName = currentPlatformName.Substring(0, currentPlatformName.Length - 3);
                platImageCfg = LoadSinglePlatformConfig(cleanName);
            }

            if (platImageCfg == null || platImageCfg.TypeDetails == null) return;

            // 4. 取得目前下拉選單（CmbCardImageType）所選取的圖片種類標頭
            string selectedImageType = "title"; // 預設值
            if (CmbCardImageType?.SelectedItem is ComboBoxItem selectedComboItem)
            {
                string contentStr = selectedComboItem.Content?.ToString() ?? string.Empty;
                if (contentStr.Contains("("))
                {
                    int startIdx = contentStr.IndexOf('(') + 1;
                    int endIdx = contentStr.IndexOf(')');
                    if (endIdx > startIdx)
                    {
                        selectedImageType = contentStr.Substring(startIdx, endIdx - startIdx).Trim();
                    }
                }
                else
                {
                    selectedImageType = contentStr.Trim();
                }
            }

            // 5. 決定檔名對應 (支援 Arcade 平台 MameName 優先)
            string romFileNameWithoutExt = string.Empty;
            bool isArcadePlatform = currentPlatformName.Equals("Arcade", StringComparison.OrdinalIgnoreCase) || currentPlatformName.Contains("Arcade");

            if (isArcadePlatform && !string.IsNullOrEmpty(selectedGame.MameName))
            {
                romFileNameWithoutExt = selectedGame.MameName;
            }
            else
            {
                romFileNameWithoutExt = !string.IsNullOrEmpty(selectedGame.RomFileName)
                    ? selectedGame.RomFileName
                    : Path.GetFileNameWithoutExtension(selectedGame.RomPath);
            }

            // 6. 尋找對應圖片並動態指派給選中遊戲的封面屬性，強迫卡片牆刷新
            string finalImagePath = "pack://application:,,,/UI/images/No_Photo_Available.png"; // 預設圖

            // 比對 TypeDetails (KeyValuePair) 尋找對應的圖片設定細節
            var targetPair = platImageCfg.TypeDetails
                .FirstOrDefault(t => string.Equals(t.Key, selectedImageType, StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(t.Value?.GetType().GetProperty("TypeName")?.GetValue(t.Value)?.ToString(), selectedImageType, StringComparison.OrdinalIgnoreCase));

            var targetDetail = targetPair.Value;
            if (targetDetail != null)
            {
                // 透過反射取得 FolderPath 或 ZipPath
                var typeObjType = targetDetail.GetType();
                string folderPath = typeObjType.GetProperty("FolderPath")?.GetValue(targetDetail)?.ToString() ?? string.Empty;
                string zipPath = typeObjType.GetProperty("ZipPath")?.GetValue(targetDetail)?.ToString() ?? string.Empty;

                // 檢查資料夾路徑
                if (!string.IsNullOrEmpty(folderPath) && Directory.Exists(folderPath))
                {
                    string candidate = Path.Combine(folderPath, romFileNameWithoutExt + ".png");
                    if (File.Exists(candidate))
                    {
                        finalImagePath = candidate;
                    }
                    else
                    {
                        // 嘗試常見的副檔名
                        foreach (var ext in new[] { ".jpg", ".jpeg", ".bmp", ".gif" })
                        {
                            string alt = Path.Combine(folderPath, romFileNameWithoutExt + ext);
                            if (File.Exists(alt))
                            {
                                finalImagePath = alt;
                                break;
                            }
                        }
                    }
                }
                // 檢查 Zip 壓縮檔路徑
                else if (!string.IsNullOrEmpty(zipPath) && File.Exists(zipPath))
                {
                    finalImagePath = zipPath;
                }
            }

            // 更新遊戲物件的封面路徑屬性
            selectedGame.CoverImagePath = finalImagePath;

            // 強制刷新 ListBox 介面
            RomCardListBox?.Items.Refresh();
        }
        private PlatformImageConfig? LoadSinglePlatformConfig(string platformName)
        {
            if (string.IsNullOrEmpty(platformName)) return null;
            string configFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "platform_image_configs.json");
            try
            {
                if (File.Exists(configFilePath))
                {
                    string json = File.ReadAllText(configFilePath);
                    var list = System.Text.Json.JsonSerializer.Deserialize<List<PlatformImageConfig>>(json);
                    return list?.FirstOrDefault(c => c.PlatformName.Equals(platformName, StringComparison.OrdinalIgnoreCase));
                }
            }
            catch { }
            return null;
        }
        // 🎯 1. 當使用者手動調整 DataGrid 欄位寬度時觸發
        // 🎯 1. 在視窗載入 (Window_Loaded) 時呼叫這個方法
        // 🎯 1. 初始化與監聽欄位寬度改變
        private void InitColumnWidthTracking()
        {
            foreach (var column in RomDataGrid.Columns)
            {
                if (column.Header != null)
                {
                    string headerName = column.Header.ToString()!;

                    // A. 先還原上次的寬度
                    double savedWidth = LoadColumnWidthFromConfig(headerName);
                    if (savedWidth > 20)
                    {
                        column.Width = new DataGridLength(savedWidth);
                    }

                    // B. 透過監聽欄位實際寬度 (ActualWidth) 的變更來達成滑鼠拖曳即時儲存
                    DependencyPropertyDescriptor
                        .FromProperty(DataGridColumn.ActualWidthProperty, typeof(DataGridColumn))
                        .AddValueChanged(column, (s, e) =>
                        {
                            if (column.Header != null && column.ActualWidth > 20)
                            {
                                SaveColumnWidthToConfig(column.Header.ToString()!, column.ActualWidth);
                            }
                        });
                }
            }
        }
        // 🎯 2. 檔案路徑與讀寫邏輯
        private static string ColumnConfigFilePath => System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "column_widths.json");

        private void SaveColumnWidthToConfig(string columnName, double width)
        {
            try
            {
                Dictionary<string, double> widthsDict = new Dictionary<string, double>();
                if (File.Exists(ColumnConfigFilePath))
                {
                    string json = File.ReadAllText(ColumnConfigFilePath);
                    widthsDict = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, double>>(json) ?? new Dictionary<string, double>();
                }

                widthsDict[columnName] = width;
                string newJson = System.Text.Json.JsonSerializer.Serialize(widthsDict, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(ColumnConfigFilePath, newJson);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"❌ 儲存欄位寬度失敗: {ex.Message}");
            }
        }

        private double LoadColumnWidthFromConfig(string columnName)
        {
            try
            {
                if (File.Exists(ColumnConfigFilePath))
                {
                    string json = File.ReadAllText(ColumnConfigFilePath);
                    var widthsDict = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, double>>(json);
                    if (widthsDict != null && widthsDict.ContainsKey(columnName))
                    {
                        return widthsDict[columnName];
                    }
                }
            }
            catch { }
            return -1;
        }

        // 🎯 2. 在視窗載入 (Window_Loaded) 時呼叫此方法以還原寬度
        public async Task RebootMainWindow()
        {
            if (_isSavingToDisk) return;

            try
            {
                // =========================================================
                // ⭐ F5 / Reboot 前，先抓取目前 UI 真正狀態
                // =========================================================
                CaptureCurrentLastSelectedState();

                // =========================================================
                // 1. 精準抓取目前視窗的真實坐標與大小
                // =========================================================
                double currentLeft = this.Left;
                double currentTop = this.Top;
                WindowState currentState = this.WindowState;

                double fullScreenWidth = this.Width;
                double fullScreenHeight = this.Height;

                if (currentState == WindowState.Maximized)
                {
                    var interopHelper =
                        new System.Windows.Interop.WindowInteropHelper(this);

                    var screen =
                        System.Windows.Forms.Screen.FromHandle(interopHelper.Handle);

                    if (screen != null)
                    {
                        double resizeBorderX =
                            SystemParameters.ResizeFrameVerticalBorderWidth;

                        double resizeBorderY =
                            SystemParameters.ResizeFrameHorizontalBorderHeight;

                        // =========================================================
                        // ⭐ Normal Window 模擬全螢幕
                        //
                        // WPF Normal Window 還存在：
                        //   左右 Resize Border
                        //   上方 Resize Border
                        //   Title Bar / Caption
                        //
                        // 因此需要把這些 Non-Client Area 補回來。
                        // =========================================================

                        currentLeft =
                            screen.Bounds.Left - resizeBorderX - 3;

                        currentTop =
                            screen.Bounds.Top - resizeBorderY;

                        fullScreenWidth =
                            screen.Bounds.Width + resizeBorderX * 2 + 6;

                        fullScreenHeight =
                            screen.Bounds.Height
                            + resizeBorderY * 2;
                    }
                    else
                    {
                        currentLeft = this.RestoreBounds.Left;
                        currentTop = this.RestoreBounds.Top;
                    }
                }

                double currentWidth =
                    currentState == WindowState.Maximized
                        ? this.RestoreBounds.Width
                        : this.Width;

                double currentHeight =
                    currentState == WindowState.Maximized
                        ? this.RestoreBounds.Height
                        : this.Height;

                // =========================================================
                // 2. 儲存目前視窗設定
                // =========================================================
                var settings = new WindowSettings
                {
                    Width = currentWidth,
                    Height = currentHeight,
                    Left = currentLeft,
                    Top = currentTop,
                    State = currentState
                };

                await _writeLock.WaitAsync();

                try
                {
                    string settingsPath = GetWindowSettingsPath();

                    string windowJson =
                        System.Text.Json.JsonSerializer.Serialize(
                            settings,
                            new System.Text.Json.JsonSerializerOptions
                            {
                                WriteIndented = true
                            });

                    await File.WriteAllTextAsync(
                        settingsPath,
                        windowJson);
                }
                finally
                {
                    _writeLock.Release();
                }

                _isRebootingByF5 = true;

                // =========================================================
                // 3. 記錄目前平台
                // =========================================================
                string currentTag = "ALL_GAMES";

                if (PlatformTreeView.SelectedItem is TreeViewItem selectedNode &&
                    selectedNode.Tag != null)
                {
                    currentTag = selectedNode.Tag.ToString()!;
                }

                // =========================================================
                // ⭐ 4. 一般視窗模式
                //
                // 完全維持原本流程。
                // =========================================================
                if (currentState != WindowState.Maximized)
                {
                    this.Hide();

                    MainWindow freshWindow = new MainWindow(
                        currentTag,
                        currentLeft,
                        currentTop,
                        currentWidth,
                        currentHeight,
                        currentState,
                        true);

                    Application.Current.MainWindow = freshWindow;

                    freshWindow.Show();
                    freshWindow.Activate();

                    this.Close();

                    // 不在 Show() 後立即解除 F5 gate。
                    // 等目前 Dispatcher 的輸入佇列消化完，再允許下一個真正新的 F5。
                    ReleaseF5RebootGateAfterInputDrain(freshWindow.Dispatcher);

                    return;
                }

                // =========================================================
                // ⭐ 5. 全螢幕模式
                //
                // 舊視窗不能 Hide。
                //
                // 新視窗建立後先完全透明，
                // 所以即使 WPF / DWM 在 Show() 時產生黑色區域，
                // 使用者也完全看不到。
                // =========================================================

                MainWindow freshFullScreenWindow = new MainWindow(
                    currentTag,
                    currentLeft,
                    currentTop,
                    fullScreenWidth,
                    fullScreenHeight,
                    WindowState.Normal,
                    true);

                // =========================================================
                // ⭐ 關鍵 1：
                // 新視窗從一開始就不可見
                // =========================================================
                //freshFullScreenWindow.Opacity = 0.0;

                // =========================================================
                // ⭐ 關鍵 2：
                // Show() 前就指定最大化
                //
                // 不要等 Loaded 才設定 WindowState。
                // =========================================================
                freshFullScreenWindow.WindowState =
                    WindowState.Maximized;

                // =========================================================
                // ⭐ 關鍵 3：
                // 等新視窗完成 Loaded + Render 後才交換畫面
                // =========================================================
                freshFullScreenWindow.Loaded += (s, args) =>
                {
                    freshFullScreenWindow.Dispatcher.BeginInvoke(
                        new Action(() =>
                        {
                            // 再次確認最大化狀態
                            freshFullScreenWindow.WindowState =
                                WindowState.Maximized;

                            // -------------------------------------------------
                            // 再等一次 Render
                            //
                            // 確保：
                            //   Layout
                            //   Card/Grid
                            //   Image
                            //   TreeView
                            //   ToolBar
                            // 等初始化完成。
                            // -------------------------------------------------
                            freshFullScreenWindow.Dispatcher.BeginInvoke(
                                new Action(() =>
                                {
                                    // =================================================
                                    // ⭐ 新視窗已經準備完成
                                    //
                                    // 現在才讓它真正出現在使用者眼前。
                                    // =================================================

                                    Application.Current.MainWindow =
                                        freshFullScreenWindow;

                                    // 先恢復可見
                                    freshFullScreenWindow.Opacity = 1.0;

                                    // 取得焦點
                                    freshFullScreenWindow.Activate();

                                    // =================================================
                                    // ⭐ 新視窗已經接手畫面
                                    //
                                    // 現在才處理舊視窗。
                                    // =================================================
                                    this.Hide();

                                    this.Close();

                                    // 新全螢幕視窗已經完成交接。
                                    // 不立即解除 gate；先讓目前排隊的 F5 輸入消化完，
                                    // 再允許真正新的 F5，避免一次連按造成第二次 Reboot。
                                    ReleaseF5RebootGateAfterInputDrain(
                                        freshFullScreenWindow.Dispatcher);

                                }),
                                System.Windows.Threading.DispatcherPriority.Render);

                        }),
                        System.Windows.Threading.DispatcherPriority.Loaded);
                };

                // =========================================================
                // ⭐ 6. 顯示新視窗
                //
                // 注意：
                // 此時 Opacity = 0
                //
                // 因此使用者仍然看到的是舊的全螢幕畫面。
                // =========================================================
                freshFullScreenWindow.Show();
            }
            catch (Exception ex)
            {
                // 重啟失敗時，解除 F5 閘門，讓使用者仍可再次嘗試。
                _isRebootingByF5 = false;
                Interlocked.Exchange(ref _f5RebootInProgress, 0);
                if (Volatile.Read(ref _f5KeyDown) == 0)
                    Interlocked.Exchange(ref _suppressF5UntilKeyUp, 0);

                MessageBox.Show(
                    $"重載失敗: {ex.Message}",
                    "錯誤",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }
        private void CaptureCurrentLastSelectedState()
        {
            GameRom? selectedRom = null;

            // =========================================================
            // 1. 取得目前真正選中的遊戲
            // =========================================================

            if (_isModernCardView)
            {
                selectedRom = RomCardListBox?.SelectedItem as GameRom;
            }
            else
            {
                selectedRom = RomDataGrid?.SelectedItem as GameRom;
            }

            // 一般平台手動建立的 Group Parent 可能沒有 RomPath / MameName。
            // 只要有 GroupId，就仍然可以完整記錄 F5 / Reboot 的選取狀態。
            if (selectedRom == null ||
                (string.IsNullOrWhiteSpace(selectedRom.RomPath) &&
                 string.IsNullOrWhiteSpace(selectedRom.MameName) &&
                 string.IsNullOrWhiteSpace(selectedRom.GroupId)))
            {
                return;
            }


            // =========================================================
            // 2. 取得目前平台 Tag
            // =========================================================

            string currentTag = "ALL_GAMES";

            if (PlatformTreeView.SelectedItem is TreeViewItem selectedNode &&
                selectedNode.Tag != null)
            {
                currentTag = selectedNode.Tag.ToString()!;
            }


            // =========================================================
            // 3. 取得 MameName
            // =========================================================

            string mameNameLine =
                !string.IsNullOrEmpty(selectedRom.MameName)
                    ? selectedRom.MameName
                    : string.Empty;


            // =========================================================
            // 4. 取得目前模式
            // =========================================================

            string currentMode =
                _isModernCardView
                    ? "Modern"
                    : "Traditional";


            // =========================================================
            // 5. ⭐ 取得真正目前使用中的圖片種類
            // =========================================================

            string currentImageType = "Title";

            if (_isModernCardView)
            {
                // Modern：從 ComboBox 取得
                if (CmbCardImageType?.SelectedItem is ComboBoxItem cardItem)
                {
                    string content =
                        cardItem.Content?.ToString() ?? string.Empty;

                    if (content.Contains("("))
                    {
                        int start = content.IndexOf('(') + 1;
                        int end = content.IndexOf(')');

                        if (end > start)
                        {
                            currentImageType =
                                content.Substring(
                                    start,
                                    end - start).Trim();
                        }
                    }
                    else if (!string.IsNullOrWhiteSpace(content))
                    {
                        currentImageType = content.Trim();
                    }
                }
            }
            else
            {
                // Traditional：從右側目前選中的 Tab 取得
                if (GameImageTabControl?.SelectedItem is TabItem tab &&
                    tab.Header != null)
                {
                    string header =
                        tab.Header.ToString()?.Trim() ?? string.Empty;

                    if (!string.IsNullOrWhiteSpace(header))
                    {
                        currentImageType = header;
                    }
                }
            }


            // =========================================================
            // 6. 同步全域圖片狀態
            // =========================================================

            _lastSelectedImageType = currentImageType;


            // =========================================================
            // 7. ⭐ 建立最新的 last_selected_rom 狀態
            // =========================================================

            _pendingLastSelectedContent =
                $"{selectedRom.RomPath}\n" +
                $"{currentTag}\n" +
                $"{mameNameLine}\n" +
                $"{currentMode}\n" +
                $"{currentImageType}\n" +
                $"{(selectedRom.IsGroupChild ? "Child" : selectedRom.IsGroupParent ? "Parent" : "Normal")}\n" +
                $"{NormalizeSortPropertyName(_activeSortPropertyName)}|{(_activeSortDirection == System.ComponentModel.ListSortDirection.Descending ? "Desc" : "Asc")}\n" +
                $"{selectedRom.GroupId ?? string.Empty}\n" +
                $"{selectedRom.Platform ?? string.Empty}";
        }
        private async void BtnBackupManager_Click(object sender, RoutedEventArgs e)
        {
            // 🎯【關鍵防線】：備份前必須先將記憶體中未寫入的變更強制刷回硬碟！
            if (_isDataDirty)
            {
                TxtStatus.Text = "💾 正在進行備份前的資料同步寫入...";
                await FlushRomCacheToDiskRealAsync();
            }
            // 2. 🎯【新增】：在關閉程式前夕，將最後選中的遊戲記錄寫入檔案
            if (!string.IsNullOrEmpty(_pendingLastSelectedContent))
            {
                try
                {
                    string cacheDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats");
                    if (!Directory.Exists(cacheDir)) Directory.CreateDirectory(cacheDir);

                    string lastRomFile = Path.Combine(cacheDir, "last_selected_rom.txt");
                    File.WriteAllText(lastRomFile, _pendingLastSelectedContent);
                }
                catch { }
            }
            var backupWin = new BackupManagerWindow(this);
            backupWin.Owner = this;
            backupWin.ShowDialog();
        }
        private void MenuAbout_Click(object sender, RoutedEventArgs e)
        {
            var aboutWin = new AboutWindow();
            aboutWin.Owner = this;
            aboutWin.ShowDialog();
        }

        private void MenuShortcutHelp_Click(object sender, RoutedEventArgs e)
        {
            var helpWindow = new Window
            {
                Title = "快速功能鍵說明",
                Owner = this,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Width = 620,
                Height = 650,
                MinWidth = 520,
                MinHeight = 520,
                ResizeMode = ResizeMode.CanResize,
                ShowInTaskbar = false
            };

            var root = new Grid
            {
                Margin = new Thickness(24)
            };

            root.RowDefinitions.Add(new RowDefinition
            {
                Height = GridLength.Auto
            });
            root.RowDefinitions.Add(new RowDefinition
            {
                Height = new GridLength(1, GridUnitType.Star)
            });
            root.RowDefinitions.Add(new RowDefinition
            {
                Height = GridLength.Auto
            });

            var title = new TextBlock
            {
                Text = "⌨️ 快速功能鍵說明",
                FontSize = 22,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 16)
            };
            Grid.SetRow(title, 0);
            root.Children.Add(title);

            var shortcutPanel = new StackPanel();

            var shortcuts = new (string Key, string Description)[]
            {
                ("F1", "快速功能鍵說明"),
                ("F2", "變更搜尋模式（直接循環切換，不開啟下拉選單）"),
                ("F3", "全選搜尋欄位內容"),
                ("F4", "清除搜尋"),
                ("F5", "重啟 GPC"),
                ("F6", "切換顯示模式（傳統模式／卡片模式）"),
                ("F7", "傳統模式：切換資料編輯模式；卡片模式：切換卡片圖片種類"),
                ("F8", "傳統模式：放棄目前的資料修改；卡片模式：切換排序"),
                ("F9", "清空目前平台的遊戲列表"),
                ("F10", "掃描 ROM"),
                ("F11", "展開所有群組"),
                ("F12", "收合所有群組")
            };

            foreach (var item in shortcuts)
            {
                var row = new Grid
                {
                    Margin = new Thickness(0, 0, 0, 8)
                };

                row.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = new GridLength(70)
                });
                row.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = new GridLength(1, GridUnitType.Star)
                });

                var keyBlock = new Border
                {
                    Width = 58,
                    Padding = new Thickness(6, 4, 6, 4),
                    Margin = new Thickness(0, 0, 12, 0),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(235, 235, 235)),
                    BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(190, 190, 190)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4)
                };

                var keyText = new TextBlock
                {
                    Text = item.Key,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextAlignment = TextAlignment.Center
                };

                keyBlock.Child = keyText;
                Grid.SetColumn(keyBlock, 0);
                row.Children.Add(keyBlock);

                var desc = new TextBlock
                {
                    Text = item.Description,
                    FontSize = 15,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap
                };
                Grid.SetColumn(desc, 1);
                row.Children.Add(desc);

                shortcutPanel.Children.Add(row);
            }

            var scrollViewer = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = shortcutPanel
            };
            Grid.SetRow(scrollViewer, 1);
            root.Children.Add(scrollViewer);

            var closeButton = new Button
            {
                Content = "關閉",
                Width = 90,
                Height = 32,
                Margin = new Thickness(0, 16, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                IsDefault = true
            };
            closeButton.Click += (_, __) => helpWindow.Close();

            Grid.SetRow(closeButton, 2);
            root.Children.Add(closeButton);

            helpWindow.Content = root;
            helpWindow.ShowDialog();
        }

        private void MenuGitHub_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // 使用系統預設瀏覽器開啟指定的 GitHub 網址
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "https://github.com/marty6443-pixel/QuickPlayCSharp",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"無法開啟網頁: {ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        // 點擊選單開啟設定視窗
        private void BtnMameTextSettings_Click(object sender, RoutedEventArgs e)
        {
            var config = LoadMameTextConfig();
            var win = new MameTextSettingsWindow(config.MameInfoPath, config.HistoryPath, config.CommandPath, config.MessInfoPath);
            win.Owner = this;

            if (win.ShowDialog() == true)
            {
                config.MameInfoPath = win.MameInfoPath;
                config.HistoryPath = win.HistoryPath;
                config.CommandPath = win.CommandPath;
                config.MessInfoPath = win.MessInfoPath;

                SaveMameTextConfig(config);
                TxtStatus.Text = "✅ MAME 與 Softlist 說明檔路徑設定已成功儲存！";

                // 如果目前右側正選中遊戲，即時重新整理右側預覽面板
                UpdateRightPanelPreview();
            }
        }

        private MameTextConfig LoadMameTextConfig()
        {
            try
            {
                if (File.Exists(_mameTextConfigPath))
                {
                    string json = File.ReadAllText(_mameTextConfigPath);
                    return System.Text.Json.JsonSerializer.Deserialize<MameTextConfig>(json) ?? new MameTextConfig();
                }
            }
            catch { }
            return new MameTextConfig();
        }

        private void SaveMameTextConfig(MameTextConfig config)
        {
            try
            {
                string dir = Path.GetDirectoryName(_mameTextConfigPath)!;
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string json = System.Text.Json.JsonSerializer.Serialize(config, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_mameTextConfigPath, json);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"儲存設定失敗: {ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        private async void BtnGameNameSettings_Click(
            object sender,
            RoutedEventArgs e)
        {
            var settingsWindow =
                new QuickPlayCSharp.UI.GameNameSettingsWindow();

            settingsWindow.Owner = this;

            // =========================================================
            // 1. 記錄修改前設定
            // =========================================================

            string oldRenameAction =
                _cachedGameAISettings?.RenameAction ?? string.Empty;

            string oldTargetLang =
                _cachedGameAISettings?.TargetLanguage ?? string.Empty;


            // =========================================================
            // 2. 開啟設定視窗
            // =========================================================

            if (settingsWindow.ShowDialog() != true)
                return;


            // =========================================================
            // 3. 重新載入最新設定
            // =========================================================

            LoadCachedGameAISettings();

            if (_cachedGameAISettings == null)
                return;


            string newRenameAction =
                _cachedGameAISettings.RenameAction;

            string newTargetLang =
                _cachedGameAISettings.TargetLanguage;


            // =========================================================
            // 4. 設定沒有改變 → 不需要刷新
            // =========================================================

            if (oldRenameAction == newRenameAction &&
                oldTargetLang == newTargetLang)
            {
                TxtStatus.Text =
                    "✅ 遊戲名稱管理設定未發生變更。";

                return;
            }


            TxtStatus.Text =
                "🔄 偵測到遊戲名稱管理設定已變更，正在即時重整顯示命名...";


            // =========================================================
            // 5. 在記憶體中套用名稱互換
            // =========================================================

            foreach (var rom in _allScannedRoms)
            {
                // ⭐ 名稱互換條件：
                //
                // Language 有值：
                //     Language != TargetLanguage → 交換
                //
                // Language 空白：
                //     只要有 AlternativeName → 交換
                //
                // 因此 Softlist 不需要人工補 Language。
                bool hasLangDiff =
                    !string.IsNullOrWhiteSpace(rom.AlternativeName) &&
                    (
                        string.IsNullOrWhiteSpace(rom.Language) ||
                        !string.Equals(
                            rom.Language,
                            newTargetLang,
                            StringComparison.OrdinalIgnoreCase)
                    );

                if (newRenameAction == "ChangeToLangName" &&
                    hasLangDiff)
                {
                    // 如果要求互換且符合條件，
                    // 但目前還沒換過 → 互換
                    if (!rom.IsNameExchanged)
                    {
                        string temp =
                            rom.RomName ?? string.Empty;

                        rom.RomName =
                            rom.AlternativeName;

                        rom.AlternativeName =
                            temp;

                        rom.IsNameExchanged = true;
                    }
                }
                else
                {
                    // 如果改回維持原名，
                    // 但之前被互換過 → 換回來
                    if (rom.IsNameExchanged)
                    {
                        string temp =
                            rom.RomName ?? string.Empty;

                        rom.RomName =
                            rom.AlternativeName;

                        rom.AlternativeName =
                            temp;

                        rom.IsNameExchanged = false;
                    }
                }
            }


            // =========================================================
            // 6. ⭐ 關鍵：
            //    名稱改變後，立即同步重新建立 SortWeight
            //
            //    這就是以前必須 Reboot 的真正原因。
            // =========================================================

            RebuildSortWeightsAfterNameChange();


            // =========================================================
            // 7. 群組索引保持同步
            // =========================================================

            BuildGroupIndex();


            // =========================================================
            // 8. ⭐ 不再 Reboot
            //
            //    使用目前已經驗證成功的 Refresh 管線。
            //    它會依目前：
            //      - 平台
            //      - 搜尋狀態
            //      - 群組狀態
            //      - 排序
            //      - 傳統 / 卡片模式
            //
            //    重新建立畫面。
            // =========================================================

            RefreshListKeepSearchMode();


            // =========================================================
            // 9. 狀態訊息
            // =========================================================

            TxtStatus.Text =
                "✅ 遊戲名稱管理設定已更新並即時刷新畫面！";
        }
        private void RebuildSortWeightsAfterNameChange()
        {
            // ⭐ 名稱變更後，所有 SortWeight 統一依照：
            //    普通 / Parent = RomName + Platform
            //    Child       = ParentName + Platform + RomName
            RebuildAllSortWeights();
        }

        // =========================================================
        // ⭐ 編輯模式 Commit 專用：立即套用名稱互換設定
        //
        // 與 Window_Loaded / 掃描後使用相同規則，
        // 但不必等待 F5 / 重啟。
        // =========================================================
        private void ApplyNameExchangeSettingNow()
        {
            string targetNameLang =
                _cachedGameAISettings?.TargetLanguage ?? string.Empty;

            bool shouldExchange =
                _cachedGameAISettings != null &&
                _cachedGameAISettings.RenameAction == "ChangeToLangName";

            int exchangedCount = 0;

            foreach (var rom in _allScannedRoms)
            {
                bool hasLangDiff =
                    !string.IsNullOrWhiteSpace(rom.AlternativeName) &&
                    (
                        string.IsNullOrWhiteSpace(rom.Language) ||
                        !string.Equals(
                            rom.Language,
                            targetNameLang,
                            StringComparison.OrdinalIgnoreCase)
                    );

                if (shouldExchange && hasLangDiff)
                {
                    if (!rom.IsNameExchanged)
                    {
                        string temp = rom.RomName ?? string.Empty;
                        rom.RomName = rom.AlternativeName;
                        rom.AlternativeName = temp;
                        rom.IsNameExchanged = true;
                        exchangedCount++;
                    }
                }
                else if (!shouldExchange && rom.IsNameExchanged)
                {
                    string temp = rom.RomName ?? string.Empty;
                    rom.RomName = rom.AlternativeName;
                    rom.AlternativeName = temp;
                    rom.IsNameExchanged = false;
                    exchangedCount++;
                }
            }

            Debug.WriteLine(
                $"[NameExchange][Commit] Applied={exchangedCount}, ShouldExchange={shouldExchange}, TargetLanguage={targetNameLang}");
        }
        // =========================================================
        // ⭐ AI 名稱同步：一定要以「同一物件 / 群組角色」辨識 ROM。
        //
        // Group Parent 與其 Anchor Child 可能共用 RomPath、RomFileName、
        // 甚至 MameName。只用 RomPath FirstOrDefault() 會先找到 Child，
        // 導致「替 Parent 查譯名，Child 也被改名」。
        // =========================================================
        private GameRom? FindSameRomInAllScannedRoms(GameRom source)
        {
            if (_allScannedRoms == null || _allScannedRoms.Count == 0)
                return null;

            // 最可靠：目前 DataGrid 與全域清單通常持有同一個 GameRom 物件。
            var sameReference = _allScannedRoms.FirstOrDefault(r => ReferenceEquals(r, source));
            if (sameReference != null)
                return sameReference;

            // 若未共用 reference，至少必須把 Platform + GroupId + Parent/Child
            // 角色一起納入，不能只靠 RomPath。
            return _allScannedRoms.FirstOrDefault(r =>
                r.IsGroupParent == source.IsGroupParent &&
                r.IsGroupChild == source.IsGroupChild &&
                string.Equals(r.Platform ?? string.Empty, source.Platform ?? string.Empty, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(r.GroupId ?? string.Empty, source.GroupId ?? string.Empty, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(r.RomPath ?? string.Empty, source.RomPath ?? string.Empty, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(r.MameName ?? string.Empty, source.MameName ?? string.Empty, StringComparison.OrdinalIgnoreCase));
        }

        // 點擊「搜尋別名/譯名」後的執行邏輯
        private async void MenuSearchAlias_Click(object sender, RoutedEventArgs e)
        {
            // =========================================================
            // ⭐ 編輯模式 AI 搜尋防線
            //
            // AI 搜尋是非同步操作；如果目前 DataGrid 還停留在 Cell / Row
            // 編輯交易中，後面修改 RomName / AlternativeName 並刷新
            // ItemsSource，WPF 可能同時處理舊編輯控制項與新資料列，
            // 造成編輯模式下的例外 / Crash。
            //
            // 因此 AI 搜尋開始前先提交目前編輯中的 Cell / Row。
            // 不退出整體「編輯模式」，使用者仍可繼續編輯其他資料。
            // =========================================================
            if (_isEditingMode && RomDataGrid != null)
            {
                try
                {
                    RomDataGrid.CommitEdit(
                        System.Windows.Controls.DataGridEditingUnit.Cell,
                        true);
                    RomDataGrid.CommitEdit(
                        System.Windows.Controls.DataGridEditingUnit.Row,
                        true);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"[AI Search] Commit current DataGrid edit failed: {ex}");
                }

                // 名稱 AI 搜尋後一定會 RefreshListKeepSearchMode()；
                // 先抑制舊編輯模式的延遲 ScrollIntoView。
                _suppressDataGridAutoScrollAfterBatch = true;
            }

            // =========================================================
            // 1. 找出要搜尋譯名的遊戲
            // =========================================================

            string targetNameLang =
                _cachedGameAISettings?.TargetLanguage ?? "English";

            var selectedItems =
                RomDataGrid?.SelectedItems
                    ?.Cast<GameRom>()
                    .ToList() ?? new List<GameRom>();

            GameRom? selectedRom = null;

            if (selectedItems.Count > 0)
            {
                // 優先從多選清單中找出語言不符合目標語言的遊戲
                selectedRom = selectedItems.FirstOrDefault(rom =>
                    !string.IsNullOrWhiteSpace(rom.Language) &&
                    !string.Equals(
                        rom.Language,
                        targetNameLang,
                        StringComparison.OrdinalIgnoreCase));
            }

            // 如果多選中沒有符合條件的，
            // 再退回目前單一 SelectedItem
            if (selectedRom == null &&
                RomDataGrid?.SelectedItem is GameRom currentSingle)
            {
                selectedRom = currentSingle;
            }

            if (selectedRom == null)
                return;


            // =========================================================
            // 2. 檢查 AI 設定
            // =========================================================

            if (_cachedGameAISettings == null)
            {
                MessageBox.Show(
                    "尚未設定 AI 服務與遊戲名稱管理，請先至上方選單進行設定！",
                    "提示",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            // =========================================================
            // 3. 取得遊戲語言
            // =========================================================

            string gameLanguage =
                selectedRom.Language ?? string.Empty;


            // =========================================================
            // 4. 語言已經相同，不需要搜尋
            // =========================================================

            if (string.Equals(
                    gameLanguage,
                    targetNameLang,
                    StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(
                    $"此遊戲的語言本身就是 【{targetNameLang}】，" +
                    "與您設定的目標顯示語言一致，不需要搜尋別名/譯名！",
                    "提示",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }


            // =========================================================
            // 5. 取得真正的原始遊戲名稱
            // =========================================================

            // 🎯 AI 譯名可能造成排序改變，所以記住「遊戲本身」，
            // 而不是記住目前第幾列。
            SelectionState selectionBeforeAI =
                new SelectionState
                {
                    RomPath = selectedRom.RomPath,
                    MameName = selectedRom.MameName,
                    Platform = selectedRom.Platform,
                    GroupId = selectedRom.GroupId,
                    IsGroupParent = selectedRom.IsGroupParent,
                    IsGroupChild = selectedRom.IsGroupChild
                };

            string originalName =
                selectedRom.IsNameExchanged
                    ? selectedRom.AlternativeName
                    : selectedRom.RomName;


            // =========================================================
            // 6. 取得平台
            // =========================================================

            string platformName =
                !string.IsNullOrEmpty(selectedRom.Platform)
                    ? selectedRom.Platform
                    : "未知平台";


            TxtStatus.Text =
                $"🔍 正在透過 【{_cachedGameAISettings.SelectedService}】 " +
                $"搜尋遊戲【{originalName}】在 {gameLanguage} 下的譯名/別名...";


            // =========================================================
            // 7. 建立 AI Prompt
            // =========================================================

            string prompt =
                $"請提供復古遊戲平台「{platformName}」上的遊戲「{originalName}」" +
                $"（原本語言為 {targetNameLang}）在 {gameLanguage} 語言下的官方譯名" +
                "或常用別名。請直接給我名稱本身就好，不要包含任何多餘的解釋或標點符號。";


            // =========================================================
            // 8. 呼叫 AI
            // =========================================================

            // ⭐ 本次單筆 AI 搜尋的追蹤世代。
            // 如果使用者在 API 尚未完成前又開始另一筆搜尋，舊結果只准
            // 顯示在狀態列，不准再修改/定位畫面。
            long aiTrackingGeneration =
                System.Threading.Interlocked.Increment(ref _aiTrackingGeneration);

            string aiResultName =
                await CallAIServiceAsync(prompt);

            if (aiTrackingGeneration !=
                System.Threading.Interlocked.Read(ref _aiTrackingGeneration))
            {
                return;
            }


            // =========================================================
            // 9. 清理 AI 回傳內容
            // =========================================================

            if (!string.IsNullOrEmpty(aiResultName))
            {
                var lines =
                    aiResultName.Split(
                        new[] { '\r', '\n' },
                        StringSplitOptions.RemoveEmptyEntries);

                if (lines.Length > 0)
                {
                    aiResultName =
                        lines[lines.Length - 1].Trim();
                }
            }


            if (string.IsNullOrWhiteSpace(aiResultName))
            {
                TxtStatus.Text =
                    "❌ AI 搜尋失敗或未傳回有效結果。";

                return;
            }


            // =========================================================
            // 10. 根據設定決定名稱是否交換
            // =========================================================

            if (_cachedGameAISettings.RenameAction == "ChangeToLangName")
            {
                // AI 譯名 → RomName
                // 原始名稱 → AlternativeName

                selectedRom.RomName =
                    aiResultName;

                selectedRom.AlternativeName =
                    originalName;

                selectedRom.IsNameExchanged =
                    true;
            }
            else
            {
                // 原始名稱 → RomName
                // AI 譯名 → AlternativeName

                selectedRom.RomName =
                    originalName;

                selectedRom.AlternativeName =
                    aiResultName;

                selectedRom.IsNameExchanged =
                    false;
            }


            // =========================================================
            // 11. 同步更新 _allScannedRoms
            // =========================================================

            // Group Parent 與 Anchor Child 可能共用 RomPath，
            // 因此同步 _allScannedRoms 時絕對不能只用 RomPath。
            var targetInAll = FindSameRomInAllScannedRoms(selectedRom);

            if (targetInAll != null)
            {
                targetInAll.RomName =
                    selectedRom.RomName;

                targetInAll.AlternativeName =
                    selectedRom.AlternativeName;

                targetInAll.IsNameExchanged =
                    selectedRom.IsNameExchanged;
            }


            // =========================================================
            // 12. 儲存硬碟快取
            // =========================================================

            await SaveRomCacheToDiskAsync();


            // =========================================================
            // 13. ⭐ 關鍵修正
            //
            // 名稱已經改變，因此重新建立 SortWeight。
            //
            // 特別是：
            //   - 一般遊戲
            //   - Group Parent
            //   - Group Child
            //
            // 都必須重新計算。
            // =========================================================

            RebuildSortWeightsAfterNameChange();


            // =========================================================
            // 14. 保持群組索引同步
            // =========================================================

            BuildGroupIndex();


            // =========================================================
            // 15. ⭐ 不再 RebootMainWindow()
            //
            // 使用目前已經測試成功的即時刷新流程。
            // =========================================================

            RefreshListKeepSearchMode();

            // ⭐ 名稱變更後可能已重新排序；等畫面刷新完成，
            // 再找回原本同一款遊戲並 ScrollIntoView。
            await RestoreSelectionAfterNameRefreshAsync(selectionBeforeAI, aiTrackingGeneration);



            // =========================================================
            // 16. 完成
            // =========================================================

            TxtStatus.Text =
                $"✅ 成功取得遊戲譯名【{aiResultName}】並同步更新！";
        }
        private void LoadCachedGameAISettings()
        {
            if (File.Exists(_aiConfigPath))
            {
                try
                {
                    string json = File.ReadAllText(_aiConfigPath);
                    _cachedGameAISettings = System.Text.Json.JsonSerializer.Deserialize<GameAISettings>(json);
                }
                catch
                {
                    _cachedGameAISettings = null;
                }
            }
        }
        // ==========================================
        // 🎯 中央 AI 分派與呼叫核心
        // ==========================================
        private async Task<string> CallAIServiceAsync(string promptText)
        {
            if (_cachedGameAISettings == null) return string.Empty;

            string service = _cachedGameAISettings.SelectedService;

            // 根據設定選擇對應的模組
            if (service.Equals("Gemini", StringComparison.OrdinalIgnoreCase))
            {
                return await CallGeminiAsync(promptText, _cachedGameAISettings.GeminiKey);
            }
            else if (service.Equals("Groq", StringComparison.OrdinalIgnoreCase))
            {
                return await CallGroqAsync(promptText, _cachedGameAISettings.GroqKey);
            }
            else if (service.Equals("OpenRouter", StringComparison.OrdinalIgnoreCase))
            {
                return await CallOpenRouterAsync(promptText, _cachedGameAISettings.OpenRouterKey);
            }

            return string.Empty;
        }

        // ==========================================
        // 🧩 模組 1：Gemini 呼叫核心
        // ==========================================
        private async Task<string> CallGeminiAsync(string prompt, string encryptedKey)
        {
            if (string.IsNullOrWhiteSpace(encryptedKey)) return "錯誤：未設定 Gemini 金鑰";

            string apiKey = encryptedKey;

            // 🔓【DPAPI 自動解密機制】
            try
            {
                // 檢查這串字串是否為加密後的 Base64 格式（一般明文金鑰不會這麼長且格式不同）
                byte[] cipherBytes = Convert.FromBase64String(encryptedKey);

                // 進行 Windows 系統 DPAPI 解密 (使用 DataProtectionScope.CurrentUser)
                byte[] plainBytes = ProtectedData.Unprotect(cipherBytes, null, DataProtectionScope.CurrentUser);
                apiKey = Encoding.UTF8.GetString(plainBytes).Trim();
            }
            catch
            {
                // 如果解密失敗（代表它本來就是明文金鑰，或者格式不對），則直接使用原字串
                apiKey = encryptedKey.Trim();
            }

            try
            {
                using var client = new HttpClient();
                string modelName = _cachedGameAISettings?.GeminiModelName ?? "gemini-2.5-flash";

                string url = $"https://generativelanguage.googleapis.com/v1beta/models/{modelName}:generateContent?key={apiKey}";

                var requestBody = new
                {
                    contents = new[]
                    {
                new { parts = new[] { new { text = prompt } } }
            }
                };

                var response = await client.PostAsJsonAsync(url, requestBody);

                if (!response.IsSuccessStatusCode)
                {
                    string errorContent = await response.Content.ReadAsStringAsync();
                    MessageBox.Show($"Gemini 拒絕請求 ({response.StatusCode}):\n{errorContent}", "API 錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
                    return string.Empty;
                }

                var result = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
                string text = result.GetProperty("candidates")[0]
                                    .GetProperty("content")
                                    .GetProperty("parts")[0]
                                    .GetProperty("text").GetString() ?? string.Empty;
                return text.Trim();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"程式發生例外錯誤:\n{ex.Message}", "例外崩潰", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            return string.Empty;
        }

        // ==========================================
        // 🧩 模組 2：Groq 呼叫核心 (OpenAI 相容格式)
        // ==========================================
        private async Task<string> CallGroqAsync(string prompt, string encryptedKey)
        {
            if (string.IsNullOrWhiteSpace(encryptedKey)) return "錯誤：未設定 Groq 金鑰";

            string apiKey = encryptedKey;

            // 🔓【DPAPI 自動解密機制】
            try
            {
                byte[] cipherBytes = Convert.FromBase64String(encryptedKey);
                byte[] plainBytes = ProtectedData.Unprotect(cipherBytes, null, DataProtectionScope.CurrentUser);
                apiKey = Encoding.UTF8.GetString(plainBytes).Trim();
            }
            catch
            {
                apiKey = encryptedKey.Trim();
            }

            try
            {
                using var client = new HttpClient();
                client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);

                string modelName = _cachedGameAISettings?.GroqModelName ?? "openai/gpt-oss-20b";

                string url = "https://api.groq.com/openai/v1/chat/completions";
                var requestBody = new
                {
                    model = modelName,
                    messages = new[]
                    {
                     new { role = "user", content = prompt }
                    }
                };

                var response = await client.PostAsJsonAsync(url, requestBody);

                // 🎯【重點診斷】：如果 Groq 回傳失敗，把詳細錯誤原因抓出來彈窗
                if (!response.IsSuccessStatusCode)
                {
                    string errorContent = await response.Content.ReadAsStringAsync();
                    System.Diagnostics.Debug.WriteLine($"❌ Groq 拒絕連線 [{response.StatusCode}]: {errorContent}");
                    MessageBox.Show($"Groq API 錯誤 ({response.StatusCode}):\n{errorContent}", "Groq 呼叫失敗", MessageBoxButton.OK, MessageBoxImage.Error);
                    return string.Empty;
                }

                var result = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
                string text = result.GetProperty("choices")[0]
                                    .GetProperty("message")
                                    .GetProperty("content").GetString() ?? string.Empty;
                return text.Trim();
            }
            catch (Exception ex)
            {
                // 🎯【重點診斷】：捕捉程式碼崩潰或網路例外
                System.Diagnostics.Debug.WriteLine($"❌ Groq 程式例外錯誤: {ex.Message}");
                MessageBox.Show($"Groq 程式發生例外錯誤:\n{ex.Message}", "例外崩潰", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            return string.Empty;
        }
        // ==========================================
        // 🧩 模組 3：OpenRouter 呼叫核心 (OpenAI 相容格式)
        // ==========================================
        private async Task<string> CallOpenRouterAsync(string prompt, string encryptedKey)
        {
            if (string.IsNullOrWhiteSpace(encryptedKey)) return "錯誤：未設定 OpenRouter 金鑰";

            string apiKey = encryptedKey;

            // 🔓【DPAPI 自動解密機制】
            try
            {
                byte[] cipherBytes = Convert.FromBase64String(encryptedKey);
                byte[] plainBytes = ProtectedData.Unprotect(cipherBytes, null, DataProtectionScope.CurrentUser);
                apiKey = Encoding.UTF8.GetString(plainBytes).Trim();
            }
            catch
            {
                apiKey = encryptedKey.Trim();
            }

            try
            {
                using var client = new HttpClient();
                client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);

                string url = "https://openrouter.ai/api/v1/chat/completions";

                // 🌟 動態讀取設定裡的 OpenRouter 模型名稱（若為空則帶入預設值，並消除黃色警告）
                string modelName = _cachedGameAISettings?.OpenRouterModelName ?? "openai/gpt-4o-mini";

                var requestBody = new
                {
                    model = modelName,
                    messages = new[]
                    {
                new { role = "user", content = prompt }
            }
                };

                var response = await client.PostAsJsonAsync(url, requestBody);

                // 🎯【重點診斷】：如果 OpenRouter 回傳失敗，把詳細錯誤原因抓出來彈窗
                if (!response.IsSuccessStatusCode)
                {
                    string errorContent = await response.Content.ReadAsStringAsync();
                    System.Diagnostics.Debug.WriteLine($"❌ OpenRouter 拒絕連線 [{response.StatusCode}]: {errorContent}");
                    MessageBox.Show($"OpenRouter API 錯誤 ({response.StatusCode}):\n{errorContent}", "OpenRouter 呼叫失敗", MessageBoxButton.OK, MessageBoxImage.Error);
                    return string.Empty;
                }

                var result = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
                string text = result.GetProperty("choices")[0]
                                    .GetProperty("message")
                                    .GetProperty("content").GetString() ?? string.Empty;
                return text.Trim();
            }
            catch (Exception ex)
            {
                // 🎯【重點診斷】：捕捉程式碼崩潰或網路例外
                System.Diagnostics.Debug.WriteLine($"❌ OpenRouter 程式例外錯誤: {ex.Message}");
                MessageBox.Show($"OpenRouter 程式發生例外錯誤:\n{ex.Message}", "例外崩潰", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            return string.Empty;
        }
        // 宣告用來控制批次搜尋中斷的 Token Source
        private CancellationTokenSource? _batchSearchCancellationTokenSource;

        // 2. 點擊「批次搜尋遊戲別名/譯名」後的執行邏輯
        private async void MenuSearchAliasBatch_Click(object sender, RoutedEventArgs e)
        {
            // 編輯模式下先提交目前 Cell / Row，避免批次 AI 非同步刷新
            // 與 WPF 尚未結束的編輯交易同時進行。
            if (_isEditingMode && RomDataGrid != null)
            {
                try
                {
                    RomDataGrid.CommitEdit(
                        System.Windows.Controls.DataGridEditingUnit.Cell,
                        true);
                    RomDataGrid.CommitEdit(
                        System.Windows.Controls.DataGridEditingUnit.Row,
                        true);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"[AI Batch Search] Commit current DataGrid edit failed: {ex}");
                }

                _suppressDataGridAutoScrollAfterBatch = true;
            }

            var selectedItems =
                RomDataGrid?.SelectedItems
                    ?.Cast<GameRom>()
                    .ToList() ?? new List<GameRom>();

            // 🎯 批次開始前記住目前選中的遊戲。
            SelectionState batchSelectionBeforeAI =
                CaptureCurrentSelection();

            if (selectedItems.Count == 0) return;

            string targetNameLang = _cachedGameAISettings?.TargetLanguage ?? "English";

            // 🎯 點擊執行時同樣進行嚴格過濾，只抓出符合條件的遊戲
            var selectedGroupParentIds = selectedItems
                .Where(rom => rom.IsGroupParent && !string.IsNullOrWhiteSpace(rom.GroupId))
                .Select(rom => $"{rom.Platform ?? string.Empty}|{rom.GroupId}")
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            // 如果 Group Parent 被選中，不讓同群組的 Group Child 因為
            // Parent 的批次 AI 操作而一起翻譯。Child 只有在沒有被 Parent
            // 同時選中的情況下，才可作為獨立 AI 目標。
            var targetGames = selectedItems.Where(rom =>
                !string.IsNullOrWhiteSpace(rom.Language) &&
                !string.Equals(rom.Language, targetNameLang, StringComparison.OrdinalIgnoreCase) &&
                !(rom.IsGroupChild &&
                  !string.IsNullOrWhiteSpace(rom.GroupId) &&
                  selectedGroupParentIds.Contains($"{rom.Platform ?? string.Empty}|{rom.GroupId}"))
            ).ToList();

            if (targetGames.Count == 0) return;

            var msgResult = MessageBox.Show(
                "1. 從 AI 搜尋到的別名/譯名不一定正確。\n" +
                "2. 若以免費的 API Key 做搜尋，可能搜尋不了太多遊戲就中斷了。\n" +
                "3. 由於搜尋時間很長，可以隨時按「Ctrl+C」做中斷。\n\n" +
                $"準備開始搜尋符合條件的共計 {targetGames.Count} 款遊戲，是否繼續？",
                "批次搜尋遊戲別名/譯名確認",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning);

            if (msgResult != MessageBoxResult.OK) return;
            // 初始化 CancellationTokenSource
            _batchSearchCancellationTokenSource = new CancellationTokenSource();
            var token = _batchSearchCancellationTokenSource.Token;

            int totalCount = targetGames.Count;
            int searchedCount = 0;
            int successCount = 0;

            // 註冊鍵盤事件以捕捉 Ctrl+C
            KeyEventHandler cancelHandler = (s, args) =>
            {
                if (args.Key == Key.C && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
                {
                    _batchSearchCancellationTokenSource?.Cancel();
                    System.Diagnostics.Debug.WriteLine("[批次搜尋] 使用者按下 Ctrl+C，發出中訊號...");
                }
            };
            this.KeyDown += cancelHandler;

            try
            {
                foreach (var rom in targetGames)
                {
                    // 檢查是否有發出中斷請求
                    token.ThrowIfCancellationRequested();

                    searchedCount++;
                    string originalName = rom.IsNameExchanged ? rom.AlternativeName : rom.RomName;
                    string platformName = !string.IsNullOrEmpty(rom.Platform) ? rom.Platform : "未知平台";

                    // 💡 訊息列即時顯示：名稱 + 進度 (已搜尋數量 / 可進行搜尋總量)
                    TxtStatus.Text = $"正在搜尋譯名: [{originalName}] ({searchedCount}/{totalCount})";

                    string prompt = $"請提供復古遊戲平台「{platformName}」上的遊戲「{originalName}」（原本語言為 {targetNameLang}）在 {rom.Language} 語言下的官方譯名或常用別名。請直接給我名稱本身就好，不要包含任何多餘的解釋或標點符號。";

                    // 呼叫您原本寫好的 AI 服務核心
                    string aiResultName = await CallAIServiceAsync(prompt);

                    // 過濾多餘換行
                    if (!string.IsNullOrEmpty(aiResultName))
                    {
                        var lines = aiResultName.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                        if (lines.Length > 0)
                        {
                            aiResultName = lines[lines.Length - 1].Trim();
                        }
                    }

                    // 🎯【新增錯誤即時中斷防線】：只要 AI 回傳空白或失敗，立刻終止批次並不繼續！
                    if (string.IsNullOrWhiteSpace(aiResultName))
                    {
                        MessageBox.Show($"❌ AI 搜尋失敗或未傳回有效結果（遊戲：{originalName}），批次作業已立即終止！", "AI 搜尋錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
                        break; // 直接跳出迴圈，不繼續掃剩下的遊戲
                    }
                    else if (!string.IsNullOrWhiteSpace(aiResultName))
                    {
                        if (_cachedGameAISettings?.RenameAction == "ChangeToLangName")
                        {
                            rom.RomName = aiResultName;
                            rom.AlternativeName = originalName;
                            rom.IsNameExchanged = true;
                        }
                        else
                        {
                            rom.RomName = originalName;
                            rom.AlternativeName = aiResultName;
                            rom.IsNameExchanged = false;
                        }

                        // 同步更新全域清單
                        var targetInAll = FindSameRomInAllScannedRoms(rom);
                        if (targetInAll != null)
                        {
                            targetInAll.RomName = rom.RomName;
                            targetInAll.AlternativeName = rom.AlternativeName;
                            targetInAll.IsNameExchanged = rom.IsNameExchanged;
                        }
                        successCount++;
                    }

                    // 避免 API 頻率過快被鎖，稍微 Delay 500ms，同時響應取消
                    await Task.Delay(500, token);
                }

                // 批次完成後寫入硬碟快取並刷新畫面
                // ⭐ 先啟動 ScrollBar 保護，再進入 Refresh / Selection 還原。
                // ReleaseDataGridAfterBatchEdit() 放在最後會太晚，因為中間
                // 的 RestoreSelectionAfterNameRefreshAsync 可能已經 ScrollIntoView。
                if (!_isModernCardView && _isEditingMode)
                    _suppressDataGridAutoScrollAfterBatch = true;

                await SaveRomCacheToDiskAsync();
                RefreshListKeepSearchMode();
                await RestoreSelectionAfterNameRefreshAsync(batchSelectionBeforeAI);
                ReleaseDataGridAfterBatchEdit();
                RestoreSelectedGameViewAfterOperation();

                MessageBox.Show($"批次搜尋圓滿完成！\n- 總處理數：{searchedCount}/{totalCount}\n- 成功取得譯名：{successCount} 款", "完成", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (OperationCanceledException)
            {
                // 確保中斷時也把已完成的部分存檔
                if (!_isModernCardView && _isEditingMode)
                    _suppressDataGridAutoScrollAfterBatch = true;

                await SaveRomCacheToDiskAsync();
                RefreshListKeepSearchMode();
                await RestoreSelectionAfterNameRefreshAsync(batchSelectionBeforeAI);
                ReleaseDataGridAfterBatchEdit();
                RestoreSelectedGameViewAfterOperation();

                MessageBox.Show($"搜尋已透過 Ctrl+C 安全中斷。\n已完成搜尋：{searchedCount}/{totalCount} 款遊戲。", "中斷", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"批次搜尋過程中發生錯誤: {ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                this.KeyDown -= cancelHandler;
                TxtStatus.Text = $"就緒 (上次批次搜尋完成：{searchedCount}/{totalCount})";
                _batchSearchCancellationTokenSource?.Dispose();
                _batchSearchCancellationTokenSource = null;
            }
        }
        // =========================================================
        // ⭐ 跨平台搜尋相似遊戲
        //
        // 不再自行執行模糊相似度演算法。
        // 直接沿用程式原本的「關鍵字」搜尋：
        //   1. 先切到「全部遊戲」
        //   2. 直接使用「遊戲名稱管理」目前顯示的遊戲名稱（RomName）；
        //      不論名稱/譯名是否交換，都以目前畫面上的遊戲名稱為準
        //   3. 從名稱開頭取最多四個單字
        //   4. 遇到 '-' 立即停止，不把 '-' 後面的內容放進關鍵字
        //   5. 將關鍵字填入既有 TxtSearchKey，使用既有 IsMatch / 搜尋流程
        //
        // 這樣速度與一般關鍵字搜尋一致，也不需要另外的相似度分數。
        // =========================================================
        private string GetCrossPlatformSearchName(GameRom rom)
        {
            if (rom == null)
                return string.Empty;

            // =========================================================
            // ⭐ 跨平台搜尋：永遠使用「譯名」。
            //
            // 依「遊戲名稱與譯名」目前的 ON / OFF 定義：
            //
            //   ON：
            //       RomName         = 原遊戲名稱
            //       AlternativeName = 譯名
            //       → 使用 AlternativeName
            //
            //   OFF：
            //       RomName         = 譯名
            //       AlternativeName = 原遊戲名稱
            //       → 使用 RomName
            //
            // 因此兩種狀態最後都得到同一個「譯名」。
            //
            // 例如：
            //
            //   ON：
            //       RomName         = 悪魔城 ドラキュラ
            //       AlternativeName = Akumajou Dracula
            //       → Akumajou Dracula
            //
            //   OFF：
            //       RomName         = Akumajou Dracula
            //       AlternativeName = 悪魔城 ドラキュラ
            //       → Akumajou Dracula
            //
            // ⭐ 注意：
            // 這裡不使用 TargetLanguage，也不使用 RenameAction。
            // 跨平台搜尋的唯一目的，是取得這筆 ROM 的「譯名」。
            // =========================================================

            string translationName;

            if (rom.IsNameExchanged)
            {
                // ⭐ ON：RomName = 原名、AlternativeName = 譯名
                translationName = rom.AlternativeName ?? string.Empty;
            }
            else
            {
                // ⭐ OFF：RomName = 譯名、AlternativeName = 原名
                translationName = rom.RomName ?? string.Empty;
            }

            // 沒有譯名時，退回另一個欄位。
            if (string.IsNullOrWhiteSpace(translationName))
            {
                translationName = rom.IsNameExchanged
                    ? (rom.RomName ?? string.Empty)
                    : (rom.AlternativeName ?? string.Empty);
            }

            return translationName.Trim();
        }

        private static string BuildCrossPlatformKeyword(string baseName)
        {
            if (string.IsNullOrWhiteSpace(baseName))
                return string.Empty;

            // =========================================================
            // ⭐ 建立跨平台搜尋關鍵字
            //
            // 從名稱開頭依序讀取單字，但遇到以下任一情況就立即停止：
            //
            //   1. 名稱分隔符「 - 」
            //   2. 數字（0~9）
            //   3. 古羅馬數字：
            //      I, II, III, IV, V, VI, VII, VIII, IX, X,
            //      XI, XII, XIII... 等
            //
            // 注意：
            // - 數字通常是「看到數字就停止」，例如：
            //     Game 2 → 只取 Game
            //     Mega Man 2X → 只取 Mega Man
            // - 但如果數字／羅馬數字本身就是名稱的第一個單字，
            //   不停止，讓它可以成為關鍵字的開頭。
            //
            // - 羅馬數字必須是一個獨立的名稱單字（允許旁邊有一般
            //   標點符號），避免把一般英文單字誤判成羅馬數字。
            //
            // 最多仍然只取前四個單字。
            // =========================================================

            // 只有真正的「 - 」名稱分隔符才停止。
            // 單獨出現的 "-" 不再視為停止條件。
            int separatorIndex = baseName.IndexOf(" - ", StringComparison.Ordinal);
            string prefix = separatorIndex >= 0
                ? baseName.Substring(0, separatorIndex)
                : baseName;

            prefix = prefix.Trim();
            if (prefix.Length == 0)
                return string.Empty;

            var words = prefix
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .ToList();

            var selectedWords = new List<string>();

            for (int wordIndex = 0; wordIndex < words.Count; wordIndex++)
            {
                string rawWord = words[wordIndex];
                if (string.IsNullOrWhiteSpace(rawWord))
                    continue;

                // ⭐ 如果數字或羅馬數字就是名稱的第一個單字，
                //    不要因為它是數字而中斷。
                //    例如：
                //      "2 Fast 2 Furious" → 允許從 2 開始取關鍵字
                //      "II No Kuni"       → 允許從 II 開始取關鍵字
                //    但之後再次遇到數字／羅馬數字時，仍依原規則停止。
                bool isFirstWord = selectedWords.Count == 0;

                // ⭐ 看到任何阿拉伯數字就停止；但第一個單字是數字時例外。
                if (!isFirstWord && rawWord.Any(char.IsDigit))
                    break;

                // ⭐ 判斷是否為獨立的古羅馬數字。
                // 去除常見包圍標點，例如 "III:"、"(IV)"、"V,"。
                string romanCandidate = rawWord.Trim(
                    '(', ')', '[', ']', '{', '}', 
                    '.', ',', ';', ':', '!', '?',
                    '"', '\'', '“', '”', '‘', '’');

                // 第一個單字即使是羅馬數字，也不要中斷；
                // 後續再遇到獨立羅馬數字時才停止。
                if (!isFirstWord && IsRomanNumeralToken(romanCandidate))
                    break;

                selectedWords.Add(rawWord);

                if (selectedWords.Count >= 4)
                    break;
            }

            return string.Join(" ", selectedWords);
        }

        private static bool IsRomanNumeralToken(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return false;

            // 僅接受標準形式的古羅馬數字，範圍至 3999：
            // I, II, III, IV, V, VI, VII, VIII, IX, X ...
            // XL, L, XC, C, CD, D, CM, M ...
            return System.Text.RegularExpressions.Regex.IsMatch(
                value,
                @"^(?=.)M{0,3}(CM|CD|D?C{0,3})(XC|XL|L?X{0,3})(IX|IV|V?I{0,3})$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }

        private GameRom? FindCrossPlatformKeywordSearchTarget(IEnumerable<GameRom> source)
        {
            var state = _crossPlatformKeywordSearchSourceSelection;
            if (state == null)
                return null;

            var list = source as IList<GameRom> ?? source.ToList();

            // 第一優先：完整身份。
            var exact = list.FirstOrDefault(r =>
                string.Equals(r.RomPath ?? string.Empty, state.RomPath ?? string.Empty, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(r.MameName ?? string.Empty, state.MameName ?? string.Empty, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(r.Platform ?? string.Empty, state.Platform ?? string.Empty, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(r.GroupId ?? string.Empty, state.GroupId ?? string.Empty, StringComparison.OrdinalIgnoreCase) &&
                r.IsGroupParent == state.IsGroupParent &&
                r.IsGroupChild == state.IsGroupChild);
            if (exact != null) return exact;

            // 第二優先：切到「全部遊戲」後，群組角色可能改變，但仍是同一實體 ROM。
            var physical = list.FirstOrDefault(r =>
                string.Equals(r.RomPath ?? string.Empty, state.RomPath ?? string.Empty, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(r.MameName ?? string.Empty, state.MameName ?? string.Empty, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(r.Platform ?? string.Empty, state.Platform ?? string.Empty, StringComparison.OrdinalIgnoreCase));
            if (physical != null) return physical;

            return list.FirstOrDefault(r =>
                string.Equals(r.RomPath ?? string.Empty, state.RomPath ?? string.Empty, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(r.MameName ?? string.Empty, state.MameName ?? string.Empty, StringComparison.OrdinalIgnoreCase));
        }

        private async void MenuSearchCrossPlatformSimilar_Click(object sender, RoutedEventArgs e)
        {
            GameRom? selectedRom = _isModernCardView
                ? RomCardListBox?.SelectedItem as GameRom
                : RomDataGrid?.SelectedItem as GameRom;

            if (selectedRom == null)
            {
                MessageBox.Show("請先選擇一款遊戲，再使用「跨平台搜尋相似遊戲」。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // =========================================================
            // ⭐ 跨平台搜尋會切換到「全部遊戲」。
            //
            // 如果目前選的是 Child，或目前仍有任何群組處於展開狀態，
            // 不直接進行跨平台搜尋。
            //
            // 原因：
            //   - Child 在切換到「全部遊戲」後可能失去原本的可見位置。
            //   - 已展開群組會讓平台切換後的清單結構不同，容易造成
            //     選取、排序與 ScrollBar 狀態混亂。
            //
            // 因此要求使用者先手動收合群組，或直接使用「收合所有群組」。
            // =========================================================
            bool selectedChild = selectedRom.IsGroupChild;

            bool hasExpandedGroup = _allScannedRoms.Any(r =>
                r.IsGroupParent && r.IsGroupExpanded);

            if (selectedChild || hasExpandedGroup)
            {
                string reason;

                if (selectedChild && hasExpandedGroup)
                {
                    reason = "目前選取的是 Child，而且畫面上仍有已展開的群組。";
                }
                else if (selectedChild)
                {
                    reason = "目前選取的是 Child。";
                }
                else
                {
                    reason = "目前仍有已展開的群組。";
                }

                MessageBox.Show(
                    $"{reason}\n\n請先收合群組，或使用「收合所有群組」後，再進行「跨平台搜尋相似遊戲」。",
                    "跨平台搜尋提示",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            string baseName = GetCrossPlatformSearchName(selectedRom).Trim();
            string keyword = BuildCrossPlatformKeyword(baseName);

            if (string.IsNullOrWhiteSpace(keyword))
            {
                MessageBox.Show("這款遊戲沒有可用的關鍵字，無法進行跨平台搜尋。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 記住右鍵當下真正的遊戲；切到「全部遊戲」後再用分層身份找回。
            _crossPlatformKeywordSearchSourceSelection = new SelectionState
            {
                RomPath = selectedRom.RomPath,
                MameName = selectedRom.MameName,
                Platform = selectedRom.Platform,
                GroupId = selectedRom.GroupId,
                IsGroupParent = selectedRom.IsGroupParent,
                IsGroupChild = selectedRom.IsGroupChild
            };

            _isCrossPlatformKeywordSearch = true;
            _isSearching = true;
            _currentSearchCriteria = "GameNameComposite";
            _currentSearchKeyword = keyword;
            _pendingSearchClearSelection = null;

            // 先切到「全部遊戲」。PlatformTreeView_SelectedItemChanged 會完成既有刷新。
            string currentTag = (PlatformTreeView.SelectedItem as TreeViewItem)?.Tag?.ToString() ?? string.Empty;
            if (!string.Equals(currentTag, "ALL_GAMES", StringComparison.OrdinalIgnoreCase))
            {
                SelectTreeViewItemByTag(PlatformTreeView.Items, "ALL_GAMES");
            }

            // 切換到全部遊戲後，先把選取點定位回原遊戲。
            var allTarget = FindCrossPlatformKeywordSearchTarget(_allScannedRoms);
            if (allTarget != null)
            {
                _selectedGame = allTarget;

                if (_isModernCardView)
                {
                    int targetIndex = _allFilteredGames.IndexOf(allTarget);
                    if (targetIndex >= 0)
                        _currentPage = (targetIndex / Math.Max(1, _pageSize)) + 1;
                }
                else if (RomDataGrid != null && RomDataGrid.Items.Contains(allTarget))
                {
                    RomDataGrid.SelectedItem = allTarget;
                    RomDataGrid.SelectedIndex = RomDataGrid.Items.IndexOf(allTarget);
                    RomDataGrid.ScrollIntoView(allTarget);
                }
            }

            // 使用既有關鍵字搜尋機制；不自行計算相似度。
            _suppressSearchTextChanged = true;
            try
            {
                TxtSearchKey.Text = keyword;
                BtnClearSearch.Visibility = Visibility.Visible;
            }
            finally
            {
                _suppressSearchTextChanged = false;
            }

            UpdateSearchButtonLabel("GameNameComposite");
            TxtStatus.Text = $"🔍 跨平台搜尋：已使用關鍵字【{keyword}】搜尋全部遊戲。";

            // 直接呼叫既有搜尋管線，避免等待 SearchDebounceTimer。
            FilterRomList("GameNameComposite", keyword, true);

            // 等待目前 UI layout，讓卡片 / DataGrid 的最終選取有機會完成。
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        }

        private void HideAllAliasMenus()
        {
            if (MenuSearchAlias != null) MenuSearchAlias.Visibility = Visibility.Collapsed;
            if (MenuSeparatorAlias != null) MenuSeparatorAlias.Visibility = Visibility.Collapsed;
            if (MenuSearchAliasBatch != null) MenuSearchAliasBatch.Visibility = Visibility.Collapsed;
        }
        private CancellationTokenSource? _platformBatchSearchCancellationTokenSource;

        private async void MenuBatchSearchPlatformAlias_Click(object sender, RoutedEventArgs e)
        {
            // 1. 取得目前滑鼠右鍵點擊、或是當前選中的平台節點
            var selectedNode = PlatformTreeView.SelectedItem as TreeViewItem;
            string nodeTag = selectedNode?.Tag?.ToString() ?? "";

            if (!nodeTag.StartsWith("PLAT_")) return;

            string currentPlatform = nodeTag.Replace("PLAT_", "");
            string baseNameWithoutSl = currentPlatform.Replace("-SL", "");

            // 2. 找出該平台底下的所有遊戲（包含普通平台、Softlist 及其底下所有 Child 遊戲）
            var safePlatforms = _customPlatforms ?? new List<CustomPlatformConfig>();
            bool isActuallySoftlistParent = currentPlatform.EndsWith("-SL", StringComparison.OrdinalIgnoreCase);
            var childDevicePlatforms = safePlatforms
                .Where(p => (p.PlatformName ?? string.Empty).StartsWith(baseNameWithoutSl + " - ", StringComparison.OrdinalIgnoreCase))
                .Select(p => p.PlatformName)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            List<GameRom> platformAllRoms;

            if (isActuallySoftlistParent && childDevicePlatforms.Count > 0)
            {
                childDevicePlatforms.Add(currentPlatform);
                platformAllRoms = _allScannedRoms.Where(rom => childDevicePlatforms.Contains(rom.Platform)).ToList();
            }
            else
            {
                platformAllRoms = _allScannedRoms.Where(rom =>
                    rom.Platform.Equals(currentPlatform, StringComparison.OrdinalIgnoreCase) ||
                    rom.Platform.Equals(baseNameWithoutSl, StringComparison.OrdinalIgnoreCase)
                ).ToList();
            }

            if (platformAllRoms.Count == 0)
            {
                MessageBox.Show("此平台目前沒有任何遊戲可以搜尋！", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (_cachedGameAISettings == null)
            {
                MessageBox.Show("尚未設定 AI 服務與遊戲名稱管理，請先進行設定！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string targetNameLang = _cachedGameAISettings.TargetLanguage;

            // 3. 嚴格過濾出「語言不為空、且與目標語言不一致」的遊戲（包含 Child）
            var targetGames = platformAllRoms.Where(rom =>
                !string.IsNullOrWhiteSpace(rom.Language) &&
                !string.Equals(rom.Language, targetNameLang, StringComparison.OrdinalIgnoreCase)
            ).ToList();

            if (targetGames.Count == 0)
            {
                MessageBox.Show($"此平台下的所有遊戲語言皆與目標語言（{targetNameLang}）一致，不需要進行搜尋！", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // 4. 跳出規格要求的 3 點注意事項 MessageBox
            var msgResult = MessageBox.Show(
                "1. 從 AI 搜尋到的別名/譯名不一定正確。\n" +
                "2. 若以免費的 API Key 做搜尋，可能搜尋不了太多遊戲就中斷了。\n" +
                "3. 由於搜尋時間很長，可以隨時按「Ctrl+C」做中斷。\n\n" +
                $"準備開始搜尋平台【{currentPlatform}】中符合條件的共計 {targetGames.Count} 款遊戲（包含子遊戲），是否繼續？",
                "平台批次搜尋遊戲別名/譯名確認",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning);

            if (msgResult != MessageBoxResult.OK) return;

            // 5. 初始化中斷機制
            _platformBatchSearchCancellationTokenSource = new CancellationTokenSource();
            var token = _platformBatchSearchCancellationTokenSource.Token;

            int totalCount = targetGames.Count;
            int searchedCount = 0;
            int successCount = 0;

            // 註冊快速鍵監聽 Ctrl+C
            KeyEventHandler cancelHandler = (s, args) =>
            {
                if (args.Key == Key.C && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
                {
                    _platformBatchSearchCancellationTokenSource?.Cancel();
                    System.Diagnostics.Debug.WriteLine("[平台批次搜尋] 使用者按下 Ctrl+C，中斷訊號已發出...");
                }
            };
            this.KeyDown += cancelHandler;

            try
            {
                foreach (var rom in targetGames)
                {
                    token.ThrowIfCancellationRequested();

                    searchedCount++;
                    string originalName = rom.IsNameExchanged ? rom.AlternativeName : rom.RomName;
                    string platformName = !string.IsNullOrEmpty(rom.Platform) ? rom.Platform : currentPlatform;

                    // 💡 訊息列即時顯示進度：(已搜尋數量 / 可進行搜尋總量)
                    TxtStatus.Text = $"正在平台[{platformName}] 搜尋譯名: [{originalName}] ({searchedCount}/{totalCount})";

                    string prompt = $"請提供復古遊戲平台「{platformName}」上的遊戲「{originalName}」（原本語言為 {targetNameLang}）在 {rom.Language} 語言下的官方譯名或常用別名。請直接給我名稱本身就好，不要包含任何多餘的解釋或標點符號。";

                    string aiResultName = await CallAIServiceAsync(prompt);

                    if (!string.IsNullOrEmpty(aiResultName))
                    {
                        var lines = aiResultName.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                        if (lines.Length > 0)
                        {
                            aiResultName = lines[lines.Length - 1].Trim();
                        }
                    }
                    // 🎯【新增錯誤即時中斷防線】：平台批次只要遇到 AI 失敗就立刻終止
                    if (string.IsNullOrWhiteSpace(aiResultName))
                    {
                        MessageBox.Show($"❌ AI 搜尋失敗或未傳回有效結果（平台遊戲：{originalName}），平台批次作業已立即終止！", "AI 搜尋錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
                        break; // 直接跳出迴圈
                    }
                    else if (!string.IsNullOrWhiteSpace(aiResultName))
                    {
                        if (_cachedGameAISettings?.RenameAction == "ChangeToLangName")
                        {
                            rom.RomName = aiResultName;
                            rom.AlternativeName = originalName;
                            rom.IsNameExchanged = true;
                        }
                        else
                        {
                            rom.RomName = originalName;
                            rom.AlternativeName = aiResultName;
                            rom.IsNameExchanged = false;
                        }

                        // 同步更新全域清單
                        var targetInAll = FindSameRomInAllScannedRoms(rom);
                        if (targetInAll != null)
                        {
                            targetInAll.RomName = rom.RomName;
                            targetInAll.AlternativeName = rom.AlternativeName;
                            targetInAll.IsNameExchanged = rom.IsNameExchanged;
                        }
                        successCount++;
                    }

                    // 避免 API 頻率過快被鎖，延遲 500ms 同時響應取消
                    await Task.Delay(500, token);
                }

                await SaveRomCacheToDiskAsync();
                RefreshListKeepSearchMode();

                MessageBox.Show($"平台批次搜尋圓滿完成！\n- 處理進度：{searchedCount}/{totalCount}\n- 成功取得譯名：{successCount} 款", "完成", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (OperationCanceledException)
            {
                await SaveRomCacheToDiskAsync();
                RefreshListKeepSearchMode();

                MessageBox.Show($"平台搜尋已透過 Ctrl+C 安全中斷。\n已完成搜尋：{searchedCount}/{totalCount} 款遊戲。", "中斷", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"平台批次搜尋過程中發生錯誤: {ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                this.KeyDown -= cancelHandler;
                TxtStatus.Text = $"就緒 (平台批次搜尋完成：{searchedCount}/{totalCount})";
                _platformBatchSearchCancellationTokenSource?.Dispose();
                _platformBatchSearchCancellationTokenSource = null;
            }
        }
        private void PlatformTreeView_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // =========================================================
            // ⭐ 傳統模式：再次點擊「目前已選中的相同平台」
            //    = 取消目前遊戲選取，回到平台層級預覽。
            //
            // 例：
            // Nintendo N64 → 選 A 遊戲
            // 再點一次 Nintendo N64
            // → 清除遊戲選取
            // → 顯示 Nintendo N64 平台圖片與說明
            //
            // 注意：只有「相同平台 + 已有遊戲選取」才執行。
            // 點其他平台仍交給原本的 SelectedItemChanged 流程。
            // =========================================================
            if (!_isModernCardView &&
                RomDataGrid != null &&
                RomDataGrid.SelectedItem is GameRom &&
                e.OriginalSource is DependencyObject source &&
                VisualUpwardSearch(source) is TreeViewItem clickedItem &&
                PlatformTreeView.SelectedItem is TreeViewItem currentTreeItem)
            {
                string clickedTag = clickedItem.Tag?.ToString() ?? string.Empty;
                string currentTag = currentTreeItem.Tag?.ToString() ?? string.Empty;

                if (!string.IsNullOrEmpty(clickedTag) &&
                    string.Equals(clickedTag, currentTag, StringComparison.OrdinalIgnoreCase) &&
                    clickedTag.StartsWith("PLAT_", StringComparison.OrdinalIgnoreCase))
                {
                    // 先清除 DataGrid 選取，避免右側仍被視為遊戲預覽。
                    RomDataGrid.SelectedItem = null;
                    RomDataGrid.SelectedIndex = -1;

                    // 現代模式的跨模式選取狀態也一起清除。
                    _selectedGame = null;

                    // 直接回到目前平台的圖片＋說明。
                    UpdateRightPanelPreview();

                    // 與真正切換平台相同：ScrollBar 回到最上方，但不選取第一筆遊戲。
                    Dispatcher.BeginInvoke(
                        new Action(() =>
                        {
                            var scrollViewer =
                                GetDescendantByType<ScrollViewer>(RomDataGrid);
                            scrollViewer?.ScrollToVerticalOffset(0);
                        }),
                        DispatcherPriority.Loaded);

                    // 阻止 WPF 對同一個已選取 TreeViewItem 再做一次預設點擊處理。
                    e.Handled = true;
                    return;
                }
            }

            // 🛡️ 如果當前有任何群組處於展開狀態，且左側被停用/鎖定
            if (HasAnyGroupExpanded())
            {
                // 阻止滑鼠事件繼續傳遞（也就是點了也選不到）
                e.Handled = true;

                // 彈出絕對不會被蓋掉的明確提示
                MessageBox.Show(
                    "目前有遊戲群組處於展開狀態。\n為了避免資料結構錯亂，請先「收合群組」後才能切換平台或進行排序。\n若仍有問題，請「收合所有群組」。",
                    "平台切換已鎖定",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information
                );
            }
        }
        private void SanitizeAndFixGroups()
        {
            if (_allScannedRoms == null || _allScannedRoms.Count == 0) return;

            // 1. 找出所有真正的 Parent 字典 (以 Platform + GroupId 為唯一鍵)
            var trueParents = _allScannedRoms
                .Where(r => r.IsGroupParent && !string.IsNullOrEmpty(r.GroupId))
                .GroupBy(
                    r => (Platform: r.Platform ?? string.Empty, GroupId: r.GroupId!),
                    EqualityComparer<(string Platform, string GroupId)>.Default)
                .ToDictionary(
                    g => g.Key,
                    g => g.First(),
                    EqualityComparer<(string Platform, string GroupId)>.Default);

            // 2. 徹底清查所有 Child，確保血緣與 Parent 名稱正確。
            foreach (var rom in _allScannedRoms)
            {
                if (rom.IsGroupChild && !string.IsNullOrEmpty(rom.GroupId))
                {
                    string lookupPlatform = rom.Platform ?? string.Empty;
                    var lookupKey = (Platform: lookupPlatform, GroupId: rom.GroupId!);

                    if (trueParents.TryGetValue(lookupKey, out var parentObj))
                    {
                        rom.ParentGroupName = parentObj.RomName;
                    }
                }
            }

            // 3. 所有群組 / 非群組排序鍵一次完整重建。
            //    不再在這裡自行拼 SortWeight，避免 SortWeight 與 SortCompany、
            //    SortGameType 等新排序欄位彼此不同步。
            RebuildAllSortWeights();
        }
        private bool _isModernCardView = false; // 預設為傳統模式

        private bool _isSwitchingViewMode = false; // 🎯 Modern ↔ Traditional 模式切換期間，禁止 DataGrid SelectionChanged 改寫 _selectedGame

        private async void BtnToggleViewMode_Click(object sender, RoutedEventArgs e)
        {
            // =========================================================
            // ⭐ 開機還原尚未完成時，不要讓使用者的模式切換
            //    搶在 Window_Loaded 的狀態還原之前執行。
            //
            //    否則 Traditional → Modern 時，
            //    SwitchToModernCardView() 會因 _isRestoringState == true
            //    略過卡片資料載入，結果第一次切換看到空白畫面；
            //    再切一次才會正常。
            //
            //    只等待還原完成，不修改任何排序 / 資料邏輯。
            // =========================================================
            while (_isRestoringState)
            {
                await Task.Delay(20);
            }

            // =========================================================
            // 1. 切換模式前，先記錄目前選中的遊戲
            // =========================================================

            if (_isModernCardView)
            {
                if (RomCardListBox.SelectedItem is GameRom g)
                {
                    _selectedGame = g;
                }
            }
            else
            {
                if (RomDataGrid.SelectedItem is GameRom g)
                {
                    _selectedGame = g;
                }
            }


            // =========================================================
            // 2. 保存 Traditional 右側圖片種類
            // =========================================================

            string currentTraditionalTabHeader =
                string.Empty;

            if (!_isModernCardView &&
                GameImageTabControl?.SelectedItem is TabItem tradTab &&
                tradTab.Header != null)
            {
                currentTraditionalTabHeader =
                    tradTab.Header.ToString() ?? string.Empty;
            }


            // =========================================================
            // 3. 保存 Modern 卡片圖片種類
            // =========================================================

            string currentCardImageType =
                string.Empty;

            if (_isModernCardView &&
                CmbCardImageType?.SelectedItem is ComboBoxItem cardComboItem)
            {
                string contentStr =
                    cardComboItem.Content?.ToString()
                    ?? string.Empty;

                if (contentStr.Contains("("))
                {
                    int startIdx =
                        contentStr.IndexOf('(') + 1;

                    int endIdx =
                        contentStr.IndexOf(')');

                    if (endIdx > startIdx)
                    {
                        currentCardImageType =
                            contentStr.Substring(
                                startIdx,
                                endIdx - startIdx)
                            .Trim();
                    }
                }
                else
                {
                    currentCardImageType =
                        contentStr.Trim();
                }
            }


            // =========================================================
            // 4. 保存「真正的目標遊戲」
            //
            // ⭐ 這個區域變數非常重要。
            // 後面即使 DataGrid 暫時變成第一筆，
            // 我們都只認這個 targetGame。
            // =========================================================

            GameRom? targetGame =
                _selectedGame;

            if (!string.IsNullOrWhiteSpace(currentCardImageType))
            {
                _lastSelectedImageType =
                    currentCardImageType;
            }
            // =========================================================
            // 5. 切換模式
            // =========================================================

            _isModernCardView =
                !_isModernCardView;


            // =========================================================
            // 6. Traditional → Modern
            // =========================================================

            if (_isModernCardView)
            {
                SwitchToModernCardView(
                    currentTraditionalTabHeader);

                _lastSelectedImageType =
                    currentTraditionalTabHeader;

                return;
            }


            // =========================================================
            // 7. Modern → Traditional
            // =========================================================

            BtnToggleViewMode.Content =
                "🔄 切換為：現代模式 (卡片網格)";

            // ⭐ Modern → Traditional 時，
            // 暫停舊的 Preview Debounce，
            // 避免暫時選取第一筆遊戲觸發錯誤的圖片 Tab 還原。
            _previewDebounceTimer?.Stop();

            ModernModeOptionsPanel.Visibility =
                Visibility.Collapsed;

            ModernPaginationBar.Visibility =
                Visibility.Collapsed;

            RomCardListBox.Visibility =
                Visibility.Collapsed;

            TraditionalModePanel.Visibility =
                Visibility.Visible;

            // Traditional 模式恢復編輯功能
            BtnToggleEdit.Visibility = Visibility.Visible;
            BtnCancelEdit.Visibility = _isEditingMode
                ? Visibility.Visible
                : Visibility.Collapsed;

            // =========================================================
            // ⭐⭐⭐ 關鍵修正
            //
            // 不再呼叫 RefreshListKeepSearchMode()
            //
            // 因為它只是啟動 80ms Timer，
            // 呼叫端根本不知道真正刷新什麼時候完成。
            //
            // 這裡直接執行真正的刷新核心。
            // =========================================================

            _isSwitchingViewMode = true;

            try
            {
                // -----------------------------------------------------
                // 8. 直接刷新
                // -----------------------------------------------------

                ExecuteActualRefresh();


                // -----------------------------------------------------
                // 9. 等待 ExecuteActualRefresh 裡面
                //    DispatcherPriority.Loaded 的 RestoreSelection
                //    完成。
                //
                //    注意：
                //    這裡不能只 Task.Delay。
                //    要真正等待 Dispatcher queue。
                // -----------------------------------------------------

                await Dispatcher.InvokeAsync(
                    () => { },
                    System.Windows.Threading.DispatcherPriority.ContextIdle);


                // -----------------------------------------------------
                // 10. 再確認一次真正目標遊戲
                // -----------------------------------------------------

                if (targetGame != null)
                {
                    // =========================================================
                    // ⭐⭐⭐ Child / Parent 精準定位
                    //
                    // 不能只靠 MameName。
                    // 不能只靠 RomPath。
                    //
                    // Parent / Child 在某些 MAME Merge / Group 情況下
                    // 可能共用其中一個識別值。
                    //
                    // 因此：
                    // 1. 先比 MameName
                    // 2. 同時比 GroupId
                    // 3. 同時比 Parent / Child 身份
                    // 4. 找不到才降級
                    // =========================================================

                    GameRom? gridTarget = null;


                    // =========================================================
                    // ① 第一順位
                    //    MameName + GroupId + Parent/Child 身份
                    // =========================================================

                    if (!string.IsNullOrWhiteSpace(targetGame.MameName))
                    {
                        gridTarget =
                            RomDataGrid.Items
                                .OfType<GameRom>()
                                .FirstOrDefault(r =>
                                    !string.IsNullOrWhiteSpace(r.MameName) &&

                                    string.Equals(
                                        r.MameName,
                                        targetGame.MameName,
                                        StringComparison.OrdinalIgnoreCase) &&

                                    // GroupId 必須一致
                                    string.Equals(
                                        r.GroupId ?? "",
                                        targetGame.GroupId ?? "",
                                        StringComparison.OrdinalIgnoreCase) &&

                                    // Parent / Child 身份必須一致
                                    r.IsGroupParent == targetGame.IsGroupParent &&
                                    r.IsGroupChild == targetGame.IsGroupChild
                                );
                    }


                    // =========================================================
                    // ② 第二順位
                    //    RomPath + GroupId + Parent/Child 身份
                    // =========================================================

                    if (gridTarget == null &&
                        !string.IsNullOrWhiteSpace(targetGame.RomPath))
                    {
                        gridTarget =
                            RomDataGrid.Items
                                .OfType<GameRom>()
                                .FirstOrDefault(r =>
                                    !string.IsNullOrWhiteSpace(r.RomPath) &&

                                    string.Equals(
                                        r.RomPath,
                                        targetGame.RomPath,
                                        StringComparison.OrdinalIgnoreCase) &&

                                    string.Equals(
                                        r.GroupId ?? "",
                                        targetGame.GroupId ?? "",
                                        StringComparison.OrdinalIgnoreCase) &&

                                    r.IsGroupParent == targetGame.IsGroupParent &&
                                    r.IsGroupChild == targetGame.IsGroupChild
                                );
                    }


                    // =========================================================
                    // ③ 第三順位
                    //    MameName 精確匹配
                    //
                    //    這是相容舊資料的 fallback。
                    // =========================================================

                    if (gridTarget == null &&
                        !string.IsNullOrWhiteSpace(targetGame.MameName))
                    {
                        gridTarget =
                            RomDataGrid.Items
                                .OfType<GameRom>()
                                .FirstOrDefault(r =>
                                    !string.IsNullOrWhiteSpace(r.MameName) &&
                                    string.Equals(
                                        r.MameName,
                                        targetGame.MameName,
                                        StringComparison.OrdinalIgnoreCase));
                    }


                    // =========================================================
                    // ④ 第四順位
                    //    RomPath 精確匹配
                    // =========================================================

                    if (gridTarget == null &&
                        !string.IsNullOrWhiteSpace(targetGame.RomPath))
                    {
                        gridTarget =
                            RomDataGrid.Items
                                .OfType<GameRom>()
                                .FirstOrDefault(r =>
                                    !string.IsNullOrWhiteSpace(r.RomPath) &&
                                    string.Equals(
                                        r.RomPath,
                                        targetGame.RomPath,
                                        StringComparison.OrdinalIgnoreCase));
                    }


                    // =========================================================
                    // ⑤ 最終恢復
                    // =========================================================

                    if (gridTarget != null)
                    {
                        _selectedGame = gridTarget;

                        RomDataGrid.SelectedItem = gridTarget;

                        RomDataGrid.ScrollIntoView(gridTarget);
                    }
                }


                // =====================================================
                // 11. 恢復圖片種類
                // =====================================================

                if (!string.IsNullOrEmpty(
                        currentCardImageType) &&
                    GameImageTabControl != null)
                {
                    var targetTab =
                        GameImageTabControl.Items
                            .Cast<TabItem>()
                            .FirstOrDefault(t =>
                                string.Equals(
                                    t.Header?.ToString(),
                                    currentCardImageType,
                                    StringComparison.OrdinalIgnoreCase));


                    if (targetTab != null)
                    {
                        GameImageTabControl.SelectedItem =
                            targetTab;
                    }
                    else
                    {
                        var titleTab =
                            GameImageTabControl.Items
                                .Cast<TabItem>()
                                .FirstOrDefault(t =>
                                    string.Equals(
                                        t.Header?.ToString(),
                                        "Title",
                                        StringComparison.OrdinalIgnoreCase));

                        if (titleTab != null)
                        {
                            GameImageTabControl.SelectedItem =
                                titleTab;
                        }
                        else if (
                            GameImageTabControl.Items.Count > 0)
                        {
                            GameImageTabControl.SelectedIndex =
                                0;
                        }
                    }
                }

                _previewDebounceTimer?.Stop();
                // =====================================================
                // 12. 最後更新右側 Preview
                // =====================================================

                UpdateRightPanelPreview();

                if (!string.IsNullOrEmpty(currentCardImageType) &&
                    GameImageTabControl != null)
                {
                    var finalTargetTab = GameImageTabControl.Items
                        .Cast<TabItem>()
                        .FirstOrDefault(t =>
                            string.Equals(
                                t.Header?.ToString(),
                                currentCardImageType,
                                StringComparison.OrdinalIgnoreCase));

                    if (finalTargetTab != null)
                    {
                        GameImageTabControl.SelectedItem = finalTargetTab;
                    }
                }
            }
            finally
            {
                // =====================================================
                // ⭐ 所有恢復工作都完成後才解除鎖定
                // =====================================================

                _isSwitchingViewMode =
                    false;
            }
        }        /// <summary>
                 /// 🌟 獨立的切換至現代卡片模式核心函式，供按鈕點擊與開機狀態還原共用
                 /// </summary>
        private async void SwitchToModernCardView(string targetImageType = "")
        {
            //=========================================================
            // 1. 設定全域狀態
            //=========================================================
            _isModernCardView = true;

            BtnToggleViewMode.Content = "🔄 切換為：傳統模式 (列表+預覽)";
            ModernModeOptionsPanel.Visibility = Visibility.Visible;

            ModernPaginationBar.Visibility =
                Visibility.Visible;

            TraditionalModePanel.Visibility = Visibility.Collapsed;

            // ⭐ 先不要顯示卡片。
            //    因為這裡可能還留著上一次卡片模式的舊圖片。
            RomCardListBox.Visibility = Visibility.Collapsed;
            // Modern 模式不提供資料編輯
            BtnToggleEdit.Visibility = Visibility.Collapsed;
            BtnCancelEdit.Visibility = Visibility.Collapsed;


            //=========================================================
            // 2. 同步圖片種類
            //=========================================================
            if (!string.IsNullOrEmpty(targetImageType) &&
                CmbCardImageType != null)
            {
                _isSyncingCardImageType = true;

                try
                {
                    foreach (ComboBoxItem item in CmbCardImageType.Items)
                    {
                        string itemText =
                            item.Content?.ToString() ?? string.Empty;

                        if (itemText.Contains(
                                targetImageType,
                                StringComparison.OrdinalIgnoreCase))
                        {
                            CmbCardImageType.SelectedItem = item;
                            break;
                        }
                    }
                }
                finally
                {
                    _isSyncingCardImageType = false;
                }
            }


            //=========================================================
            // 3. 載入目前卡片資料
            //=========================================================
            if (!_isRestoringState)
            {
                var currentFilteredList = GetCurrentFilteredGames();

                _allFilteredGames =
                    ApplyActiveSort(currentFilteredList ?? new List<GameRom>());

                //=====================================================
                // 4. 計算目前頁碼
                //=====================================================
                if (_selectedGame != null &&
                    _allFilteredGames.Contains(_selectedGame))
                {
                    int index =
                        _allFilteredGames.IndexOf(_selectedGame);

                    _currentPage =
                        (index / _pageSize) + 1;
                }
                else
                {
                    _currentPage = 1;
                }


                //=====================================================
                // 5. ⭐ 重要：
                //    在載入 Front / ScreenShot / Marquee...
                //    之前，先清掉上一個卡片模式留下的圖片
                //=====================================================
                const string defaultNoPhoto =
                    "pack://application:,,,/UI/images/No_Photo_Available.png";

                foreach (var game in _allFilteredGames)
                {
                    game.CoverImagePath = defaultNoPhoto;
                }


                //=====================================================
                // 6. ⭐ 明確指定這次要載入的圖片種類
                //
                //    不再讓 LoadPagedGamesAsync 自己猜 ComboBox
                //=====================================================
                await LoadPagedGamesAsync(
                    _allFilteredGames,
                    targetImageType);


                //=====================================================
                // 7. 恢復遊戲選取
                //=====================================================
                if (_selectedGame != null)
                {
                    RomCardListBox.SelectedItem = _selectedGame;
                    RomCardListBox.ScrollIntoView(_selectedGame);
                }
            }


            //=========================================================
            // 8. ⭐ 所有圖片都準備完成後，才顯示卡片
            //=========================================================
            RomCardListBox.Visibility = Visibility.Visible;
            // =========================================================
            // ⭐ 卡片第一次顯示後，等待 WPF 完成 Layout
            // =========================================================
            await Dispatcher.InvokeAsync(
                () => { },
                DispatcherPriority.Render);

            // =========================================================
            // ⭐ 現在 ActualWidth / ActualHeight 才可靠
            // =========================================================
            bool pageSizeChanged =
                RecalculateCardPageSize();

            // =========================================================
            // ⭐ PageSize 改變 → 重新計算頁數並重新載入
            // =========================================================
            if (pageSizeChanged)
            {
                _totalPages =
                    Math.Max(
                        1,
                        (int)Math.Ceiling(
                            (double)_allFilteredGames.Count /
                            _pageSize));

                _currentPage =
                    Math.Max(
                        1,
                        Math.Min(
                            _currentPage,
                            _totalPages));

                await LoadPagedGamesAsync(
                    _allFilteredGames);
            }
        }
        private void RomCardListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (_isEditingMode)
            {
                e.Handled = true;
                return;
            }

            if (RomCardListBox.SelectedItem is GameRom selectedRom)
            {
                e.Handled = true;
                LaunchGameWithDefaultEmulator(selectedRom);
            }
        }

        private void RomCardListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isRestoringState) return; // 🛡️ 還原中，禁止覆寫記錄與觸發重刷
            // 🎯 必須從 RomCardListBox 取得當前被點擊的卡片遊戲物件
            if (sender is ListBox listBox && listBox.SelectedItem is GameRom selectedRom)
            {
                _selectedGame = selectedRom;

                {
                    try
                    {
                        string currentTag = "ALL_GAMES";
                        if (PlatformTreeView.SelectedItem is TreeViewItem selectedNode && selectedNode.Tag != null)
                        {
                            currentTag = selectedNode.Tag.ToString()!;
                        }

                        string mameNameLine = !string.IsNullOrEmpty(selectedRom.MameName) ? selectedRom.MameName : string.Empty;
                        string currentMode = _isModernCardView ? "Modern" : "Traditional";
                        string currentImageType = _lastSelectedImageType ?? "Title";

                        string selectionType = selectedRom.IsGroupChild ? "Child" : selectedRom.IsGroupParent ? "Parent" : "Normal";

                        // 完美記錄當前卡片模式下的完整狀態
                        _pendingLastSelectedContent = $"{selectedRom.RomPath}\n{currentTag}\n{mameNameLine}\n{currentMode}\n{currentImageType}\n{selectionType}\n{NormalizeSortPropertyName(_activeSortPropertyName)}|{(_activeSortDirection == System.ComponentModel.ListSortDirection.Descending ? "Desc" : "Asc")}\n{selectedRom.GroupId ?? string.Empty}\n{selectedRom.Platform ?? string.Empty}";
                    }
                    catch { }
                }
            }
        }
        private async void CmbCardImageType_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // 🔒 程式自己同步圖片種類時，不要重複啟動圖片載入。
            if (_isSyncingCardImageType)
                return;

            if (!_isModernCardView)
                return;
            // 1. 當切換圖片種類時，把目前畫面上所有遊戲的封面路徑清空（或還原為預設圖）
            if (RomCardListBox?.ItemsSource is System.Collections.IEnumerable items)
            {
                string defaultNoPhoto = "pack://application:,,,/UI/images/No_Photo_Available.png";
                foreach (var game in _allFilteredGames)
                {
                    game.CoverImagePath = defaultNoPhoto;
                }
            }

            // 2. 立即重新載入目前可視範圍的新圖片種類
            await LoadPagedGamesAsync(_allFilteredGames);
        }
        // 1. 動態更新卡片圖片種類下拉選單（支援單一平台或多平台聯集）
        private void UpdateCardImageTypesDropdown(IEnumerable<GameRom> currentGames)
        {
            if (CmbCardImageType == null)
                return;

            // =========================================================
            // 1. 找出目前範圍有哪些平台
            // =========================================================

            var platforms = currentGames
                .Select(g => g.Platform)
                .Where(p => !string.IsNullOrEmpty(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();


            // =========================================================
            // 2. 收集所有圖片種類
            // =========================================================

            var allImageTypes =
                new HashSet<string>(
                    StringComparer.OrdinalIgnoreCase);

            foreach (var plat in platforms)
            {
                var platImageCfg =
                    LoadSinglePlatformConfig(plat);

                if (platImageCfg == null &&
                    plat.EndsWith(
                        "-SL",
                        StringComparison.OrdinalIgnoreCase))
                {
                    string cleanName =
                        plat.Substring(
                            0,
                            plat.Length - 3);

                    platImageCfg =
                        LoadSinglePlatformConfig(cleanName);
                }

                if (platImageCfg?.ImageTypes != null)
                {
                    foreach (var imgType in platImageCfg.ImageTypes)
                    {
                        if (!string.IsNullOrEmpty(imgType))
                        {
                            allImageTypes.Add(
                                imgType.Trim());
                        }
                    }
                }
            }


            // =========================================================
            // 3. 記住目前 ComboBox 選擇
            // =========================================================

            string previousSelected = string.Empty;

            if (CmbCardImageType.SelectedItem
                is ComboBoxItem selectedCombo)
            {
                previousSelected =
                    selectedCombo.Content?
                        .ToString()?
                        .Trim() ?? string.Empty;
            }


            // =========================================================
            // 4. ⭐⭐⭐ 關鍵修正
            //
            // 整個 ComboBox 重建期間，
            // 禁止 SelectionChanged 觸發圖片載入。
            //
            // 因為 Items.Clear()
            // SelectedItem
            // SelectedIndex
            //
            // 都可能觸發 CmbCardImageType_SelectionChanged。
            // =========================================================

            _isSyncingCardImageType = true;

            try
            {
                // -----------------------------------------------------
                // 清空原本項目
                // -----------------------------------------------------

                CmbCardImageType.Items.Clear();


                // -----------------------------------------------------
                // 建立新的圖片種類
                // -----------------------------------------------------

                if (allImageTypes.Count > 0)
                {
                    foreach (var typeName in allImageTypes)
                    {
                        CmbCardImageType.Items.Add(
                            new ComboBoxItem
                            {
                                Content = typeName
                            });
                    }
                }
                else
                {
                    CmbCardImageType.Items.Add(
                        new ComboBoxItem
                        {
                            Content = "Title"
                        });
                }


                // -----------------------------------------------------
                // 嘗試恢復原本選擇
                // -----------------------------------------------------

                bool restored = false;

                if (!string.IsNullOrEmpty(previousSelected))
                {
                    foreach (ComboBoxItem item
                             in CmbCardImageType.Items)
                    {
                        string itemText =
                            item.Content?
                                .ToString()?
                                .Trim() ?? string.Empty;

                        if (string.Equals(
                                itemText,
                                previousSelected,
                                StringComparison.OrdinalIgnoreCase))
                        {
                            CmbCardImageType.SelectedItem =
                                item;

                            restored = true;
                            break;
                        }
                    }
                }


                // -----------------------------------------------------
                // 如果原本選擇不存在，
                // 才選第一個
                // -----------------------------------------------------

                if (!restored &&
                    CmbCardImageType.Items.Count > 0)
                {
                    CmbCardImageType.SelectedIndex = 0;
                }
            }
            finally
            {
                // ⭐⭐⭐ ComboBox 重建完成
                // 現在才恢復正常 SelectionChanged 行為

                _isSyncingCardImageType = false;
            }
        }
        // 2. 非同步載入現代模式卡片封面圖片（完全對齊傳統模式的路徑與 Zip 讀取邏輯）
        private async Task LoadImagesForModernCardsAsync(List<GameRom> games)
        {
            if (games == null || games.Count == 0) return;

            string selectedImageType = "Title";
            if (CmbCardImageType != null)
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    if (CmbCardImageType.SelectedItem is ComboBoxItem selectedComboItem)
                    {
                        selectedImageType = selectedComboItem.Content?.ToString()?.Trim() ?? "Title";
                    }
                });
            }

            string[] priorityExtensions = new[] { ".jpg", ".jpeg", ".png", ".gif", ".bmp" };
            string defaultNoPhoto = "pack://application:,,,/UI/images/No_Photo_Available.png";

            // 1. 在背景執行緒批次運算，不卡住 UI
            await Task.Run(() =>
            {
                var configCache = new Dictionary<string, PlatformImageConfig?>(StringComparer.OrdinalIgnoreCase);

                foreach (var game in games)
                {
                    string? coverPathStr = game.CoverImagePath as string;
                    // 如果已經載入過真實圖片（非預設圖），則跳過不重複讀取，省下大量 IO
                    if (!string.IsNullOrEmpty(coverPathStr) && coverPathStr != defaultNoPhoto)
                    {
                        continue;
                    }

                    if (string.IsNullOrEmpty(game.Platform))
                    {
                        game.CoverImagePath = defaultNoPhoto;
                        continue;
                    }

                    string currentPlatformName = game.Platform;

                    if (!configCache.ContainsKey(currentPlatformName))
                    {
                        var cfg = LoadSinglePlatformConfig(currentPlatformName);
                        if (cfg == null && currentPlatformName.EndsWith("-SL", StringComparison.OrdinalIgnoreCase))
                        {
                            string cleanName = currentPlatformName.Substring(0, currentPlatformName.Length - 3);
                            cfg = LoadSinglePlatformConfig(cleanName);
                        }
                        configCache[currentPlatformName] = cfg;
                    }

                    var platImageCfg = configCache[currentPlatformName];
                    if (platImageCfg == null || platImageCfg.TypeDetails == null)
                    {
                        game.CoverImagePath = defaultNoPhoto;
                        continue;
                    }

                    string romFileNameWithoutExt = string.Empty;
                    bool isArcadePlatform = currentPlatformName.Equals("Arcade", StringComparison.OrdinalIgnoreCase) ||
                                            currentPlatformName.Contains("Arcade");

                    if (isArcadePlatform && !string.IsNullOrEmpty(game.MameName))
                    {
                        romFileNameWithoutExt = game.MameName;
                    }
                    else
                    {
                        romFileNameWithoutExt = !string.IsNullOrEmpty(game.RomFileName)
                            ? game.RomFileName
                            : Path.GetFileNameWithoutExtension(game.RomPath);
                    }

                    string foundImagePath = string.Empty;

                    var matchedPair = platImageCfg.TypeDetails.FirstOrDefault(kv =>
                        kv.Key.Trim().Equals(selectedImageType, StringComparison.OrdinalIgnoreCase));

                    if (!string.IsNullOrEmpty(matchedPair.Key))
                    {
                        var detail = matchedPair.Value;
                        string targetFolder = string.Empty;

                        var propFolder = detail.GetType().GetProperty("FolderPath");
                        if (propFolder != null) targetFolder = propFolder.GetValue(detail)?.ToString() ?? string.Empty;

                        if (string.IsNullOrEmpty(targetFolder))
                        {
                            var propZip = detail.GetType().GetProperty("ZipPath");
                            if (propZip != null) targetFolder = propZip.GetValue(detail)?.ToString() ?? string.Empty;
                        }
                        if (string.IsNullOrEmpty(targetFolder))
                        {
                            var propPath = detail.GetType().GetProperty("Path");
                            if (propPath != null) targetFolder = propPath.GetValue(detail)?.ToString() ?? string.Empty;
                        }

                        if (!string.IsNullOrEmpty(targetFolder))
                        {
                            string zipFilePath = targetFolder.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                                ? targetFolder
                                : targetFolder + ".zip";

                            if (File.Exists(zipFilePath) && zipFilePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                            {
                                try
                                {
                                    using (var archive = System.IO.Compression.ZipFile.OpenRead(zipFilePath))
                                    {
                                        foreach (var ext in priorityExtensions)
                                        {
                                            string targetEntryName = romFileNameWithoutExt + ext;
                                            var entry = archive.Entries.FirstOrDefault(e =>
                                                e.FullName.Equals(targetEntryName, StringComparison.OrdinalIgnoreCase) ||
                                                e.Name.Equals(targetEntryName, StringComparison.OrdinalIgnoreCase));

                                            if (entry != null)
                                            {
                                                string tempDir = Path.Combine(Path.GetTempPath(), "QuickPlay_CardCache");
                                                Directory.CreateDirectory(tempDir);
                                                string tempFile = Path.Combine(tempDir, romFileNameWithoutExt + ext);

                                                if (!File.Exists(tempFile))
                                                {
                                                    entry.ExtractToFile(tempFile, true);
                                                }
                                                foundImagePath = tempFile;
                                                break;
                                            }
                                        }
                                    }
                                }
                                catch { }
                            }
                            else if (Directory.Exists(targetFolder))
                            {
                                foreach (var ext in priorityExtensions)
                                {
                                    string candidatePath = Path.Combine(targetFolder, romFileNameWithoutExt + ext);
                                    if (File.Exists(candidatePath))
                                    {
                                        foundImagePath = candidatePath;
                                        break;
                                    }
                                }
                            }
                        }
                    }

                    game.CoverImagePath = string.IsNullOrEmpty(foundImagePath) ? defaultNoPhoto : foundImagePath;
                }
            });

            // 2. 在 UI 執行緒局部重新整理清單
            await Dispatcher.InvokeAsync(() =>
            {
                RomCardListBox?.Items.Refresh();
            });
        }
        // 3. 下拉選單變更時自動重新載入圖片
        private bool _isEvaluatingScroll = false;
        // 🌟 建立全域或類別級別的組態快取，避免重複讀取硬碟 JSON
        private readonly Dictionary<string, PlatformImageConfig?> _globalConfigCache = new Dictionary<string, PlatformImageConfig?>(StringComparer.OrdinalIgnoreCase);

        // 1. 捲動事件觸發（採用更輕量、高頻率的防抖動）
        private async void RomCardListBox_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (_isEvaluatingScroll || RomCardListBox == null) return;
            _isEvaluatingScroll = true;

            try
            {
                // 縮短延遲至 80ms，確保滑動時圖檔能更快補上
                await Task.Delay(80);
                await LoadVisibleCardsImagesOptimizedAsync();
            }
            finally
            {
                _isEvaluatingScroll = false;
            }
        }

        // 2. 高效能可視範圍載入核心
        private async Task LoadVisibleCardsImagesOptimizedAsync()
        {
            if (RomCardListBox == null || RomCardListBox.Items.Count == 0) return;

            string selectedImageType = "Title";
            if (CmbCardImageType != null)
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    if (CmbCardImageType.SelectedItem is ComboBoxItem selectedComboItem)
                    {
                        selectedImageType = selectedComboItem.Content?.ToString()?.Trim() ?? "Title";
                    }
                });
            }

            string[] priorityExtensions = new[] { ".jpg", ".jpeg", ".png", ".gif", ".bmp" };
            string defaultNoPhoto = "pack://application:,,,/UI/images/No_Photo_Available.png";

            // 取得當前 ScrollViewer 的可視範圍索引（省去耗時的 ContainerFromItem 迴圈）
            var scrollViewer = GetDescendantByType<ScrollViewer>(RomCardListBox);
            if (scrollViewer == null) return;

            List<GameRom> visibleGames = new List<GameRom>();

            await Dispatcher.InvokeAsync(() =>
            {
                int totalItems = RomCardListBox.Items.Count;
                // 粗略估算每張卡片的高度（可依實際 UI 調整，假設每行卡片高度約 220px）
                double verticalOffset = scrollViewer.VerticalOffset;
                double viewportHeight = scrollViewer.ViewportHeight;

                int itemsPerRow =
                    Math.Max(1, _pageColumns);
                int estimatedRowHeight = 220;

                int startRow = Math.Max(0, (int)(verticalOffset / estimatedRowHeight) - 1);
                int endRow = Math.Min((int)((verticalOffset + viewportHeight) / estimatedRowHeight) + 2, totalItems / itemsPerRow + 1);

                int startIndex = Math.Max(0, startRow * itemsPerRow);
                int endIndex = Math.Min(totalItems, (endRow + 1) * itemsPerRow);

                for (int i = startIndex; i < endIndex; i++)
                {
                    if (RomCardListBox.Items[i] is GameRom game)
                    {
                        string? coverPathStr = game.CoverImagePath as string;
                        if (string.IsNullOrEmpty(coverPathStr) || coverPathStr == defaultNoPhoto)
                        {
                            visibleGames.Add(game);
                        }
                    }
                }
            });

            if (visibleGames.Count == 0) return;

            // 在背景執行緒批次運算
            await Task.Run(() =>
            {
                foreach (var game in visibleGames)
                {
                    string? coverPathStr = game.CoverImagePath as string;
                    if (!string.IsNullOrEmpty(coverPathStr) && coverPathStr != defaultNoPhoto)
                        continue;

                    if (string.IsNullOrEmpty(game.Platform))
                    {
                        game.CoverImagePath = defaultNoPhoto;
                        continue;
                    }

                    string currentPlatformName = game.Platform;

                    // 使用記憶體快取，避免重複讀取 JSON 檔案
                    lock (_globalConfigCache)
                    {
                        if (!_globalConfigCache.ContainsKey(currentPlatformName))
                        {
                            var cfg = LoadSinglePlatformConfig(currentPlatformName);
                            if (cfg == null && currentPlatformName.EndsWith("-SL", StringComparison.OrdinalIgnoreCase))
                            {
                                string cleanName = currentPlatformName.Substring(0, currentPlatformName.Length - 3);
                                cfg = LoadSinglePlatformConfig(cleanName);
                            }
                            _globalConfigCache[currentPlatformName] = cfg;
                        }
                    }

                    var platImageCfg = _globalConfigCache[currentPlatformName];
                    if (platImageCfg?.TypeDetails == null)
                    {
                        game.CoverImagePath = defaultNoPhoto;
                        continue;
                    }

                    string romFileNameWithoutExt = string.Empty;
                    bool isArcadePlatform = currentPlatformName.Equals("Arcade", StringComparison.OrdinalIgnoreCase) ||
                                            currentPlatformName.Contains("Arcade");

                    if (isArcadePlatform && !string.IsNullOrEmpty(game.MameName))
                    {
                        romFileNameWithoutExt = game.MameName;
                    }
                    else
                    {
                        romFileNameWithoutExt = !string.IsNullOrEmpty(game.RomFileName)
                            ? game.RomFileName
                            : Path.GetFileNameWithoutExtension(game.RomPath);
                    }

                    string foundImagePath = string.Empty;
                    var matchedPair = platImageCfg.TypeDetails.FirstOrDefault(kv =>
                        kv.Key.Trim().Equals(selectedImageType, StringComparison.OrdinalIgnoreCase));

                    if (!string.IsNullOrEmpty(matchedPair.Key))
                    {
                        var detail = matchedPair.Value;
                        string targetFolder = detail.FolderPath ?? detail.ZipPath ?? string.Empty;

                        if (!string.IsNullOrEmpty(targetFolder))
                        {
                            string zipFilePath = targetFolder.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                                ? targetFolder
                                : targetFolder + ".zip";

                            if (File.Exists(zipFilePath) && zipFilePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                            {
                                try
                                {
                                    using (var archive = System.IO.Compression.ZipFile.OpenRead(zipFilePath))
                                    {
                                        foreach (var ext in priorityExtensions)
                                        {
                                            string targetEntryName = romFileNameWithoutExt + ext;
                                            var entry = archive.Entries.FirstOrDefault(e =>
                                                e.Name.Equals(targetEntryName, StringComparison.OrdinalIgnoreCase));

                                            if (entry != null)
                                            {
                                                string tempDir = Path.Combine(Path.GetTempPath(), "QuickPlay_CardCache");
                                                Directory.CreateDirectory(tempDir);
                                                string tempFile = Path.Combine(tempDir, romFileNameWithoutExt + ext);

                                                if (!File.Exists(tempFile))
                                                {
                                                    entry.ExtractToFile(tempFile, true);
                                                }
                                                foundImagePath = tempFile;
                                                break;
                                            }
                                        }
                                    }
                                }
                                catch { }
                            }
                            else if (Directory.Exists(targetFolder))
                            {
                                foreach (var ext in priorityExtensions)
                                {
                                    string candidatePath = Path.Combine(targetFolder, romFileNameWithoutExt + ext);
                                    if (File.Exists(candidatePath))
                                    {
                                        foundImagePath = candidatePath;
                                        break;
                                    }
                                }
                            }
                        }
                    }

                    game.CoverImagePath = string.IsNullOrEmpty(foundImagePath) ? defaultNoPhoto : foundImagePath;
                }
            });

            // 局部更新 UI
            await Dispatcher.InvokeAsync(() =>
            {
                RomCardListBox?.Items.Refresh();
            });
        }
        private List<GameRom> GetCurrentFilteredGames()
        {
            // 依據目前的搜尋狀態或選中的節點，回傳正確的過濾後清單
            if (_isSearching)
            {
                return RomDataGrid.ItemsSource as List<GameRom> ?? new List<GameRom>();
            }

            // 如果是從畫面上的資料繫結取得
            if (RomDataGrid.ItemsSource is System.Collections.IEnumerable itemsSource)
            {
                return itemsSource.Cast<GameRom>().ToList();
            }

            return _allScannedRoms;
        }
        private async Task LoadPagedGamesAsync(List<GameRom> sourceGames, string? imageTypeOverride = null)
        {
            // ⭐ 每次卡片載入都取得新的世代。
            // 搜尋 → 清除搜尋 → 翻頁等連續操作時，舊的非同步圖片載入
            // 即使晚一步完成，也不得把最新頁面覆蓋掉。
            long loadGeneration = System.Threading.Interlocked.Increment(
                ref _cardLoadGeneration);

            _allFilteredGames = sourceGames ?? new List<GameRom>();
            _totalPages = Math.Max(1, (int)Math.Ceiling((double)_allFilteredGames.Count / _pageSize));

            // 確保當前頁碼不超出範圍
            if (_currentPage > _totalPages) _currentPage = _totalPages;
            if (_currentPage < 1) _currentPage = 1;

            // 切出當前頁面的 18 筆遊戲
            var pagedList = _allFilteredGames
                .Skip((_currentPage - 1) * _pageSize)
                .Take(_pageSize)
                .Where(g => g != null)
                .ToList();

            string defaultNoPhoto = "pack://application:,,,/UI/images/No_Photo_Available.png";

            // 1. 取得目前下拉選單（CmbCardImageType）所選取的圖片種類標頭
            string selectedImageType = "title";
            // ⭐ 如果呼叫端明確指定圖片種類，優先使用指定值。
            //    切換模式時就不再依賴 ComboBox 當下的 UI 狀態。
            if (!string.IsNullOrWhiteSpace(imageTypeOverride))
            {
                selectedImageType = imageTypeOverride.Trim();
            }
            else if (CmbCardImageType?.SelectedItem is ComboBoxItem selectedComboItem)
            {
                string contentStr = selectedComboItem.Content?.ToString() ?? string.Empty;
                if (contentStr.Contains("("))
                {
                    int startIdx = contentStr.IndexOf('(') + 1;
                    int endIdx = contentStr.IndexOf(')');
                    if (endIdx > startIdx)
                    {
                        selectedImageType = contentStr.Substring(startIdx, endIdx - startIdx).Trim();
                    }
                }
                else
                {
                    selectedImageType = contentStr.Trim();
                }
            }

            // 2. 在背景執行緒中使用您原本的 ZIP 讀取與資料夾搜尋邏輯，取得 byte[]
            var loadedData = await Task.Run(() =>
            {
                string[] priorityExtensions = new[] { ".jpg", ".jpeg", ".png", ".gif", ".bmp" };
                var results = new Dictionary<GameRom, byte[]>();

                foreach (var game in pagedList)
                {
                    string currentPlatformName = game.Platform ?? string.Empty;
                    byte[]? imageBytes = null;

                    if (!string.IsNullOrEmpty(currentPlatformName))
                    {
                        var platImageCfg = LoadSinglePlatformConfig(currentPlatformName);
                        if (platImageCfg == null && currentPlatformName.EndsWith("-SL", StringComparison.OrdinalIgnoreCase))
                        {
                            string cleanName = currentPlatformName.Substring(0, currentPlatformName.Length - 3);
                            platImageCfg = LoadSinglePlatformConfig(cleanName);
                        }

                        if (platImageCfg != null && platImageCfg.TypeDetails != null)
                        {
                            string romFileNameWithoutExt = string.Empty;
                            bool isArcadePlatform = currentPlatformName.Equals("Arcade", StringComparison.OrdinalIgnoreCase) || currentPlatformName.Contains("Arcade");

                            if (isArcadePlatform && !string.IsNullOrEmpty(game.MameName))
                            {
                                romFileNameWithoutExt = game.MameName;
                            }
                            else
                            {
                                romFileNameWithoutExt = !string.IsNullOrEmpty(game.RomFileName)
                                    ? game.RomFileName
                                    : Path.GetFileNameWithoutExtension(game.RomPath);
                            }

                            var matchedPair = platImageCfg.TypeDetails.FirstOrDefault(kv =>
                                kv.Key.Trim().Equals(selectedImageType.Trim(), StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(kv.Value?.GetType().GetProperty("TypeName")?.GetValue(kv.Value)?.ToString(), selectedImageType, StringComparison.OrdinalIgnoreCase));

                            var detail = matchedPair.Value;
                            if (detail != null)
                            {
                                string targetFolder = string.Empty;
                                var propFolder = detail.GetType().GetProperty("FolderPath");
                                if (propFolder != null) targetFolder = propFolder.GetValue(detail)?.ToString() ?? string.Empty;

                                if (string.IsNullOrEmpty(targetFolder))
                                {
                                    var propZip = detail.GetType().GetProperty("ZipPath");
                                    if (propZip != null) targetFolder = propZip.GetValue(detail)?.ToString() ?? string.Empty;
                                }
                                if (string.IsNullOrEmpty(targetFolder))
                                {
                                    var propPath = detail.GetType().GetProperty("Path");
                                    if (propPath != null) targetFolder = propPath.GetValue(detail)?.ToString() ?? string.Empty;
                                }

                                string targetDir = targetFolder;

                                if (!string.IsNullOrEmpty(targetDir))
                                {
                                    string zipFilePath = targetDir.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                                        ? targetDir
                                        : targetDir + ".zip";

                                    // A. 採用您原本的 ZIP 壓縮檔讀取方法
                                    if (File.Exists(zipFilePath) && zipFilePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                                    {
                                        try
                                        {
                                            using (var archive = System.IO.Compression.ZipFile.OpenRead(zipFilePath))
                                            {
                                                foreach (var ext in priorityExtensions)
                                                {
                                                    string targetEntryName = romFileNameWithoutExt + ext;
                                                    var entry = archive.Entries.FirstOrDefault(e =>
                                                        e.FullName.Equals(targetEntryName, StringComparison.OrdinalIgnoreCase) ||
                                                        e.Name.Equals(targetEntryName, StringComparison.OrdinalIgnoreCase));

                                                    if (entry != null)
                                                    {
                                                        using (var stream = entry.Open())
                                                        using (var ms = new MemoryStream())
                                                        {
                                                            stream.CopyTo(ms);
                                                            imageBytes = ms.ToArray();
                                                        }
                                                        break;
                                                    }
                                                }
                                            }
                                        }
                                        catch { }
                                    }
                                    // B. 採用您原本的實體資料夾讀取方法
                                    else if (Directory.Exists(targetDir))
                                    {
                                        foreach (var ext in priorityExtensions)
                                        {
                                            string candidatePath = Path.Combine(targetDir, romFileNameWithoutExt + ext);
                                            if (File.Exists(candidatePath))
                                            {
                                                try
                                                {
                                                    imageBytes = File.ReadAllBytes(candidatePath);
                                                    break;
                                                }
                                                catch { }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }

                    if (imageBytes != null && imageBytes.Length > 0)
                    {
                        results[game] = imageBytes;
                    }
                }
                return results;
            });

            // ⭐ 本次載入已經過期，直接丟棄。
            if (loadGeneration != System.Threading.Interlocked.Read(ref _cardLoadGeneration))
                return;

            // 3. 在主執行緒將位元組轉為 WPF 專用的 BitmapImage 賦值給遊戲物件
            foreach (var game in pagedList)
            {
                if (loadedData.TryGetValue(game, out byte[]? bytes) && bytes != null)
                {
                    try
                    {
                        var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                        bitmap.BeginInit();
                        bitmap.StreamSource = new MemoryStream(bytes);
                        bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                        // ⭐ 避免部分 JPG 的 ICC Color Profile
                        //    造成 WPF BitmapImage.EndInit() 發生
                        //    System.ArgumentException
                        bitmap.CreateOptions =
                            System.Windows.Media.Imaging
                                .BitmapCreateOptions.IgnoreColorProfile;
                        bitmap.EndInit();
                        bitmap.Freeze(); // 關鍵：凍結物件以確保跨執行緒高效能渲染
                        game.CoverImagePath = bitmap;
                    }
                    catch
                    {
                        game.CoverImagePath = defaultNoPhoto;
                    }
                }
                else
                {
                    game.CoverImagePath = defaultNoPhoto;
                }
            }

            // 4. 繫結至 UI 並刷新
            if (loadGeneration != System.Threading.Interlocked.Read(ref _cardLoadGeneration))
                return;

            if (RomCardListBox != null)
            {
                RomCardListBox.ItemsSource = pagedList;
                RomCardListBox.Items.Refresh();

                if (_isCrossPlatformKeywordSearch &&
                    _crossPlatformKeywordSearchSourceSelection != null)
                {
                    var targetRom = FindCrossPlatformKeywordSearchTarget(pagedList);
                    if (targetRom != null)
                    {
                        RomCardListBox.SelectedItem = targetRom;
                        _selectedGame = targetRom;
                        RomCardListBox.ScrollIntoView(targetRom);
                    }
                }
            }

            // ⭐ 卡片容器完成產生後，在遊戲名稱前補上 18+ 符號。
            ApplyCard18PlusMarkers();

            UpdatePaginationUI();
        }
        // =========================================================
        // ⭐ v39：卡片模式 18+ 視覺標記（紅色符號）
        //
        // 只在卡片模式的遊戲名稱前顯示「🔞」。
        // 不修改 GameRom.RomName，也不寫入任何資料 / Cache / Delta。
        // Parent / Child 各自依自己的 Is18Plus 狀態顯示。
        // =========================================================
        private void ApplyCard18PlusMarkers()
        {
            if (!_isModernCardView || RomCardListBox == null)
                return;

            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_isModernCardView || RomCardListBox == null)
                    return;

                RomCardListBox.UpdateLayout();

                for (int i = 0; i < RomCardListBox.Items.Count; i++)
                {
                    if (RomCardListBox.ItemContainerGenerator.ContainerFromIndex(i)
                        is not ListBoxItem item)
                    {
                        continue;
                    }

                    if (item.DataContext is not GameRom game)
                        continue;

                    TextBlock? nameTextBlock =
                        FindCardGameNameTextBlock(item, game);

                    if (nameTextBlock == null)
                        continue;

                    string currentText = nameTextBlock.Text ?? string.Empty;

                    // v39：不再把「🔞」直接塞進 TextBlock.Text，
                    // 改用 Inline Run，讓 18+ 符號可以單獨使用紅色。
                    // 這樣遊戲名稱本身仍維持原本的文字與樣式。
                    if (currentText.StartsWith("🔞 ", StringComparison.Ordinal))
                    {
                        currentText = currentText.Substring(2);
                    }

                    nameTextBlock.ClearValue(TextBlock.TextProperty);
                    nameTextBlock.Inlines.Clear();

                    if (game.Is18Plus)
                    {
                        var markerRun = new System.Windows.Documents.Run("🔞 ")
                        {
                            Foreground = System.Windows.Media.Brushes.Red
                        };
                        nameTextBlock.Inlines.Add(markerRun);
                    }

                    nameTextBlock.Inlines.Add(new System.Windows.Documents.Run(currentText));
                }
            }), DispatcherPriority.Loaded);
        }

        private TextBlock? FindCardGameNameTextBlock(
            DependencyObject root,
            GameRom game)
        {
            TextBlock? best = null;
            int bestScore = -1;

            string romName = game.RomName ?? string.Empty;
            string alternativeName = game.AlternativeName ?? string.Empty;

            foreach (DependencyObject child in GetVisualDescendants(root))
            {
                if (child is not TextBlock tb)
                    continue;

                // 讀取 TextBlock 原本的 Binding，優先找真正綁定 RomName 的文字。
                var bindingExpression =
                    System.Windows.Data.BindingOperations
                        .GetBindingExpressionBase(tb, TextBlock.TextProperty);

                int score = 0;

                if (bindingExpression?.ParentBindingBase is System.Windows.Data.Binding binding)
                {
                    string path = binding.Path?.Path ?? string.Empty;

                    if (string.Equals(path, nameof(GameRom.RomName),
                        StringComparison.OrdinalIgnoreCase))
                    {
                        score = 100;
                    }
                    else if (path.Contains(nameof(GameRom.RomName),
                        StringComparison.OrdinalIgnoreCase))
                    {
                        score = 80;
                    }
                }

                string text = tb.Text ?? string.Empty;

                if (string.Equals(text, romName,
                    StringComparison.Ordinal))
                {
                    score = Math.Max(score, 90);
                }
                else if (!string.IsNullOrEmpty(alternativeName) &&
                         string.Equals(text, alternativeName,
                             StringComparison.Ordinal))
                {
                    score = Math.Max(score, 85);
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    best = tb;
                }
            }

            return bestScore >= 80 ? best : null;
        }

        private IEnumerable<DependencyObject> GetVisualDescendants(
            DependencyObject root)
        {
            if (root == null)
                yield break;

            int count = VisualTreeHelper.GetChildrenCount(root);

            for (int i = 0; i < count; i++)
            {
                DependencyObject child =
                    VisualTreeHelper.GetChild(root, i);

                yield return child;

                foreach (DependencyObject descendant in
                         GetVisualDescendants(child))
                {
                    yield return descendant;
                }
            }
        }

        private void UpdatePaginationUI()
        {
            if (TxtCurrentPageInput != null)
            {
                TxtCurrentPageInput.Text = _currentPage.ToString();
            }

            if (TxtTotalPages != null)
            {
                TxtTotalPages.Text = $" / {_totalPages} 頁";
            }

            if (PageSlider != null)
            {
                // 透過 Dispatcher 強制在 UI 佇列中更新拉條，避免渲染衝突
                Dispatcher.InvokeAsync(() =>
                {
                    PageSlider.Maximum = Math.Max(1, _totalPages);
                    PageSlider.Value = _currentPage;
                }, System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }

        // 1. 第一頁按鈕
        private async void BtnFirstPage_Click(object sender, RoutedEventArgs e)
        {
            if (_currentPage > 1)
            {
                _currentPage = 1;
                await LoadPagedGamesAsync(_allFilteredGames);
            }
        }

        // 2. 上一頁按鈕
        private async void BtnPrevPage_Click(object sender, RoutedEventArgs e)
        {
            if (_currentPage > 1)
            {
                _currentPage--;
                await LoadPagedGamesAsync(_allFilteredGames);
            }
        }

        // 3. 下一頁按鈕
        private async void BtnNextPage_Click(object sender, RoutedEventArgs e)
        {
            if (_currentPage < _totalPages)
            {
                _currentPage++;
                await LoadPagedGamesAsync(_allFilteredGames);
            }
        }

        // 4. 最後一頁按鈕
        private async void BtnLastPage_Click(object sender, RoutedEventArgs e)
        {
            if (_currentPage < _totalPages)
            {
                _currentPage = _totalPages;
                await LoadPagedGamesAsync(_allFilteredGames);
            }
        }

        // 5. 拉條拖曳完成後換頁
        private async void PageSlider_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
        {
            int targetPage = (int)PageSlider.Value;
            if (targetPage != _currentPage)
            {
                _currentPage = targetPage;
                await LoadPagedGamesAsync(_allFilteredGames);
            }
        }

        // 6. 頁碼手動輸入框按 Enter 換頁
        private async void TxtCurrentPageInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                // 🎯 阻止事件冒泡，避免觸發畫面上其他預設的 Enter 按鈕（如搜尋選單）
                e.Handled = true;

                if (int.TryParse(TxtCurrentPageInput.Text, out int targetPage))
                {
                    if (targetPage >= 1 && targetPage <= _totalPages)
                    {
                        if (targetPage != _currentPage)
                        {
                            _currentPage = targetPage;
                            await LoadPagedGamesAsync(_allFilteredGames);
                        }
                    }
                    else
                    {
                        // 輸入超出範圍時還原為當前頁碼
                        TxtCurrentPageInput.Text = _currentPage.ToString();
                    }
                }
            }
        }
        private async void RomCardListBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            // 防止預設的內部滾動行為
            e.Handled = true;

            // 滾輪向上滾動 ➔ 上一頁
            if (e.Delta > 0)
            {
                if (_currentPage > 1)
                {
                    _currentPage--;
                    await LoadPagedGamesAsync(_allFilteredGames);
                }
            }
            // 滾輪向下滾動 ➔ 下一頁
            else if (e.Delta < 0)
            {
                if (_currentPage < _totalPages)
                {
                    _currentPage++;
                    await LoadPagedGamesAsync(_allFilteredGames);
                }
            }
        }
        private void RomCardContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            if (sender is not ContextMenu menu)
                return;


            // =========================================================
            // 1. 取得目前卡片模式選中的遊戲
            // =========================================================
            if (RomCardListBox?.SelectedItem is not GameRom selectedRom)
                return;


            // =========================================================
            // 2. 找到「使用指定模擬器執行」
            // =========================================================
            var itemLaunchWith = menu.Items
                .OfType<MenuItem>()
                .FirstOrDefault(i => i.Name == "CardMenuLaunchWith");


            // =========================================================
            // 3. 每次右鍵開啟都重新建立模擬器清單
            // =========================================================
            if (itemLaunchWith != null)
            {
                itemLaunchWith.Items.Clear();


                // =====================================================
                // 4. 只有可執行遊戲才顯示
                // =====================================================
                if (!selectedRom.IsExecutable)
                {
                    itemLaunchWith.Visibility =
                        Visibility.Collapsed;
                }
                else
                {
                    // =================================================
                    // 5. 使用共用函式建立模擬器子選單
                    // =================================================
                    BuildEmulatorLaunchMenu(
                        itemLaunchWith,
                        selectedRom);


                    // =================================================
                    // 6. 如果沒有任何模擬器，就隱藏整個選項
                    // =================================================
                    itemLaunchWith.Visibility =
                        itemLaunchWith.Items.Count == 0
                            ? Visibility.Collapsed
                            : Visibility.Visible;
                }
            }


            // =========================================================
            // 📂 Group Parent：展開 / 收合群組
            // =========================================================
            var itemToggleGroup = menu.Items
                .OfType<MenuItem>()
                .FirstOrDefault(i => i.Name == "CardMenuToggleGroup");

            if (itemToggleGroup != null)
            {
                // 只有 Group Parent 才顯示
                if (selectedRom.IsGroupParent)
                {
                    itemToggleGroup.Visibility =
                        Visibility.Visible;

                    // 根據目前狀態動態切換文字
                    itemToggleGroup.Header =
                        selectedRom.IsGroupExpanded
                            ? "📁 收合群組"
                            : "📂 展開群組";
                }
                else
                {
                    itemToggleGroup.Visibility =
                        Visibility.Collapsed;
                }
            }


            // =========================================================
            // ⭐ 標記為不可執行 / 恢復為可執行
            // =========================================================
            var itemToggleExecutable = menu.Items
                .OfType<MenuItem>()
                .FirstOrDefault(
                    i => i.Name == "CardMenuToggleExecutable");

            if (itemToggleExecutable != null)
            {
                // 卡片模式目前一次只操作一張卡片
                itemToggleExecutable.Visibility =
                    Visibility.Visible;

                // 根據目前 IsExecutable 狀態動態切換文字
                itemToggleExecutable.Header =
                    selectedRom.IsExecutable
                        ? "❌ 標記為不可執行"
                        : "⭕ 恢復為可執行";
            }

            // =========================================================
            // ⭐ 加入我的最愛 / 移出我的最愛
            // =========================================================
            var itemToggleFavorite = menu.Items
                .OfType<MenuItem>()
                .FirstOrDefault(
                    i => i.Name == "CardMenuToggleFavorite");

            if (itemToggleFavorite != null)
            {
                itemToggleFavorite.Visibility =
                    Visibility.Visible;

                itemToggleFavorite.Header =
                    selectedRom.IsFavorite
                        ? "❌ 移出我的最愛"
                        : "⭐ 加入我的最愛";
            }
            // =========================================================
            // 📚 經典系列：加入 / 移出
            // =========================================================

            var itemAddToSeries = menu.Items
                .OfType<MenuItem>()
                .FirstOrDefault(
                    i => i.Name == "CardMenuAddToSeries");

            var itemRemoveFromSeries = menu.Items
                .OfType<MenuItem>()
                .FirstOrDefault(
                    i => i.Name == "CardMenuRemoveFromSeries");


            // =========================================================
            // ➕ 加入經典系列
            // =========================================================

            if (itemAddToSeries != null)
            {
                // 每次開啟右鍵選單都重新建立系列清單
                itemAddToSeries.Items.Clear();

                itemAddToSeries.Visibility =
                    Visibility.Visible;


                if (_customSeries.Count == 0)
                {
                    var noSeriesItem = new MenuItem
                    {
                        Header = "(目前尚未建立任何系列)",
                        IsEnabled = false
                    };

                    itemAddToSeries.Items.Add(
                        noSeriesItem);
                }
                else
                {
                    foreach (var series in _customSeries)
                    {
                        var subItem = new MenuItem
                        {
                            Header = $"⭐ {series.SeriesName}",
                            Tag = series.SeriesName
                        };


                        subItem.Click += async (subSender, subE) =>
                        {
                            if (subSender is not MenuItem clickItem ||
                                clickItem.Tag == null)
                            {
                                return;
                            }


                            string targetSeries =
                                clickItem.Tag.ToString()!;


                            // =================================================
                            // 收集真正要加入系列的遊戲
                            //
                            // Group Parent
                            //     → 自動加入所有 Child
                            //
                            // 一般遊戲 / Child
                            //     → 只加入自己
                            // =================================================

                            var targetRomsToAssign =
                                new List<GameRom>();


                            if (selectedRom.IsGroupParent)
                            {
                                if (!string.IsNullOrEmpty(
                                        selectedRom.GroupId) &&
                                    _groupMap.TryGetValue(
                                        selectedRom.GroupId,
                                        out var children) &&
                                    children != null)
                                {
                                    foreach (var child in children)
                                    {
                                        if (!targetRomsToAssign.Contains(child))
                                        {
                                            targetRomsToAssign.Add(child);
                                        }
                                    }
                                }
                            }
                            else
                            {
                                targetRomsToAssign.Add(
                                    selectedRom);
                            }


                            if (targetRomsToAssign.Count == 0)
                            {
                                TxtStatus.Text =
                                    "⚠️ 沒有可加入經典系列的有效遊戲項目。";

                                return;
                            }


                            // =================================================
                            // 寫入 Series
                            // =================================================

                            TxtStatus.Text =
                                $"📦 正在將【{targetRomsToAssign.Count}】款項目加入經典系列【{targetSeries}】...";


                            foreach (var rom in targetRomsToAssign)
                            {
                                rom.Series =
                                    targetSeries;
                            }


                            // =================================================
                            // 儲存 + 重新整理
                            // =================================================

                            if (!_isModernCardView && _isEditingMode)
                                _suppressDataGridAutoScrollAfterBatch = true;

                            await SaveRomCacheToDiskAsync();

                            RefreshListKeepSearchMode();


                            TxtStatus.Text =
                                $"✅ 已將【{targetRomsToAssign.Count}】款項目成功加入經典系列：{targetSeries}，並維持當前視野。";
                        };


                        itemAddToSeries.Items.Add(
                            subItem);
                    }
                }
            }


            // =========================================================
            // ❌ 移出經典系列
            // =========================================================

            if (itemRemoveFromSeries != null)
            {
                // 只有目前遊戲真的有 Series 才顯示
                itemRemoveFromSeries.Visibility =
                    string.IsNullOrWhiteSpace(selectedRom.Series)
                        ? Visibility.Collapsed
                        : Visibility.Visible;
            }
        }
        private void BuildEmulatorLaunchMenu(MenuItem menuLaunchWith, GameRom selectedRom)
        {
            if (menuLaunchWith == null || selectedRom == null)
                return;

            menuLaunchWith.Items.Clear();

            if (!selectedRom.IsExecutable)
                return;

            var currentPlatformConfig = _customPlatforms.FirstOrDefault(p =>
                p.PlatformName.Equals(
                    selectedRom.Platform,
                    StringComparison.OrdinalIgnoreCase));

            if (currentPlatformConfig != null &&
                currentPlatformConfig.Emulators != null &&
                currentPlatformConfig.Emulators.Count > 0)
            {
                foreach (var emu in currentPlatformConfig.Emulators)
                {
                    var emuItem = new MenuItem
                    {
                        Header = $"▶ 使用 {emu.EmulatorName} 啟動",
                        Tag = emu
                    };

                    emuItem.Click += (subSender, subE) =>
                    {
                        if (subSender is MenuItem clickedItem &&
                            clickedItem.Tag is Emulator selectedEmu)
                        {
                            // 🎯 檢查哨
                            if (ValidateEmulatorLaunch(selectedEmu))
                            {
                                ExecuteRomWithEmulator(selectedRom, selectedEmu);
                            }
                        }
                    };

                    menuLaunchWith.Items.Add(emuItem);
                }
            }
            else
            {
                var noEmuItem = new MenuItem
                {
                    Header = "(此平台尚未設定任何模擬器)",
                    IsEnabled = false
                };

                menuLaunchWith.Items.Add(noEmuItem);
            }
        }
        private void RomCardListBox_PreviewKeyDown(object? sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key != System.Windows.Input.Key.Enter)
                return;

            if (_isEditingMode)
                return;

            if (e.OriginalSource is System.Windows.Controls.TextBox)
                return;

            if (RomCardListBox.SelectedItem is GameRom selectedRom)
            {
                e.Handled = true;

                // 這裡先呼叫共用的執行邏輯
                LaunchGameWithDefaultEmulator(selectedRom);
            }
        }
        private void LaunchGameWithDefaultEmulator(GameRom selectedRom)
        {
            // 1. 檢查 ROM 本身是否存在
            if (string.IsNullOrWhiteSpace(selectedRom.RomPath) ||
                !System.IO.File.Exists(selectedRom.RomPath))
            {
                TxtStatus.Text =
                    $"❌ 啟動失敗！檔案已不存在：{selectedRom.RomPath}，禁止執行遊戲！";

                System.Media.SystemSounds.Hand.Play();
                return;
            }

            Dispatcher.InvokeAsync(() =>
            {
                try
                {
                    QuickPlayCSharp.Models.Emulator? activeEmu =
                        selectedRom.Emulator;

                    // 沒有指定模擬器 → 使用平台第一個模擬器
                    if (activeEmu == null)
                    {
                        var targetPlatform = _customPlatforms.Find(p =>
                            p.PlatformName.Equals(
                                selectedRom.Platform,
                                StringComparison.OrdinalIgnoreCase));

                        if (targetPlatform != null &&
                            targetPlatform.Emulators != null &&
                            targetPlatform.Emulators.Count > 0)
                        {
                            activeEmu = targetPlatform.Emulators[0];
                        }
                    }

                    // 檢查哨
                    if (activeEmu == null ||
                        !ValidateEmulatorLaunch(activeEmu))
                    {
                        return;
                    }

                    TxtStatus.Text =
                        $"正在呼叫【{activeEmu.EmulatorName}】啟動遊戲：{selectedRom.RomName}...";

                    ExecuteRomWithEmulator(selectedRom, activeEmu);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        $"無法啟動模擬器: {ex.Message}",
                        "啟動失敗",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
            },
            System.Windows.Threading.DispatcherPriority.Background);
        }
        private async void CardMenuToggleGroup_Click(object sender, RoutedEventArgs e)
        {
            // =========================================================
            // 1. 只允許卡片模式
            // =========================================================
            if (!_isModernCardView)
                return;


            // =========================================================
            // 2. 取得目前卡片
            // =========================================================
            if (RomCardListBox?.SelectedItem is not GameRom parentRom)
                return;


            // =========================================================
            // 3. 只有 Group Parent 可以執行
            // =========================================================
            if (!parentRom.IsGroupParent ||
                string.IsNullOrWhiteSpace(parentRom.GroupId))
                return;


            // =========================================================
            // 4. 切換展開 / 收合狀態
            // =========================================================
            parentRom.IsGroupExpanded = !parentRom.IsGroupExpanded;


            // =========================================================
            // 5. 更新這個群組所有 Child 的可見狀態
            // =========================================================
            string mapKey = $"{parentRom.Platform}_{parentRom.GroupId}";

            if (_groupMap.TryGetValue(mapKey, out var children))
            {
                foreach (var child in children)
                {
                    child.IsVisibleOnList = parentRom.IsGroupExpanded;
                }
            }


            // =========================================================
            // 6. 重新建立「目前畫面」完整清單
            //
            // 這裡不使用 RefreshListKeepSearchMode()
            // 因為它會直接把卡片頁碼重設成第 1 頁。
            // =========================================================
            List<GameRom> refreshedList =
                BuildCardGroupAwareFilteredList();


            // =========================================================
            // 7. 與傳統模式相同：依 SortWeight 排序
            // =========================================================
            refreshedList.Sort((x, y) =>
                string.Compare(
                    x.SortWeight,
                    y.SortWeight,
                    StringComparison.Ordinal));


            // =========================================================
            // 8. 重新定義完整卡片資料來源
            // =========================================================
            _allFilteredGames = refreshedList;


            // =========================================================
            // 9. 找出 Parent 在新的完整清單中的位置
            // =========================================================
            int parentIndex = _allFilteredGames.IndexOf(parentRom);


            if (parentIndex >= 0)
            {
                // 18 張卡片 = 一頁
                _currentPage =
                    (parentIndex / _pageSize) + 1;
            }
            else
            {
                // 理論上 Parent 不可能消失
                _currentPage = 1;
            }


            // =========================================================
            // 10. 載入「包含 Parent 的那一頁」
            // =========================================================
            await LoadPagedGamesAsync(_allFilteredGames);


            // =========================================================
            // 11. 將定位點重新放回 Group Parent
            // =========================================================
            if (RomCardListBox != null)
            {
                RomCardListBox.SelectedItem = parentRom;

                RomCardListBox.ScrollIntoView(parentRom);
            }


            // =========================================================
            // 12. 狀態提示
            // =========================================================
            if (parentRom.IsGroupExpanded)
            {
                TxtStatus.Text =
                    $"📂 已展開群組【{parentRom.RomName}】，卡片頁面已重新排列並定位至群組 Parent。";
            }
            else
            {
                TxtStatus.Text =
                    $"📁 已收合群組【{parentRom.RomName}】，卡片頁面已重新排列並定位至群組 Parent。";
            }
        }
        private List<GameRom> BuildCardGroupAwareFilteredList()
        {
            // =========================================================
            // 1. 取得目前 TreeView 所代表的完整範圍
            // =========================================================
            List<GameRom> baseScopeRoms =
                GetBaseScopeRoms() ?? new List<GameRom>();

            if (baseScopeRoms.Count == 0)
                return new List<GameRom>();


            // =========================================================
            // 2. Parent 快速查找表
            //    與 FilterRomList() 的邏輯一致
            // =========================================================
            var parentMap = _allScannedRoms
                .Where(r =>
                    r.IsGroupParent &&
                    !string.IsNullOrEmpty(r.GroupId))
                .GroupBy(
                    r => r.GroupId!,
                    StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    g => g.Key,
                    g => g.First(),
                    StringComparer.OrdinalIgnoreCase);


            // =========================================================
            // 3. 非搜尋模式
            // =========================================================
            if (!_isSearching ||
                string.IsNullOrWhiteSpace(_currentSearchKeyword))
            {
                var result = baseScopeRoms
                    .Where(rom =>
                    {
                        // 一般遊戲 / Parent
                        if (!rom.IsGroupChild)
                        {
                            rom.IsVisibleOnList = true;
                            return true;
                        }

                        // Child 必須依 Parent 的展開狀態決定
                        if (parentMap.TryGetValue(
                                rom.GroupId ?? "",
                                out var parent))
                        {
                            rom.IsVisibleOnList =
                                parent.IsGroupExpanded;

                            return rom.IsVisibleOnList;
                        }

                        rom.IsVisibleOnList = false;
                        return false;
                    })
                    .ToList();

                return result;
            }


            // =========================================================
            // 4. 搜尋模式
            //
            // 完全沿用目前 FilterRomList 的群組搜尋概念：
            //
            // Parent 命中
            //   → Parent + 已展開 Child
            //
            // Child 命中
            //   → Child + Parent
            //   → 但 Parent 必須已展開
            //
            // 一般遊戲命中
            //   → 直接加入
            // =========================================================
            var matches = baseScopeRoms
                .Where(rom =>
                    IsMatch(
                        rom,
                        _currentSearchCriteria,
                        _currentSearchKeyword))
                .ToHashSet();


            var visibleSet = new HashSet<GameRom>();


            foreach (var match in matches)
            {
                if (match.IsGroupParent)
                {
                    // Parent 命中
                    visibleSet.Add(match);

                    if (match.IsGroupExpanded &&
                        _groupMap.TryGetValue(
                            match.GroupId ?? "",
                            out var children))
                    {
                        foreach (var child in children)
                        {
                            visibleSet.Add(child);
                        }
                    }
                }
                else if (match.IsGroupChild)
                {
                    // Child 命中
                    if (parentMap.TryGetValue(
                            match.GroupId ?? "",
                            out var parent) &&
                        parent.IsGroupExpanded)
                    {
                        visibleSet.Add(match);
                        visibleSet.Add(parent);
                    }
                }
                else
                {
                    // 一般遊戲
                    visibleSet.Add(match);
                }
            }


            return baseScopeRoms
                .Where(rom => visibleSet.Contains(rom))
                .ToList();
        }
        // =========================================================
        // ⭐ 計算目前視窗可以容納多少張卡片
        //
        // 原則：
        //   寬度 → Columns
        //   高度 → Rows
        //   PageSize = Columns × Rows
        //
        // 注意：
        //   這裡使用「卡片最小尺寸」計算，
        //   不使用固定 18。
        // =========================================================
        private bool RecalculateCardPageSize()
        {
            if (!_isModernCardView)
                return false;

            if (RomCardListBox == null)
                return false;

            double availableWidth = RomCardListBox.ActualWidth;
            double availableHeight = RomCardListBox.ActualHeight;

            if (availableWidth <= 0 ||
                availableHeight <= 0)
            {
                return false;
            }

            // =====================================================
            // ⭐ 這兩個數字是「一張卡片至少需要的尺寸」
            //
            // 請先用目前 UI 的實際卡片大小測試。
            //
            // 如果你的卡片實際寬度約 180~200，
            // 就用 200。
            //
            // 高度同理。
            // =====================================================

            const double cardWidth = 240.0;
            const double cardHeight = 285.0;
            const double cardMargin = 6.0;

            double requiredCardWidth =
                cardWidth + (cardMargin * 2);

            double requiredCardHeight =
                cardHeight + (cardMargin * 2);

            int newColumns =
                Math.Max(
                    1,
                    (int)Math.Floor(
                        availableWidth / requiredCardWidth));

            int newRows =
                Math.Max(
                    1,
                    (int)Math.Floor(
                        availableHeight / requiredCardHeight));

            int newPageSize =
                newColumns * newRows;

            // =====================================================
            // ⭐ 沒有任何變化
            //
            // Resize 幾個 pixels 不應該重新載入整頁。
            // =====================================================

            if (newColumns == _pageColumns &&
                newRows == _pageRows &&
                newPageSize == _pageSize)
            {
                return false;
            }

            _pageColumns = newColumns;
            _pageRows = newRows;
            _pageSize = newPageSize;

            return true;
        }
        private void MainWindow_SizeChanged(
    object sender,
    SizeChangedEventArgs e)
        {
            // =========================================================
            // 只處理卡片模式
            // =========================================================

            if (!_isModernCardView)
                return;

            if (RomCardListBox == null)
                return;

            // =========================================================
            // 建立 / 重設防抖計時器
            // =========================================================

            if (_cardResizeTimer == null)
            {
                _cardResizeTimer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(200)
                };

                _cardResizeTimer.Tick += async (s, args) =>
                {
                    _cardResizeTimer.Stop();

                    await RebuildCardPageAfterResizeAsync();
                };
            }

            _cardResizeTimer.Stop();
            _cardResizeTimer.Start();
        }
        private async Task RebuildCardPageAfterResizeAsync()
        {
            if (_isRecalculatingCardLayout)
                return;

            if (!_isModernCardView)
                return;

            if (RomCardListBox == null)
                return;

            if (_allFilteredGames == null ||
                _allFilteredGames.Count == 0)
                return;

            _isRecalculatingCardLayout = true;

            try
            {
                // =====================================================
                // ① 重新計算 Columns / Rows / PageSize
                // =====================================================

                bool changed =
                    RecalculateCardPageSize();

                // =====================================================
                // 沒有真正跨過卡片數量臨界點
                // → 不重新載入
                // =====================================================

                if (!changed)
                    return;


                // =====================================================
                // ② 記住目前選中的遊戲
                //
                // 絕對不要直接保留 _currentPage。
                // 因為 PageSize 已經變了。
                // =====================================================

                GameRom? selectedGame =
                    _selectedGame;


                // =====================================================
                // ③ 重新計算總頁數
                // =====================================================

                _totalPages =
                    Math.Max(
                        1,
                        (int)Math.Ceiling(
                            (double)_allFilteredGames.Count /
                            _pageSize));


                // =====================================================
                // ④ 用「遊戲位置」重新找 Page
                // =====================================================

                if (selectedGame != null)
                {
                    int index =
                        _allFilteredGames.IndexOf(selectedGame);

                    if (index >= 0)
                    {
                        _currentPage =
                            (index / _pageSize) + 1;
                    }
                    else
                    {
                        _currentPage = 1;
                    }
                }
                else
                {
                    _currentPage = 1;
                }


                // =====================================================
                // ⑤ 防止頁碼超出範圍
                // =====================================================

                _currentPage =
                    Math.Max(
                        1,
                        Math.Min(
                            _currentPage,
                            _totalPages));


                // =====================================================
                // ⑥ 重新載入目前頁
                // =====================================================

                await LoadPagedGamesAsync(
                    _allFilteredGames);


                // =====================================================
                // ⑦ 恢復選取
                // =====================================================

                if (selectedGame != null &&
                    RomCardListBox != null)
                {
                    RomCardListBox.SelectedItem =
                        selectedGame;

                    RomCardListBox.ScrollIntoView(
                        selectedGame);
                }
            }
            finally
            {
                _isRecalculatingCardLayout = false;
            }
        }
        private async void CardMenuRemoveFromSeries_Click(
    object sender,
    RoutedEventArgs e)
        {
            // =========================================================
            // 取得目前卡片
            // =========================================================

            if (RomCardListBox?.SelectedItem is not GameRom selectedRom)
                return;


            // =========================================================
            // 收集真正要移出系列的遊戲
            //
            // Group Parent
            //     → 所有 Child
            //
            // 一般遊戲 / Child
            //     → 自己
            // =========================================================

            var targetRoms =
                new List<GameRom>();


            if (selectedRom.IsGroupParent)
            {
                if (!string.IsNullOrEmpty(selectedRom.GroupId) &&
                    _groupMap.TryGetValue(
                        selectedRom.GroupId,
                        out var children) &&
                    children != null)
                {
                    foreach (var child in children)
                    {
                        if (!targetRoms.Contains(child))
                        {
                            targetRoms.Add(child);
                        }
                    }
                }
            }
            else
            {
                targetRoms.Add(selectedRom);
            }


            if (targetRoms.Count == 0)
                return;


            // =========================================================
            // 移出經典系列
            // =========================================================

            TxtStatus.Text =
                $"❌ 正在將【{targetRoms.Count}】款項目自經典系列中移出...";


            foreach (var rom in targetRoms)
            {
                rom.Series = string.Empty;
            }


            // =========================================================
            // 儲存
            // =========================================================

            if (!_isModernCardView && _isEditingMode)
                _suppressDataGridAutoScrollAfterBatch = true;

            await SaveRomCacheToDiskAsync();


            // =========================================================
            // 重新整理目前清單
            // =========================================================

            RefreshListKeepSearchMode();


            TxtStatus.Text =
                $"✅ 已將【{targetRoms.Count}】款項目移出經典系列。";
        }
        private void LoadImageEditorConfig()
        {
            try
            {
                if (File.Exists(_imageEditorConfigPath))
                {
                    string json = File.ReadAllText(_imageEditorConfigPath);

                    _imageEditorConfig =
                        System.Text.Json.JsonSerializer.Deserialize<ImageEditorConfig>(json)
                        ?? new ImageEditorConfig();
                }
                else
                {
                    _imageEditorConfig = new ImageEditorConfig();
                }
            }
            catch
            {
                _imageEditorConfig = new ImageEditorConfig();
            }
        }

        private void SaveImageEditorConfig(ImageEditorConfig config)
        {
            try
            {
                string? dir = Path.GetDirectoryName(_imageEditorConfigPath);

                if (!string.IsNullOrEmpty(dir) &&
                    !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string json =
                    System.Text.Json.JsonSerializer.Serialize(
                        config,
                        new System.Text.Json.JsonSerializerOptions
                        {
                            WriteIndented = true
                        });

                File.WriteAllText(_imageEditorConfigPath, json);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"儲存圖檔編輯程式設定失敗：{ex.Message}",
                    "錯誤",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }
        private void MenuImageEditorSettings_Click(object sender, RoutedEventArgs e)
        {
            var win = new ImageEditorSettingsWindow(
                _imageEditorConfig.EditorPath,
                _imageEditorConfig.Arguments);

            win.Owner = this;

            if (win.ShowDialog() == true)
            {
                _imageEditorConfig.EditorPath =
                    win.EditorPath;

                _imageEditorConfig.Arguments =
                    win.Arguments;

                SaveImageEditorConfig(
                    _imageEditorConfig);

                TxtStatus.Text =
                    "✅ 圖檔編輯程式設定已成功儲存！";
            }
        }
        private async void CardMenuEditImage_Click(object sender, RoutedEventArgs e)
        {
            // =========================================================
            // 1. 取得目前卡片模式選中的遊戲
            // =========================================================
            if (RomCardListBox?.SelectedItem is not GameRom selectedRom)
                return;


            // =========================================================
            // 2. 取得目前平台
            // =========================================================
            string currentPlatformName =
                selectedRom.Platform ?? string.Empty;

            if (string.IsNullOrWhiteSpace(currentPlatformName))
                return;


            // =========================================================
            // 3. 載入平台圖片設定
            // =========================================================
            var platImageCfg =
                LoadSinglePlatformConfig(currentPlatformName);

            if (platImageCfg == null &&
                currentPlatformName.EndsWith(
                    "-SL",
                    StringComparison.OrdinalIgnoreCase))
            {
                string cleanName =
                    currentPlatformName.Substring(
                        0,
                        currentPlatformName.Length - 3);

                platImageCfg =
                    LoadSinglePlatformConfig(cleanName);
            }

            if (platImageCfg == null ||
                platImageCfg.TypeDetails == null)
            {
                MessageBox.Show(
                    $"找不到平台【{currentPlatformName}】的圖片設定。",
                    "圖檔編輯",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            // =========================================================
            // 4. 取得目前卡片圖片種類
            // =========================================================
            string selectedImageType = "Title";

            if (CmbCardImageType?.SelectedItem is ComboBoxItem selectedComboItem)
            {
                string contentStr =
                    selectedComboItem.Content?.ToString()
                    ?? string.Empty;

                if (contentStr.Contains("("))
                {
                    int startIdx =
                        contentStr.IndexOf('(') + 1;

                    int endIdx =
                        contentStr.IndexOf(')');

                    if (endIdx > startIdx)
                    {
                        selectedImageType =
                            contentStr.Substring(
                                startIdx,
                                endIdx - startIdx)
                            .Trim();
                    }
                }
                else
                {
                    selectedImageType =
                        contentStr.Trim();
                }
            }


            // =========================================================
            // 5. 決定 ROM 圖片檔名
            //
            // Arcade → 優先使用 MameName
            // 一般平台 → RomFileName
            // =========================================================
            string romFileNameWithoutExt;

            bool isArcadePlatform =
                currentPlatformName.Equals(
                    "Arcade",
                    StringComparison.OrdinalIgnoreCase)
                ||
                currentPlatformName.Contains(
                    "Arcade",
                    StringComparison.OrdinalIgnoreCase);

            if (isArcadePlatform &&
                !string.IsNullOrEmpty(selectedRom.MameName))
            {
                romFileNameWithoutExt =
                    selectedRom.MameName;
            }
            else
            {
                romFileNameWithoutExt =
                    !string.IsNullOrEmpty(selectedRom.RomFileName)
                        ? selectedRom.RomFileName
                        : Path.GetFileNameWithoutExtension(
                            selectedRom.RomPath);
            }


            // =========================================================
            // 6. 找到目前圖片種類的設定
            // =========================================================
            var targetPair =
                platImageCfg.TypeDetails
                    .FirstOrDefault(t =>
                        string.Equals(
                            t.Key,
                            selectedImageType,
                            StringComparison.OrdinalIgnoreCase)
                        ||
                        string.Equals(
                            t.Value?
                                .GetType()
                                .GetProperty("TypeName")?
                                .GetValue(t.Value)?
                                .ToString(),
                            selectedImageType,
                            StringComparison.OrdinalIgnoreCase));

            var targetDetail =
                targetPair.Value;

            if (targetDetail == null)
            {
                MessageBox.Show(
                    $"平台【{currentPlatformName}】沒有設定圖片種類【{selectedImageType}】。",
                    "圖檔編輯",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            // =========================================================
            // 7. 取得圖片資料夾
            // =========================================================
            var typeObjType =
                targetDetail.GetType();

            string folderPath =
                typeObjType
                    .GetProperty("FolderPath")?
                    .GetValue(targetDetail)?
                    .ToString()
                    ?? string.Empty;


            // =========================================================
            // 8. 找實體圖片
            // =========================================================
            string imagePath = string.Empty;

            if (!string.IsNullOrWhiteSpace(folderPath) &&
                Directory.Exists(folderPath))
            {
                string[] extensions =
                {
            ".png",
            ".jpg",
            ".jpeg",
            ".bmp",
            ".gif"
        };

                foreach (string ext in extensions)
                {
                    string candidate =
                        Path.Combine(
                            folderPath,
                            romFileNameWithoutExt + ext);

                    if (File.Exists(candidate))
                    {
                        imagePath = candidate;
                        break;
                    }
                }
            }


            // =========================================================
            // 9. 找不到圖片
            // =========================================================
            if (string.IsNullOrWhiteSpace(imagePath))
            {
                MessageBox.Show(
                    $"目前遊戲【{selectedRom.RomName}】的圖片種類【{selectedImageType}】沒有找到實體圖片檔。\n\n" +
                    $"預期位置：\n{folderPath}",
                    "圖檔編輯",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }


            // =========================================================
            // 10. 確認圖檔編輯程式
            // =========================================================
            string editorPath =
                _imageEditorConfig?.EditorPath?.Trim()
                ?? string.Empty;

            if (string.IsNullOrWhiteSpace(editorPath))
            {
                MessageBox.Show(
                    "尚未設定圖檔編輯程式。\n\n" +
                    "請先至「系統與管理 → 圖檔編輯程式設定」進行設定。",
                    "圖檔編輯",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }

            if (!File.Exists(editorPath))
            {
                MessageBox.Show(
                    $"找不到設定的圖檔編輯程式：\n\n{editorPath}\n\n" +
                    "請重新設定圖檔編輯程式。",
                    "圖檔編輯",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            // =========================================================
            // 11. 組合編輯器參數
            //
            // {image} → 圖片完整路徑
            // 沒有 {image} → 自動加在最後
            // =========================================================
            string arguments =
                _imageEditorConfig?.Arguments
                ?? string.Empty;

            string quotedImagePath =
                $"\"{imagePath}\"";

            if (arguments.Contains(
                "{image}",
                StringComparison.OrdinalIgnoreCase))
            {
                arguments =
                    arguments.Replace(
                        "{image}",
                        quotedImagePath,
                        StringComparison.OrdinalIgnoreCase);
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(arguments))
                    arguments += " ";

                arguments += quotedImagePath;
            }


            // =========================================================
            // 12. 記錄目前圖片的初始狀態
            //
            // 用來判斷編輯器是否真的修改了圖片
            // =========================================================
            DateTime originalWriteTime =
                File.GetLastWriteTimeUtc(imagePath);

            long originalFileSize = 0;

            try
            {
                originalFileSize =
                    new FileInfo(imagePath).Length;
            }
            catch
            {
                // 如果此時無法取得大小，仍然可以靠 LastWriteTime 判斷
            }


            // =========================================================
            // 13. 啟動圖檔編輯程式
            // =========================================================
            try
            {
                Process.Start(
                    new ProcessStartInfo
                    {
                        FileName = editorPath,
                        Arguments = arguments,
                        UseShellExecute = true
                    });

                TxtStatus.Text =
                    $"🖼️ 已使用圖檔編輯程式開啟【{selectedRom.RomName}】的【{selectedImageType}】圖片。";
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"無法啟動圖檔編輯程式：\n\n{ex.Message}",
                    "圖檔編輯失敗",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);

                return;
            }


            // =========================================================
            // 14. 背景監視圖片變化
            //
            // 不阻塞 UI。
            // 使用 FileSystemWatcher 監視目前這一張圖片。
            // =========================================================
            _ = Task.Run(async () =>
            {
                FileSystemWatcher? watcher = null;

                try
                {
                    string fullImagePath =
                        Path.GetFullPath(imagePath);

                    string directory =
                        Path.GetDirectoryName(fullImagePath)
                        ?? string.Empty;

                    string fileName =
                        Path.GetFileName(fullImagePath);

                    if (string.IsNullOrWhiteSpace(directory) ||
                        string.IsNullOrWhiteSpace(fileName) ||
                        !Directory.Exists(directory))
                    {
                        return;
                    }


                    var changeDetected =
                        new TaskCompletionSource<bool>(
                            TaskCreationOptions.RunContinuationsAsynchronously);


                    watcher =
                        new FileSystemWatcher(
                            directory,
                            fileName);

                    watcher.NotifyFilter =
                        NotifyFilters.LastWrite |
                        NotifyFilters.Size |
                        NotifyFilters.FileName;

                    FileSystemEventHandler onChanged =
                        (s, args) =>
                        {
                            if (string.Equals(
                                    Path.GetFullPath(args.FullPath),
                                    fullImagePath,
                                    StringComparison.OrdinalIgnoreCase))
                            {
                                changeDetected.TrySetResult(true);
                            }
                        };

                    RenamedEventHandler onRenamed =
                        (s, args) =>
                        {
                            if (string.Equals(
                                    Path.GetFullPath(args.FullPath),
                                    fullImagePath,
                                    StringComparison.OrdinalIgnoreCase))
                            {
                                changeDetected.TrySetResult(true);
                            }
                        };

                    watcher.Changed += onChanged;
                    watcher.Created += onChanged;
                    watcher.Renamed += onRenamed;

                    watcher.EnableRaisingEvents = true;


                    // =================================================
                    // 等待圖片發生變化
                    // =================================================
                    await changeDetected.Task;


                    // =================================================
                    // 編輯器寫檔可能連續觸發多次事件
                    //
                    // 等 600ms，讓檔案寫入真正完成
                    // =================================================
                    await Task.Delay(600);


                    // =================================================
                    // 確認圖片真的已經改變
                    // =================================================
                    bool changed = false;

                    try
                    {
                        if (File.Exists(fullImagePath))
                        {
                            DateTime newWriteTime =
                                File.GetLastWriteTimeUtc(
                                    fullImagePath);

                            long newFileSize =
                                new FileInfo(fullImagePath).Length;

                            changed =
                                newWriteTime != originalWriteTime
                                ||
                                newFileSize != originalFileSize;
                        }
                    }
                    catch
                    {
                        changed = true;
                    }

                    if (!changed)
                        return;


                    // =================================================
                    // 再確認檔案現在可以正常讀取
                    //
                    // 避免編輯器還在寫檔時就開始刷新
                    // =================================================
                    bool fileReady = false;

                    for (int i = 0; i < 10; i++)
                    {
                        try
                        {
                            using (FileStream fs =
                                new FileStream(
                                    fullImagePath,
                                    FileMode.Open,
                                    FileAccess.Read,
                                    FileShare.ReadWrite))
                            {
                                fileReady = true;
                            }

                            if (fileReady)
                                break;
                        }
                        catch
                        {
                            await Task.Delay(100);
                        }
                    }

                    if (!fileReady)
                        return;


                    // =================================================
                    // 15. 回到 UI 執行緒
                    // =================================================
                    await Dispatcher.InvokeAsync(async () =>
                    {
                        if (!_isModernCardView)
                            return;

                        if (RomCardListBox == null)
                            return;

                        // ---------------------------------------------
                        // 確保目前仍然是同一張遊戲
                        // ---------------------------------------------
                        if (_selectedGame != selectedRom)
                        {
                            return;
                        }


                        // ---------------------------------------------
                        // 重新載入目前頁面
                        //
                        // _currentPage 不變
                        // _allFilteredGames 不變
                        // _selectedGame 不變
                        //
                        // LoadPagedGamesAsync 會重新從硬碟讀取圖片，
                        // 並建立新的 BitmapImage。
                        // ---------------------------------------------
                        await LoadPagedGamesAsync(
                            _allFilteredGames);


                        // ---------------------------------------------
                        // 恢復目前選取
                        // ---------------------------------------------
                        if (RomCardListBox.Items.Contains(selectedRom))
                        {
                            RomCardListBox.SelectedItem =
                                selectedRom;

                            RomCardListBox.ScrollIntoView(
                                selectedRom);
                        }


                        TxtStatus.Text =
                            $"🖼️ 圖片【{selectedRom.RomName}】的【{selectedImageType}】已修改，卡片圖片已自動更新。";
                    });
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"[圖檔修改監視失敗] {ex}");
                }
                finally
                {
                    if (watcher != null)
                    {
                        try
                        {
                            watcher.EnableRaisingEvents = false;
                            watcher.Dispose();
                        }
                        catch
                        {
                        }
                    }
                }
            });
        }
        private void CardMenuOpenImageFolder_Click(object sender, RoutedEventArgs e)
        {
            // =========================================================
            // 1. 取得目前卡片模式選中的遊戲
            // =========================================================
            if (RomCardListBox?.SelectedItem is not GameRom selectedRom)
                return;


            // =========================================================
            // 2. 取得目前平台
            // =========================================================
            string currentPlatformName =
                selectedRom.Platform ?? string.Empty;

            if (string.IsNullOrWhiteSpace(currentPlatformName))
                return;


            // =========================================================
            // 3. 載入平台圖片設定
            // =========================================================
            var platImageCfg =
                LoadSinglePlatformConfig(currentPlatformName);

            // SoftList 平台有時候需要去掉 -SL
            if (platImageCfg == null &&
                currentPlatformName.EndsWith(
                    "-SL",
                    StringComparison.OrdinalIgnoreCase))
            {
                string cleanName =
                    currentPlatformName.Substring(
                        0,
                        currentPlatformName.Length - 3);

                platImageCfg =
                    LoadSinglePlatformConfig(cleanName);
            }

            if (platImageCfg == null ||
                platImageCfg.TypeDetails == null)
            {
                MessageBox.Show(
                    $"找不到平台【{currentPlatformName}】的圖片設定。",
                    "開啟圖片資料夾",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            // =========================================================
            // 4. 取得目前卡片圖片種類
            // =========================================================
            string selectedImageType = "Title";

            if (CmbCardImageType?.SelectedItem is ComboBoxItem selectedComboItem)
            {
                string contentStr =
                    selectedComboItem.Content?.ToString()
                    ?? string.Empty;

                if (contentStr.Contains("("))
                {
                    int startIdx =
                        contentStr.IndexOf('(') + 1;

                    int endIdx =
                        contentStr.IndexOf(')');

                    if (endIdx > startIdx)
                    {
                        selectedImageType =
                            contentStr.Substring(
                                startIdx,
                                endIdx - startIdx)
                            .Trim();
                    }
                }
                else
                {
                    selectedImageType =
                        contentStr.Trim();
                }
            }


            // =========================================================
            // 5. 取得目前遊戲的圖片檔名
            // =========================================================
            string romFileNameWithoutExt;

            bool isArcadePlatform =
                currentPlatformName.Equals(
                    "Arcade",
                    StringComparison.OrdinalIgnoreCase)
                ||
                currentPlatformName.Contains(
                    "Arcade",
                    StringComparison.OrdinalIgnoreCase);

            if (isArcadePlatform &&
                !string.IsNullOrEmpty(selectedRom.MameName))
            {
                romFileNameWithoutExt =
                    selectedRom.MameName;
            }
            else
            {
                romFileNameWithoutExt =
                    !string.IsNullOrEmpty(selectedRom.RomFileName)
                        ? selectedRom.RomFileName
                        : Path.GetFileNameWithoutExtension(
                            selectedRom.RomPath);
            }


            // =========================================================
            // 6. 找到目前圖片種類的設定
            // =========================================================
            var targetPair =
                platImageCfg.TypeDetails
                    .FirstOrDefault(t =>
                        string.Equals(
                            t.Key,
                            selectedImageType,
                            StringComparison.OrdinalIgnoreCase)
                        ||
                        string.Equals(
                            t.Value?
                                .GetType()
                                .GetProperty("TypeName")?
                                .GetValue(t.Value)?
                                .ToString(),
                            selectedImageType,
                            StringComparison.OrdinalIgnoreCase));

            var targetDetail =
                targetPair.Value;

            if (targetDetail == null)
            {
                MessageBox.Show(
                    $"平台【{currentPlatformName}】沒有設定圖片種類【{selectedImageType}】。",
                    "開啟圖片資料夾",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            // =========================================================
            // 7. 取得圖片資料夾
            // =========================================================
            string folderPath =
                targetDetail.GetType()
                    .GetProperty("FolderPath")?
                    .GetValue(targetDetail)?
                    .ToString()
                    ?? string.Empty;

            if (string.IsNullOrWhiteSpace(folderPath))
            {
                MessageBox.Show(
                    $"圖片種類【{selectedImageType}】沒有設定圖片資料夾。",
                    "開啟圖片資料夾",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }


            // =========================================================
            // 8. 找實際圖片
            // =========================================================
            string imagePath = string.Empty;

            if (Directory.Exists(folderPath))
            {
                string[] extensions =
                {
            ".png",
            ".jpg",
            ".jpeg",
            ".bmp",
            ".gif"
        };

                foreach (string ext in extensions)
                {
                    string candidate =
                        Path.Combine(
                            folderPath,
                            romFileNameWithoutExt + ext);

                    if (File.Exists(candidate))
                    {
                        imagePath = candidate;
                        break;
                    }
                }
            }


            // =========================================================
            // 9. 找不到圖片
            // =========================================================
            if (string.IsNullOrWhiteSpace(imagePath))
            {
                // 如果圖片不存在，至少開啟圖片資料夾
                if (Directory.Exists(folderPath))
                {
                    Process.Start(
                        new ProcessStartInfo
                        {
                            FileName = "explorer.exe",
                            Arguments = $"\"{folderPath}\"",
                            UseShellExecute = true
                        });

                    TxtStatus.Text =
                        $"📂 已開啟圖片資料夾【{selectedImageType}】，但找不到遊戲【{selectedRom.RomName}】的圖片。";
                }
                else
                {
                    MessageBox.Show(
                        $"圖片資料夾不存在：\n\n{folderPath}",
                        "開啟圖片資料夾",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }

                return;
            }


            // =========================================================
            // 開啟圖片資料夾，並直接選取指定圖片
            // =========================================================
            try
            {
                string fullPath = Path.GetFullPath(imagePath);

                if (!File.Exists(fullPath))
                {
                    MessageBox.Show(
                        "指定的圖片檔案不存在。\n\n" + fullPath,
                        "開啟圖片資料夾",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);

                    return;
                }

                if (string.IsNullOrEmpty(folderPath))
                {
                    return;
                }

                // =====================================================
                // 1. 取得「圖片完整路徑」的 PIDL
                // =====================================================
                int hr = SHParseDisplayName(
                    fullPath,
                    IntPtr.Zero,
                    out IntPtr filePidl,
                    0,
                    out _);

                if (hr != 0 || filePidl == IntPtr.Zero)
                {
                    MessageBox.Show(
                        "無法解析圖片檔案路徑。",
                        "開啟圖片資料夾",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);

                    return;
                }

                try
                {
                    // =================================================
                    // 2. 從完整 PIDL 分離出：
                    //
                    //    Parent PIDL = 圖片所在資料夾
                    //    Child PIDL  = 圖片本身
                    // =================================================

                    Guid iidShellFolder =
                        new Guid("000214E6-0000-0000-C000-000000000046");

                    hr = SHBindToParent(
                        filePidl,
                        ref iidShellFolder,
                        out IntPtr shellFolder,
                        out IntPtr childPidl);

                    if (hr != 0 ||
                        shellFolder == IntPtr.Zero ||
                        childPidl == IntPtr.Zero)
                    {
                        MessageBox.Show(
                            "無法取得圖片所在資料夾資訊。",
                            "開啟圖片資料夾",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);

                        return;
                    }

                    try
                    {
                        // =================================================
                        // 3. 再取得真正的 Parent Folder PIDL
                        // =================================================

                        hr = SHParseDisplayName(
                            folderPath,
                            IntPtr.Zero,
                            out IntPtr folderPidl,
                            0,
                            out _);

                        if (hr != 0 || folderPidl == IntPtr.Zero)
                        {
                            MessageBox.Show(
                                "無法解析圖片所在資料夾。",
                                "開啟圖片資料夾",
                                MessageBoxButton.OK,
                                MessageBoxImage.Warning);

                            return;
                        }

                        try
                        {
                            // =================================================
                            // 4. 直接要求 Explorer：
                            //    開啟 folderPath
                            //    並選取 childPidl
                            // =================================================

                            IntPtr[] items =
                            {
                    childPidl
                };

                            hr = SHOpenFolderAndSelectItems(
                                folderPidl,
                                1,
                                items,
                                0);

                            if (hr != 0)
                            {
                                throw new Win32Exception(hr);
                            }
                        }
                        finally
                        {
                            Marshal.FreeCoTaskMem(folderPidl);
                        }
                    }
                    finally
                    {
                        Marshal.Release(shellFolder);
                    }
                }
                finally
                {
                    Marshal.FreeCoTaskMem(filePidl);
                }
                TxtStatus.Text =
                    $"📂 已開啟【{selectedImageType}】圖片資料夾，並選取【{Path.GetFileName(imagePath)}】。";

            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"無法開啟圖片資料夾：\n\n{ex.Message}",
                    "開啟圖片資料夾失敗",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }
        private void GameImageTabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // Modern 模式的圖片種類由 ComboBox 管理
            if (_isModernCardView)
                return;

            if (GameImageTabControl?.SelectedItem is not TabItem tab)
                return;

            string imageType =
                tab.Header?.ToString()?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(imageType))
                return;

            // ⭐ Traditional 模式唯一的目前圖片種類狀態
            _lastSelectedImageType = imageType;

            // 如果目前有選中的遊戲，同步更新最後選取狀態
            if (RomDataGrid?.SelectedItem is GameRom selectedRom &&
                !string.IsNullOrWhiteSpace(selectedRom.RomPath))
            {
                try
                {
                    string currentTag = "ALL_GAMES";

                    if (PlatformTreeView.SelectedItem is TreeViewItem selectedNode &&
                        selectedNode.Tag != null)
                    {
                        currentTag = selectedNode.Tag.ToString()!;
                    }

                    string mameNameLine =
                        !string.IsNullOrEmpty(selectedRom.MameName)
                            ? selectedRom.MameName
                            : string.Empty;

                    string selectionType =
                        selectedRom.IsGroupChild
                            ? "Child"
                            : selectedRom.IsGroupParent
                                ? "Parent"
                                : "Normal";

                    string currentMode =
                        _isModernCardView
                            ? "Modern"
                            : "Traditional";

                    _pendingLastSelectedContent =
                        $"{selectedRom.RomPath}\n" +
                        $"{currentTag}\n" +
                        $"{mameNameLine}\n" +
                        $"{currentMode}\n" +
                        $"{imageType}\n" +
                        $"{selectionType}\n" +
                        $"{NormalizeSortPropertyName(_activeSortPropertyName)}|{(_activeSortDirection == System.ComponentModel.ListSortDirection.Descending ? "Desc" : "Asc")}\n" +
                        $"{selectedRom.GroupId ?? string.Empty}\n" +
                        $"{selectedRom.Platform ?? string.Empty}";
                }
                catch
                {
                }
            }

            // ⭐ 如果是 UpdateRightPanelPreview() 自己重新建立 / 恢復 Tab，
            //    不要把 DataGrid 強制捲回目前選取的遊戲。
            //    這是程式內部同步，不是使用者點擊圖片 Tab。
            if (_isUpdatingRightPanelPreview)
                return;

            // ⭐ 群組「全部展開」/ 批次修改完成後，已經進入「使用者自行
            //    控制 ScrollBar」狀態。
            //    這裡原本仍會排一個 Dispatcher 回呼，稍後再次呼叫
            //    ScrollIntoView(selectedRom)，因此即使前面的防線已經擋住，
            //    ScrollBar 拖動後仍會被瞬間拉回目前選取遊戲。
            //    在排入回呼前直接切斷這條最後的自動定位鏈。
            if (_suppressDataGridAutoScrollAfterBatch)
                return;

            // ⭐ 點 Tab 後把鍵盤焦點還給遊戲列表
            Dispatcher.BeginInvoke(
                new Action(() =>
                {
                    if (RomDataGrid != null &&
                        RomDataGrid.Items.Count > 0 &&
                        RomDataGrid.SelectedItem != null)
                    {
                        Keyboard.Focus(RomDataGrid);

                        if (RomDataGrid.SelectedItem is GameRom selectedRom)
                        {
                            RomDataGrid.ScrollIntoView(selectedRom);
                        }
                    }
                }),
                DispatcherPriority.Input);
        }
        private bool SynchronizeRomFileNamesFromRomPath()
        {
            bool hasChanges = false;

            foreach (var rom in _allScannedRoms)
            {
                if (rom == null ||
                    string.IsNullOrWhiteSpace(rom.RomPath))
                    continue;

                // 已經有 RomFileName 就不要再從 RomPath 重新解析。
                // 這是為了避免 F5 / 重啟時對整個資料庫做不必要的全量同步。
                if (!string.IsNullOrWhiteSpace(rom.RomFileName))
                    continue;

                string romFileNameTemp =
                    Path.GetFileNameWithoutExtension(rom.RomPath);

                if (string.IsNullOrWhiteSpace(romFileNameTemp))
                    continue;

                rom.RomFileName = romFileNameTemp;
                hasChanges = true;
            }

            return hasChanges;
        }
        // ================================================================
        // ⭐ 操作完成後的最終視野還原
        //
        // 規則：
        //   1. 操作 / Refresh 過程中先禁止延遲 ScrollIntoView。
        //   2. 操作真正完成後，如果使用者沒有碰 ScrollBar，
        //      自動把目前選取遊戲捲回可視範圍。
        //   3. 如果使用者已經拉動 ScrollBar，立即尊重使用者的位置，
        //      絕對不再把畫面拉回選取遊戲。
        //   4. 使用者之後點遊戲列或用方向鍵，才重新取得自動定位權。
        // ================================================================
        private void RestoreSelectedGameViewAfterOperation()
        {
            if (RomDataGrid == null ||
                _isModernCardView ||
                !_isEditingMode ||
                RomDataGrid.Items.Count == 0)
                return;

            GameRom? targetRom =
                RomDataGrid.SelectedItem as GameRom
                ?? _selectedGame
                ?? RomDataGrid.CurrentCell.Item as GameRom;

            if (targetRom == null || !RomDataGrid.Items.Contains(targetRom))
                return;

            // 這裡不要立即解除 suppress。真正的 ScrollIntoView 必須等這次
            // Refresh / 群組重建完全離開目前的 Input 事件後才做。
            // 否則 CurrentCellChanged / SelectionChanged 的延遲回呼會和
            // 「操作完成後定位」同時搶 ScrollBar。
            _suppressDataGridAutoScrollAfterBatch = true;
            _dataGridScrollBarUserInteracted = false;

            long generation = ++_dataGridAutoRestoreGeneration;

            Dispatcher.BeginInvoke(
                new Action(() =>
                {
                    try
                    {
                        if (generation != _dataGridAutoRestoreGeneration)
                            return;

                        if (RomDataGrid == null ||
                            RomDataGrid.Items.Count == 0 ||
                            !_isEditingMode ||
                            !RomDataGrid.Items.Contains(targetRom))
                            return;

                        // 使用者已經開始操作 ScrollBar，這次自動定位作廢。
                        // 注意：這裡不碰 Mouse/Stylus Capture。
                        if (_dataGridScrollBarUserInteracted ||
                            IsDataGridScrollBarBeingManipulated())
                        {
                            _suppressDataGridAutoScrollAfterBatch = true;
                            return;
                        }

                        RomDataGrid.SelectedItem = targetRom;
                        _selectedGame = targetRom;

                        // 只做一次最終定位。定位完成後立刻重新鎖住自動定位，
                        // 防止 CurrentCell / Highlight / Refresh 的後續回呼再次
                        // ScrollIntoView，這正是先前 ScrollBar「卡住」的來源。
                        _suppressDataGridAutoScrollAfterBatch = false;
                        RomDataGrid.UpdateLayout();
                        RomDataGrid.ScrollIntoView(targetRom);
                        UpdateRightPanelPreview();
                        _suppressDataGridAutoScrollAfterBatch = true;
                    }
                    catch (Exception ex)
                    {
                        _suppressDataGridAutoScrollAfterBatch = true;
                        Debug.WriteLine(
                            $"[DataGridViewRestore] Restore selected game failed: {ex.Message}");
                    }
                }),
                DispatcherPriority.Background);
        }

        private bool IsDataGridScrollBarBeingManipulated()
        {
            if (RomDataGrid == null)
                return false;

            // 滑鼠左鍵仍按著時，不允許任何延遲的自動定位插入 Thumb 拖曳。
            if (Mouse.LeftButton == MouseButtonState.Pressed)
                return true;

            DependencyObject? source = Mouse.DirectlyOver as DependencyObject;
            if (source == null)
                return false;

            return FindVisualParent<System.Windows.Controls.Primitives.ScrollBar>(source) != null;
        }

        private void ReleaseDataGridAfterBatchEdit()
        {
            if (RomDataGrid == null)
                return;

            // 僅結束 DataGrid 的編輯交易。
            // 絕對不要在這裡碰 Mouse/Stylus Capture，因為 WPF ScrollBar
            // 的 Thumb 拖曳本身就是靠 Mouse Capture 工作。
            _suppressDataGridAutoScrollAfterBatch = true;

            try
            {
                RomDataGrid.CommitEdit(
                    System.Windows.Controls.DataGridEditingUnit.Cell,
                    true);
                RomDataGrid.CommitEdit(
                    System.Windows.Controls.DataGridEditingUnit.Row,
                    true);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[BatchEdit] CommitEdit cleanup failed: {ex}");
            }

            // 不呼叫 Mouse.Capture(null)
            // 不呼叫 ReleaseMouseCapture()
            // 不呼叫 ReleaseStylusCapture()
            // 不呼叫 UpdateLayout()
        }

        private async void MenuBatchEditCompany_Click(object sender, RoutedEventArgs e)
        {
            var selectedRoms =
                RomDataGrid.SelectedItems
                    .OfType<GameRom>()
                    .ToList();

            if (selectedRoms.Count == 0)
                return;

            var dialog =
                new BatchEditCompanyWindow(selectedRoms.Count);

            dialog.Owner = this;

            // =========================================================
            // 🛡️ Auto-Commit：在 Dialog 關閉的「瞬間」先抓 TextBox.Text
            //
            // 不能等 ShowDialog() 返回後才第一次處理，因為 Dialog
            // 自己可能在按下確認按鈕時先把 DialogResult 設為 true，
            // 而 CompanyValue 的更新可能只在 Enter / 其他事件中發生。
            //
            // 因此在 Closing 事件中直接保存目前 TextBox.Text，讓
            // 「不按 Enter → 直接改公司」也能取得使用者最後輸入。
            // =========================================================
            string autoCommittedCompany = string.Empty;

            dialog.Closing += (s, args) =>
            {
                var textBox =
                    FindVisualChild<System.Windows.Controls.TextBox>(dialog);

                if (textBox != null)
                {
                    // 先要求 WPF Binding 把目前 TextBox.Text 寫回來源。
                    try
                    {
                        textBox.GetBindingExpression(
                            System.Windows.Controls.TextBox.TextProperty)
                            ?.UpdateSource();
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine(
                            $"[BatchEditCompany][AutoCommit] UpdateSource failed: {ex}");
                    }

                    autoCommittedCompany = textBox.Text ?? string.Empty;

                    System.Diagnostics.Debug.WriteLine(
                        $"[BatchEditCompany][AutoCommit] Closing TextBox.Text = '{autoCommittedCompany}'");
                }
            };

            // ⭐ 批次編輯「公司」開啟後，直接把鍵盤焦點放到文字框。
            //    使用 Loaded + Input 優先級，確保 Dialog 的控制項已完成建立。
            dialog.Loaded += (s, args) =>
            {
                Dispatcher.BeginInvoke(
                    new Action(() =>
                    {
                        var companyTextBox =
                            FindVisualChild<System.Windows.Controls.TextBox>(dialog);

                        if (companyTextBox != null)
                        {
                            companyTextBox.Focus();
                            System.Windows.Input.Keyboard.Focus(companyTextBox);
                            companyTextBox.CaretIndex = companyTextBox.Text?.Length ?? 0;
                        }
                    }),
                    System.Windows.Threading.DispatcherPriority.Input);
            };

            if (dialog.ShowDialog() != true)
                return;

            // =========================================================
            // 🛡️ 公司批次修改防呆
            // 不要求使用者一定要先按 Enter；Dialog 關閉後直接取最終值。
            // =========================================================
            // =========================================================
            // 🛡️【Auto-Commit】公司批次修改
            //
            // BatchEditCompanyWindow 原本可能只有在 Enter 時才把
            // TextBox 的內容寫入 CompanyValue。
            //
            // 使用者直接按確認/改公司時，不要求 Enter：
            // 先從 Dialog 裡實際存在的 TextBox 取得目前文字，
            // 並以這個值作為本次操作的最終 Company。
            //
            // 因此「複製文字 → 不按 Enter → 直接改公司」也會正常。
            // =========================================================
            // 優先使用 Closing 事件在 Dialog 尚未完全關閉前抓到的
            // TextBox.Text；這才是真正的 Auto-Commit。
            string companyFromTextBox = autoCommittedCompany;

            if (string.IsNullOrWhiteSpace(companyFromTextBox))
            {
                var companyTextBox =
                    FindVisualChild<System.Windows.Controls.TextBox>(dialog);

                companyFromTextBox =
                    companyTextBox?.Text ?? string.Empty;
            }

            string company = !string.IsNullOrWhiteSpace(companyFromTextBox)
                ? companyFromTextBox.Trim()
                : (dialog.CompanyValue ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(company))
            {
                MessageBox.Show(
                    "公司名稱不能為空白，未執行批次修改。",
                    "批次修改公司",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            // Dialog 關閉後先解除 DataGrid / ScrollBar 的殘留捕獲狀態。
            ReleaseDataGridAfterBatchEdit();

            // 重新建立選取快照，避免 Dialog 編輯期間 DataGrid Selection 狀態不同步。
            var targets = RomDataGrid.SelectedItems
                .OfType<GameRom>()
                .ToList();

            if (targets.Count == 0)
            {
                MessageBox.Show(
                    "目前沒有有效的選取遊戲，未執行批次修改。",
                    "批次修改公司",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            try
            {
                // =========================================================
                // 🛡️ 先結束 DataGrid 目前的 Cell / Row 編輯狀態
                //
                // 使用者若正在 Company Cell 內編輯、複製文字後直接按
                // 「改公司」，DataGrid 仍可能處於 AddNew/EditItem 狀態。
                // 此時直接 Items.Refresh() 會拋出：
                //
                //   Refresh is not allowed during AddNew or EditItem.
                //
                // 因此批次修改前先 CommitEdit，確保 DataGrid 已離開
                // 編輯狀態，再進行資料修改。
                // =========================================================
                RomDataGrid.CommitEdit(
                    System.Windows.Controls.DataGridEditingUnit.Cell,
                    true);

                RomDataGrid.CommitEdit(
                    System.Windows.Controls.DataGridEditingUnit.Row,
                    true);

                foreach (var rom in targets)
                {
                    if (rom == null)
                        continue;

                    rom.Company = company;
                }

                // GameRom 若有 INotifyPropertyChanged，Company 修改會
                // 自動更新畫面；若目前版本需要完整 Refresh，則延到
                // 本次事件離開 DataGrid 編輯狀態後再做。
                // 等待延後 Refresh 完成，避免 CS4014「未等待此呼叫」警告。
                // 這裡本身就在 async 方法內，因此直接 await DispatcherOperation，
                // 同時維持原本「離開 DataGrid 編輯事件後再 Refresh」的行為。
                await Dispatcher.InvokeAsync(
                    new Action(() =>
                    {
                        try
                        {
                            RomDataGrid.Items.Refresh();
                        }
                        catch (Exception refreshEx)
                        {
                            System.Diagnostics.Debug.WriteLine(
                                $"[BatchEditCompany] Deferred Refresh skipped: {refreshEx}");
                        }
                    }),
                    System.Windows.Threading.DispatcherPriority.Background);

                bool saved = await SaveRomCacheToDiskAsync();

                if (!saved)
                {
                    MessageBox.Show(
                        "公司已在記憶體中修改，但寫入資料時發生問題。請先不要關閉程式。",
                        "儲存警告",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);

                    TxtStatus.Text =
                        $"⚠️ 已修改【{targets.Count}】款遊戲，但資料寫入未完成。";
                    return;
                }

                // ⭐ 最後再清一次編輯 / Mouse Capture，確保批次修改完成後
                // ScrollBar 可以立即正常拖曳，不必先選另一個遊戲。
                ReleaseDataGridAfterBatchEdit();
                RestoreSelectedGameViewAfterOperation();

                TxtStatus.Text =
                    $"✅ 已將【{targets.Count}】款遊戲的公司修改為「{company}」。";
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[BatchEditCompany] Exception: {ex}");

                MessageBox.Show(
                    $"批次修改公司時發生錯誤，已停止此次操作。\n\n{ex.Message}",
                    "批次修改失敗",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);

                TxtStatus.Text = "❌ 批次修改公司失敗，已停止後續操作。";
            }
        }
        private async void MenuBatchEdit18Plus_Click(object sender, RoutedEventArgs e)
        {
            var selectedRoms =
                RomDataGrid.SelectedItems
                    .OfType<GameRom>()
                    .ToList();

            if (selectedRoms.Count == 0)
                return;

            var dialog =
                new BatchEditBooleanWindow(
                    "批次修改 18+",
                    selectedRoms.Count);

            dialog.Owner = this;

            if (dialog.ShowDialog() != true)
                return;

            ReleaseDataGridAfterBatchEdit();

            if (dialog.SelectedValue.HasValue)
            {
                bool value = dialog.SelectedValue.Value;

                foreach (var rom in selectedRoms)
                {
                    rom.Is18Plus = value;
                }

                RomDataGrid.Items.Refresh();

                await SaveRomCacheToDiskAsync();

                ReleaseDataGridAfterBatchEdit();
                RestoreSelectedGameViewAfterOperation();

                TxtStatus.Text =
                    $"✅ 已將【{selectedRoms.Count}】款遊戲的 18+ 設定修改完成。";
            }
        }
        private async void MenuBatchEditCompleted_Click(object sender, RoutedEventArgs e)
        {
            var selectedRoms =
                RomDataGrid.SelectedItems
                    .OfType<GameRom>()
                    .ToList();

            if (selectedRoms.Count == 0)
                return;

            var dialog =
                new BatchEditBooleanWindow(
                    "批次修改已通關",
                    selectedRoms.Count);

            dialog.Owner = this;

            if (dialog.ShowDialog() != true)
                return;

            ReleaseDataGridAfterBatchEdit();

            if (dialog.SelectedValue.HasValue)
            {
                bool value = dialog.SelectedValue.Value;

                foreach (var rom in selectedRoms)
                {
                    rom.IsCompleted = value;
                }

                RomDataGrid.Items.Refresh();

                await SaveRomCacheToDiskAsync();

                ReleaseDataGridAfterBatchEdit();
                RestoreSelectedGameViewAfterOperation();

                TxtStatus.Text =
                    $"✅ 已將【{selectedRoms.Count}】款遊戲的「已通關」設定修改完成。";
            }
        }
        private async void MenuBatchEditEmulator_Click(object sender, RoutedEventArgs e)
        {
            var selectedRoms =
                RomDataGrid.SelectedItems
                    .OfType<GameRom>()
                    .ToList();

            if (selectedRoms.Count == 0)
                return;

            // =========================================================
            // 1. 確認全部都是同一平台
            // =========================================================

            string platformName =
                selectedRoms[0].Platform ?? string.Empty;

            string configPlatformName =
                platformName.EndsWith(
                    "-SL",
                    StringComparison.OrdinalIgnoreCase)
                    ? platformName[..^3]
                    : platformName;

            bool samePlatform =
                selectedRoms.All(r =>
                    string.Equals(
                        r.Platform,
                        platformName,
                        StringComparison.OrdinalIgnoreCase));

            if (!samePlatform)
            {
                MessageBox.Show(
                    "只有選取相同平台的遊戲，才能批次修改執行模擬器。",
                    "批次修改",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }

            // =========================================================
            // 2. 找平台設定
            // =========================================================

            var platformConfig =
                _customPlatforms.FirstOrDefault(
                    p => string.Equals(
                        p.PlatformName,
                        platformName,
                        StringComparison.OrdinalIgnoreCase))
                ??
                _customPlatforms.FirstOrDefault(
                    p => string.Equals(
                        p.PlatformName,
                        configPlatformName,
                        StringComparison.OrdinalIgnoreCase));

            if (platformConfig == null ||
                platformConfig.Emulators == null ||
                platformConfig.Emulators.Count == 0)
            {
                MessageBox.Show(
                    $"平台【{platformName}】目前沒有設定任何模擬器。",
                    "批次修改",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }

            // =========================================================
            // 3. 開啟模擬器選擇視窗
            // =========================================================

            var dialog =
                new BatchEditEmulatorWindow(
                    configPlatformName,
                    platformConfig.Emulators,
                    selectedRoms.Count);

            dialog.Owner = this;

            if (dialog.ShowDialog() != true)
                return;

            ReleaseDataGridAfterBatchEdit();

            Emulator? selectedEmulator =
                dialog.SelectedEmulator;

            if (selectedEmulator == null)
                return;

            // =========================================================
            // 4. 批次指定 Emulator
            // =========================================================

            foreach (var rom in selectedRoms)
            {
                rom.Emulator = selectedEmulator;
            }

            RomDataGrid.Items.Refresh();

            await SaveRomCacheToDiskAsync();

            ReleaseDataGridAfterBatchEdit();
                RestoreSelectedGameViewAfterOperation();

            TxtStatus.Text =
                $"✅ 已將【{selectedRoms.Count}】款【{platformName}】遊戲的執行模擬器修改為「{selectedEmulator.EmulatorName}」。";
        }
        // ====================================================================
        // 📋【Alt + 滑鼠左鍵快速複製遊戲資料】
        //
        // Alt + 滑鼠左鍵
        //     → 複製滑鼠所在欄位的資料
        //
        // 特殊：
        //     「檔案路徑」+ Alt + 左鍵
        //         → 直接複製 RomFileName
        //         → 不複製 RomPath
        //
        // 不使用 Ctrl，避免與 Ctrl + 滑鼠左鍵原本功能衝突。
        // 不進入編輯模式、不修改資料。
        // ====================================================================
        private void RomDataGrid_PreviewMouseLeftButtonDown(
            object sender,
            System.Windows.Input.MouseButtonEventArgs e)
        {
            // ⭐ 批次修改後，不能把 ScrollBar 的滑鼠事件當成「選擇遊戲」。
            // PreviewMouseLeftButtonDown 會沿著視覺樹路由到 DataGrid，
            // 如果一按 Thumb 就解除抑制，CurrentCell 的延遲回呼便可能
            // 立刻再次 ScrollIntoView，把 Thumb 拉回原位置。
            DependencyObject? mouseSource = e.OriginalSource as DependencyObject;
            bool fromScrollBar =
                FindVisualParent<System.Windows.Controls.Primitives.ScrollBar>(mouseSource) != null;

            if (fromScrollBar)
            {
                // 只要使用者真的碰 ScrollBar，就把本次「自動捲回選取遊戲」取消。
                // 後續任何延遲 Dispatcher 回呼都必須尊重這個旗標。
                _dataGridScrollBarUserInteracted = true;
                _suppressDataGridAutoScrollAfterBatch = true;
                // 讓所有尚未執行的「操作完成後自動定位」回呼失效。
                ++_dataGridAutoRestoreGeneration;
            }
            else if (_suppressDataGridAutoScrollAfterBatch)
            {
                // 點資料列 = 使用者重新取得視野控制權。
                _suppressDataGridAutoScrollAfterBatch = false;
                _dataGridScrollBarUserInteracted = false;
                ++_dataGridAutoRestoreGeneration;
            }

            // ------------------------------------------------------------
            // 1. 只有 Alt + 左鍵才處理
            // ------------------------------------------------------------
            if ((Keyboard.Modifiers & ModifierKeys.Alt) != ModifierKeys.Alt)
                return;

            // ------------------------------------------------------------
            // 2. 找出滑鼠所在的 DataGridCell
            // ------------------------------------------------------------
            DependencyObject? source =
                e.OriginalSource as DependencyObject;

            DataGridCell? cell =
                FindVisualParent<DataGridCell>(source);

            if (cell == null)
                return;

            // 不處理欄位標題
            if (FindVisualParent<DataGridColumnHeader>(source) != null)
                return;

            // ------------------------------------------------------------
            // 3. 找出這個 Cell 所屬的 DataGridRow
            // ------------------------------------------------------------
            DataGridRow? row =
                FindVisualParent<DataGridRow>(cell);

            if (row == null)
                return;

            if (row.Item is not GameRom rom)
                return;

            // ------------------------------------------------------------
            // 4. 取得目前欄位
            // ------------------------------------------------------------
            DataGridColumn? column = cell.Column;

            if (column == null)
                return;

            string header =
                column.Header?.ToString()?.Trim()
                ?? string.Empty;

            // ------------------------------------------------------------
            // 5. 依欄位取得要複製的資料
            // ------------------------------------------------------------
            string? value =
                GetGameRomCopyValue(
                    rom,
                    header);

            if (value == null)
                return;

            // ------------------------------------------------------------
            // 6. 寫入 Clipboard
            // ------------------------------------------------------------
            CopyGameTextToClipboard(
                value,
                header);

            // ------------------------------------------------------------
            // 7. 不讓 Alt + 左鍵繼續觸發 DataGrid 的其他滑鼠行為
            // ------------------------------------------------------------
            e.Handled = true;
        }
        // ====================================================================
        // 📋 依照 DataGrid 欄位 Header 取得 GameRom 要複製的資料
        // ====================================================================
        private static string? GetGameRomCopyValue(
            GameRom rom,
            string header)
        {
            switch (header)
            {
                // ------------------------------------------------------------
                // 遊戲名稱
                // ------------------------------------------------------------
                case "遊戲名稱":
                    return rom.RomName ?? string.Empty;

                // ------------------------------------------------------------
                // 類型
                // ------------------------------------------------------------
                case "類型":
                    return rom.GameType ?? string.Empty;

                // ------------------------------------------------------------
                // 語言
                // ------------------------------------------------------------
                case "語言":
                    return rom.Language ?? string.Empty;

                // ------------------------------------------------------------
                // 發行年份
                // ------------------------------------------------------------
                case "發行年份":
                    return rom.PublishYear ?? string.Empty;

                // ------------------------------------------------------------
                // 公司
                // ------------------------------------------------------------
                case "公司":
                    return rom.Company ?? string.Empty;

                // ------------------------------------------------------------
                // 運行平台
                // ------------------------------------------------------------
                case "運行平台":
                    return rom.DisplayPlatform ?? string.Empty;

                // ------------------------------------------------------------
                // 玩家
                // ------------------------------------------------------------
                case "玩家":
                    return rom.MaxPlayers.ToString();

                // ------------------------------------------------------------
                // ⭐ 檔案路徑
                //
                // 不再複製 RomPath。
                //
                // Alt + 左鍵直接複製：
                //     RomFileName
                //
                // RomFileName 本身就是無副檔名的實際檔名。
                // ------------------------------------------------------------
                case "檔案路徑":
                    return rom.RomFileName ?? string.Empty;

                // ------------------------------------------------------------
                // 18+
                // ------------------------------------------------------------
                case "18+":
                    return rom.Is18Plus ? "是" : "否";

                // ------------------------------------------------------------
                // 執行模擬器
                // ------------------------------------------------------------
                case "執行模擬器":
                    return rom.Emulator?.EmulatorName ?? string.Empty;

                // ------------------------------------------------------------
                // 專屬參數
                // ------------------------------------------------------------
                case "專屬參數":
                    return rom.Parameters ?? string.Empty;

                // ------------------------------------------------------------
                // 已通關
                // ------------------------------------------------------------
                case "已通關":
                    return rom.IsCompleted ? "是" : "否";

                // ------------------------------------------------------------
                // ⭐ 備註說明
                // XAML 實際 Binding = Comment
                // ------------------------------------------------------------
                case "備註說明":
                    return rom.Comment ?? string.Empty;

                // ------------------------------------------------------------
                // ⭐ 別名 / 譯名
                // XAML 實際 Binding = AlternativeName
                // ------------------------------------------------------------
                case "別名/譯名":
                    return rom.AlternativeName ?? string.Empty;

                default:
                    return null;
            }
        }
        // ====================================================================
        // 📋 實際寫入 Windows Clipboard
        // ====================================================================
        private static void CopyGameTextToClipboard(
            string? value,
            string fieldName)
        {
            string text = value ?? string.Empty;

            try
            {
                Clipboard.SetText(text);
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[CopyGameText] 複製 {fieldName} 失敗：{ex.Message}");
            }
        }
    }
}