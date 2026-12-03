using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace QuickPlayCSharp.Models
{
    public class MameDbRoot
    {
        // 舊版資料庫沒有此欄位；空白代表 legacy Arcade database。
        public string PlatformName { get; set; } = string.Empty;
        public string MameVersion { get; set; } = "尚未建立";
        public string LanguageVersion { get; set; } = "尚未建立";
        public string CategoryVersion { get; set; } = "尚未建立";
        public List<MameGameInfo> Games { get; set; } = new List<MameGameInfo>();
    }
    public class MameGameInfo
    {
        // 🎯 核心識別與顯示資訊
        public string Name { get; set; } = string.Empty;       // MAME 執行名稱
        public string Title { get; set; } = string.Empty;      // 遊戲標題
        public string AlternativeName { get; set; } = string.Empty; // 遊戲譯名
        public string Year { get; set; } = string.Empty;       // 發行年份
        public string Company { get; set; } = string.Empty;    // 發行公司

        // 🎯 遊戲屬性分類 (保留欄位)
        public string Type { get; set; } = string.Empty;       // 遊戲類型
        public string Language { get; set; } = string.Empty;   // 遊戲語言

        // 🎯 結構與群組關聯
        public string ParentName { get; set; } = string.Empty; // Cloneof 關聯
        public string Source { get; set; } = string.Empty; //romof 關聯
        public bool IsBios { get; set; } = false;              // 是否為 BIOS
        public bool IsDevice { get; set; } = false;            // 是否為 Device
        public bool IsMechanical { get; set; } = false;        // 是否為機械遊戲
        public bool IsRunnable { get; set; } = true;
        public string Status { get; set; } = "good";           // 模擬狀態
        public bool IsAllNoDump { get; set; } = true;
        public List<RomInfo> Roms { get; set; } // 假設你有這個結構，包含 status 資訊
        public class RomInfo
        {
            public string Name { get; set; } = string.Empty;
            public string Status { get; set; } = "good";// 通常是 "good" 或 "nodump"
        }
        public string DiskName { get; set; } = string.Empty; // 新增此屬性
        public bool NoROMDISK { get; set; } = false; // 新增：預設為 false
        // 🎯 Softlist 三層結構自動化所需欄位
        public string PlatformName { get; set; } = "Arcade";     // 第二層：平台名稱
        public string SubPlatformName { get; set; } = string.Empty;  // 第三層：子平台名稱
        public string Media { get; set; } = string.Empty;        // 第三層：媒體/Part 類型
        public string Interface { get; set; } = string.Empty;    // MAME 啟動介面參數 (如: flop, cart)
        public string CustomArgs { get; set; } = string.Empty;   // 特殊自訂參數

        // 建構子
        public MameGameInfo() { Roms = new List<RomInfo>(); }
    }
}