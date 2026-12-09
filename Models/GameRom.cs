using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace QuickPlayCSharp.Models
{
    public class GameRom
    {
        // 1. 原本保留的核心基本欄位
        private string _romName = string.Empty;
        public string RomName
        {
            get => _romName;
            set => SetProperty(ref _romName, value, nameof(RomName));
        }
        private string _romPath = string.Empty;
        public string RomPath
        {
            get => _romPath;
            set => SetProperty(ref _romPath, value, nameof(RomPath));
        }
        // 🎯 新增欄位：專門儲存 MAME 的遊戲代號 (例如: "sf2", "pacman")
        private string _mameName = string.Empty;
        public string MameName
        {
            get => _mameName;
            set => SetProperty(ref _mameName, value, nameof(MameName));
        }
        // Raine -romcheck 的檢查結果；OK / BAD / Skipped。MAME 與其他模組維持空值。
        private string _raineCheckStatus = string.Empty;
        public string RaineCheckStatus
        {
            get => _raineCheckStatus;
            set => SetProperty(ref _raineCheckStatus, value ?? string.Empty, nameof(RaineCheckStatus));
        }
        private string _extension = string.Empty;
        public string Extension
        {
            get => _extension;
            set => SetProperty(ref _extension, value, nameof(Extension));
        }
        private string _platform = string.Empty;
        public string Platform
        {
            get => _platform;
            set => SetProperty(ref _platform, value, nameof(Platform));
        }

        // 2. ⭕ 【全新擴充】你指定新增的復古遊戲專屬資料欄位
        private string _alternativeName = string.Empty;
        public string AlternativeName
        {
            get => _alternativeName;
            set => SetProperty(ref _alternativeName, value, nameof(AlternativeName));
        } // 別名 / 譯名
        private string _gameType = string.Empty;
        public string GameType
        {
            get => _gameType;
            set => SetProperty(ref _gameType, value, nameof(GameType));
        }        // 遊戲類型 (例如: RPG, ACT)
        private string _language = string.Empty;
        public string Language
        {
            get => _language;
            set => SetProperty(ref _language, value, nameof(Language));
        }        // 語言 (例如: 日文, 英文)
        private string _company = string.Empty;
        public string Company
        {
            get => _company;
            set => SetProperty(ref _company, value, nameof(Company));
        }         // 開發/發行公司 (例如: Konami, Falcom)
        private string _publishYear = string.Empty;
        public string PublishYear
        {
            get => _publishYear;
            set => SetProperty(ref _publishYear, value, nameof(PublishYear));
        }         // 開發年份 (1984)
        private int _maxPlayers = 1;
        public int MaxPlayers
        {
            get => _maxPlayers;
            set => SetProperty(ref _maxPlayers, value, nameof(MaxPlayers));
        }                    // 最大遊玩人數 (預設 1 人)
        private bool _is18Plus = false;
        public bool Is18Plus
        {
            get => _is18Plus;
            set => SetProperty(ref _is18Plus, value, nameof(Is18Plus));
        }                 // 是否為 18+ 限制級
        private string _comment = string.Empty;
        public string Comment
        {
            get => _comment;
            set => SetProperty(ref _comment, value, nameof(Comment));
        }         // 備註 / 心得 / 攻略提示
        private string _parameters = string.Empty;
        public string Parameters
        {
            get => _parameters;
            set => SetProperty(ref _parameters, value, nameof(Parameters));
        }      // 該 ROM 專屬的獨立啟動參數
        private bool _isCompleted = false;
        public bool IsCompleted
        {
            get => _isCompleted;
            set => SetProperty(ref _isCompleted, value, nameof(IsCompleted));
        }

        // 遊戲媒體種類：Default、PhysicalWithManual、PhysicalNoManual、
        // DigitalWithManual、DigitalNoManual。舊資料未包含此欄位時一律視為 Default。
        private string _gameMediaType = "Default";
        public string GameMediaType
        {
            get => _gameMediaType;
            set => SetProperty(ref _gameMediaType, string.IsNullOrWhiteSpace(value) ? "Default" : value, nameof(GameMediaType));
        }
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
        private string _romFileName = string.Empty;
        public string RomFileName
        {
            get => _romFileName;
            set => SetProperty(ref _romFileName, value, nameof(RomFileName));
        }
        // 3. ⭕ 【架構優化】移除 DiskLabel，並把 EmulatorPath 改成直接關聯 Emulator 物件
        private Emulator? _emulator = default!;
        public Emulator? Emulator
        {
            get => _emulator;
            set => SetProperty(ref _emulator, value, nameof(Emulator));
        }
        // 🎯 【全新自訂參數】：未來功能擴充預留
        private string _series = string.Empty;
        public string Series
        {
            get => _series;
            set => SetProperty(ref _series, value, nameof(Series));
        }   // 遊戲隸屬的系列（例如：軒轅劍、太空戰士）
        private bool _isFavorite = false;
        public bool IsFavorite
        {
            get => _isFavorite;
            set => SetProperty(ref _isFavorite, value, nameof(IsFavorite));
        }        // 是否為我的最愛

        // 🖼️ 圖檔存在性快取：Key=圖片種類名稱（Title / ScreenShot / Front...），Value=該圖檔目前是否存在。
        // 只記錄「是否存在」，不保存實際圖片路徑。
        private Dictionary<string, bool> _imageExists = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, bool> ImageExists
        {
            get => _imageExists;
            set => SetProperty(ref _imageExists, value, nameof(ImageExists));
        }

        private bool _isSoftlist = false;

        public bool IsSoftlist

        {

            get => _isSoftlist;

            set => SetProperty(ref _isSoftlist, value, nameof(IsSoftlist));

        }      // 是否為 Softlist 遊戲

        // 🎯 【狀態參數】：預設為 true。若為 false，則 DataGrid 整行變紅
        private bool _isExecutable = true;

        // 🎯【群組核心欄位】
        private bool _isGroupParent = false;
        public bool IsGroupParent
        {
            get => _isGroupParent;
            set => SetProperty(ref _isGroupParent, value, nameof(IsGroupParent));
        }       // 是否為群組主體
        private bool _isGroupChild = false;
        public bool IsGroupChild
        {
            get => _isGroupChild;
            set => SetProperty(ref _isGroupChild, value, nameof(IsGroupChild));
        }        // 是否為群組內的子遊戲
        private string? _groupId = null;
        public string? GroupId
        {
            get => _groupId;
            set => SetProperty(ref _groupId, value, nameof(GroupId));
        }           // 用來綁定同一群組的唯一識別碼 (Guid)
        private string? _defaultLaunchRomPath = default!;
        public string? DefaultLaunchRomPath
        {
            get => _defaultLaunchRomPath;
            set => SetProperty(ref _defaultLaunchRomPath, value, nameof(DefaultLaunchRomPath));
        }     // 群組預設啟動的 ROM 路徑

        // 🎯【UI 控制欄位】
        private bool _isGroupExpanded = false;
        public bool IsGroupExpanded
        {
            get => _isGroupExpanded;
            set => SetProperty(ref _isGroupExpanded, value, nameof(IsGroupExpanded));
        }     // 群組目前是否展開
        private bool _isVisibleOnList = true;
        public bool IsVisibleOnList
        {
            get => _isVisibleOnList;
            set => SetProperty(ref _isVisibleOnList, value, nameof(IsVisibleOnList));
        }      // 目前是否應該顯示在 DataGrid 上
        private string _displayMargin = "0,0,0,0";
        public string DisplayMargin
        {
            get => _displayMargin;
            set => SetProperty(ref _displayMargin, value, nameof(DisplayMargin));
        }  // 控制子遊戲名稱前方的空白縮進
        private string _iconPath = "UI\\icons\\default.ico";
        public string IconPath
        {
            get => _iconPath;
            set => SetProperty(ref _iconPath, value, nameof(IconPath));
        } // 預設 Icon 欄位
        private bool _isFileMissing = false;
        public bool IsFileMissing
        {
            get => _isFileMissing;
            set => SetProperty(ref _isFileMissing, value, nameof(IsFileMissing));
        }
        // 🌟 唯讀檢視屬性：專門給 UI 顯示用，不參與序列化存檔，資料架構保持 100% 不變
        [System.Text.Json.Serialization.JsonIgnore]
        public string DisplayPlatform => Platform ?? string.Empty;
        [System.Text.Json.Serialization.JsonIgnore]
        public object? CoverImagePath { get; set; }
        private bool _isNameExchanged = false;
        public bool IsNameExchanged
        {
            get => _isNameExchanged;
            set => SetProperty(ref _isNameExchanged, value, nameof(IsNameExchanged));
        }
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
        public string SortGameMediaType { get; set; } = string.Empty;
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
        private string? _parentGroupName = null;
        public string? ParentGroupName
        {
            get => _parentGroupName;
            set => SetProperty(ref _parentGroupName, value, nameof(ParentGroupName));
        }
        // 🌟 新增這一行：用來控制在「我的最愛」或「子系列」平鋪檢視時強制顯示圖示
        private bool _forceShowChildIcon = false;
        public bool ForceShowChildIcon
        {
            get => _forceShowChildIcon;
            set => SetProperty(ref _forceShowChildIcon, value, nameof(ForceShowChildIcon));
        }
        // 🌟 記錄父系遊戲的 MAME 短代號（供 mameinfo.dat 向上回溯使用）
        // 🌟 記錄 MAME Softlist 的平台短代號（例如 "nes", "gameboy", "snes" 等）
        private string _softlistPlatform = string.Empty;
        public string SoftlistPlatform
        {
            get => _softlistPlatform;
            set => SetProperty(ref _softlistPlatform, value, nameof(SoftlistPlatform));
        }
        private bool SetProperty<T>(ref T field, T value, string propertyName)
        {
            if (EqualityComparer<T>.Default.Equals(field, value))
                return false;

            field = value;
            OnPropertyChanged(propertyName);
            return true;
        }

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
