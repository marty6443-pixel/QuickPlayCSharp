using Microsoft.Data.Sqlite;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using QuickPlayCSharp.Models;

namespace QuickPlayCSharp.Data;

/// <summary>
/// ROM 快取 SQLite 唯一儲存層。
/// 正式資料庫以 GameRom 與 F_* 多欄位為唯一資料來源，不再維護 RomJson 相容 payload。
/// 寫入採單一交易，讀取直接由多欄位重建 GameRom。
/// </summary>
internal static class RomCacheSqliteStore
{
    private const int SchemaVersion = 2;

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
                if (!int.TryParse(Convert.ToString(schema.ExecuteScalar()), out int version) || version < 1 || version > SchemaVersion)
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

    /// <summary>
    /// 將舊 SQLite 資料庫無損搬遷至新檔名。先寫入同目錄暫存檔，驗證完整性、筆數及逐列內容後，
    /// 再以原子移動建立正式目標檔。來源檔完全不修改，由呼叫端在切換成功後決定是否清理。
    /// </summary>
    public static int MigrateDatabaseFile(string sourcePath, string destinationPath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath)) throw new ArgumentException("來源路徑不可為空。", nameof(sourcePath));
        if (string.IsNullOrWhiteSpace(destinationPath)) throw new ArgumentException("目標路徑不可為空。", nameof(destinationPath));
        if (!IsValidDatabase(sourcePath)) throw new InvalidDataException("舊 SQLite 資料庫驗證失敗，拒絕轉換。");
        if (File.Exists(destinationPath)) throw new IOException("新 SQLite 資料庫檔案已存在；為避免覆蓋資料，轉換已停止。");

        EnsureParentDirectory(destinationPath);
        string tempPath = destinationPath + ".migrating.tmp";
        try
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
            using (var source = new SqliteConnection(ConnectionString(sourcePath, readOnly: true)))
            using (var destination = new SqliteConnection(ConnectionString(tempPath)))
            {
                source.Open();
                destination.Open();
                using (var pragmas = destination.CreateCommand())
                {
                    pragmas.CommandText = "PRAGMA journal_mode=DELETE; PRAGMA synchronous=FULL; PRAGMA temp_store=MEMORY;";
                    pragmas.ExecuteNonQuery();
                }
                EnsureCoreTables(destination);
                var sourceFields = new List<(long RowId, long SortOrder, Dictionary<string, string?> Fields)>();
                using (var read = source.CreateCommand())
                {
                    var mapped = GetMappedFieldColumns(source);
                    if (mapped.Count == 0 && GetRowCount(sourcePath) > 0)
                        throw new InvalidDataException("來源資料庫沒有可供轉換的 F_* 欄位；不再支援從 RomJson 舊結構升級。");

                    string columns = string.Join(", ", new[] { "RowId", "SortOrder" }.Concat(mapped.Select(x => QuoteIdentifier(x.ColumnName))));
                    read.CommandText = $"SELECT {columns} FROM RomCache ORDER BY SortOrder, RowId;";
                    using var reader = read.ExecuteReader();
                    while (reader.Read())
                    {
                        var fields = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                        for (int i = 0; i < mapped.Count; i++)
                            fields[mapped[i].PropertyName] = reader.IsDBNull(i + 2) ? null : Convert.ToString(reader.GetValue(i + 2), CultureInfo.InvariantCulture);
                        sourceFields.Add((reader.GetInt64(0), reader.GetInt64(1), fields));
                    }
                }

                using var transaction = destination.BeginTransaction();
                using (var clear = destination.CreateCommand())
                {
                    clear.Transaction = transaction;
                    clear.CommandText = "DELETE FROM RomCache; DELETE FROM DatabaseInfo;";
                    clear.ExecuteNonQuery();
                }
                int copied = 0;
                foreach (var row in sourceFields)
                {
                    using var insert = destination.CreateCommand();
                    insert.Transaction = transaction;
                    insert.CommandText = "INSERT INTO RomCache (RowId, SortOrder) VALUES ($id, $order);";
                    insert.Parameters.AddWithValue("$id", row.RowId);
                    insert.Parameters.AddWithValue("$order", row.SortOrder);
                    insert.ExecuteNonQuery();
                    SyncRomColumnsFromFields(destination, transaction, row.RowId, row.Fields);
                    copied++;
                }

                using (var metadataRead = source.CreateCommand())
                {
                    metadataRead.CommandText = "SELECT Key, Value FROM DatabaseInfo WHERE Key NOT IN ('SchemaVersion','RomCount','UpdatedUtc');";
                    using var metadataReader = metadataRead.ExecuteReader();
                    using var metadataInsert = destination.CreateCommand();
                    metadataInsert.Transaction = transaction;
                    metadataInsert.CommandText = "INSERT OR REPLACE INTO DatabaseInfo (Key, Value) VALUES ($key, $value);";
                    var key = metadataInsert.Parameters.Add("$key", SqliteType.Text);
                    var value = metadataInsert.Parameters.Add("$value", SqliteType.Text);
                    while (metadataReader.Read())
                    {
                        key.Value = metadataReader.GetString(0);
                        value.Value = metadataReader.GetString(1);
                        metadataInsert.ExecuteNonQuery();
                    }
                }
                using (var info = destination.CreateCommand())
                {
                    info.Transaction = transaction;
                    info.CommandText = @"INSERT OR REPLACE INTO DatabaseInfo (Key, Value) VALUES
('SchemaVersion', $version), ('RomCount', $count), ('UpdatedUtc', $updated);";
                    info.Parameters.AddWithValue("$version", SchemaVersion.ToString(CultureInfo.InvariantCulture));
                    info.Parameters.AddWithValue("$count", copied.ToString(CultureInfo.InvariantCulture));
                    info.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                    info.ExecuteNonQuery();
                }
                transaction.Commit();
            }

            if (!IsValidDatabase(tempPath)) throw new InvalidDataException("新 SQLite 暫存資料庫完整性驗證失敗。");
            if (GetRowCount(sourcePath) != GetRowCount(tempPath) || !AreRowsIdentical(sourcePath, tempPath))
                throw new InvalidDataException("新舊 SQLite 資料列比對不一致，拒絕切換資料來源。");
            File.Move(tempPath, destinationPath);
            if (!IsValidDatabase(destinationPath))
                throw new InvalidDataException("新 SQLite 正式檔驗證失敗；舊資料庫仍保留。");
            return checked((int)GetRowCount(destinationPath));
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            throw;
        }
    }

    private sealed class MappedFieldColumn
    {
        public string ColumnName { get; init; } = string.Empty;
        public string PropertyName { get; init; } = string.Empty;
    }

    private static List<MappedFieldColumn> GetMappedFieldColumns(SqliteConnection connection)
    {
        var result = new List<MappedFieldColumn>();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA table_info(RomCache);";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            string name = reader.GetString(1);
            if (name.StartsWith("F_", StringComparison.OrdinalIgnoreCase))
                result.Add(new MappedFieldColumn { ColumnName = name, PropertyName = name.Substring(2) });
        }
        return result;
    }

    private static long GetRowCount(string path)
    {
        using var connection = new SqliteConnection(ConnectionString(path, readOnly: true));
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM RomCache;";
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static bool AreRowsIdentical(string sourcePath, string destinationPath)
    {
        using var source = new SqliteConnection(ConnectionString(sourcePath, readOnly: true));
        using var destination = new SqliteConnection(ConnectionString(destinationPath, readOnly: true));
        source.Open(); destination.Open();
        var sourceRows = new List<(long RowId, long SortOrder, Dictionary<string, string?> Fields)>();
        using (var read = source.CreateCommand())
        {
            var mapped = GetMappedFieldColumns(source);
            if (mapped.Count == 0 && GetRowCount(sourcePath) > 0)
                return false;

            string columns = string.Join(", ", new[] { "RowId", "SortOrder" }.Concat(mapped.Select(x => QuoteIdentifier(x.ColumnName))));
            read.CommandText = $"SELECT {columns} FROM RomCache ORDER BY SortOrder, RowId;";
            using var reader = read.ExecuteReader();
            while (reader.Read())
            {
                var fields = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < mapped.Count; i++)
                    fields[mapped[i].PropertyName] = reader.IsDBNull(i + 2) ? null : Convert.ToString(reader.GetValue(i + 2), CultureInfo.InvariantCulture);
                sourceRows.Add((reader.GetInt64(0), reader.GetInt64(1), fields));
            }
        }

        var destinationColumns = GetMappedFieldColumns(destination);
        var destinationColumnMap = destinationColumns.ToDictionary(c => c.PropertyName, c => c.ColumnName, StringComparer.OrdinalIgnoreCase);
        using var readDestination = destination.CreateCommand();
        readDestination.CommandText = "SELECT RowId, SortOrder FROM RomCache ORDER BY SortOrder, RowId;";
        using var destinationReader = readDestination.ExecuteReader();
        foreach (var sourceRow in sourceRows)
        {
            if (!destinationReader.Read()) return false;
            if (destinationReader.GetInt64(0) != sourceRow.RowId || destinationReader.GetInt64(1) != sourceRow.SortOrder) return false;
            foreach (var field in sourceRow.Fields)
            {
                if (!destinationColumnMap.TryGetValue(field.Key, out string? columnName))
                {
                    if (field.Value != null) return false;
                    continue;
                }
                using var compare = destination.CreateCommand();
                compare.CommandText = $"SELECT {QuoteIdentifier(columnName)} FROM RomCache WHERE RowId = $id;";
                compare.Parameters.AddWithValue("$id", sourceRow.RowId);
                object? raw = compare.ExecuteScalar();
                string? actual = raw == null || raw == DBNull.Value ? null : Convert.ToString(raw, CultureInfo.InvariantCulture);
                if (!string.Equals(actual, field.Value, StringComparison.Ordinal)) return false;
            }
        }
        return !destinationReader.Read();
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

        EnsureParentDirectory(sqlitePath);
        using var connection = new SqliteConnection(ConnectionString(sqlitePath));
        connection.Open();
        using (var pragmas = connection.CreateCommand())
        {
            pragmas.CommandText = "PRAGMA journal_mode=DELETE; PRAGMA synchronous=FULL; PRAGMA temp_store=MEMORY;";
            pragmas.ExecuteNonQuery();
        }
        EnsureCoreTables(connection);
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
            insert.CommandText = "INSERT INTO RomCache (SortOrder) VALUES ($order);";
            var orderParam = insert.Parameters.Add("$order", SqliteType.Integer);
            int index = 0;
            foreach (JsonElement item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException($"ROM 快取第 {index + 1} 筆不是 JSON Object。");
                string json = item.GetRawText();
                orderParam.Value = index++;
                insert.ExecuteNonQuery();
                using var rowIdCommand = connection.CreateCommand();
                rowIdCommand.Transaction = transaction;
                rowIdCommand.CommandText = "SELECT last_insert_rowid();";
                long rowId = Convert.ToInt64(rowIdCommand.ExecuteScalar(), CultureInfo.InvariantCulture);
                SyncRomColumns(connection, transaction, rowId, json);
            }

            using var info = connection.CreateCommand();
            info.Transaction = transaction;
            info.CommandText = "INSERT INTO DatabaseInfo (Key, Value) VALUES ('SchemaVersion', $version), ('RomCount', $count), ('UpdatedUtc', $updated);";
            info.Parameters.AddWithValue("$version", SchemaVersion.ToString(CultureInfo.InvariantCulture));
            info.Parameters.AddWithValue("$count", index.ToString(CultureInfo.InvariantCulture));
            info.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            info.ExecuteNonQuery();
            transaction.Commit();
            return index;
        }
    }

    /// <summary>直接依 SQLite RowId 刪除單筆 ROM，不掃描或序列化其他資料列。</summary>
    public static bool DeleteItem(string sqlitePath, long rowId)
    {
        if (rowId <= 0) throw new ArgumentOutOfRangeException(nameof(rowId));
        using var connection = new SqliteConnection(ConnectionString(sqlitePath));
        connection.Open();
        EnsureCoreTables(connection);
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM RomCache WHERE RowId = $rowId;";
        command.Parameters.AddWithValue("$rowId", rowId);
        int affected = command.ExecuteNonQuery();
        if (affected > 0) UpdateMetadataAfterRowMutation(connection, transaction);
        transaction.Commit();
        return affected > 0;
    }

    /// <summary>
    /// 在單一 SQLite Transaction 中執行明確的新增、更新、刪除清單。
    /// Update/Delete 必須提供既有 RowId；Insert 的 RowId 會由 SQLite 配發。
    /// </summary>
    public static int ApplyBatch(string sqlitePath, IReadOnlyList<RomCacheBatchInsert>? inserts,
        IReadOnlyList<RomCacheBatchUpdate>? updates, IReadOnlyList<long>? deleteRowIds)
    {
        EnsureParentDirectory(sqlitePath);
        inserts ??= Array.Empty<RomCacheBatchInsert>();
        updates ??= Array.Empty<RomCacheBatchUpdate>();
        deleteRowIds ??= Array.Empty<long>();
        foreach (var item in inserts)
        {
            if (item.Rom == null) throw new ArgumentNullException(nameof(inserts), "批次新增項目必須提供 GameRom。");
        }
        foreach (var item in updates)
        {
            if (item.RowId <= 0) throw new ArgumentOutOfRangeException(nameof(updates), "更新項目必須有有效 RowId。");
            if (item.Rom == null) throw new ArgumentNullException(nameof(updates), "批次更新項目必須提供 GameRom。");
        }
        if (deleteRowIds.Any(id => id <= 0)) throw new ArgumentOutOfRangeException(nameof(deleteRowIds));

        using var connection = new SqliteConnection(ConnectionString(sqlitePath));
        connection.Open();
        EnsureCoreTables(connection);
        using var transaction = connection.BeginTransaction();
        int changed = 0;
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "DELETE FROM RomCache WHERE RowId = $rowId;";
            var id = command.Parameters.Add("$rowId", SqliteType.Integer);
            foreach (long rowId in deleteRowIds) { id.Value = rowId; changed += command.ExecuteNonQuery(); }
        }
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "UPDATE RomCache SET SortOrder = $order WHERE RowId = $rowId;";
            var order = command.Parameters.Add("$order", SqliteType.Integer);
            var id = command.Parameters.Add("$rowId", SqliteType.Integer);
            foreach (var item in updates)
            {
                order.Value = item.SortOrder;
                id.Value = item.RowId;
                int affected = command.ExecuteNonQuery();
                changed += affected;
                if (affected > 0)
                    SyncRomColumnsFromFields(connection, transaction, item.RowId, BuildObjectFields(item.Rom));
            }
        }
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO RomCache (SortOrder) VALUES ($order);";
            var order = command.Parameters.Add("$order", SqliteType.Integer);
            foreach (var item in inserts)
            {
                order.Value = item.SortOrder;
                command.ExecuteNonQuery();
                changed++;
                using var rowIdCommand = connection.CreateCommand();
                rowIdCommand.Transaction = transaction;
                rowIdCommand.CommandText = "SELECT last_insert_rowid();";
                long insertedRowId = Convert.ToInt64(rowIdCommand.ExecuteScalar(), CultureInfo.InvariantCulture);
                SyncRomColumnsFromFields(connection, transaction, insertedRowId, BuildObjectFields(item.Rom));
            }
        }
        if (changed > 0) UpdateMetadataAfterRowMutation(connection, transaction);
        transaction.Commit();
        return changed;
    }
    public sealed class RomCacheBatchInsert
    {
        public int SortOrder { get; init; }
        public GameRom Rom { get; init; } = null!;
    }

    public sealed class RomCacheBatchUpdate
    {
        public long RowId { get; init; }
        public int SortOrder { get; init; }
        public GameRom Rom { get; init; } = null!;
    }

    private static readonly JsonSerializerOptions RomPropertySerializationOptions = new()
    {
        WriteIndented = false
    };

    private static void EnsureParentDirectory(string sqlitePath)
    {
        if (string.IsNullOrWhiteSpace(sqlitePath)) throw new ArgumentException("SQLite 路徑不可為空。", nameof(sqlitePath));
        string? directory = Path.GetDirectoryName(sqlitePath);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
    }

    private static bool HasColumn(SqliteConnection connection, string tableName, string columnName)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({QuoteIdentifier(tableName)});";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static void EnsureCoreTables(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = @"CREATE TABLE IF NOT EXISTS DatabaseInfo (Key TEXT PRIMARY KEY NOT NULL, Value TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS RomCache (RowId INTEGER PRIMARY KEY AUTOINCREMENT, SortOrder INTEGER NOT NULL);
CREATE INDEX IF NOT EXISTS IX_RomCache_SortOrder ON RomCache(SortOrder);";
        command.ExecuteNonQuery();
    }

    // Schema v2 stores every top-level GameRom property in its own F_* SQLite column.
    // ROM 欄位一律保存於 F_* 多欄位；不再處理舊版單一 JSON 欄位。
    private static void SyncRomColumns(SqliteConnection connection, SqliteTransaction transaction, long rowId, string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("ROM 快取資料必須是 JSON Object。");
        SyncRomColumnsFromFields(connection, transaction, rowId, JsonElementToFields(document.RootElement));
    }

    /// <summary>
    /// 原生多欄位寫入：直接從已轉換的屬性字典更新 F_* 欄位。
    /// </summary>
    private static void SyncRomColumnsFromFields(SqliteConnection connection, SqliteTransaction transaction,
        long rowId, IReadOnlyDictionary<string, string?> fields)
    {
        foreach (string propertyName in fields.Keys)
        {
            string column = GetSafeColumnName(propertyName);
            using var check = connection.CreateCommand();
            check.Transaction = transaction;
            check.CommandText = "SELECT 1 FROM pragma_table_info('RomCache') WHERE name = $name LIMIT 1;";
            check.Parameters.AddWithValue("$name", column);
            if (check.ExecuteScalar() == null)
            {
                using var alter = connection.CreateCommand();
                alter.Transaction = transaction;
                alter.CommandText = $"ALTER TABLE RomCache ADD COLUMN {QuoteIdentifier(column)} TEXT NULL;";
                alter.ExecuteNonQuery();
            }
        }

        var existingColumns = new List<string>();
        using (var info = connection.CreateCommand())
        {
            info.Transaction = transaction;
            info.CommandText = "PRAGMA table_info(RomCache);";
            using var reader = info.ExecuteReader();
            while (reader.Read())
            {
                string column = reader.GetString(1);
                if (column.StartsWith("F_", StringComparison.OrdinalIgnoreCase)) existingColumns.Add(column);
            }
        }

        var assignments = new List<string>();
        var parameters = new List<(string Name, object Value)>();
        foreach (string column in existingColumns)
        {
            string propertyName = column.Substring(2);
            string parameterName = "$f" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            assignments.Add($"{QuoteIdentifier(column)} = {parameterName}");
            object value = fields.TryGetValue(propertyName, out string? fieldValue) && fieldValue != null
                ? fieldValue : DBNull.Value;
            parameters.Add((parameterName, value));
        }

        if (assignments.Count == 0) return;
        using var update = connection.CreateCommand();
        update.Transaction = transaction;
        update.CommandText = "UPDATE RomCache SET " + string.Join(", ", assignments) + " WHERE RowId = $rowId;";
        update.Parameters.AddWithValue("$rowId", rowId);
        foreach (var parameter in parameters) update.Parameters.AddWithValue(parameter.Name, parameter.Value);
        update.ExecuteNonQuery();
    }

    private static Dictionary<string, string?> BuildObjectFields(GameRom item)
    {
        if (item == null) throw new InvalidDataException("ROM 快取集合包含 null 項目。");
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (PropertyInfo property in typeof(GameRom).GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (!property.CanRead || property.GetIndexParameters().Length != 0) continue;
            if (property.GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>() != null) continue;
            object? value = property.GetValue(item);
            JsonElement element = JsonSerializer.SerializeToElement(value, property.PropertyType, RomPropertySerializationOptions);
            result[property.Name] = JsonValueToColumnText(element);
        }
        return result;
    }

    private static Dictionary<string, string?> JsonElementToFields(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) throw new InvalidDataException("ROM 快取資料必須是 JSON Object。");
        var fields = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonProperty property in item.EnumerateObject()) fields[property.Name] = JsonValueToColumnText(property.Value);
        return fields;
    }

    private static string GetSafeColumnName(string propertyName)
    {
        // Prefix all JSON properties to avoid collisions with SQLite's internal columns and keywords.
        return "F_" + propertyName;
    }

    private static string QuoteIdentifier(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";

    private static void UpdateMetadataAfterRowMutation(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = @"INSERT INTO DatabaseInfo (Key, Value) VALUES ('SchemaVersion', $version)
ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
INSERT INTO DatabaseInfo (Key, Value) VALUES ('RomCount', (SELECT COUNT(*) FROM RomCache))
ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
INSERT INTO DatabaseInfo (Key, Value) VALUES ('UpdatedUtc', $updated)
ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;";
        command.Parameters.AddWithValue("$version", SchemaVersion.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
        EnsureCommonRomIndexes(connection, transaction);
    }

    /// <summary>
    /// 為常用查詢欄位建立可選索引。欄位是由 GameRom JSON 屬性動態建立，
    /// 因此只對實際存在的 F_* 欄位建立索引；舊資料庫或欄位尚未產生時不會失敗。
    /// </summary>
    private static void EnsureCommonRomIndexes(SqliteConnection connection, SqliteTransaction transaction)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var info = connection.CreateCommand())
        {
            info.Transaction = transaction;
            info.CommandText = "PRAGMA table_info(RomCache);";
            using var reader = info.ExecuteReader();
            while (reader.Read()) columns.Add(reader.GetString(1));
        }

        var indexes = new (string Name, string Column)[]
        {
            ("IX_RomCache_F_Platform", "F_Platform"),
            ("IX_RomCache_F_RomFileName", "F_RomFileName"),
            ("IX_RomCache_F_RomPath", "F_RomPath"),
            ("IX_RomCache_F_MameName", "F_MameName"),
            ("IX_RomCache_F_IsSoftlist", "F_IsSoftlist")
        };
        foreach (var index in indexes)
        {
            if (!columns.Contains(index.Column)) continue;
            using var create = connection.CreateCommand();
            create.Transaction = transaction;
            create.CommandText = $"CREATE INDEX IF NOT EXISTS {QuoteIdentifier(index.Name)} ON RomCache ({QuoteIdentifier(index.Column)});";
            create.ExecuteNonQuery();
        }
    }

    private sealed class DesiredRomRecord
    {
        public Dictionary<string, string?> Fields { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>以 GameRom 集合同步。欄位比對與 F_* 寫入直接使用物件屬性，不維護 RomJson 相容 payload。</summary>
    public static int SyncFromItems(string sqlitePath, IReadOnlyList<GameRom> items)
    {
        if (items == null) throw new ArgumentNullException(nameof(items));
        IEnumerable<DesiredRomRecord> BuildRecords()
        {
            foreach (GameRom item in items)
            {
                if (item == null) throw new InvalidDataException("ROM 快取集合包含 null 項目。");
                yield return new DesiredRomRecord
                {
                    Fields = BuildObjectFields(item)
                };
            }
        }
        return SyncFromRecords(sqlitePath, BuildRecords());
    }

    private static int SyncFromRecords(string sqlitePath, IEnumerable<DesiredRomRecord> romItems)
    {
        var syncTimer = Stopwatch.StartNew();
        int deleteCount = 0;
        int updateCount = 0;
        int insertCount = 0;
        string? directory = Path.GetDirectoryName(sqlitePath);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);

        using var connection = new SqliteConnection(ConnectionString(sqlitePath));
        connection.Open();
        using (var pragmas = connection.CreateCommand())
        {
            pragmas.CommandText = "PRAGMA synchronous=FULL; PRAGMA temp_store=MEMORY;";
            pragmas.ExecuteNonQuery();
        }
        using (var schema = connection.CreateCommand())
        {
            schema.CommandText = @"
CREATE TABLE IF NOT EXISTS DatabaseInfo (Key TEXT PRIMARY KEY NOT NULL, Value TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS RomCache (RowId INTEGER PRIMARY KEY AUTOINCREMENT, SortOrder INTEGER NOT NULL);
CREATE INDEX IF NOT EXISTS IX_RomCache_SortOrder ON RomCache(SortOrder);";
            schema.ExecuteNonQuery();
        }
        var desiredBuildTimer = Stopwatch.StartNew();
        var desired = new List<(string Key, int SortOrder, Dictionary<string, string?> Fields)>();
        var desiredOccurrences = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var desiredBaseKeyCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int desiredMissingFileNameCount = 0;
        int desiredFallbackKeyCount = 0;
        int sortOrder = 0;
        foreach (DesiredRomRecord record in romItems)
        {
            Dictionary<string, string?> fields = new(record.Fields, StringComparer.OrdinalIgnoreCase);
            string baseKey = BuildIdentityKey(fields);
            desiredOccurrences.TryGetValue(baseKey, out int occurrence);
            desiredOccurrences[baseKey] = occurrence + 1;
            desiredBaseKeyCounts.TryGetValue(baseKey, out int baseKeyCount);
            desiredBaseKeyCounts[baseKey] = baseKeyCount + 1;
            if (string.IsNullOrWhiteSpace(GetField(fields, "RomFileName"))) desiredMissingFileNameCount++;
            if (baseKey.StartsWith("FALLBACK\u001F", StringComparison.OrdinalIgnoreCase)) desiredFallbackKeyCount++;
            desired.Add(($"{baseKey}\u001F#{occurrence}", sortOrder++, fields));
        }
        desiredBuildTimer.Stop();

        var existing = new List<(long RowId, string Key, int SortOrder, Dictionary<string, string?> Fields)>();
        var readTimer = Stopwatch.StartNew();
        var existingBaseKeyCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int existingMissingFileNameCount = 0;
        int existingFallbackKeyCount = 0;
        // 既有快照只從 F_* 欄位讀取。
        var existingFieldColumns = new List<(string PropertyName, string ColumnName)>();
        using (var schema = connection.CreateCommand())
        {
            schema.CommandText = "PRAGMA table_info(RomCache);";
            using var schemaReader = schema.ExecuteReader();
            while (schemaReader.Read())
            {
                string column = schemaReader.GetString(1);
                if (column.StartsWith("F_", StringComparison.OrdinalIgnoreCase))
                    existingFieldColumns.Add((column.Substring(2), column));
            }
        }
        if (existingFieldColumns.Count == 0)
            throw new InvalidDataException("SQLite ROM 快取缺少 F_* 多欄位，無法使用第五階段同步。請先確認資料庫已完成多欄位轉換。 ");

        using (var read = connection.CreateCommand())
        {
            string fieldSelect = string.Join(", ", existingFieldColumns.Select(x => QuoteIdentifier(x.ColumnName)));
            read.CommandText = $"SELECT RowId, SortOrder, {fieldSelect} FROM RomCache ORDER BY SortOrder, RowId;";
            using var reader = read.ExecuteReader();
            var existingOccurrences = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            while (reader.Read())
            {
                long rowId = reader.GetInt64(0);
                int oldOrder = reader.GetInt32(1);
                var fields = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < existingFieldColumns.Count; i++)
                    fields[existingFieldColumns[i].PropertyName] = reader.IsDBNull(i + 2) ? null : Convert.ToString(reader.GetValue(i + 2), CultureInfo.InvariantCulture);
                string baseKey = BuildIdentityKey(fields);
                existingOccurrences.TryGetValue(baseKey, out int occurrence);
                existingOccurrences[baseKey] = occurrence + 1;
                existingBaseKeyCounts.TryGetValue(baseKey, out int baseKeyCount);
                existingBaseKeyCounts[baseKey] = baseKeyCount + 1;
                if (string.IsNullOrWhiteSpace(GetField(fields, "RomFileName"))) existingMissingFileNameCount++;
                if (baseKey.StartsWith("FALLBACK\u001F", StringComparison.OrdinalIgnoreCase)) existingFallbackKeyCount++;
                existing.Add((rowId, $"{baseKey}\u001F#{occurrence}", oldOrder, fields));
            }
        }
        readTimer.Stop();

        var existingByKey = existing.ToDictionary(x => x.Key, StringComparer.OrdinalIgnoreCase);
        var desiredKeys = new HashSet<string>(desired.Select(x => x.Key), StringComparer.OrdinalIgnoreCase);

        // ⭐ 真正無資料變更時直接結束：不建立寫入交易、不更新 DatabaseInfo 的時間戳。
        // 這可避免重複保存相同快取時仍然觸發 SQLite 寫入；呼叫端仍需提供完整快照，
        // 但至少不會因為相同內容而改寫任何資料列或資料庫中繼資料。
        var compareTimer = Stopwatch.StartNew();
        int deleteCandidates = existing.Count(old => !desiredKeys.Contains(old.Key));
        int insertCandidates = desired.Count(item => !existingByKey.ContainsKey(item.Key));
        int updateCandidates = desired.Count(item =>
            existingByKey.TryGetValue(item.Key, out var old) &&
            !AreFieldsEqual(old.Fields, item.Fields));
        int unchangedCandidates = desired.Count - insertCandidates - updateCandidates;

        bool hasRowChanges = deleteCandidates > 0 || insertCandidates > 0 || updateCandidates > 0;
        if (!hasRowChanges && existing.Count == desired.Count)
        {
            return 0;
        }

        int changedCount = 0;
        var sqlWriteTimer = Stopwatch.StartNew();
        var updateDiffSamples = 0;
        using var transaction = connection.BeginTransaction();

        using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM RomCache WHERE RowId = $rowId;";
            var rowParam = delete.Parameters.Add("$rowId", SqliteType.Integer);
            foreach (var old in existing)
            {
                if (desiredKeys.Contains(old.Key)) continue;
                rowParam.Value = old.RowId;
                delete.ExecuteNonQuery();
                changedCount++;
                deleteCount++;
            }
        }

        using (var update = connection.CreateCommand())
        {
            update.Transaction = transaction;
            update.CommandText = "UPDATE RomCache SET SortOrder = $order WHERE RowId = $rowId;";
            var orderParam = update.Parameters.Add("$order", SqliteType.Integer);
            var rowParam = update.Parameters.Add("$rowId", SqliteType.Integer);
            foreach (var item in desired)
            {
                if (!existingByKey.TryGetValue(item.Key, out var old)) continue;
                // 不因清單位置的小幅變動而重寫未變更的 ROM；欄位差異以 F_* 為準。
                if (AreFieldsEqual(old.Fields, item.Fields)) continue;
                if (updateDiffSamples < 20)
                {
                    updateDiffSamples++;
                }
                orderParam.Value = item.SortOrder;
                rowParam.Value = old.RowId;
                update.ExecuteNonQuery();
                SyncRomColumnsFromFields(connection, transaction, old.RowId, item.Fields);
                changedCount++;
                updateCount++;
            }
        }

        using (var insert = connection.CreateCommand())
        {
            insert.Transaction = transaction;
            insert.CommandText = "INSERT INTO RomCache (SortOrder) VALUES ($order);";
            var orderParam = insert.Parameters.Add("$order", SqliteType.Integer);
            foreach (var item in desired)
            {
                if (existingByKey.ContainsKey(item.Key)) continue;
                orderParam.Value = item.SortOrder;
                insert.ExecuteNonQuery();
                using var rowIdCommand = connection.CreateCommand();
                rowIdCommand.Transaction = transaction;
                rowIdCommand.CommandText = "SELECT last_insert_rowid();";
                SyncRomColumnsFromFields(connection, transaction, Convert.ToInt64(rowIdCommand.ExecuteScalar(), CultureInfo.InvariantCulture), item.Fields);
                changedCount++;
                insertCount++;
            }
        }

        EnsureCommonRomIndexes(connection, transaction);
        using (var info = connection.CreateCommand())
        {
            info.Transaction = transaction;
            info.CommandText = @"
INSERT INTO DatabaseInfo (Key, Value) VALUES ('SchemaVersion', $version)
ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
INSERT INTO DatabaseInfo (Key, Value) VALUES ('RomCount', $count)
ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
INSERT INTO DatabaseInfo (Key, Value) VALUES ('UpdatedUtc', $updated)
ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;";
            info.Parameters.AddWithValue("$version", SchemaVersion.ToString(CultureInfo.InvariantCulture));
            info.Parameters.AddWithValue("$count", desired.Count.ToString(CultureInfo.InvariantCulture));
            info.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            info.ExecuteNonQuery();
        }
        sqlWriteTimer.Stop();
        var commitTimer = Stopwatch.StartNew();
        transaction.Commit();
        commitTimer.Stop();
        return changedCount;
    }

    private static string BuildIdentityKey(IReadOnlyDictionary<string, string?> fields)
    {
        string platform = GetField(fields, "Platform");
        string mameName = GetField(fields, "MameName");
        bool isMamePlatform = string.Equals(platform, "Arcade", StringComparison.OrdinalIgnoreCase) ||
            platform.Contains("MAME", StringComparison.OrdinalIgnoreCase);
        bool isSoftlistPlatform = GetFieldBoolean(fields, "IsSoftlist") ||
            platform.EndsWith("-SL", StringComparison.OrdinalIgnoreCase) ||
            platform.Contains("Softlist", StringComparison.OrdinalIgnoreCase);
        string baseKey;
        if ((isMamePlatform || isSoftlistPlatform) && !string.IsNullOrWhiteSpace(mameName))
            baseKey = string.Concat("MAME_NAME\u001F", platform, "\u001F", mameName);
        else
        {
            string romFileName = GetField(fields, "RomFileName");
            string romPath = GetField(fields, "RomPath");
            baseKey = !string.IsNullOrWhiteSpace(romFileName)
                ? string.Concat("FILE\u001F", platform, "\u001F", romFileName, "\u001F", romPath)
                : string.Concat("FALLBACK\u001F", platform, "\u001F", romPath, "\u001F", GetField(fields, "RomName"));
        }
        string role = GetFieldBoolean(fields, "IsGroupParent") ? "GROUP_PARENT" :
            GetFieldBoolean(fields, "IsGroupChild") ? "GROUP_CHILD" : "NORMAL";
        return string.Concat(baseKey, "\u001FROLE\u001F", role);
    }

    private static string GetField(IReadOnlyDictionary<string, string?> fields, string name) =>
        fields.TryGetValue(name, out string? value) ? value ?? string.Empty : string.Empty;

    private static bool GetFieldBoolean(IReadOnlyDictionary<string, string?> fields, string name) =>
        bool.TryParse(GetField(fields, name), out bool value) && value;
    private static bool AreFieldsEqual(IReadOnlyDictionary<string, string?> existingFields,
        IReadOnlyDictionary<string, string?> desiredFields)
    {
        foreach (var field in desiredFields)
        {
            existingFields.TryGetValue(field.Key, out string? existingValue);
            if (!string.Equals(existingValue, field.Value, StringComparison.Ordinal)) return false;
        }
        foreach (var field in existingFields)
        {
            if (desiredFields.ContainsKey(field.Key)) continue;
            if (field.Value != null) return false;
        }
        return true;
    }

    private static string? JsonValueToColumnText(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.String => value.GetString(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Object or JsonValueKind.Array => value.GetRawText(),
        _ => value.GetRawText()
    };

    /// <summary>SQLite 資料列身分資訊；只供建立記憶體物件到 RowId 的安全對照。</summary>
    public sealed class RomCacheRowIdentity
    {
        public long RowId { get; init; }
        public int SortOrder { get; init; }
        public string IdentityKey { get; init; } = string.Empty;
    }

    /// <summary>
    /// 讀取資料列識別鍵而不反序列化整份 GameRom。
    /// IdentityKey 含 occurrence 序號，與完整同步的 occurrence 配對規則一致。
    /// </summary>
    public static List<RomCacheRowIdentity> ReadRowIdentities(string sqlitePath)
    {
        using var connection = new SqliteConnection(ConnectionString(sqlitePath, readOnly: true));
        connection.Open();

        // Identity lookup is column-first. Do not read a serialized ROM payload merely to
        // map live GameRom instances to their persistent RowId.
        var available = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var schema = connection.CreateCommand())
        {
            schema.CommandText = "PRAGMA table_info(RomCache);";
            using var schemaReader = schema.ExecuteReader();
            while (schemaReader.Read()) available.Add(schemaReader.GetString(1));
        }

        string[] identityProperties = { "Platform", "MameName", "IsSoftlist", "RomFileName", "RomPath", "RomName", "IsGroupParent", "IsGroupChild" };
        var selected = identityProperties
            .Where(name => available.Contains("F_" + name))
            .ToDictionary(name => name, name => "F_" + name, StringComparer.OrdinalIgnoreCase);
        if (selected.Count == 0)
            throw new InvalidDataException("SQLite ROM 快取缺少身分比對所需的 F_* 欄位，請先完成多欄位資料庫轉換。");

        string selectFields = string.Join(", ", selected.Values.Select(QuoteIdentifier));
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT RowId, SortOrder, {selectFields} FROM RomCache ORDER BY SortOrder, RowId;";
        using var reader = command.ExecuteReader();

        var ordinals = selected.Keys.Select((name, index) => (name, index: index + 2))
            .ToDictionary(x => x.name, x => x.index, StringComparer.OrdinalIgnoreCase);
        string ReadText(string name)
        {
            if (!ordinals.TryGetValue(name, out int ordinal) || reader.IsDBNull(ordinal)) return string.Empty;
            return Convert.ToString(reader.GetValue(ordinal), CultureInfo.InvariantCulture) ?? string.Empty;
        }
        bool ReadBool(string name) => bool.TryParse(ReadText(name), out bool value) && value;

        var result = new List<RomCacheRowIdentity>();
        var occurrences = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read())
        {
            long rowId = reader.GetInt64(0);
            int sortOrder = reader.GetInt32(1);
            string platform = ReadText("Platform");
            string mameName = ReadText("MameName");
            bool isMamePlatform = string.Equals(platform, "Arcade", StringComparison.OrdinalIgnoreCase) ||
                platform.Contains("MAME", StringComparison.OrdinalIgnoreCase);
            bool isSoftlistPlatform = ReadBool("IsSoftlist") ||
                platform.EndsWith("-SL", StringComparison.OrdinalIgnoreCase) ||
                platform.Contains("Softlist", StringComparison.OrdinalIgnoreCase);

            string baseKey;
            if ((isMamePlatform || isSoftlistPlatform) && !string.IsNullOrWhiteSpace(mameName))
                baseKey = string.Concat("MAME_NAME\u001F", platform, "\u001F", mameName);
            else
            {
                string romFileName = ReadText("RomFileName");
                string romPath = ReadText("RomPath");
                baseKey = !string.IsNullOrWhiteSpace(romFileName)
                    ? string.Concat("FILE\u001F", platform, "\u001F", romFileName, "\u001F", romPath)
                    : string.Concat("FALLBACK\u001F", platform, "\u001F", romPath, "\u001F", ReadText("RomName"));
            }

            string role = ReadBool("IsGroupParent") ? "GROUP_PARENT" :
                ReadBool("IsGroupChild") ? "GROUP_CHILD" : "NORMAL";
            baseKey = string.Concat(baseKey, "\u001FROLE\u001F", role);
            occurrences.TryGetValue(baseKey, out int occurrence);
            occurrences[baseKey] = occurrence + 1;
            result.Add(new RomCacheRowIdentity
            {
                RowId = rowId,
                SortOrder = sortOrder,
                IdentityKey = $"{baseKey}\u001F#{occurrence}"
            });
        }
        return result;
    }

    /// <summary>
    /// 直接從 RomCache 的 F_* 欄位建立 GameRom 物件；不讀取 RomJson。
    /// 每個欄位依 GameRom 屬性型別轉換，複合型別則解析欄位內保存的 JSON。
    /// </summary>
    public static List<GameRom> ReadItems(string sqlitePath)
    {
        using var connection = new SqliteConnection(ConnectionString(sqlitePath, readOnly: true));
        connection.Open();

        var properties = typeof(GameRom)
            .GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public)
            .Where(p => p.CanWrite && p.SetMethod != null && p.SetMethod.IsPublic && p.GetIndexParameters().Length == 0)
            .ToDictionary(p => p.Name, p => p, StringComparer.OrdinalIgnoreCase);

        var mappedColumns = new List<(string ColumnName, System.Reflection.PropertyInfo Property)>();
        using (var schema = connection.CreateCommand())
        {
            schema.CommandText = "PRAGMA table_info(RomCache);";
            using var schemaReader = schema.ExecuteReader();
            while (schemaReader.Read())
            {
                string columnName = schemaReader.GetString(1);
                if (!columnName.StartsWith("F_", StringComparison.OrdinalIgnoreCase))
                    continue;

                string propertyName = columnName.Substring(2);
                if (properties.TryGetValue(propertyName, out var property))
                    mappedColumns.Add((columnName, property));
            }
        }

        // 若資料庫有 ROM 資料卻沒有 F_* 欄位，代表它仍是舊版單一 RomJson 結構；
        // 不可靜默產生一批空白 GameRom。
        if (mappedColumns.Count == 0)
        {
            using var countCommand = connection.CreateCommand();
            countCommand.CommandText = "SELECT COUNT(*) FROM RomCache;";
            long rowCount = Convert.ToInt64(countCommand.ExecuteScalar(), CultureInfo.InvariantCulture);
            if (rowCount > 0)
                throw new InvalidDataException("rom_data.sqlite3 尚未具備多欄位 ROM 結構，請先重新執行資料庫轉換。");
            return new List<GameRom>();
        }

        // 明確只 SELECT F_* 欄位，不把 RomJson 讀入 SQLite reader。
        string selectedColumns = string.Join(", ", mappedColumns.Select(c => QuoteIdentifier(c.ColumnName)));
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {selectedColumns} FROM RomCache ORDER BY SortOrder, RowId;";
        using var reader = command.ExecuteReader();

        var result = new List<GameRom>();
        while (reader.Read())
        {
            var rom = new GameRom();
            for (int i = 0; i < mappedColumns.Count; i++)
            {
                var property = mappedColumns[i].Property;
                if (reader.IsDBNull(i))
                {
                    Type propertyType = property.PropertyType;
                    if (!propertyType.IsValueType || Nullable.GetUnderlyingType(propertyType) != null)
                        property.SetValue(rom, null);
                    continue;
                }

                string value = Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture) ?? string.Empty;
                object? converted = ConvertColumnValue(value, property.PropertyType);
                property.SetValue(rom, converted);
            }
            result.Add(rom);
        }

        return result;
    }

    private static object? ConvertColumnValue(string value, Type propertyType)
    {
        Type targetType = Nullable.GetUnderlyingType(propertyType) ?? propertyType;

        if (targetType == typeof(string))
            return value;
        if (targetType == typeof(bool))
            return bool.Parse(value);
        if (targetType == typeof(char))
            return value.Length == 0 ? '\0' : value[0];
        if (targetType == typeof(Guid))
            return Guid.Parse(value);
        if (targetType == typeof(DateTime))
            return DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        if (targetType == typeof(DateTimeOffset))
            return DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        if (targetType == typeof(TimeSpan))
            return TimeSpan.Parse(value, CultureInfo.InvariantCulture);
        if (targetType.IsEnum)
        {
            if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long enumNumber))
                return Enum.ToObject(targetType, enumNumber);
            return Enum.Parse(targetType, value, ignoreCase: true);
        }
        if (targetType == typeof(byte[]))
            return Convert.FromBase64String(value);
        if (targetType == typeof(object))
        {
            // object 型別（例如 CoverImagePath）在 SQLite 中以 TEXT 保存；
            // 依原有模型用途將欄位內容保留為字串型 JsonElement。
            return JsonSerializer.Deserialize<object>(JsonSerializer.Serialize(value));
        }

        // 數值欄位在多欄位表內保存為 invariant JSON 數字；
        // Emulator、集合及其他複合型別保存為 JSON 物件/陣列文字。
        return JsonSerializer.Deserialize(value, targetType);
    }

}