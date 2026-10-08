using System;

namespace QuickPlayCSharp.Models
{
    public class GameRom
    {
        // 1. 原本保留的核心基本欄位
        public string RomName { get; set; } = string.Empty;
        public string RomPath { get; set; } = string.Empty;
        // 🎯 新增欄位：專門儲存 MAME 的遊戲代號 (例如: "sf2", "pacman")
        public string MameName { get; set; } = string.Empty;
        public string Extension { get; set; } = string.Empty;
        public string Platform { get; set; } = string.Empty;

        // 2. ⭕ 【全新擴充】你指定新增的復古遊戲專屬資料欄位
        public string AlternativeName { get; set; } = string.Empty; // 別名 / 譯名
        public string GameType { get; set; } = string.Empty;        // 遊戲類型 (例如: RPG, ACT)
        public string Language { get; set; } = string.Empty;        // 語言 (例如: 日文, 英文)
        public string Company { get; set; } = string.Empty;         // 開發/發行公司 (例如: Konami, Falcom)
        public string PublishYear { get; set; } = string.Empty;         // 開發年份 (1984)
        public int MaxPlayers { get; set; } = 1;                    // 最大遊玩人數 (預設 1 人)
        public bool Is18Plus { get; set; } = false;                 // 是否為 18+ 限制級
        public string Comment { get; set; } = string.Empty;         // 備註 / 心得 / 攻略提示
        public string Parameters { get; set; } = string.Empty;      // 該 ROM 專屬的獨立啟動參數
        public bool IsCompleted { get; set; } = false;
        // 🎮 累計遊玩時間（單位：秒）。遊戲執行時由 MainWindow 自動累計。
        // 這個欄位不提供 DataGrid 直接編輯，只能透過遊戲計時或右鍵「重置累積時間」變更。
        private long _totalPlayTimeSeconds = 0;
        public long TotalPlayTimeSeconds
        {
            get => _totalPlayTimeSeconds;
            set
            {
                long normalizedValue = Math.Max(0, value);
                if (_totalPlayTimeSeconds != normalizedValue)
                {
                    _totalPlayTimeSeconds = normalizedValue;
                    OnPropertyChanged(nameof(TotalPlayTimeSeconds));
                    OnPropertyChanged(nameof(TotalPlayTimeDisplay));
                }
            }
        }

        [System.Text.Json.Serialization.JsonIgnore]
        public string TotalPlayTimeDisplay
        {
            get
            {
                long totalSeconds = Math.Max(0, TotalPlayTimeSeconds);

                // 0~59 秒：X秒
                // 1~59 分：X分XX秒
                // 1 小時以上：X小時XX分XX秒
                if (totalSeconds < 60)
                    return $"{totalSeconds}秒";

                long hours = totalSeconds / 3600;
                long minutes = (totalSeconds % 3600) / 60;
                long seconds = totalSeconds % 60;

                if (hours == 0)
                    return $"{minutes}分{seconds:00}秒";

                return $"{hours}小時{minutes:00}分{seconds:00}秒";
            }
        }
        // ⭕ 新增：原始唯讀檔名（例如: Super Mario Bros (U).nes）
        // 雖然有 set 讓 Json 讀取，但在 UI 表格上我們不提供任何修改管道，達到不可被修改的效果
        public string RomFileName { get; set; } = string.Empty;
        // 3. ⭕ 【架構優化】移除 DiskLabel，並把 EmulatorPath 改成直接關聯 Emulator 物件
        public Emulator? Emulator { get; set; }
        // 🎯 【全新自訂參數】：未來功能擴充預留
        public string Series { get; set; } = string.Empty;   // 遊戲隸屬的系列（例如：軒轅劍、太空戰士）
        public bool IsFavorite { get; set; } = false;        // 是否為我的最愛

        // 🖼️ 圖檔存在性快取：Key=圖片種類名稱（Title / ScreenShot / Front...），Value=該圖檔目前是否存在。
        // 只記錄「是否存在」，不保存實際圖片路徑。
        public Dictionary<string, bool> ImageExists { get; set; } =
            new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        public bool IsSoftlist { get; set; } = false;      // 是否為 Softlist 遊戲

        // 🎯 【狀態參數】：預設為 true。若為 false，則 DataGrid 整行變紅
        private bool _isExecutable = true;

        // 🎯【群組核心欄位】
        public bool IsGroupParent { get; set; } = false;       // 是否為群組主體
        public bool IsGroupChild { get; set; } = false;        // 是否為群組內的子遊戲
        public string? GroupId { get; set; } = null;           // 用來綁定同一群組的唯一識別碼 (Guid)
        public string? DefaultLaunchRomPath { get; set; }     // 群組預設啟動的 ROM 路徑

        // 🎯【UI 控制欄位】
        public bool IsGroupExpanded { get; set; } = false;     // 群組目前是否展開
        public bool IsVisibleOnList { get; set; } = true;      // 目前是否應該顯示在 DataGrid 上
        public string DisplayMargin { get; set; } = "0,0,0,0";  // 控制子遊戲名稱前方的空白縮進
        public string IconPath { get; set; } = "UI\\icons\\default.ico"; // 預設 Icon 欄位
        public bool IsFileMissing { get; set; } = false;
        // 🌟 唯讀檢視屬性：專門給 UI 顯示用，不參與序列化存檔，資料架構保持 100% 不變
        [System.Text.Json.Serialization.JsonIgnore]
        public string DisplayPlatform => Platform?.Replace("-SL", "", StringComparison.OrdinalIgnoreCase) ?? "";
        [System.Text.Json.Serialization.JsonIgnore]
        public object? CoverImagePath { get; set; }
        public bool IsNameExchanged { get; set; } = false;
        public bool IsExecutable
        {
            get => _isExecutable;
            set
            {
                if (_isExecutable != value)
                {
                    _isExecutable = value;
                    OnPropertyChanged(nameof(IsExecutable));
                }
            }
        }
        // 實作 INotifyPropertyChanged 的標準變數與方法
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
        // 🎯【群組強制黏著排序權杖】
        // 遊戲名稱排序專用：Parent / 一般遊戲 = RomName + Platform；Child = ParentName + Platform + RomName。
        [System.Text.Json.Serialization.JsonIgnore]
        public string SortWeight { get; set; } = string.Empty;

        // 🎯【群組黏著排序欄位】
        // 除「遊戲名稱」外，每一個可排序欄位都有自己的 Sort* 欄位。
        // 一般遊戲 / Group Parent 使用自己的值；Group Child 使用 Group Parent 的值。
        // 第二順位仍統一使用 SortWeight，確保 Child 永遠緊跟在 Parent 後面。
        [System.Text.Json.Serialization.JsonIgnore]
        public string SortGameType { get; set; } = string.Empty;
        [System.Text.Json.Serialization.JsonIgnore]
        public string SortLanguage { get; set; } = string.Empty;
        [System.Text.Json.Serialization.JsonIgnore]
        public string SortPublishYear { get; set; } = string.Empty;
        [System.Text.Json.Serialization.JsonIgnore]
        public string SortCompany { get; set; } = string.Empty;
        [System.Text.Json.Serialization.JsonIgnore]
        public string SortPlatform { get; set; } = string.Empty;
        [System.Text.Json.Serialization.JsonIgnore]
        public int SortMaxPlayers { get; set; } = 1;
        [System.Text.Json.Serialization.JsonIgnore]
        public string SortRomPath { get; set; } = string.Empty;
        [System.Text.Json.Serialization.JsonIgnore]
        public bool SortIs18Plus { get; set; } = false;
        [System.Text.Json.Serialization.JsonIgnore]
        public string SortEmulator { get; set; } = string.Empty;
        [System.Text.Json.Serialization.JsonIgnore]
        public string SortParameters { get; set; } = string.Empty;
        [System.Text.Json.Serialization.JsonIgnore]
        public long SortTotalPlayTimeSeconds { get; set; } = 0;
        [System.Text.Json.Serialization.JsonIgnore]
        public bool SortIsCompleted { get; set; } = false;
        [System.Text.Json.Serialization.JsonIgnore]
        public string SortComment { get; set; } = string.Empty;
        [System.Text.Json.Serialization.JsonIgnore]
        public string SortAlternativeName { get; set; } = string.Empty;

        // 📌 配合使用的輔助欄位（用來快取老大的名字，方便子遊戲隨身攜帶）
        public string? ParentGroupName { get; set; } = null;
        // 🌟 新增這一行：用來控制在「我的最愛」或「子系列」平鋪檢視時強制顯示圖示
        public bool ForceShowChildIcon { get; set; } = false;
        // 🌟 記錄父系遊戲的 MAME 短代號（供 mameinfo.dat 向上回溯使用）
        // 🌟 記錄 MAME Softlist 的平台短代號（例如 "nes", "gameboy", "snes" 等）
        public string SoftlistPlatform { get; set; } = string.Empty;
        protected void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(propertyName));
        }
        // 空建構函式：讓 JSON 序列化與資料綁定時更安全、自由
        public GameRom()
        {
        }

        // 完整參數建構函式：方便未來手動 new 物件時快速填入
        public GameRom(string romName, string romPath, string extension, string platform,
                       string alternativeName = "", string gameType = "", string language = "", string publishYear= "",
                       string company = "", int maxPlayers = 1, bool is18Plus = false,
                       string comment = "", string parameters = "", Emulator? emulator = null)
        {
            RomName = romName;
            RomPath = romPath;
            Extension = extension;
            Platform = platform;
            AlternativeName = alternativeName;
            GameType = gameType;
            Language = language;
            PublishYear = publishYear;
            Company = company;
            MaxPlayers = maxPlayers;
            Is18Plus = is18Plus;
            Comment = comment;
            Parameters = parameters;
            Emulator = emulator;
        }
    }
}