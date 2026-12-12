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

    // 啟動前先以順序讀取方式預熱 SQLite 主資料庫與 WAL，讓 Windows
    // 將檔案頁面放入系統檔案快取，避免 HDD 冷啟動時 quick_check 產生大量隨機讀取。
    // 使用固定大小緩衝區，不將整個資料庫載入 Managed Heap；預讀失敗只記錄警告，
    // 不阻止後續 SQLite 驗證，實際資料一致性仍由 SQLite 自己負責。
    public static void PreloadDatabaseFilesForStartup(string databasePath)
    {
        var totalTimer = Stopwatch.StartNew();
        long totalBytes = 0;
        int successCount = 0;
        int failureCount = 0;
        string[] paths = { databasePath, databasePath + "-wal" };

        foreach (string path in paths)
        {
            if (!File.Exists(path))
                continue;

            var fileTimer = Stopwatch.StartNew();
            long bytesRead = 0;
            try
            {
                // 允許 SQLite 以正常分享模式開啟資料庫；預讀本身不取得寫入鎖。
                using var stream = new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete,
                    bufferSize: 4 * 1024 * 1024,
                    options: FileOptions.SequentialScan);
                byte[] buffer = new byte[4 * 1024 * 1024];
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                    bytesRead += read;

                totalBytes += bytesRead;
                successCount++;
                double mb = bytesRead / 1024d / 1024d;
                double mbPerSecond = fileTimer.Elapsed.TotalSeconds > 0
                    ? mb / fileTimer.Elapsed.TotalSeconds
                    : 0;
                QuickPlayCSharp.UI.GpcDebug.WriteLine(
                    $"[GPC-PERF][SqlitePreload] file={Path.GetFileName(path)}; status=Completed; bytes={bytesRead}; elapsedMs={fileTimer.ElapsedMilliseconds}; throughputMBps={mbPerSecond:F2}");
            }
            catch (Exception ex)
            {
                failureCount++;
                QuickPlayCSharp.UI.GpcDebug.WriteLine(
                    $"[GPC-PERF][SqlitePreload] file={Path.GetFileName(path)}; status=Failed; bytesRead={bytesRead}; elapsedMs={fileTimer.ElapsedMilliseconds}; type={ex.GetType().FullName}; message={ex.Message}");
            }
        }

        QuickPlayCSharp.UI.GpcDebug.WriteLine(
            $"[GPC-PERF][SqlitePreloadTotal] totalBytes={totalBytes}; elapsedMs={totalTimer.ElapsedMilliseconds}; successFiles={successCount}; failedFiles={failureCount}");
    }

    // 正常啟動使用 quick_check(1) 做快速結構驗證；建立、遷移、備份等
    // 資料庫生命週期操作仍使用完整 integrity_check。
    public static bool IsValidDatabase(string path, bool fullIntegrityCheck = true)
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

                validationStage = fullIntegrityCheck ? "IntegrityCheck" : "QuickCheck";
                stageTimer.Restart();
                using (var integrity = connection.CreateCommand())
                {
                    // quick_check(1) 仍檢查資料庫頁面與 B-tree 結構，
                    // 但省略完整 integrity_check 中較昂貴的索引一致性交叉檢查。
                    // 正常啟動採快速檢查；建立／遷移／備份等重要操作保留完整檢查。
                    integrity.CommandText = fullIntegrityCheck
                        ? "PRAGMA integrity_check;"
                        : "PRAGMA quick_check(1);";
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
                    $"[GPC-PERF][SqliteValidationDetail] totalMs={validationTimer.ElapsedMilliseconds}; validationMode={(fullIntegrityCheck ? "FullIntegrityCheck" : "QuickCheck")}; databaseFileBytes={databaseFileBytes}; connectionOpenMs={connectionOpenMs}; integrityCheckMs={integrityCheckMs}; schemaVersionMs={schemaVersionMs}; romCountMs={romCountMs}; metadataCountMs={metadataCountMs}; matchingFirstChanceExceptions={matchingFirstChanceExceptions}; finalStage={validationStage}");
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
        // 批次新增／更新共用完整 F_* Schema，避免逐筆寫入時反覆查詢或 ALTER TABLE。
        EnsureAllRomColumns(connection);
        List<(string PropertyName, string ColumnName)> fieldColumns = GetRomFieldColumns(connection);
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
        foreach (var item in updates)
        {
            Dictionary<string, string?> desiredFields = BuildObjectFields(item.Rom);
            Dictionary<string, string?> existingFields = ReadRomFieldsByRowId(connection, transaction, item.RowId, fieldColumns);
            Dictionary<string, string?> changedFields = GetChangedRomFields(existingFields, desiredFields, fieldColumns);
            int affected = UpdateRomRow(connection, transaction, item.RowId, item.SortOrder, changedFields, fieldColumns);
            changed += affected;
        }
        foreach (var item in inserts)
        {
            long insertedRowId = InsertRomRow(connection, transaction, item.SortOrder, BuildObjectFields(item.Rom), fieldColumns);
            insertedRowIds.Add(insertedRowId);
            changed++;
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
    private static List<(string PropertyName, string ColumnName)> GetRomFieldColumns(SqliteConnection connection)
    {
        var columns = new List<(string PropertyName, string ColumnName)>();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA table_info(RomCache);";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            string column = reader.GetString(1);
            if (column.StartsWith("F_", StringComparison.OrdinalIgnoreCase))
                columns.Add((column.Substring(2), column));
        }
        return columns;
    }

    private static Dictionary<string, string?> ReadRomFieldsByRowId(SqliteConnection connection, SqliteTransaction transaction,
        long rowId, IReadOnlyList<(string PropertyName, string ColumnName)> fieldColumns)
    {
        var fields = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (fieldColumns.Count == 0) return fields;
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        string selected = string.Join(", ", fieldColumns.Select(x => QuoteIdentifier(x.ColumnName)));
        command.CommandText = $"SELECT {selected} FROM RomCache WHERE RowId = $rowId LIMIT 1;";
        command.Parameters.AddWithValue("$rowId", rowId);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return fields;
        for (int i = 0; i < fieldColumns.Count; i++)
            fields[fieldColumns[i].PropertyName] = reader.IsDBNull(i)
                ? null
                : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture);
        return fields;
    }

    private static Dictionary<string, string?> GetChangedRomFields(
        IReadOnlyDictionary<string, string?> existingFields,
        IReadOnlyDictionary<string, string?> desiredFields,
        IReadOnlyList<(string PropertyName, string ColumnName)> fieldColumns)
    {
        var changed = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var column in fieldColumns)
        {
            existingFields.TryGetValue(column.PropertyName, out string? oldValue);
            desiredFields.TryGetValue(column.PropertyName, out string? newValue);
            if (!string.Equals(oldValue, newValue, StringComparison.Ordinal))
                changed[column.PropertyName] = newValue;
        }
        return changed;
    }

    private static long InsertRomRow(SqliteConnection connection, SqliteTransaction transaction, int sortOrder,
        IReadOnlyDictionary<string, string?> fields,
        IReadOnlyList<(string PropertyName, string ColumnName)> fieldColumns)
    {
        var columns = new List<string> { "SortOrder" };
        columns.AddRange(fieldColumns.Select(x => QuoteIdentifier(x.ColumnName)));
        var parameterNames = new List<string> { "$order" };
        for (int i = 0; i < fieldColumns.Count; i++) parameterNames.Add("$f" + i.ToString(CultureInfo.InvariantCulture));

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"INSERT INTO RomCache ({string.Join(", ", columns)}) VALUES ({string.Join(", ", parameterNames)});";
        command.Parameters.AddWithValue("$order", sortOrder);
        for (int i = 0; i < fieldColumns.Count; i++)
        {
            fields.TryGetValue(fieldColumns[i].PropertyName, out string? value);
            command.Parameters.AddWithValue(parameterNames[i + 1], (object?)value ?? DBNull.Value);
        }
        command.ExecuteNonQuery();
        using var rowIdCommand = connection.CreateCommand();
        rowIdCommand.Transaction = transaction;
        rowIdCommand.CommandText = "SELECT last_insert_rowid();";
        return Convert.ToInt64(rowIdCommand.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static int UpdateRomRow(SqliteConnection connection, SqliteTransaction transaction, long rowId, int sortOrder,
        IReadOnlyDictionary<string, string?> changedFields,
        IReadOnlyList<(string PropertyName, string ColumnName)> fieldColumns)
    {
        var assignments = new List<string> { "SortOrder = $order" };
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$order", sortOrder);
        int parameterIndex = 0;
        foreach (var column in fieldColumns)
        {
            if (!changedFields.TryGetValue(column.PropertyName, out string? value)) continue;
            string parameterName = "$f" + parameterIndex.ToString(CultureInfo.InvariantCulture);
            parameterIndex++;
            assignments.Add($"{QuoteIdentifier(column.ColumnName)} = {parameterName}");
            command.Parameters.AddWithValue(parameterName, (object?)value ?? DBNull.Value);
        }
        command.Parameters.AddWithValue("$rowId", rowId);
        command.CommandText = "UPDATE RomCache SET " + string.Join(", ", assignments) + " WHERE RowId = $rowId;";
        return command.ExecuteNonQuery();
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
            (old.SortOrder != item.SortOrder || !AreFieldsEqual(old.Fields, item.Fields)));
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

        {
            foreach (var item in desired)
            {
                if (!existingByKey.TryGetValue(item.Key, out var old)) continue;
                // 只更新實際變更的 F_* 欄位；SortOrder 獨立比對，確保資料庫順序與完整快照一致。
                Dictionary<string, string?> changedFields = GetChangedRomFields(old.Fields, item.Fields, existingFieldColumns);
                if (old.SortOrder == item.SortOrder && changedFields.Count == 0) continue;

                if (updateDiffSamples < 120 && changedFields.Count > 0)
                {
                    updateDiffSamples++;

                    var changedFieldDescriptions = new List<string>();

                    foreach (var field in item.Fields)
                    {
                        old.Fields.TryGetValue(field.Key, out var oldValue);

                        if (!string.Equals(
                                oldValue ?? string.Empty,
                                field.Value ?? string.Empty,
                                StringComparison.Ordinal))
                        {
                            changedFieldDescriptions.Add(
                                $"{field.Key}: [{oldValue ?? "<null>"}] -> [{field.Value ?? "<null>"}]");
                        }
                    }

                    foreach (var field in old.Fields)
                    {
                        if (item.Fields.ContainsKey(field.Key))
                            continue;

                        if (!string.IsNullOrEmpty(field.Value))
                        {
                            changedFieldDescriptions.Add(
                                $"{field.Key}: [{field.Value}] -> <missing>");
                        }
                    }

                    QuickPlayCSharp.UI.GpcDebug.WriteLine(
                        $"[GPC-SQLITE-DIFF] key={item.Key}; " +
                        $"oldSortOrder={old.SortOrder}; newSortOrder={item.SortOrder}; " +
                        $"fields={string.Join(" || ", changedFieldDescriptions)}");
                }

                UpdateRomRow(connection, transaction, old.RowId, item.SortOrder, changedFields, existingFieldColumns);
                changedCount++;
                updateCount++;
            }
        }

        foreach (var item in desired)
        {
            if (existingByKey.ContainsKey(item.Key)) continue;
            InsertRomRow(connection, transaction, item.SortOrder, item.Fields, existingFieldColumns);
            changedCount++;
            insertCount++;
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
        // MameName 是跨平台的遊戲內部識別名稱。同一個 ZIP 可包含多個遊戲，
        // 因此不能只用 RomFileName / RomPath 區分；MameName 不同即為不同遊戲。
        string baseKey;
        if (!string.IsNullOrWhiteSpace(mameName))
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

        string[] identityProperties = { "Platform", "MameName", "IsSoftlist", "RaineCheckStatus", "RomFileName", "RomPath", "RomName", "IsGroupParent", "IsGroupChild" };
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
            // 必須與 BuildIdentityKey / BuildLoadedRomIdentityKey 完全一致：
            // 所有平台一律優先使用 MameName，支援同一 ZIP 內的多個遊戲。
            string baseKey;
            if (!string.IsNullOrWhiteSpace(mameName))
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
        long schemaScanMs = 0;
        long selectBuildMs = 0;
        long executeReaderMs = 0;

        var phaseTimer = Stopwatch.StartNew();
        using var connection = new SqliteConnection(ConnectionString(sqlitePath, readOnly: true));
        connection.Open();
        connectionOpenMs = phaseTimer.ElapsedMilliseconds;

        // 啟動時只建立一次欄位對應與 setter delegate，避免每筆 ROM 都執行 PropertyInfo.SetValue。
        // 編譯後的 setter 直接呼叫 GameRom 屬性 setter，並保留原本的欄位名稱對應規則。
        phaseTimer.Restart();
        var properties = typeof(GameRom)
            .GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(p => p.CanWrite && p.SetMethod != null && p.SetMethod.IsPublic && p.GetIndexParameters().Length == 0)
            .ToDictionary(p => p.Name, p => p, StringComparer.OrdinalIgnoreCase);

        var mappedColumns = new List<(string ColumnName, Type PropertyType, Action<GameRom, object?>? Setter, Action<GameRom, string?>? StringSetter, Func<string, object?> Converter, bool AssignNull)>();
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
                {
                    Action<GameRom, object?>? setter = null;
                    Action<GameRom, string?>? stringSetter = null;

                    try
                    {
                        var romParameter = System.Linq.Expressions.Expression.Parameter(typeof(GameRom), "rom");

                        if (property.PropertyType == typeof(string))
                        {
                            // 字串欄位佔 ROM Cache 的大多數：使用強型別 setter，
                            // 避免每筆資料都經過 object boxing / unboxing。
                            var valueParameter = System.Linq.Expressions.Expression.Parameter(typeof(string), "value");
                            var call = System.Linq.Expressions.Expression.Call(
                                romParameter,
                                property.SetMethod!,
                                valueParameter);
                            stringSetter = System.Linq.Expressions.Expression
                                .Lambda<Action<GameRom, string?>>(call, romParameter, valueParameter)
                                .Compile();
                        }
                        else
                        {
                            var valueParameter = System.Linq.Expressions.Expression.Parameter(typeof(object), "value");
                            var call = System.Linq.Expressions.Expression.Call(
                                romParameter,
                                property.SetMethod!,
                                System.Linq.Expressions.Expression.Convert(valueParameter, property.PropertyType));
                            setter = System.Linq.Expressions.Expression
                                .Lambda<Action<GameRom, object?>>(call, romParameter, valueParameter)
                                .Compile();
                        }
                    }
                    catch
                    {
                        // 少數執行環境若無法編譯動態 setter，退回反射，優先確保相容性。
                        if (property.PropertyType == typeof(string))
                            stringSetter = (rom, value) => property.SetValue(rom, value);
                        else
                            setter = (rom, value) => property.SetValue(rom, value);
                    }

                    // 欄位型別在 Schema 掃描時已知：預先建立專用 Converter 與 NULL 處理旗標，
                    // 避免每筆 ROM、每個欄位都重新執行 Nullable / 型別分支判斷。
                    Func<string, object?> converter = CreateColumnConverter(property.PropertyType);
                    bool assignNull = !property.PropertyType.IsValueType ||
                        Nullable.GetUnderlyingType(property.PropertyType) != null;
                    mappedColumns.Add((columnName, property.PropertyType, setter, stringSetter, converter, assignNull));
                }
            }
        }
        schemaScanMs = phaseTimer.ElapsedMilliseconds;

        if (mappedColumns.Count == 0)
        {
            phaseTimer.Restart();
            using var countCommand = connection.CreateCommand();
            countCommand.CommandText = "SELECT COUNT(*) FROM RomCache;";
            long rowCountFromDatabase = Convert.ToInt64(countCommand.ExecuteScalar(), CultureInfo.InvariantCulture);
            long rowCountCheckMs = phaseTimer.ElapsedMilliseconds;
            if (rowCountFromDatabase > 0)
                throw new InvalidDataException("rom_data.sqlite3 缺少必要的 F_* 多欄位結構，已停止載入。");

            QuickPlayCSharp.UI.GpcDebug.WriteLine(
                $"[GPC-PERF][SqliteReadItemsDetail] totalMs={totalTimer.ElapsedMilliseconds}; " +
                $"connectionOpenMs={connectionOpenMs}; schemaScanMs={schemaScanMs}; mappedColumns=0; " +
                $"rowCountCheckMs={rowCountCheckMs}; rowCount=0");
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

        var result = new List<LoadedRomCacheItem>(4096);
        int rowCount = 0;
        long readRowTicks = 0;
        long mapFieldsTicks = 0;
        long identityKeyTicks = 0;
        int gc0Before = GC.CollectionCount(0);
        int gc1Before = GC.CollectionCount(1);
        int gc2Before = GC.CollectionCount(2);
        long gcPauseBeforeMs = GetTotalGcPauseDurationMs();

        while (true)
        {
            long rowStart = Stopwatch.GetTimestamp();
            bool hasRow = reader.Read();
            readRowTicks += Stopwatch.GetTimestamp() - rowStart;
            if (!hasRow)
                break;

            rowCount++;
            long rowId = reader.GetInt64(0);
            int sortOrder = reader.GetInt32(1);
            var rom = new GameRom();

            long mapStart = Stopwatch.GetTimestamp();
            for (int i = 0; i < mappedColumns.Count; i++)
            {
                var mappedColumn = mappedColumns[i];
                int ordinal = i + 2;
                if (reader.IsDBNull(ordinal))
                {
                    if (mappedColumn.StringSetter != null)
                        mappedColumn.StringSetter(rom, null);
                    else if (mappedColumn.AssignNull)
                        mappedColumn.Setter!(rom, null);
                    continue;
                }

                if (mappedColumn.StringSetter != null)
                {
                    // F_* 欄位在資料庫結構中宣告為 TEXT；字串欄位直接讀取，
                    // 不再經過 GetValue、Convert.ToString 與 object 型別 setter。
                    mappedColumn.StringSetter(rom, reader.GetString(ordinal));
                }
                else
                {
                    string value = Convert.ToString(reader.GetValue(ordinal), CultureInfo.InvariantCulture) ?? string.Empty;
                    object? converted = mappedColumn.Converter(value);
                    mappedColumn.Setter!(rom, converted);
                }
            }
            mapFieldsTicks += Stopwatch.GetTimestamp() - mapStart;

            long identityStart = Stopwatch.GetTimestamp();
            string identityKey = BuildLoadedRomIdentityKey(rom);
            identityKeyTicks += Stopwatch.GetTimestamp() - identityStart;

            result.Add(new LoadedRomCacheItem
            {
                Rom = rom,
                RowId = rowId,
                SortOrder = sortOrder,
                IdentityKey = identityKey
            });
        }

        double ticksToMs = 1000.0 / Stopwatch.Frequency;
        long readRowMs = (long)Math.Round(readRowTicks * ticksToMs);
        long mapFieldsMs = (long)Math.Round(mapFieldsTicks * ticksToMs);
        long identityKeyMs = (long)Math.Round(identityKeyTicks * ticksToMs);
        long gcPauseAfterMs = GetTotalGcPauseDurationMs();

        QuickPlayCSharp.UI.GpcDebug.WriteLine(
            $"[GPC-PERF][SqliteReadItemsDetail] totalMs={totalTimer.ElapsedMilliseconds}; " +
            $"connectionOpenMs={connectionOpenMs}; schemaScanMs={schemaScanMs}; mappedColumns={mappedColumns.Count}; " +
            $"selectBuildMs={selectBuildMs}; executeReaderMs={executeReaderMs}; readRowMs={readRowMs}; " +
            $"mapFieldsMs={mapFieldsMs}; identityKeyMs={identityKeyMs}; rowCount={rowCount}; " +
            $"mappedColumnsPerRow={mappedColumns.Count}; setters=compiled; " +
            $"rowsPerSecond={(totalTimer.Elapsed.TotalSeconds > 0 ? (int)(rowCount / totalTimer.Elapsed.TotalSeconds) : 0)}");
        QuickPlayCSharp.UI.GpcDebug.WriteLine(
            $"[GPC-PERF][SqliteReadGcDetail] gen0Collections={GC.CollectionCount(0) - gc0Before}; " +
            $"gen1Collections={GC.CollectionCount(1) - gc1Before}; gen2Collections={GC.CollectionCount(2) - gc2Before}; " +
            $"gcPauseDeltaMs={Math.Max(0, gcPauseAfterMs - gcPauseBeforeMs)}; " +
            $"gcPauseMetricAvailable={IsGcPauseDurationMetricAvailable()}");

        return result;
    }

    private static string BuildLoadedRomIdentityKey(GameRom rom)
    {
        string platform = rom.Platform ?? string.Empty;
        string mameName = rom.MameName ?? string.Empty;
        // MameName is the primary game identity for every platform, not only MAME.
        // Multiple games may legitimately share one ROM archive path.
        string baseKey;
        if (!string.IsNullOrWhiteSpace(mameName))
            baseKey = string.Concat("MAME_NAME\u001F", platform, "\u001F", mameName);
        else if (!string.IsNullOrWhiteSpace(rom.RomFileName))
            baseKey = string.Concat("FILE\u001F", platform, "\u001F", rom.RomFileName, "\u001F", rom.RomPath ?? string.Empty);
        else
            baseKey = string.Concat("FALLBACK\u001F", platform, "\u001F", rom.RomPath ?? string.Empty, "\u001F", rom.RomName ?? string.Empty);

        string role = rom.IsGroupParent ? "GROUP_PARENT" : rom.IsGroupChild ? "GROUP_CHILD" : "NORMAL";
        return string.Concat(baseKey, "\u001FROLE\u001F", role);
    }

    private static Func<string, object?> CreateColumnConverter(Type propertyType)
    {
        // Nullable 的底層型別及轉換分支只在欄位對應階段判斷一次。
        Type targetType = Nullable.GetUnderlyingType(propertyType) ?? propertyType;

        if (targetType == typeof(string))
            return value => value;
        if (targetType == typeof(bool))
            return value => bool.Parse(value);
        if (targetType == typeof(char))
            return value => value.Length == 0 ? '\0' : value[0];
        if (targetType == typeof(Guid))
            return value => Guid.Parse(value);
        if (targetType == typeof(DateTime))
            return value => DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        if (targetType == typeof(DateTimeOffset))
            return value => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        if (targetType == typeof(TimeSpan))
            return value => TimeSpan.Parse(value, CultureInfo.InvariantCulture);
        if (targetType.IsEnum)
        {
            return value =>
            {
                if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long enumNumber))
                    return Enum.ToObject(targetType, enumNumber);
                return Enum.Parse(targetType, value, ignoreCase: true);
            };
        }
        if (targetType == typeof(byte[]))
            return value => Convert.FromBase64String(value);
        if (targetType == typeof(object))
        {
            // object 型別（例如 CoverImagePath）在 SQLite 中以 TEXT 保存；
            // 依原有模型用途將欄位內容保留為字串型 JsonElement。
            return value => JsonSerializer.Deserialize(JsonSerializer.Serialize(value), typeof(object));
        }

        // 數值欄位在多欄位表內保存為 invariant JSON 數字；
        // Emulator、集合及其他複合型別保存為 JSON 物件/陣列文字。
        // targetType 已捕獲於欄位專用 delegate，不再於每筆資料重新判斷型別。
        return value => JsonSerializer.Deserialize(value, targetType);
    }

}