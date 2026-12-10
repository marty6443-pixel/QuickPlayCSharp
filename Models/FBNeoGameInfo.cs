using System.Collections.Generic;

namespace QuickPlayCSharp.Models
{
    /// <summary>FBNeo Arcade 基本資料庫根節點。</summary>
    public sealed class FBNeoDbRoot
    {
        public string PlatformName { get; set; } = string.Empty;
        public string DatabaseVersion { get; set; } = "1.1";
        // 1.1 起保存每筆 ROM 的 status（例如 nodump），舊資料庫需重新分析後才能完整驗證。
        public bool RomStatusAvailable { get; set; } = false;
        public string DatabaseName { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string FBNeoVersion { get; set; } = "尚未建立";
        public string Author { get; set; } = string.Empty;
        public string Homepage { get; set; } = string.Empty;
        public string Url { get; set; } = string.Empty;
        public string GeneratedDate { get; set; } = string.Empty;
        public int GameCount { get; set; }
        public List<FBNeoGameInfo> Games { get; set; } = new();
    }

    /// <summary>FBNeo listinfo.xml 的單筆遊戲資料。</summary>
    public sealed class FBNeoGameInfo
    {
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string AlternativeName { get; set; } = string.Empty; // .lst 遊戲名稱翻譯
        public string Year { get; set; } = string.Empty;
        public string Manufacturer { get; set; } = string.Empty;
        public string SourceFile { get; set; } = string.Empty;
        public string Comment { get; set; } = string.Empty;
        public bool IsBios { get; set; }
        public string CloneOf { get; set; } = string.Empty;
        public string RomOf { get; set; } = string.Empty;
        public FBNeoVideoInfo? Video { get; set; }
        public FBNeoDriverInfo? Driver { get; set; }
        // 同一 Set Name 在 listextrainfo.txt 偶爾可能出現多筆，保留全部候選，不任意覆蓋。
        public List<FBNeoExtraInfo> ExtraInfo { get; set; } = new();
        public List<FBNeoRomInfo> Roms { get; set; } = new();
        public List<string> Samples { get; set; } = new();
    }

    public sealed class FBNeoVideoInfo
    {
        public string Type { get; set; } = string.Empty;
        public string Orientation { get; set; } = string.Empty;
        public int Width { get; set; }
        public int Height { get; set; }
        public int AspectX { get; set; }
        public int AspectY { get; set; }
    }

    public sealed class FBNeoDriverInfo
    {
        public string Status { get; set; } = string.Empty;
    }

    public sealed class FBNeoExtraInfo
    {
        public string VisibleSize { get; set; } = string.Empty;
        public string AspectRatio { get; set; } = string.Empty;
        public string HardwareCode { get; set; } = string.Empty;
        public string HardwareDescription { get; set; } = string.Empty;
        public int WorkingStatus { get; set; }
        public int MaxPlayers { get; set; }
        public int GenreFlags { get; set; }
        public int FamilyFlags { get; set; }
        public string Comments { get; set; } = string.Empty;
    }

    public sealed class FBNeoRomInfo
    {
        public string Name { get; set; } = string.Empty;
        // 保留 FBNeo XML 原始 merge 屬性；資料庫分析階段不展開或複製 Parent ROM。
        public string? Merge { get; set; }
        public string Status { get; set; } = string.Empty;
        public long Size { get; set; }
        public string CRC { get; set; } = string.Empty;
    }
}
