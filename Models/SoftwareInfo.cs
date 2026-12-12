using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace QuickPlayCSharp.Models
{
    public class SoftwareListRoot
    {
        public List<SoftwareInfo> Softwares { get; set; } = new List<SoftwareInfo>();
    }

    public class SoftwareInfo
    {
        public string Name { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Year { get; set; } = string.Empty;
        public string Company { get; set; } = string.Empty;
        public string AltTitle { get; set; } = string.Empty;
        public string ParentName { get; set; } = string.Empty; // 🎯 新增：對應 cloneof 屬性
        // MAME Softlist XML 的 sharedfeat name="compatibility" value。
        public string Compatibility { get; set; } = string.Empty;
        public string DiskName { get; set; } = string.Empty; // 🌟 儲存從 <disk name="..."> 解析出來的名稱
        // 與 MAME GameInfo 使用相同定義：完全沒有 ROM/Disk；或所有 ROM 均為 nodump。
        public bool NoROMDISK { get; set; } = false;
        public bool IsAllNoDump { get; set; } = false;
        public List<SoftwareRomInfo> Roms { get; set; } = new List<SoftwareRomInfo>();
    }

    public class SoftwareRomInfo
    {
        public string Name { get; set; } = string.Empty;
        public string Status { get; set; } = "good";
    }
}
