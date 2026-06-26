using QuickPlayCSharp.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

namespace QuickPlayCSharp.Data
{
    public class ConfigRepository
    {
        // 儲存遊戲清單到 JSON 檔案
        public async Task SaveRomListAsync(string filePath, List<GameRom> romList)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                throw new ArgumentException("filePath must be provided.");
            }

            if (romList == null || !romList.Any())
            {
                return;
            }

            var options = new JsonSerializerOptions
            {
                WriteIndented = true // 縮排美化，使 JSON 檔案可讀性更高
            };

            string jsonString = JsonSerializer.Serialize(romList, options);

            await File.WriteAllTextAsync(filePath, jsonString);
        }

        // 從 JSON 檔案載入遊戲清單
        public async Task<List<GameRom>> LoadRomListAsync(string filePath)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                throw new ArgumentException("filePath must be provided.");
            }

            if (!File.Exists(filePath))
            {
                return new List<GameRom>();
            }

            string jsonString = await File.ReadAllTextAsync(filePath);

            try
            {
                var romList = JsonSerializer.Deserialize<List<GameRom>>(jsonString);
                return romList ?? new List<GameRom>();
            }
            catch (JsonException)
            {
                // 如果 JSON 格式不正確，返回空清單
                return new List<GameRom>();
            }
        }
    }
}