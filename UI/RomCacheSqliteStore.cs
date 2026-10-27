using Microsoft.Data.Sqlite;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace QuickPlayCSharp.Data;

/// <summary>
/// ROM 快取 SQLite 唯一儲存層。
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

    /// <summary>
    /// 將目前 ROM 快取同步至 SQLite，但只 INSERT/UPDATE/DELETE 有差異的資料列。
    /// RowId 是 SQLite 內部列識別；每次同步先由既有資料重建本次 RowId 對照，
    /// 不要求 GameRom 增加 RowId 欄位。
    /// 一般平台以 Platform + RomFileName + RomPath 區分清單項目，允許相同
    /// RomFileName 出現在不同路徑；MAME/Softlist 以 Platform + MameName 識別。
    /// </summary>
    public static int SyncFromJsonArray(string sqlitePath, string jsonArray)
    {
        using var document = JsonDocument.Parse(jsonArray);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("ROM 快取來源必須是 JSON Array。");
        var items = document.RootElement.EnumerateArray().Select(item => item.GetRawText()).ToList();
        return SyncFromJsonItems(sqlitePath, items);
    }

    /// <summary>
    /// 以逐筆 JSON payload 同步 SQLite。呼叫端不需要先建立整份 JSON Array 字串。
    /// SQLite 仍以 RowId 執行差異列的 INSERT/UPDATE/DELETE，並以單一交易提交。
    /// </summary>
    public static int SyncFromJsonItems(string sqlitePath, IReadOnlyList<string> jsonItems)
    {
        if (jsonItems == null) throw new ArgumentNullException(nameof(jsonItems));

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
            // journal_mode 在資料庫建立時已設定；每次同步都重新切換模式會增加額外成本。
            // FULL synchronous 仍保留，確保每次交易提交的耐久性。
            pragmas.CommandText = "PRAGMA synchronous=FULL; PRAGMA temp_store=MEMORY;";
            pragmas.ExecuteNonQuery();
        }
        using (var schema = connection.CreateCommand())
        {
            schema.CommandText = @"
CREATE TABLE IF NOT EXISTS DatabaseInfo (Key TEXT PRIMARY KEY NOT NULL, Value TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS RomCache (RowId INTEGER PRIMARY KEY AUTOINCREMENT, SortOrder INTEGER NOT NULL, RomJson TEXT NOT NULL);
CREATE INDEX IF NOT EXISTS IX_RomCache_SortOrder ON RomCache(SortOrder);";
            schema.ExecuteNonQuery();
        }

        var desiredBuildTimer = Stopwatch.StartNew();
        var desired = new List<(string Key, int SortOrder, string Json)>();
        var desiredOccurrences = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var desiredBaseKeyCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int desiredMissingFileNameCount = 0;
        int desiredFallbackKeyCount = 0;
        int sortOrder = 0;
        foreach (string json in jsonItems)
        {
            using var itemDocument = JsonDocument.Parse(json);
            JsonElement item = itemDocument.RootElement;
            if (item.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"ROM 快取第 {sortOrder + 1} 筆不是 JSON Object。");
            string baseKey = BuildIdentityKey(item);
            desiredOccurrences.TryGetValue(baseKey, out int occurrence);
            desiredOccurrences[baseKey] = occurrence + 1;
            desiredBaseKeyCounts.TryGetValue(baseKey, out int baseKeyCount);
            desiredBaseKeyCounts[baseKey] = baseKeyCount + 1;
            if (string.IsNullOrWhiteSpace(GetString(item, "RomFileName"))) desiredMissingFileNameCount++;
            if (baseKey.StartsWith("FALLBACK\u001F", StringComparison.OrdinalIgnoreCase)) desiredFallbackKeyCount++;
            desired.Add(($"{baseKey}\u001F#{occurrence}", sortOrder++, json));
        }
        desiredBuildTimer.Stop();

        var existing = new List<(long RowId, string Key, int SortOrder, string Json)>();
        var readTimer = Stopwatch.StartNew();
        var existingBaseKeyCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int existingMissingFileNameCount = 0;
        int existingFallbackKeyCount = 0;
        using (var read = connection.CreateCommand())
        {
            read.CommandText = "SELECT RowId, SortOrder, RomJson FROM RomCache ORDER BY SortOrder, RowId;";
            using var reader = read.ExecuteReader();
            var existingOccurrences = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            while (reader.Read())
            {
                long rowId = reader.GetInt64(0);
                int oldOrder = reader.GetInt32(1);
                string oldJson = reader.GetString(2);
                using var oldDoc = JsonDocument.Parse(oldJson);
                string baseKey = BuildIdentityKey(oldDoc.RootElement);
                existingOccurrences.TryGetValue(baseKey, out int occurrence);
                existingOccurrences[baseKey] = occurrence + 1;
                existingBaseKeyCounts.TryGetValue(baseKey, out int baseKeyCount);
                existingBaseKeyCounts[baseKey] = baseKeyCount + 1;
                if (string.IsNullOrWhiteSpace(GetString(oldDoc.RootElement, "RomFileName"))) existingMissingFileNameCount++;
                if (baseKey.StartsWith("FALLBACK\u001F", StringComparison.OrdinalIgnoreCase)) existingFallbackKeyCount++;
                existing.Add((rowId, $"{baseKey}\u001F#{occurrence}", oldOrder, oldJson));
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
            !string.Equals(old.Json, item.Json, StringComparison.Ordinal));
        int unchangedCandidates = desired.Count - insertCandidates - updateCandidates;

        // 診斷每次同步的所有 UpdateCandidate 欄位分布，避免只看前 20 筆樣本而誤判。
        var changedFieldCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in desired)
        {
            if (!existingByKey.TryGetValue(item.Key, out var old) ||
                string.Equals(old.Json, item.Json, StringComparison.Ordinal))
                continue;

            string fields = GetChangedJsonFields(old.Json, item.Json);
            if (fields.StartsWith("<", StringComparison.Ordinal))
            {
                changedFieldCounts.TryGetValue(fields, out int diagnosticErrorCount);
                changedFieldCounts[fields] = diagnosticErrorCount + 1;
                continue;
            }

            foreach (string field in fields.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                changedFieldCounts.TryGetValue(field, out int count);
                changedFieldCounts[field] = count + 1;
            }
        }

        string changedFieldSummary = changedFieldCounts.Count == 0
            ? "<none>"
            : string.Join(";", changedFieldCounts.OrderByDescending(pair => pair.Value)
                .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .Select(pair => $"{pair.Key}:{pair.Value}"));

        int desiredDuplicateIdentityGroups = desiredBaseKeyCounts.Count(pair => pair.Value > 1);
        int existingDuplicateIdentityGroups = existingBaseKeyCounts.Count(pair => pair.Value > 1);
        int desiredDuplicateIdentityRows = desiredBaseKeyCounts.Where(pair => pair.Value > 1).Sum(pair => pair.Value - 1);
        int existingDuplicateIdentityRows = existingBaseKeyCounts.Where(pair => pair.Value > 1).Sum(pair => pair.Value - 1);
        compareTimer.Stop();

        Debug.WriteLine($"[RomCacheP0] Stage=CompareSummary; InputRows={jsonItems.Count}; ExistingRows={existing.Count}; DesiredRows={desired.Count}; InsertCandidates={insertCandidates}; UpdateCandidates={updateCandidates}; DeleteCandidates={deleteCandidates}; UnchangedCandidates={unchangedCandidates}; ChangedFieldCounts=[{changedFieldSummary}]; DesiredDuplicateIdentityGroups={desiredDuplicateIdentityGroups}; DesiredDuplicateIdentityRows={desiredDuplicateIdentityRows}; ExistingDuplicateIdentityGroups={existingDuplicateIdentityGroups}; ExistingDuplicateIdentityRows={existingDuplicateIdentityRows}; DesiredMissingRomFileName={desiredMissingFileNameCount}; ExistingMissingRomFileName={existingMissingFileNameCount}; DesiredFallbackKeys={desiredFallbackKeyCount}; ExistingFallbackKeys={existingFallbackKeyCount}; BuildDesiredMs={desiredBuildTimer.ElapsedMilliseconds}; ReadExistingMs={readTimer.ElapsedMilliseconds}; CompareMs={compareTimer.ElapsedMilliseconds}");

        foreach (var pair in desiredBaseKeyCounts.Where(pair => pair.Value > 1).Take(10))
            Debug.WriteLine($"[RomCacheP0] Stage=DuplicateDesiredIdentity; Count={pair.Value}; Identity={pair.Key}");
        foreach (var pair in existingBaseKeyCounts.Where(pair => pair.Value > 1).Take(10))
            Debug.WriteLine($"[RomCacheP0] Stage=DuplicateExistingIdentity; Count={pair.Value}; Identity={pair.Key}");

        bool hasRowChanges = deleteCandidates > 0 || insertCandidates > 0 || updateCandidates > 0;
        if (!hasRowChanges && existing.Count == desired.Count)
        {
            Debug.WriteLine($"[RomCacheSqliteWrite] Result=NoChange; InputRows={jsonItems.Count}; ExistingRows={existing.Count}; DesiredRows={desired.Count}; Insert=0; Update=0; Delete=0; ElapsedMs={syncTimer.ElapsedMilliseconds}");
            Debug.WriteLine($"[RomCacheP0] Stage=TimingSummary; TotalMs={syncTimer.ElapsedMilliseconds}; BuildDesiredMs={desiredBuildTimer.ElapsedMilliseconds}; ReadExistingMs={readTimer.ElapsedMilliseconds}; CompareMs={compareTimer.ElapsedMilliseconds}; SqlWriteAndMetadataMs=0; CommitMs=0; Note=TotalIncludesConnectionOpenAndSchemaSetup");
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
            update.CommandText = "UPDATE RomCache SET SortOrder = $order, RomJson = $json WHERE RowId = $rowId;";
            var orderParam = update.Parameters.Add("$order", SqliteType.Integer);
            var jsonParam = update.Parameters.Add("$json", SqliteType.Text);
            var rowParam = update.Parameters.Add("$rowId", SqliteType.Integer);
            foreach (var item in desired)
            {
                if (!existingByKey.TryGetValue(item.Key, out var old)) continue;
                // 不因清單位置的小幅變動而重寫未變更的 ROM。GPC 載入後仍會依 SortWeight 排序；
                // 只有 RomJson 真正改變時，才一併更新該列的 SortOrder。
                if (string.Equals(old.Json, item.Json, StringComparison.Ordinal)) continue;
                if (updateDiffSamples < 20)
                {
                    Debug.WriteLine($"[RomCacheP0] Stage=UpdateCandidate; Identity={item.Key}; RowId={old.RowId}; OldSortOrder={old.SortOrder}; NewSortOrder={item.SortOrder}; ChangedFields={GetChangedJsonFields(old.Json, item.Json)}; FieldValues={DescribeChangedDiagnosticValues(old.Json, item.Json)}; Old={DescribeRomJson(old.Json)}; New={DescribeRomJson(item.Json)}");
                    updateDiffSamples++;
                }
                orderParam.Value = item.SortOrder;
                jsonParam.Value = item.Json;
                rowParam.Value = old.RowId;
                update.ExecuteNonQuery();
                changedCount++;
                updateCount++;
            }
        }

        using (var insert = connection.CreateCommand())
        {
            insert.Transaction = transaction;
            insert.CommandText = "INSERT INTO RomCache (SortOrder, RomJson) VALUES ($order, $json);";
            var orderParam = insert.Parameters.Add("$order", SqliteType.Integer);
            var jsonParam = insert.Parameters.Add("$json", SqliteType.Text);
            foreach (var item in desired)
            {
                if (existingByKey.ContainsKey(item.Key)) continue;
                orderParam.Value = item.SortOrder;
                jsonParam.Value = item.Json;
                Debug.WriteLine($"[RomCacheSqliteInsertDiag] Identity={item.Key}; {DescribeRomJson(item.Json)}");
                insert.ExecuteNonQuery();
                changedCount++;
                insertCount++;
            }
        }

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
        Debug.WriteLine($"[RomCacheSqliteWrite] Result=Committed; InputRows={jsonItems.Count}; ExistingRows={existing.Count}; DesiredRows={desired.Count}; Insert={insertCount}; Update={updateCount}; Delete={deleteCount}; ChangedRows={changedCount}; ElapsedMs={syncTimer.ElapsedMilliseconds}");
        Debug.WriteLine($"[RomCacheP0] Stage=TimingSummary; TotalMs={syncTimer.ElapsedMilliseconds}; BuildDesiredMs={desiredBuildTimer.ElapsedMilliseconds}; ReadExistingMs={readTimer.ElapsedMilliseconds}; CompareMs={compareTimer.ElapsedMilliseconds}; SqlWriteAndMetadataMs={sqlWriteTimer.ElapsedMilliseconds}; CommitMs={commitTimer.ElapsedMilliseconds}; Note=TotalIncludesConnectionOpenAndSchemaSetup; UpdateDiffSamples={updateDiffSamples}; UpdateDiffSampleLimit=20");
        return changedCount;
    }

    private static string GetChangedJsonFields(string oldJson, string newJson)
    {
        try
        {
            using var oldDocument = JsonDocument.Parse(oldJson);
            using var newDocument = JsonDocument.Parse(newJson);
            var oldProperties = oldDocument.RootElement.EnumerateObject()
                .ToDictionary(property => property.Name, property => property.Value.GetRawText(), StringComparer.OrdinalIgnoreCase);
            var newProperties = newDocument.RootElement.EnumerateObject()
                .ToDictionary(property => property.Name, property => property.Value.GetRawText(), StringComparer.OrdinalIgnoreCase);
            var names = new HashSet<string>(oldProperties.Keys, StringComparer.OrdinalIgnoreCase);
            names.UnionWith(newProperties.Keys);
            var changed = names.Where(name =>
                !oldProperties.TryGetValue(name, out var oldValue) ||
                !newProperties.TryGetValue(name, out var newValue) ||
                !string.Equals(oldValue, newValue, StringComparison.Ordinal))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .Take(30)
                .ToList();
            return changed.Count == 0 ? "<none: raw JSON differs>" : string.Join(",", changed);
        }
        catch (Exception ex)
        {
            return $"<diff-error:{ex.GetType().Name}>";
        }
    }

    // 對常見群組 / 排序欄位輸出新舊值，直接確認更新是否來自縮排、角色或排序鍵。
    private static string DescribeChangedDiagnosticValues(string oldJson, string newJson)
    {
        try
        {
            using var oldDocument = JsonDocument.Parse(oldJson);
            using var newDocument = JsonDocument.Parse(newJson);
            JsonElement oldItem = oldDocument.RootElement;
            JsonElement newItem = newDocument.RootElement;
            string[] fields =
            {
                "DisplayMargin", "ForceShowChildIcon", "IsGroupParent", "IsGroupChild",
                "GroupId", "ParentGroupName", "IsVisibleOnList", "IsGroupExpanded",
                "SortWeight", "SortGameType", "SortLanguage", "SortPublishYear",
                "SortCompany", "SortPlatform", "SortMaxPlayers", "SortRomPath",
                "SortIs18Plus", "SortEmulator", "SortParameters", "SortTotalPlayTimeSeconds",
                "SortIsCompleted", "SortComment", "SortAlternativeName"
            };

            var changedValues = new List<string>();
            foreach (string field in fields)
            {
                string oldValue = GetPropertyRawValue(oldItem, field);
                string newValue = GetPropertyRawValue(newItem, field);
                if (!string.Equals(oldValue, newValue, StringComparison.Ordinal))
                    changedValues.Add($"{field}=[{oldValue}]->[{newValue}]");
            }
            return changedValues.Count == 0 ? "<none-of-diagnostic-fields>" : string.Join(";", changedValues);
        }
        catch (Exception ex)
        {
            return $"<diagnostic-error:{ex.GetType().Name}>";
        }
    }

    private static string GetPropertyRawValue(JsonElement item, string propertyName)
    {
        if (!TryGetPropertyIgnoreCase(item, propertyName, out JsonElement value))
            return "<missing>";
        return value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? "<null>"
            : value.GetRawText();
    }

    private static string DescribeRomJson(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var item = doc.RootElement;
            return $"Platform={GetString(item, "Platform")}; RomName={GetString(item, "RomName")}; RomFileName={GetString(item, "RomFileName")}; RomPath={GetString(item, "RomPath")}; MameName={GetString(item, "MameName")}; IsGroupParent={GetBoolean(item, "IsGroupParent")}; IsGroupChild={GetBoolean(item, "IsGroupChild")}; GroupId={GetString(item, "GroupId")}";
        }
        catch (Exception ex)
        {
            return $"DescriptionError={ex.GetType().Name}:{ex.Message}";
        }
    }

    private static string BuildIdentityKey(JsonElement item)
    {
        string platform = GetString(item, "Platform");
        string mameName = GetString(item, "MameName");
        bool isMamePlatform =
            string.Equals(platform, "Arcade", StringComparison.OrdinalIgnoreCase) ||
            platform.Contains("MAME", StringComparison.OrdinalIgnoreCase);
        bool isSoftlistPlatform = GetBoolean(item, "IsSoftlist") ||
            platform.EndsWith("-SL", StringComparison.OrdinalIgnoreCase) ||
            platform.Contains("Softlist", StringComparison.OrdinalIgnoreCase);

        string baseKey;
        // MAME/Arcade 與 Softlist 先以 Platform + MameName 識別遊戲，
        // 再加入群組角色，避免 parent 與 anchor child 因相同遊戲識別鍵而互相配錯。
        if ((isMamePlatform || isSoftlistPlatform) && !string.IsNullOrWhiteSpace(mameName))
        {
            baseKey = string.Concat("MAME_NAME\u001F", platform, "\u001F", mameName);
        }
        else
        {
            string romFileName = GetString(item, "RomFileName");
            string romPath = GetString(item, "RomPath");
            if (!string.IsNullOrWhiteSpace(romFileName))
            {
                baseKey = string.Concat("FILE\u001F", platform, "\u001F", romFileName, "\u001F", romPath);
            }
            else
            {
                // 舊快取資料若沒有 RomFileName，退回路徑/遊戲名稱，避免不同列被錯誤合併。
                baseKey = string.Concat("FALLBACK\u001F", platform, "\u001F", romPath, "\u001F", GetString(item, "RomName"));
            }
        }

        // 相同遊戲可能同時以群組 parent 與 anchor child 出現；兩者的 Platform、
        // MameName 或 RomFileName/RomPath 都可能相同，因此角色必須是識別鍵的一部分。
        // 其他同角色重複項目仍保留既有 occurrence 配對機制。
        string role = GetBoolean(item, "IsGroupParent")
            ? "GROUP_PARENT"
            : GetBoolean(item, "IsGroupChild")
                ? "GROUP_CHILD"
                : "NORMAL";
        return string.Concat(baseKey, "\u001FROLE\u001F", role);
    }

    private static string GetString(JsonElement item, string propertyName)
    {
        if (!TryGetPropertyIgnoreCase(item, propertyName, out var value) || value.ValueKind == JsonValueKind.Null)
            return string.Empty;
        return value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : value.ToString();
    }

    private static bool GetBoolean(JsonElement item, string propertyName)
    {
        if (!TryGetPropertyIgnoreCase(item, propertyName, out var value)) return false;
        return value.ValueKind == JsonValueKind.True ||
            (value.ValueKind == JsonValueKind.String && bool.TryParse(value.GetString(), out bool parsed) && parsed);
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement item, string propertyName, out JsonElement value)
    {
        foreach (JsonProperty property in item.EnumerateObject())
        {
            if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }
        value = default;
        return false;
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
