using Microsoft.Data.Sqlite;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using QuickPlayCSharp.Models;

namespace QuickPlayCSharp.Data;

/// <summary>
/// ROM 快取 SQLite 唯一儲存層。
/// 正式資料庫以 GameRom 與 F_* 多欄位為唯一資料來源。
/// 寫入採單一交易，讀取直接由多欄位重建 GameRom。
/// </summary>
internal static class RomCacheSqliteStore
{
    private const int SchemaVersion = 2;

    // GC.GetTotalPauseDuration() 是 .NET 8 才提供的 API。
    // Windows 7 專用版以 .NET 6 建置時，保留其他 GC 診斷資料，
    // 但明確標示暫停時間指標不可用，不以估算值冒充實際 GC pause。
    private static long GetTotalGcPauseDurationMs()
    {
#if NET8_0_OR_GREATER
        return (long)GC.GetTotalPauseDuration().TotalMilliseconds;
#else
        return 0;
#endif
    }

    private static bool IsGcPauseDurationMetricAvailable()
    {
#if NET8_0_OR_GREATER
        return true;
#else
        return false;
#endif
    }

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

    // 使用 SQLite Online Backup API 建立一致性快照；不可直接複製正在使用中的 .db 檔，
    // 因為 WAL 模式下尚未 checkpoint 的資料可能仍位於 -wal 檔。
    public static void CreateBackupSnapshot(string sourcePath, string destinationPath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            throw new ArgumentException("來源 SQLite 路徑不可為空。", nameof(sourcePath));
        if (string.IsNullOrWhiteSpace(destinationPath))
            throw new ArgumentException("備份 SQLite 路徑不可為空。", nameof(destinationPath));
        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("找不到正式 ROM SQLite 資料庫。", sourcePath);

        string? destinationDirectory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrWhiteSpace(destinationDirectory))
            Directory.CreateDirectory(destinationDirectory);
        if (File.Exists(destinationPath))
            File.Delete(destinationPath);

        using (var source = new SqliteConnection(ConnectionString(sourcePath)))
        using (var destination = new SqliteConnection(ConnectionString(destinationPath)))
        {
            source.Open();
            destination.Open();
            source.BackupDatabase(destination);
        }

        if (!IsValidDatabase(destinationPath))
        {
            try { File.Delete(destinationPath); } catch { }
            throw new InvalidDataException("SQLite 一致性快照建立後未通過完整性驗證。備份已中止。");
        }
    }

    public static bool IsValidDatabase(string path)
    {
        var validationTimer = Stopwatch.StartNew();
        string validationStage = "Precheck";
        long connectionOpenMs = 0;
        long integrityCheckMs = 0;
        long schemaVersionMs = 0;
        long romCountMs = 0;
        long metadataCountMs = 0;
        int matchingFirstChanceExceptions = 0;

        // 只在這次 SQLite 驗證期間監看這兩種已觀察到的 first-chance 例外，
        // 用於記錄發生階段與時間；不攔截、不改變例外的原始處理流程。
        EventHandler<System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs>? firstChanceHandler = null;
        firstChanceHandler = (_, args) =>
        {
            Exception ex = args.Exception;
            bool isTargetException =
                (ex is InvalidOperationException &&
                 string.Equals(ex.Message, "Operation is not valid due to the current state of the object.", StringComparison.Ordinal)) ||
                (ex is System.Reflection.TargetInvocationException && ex.InnerException is InvalidOperationException inner &&
                 string.Equals(inner.Message, "Operation is not valid due to the current state of the object.", StringComparison.Ordinal));

            if (!isTargetException)
                return;

            int occurrence = System.Threading.Interlocked.Increment(ref matchingFirstChanceExceptions);
            string topFrames = string.Join(" <- ", (ex.StackTrace ?? string.Empty)
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim())
                .Take(4));
            Exception? innerException = ex.InnerException;
            string innerType = innerException?.GetType().FullName ?? string.Empty;
            string innerMessage = innerException?.Message ?? string.Empty;
            string innerFrames = string.Join(" <- ", (innerException?.StackTrace ?? string.Empty)
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim())
                .Take(4));
            QuickPlayCSharp.UI.GpcDebug.WriteLine(
                $"[GPC-PERF][SqliteValidationFirstChanceException] occurrence={occurrence}; stage={validationStage}; elapsedMs={validationTimer.ElapsedMilliseconds}; type={ex.GetType().FullName}; message={ex.Message}; stack={topFrames}; innerType={innerType}; innerMessage={innerMessage}; innerStack={innerFrames}");
        };

        AppDomain.CurrentDomain.FirstChanceException += firstChanceHandler;
        try
        {
            validationStage = "Precheck";
            if (!File.Exists(path) || new FileInfo(path).Length < 100)
                return false;

            try
            {
                validationStage = "ConnectionOpen";
                var stageTimer = Stopwatch.StartNew();
                using var connection = new SqliteConnection(ConnectionString(path, readOnly: true));
                connection.Open();
                connectionOpenMs = stageTimer.ElapsedMilliseconds;

                validationStage = "IntegrityCheck";
                stageTimer.Restart();
                using (var integrity = connection.CreateCommand())
                {
                    integrity.CommandText = "PRAGMA integrity_check;";
                    if (!string.Equals(Convert.ToString(integrity.ExecuteScalar()), "ok", StringComparison.OrdinalIgnoreCase))
                    {
                        integrityCheckMs = stageTimer.ElapsedMilliseconds;
                        return false;
                    }
                }
                integrityCheckMs = stageTimer.ElapsedMilliseconds;

                validationStage = "SchemaVersion";
                stageTimer.Restart();
                using (var schema = connection.CreateCommand())
                {
                    schema.CommandText = "SELECT Value FROM DatabaseInfo WHERE Key='SchemaVersion' LIMIT 1;";
                    if (!int.TryParse(Convert.ToString(schema.ExecuteScalar()), out int version) || version < 1 || version > SchemaVersion)
                    {
                        schemaVersionMs = stageTimer.ElapsedMilliseconds;
                        return false;
                    }
                }
                schemaVersionMs = stageTimer.ElapsedMilliseconds;

                validationStage = "RomCount";
                stageTimer.Restart();
                long actualCount;
                using (var count = connection.CreateCommand())
                {
                    count.CommandText = "SELECT COUNT(*) FROM RomCache;";
                    actualCount = Convert.ToInt64(count.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
                }
                romCountMs = stageTimer.ElapsedMilliseconds;

                validationStage = "MetadataRomCount";
                stageTimer.Restart();
                using (var metadataCount = connection.CreateCommand())
                {
                    metadataCount.CommandText = "SELECT Value FROM DatabaseInfo WHERE Key='RomCount' LIMIT 1;";
                    if (!long.TryParse(Convert.ToString(metadataCount.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture), out long recordedCount) || recordedCount != actualCount)
                    {
                        metadataCountMs = stageTimer.ElapsedMilliseconds;
                        return false;
                    }
                }
                metadataCountMs = stageTimer.ElapsedMilliseconds;

                validationStage = "Completed";
                return true;
            }
            catch (Exception ex)
            {
                QuickPlayCSharp.UI.GpcDebug.WriteLine($"[GPC-PERF][SqliteValidationFailure] stage={validationStage}; elapsedMs={validationTimer.ElapsedMilliseconds}; type={ex.GetType().FullName}; message={ex.Message}");
                return false;
            }
            finally
            {
                long databaseFileBytes = 0;
                try { if (File.Exists(path)) databaseFileBytes = new FileInfo(path).Length; } catch { }
                QuickPlayCSharp.UI.GpcDebug.WriteLine(
                    $"[GPC-PERF][SqliteValidationDetail] totalMs={validationTimer.ElapsedMilliseconds}; databaseFileBytes={databaseFileBytes}; connectionOpenMs={connectionOpenMs}; integrityCheckMs={integrityCheckMs}; schemaVersionMs={schemaVersionMs}; romCountMs={romCountMs}; metadataCountMs={metadataCountMs}; matchingFirstChanceExceptions={matchingFirstChanceExceptions}; finalStage={validationStage}");
            }
        }
        finally
        {
            if (firstChanceHandler != null)
                AppDomain.CurrentDomain.FirstChanceException -= firstChanceHandler;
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
                        throw new InvalidDataException("來源資料庫缺少可供轉換的 F_* 欄位；不支援非多欄位結構的資料庫轉換。");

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

    /// <summary>AI 名稱更新結果；欄位永遠維持標準語意順序。</summary>
    public sealed class NameFields
    {
        public string RomName { get; init; } = string.Empty;
        public string AlternativeName { get; init; } = string.Empty;
    }

    /// <summary>僅依 RowId 更新 F_AlternativeName，並讀回同一列的兩個標準名稱欄位。</summary>
    public static NameFields? UpdateAlternativeNameAndReadNames(string sqlitePath, long rowId, string alternativeName)
    {
        if (rowId <= 0) throw new ArgumentOutOfRangeException(nameof(rowId));
        if (alternativeName == null) throw new ArgumentNullException(nameof(alternativeName));
        using var connection = new SqliteConnection(ConnectionString(sqlitePath));
        connection.Open();
        using var transaction = connection.BeginTransaction();

        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var schema = connection.CreateCommand())
        {
            schema.Transaction = transaction;
            schema.CommandText = "PRAGMA table_info(RomCache);";
            using var reader = schema.ExecuteReader();
            while (reader.Read()) columns.Add(reader.GetString(1));
        }
        if (!columns.Contains("F_RomName") || !columns.Contains("F_AlternativeName"))
            throw new InvalidDataException("SQLite ROM 快取缺少 F_RomName 或 F_AlternativeName 欄位；已停止 AI 名稱更新。");

        using (var update = connection.CreateCommand())
        {
            update.Transaction = transaction;
            update.CommandText = "UPDATE RomCache SET \"F_AlternativeName\" = $name WHERE RowId = $rowId;";
            update.Parameters.AddWithValue("$name", alternativeName);
            update.Parameters.AddWithValue("$rowId", rowId);
            if (update.ExecuteNonQuery() != 1)
                throw new InvalidDataException($"AI 名稱更新資料列不存在或筆數不符：RowId={rowId}。");
        }

        NameFields? result = null;
        using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = "SELECT \"F_RomName\", \"F_AlternativeName\" FROM RomCache WHERE RowId = $rowId;";
            read.Parameters.AddWithValue("$rowId", rowId);
            using var reader = read.ExecuteReader();
            if (reader.Read())
                result = new NameFields
                {
                    RomName = reader.IsDBNull(0) ? string.Empty : Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture) ?? string.Empty,
                    AlternativeName = reader.IsDBNull(1) ? string.Empty : Convert.ToString(reader.GetValue(1), CultureInfo.InvariantCulture) ?? string.Empty
                };
        }
        if (result == null) throw new InvalidDataException($"AI 名稱更新後無法讀回資料列：RowId={rowId}。");
        UpdateMetadataAfterRowMutation(connection, transaction);
        transaction.Commit();
        return result;
    }

    /// <summary>依 RowId 更新遊戲媒體種類，並在交易內讀回驗證。</summary>
    public static string UpdateGameMediaType(string sqlitePath, long rowId, string mediaType)
    {
        if (rowId <= 0) throw new ArgumentOutOfRangeException(nameof(rowId));
        if (string.IsNullOrWhiteSpace(mediaType)) mediaType = "Default";
        string[] valid = { "Default", "PhysicalWithManual", "PhysicalNoManual", "DigitalWithManual", "DigitalNoManual" };
        if (!valid.Contains(mediaType, StringComparer.Ordinal)) throw new ArgumentException("不支援的遊戲媒體種類。", nameof(mediaType));

        using var connection = new SqliteConnection(ConnectionString(sqlitePath));
        connection.Open();
        EnsureCoreTables(connection);
        using var transaction = connection.BeginTransaction();
        using (var schema = connection.CreateCommand())
        {
            schema.Transaction = transaction;
            schema.CommandText = "SELECT 1 FROM pragma_table_info('RomCache') WHERE name='F_GameMediaType' LIMIT 1;";
            if (schema.ExecuteScalar() == null)
            {
                using var alter = connection.CreateCommand();
                alter.Transaction = transaction;
                alter.CommandText = "ALTER TABLE RomCache ADD COLUMN F_GameMediaType TEXT NULL;";
                alter.ExecuteNonQuery();
            }
        }
        using (var update = connection.CreateCommand())
        {
            update.Transaction = transaction;
            update.CommandText = "UPDATE RomCache SET F_GameMediaType=$value WHERE RowId=$rowId;";
            // GameRom 的 string 欄位在 F_* 欄位中保存原始字串，不是 JSON 字串。
            update.Parameters.AddWithValue("$value", mediaType);
            update.Parameters.AddWithValue("$rowId", rowId);
            if (update.ExecuteNonQuery() != 1) throw new InvalidDataException($"SQLite 媒體種類更新筆數不符：RowId={rowId}。");
        }
        string verified;
        using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = "SELECT F_GameMediaType FROM RomCache WHERE RowId=$rowId;";
            read.Parameters.AddWithValue("$rowId", rowId);
            object? raw = read.ExecuteScalar();
            if (raw == null || raw == DBNull.Value) throw new InvalidDataException($"SQLite 媒體種類讀回失敗：RowId={rowId}。");
            verified = Convert.ToString(raw, CultureInfo.InvariantCulture) ?? "Default";
        }
        UpdateMetadataAfterRowMutation(connection, transaction);
        transaction.Commit();
        return verified;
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
    /// 僅更新既有 ROM 的 ImageExists 欄位；不序列化其他 GameRom 欄位，也不觸發完整同步。
    /// 所有更新在同一個 SQLite Transaction 中提交。
    /// </summary>
    public static int UpdateImageExistsBatch(string sqlitePath, IReadOnlyList<ImageExistsUpdate> updates)
    {
        if (updates == null) throw new ArgumentNullException(nameof(updates));
        if (updates.Count == 0) return 0;
        foreach (var item in updates)
        {
            if (item.RowId <= 0) throw new ArgumentOutOfRangeException(nameof(updates), "ImageExists 更新必須提供有效 RowId。");
            if (item.ImageExists == null) throw new ArgumentNullException(nameof(updates), "ImageExists 更新內容不可為 null。");
        }

        using var connection = new SqliteConnection(ConnectionString(sqlitePath));
        connection.Open();
        using var transaction = connection.BeginTransaction();

        bool imageExistsColumnFound = false;
        using (var schema = connection.CreateCommand())
        {
            schema.Transaction = transaction;
            schema.CommandText = "PRAGMA table_info(RomCache);";
            using var reader = schema.ExecuteReader();
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), "F_ImageExists", StringComparison.OrdinalIgnoreCase))
                {
                    imageExistsColumnFound = true;
                    break;
                }
            }
        }
        if (!imageExistsColumnFound)
            throw new InvalidDataException("SQLite ROM 快取缺少 F_ImageExists 欄位；已停止圖片 Delta 局部寫入，避免改動資料庫結構。");

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE RomCache SET \"F_ImageExists\" = $imageExists WHERE RowId = $rowId;";
        var imageExistsParameter = command.Parameters.Add("$imageExists", SqliteType.Text);
        var rowIdParameter = command.Parameters.Add("$rowId", SqliteType.Integer);
        int changed = 0;
        foreach (var item in updates)
        {
            imageExistsParameter.Value = JsonSerializer.Serialize(item.ImageExists, RomPropertySerializationOptions);
            rowIdParameter.Value = item.RowId;
            int affected = command.ExecuteNonQuery();
            if (affected != 1)
                throw new InvalidDataException($"圖片 Delta 局部寫入筆數不符：RowId={item.RowId}, affected={affected}。");
            changed += affected;
        }

        if (changed > 0) UpdateMetadataAfterRowMutation(connection, transaction);
        transaction.Commit();
        return changed;
    }

    public sealed class ImageExistsUpdate
    {
        public long RowId { get; init; }
        public Dictionary<string, bool> ImageExists { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 在單一 SQLite Transaction 中執行明確的新增、更新、刪除清單。
    /// Update/Delete 必須提供既有 RowId；Insert 的 RowId 會由 SQLite 配發。
    /// </summary>
    public static RomCacheBatchApplyResult ApplyBatch(string sqlitePath, IReadOnlyList<RomCacheBatchInsert>? inserts,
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
        var insertedRowIds = new List<long>();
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
                insertedRowIds.Add(insertedRowId);
                SyncRomColumnsFromFields(connection, transaction, insertedRowId, BuildObjectFields(item.Rom));
            }
        }
        if (changed > 0) UpdateMetadataAfterRowMutation(connection, transaction);
        transaction.Commit();
        return new RomCacheBatchApplyResult
        {
            ChangedRows = changed,
            InsertedRowIds = insertedRowIds
        };
    }

    public sealed class RomCacheBatchApplyResult
    {
        public int ChangedRows { get; init; }
        public IReadOnlyList<long> InsertedRowIds { get; init; } = Array.Empty<long>();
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

    private static void EnsureCoreTables(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = @"CREATE TABLE IF NOT EXISTS DatabaseInfo (Key TEXT PRIMARY KEY NOT NULL, Value TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS RomCache (RowId INTEGER PRIMARY KEY AUTOINCREMENT, SortOrder INTEGER NOT NULL);
CREATE INDEX IF NOT EXISTS IX_RomCache_SortOrder ON RomCache(SortOrder);";
        command.ExecuteNonQuery();
    }

    /// <summary>建立完整的 GameRom F_* 欄位；即使首次初始化時沒有任何 ROM，也必須有完整 Schema。</summary>
    private static void EnsureAllRomColumns(SqliteConnection connection)
    {
        var existingColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var info = connection.CreateCommand())
        {
            info.CommandText = "PRAGMA table_info(RomCache);";
            using var reader = info.ExecuteReader();
            while (reader.Read()) existingColumns.Add(reader.GetString(1));
        }

        foreach (PropertyInfo property in typeof(GameRom).GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (!property.CanRead || property.GetIndexParameters().Length != 0) continue;
            if (property.GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>() != null) continue;

            string column = GetSafeColumnName(property.Name);
            if (existingColumns.Contains(column)) continue;

            using var alter = connection.CreateCommand();
            alter.CommandText = $"ALTER TABLE RomCache ADD COLUMN {QuoteIdentifier(column)} TEXT NULL;";
            alter.ExecuteNonQuery();
            existingColumns.Add(column);
        }
    }

    // Schema v2 stores every top-level GameRom property in its own F_* SQLite column.
    // ROM 欄位一律保存於 F_* 多欄位；不再處理舊版單一 JSON 欄位。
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

    private static string GetSafeColumnName(string propertyName)
    {
        // Prefix all mapped GameRom properties to avoid collisions with SQLite's internal columns and keywords.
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

    public sealed class RomCachePlatformReplaceItem
    {
        public int SortOrder { get; init; }
        public GameRom Rom { get; init; } = null!;
    }

    /// <summary>
    /// 以單一 SQLite transaction 完整替換指定平台；不讀取或比較其他平台的 ROM 欄位。
    /// 回傳的 RowId 順序與 items 相同，供 MainWindow 直接重建物件追蹤映射。
    /// </summary>
    public static List<long> ReplacePlatformItems(
        string sqlitePath,
        string platform,
        IReadOnlyList<RomCachePlatformReplaceItem> items)
    {
        if (string.IsNullOrWhiteSpace(platform))
            throw new ArgumentException("平台名稱不可為空。", nameof(platform));
        if (items == null) throw new ArgumentNullException(nameof(items));
        if (items.Any(x => x == null || x.Rom == null ||
            !string.Equals(x.Rom.Platform, platform, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("平台替換清單包含空項目或不同平台的 ROM。");

        EnsureParentDirectory(sqlitePath);
        using var connection = new SqliteConnection(ConnectionString(sqlitePath));
        connection.Open();
        EnsureCoreTables(connection);

        var replaceTimer = Stopwatch.StartNew();
        using var transaction = connection.BeginTransaction();
        try
        {
            // 只讀取一次資料表結構，確保 GameRom 的 F_* 欄位已存在。
            var fieldsByItem = new List<Dictionary<string, string?>>(items.Count);
            var allFields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            {
                var fields = BuildObjectFields(item.Rom);
                fieldsByItem.Add(fields);
                foreach (string propertyName in fields.Keys)
                    allFields[propertyName] = GetSafeColumnName(propertyName);
            }

            var existingColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var schema = connection.CreateCommand())
            {
                schema.Transaction = transaction;
                schema.CommandText = "PRAGMA table_info(RomCache);";
                using var reader = schema.ExecuteReader();
                while (reader.Read()) existingColumns.Add(reader.GetString(1));
            }
            foreach (string column in allFields.Values)
            {
                if (existingColumns.Contains(column)) continue;
                using var alter = connection.CreateCommand();
                alter.Transaction = transaction;
                alter.CommandText = $"ALTER TABLE RomCache ADD COLUMN {QuoteIdentifier(column)} TEXT NULL;";
                alter.ExecuteNonQuery();
                existingColumns.Add(column);
            }

            if (!existingColumns.Contains("F_Platform"))
                throw new InvalidDataException("SQLite ROM 快取缺少 F_Platform 欄位，無法安全替換指定平台。");

            using (var delete = connection.CreateCommand())
            {
                delete.Transaction = transaction;
                delete.CommandText = "DELETE FROM RomCache WHERE F_Platform = $platform;";
                delete.Parameters.AddWithValue("$platform", platform);
                delete.ExecuteNonQuery();
            }

            string[] fieldColumns = existingColumns
                .Where(c => c.StartsWith("F_", StringComparison.OrdinalIgnoreCase))
                .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            string columnList = string.Join(", ", new[] { "SortOrder" }.Concat(fieldColumns.Select(QuoteIdentifier)));
            string parameterList = string.Join(", ", new[] { "$order" }.Concat(
                fieldColumns.Select((_, i) => "$f" + i.ToString(CultureInfo.InvariantCulture))));
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = $"INSERT INTO RomCache ({columnList}) VALUES ({parameterList});";
            var orderParameter = insert.Parameters.Add("$order", SqliteType.Integer);
            var fieldParameters = fieldColumns.Select((_, i) =>
                insert.Parameters.Add("$f" + i.ToString(CultureInfo.InvariantCulture), SqliteType.Text)).ToArray();
            insert.Prepare();
            using var rowIdCommand = connection.CreateCommand();
            rowIdCommand.Transaction = transaction;
            rowIdCommand.CommandText = "SELECT last_insert_rowid();";
            rowIdCommand.Prepare();

            var rowIds = new List<long>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                orderParameter.Value = items[i].SortOrder;
                Dictionary<string, string?> fields = fieldsByItem[i];
                for (int columnIndex = 0; columnIndex < fieldColumns.Length; columnIndex++)
                {
                    string propertyName = fieldColumns[columnIndex].Substring(2);
                    fieldParameters[columnIndex].Value =
                        fields.TryGetValue(propertyName, out string? value) && value != null
                            ? value : DBNull.Value;
                }
                insert.ExecuteNonQuery();
                rowIds.Add(Convert.ToInt64(rowIdCommand.ExecuteScalar(), CultureInfo.InvariantCulture));
            }

            UpdateMetadataAfterRowMutation(connection, transaction);
            transaction.Commit();
            replaceTimer.Stop();
            QuickPlayCSharp.UI.GpcDebug.WriteLine($"[GPC-PERF][SQLitePlatformReplace] platform={platform}, inserted={items.Count}, elapsedMs={replaceTimer.ElapsedMilliseconds}");
            return rowIds;
        }
        catch
        {
            transaction.Rollback();
            replaceTimer.Stop();
            QuickPlayCSharp.UI.GpcDebug.WriteLine($"[GPC-PERF][SQLitePlatformReplace] platform={platform}, inserted={items.Count}, rollback=true, elapsedMs={replaceTimer.ElapsedMilliseconds}");
            throw;
        }
    }

    private sealed class DesiredRomRecord
    {
        public Dictionary<string, string?> Fields { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>以 GameRom 集合同步，僅使用 F_* 欄位進行差異比對與寫入。</summary>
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
        // 空白新資料庫沒有第一筆 ROM 可觸發動態欄位建立，因此在讀取欄位前先建立完整 F_* Schema。
        EnsureAllRomColumns(connection);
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
        // 空白資料庫即使沒有資料列，也必須寫入 SchemaVersion / RomCount 中繼資料，才能通過啟動驗證。
        if (!hasRowChanges && existing.Count == desired.Count && existing.Count > 0)
        {
            syncTimer.Stop();
            QuickPlayCSharp.UI.GpcDebug.WriteLine($"[GPC-PERF][SQLiteSync] no-change=true; input={desired.Count}; existing={existing.Count}; insert=0; update=0; delete=0; desiredBuildMs={desiredBuildTimer.ElapsedMilliseconds}; readMs={readTimer.ElapsedMilliseconds}; compareMs={compareTimer.ElapsedMilliseconds}; totalMs={syncTimer.ElapsedMilliseconds}");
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

                if (updateDiffSamples < 120)
                {
                    updateDiffSamples++;

                    var changedFields = new List<string>();

                    foreach (var field in item.Fields)
                    {
                        old.Fields.TryGetValue(field.Key, out var oldValue);

                        if (!string.Equals(
                                oldValue ?? string.Empty,
                                field.Value ?? string.Empty,
                                StringComparison.Ordinal))
                        {
                            changedFields.Add(
                                $"{field.Key}: [{oldValue ?? "<null>"}] -> [{field.Value ?? "<null>"}]");
                        }
                    }

                    foreach (var field in old.Fields)
                    {
                        if (item.Fields.ContainsKey(field.Key))
                            continue;

                        if (!string.IsNullOrEmpty(field.Value))
                        {
                            changedFields.Add(
                                $"{field.Key}: [{field.Value}] -> <missing>");
                        }
                    }

                    QuickPlayCSharp.UI.GpcDebug.WriteLine(
                        $"[GPC-SQLITE-DIFF] key={item.Key}; " +
                        $"oldSortOrder={old.SortOrder}; newSortOrder={item.SortOrder}; " +
                        $"fields={string.Join(" || ", changedFields)}");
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
        syncTimer.Stop();
        QuickPlayCSharp.UI.GpcDebug.WriteLine($"[GPC-PERF][SQLiteSync] no-change=false; input={desired.Count}; existing={existing.Count}; insert={insertCount}; update={updateCount}; delete={deleteCount}; changed={changedCount}; desiredBuildMs={desiredBuildTimer.ElapsedMilliseconds}; readMs={readTimer.ElapsedMilliseconds}; compareMs={compareTimer.ElapsedMilliseconds}; sqlWriteMs={sqlWriteTimer.ElapsedMilliseconds}; commitMs={commitTimer.ElapsedMilliseconds}; totalMs={syncTimer.ElapsedMilliseconds}");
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
    /// SQLite 讀取結果：GameRom 與其實際資料列 RowId / SortOrder 一起返回，
    /// 避免載入完成後再完整掃描一次資料庫，透過識別鍵猜測物件與 RowId 的對應。
    /// </summary>
    public sealed class LoadedRomCacheItem
    {
        public GameRom Rom { get; init; } = null!;
        public long RowId { get; init; }
        public int SortOrder { get; init; }
        public string IdentityKey { get; init; } = string.Empty;
    }

    /// <summary>維持舊呼叫介面；需要追蹤資料列身分的啟動流程應使用 ReadItemsWithRowIdentities。</summary>
    public static List<GameRom> ReadItems(string sqlitePath) =>
        ReadItemsWithRowIdentities(sqlitePath).Select(item => item.Rom).ToList();

    /// <summary>
    /// 直接從 RomCache 的 F_* 欄位建立 GameRom，並在同一次 SELECT 中保留 RowId / SortOrder。
    /// 每個欄位依 GameRom 屬性型別轉換；複合型別以欄位值反序列化。
    /// </summary>
    public static List<LoadedRomCacheItem> ReadItemsWithRowIdentities(string sqlitePath)
    {
        var totalTimer = Stopwatch.StartNew();
        long connectionOpenMs = 0;
        long reflectionMapMs = 0;
        long schemaScanMs = 0;
        long selectBuildMs = 0;
        long executeReaderMs = 0;
        long readRowMs = 0;
        long createRomMs = 0;
        long mapFieldsMs = 0;
        long identityKeyMs = 0;
        long addResultMs = 0;
        long rowLoopMs = 0;
        long rowCountCheckMs = 0;
        int mappedColumnCount = 0;
        int rowCount = 0;

        var phaseTimer = Stopwatch.StartNew();
        using var connection = new SqliteConnection(ConnectionString(sqlitePath, readOnly: true));
        connection.Open();
        connectionOpenMs = phaseTimer.ElapsedMilliseconds;

        phaseTimer.Restart();
        var properties = typeof(GameRom)
            .GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public)
            .Where(p => p.CanWrite && p.SetMethod != null && p.SetMethod.IsPublic && p.GetIndexParameters().Length == 0)
            .ToDictionary(p => p.Name, p => p, StringComparer.OrdinalIgnoreCase);
        reflectionMapMs = phaseTimer.ElapsedMilliseconds;

        phaseTimer.Restart();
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
        schemaScanMs = phaseTimer.ElapsedMilliseconds;
        mappedColumnCount = mappedColumns.Count;

        // 若資料庫有 ROM 資料卻沒有 F_* 欄位，代表資料庫結構不符合正式格式；
        // 不可靜默產生一批空白 GameRom。
        if (mappedColumns.Count == 0)
        {
            phaseTimer.Restart();
            using var countCommand = connection.CreateCommand();
            countCommand.CommandText = "SELECT COUNT(*) FROM RomCache;";
            long rowCountFromDatabase = Convert.ToInt64(countCommand.ExecuteScalar(), CultureInfo.InvariantCulture);
            rowCountCheckMs = phaseTimer.ElapsedMilliseconds;
            if (rowCountFromDatabase > 0)
                throw new InvalidDataException("rom_data.sqlite3 缺少必要的 F_* 多欄位結構，已停止載入。");

            QuickPlayCSharp.UI.GpcDebug.WriteLine($"[GPC-PERF][SqliteReadItemsDetail] totalMs={totalTimer.ElapsedMilliseconds}; connectionOpenMs={connectionOpenMs}; reflectionMapMs={reflectionMapMs}; schemaScanMs={schemaScanMs}; mappedColumns=0; rowCountCheckMs={rowCountCheckMs}; rowCount=0");
            return new List<LoadedRomCacheItem>();
        }

        phaseTimer.Restart();
        string selectedColumns = string.Join(", ", mappedColumns.Select(c => QuoteIdentifier(c.ColumnName)));
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT RowId, SortOrder, {selectedColumns} FROM RomCache ORDER BY SortOrder, RowId;";
        selectBuildMs = phaseTimer.ElapsedMilliseconds;

        phaseTimer.Restart();
        using var reader = command.ExecuteReader();
        executeReaderMs = phaseTimer.ElapsedMilliseconds;

        var result = new List<LoadedRomCacheItem>();
        // 各子階段以累積 ticks 計時，避免對數百萬個欄位逐欄啟停 Stopwatch。
        long readRowTicks = 0;
        long createRomTicks = 0;
        long mapFieldsTicks = 0;
        long readFieldValueTicks = 0;
        long isDbNullTicks = 0;
        long getValueTicks = 0;
        long convertToStringTicks = 0;
        long convertColumnValueTicks = 0;
        long setPropertyValueTicks = 0;
        long identityKeyTicks = 0;
        long addResultTicks = 0;
        // 第三層診斷：同時統計輸入長度分布與單次最慢轉換；不輸出 ROM 欄位內容。
        // perColumnStats: 0=count, 1=null, 2=IsDBNull ticks, 3=GetValue ticks,
        // 4=ToString ticks, 5=ConvertColumnValue ticks, 6=SetValue ticks,
        // 7=total input chars, 8=max input chars, 9=max conversion ticks,
        // 10=input chars at max conversion, 11..14=length buckets (<64, 64-255, 256-1023, >=1024).
        // perTypeStats: 0=count, 1=conversion ticks, 2=total chars, 3=max conversion ticks,
        // 4=max input chars, 5..8=length buckets (<64, 64-255, 256-1023, >=1024).
        var perColumnStats = new Dictionary<string, long[]>(StringComparer.OrdinalIgnoreCase);
        var perTypeStats = new Dictionary<string, long[]>(StringComparer.OrdinalIgnoreCase);
        // JSON 反序列化獨立計時；不記錄欄位內容，僅記型別、長度桶與耗時。
        var jsonDeserializeStats = new Dictionary<string, long[]>(StringComparer.OrdinalIgnoreCase);
        int gc0Before = GC.CollectionCount(0);
        int gc1Before = GC.CollectionCount(1);
        int gc2Before = GC.CollectionCount(2);
        long gcPauseBeforeMs = 0;
        gcPauseBeforeMs = GetTotalGcPauseDurationMs();
        phaseTimer.Restart();
        while (true)
        {
            long rowStart = Stopwatch.GetTimestamp();
            bool hasRow = reader.Read();
            readRowTicks += Stopwatch.GetTimestamp() - rowStart;
            if (!hasRow)
                break;

            rowCount++;
            long phaseStart = Stopwatch.GetTimestamp();
            long rowId = reader.GetInt64(0);
            int sortOrder = reader.GetInt32(1);
            var rom = new GameRom();
            createRomTicks += Stopwatch.GetTimestamp() - phaseStart;

            phaseStart = Stopwatch.GetTimestamp();
            for (int i = 0; i < mappedColumns.Count; i++)
            {
                int ordinal = i + 2;
                string columnName = mappedColumns[i].ColumnName;
                var property = mappedColumns[i].Property;
                if (!perColumnStats.TryGetValue(columnName, out long[]? columnStats))
                {
                    columnStats = new long[15];
                    perColumnStats[columnName] = columnStats;
                }
                columnStats[0]++;

                long fieldReadStart = Stopwatch.GetTimestamp();
                long operationStart = Stopwatch.GetTimestamp();
                bool isDbNull = reader.IsDBNull(ordinal);
                long isDbNullElapsed = Stopwatch.GetTimestamp() - operationStart;
                isDbNullTicks += isDbNullElapsed;
                columnStats[2] += isDbNullElapsed;

                string? value = null;
                if (!isDbNull)
                {
                    operationStart = Stopwatch.GetTimestamp();
                    object rawValue = reader.GetValue(ordinal);
                    long getValueElapsed = Stopwatch.GetTimestamp() - operationStart;
                    getValueTicks += getValueElapsed;
                    columnStats[3] += getValueElapsed;

                    operationStart = Stopwatch.GetTimestamp();
                    value = Convert.ToString(rawValue, CultureInfo.InvariantCulture) ?? string.Empty;
                    long toStringElapsed = Stopwatch.GetTimestamp() - operationStart;
                    convertToStringTicks += toStringElapsed;
                    columnStats[4] += toStringElapsed;
                }
                else
                {
                    columnStats[1]++;
                }
                readFieldValueTicks += Stopwatch.GetTimestamp() - fieldReadStart;

                if (isDbNull)
                {
                    Type propertyType = property.PropertyType;
                    if (!propertyType.IsValueType || Nullable.GetUnderlyingType(propertyType) != null)
                    {
                        operationStart = Stopwatch.GetTimestamp();
                        property.SetValue(rom, null);
                        long setNullElapsed = Stopwatch.GetTimestamp() - operationStart;
                        setPropertyValueTicks += setNullElapsed;
                        columnStats[6] += setNullElapsed;
                    }
                    continue;
                }

                operationStart = Stopwatch.GetTimestamp();
                object? converted = ConvertColumnValue(value!, property.PropertyType, jsonDeserializeStats);
                long convertElapsed = Stopwatch.GetTimestamp() - operationStart;
                convertColumnValueTicks += convertElapsed;
                columnStats[5] += convertElapsed;
                int inputChars = value!.Length;
                columnStats[7] += inputChars;
                if (inputChars > columnStats[8]) columnStats[8] = inputChars;
                if (convertElapsed > columnStats[9])
                {
                    columnStats[9] = convertElapsed;
                    columnStats[10] = inputChars;
                }
                columnStats[inputChars < 64 ? 11 : inputChars < 256 ? 12 : inputChars < 1024 ? 13 : 14]++;

                string typeName = (Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType).FullName ?? property.PropertyType.Name;
                if (!perTypeStats.TryGetValue(typeName, out long[]? typeStats))
                {
                    // 0..8 保留原統計；9..12 分別累積四種輸入長度桶的轉換 ticks。
                    typeStats = new long[13];
                    perTypeStats[typeName] = typeStats;
                }
                typeStats[0]++;
                typeStats[1] += convertElapsed;
                typeStats[2] += inputChars;
                if (convertElapsed > typeStats[3])
                {
                    typeStats[3] = convertElapsed;
                    typeStats[4] = inputChars;
                }
                int lengthBucket = inputChars < 64 ? 0 : inputChars < 256 ? 1 : inputChars < 1024 ? 2 : 3;
                typeStats[5 + lengthBucket]++;
                typeStats[9 + lengthBucket] += convertElapsed;

                operationStart = Stopwatch.GetTimestamp();
                property.SetValue(rom, converted);
                long setValueElapsed = Stopwatch.GetTimestamp() - operationStart;
                setPropertyValueTicks += setValueElapsed;
                columnStats[6] += setValueElapsed;
            }
            mapFieldsTicks += Stopwatch.GetTimestamp() - phaseStart;

            phaseStart = Stopwatch.GetTimestamp();
            string identityKey = BuildLoadedRomIdentityKey(rom);
            identityKeyTicks += Stopwatch.GetTimestamp() - phaseStart;

            phaseStart = Stopwatch.GetTimestamp();
            result.Add(new LoadedRomCacheItem
            {
                Rom = rom,
                RowId = rowId,
                SortOrder = sortOrder,
                IdentityKey = identityKey
            });
            addResultTicks += Stopwatch.GetTimestamp() - phaseStart;
        }

        rowLoopMs = phaseTimer.ElapsedMilliseconds;
        double ticksToMs = 1000.0 / Stopwatch.Frequency;
        readRowMs = (long)Math.Round(readRowTicks * ticksToMs);
        createRomMs = (long)Math.Round(createRomTicks * ticksToMs);
        mapFieldsMs = (long)Math.Round(mapFieldsTicks * ticksToMs);
        long readFieldValueMs = (long)Math.Round(readFieldValueTicks * ticksToMs);
        long isDbNullMs = (long)Math.Round(isDbNullTicks * ticksToMs);
        long getValueMs = (long)Math.Round(getValueTicks * ticksToMs);
        long convertToStringMs = (long)Math.Round(convertToStringTicks * ticksToMs);
        long convertColumnValueMs = (long)Math.Round(convertColumnValueTicks * ticksToMs);
        long setPropertyValueMs = (long)Math.Round(setPropertyValueTicks * ticksToMs);
        identityKeyMs = (long)Math.Round(identityKeyTicks * ticksToMs);
        addResultMs = (long)Math.Round(addResultTicks * ticksToMs);

        QuickPlayCSharp.UI.GpcDebug.WriteLine($"[GPC-PERF][SqliteReadItemsDetail] totalMs={totalTimer.ElapsedMilliseconds}; connectionOpenMs={connectionOpenMs}; reflectionMapMs={reflectionMapMs}; schemaScanMs={schemaScanMs}; mappedColumns={mappedColumnCount}; selectBuildMs={selectBuildMs}; executeReaderMs={executeReaderMs}; readRowMs={readRowMs}; createRomMs={createRomMs}; mapFieldsMs={mapFieldsMs}; readFieldValueMs={readFieldValueMs}; isDbNullMs={isDbNullMs}; getValueMs={getValueMs}; convertToStringMs={convertToStringMs}; convertColumnValueMs={convertColumnValueMs}; setPropertyValueMs={setPropertyValueMs}; identityKeyMs={identityKeyMs}; addResultMs={addResultMs}; rowLoopMs={rowLoopMs}; rowCount={rowCount}; mappedColumnsPerRow={mappedColumnCount}; rowsPerSecond={(totalTimer.Elapsed.TotalSeconds > 0 ? (int)(rowCount / totalTimer.Elapsed.TotalSeconds) : 0)}");
        long gcPauseAfterMs = gcPauseBeforeMs;
        gcPauseAfterMs = GetTotalGcPauseDurationMs();
        QuickPlayCSharp.UI.GpcDebug.WriteLine($"[GPC-PERF][SqliteReadGcDetail] gen0Collections={GC.CollectionCount(0) - gc0Before}; gen1Collections={GC.CollectionCount(1) - gc1Before}; gen2Collections={GC.CollectionCount(2) - gc2Before}; gcPauseDeltaMs={Math.Max(0, gcPauseAfterMs - gcPauseBeforeMs)}; gcPauseMetricAvailable={IsGcPauseDurationMetricAvailable()}");

        // 只輸出最耗時的前 12 個欄位，避免日誌過大；時間單位為 ms。
        foreach (var entry in perColumnStats
            .OrderByDescending(x => x.Value[5])
            .Take(12))
        {
            long[] v = entry.Value;
            QuickPlayCSharp.UI.GpcDebug.WriteLine($"[GPC-PERF][SqliteColumnDetail] column={entry.Key}; propertyCount={v[0]}; nullCount={v[1]}; isDbNullMs={v[2] * ticksToMs:F2}; getValueMs={v[3] * ticksToMs:F2}; convertToStringMs={v[4] * ticksToMs:F2}; convertColumnValueMs={v[5] * ticksToMs:F2}; setPropertyValueMs={v[6] * ticksToMs:F2}; totalInputChars={v[7]}; maxInputChars={v[8]}; maxSingleConvertUs={v[9] * 1000000.0 / Stopwatch.Frequency:F2}; maxConvertInputChars={v[10]}; inputLt64={v[11]}; input64To255={v[12]}; input256To1023={v[13]}; inputGe1024={v[14]}");
        }

        // 依目標型別彙總轉換成本，協助判斷 JSON、日期、列舉或基本型別哪一類最耗時。
        foreach (var entry in perTypeStats.OrderByDescending(x => x.Value[1]))
        {
            long[] v = entry.Value;
            QuickPlayCSharp.UI.GpcDebug.WriteLine($"[GPC-PERF][SqliteConversionTypeDetail] targetType={entry.Key}; count={v[0]}; totalMs={v[1] * ticksToMs:F2}; averageUs={(v[0] > 0 ? (v[1] * 1000000.0 / Stopwatch.Frequency / v[0]) : 0):F2}; totalInputChars={v[2]}; maxSingleConvertUs={v[3] * 1000000.0 / Stopwatch.Frequency:F2}; maxInputChars={v[4]}; inputLt64={v[5]}; input64To255={v[6]}; input256To1023={v[7]}; inputGe1024={v[8]}; lt64Ms={v[9] * ticksToMs:F2}; chars64To255Ms={v[10] * ticksToMs:F2}; chars256To1023Ms={v[11] * ticksToMs:F2}; ge1024Ms={v[12] * ticksToMs:F2}");
        }

        foreach (var entry in jsonDeserializeStats.OrderByDescending(x => x.Value[1]))
        {
            long[] v = entry.Value;
            QuickPlayCSharp.UI.GpcDebug.WriteLine($"[GPC-PERF][SqliteJsonDeserializeDetail] targetType={entry.Key}; count={v[0]}; totalMs={v[1] * ticksToMs:F2}; averageUs={(v[0] > 0 ? v[1] * 1000000.0 / Stopwatch.Frequency / v[0] : 0):F2}; maxSingleUs={v[2] * 1000000.0 / Stopwatch.Frequency:F2}; maxInputChars={v[3]}; lt64Count={v[4]}; chars64To255Count={v[5]}; chars256To1023Count={v[6]}; ge1024Count={v[7]}");
        }

        return result;
    }

    private static string BuildLoadedRomIdentityKey(GameRom rom)
    {
        string platform = rom.Platform ?? string.Empty;
        string mameName = rom.MameName ?? string.Empty;
        bool isMamePlatform = string.Equals(platform, "Arcade", StringComparison.OrdinalIgnoreCase) ||
            platform.Contains("MAME", StringComparison.OrdinalIgnoreCase);
        bool isSoftlistPlatform = rom.IsSoftlist ||
            platform.EndsWith("-SL", StringComparison.OrdinalIgnoreCase) ||
            platform.Contains("Softlist", StringComparison.OrdinalIgnoreCase);

        string baseKey;
        if ((isMamePlatform || isSoftlistPlatform) && !string.IsNullOrWhiteSpace(mameName))
            baseKey = string.Concat("MAME_NAME\u001F", platform, "\u001F", mameName);
        else if (!string.IsNullOrWhiteSpace(rom.RomFileName))
            baseKey = string.Concat("FILE\u001F", platform, "\u001F", rom.RomFileName, "\u001F", rom.RomPath ?? string.Empty);
        else
            baseKey = string.Concat("FALLBACK\u001F", platform, "\u001F", rom.RomPath ?? string.Empty, "\u001F", rom.RomName ?? string.Empty);

        string role = rom.IsGroupParent ? "GROUP_PARENT" : rom.IsGroupChild ? "GROUP_CHILD" : "NORMAL";
        return string.Concat(baseKey, "\u001FROLE\u001F", role);
    }

    private static object? ConvertColumnValue(string value, Type propertyType, Dictionary<string, long[]> jsonDeserializeStats)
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
            return DeserializeJsonWithDiagnostics(JsonSerializer.Serialize(value), typeof(object), value.Length, jsonDeserializeStats);
        }

        // 數值欄位在多欄位表內保存為 invariant JSON 數字；
        // Emulator、集合及其他複合型別保存為 JSON 物件/陣列文字。
        return DeserializeJsonWithDiagnostics(value, targetType, value.Length, jsonDeserializeStats);
    }

    private static object? DeserializeJsonWithDiagnostics(string json, Type targetType, int inputChars, Dictionary<string, long[]> stats)
    {
        long start = Stopwatch.GetTimestamp();
        object? result = JsonSerializer.Deserialize(json, targetType);
        long elapsed = Stopwatch.GetTimestamp() - start;
        string typeName = targetType.FullName ?? targetType.Name;
        if (!stats.TryGetValue(typeName, out long[]? values))
        {
            // count, total ticks, max ticks, max input chars, and four length buckets
            values = new long[8];
            stats[typeName] = values;
        }
        values[0]++;
        values[1] += elapsed;
        if (elapsed > values[2])
        {
            values[2] = elapsed;
            values[3] = inputChars;
        }
        values[inputChars < 64 ? 4 : inputChars < 256 ? 5 : inputChars < 1024 ? 6 : 7]++;
        return result;
    }

}