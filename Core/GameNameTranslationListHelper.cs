using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace QuickPlayCSharp.Core
{
    /// <summary>
    /// MAME / Raine / FBNeo 共用的遊戲名稱翻譯表 (.lst) 解析器。
    /// 支援 Tab 分隔的 2/3 欄格式，以及 MAME -listfull 的兩欄格式。
    /// </summary>
    public static class GameNameTranslationListHelper
    {
        public static int DetectColumnCount(string listPath)
        {
            if (string.IsNullOrWhiteSpace(listPath) || !File.Exists(listPath))
                return 0;

            int detectedColumns = 0;
            foreach (string line in ReadLines(listPath))
            {
                if (TryParseLine(line, out string[] columns))
                    detectedColumns = Math.Max(detectedColumns, columns.Length);

                if (detectedColumns >= 3)
                    return 3;
            }
            return detectedColumns;
        }

        public static Dictionary<string, string> LoadTranslations(string listPath, int translationColumn)
        {
            var translations = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(listPath) || !File.Exists(listPath))
                return translations;

            foreach (string line in ReadLines(listPath))
            {
                if (!TryParseLine(line, out string[] columns))
                    continue;

                int selectedColumn = Math.Min(Math.Max(1, translationColumn), columns.Length - 1);
                if (selectedColumn < 1)
                    continue;

                string setName = columns[0].Trim().TrimStart('\uFEFF');
                string translatedName = columns[selectedColumn].Trim();
                if (string.IsNullOrWhiteSpace(setName) || string.IsNullOrWhiteSpace(translatedName))
                    continue;

                // 重複 Set Name 保留第一筆，與 MAME 既有行為一致。
                translations.TryAdd(setName, translatedName);
            }

            return translations;
        }

        private static IEnumerable<string> ReadLines(string listPath)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            byte[] bytes = File.ReadAllBytes(listPath);
            Encoding encoding;

            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                encoding = new UTF8Encoding(false, true);
            }
            else
            {
                try
                {
                    _ = new UTF8Encoding(false, true).GetString(bytes);
                    encoding = new UTF8Encoding(false, true);
                }
                catch (DecoderFallbackException)
                {
                    encoding = Encoding.GetEncoding(950);
                }
            }

            return encoding.GetString(bytes).Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
        }

        private static bool TryParseLine(string line, out string[] columns)
        {
            columns = Array.Empty<string>();
            if (string.IsNullOrWhiteSpace(line))
                return false;

            string trimmed = line.Trim().TrimStart('\uFEFF');
            if (trimmed.StartsWith("Name:", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("MAME Short Name", StringComparison.OrdinalIgnoreCase))
                return false;

            if (trimmed.Contains('\t'))
            {
                string[] tabColumns = trimmed.Split('\t');
                if (tabColumns.Length < 2)
                    return false;

                columns = tabColumns;
                return true;
            }

            // MAME -listfull：短名稱 + 雙引號包住的描述。
            int separatorIndex = trimmed.IndexOfAny(new[] { ' ', '\t' });
            if (separatorIndex <= 0)
                return false;

            string shortName = trimmed.Substring(0, separatorIndex).Trim();
            string description = trimmed.Substring(separatorIndex).Trim();
            if (string.IsNullOrWhiteSpace(shortName) || description.Length < 2 ||
                description[0] != '"' || description[description.Length - 1] != '"')
                return false;

            description = description.Substring(1, description.Length - 2).Trim();
            if (string.IsNullOrWhiteSpace(description))
                return false;

            columns = new[] { shortName, description };
            return true;
        }
    }
}
