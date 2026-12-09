using System;
using System.IO;
using System.Diagnostics;
using System.Text.Json;
using QuickPlayCSharp.Models;

namespace QuickPlayCSharp.Core
{
    /// <summary>集中管理大型電玩掃描資料庫的命名、路徑及舊版遷移。</summary>
    public static class PlatformDatabaseManager
    {
        public static string PlatformsDirectory => Path.Combine(AppDataPathManager.DataDirectory, "platforms");

        public static string GetScanType(string scannerType)
        {
            string value = (scannerType ?? string.Empty).Trim();
            if (value.Equals("MAME", StringComparison.OrdinalIgnoreCase) ||
                value.Equals("HBMAME", StringComparison.OrdinalIgnoreCase))
                return "mame";
            return value.ToLowerInvariant();
        }

        public static string GetDatabaseFileName(string platformName, string scannerType)
        {
            // 資料庫檔名必須使用實際 PlatformName；不從 PlatformBaseName 或 PlatformSuffix 推導。
            // 例如 HBMAME 與 Arcade-HBMAME 是不同平台，必須擁有各自的資料庫。
            string safePlatform = Uri.EscapeDataString((platformName ?? string.Empty).Trim());
            string scanType = GetScanType(scannerType);
            if (string.IsNullOrWhiteSpace(safePlatform) || string.IsNullOrWhiteSpace(scanType))
                throw new ArgumentException("PlatformName 與 ScanType 不可為空。");
            return $"{safePlatform}_{scanType}_db.json";
        }

        public static string GetDatabasePath(string platformName, string scannerType)
        {
            return Path.Combine(PlatformsDirectory, GetDatabaseFileName(platformName, scannerType));
        }

        public static bool IsDatabaseScanner(string scannerType)
        {
            string value = (scannerType ?? string.Empty).Trim();
            return !string.IsNullOrWhiteSpace(value) &&
                   !value.Equals("General", StringComparison.OrdinalIgnoreCase) &&
                   !value.Equals("Softlist", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 將舊版 dats/mame_db.json 安全遷移至 Arcade_mame_db.json。
        /// 新舊檔同時存在時不覆蓋任何一方。
        /// </summary>
        public static void MigrateLegacyMameDatabase()
        {
            Directory.CreateDirectory(PlatformsDirectory);
            string dataDirectory = AppDataPathManager.DataDirectory;
            string legacyDefault = Path.Combine(dataDirectory, "mame_db.json");
            if (File.Exists(legacyDefault))
                MigrateLegacyFile(legacyDefault, "Arcade");

            // 舊版其他 MAME 平台使用 mame_db_{PlatformName}.json。
            foreach (string legacyPath in Directory.GetFiles(dataDirectory, "mame_db_*.json", SearchOption.TopDirectoryOnly))
            {
                string encodedName = Path.GetFileNameWithoutExtension(legacyPath).Substring("mame_db_".Length);
                string platformName;
                try { platformName = Uri.UnescapeDataString(encodedName); }
                catch { platformName = encodedName; }
                if (!string.IsNullOrWhiteSpace(platformName))
                    MigrateLegacyFile(legacyPath, platformName);
            }
        }

        private static void MigrateLegacyFile(string legacyPath, string platformName)
        {
            string targetPath = GetDatabasePath(platformName, "MAME");
            if (File.Exists(targetPath))
            {
                Trace.WriteLine($"[PlatformDatabase] Legacy migration skipped; both files exist. Legacy={legacyPath}; Target={targetPath}");
                return;
            }

            string tempPath = targetPath + ".migration.tmp";
            try
            {
                string json = File.ReadAllText(legacyPath);
                MameDbRoot? root = JsonSerializer.Deserialize<MameDbRoot>(json);
                if (root == null)
                    throw new InvalidDataException("舊 MAME 資料庫內容無法解析。");

                root.PlatformName = platformName;
                File.WriteAllText(tempPath, JsonSerializer.Serialize(root, new JsonSerializerOptions { WriteIndented = true }));
                using (JsonDocument.Parse(File.ReadAllText(tempPath))) { }
                File.Move(tempPath, targetPath);
                File.Delete(legacyPath);
                Trace.WriteLine($"[PlatformDatabase] Legacy migration completed. From={legacyPath}; To={targetPath}");
            }
            catch (Exception ex)
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
                Trace.WriteLine($"[PlatformDatabase] Legacy migration failed; original retained. Error={ex}");
            }
        }

        public static void RenamePlatformDatabase(string oldPlatformName, string newPlatformName, string scannerType)
        {
            string oldPath = GetDatabasePath(oldPlatformName, scannerType);
            if (!File.Exists(oldPath) || string.Equals(oldPlatformName, newPlatformName, StringComparison.OrdinalIgnoreCase))
                return;

            string newPath = GetDatabasePath(newPlatformName, scannerType);
            if (File.Exists(newPath))
                throw new IOException($"目標平台資料庫已存在，為避免覆蓋而取消改名：{newPath}");

            byte[] bytes = File.ReadAllBytes(oldPath);
            if (GetScanType(scannerType) == "mame")
            {
                MameDbRoot? root = JsonSerializer.Deserialize<MameDbRoot>(bytes);
                if (root == null) throw new InvalidDataException("原 MAME 資料庫無法解析，無法隨平台改名。");
                root.PlatformName = newPlatformName;
                bytes = JsonSerializer.SerializeToUtf8Bytes(root, new JsonSerializerOptions { WriteIndented = true });
            }
            else if (GetScanType(scannerType) == "raine")
            {
                RaineDbRoot? root = JsonSerializer.Deserialize<RaineDbRoot>(bytes);
                if (root == null) throw new InvalidDataException("原 Raine 資料庫無法解析，無法隨平台改名。");
                root.PlatformName = newPlatformName;
                bytes = JsonSerializer.SerializeToUtf8Bytes(root, new JsonSerializerOptions { WriteIndented = true });
            }
            else if (GetScanType(scannerType) == "fbneo")
            {
                FBNeoDbRoot? root = JsonSerializer.Deserialize<FBNeoDbRoot>(bytes);
                if (root == null) throw new InvalidDataException("原 FBNeo 資料庫無法解析，無法隨平台改名。");
                root.PlatformName = newPlatformName;
                bytes = JsonSerializer.SerializeToUtf8Bytes(root, new JsonSerializerOptions { WriteIndented = true });
            }

            string tempPath = newPath + ".rename.tmp";
            File.WriteAllBytes(tempPath, bytes);
            using (JsonDocument.Parse(File.ReadAllBytes(tempPath))) { }
            File.Move(tempPath, newPath);
            File.Delete(oldPath);
        }

        public static void WritePlatformDatabase(string platformName, string scannerType, byte[] data)
        {
            Directory.CreateDirectory(PlatformsDirectory);
            string path = GetDatabasePath(platformName, scannerType);
            string temp = path + ".tmp";
            File.WriteAllBytes(temp, data);
            using (JsonDocument.Parse(File.ReadAllBytes(temp))) { }
            File.Move(temp, path, overwrite: true);
        }

        public static void DeletePlatformDatabase(string platformName, string scannerType)
        {
            string path = GetDatabasePath(platformName, scannerType);
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
