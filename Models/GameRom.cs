using System;

namespace QuickPlayCSharp.Models
{
    public class GameRom
    {
        // 1. 原本保留的核心基本欄位
        public string RomName { get; set; } = string.Empty;
        public string RomPath { get; set; } = string.Empty;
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
        // ⭕ 新增：原始唯讀檔名（例如: Super Mario Bros (U).nes）
        // 雖然有 set 讓 Json 讀取，但在 UI 表格上我們不提供任何修改管道，達到不可被修改的效果
        public string RomFileName { get; set; } = string.Empty;
        // 3. ⭕ 【架構優化】移除 DiskLabel，並把 EmulatorPath 改成直接關聯 Emulator 物件
        public Emulator? Emulator { get; set; }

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