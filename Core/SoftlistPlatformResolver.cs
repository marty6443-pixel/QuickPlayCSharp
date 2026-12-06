using System;
using System.Collections.Generic;
using System.Linq;
using static QuickPlayCSharp.UI.MainWindow;

namespace QuickPlayCSharp.Core
{
    /// <summary>
    /// Centralized recognition and hierarchy resolution for legacy and modern Softlist platforms.
    /// Modern metadata always takes precedence over legacy name patterns.
    /// </summary>
    public static class SoftlistPlatformResolver
    {
        public enum Architecture
        {
            NotSoftlist,
            Legacy,
            Modern
        }

        public enum Layer
        {
            Unknown,
            Root,
            Category,
            Device
        }

        public sealed class Resolution
        {
            public Architecture Version { get; init; }
            public Layer PlatformLayer { get; init; }
            public string PlatformName { get; init; } = string.Empty;
            public string ParentPlatformName { get; init; } = string.Empty;
            public bool IsAnomaly { get; init; }
            public string AnomalyReason { get; init; } = string.Empty;
            public bool IsSoftlist => Version != Architecture.NotSoftlist;
        }

        public static Resolution Resolve(CustomPlatformConfig? platform, IReadOnlyCollection<CustomPlatformConfig>? platforms = null)
        {
            if (platform == null)
                return new Resolution { Version = Architecture.NotSoftlist };

            string name = (platform.PlatformName ?? string.Empty).Trim();
            string role = (platform.PlatformRole ?? string.Empty).Trim();
            string scanner = (platform.ScannerType ?? string.Empty).Trim();
            string deviceXml = (platform.DeviceXmlPath ?? string.Empty).Trim();
            string parentName = (platform.ParentPlatformName ?? string.Empty).Trim();

            bool hasRole = !string.IsNullOrWhiteSpace(role);
            bool legacyCategoryName = name.EndsWith("-SL", StringComparison.OrdinalIgnoreCase) &&
                                      !name.Contains(" - ", StringComparison.Ordinal);
            bool legacyDeviceName = name.EndsWith("-SL", StringComparison.OrdinalIgnoreCase) &&
                                    name.Contains(" - ", StringComparison.Ordinal);
            bool legacyRootName = name.Equals("Softlist", StringComparison.OrdinalIgnoreCase) ||
                                  (name.StartsWith("Softlist-", StringComparison.OrdinalIgnoreCase) &&
                                   !name.EndsWith("-SL", StringComparison.OrdinalIgnoreCase));
            bool scannerIsSoftlist = scanner.Equals("Softlist", StringComparison.OrdinalIgnoreCase);

            if (hasRole)
            {
                Layer metadataLayer = RoleToLayer(role);

                // 只有明確的 SoftlistRoot / SoftlistCategory / SoftlistDevice
                // 才屬於新版 Softlist。General、ArcadeRoot 等其他平台角色
                // 不可因為 Role 非空就被誤判成 Softlist。
                if (metadataLayer == Layer.Unknown)
                    return new Resolution { Version = Architecture.NotSoftlist };

                string anomaly = string.Empty;
                if (metadataLayer == Layer.Unknown)
                    anomaly = $"PlatformRole 值不受辨識：{role}";
                else if (metadataLayer != Layer.Root && string.IsNullOrWhiteSpace(parentName))
                    anomaly = "新版 Softlist 子平台缺少 ParentPlatformName";
                else if (metadataLayer == Layer.Root && !string.IsNullOrWhiteSpace(parentName))
                    anomaly = "SoftlistRoot 不應設定 ParentPlatformName";
                else if (metadataLayer != Layer.Root && platforms != null &&
                         !platforms.Any(p => string.Equals(p.PlatformName, parentName, StringComparison.OrdinalIgnoreCase)))
                    anomaly = $"ParentPlatformName 指向不存在的平台：{parentName}";
                else if (metadataLayer == Layer.Device && string.IsNullOrWhiteSpace(deviceXml))
                    anomaly = "SoftlistDevice 缺少 DeviceXmlPath";
                else if (metadataLayer == Layer.Category && !string.IsNullOrWhiteSpace(deviceXml))
                    anomaly = "SoftlistCategory 不應設定 DeviceXmlPath";
                else if (metadataLayer != Layer.Root && platforms != null)
                {
                    CustomPlatformConfig? parent = platforms.FirstOrDefault(p =>
                        string.Equals(p.PlatformName, parentName, StringComparison.OrdinalIgnoreCase));
                    if (parent != null)
                    {
                        Layer expectedParentLayer = metadataLayer == Layer.Category ? Layer.Root : Layer.Category;
                        Resolution parentResolution = Resolve(parent, null);
                        if (parentResolution.PlatformLayer != expectedParentLayer ||
                            parentResolution.Version != Architecture.Modern)
                            anomaly = metadataLayer == Layer.Category
                                ? "SoftlistCategory 的父平台不是新版 SoftlistRoot"
                                : "SoftlistDevice 的父平台不是新版 SoftlistCategory";
                    }
                }

                return new Resolution
                {
                    Version = Architecture.Modern,
                    PlatformLayer = metadataLayer,
                    PlatformName = name,
                    ParentPlatformName = parentName,
                    IsAnomaly = anomaly.Length > 0,
                    AnomalyReason = anomaly
                };
            }

            // Legacy recognition is used only when PlatformRole is empty.
            if (legacyRootName || legacyCategoryName || legacyDeviceName || scannerIsSoftlist || !string.IsNullOrWhiteSpace(deviceXml))
            {
                Layer layer = legacyRootName ? Layer.Root :
                              legacyDeviceName || !string.IsNullOrWhiteSpace(deviceXml) ? Layer.Device :
                              legacyCategoryName ? Layer.Category : Layer.Unknown;
                string legacyParent = ResolveLegacyParent(platform, layer, platforms);
                string anomaly = string.Empty;
                if (layer == Layer.Unknown)
                    anomaly = "舊版 Softlist 平台缺少可辨識的層級資訊";
                else if (layer != Layer.Root && !string.IsNullOrWhiteSpace(legacyParent) && platforms != null &&
                         !platforms.Any(p => string.Equals(p.PlatformName, legacyParent, StringComparison.OrdinalIgnoreCase)))
                    anomaly = $"舊版父平台無法在現有平台清單中確認：{legacyParent}";

                return new Resolution
                {
                    Version = Architecture.Legacy,
                    PlatformLayer = layer,
                    PlatformName = name,
                    ParentPlatformName = legacyParent,
                    IsAnomaly = anomaly.Length > 0,
                    AnomalyReason = anomaly
                };
            }

            return new Resolution { Version = Architecture.NotSoftlist, PlatformName = name };
        }


        /// <summary>
        /// Returns the local display name for a Softlist platform.
        /// Modern names are resolved from ParentPlatformName; legacy names retain
        /// their historical display conventions. The result is shared by all UI
        /// surfaces so the same platform is displayed consistently.
        /// </summary>
        public static string GetDisplayName(CustomPlatformConfig? platform,
            IReadOnlyCollection<CustomPlatformConfig>? platforms = null)
        {
            if (platform == null)
                return string.Empty;

            string fullName = (platform.PlatformName ?? string.Empty).Trim();
            if (fullName.Length == 0)
                return string.Empty;

            Resolution resolution = Resolve(platform, platforms);
            if (!resolution.IsSoftlist)
                return fullName;

            string baseName = (platform.PlatformBaseName ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(baseName))
                return baseName;

            if (resolution.PlatformLayer == Layer.Root)
                return fullName;

            string parentName = resolution.ParentPlatformName;
            if (resolution.Version == Architecture.Modern)
            {
                if (!string.IsNullOrWhiteSpace(parentName) &&
                    fullName.StartsWith(parentName + "-", StringComparison.OrdinalIgnoreCase))
                    return fullName.Substring(parentName.Length + 1);

                return fullName;
            }

            if (resolution.PlatformLayer == Layer.Device)
            {
                int separator = fullName.LastIndexOf(" - ", StringComparison.Ordinal);
                string localName = separator >= 0
                    ? fullName.Substring(separator + 3)
                    : fullName;

                if (localName.EndsWith("-SL", StringComparison.OrdinalIgnoreCase))
                    localName = localName.Substring(0, localName.Length - 3).Trim();

                return localName;
            }

            if (resolution.PlatformLayer == Layer.Category)
            {
                string localName = fullName;
                if (!string.IsNullOrWhiteSpace(parentName) &&
                    localName.StartsWith(parentName + "-", StringComparison.OrdinalIgnoreCase))
                    localName = localName.Substring(parentName.Length + 1);

                if (localName.EndsWith("-SL", StringComparison.OrdinalIgnoreCase))
                    localName = localName.Substring(0, localName.Length - 3).Trim();

                return localName;
            }

            return fullName;
        }

        public static bool IsSoftlistRoot(CustomPlatformConfig? platform, IReadOnlyCollection<CustomPlatformConfig>? platforms = null) =>
            Resolve(platform, platforms).PlatformLayer == Layer.Root;

        public static bool IsSoftlistCategory(CustomPlatformConfig? platform, IReadOnlyCollection<CustomPlatformConfig>? platforms = null) =>
            Resolve(platform, platforms).PlatformLayer == Layer.Category;

        public static bool IsSoftlistDevice(CustomPlatformConfig? platform, IReadOnlyCollection<CustomPlatformConfig>? platforms = null) =>
            Resolve(platform, platforms).PlatformLayer == Layer.Device;

        public static string ResolveParentName(CustomPlatformConfig? platform, IReadOnlyCollection<CustomPlatformConfig>? platforms = null)
        {
            Resolution result = Resolve(platform, platforms);
            return result.ParentPlatformName;
        }

        private static Layer RoleToLayer(string role)
        {
            if (role.Equals("SoftlistRoot", StringComparison.OrdinalIgnoreCase)) return Layer.Root;
            if (role.Equals("SoftlistCategory", StringComparison.OrdinalIgnoreCase)) return Layer.Category;
            if (role.Equals("SoftlistDevice", StringComparison.OrdinalIgnoreCase)) return Layer.Device;
            return Layer.Unknown;
        }

        private static string ResolveLegacyParent(CustomPlatformConfig platform, Layer layer,
            IReadOnlyCollection<CustomPlatformConfig>? platforms)
        {
            string configuredParent = (platform.ParentPlatformName ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(configuredParent))
            {
                if (platforms != null && !platforms.Any(p => string.Equals(p.PlatformName, configuredParent, StringComparison.OrdinalIgnoreCase)) &&
                    layer == Layer.Device && platforms.Any(p => string.Equals(p.PlatformName, configuredParent + "-SL", StringComparison.OrdinalIgnoreCase)))
                    return configuredParent + "-SL";
                return configuredParent;
            }

            if (layer == Layer.Device)
            {
                string name = (platform.PlatformName ?? string.Empty).Trim();
                int separator = name.LastIndexOf(" - ", StringComparison.Ordinal);
                if (separator > 0)
                {
                    string category = name.Substring(0, separator);
                    return category.EndsWith("-SL", StringComparison.OrdinalIgnoreCase) ? category : category + "-SL";
                }
            }

            if (layer == Layer.Category || layer == Layer.Device)
            {
                if (platforms != null)
                {
                    CustomPlatformConfig? root = platforms.FirstOrDefault(p =>
                        string.Equals(p.PlatformName, "Softlist", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(p.ScannerType, "Softlist", StringComparison.OrdinalIgnoreCase));
                    if (root != null) return root.PlatformName;
                }
                return "Softlist";
            }
            return string.Empty;
        }
    }
}
