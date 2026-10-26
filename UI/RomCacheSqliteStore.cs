using Microsoft.Data.Sqlite;
using System;
using System.IO;
using System.Text;
using System.Text.Json;

namespace QuickPlayCSharp.Data;

/// <summary>
/// ROM 快取 SQLite 過渡儲存層。
/// 每筆 ROM 保留完整 JSON payload，避免轉換時遺漏 GameRom 新增欄位；
/// 寫入採單一交易，讀取結果仍交給既有 GameRom JSON 反序列化流程。
/// </summary>
internal static class RomCacheSqliteStore
{
    private const int SchemaVersion = 1;

    private static string ConnectionString(string path, bool readOnly = false)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = false
        };
        return builder.ToString();
    }

    public static bool IsValidDatabase(string path)
    {
        if (!File.Exists(path) || new FileInfo(path).Length < 100)
            return false;

        try
        {
            using var connection = new SqliteConnection(ConnectionString(path, readOnly: true));
            connection.Open();
            using (var integrity = connection.CreateCommand())
            {
                integrity.CommandText = "PRAGMA integrity_check;";
                if (!string.Equals(Convert.ToString(integrity.ExecuteScalar()), "ok", StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            using (var schema = connection.CreateCommand())
            {
                schema.CommandText = "SELECT Value FROM DatabaseInfo WHERE Key='SchemaVersion' LIMIT 1;";
                if (!int.TryParse(Convert.ToString(schema.ExecuteScalar()), out int version) || version != SchemaVersion)
                    return false;
            }
            long actualCount;
            using (var count = connection.CreateCommand())
            {
                count.CommandText = "SELECT COUNT(*) FROM RomCache;";
                actualCount = Convert.ToInt64(count.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
            }
            using (var metadataCount = connection.CreateCommand())
            {
                metadataCount.CommandText = "SELECT Value FROM DatabaseInfo WHERE Key='RomCount' LIMIT 1;";
                if (!long.TryParse(Convert.ToString(metadataCount.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture), out long recordedCount) || recordedCount != actualCount)
                    return false;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static int ImportJsonFile(string jsonPath, string sqlitePath)
    {
        string json = File.ReadAllText(jsonPath, Encoding.UTF8);
        return ReplaceFromJsonArray(sqlitePath, json);
    }

    public static int ReplaceFromJsonArray(string sqlitePath, string jsonArray)
    {
        using var document = JsonDocument.Parse(jsonArray);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("ROM 快取來源必須是 JSON Array。");

        string? directory = Path.GetDirectoryName(sqlitePath);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);

        using var connection = new SqliteConnection(ConnectionString(sqlitePath));
        connection.Open();
        using (var pragmas = connection.CreateCommand())
        {
            pragmas.CommandText = "PRAGMA journal_mode=DELETE; PRAGMA synchronous=FULL; PRAGMA temp_store=MEMORY;";
            pragmas.ExecuteNonQuery();
        }
        using (var schema = connection.CreateCommand())
        {
            schema.CommandText = @"
CREATE TABLE IF NOT EXISTS DatabaseInfo (Key TEXT PRIMARY KEY NOT NULL, Value TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS RomCache (RowId INTEGER PRIMARY KEY AUTOINCREMENT, SortOrder INTEGER NOT NULL, RomJson TEXT NOT NULL);
CREATE INDEX IF NOT EXISTS IX_RomCache_SortOrder ON RomCache(SortOrder);
";
            schema.ExecuteNonQuery();
        }

        using var transaction = connection.BeginTransaction();
        using (var clear = connection.CreateCommand())
        {
            clear.Transaction = transaction;
            clear.CommandText = "DELETE FROM RomCache; DELETE FROM DatabaseInfo;";
            clear.ExecuteNonQuery();
        }

        using (var insert = connection.CreateCommand())
        {
            insert.Transaction = transaction;
            insert.CommandText = "INSERT INTO RomCache (SortOrder, RomJson) VALUES ($order, $json);";
            var orderParam = insert.Parameters.Add("$order", SqliteType.Integer);
            var jsonParam = insert.Parameters.Add("$json", SqliteType.Text);
            int index = 0;
            foreach (JsonElement item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException($"ROM 快取第 {index + 1} 筆不是 JSON Object。");
                orderParam.Value = index++;
                jsonParam.Value = item.GetRawText();
                insert.ExecuteNonQuery();
            }

            using var info = connection.CreateCommand();
            info.Transaction = transaction;
            info.CommandText = "INSERT INTO DatabaseInfo (Key, Value) VALUES ('SchemaVersion', $version), ('RomCount', $count), ('UpdatedUtc', $updated);";
            info.Parameters.AddWithValue("$version", SchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
            info.Parameters.AddWithValue("$count", index.ToString(System.Globalization.CultureInfo.InvariantCulture));
            info.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
            info.ExecuteNonQuery();
            transaction.Commit();
            return index;
        }
    }

    public static string ReadJsonArray(string sqlitePath)
    {
        using var connection = new SqliteConnection(ConnectionString(sqlitePath, readOnly: true));
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT RomJson FROM RomCache ORDER BY SortOrder, RowId;";
        using var reader = command.ExecuteReader();
        var sb = new StringBuilder("[");
        bool first = true;
        while (reader.Read())
        {
            if (!first) sb.Append(',');
            sb.Append(reader.GetString(0));
            first = false;
        }
        sb.Append(']');
        return sb.ToString();
    }
}
