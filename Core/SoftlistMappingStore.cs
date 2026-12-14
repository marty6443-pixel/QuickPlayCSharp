using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;

namespace QuickPlayCSharp.Core
{
    public sealed class SoftlistMappingDatabase
    {
        public string Version { get; set; } = string.Empty;
        public List<SoftlistPlatformMapping> Platforms { get; set; } = new();
        public List<SoftlistXmlMapping> Softlists { get; set; } = new();
        public List<SoftlistMachineXmlMapping> MachineXml { get; set; } = new();
        public List<HbmameSoftlistMapping> Hbmame { get; set; } = new();
    }

    public sealed class SoftlistPlatformMapping
    {
        public string PlatformName { get; set; } = string.Empty;
        public string MachineName { get; set; } = string.Empty;
        public string IconName { get; set; } = string.Empty;
        public string Source { get; set; } = string.Empty;
        public bool IsHbmame { get; set; }
    }

    public sealed class SoftlistXmlMapping
    {
        public string PlatformName { get; set; } = string.Empty;
        public string XmlName { get; set; } = string.Empty;
        public string IconName { get; set; } = string.Empty;
        public string MachineName { get; set; } = string.Empty;
        public bool IsHbmame { get; set; }
        // 第四層平台名稱可能與 XML 檔名不同，例如 3DO 的 3do_fz1 使用 3do.xml。
        public string DevicePlatformName { get; set; } = string.Empty;
        // 依 XML sharedfeat compatibility 選擇的 MAME Machine。
        public List<SoftlistMachineVariantMapping> MachineVariants { get; set; } = new();
        // Excel 正式 Mapping 中該 XML 的完整 Machine 候選清單。
        public List<string> MachineCandidates { get; set; } = new();
    }

    public sealed class SoftlistMachineVariantMapping
    {
        public string Compatibility { get; set; } = string.Empty;
        public string MachineName { get; set; } = string.Empty;
    }

    public sealed class SoftlistMachineXmlMapping
    {
        public string MachineName { get; set; } = string.Empty;
        public string XmlName { get; set; } = string.Empty;
        public string PlatformName { get; set; } = string.Empty;
        public bool IsHbmame { get; set; }
    }

    public sealed class HbmameSoftlistMapping
    {
        public string PlatformName { get; set; } = string.Empty;
        public string MachineName { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string XmlName { get; set; } = string.Empty;
        public string PlatformIconName { get; set; } = string.Empty;
        public string SoftlistIconName { get; set; } = string.Empty;
    }

    public static class SoftlistMappingStore
    {
        private const string MappingResourceName = "GamePowerCenter.Data.SoftlistMapping.json";
        private static SoftlistMappingDatabase? _cached;

        public static SoftlistMappingDatabase Load()
        {
            if (_cached != null) return _cached;

            Assembly assembly = typeof(SoftlistMappingStore).Assembly;
            using Stream stream = assembly.GetManifestResourceStream(MappingResourceName)
                ?? throw new FileNotFoundException($"找不到內嵌的 Softlist Mapping 資源：{MappingResourceName}");
            using var reader = new StreamReader(stream);
            string json = reader.ReadToEnd();

            _cached = JsonSerializer.Deserialize<SoftlistMappingDatabase>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? throw new InvalidDataException("Softlist Mapping 資料庫格式無效。");

            if (_cached.Platforms.Count == 0 || _cached.Softlists.Count == 0)
                throw new InvalidDataException("Softlist Mapping 資料庫缺少平台或 XML 對照資料。");

            return _cached;
        }
    }
}
