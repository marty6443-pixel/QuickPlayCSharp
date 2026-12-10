using System.Collections.Generic;

namespace QuickPlayCSharp.Models
{
    /// <summary>Raine 專用基本資料庫根節點。</summary>
    public sealed class RaineDbRoot
    {
        public string PlatformName { get; set; } = string.Empty;
        public string RaineVersion { get; set; } = "尚未建立";
        public List<RaineGameInfo> Games { get; set; } = new();
    }

    /// <summary>Raine gameinfo 所提供的必要遊戲資料。</summary>
    public sealed class RaineGameInfo
    {
        public string Name { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string AlternativeName { get; set; } = string.Empty; // .lst 遊戲名稱翻譯
        public string Company { get; set; } = string.Empty;
        public string Year { get; set; } = string.Empty;
        public string Language { get; set; } = "English";
        public string ParentName { get; set; } = string.Empty;
        public string Source { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public List<RaineRomInfo> Roms { get; set; } = new();
        public List<string> ArchiveNames { get; set; } = new();
    }

    public sealed class RaineRomInfo
    {
        public string Name { get; set; } = string.Empty;
        public string Merge { get; set; } = string.Empty;
        public long Size { get; set; }
        public string Crc32 { get; set; } = string.Empty;
        public string RegionA { get; set; } = string.Empty;
        public string RegionB { get; set; } = string.Empty;
    }
}
