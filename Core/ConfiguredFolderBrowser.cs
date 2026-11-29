using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace QuickPlayCSharp.Core
{
    /// <summary>使用 GPC 圖檔設定中指定的檔案瀏覽器開啟資料夾。</summary>
    internal static class ConfiguredFolderBrowser
    {
        public static bool Open(string folderPath, out string errorMessage)
        {
            errorMessage = string.Empty;
            try
            {
                string fullFolderPath = Path.GetFullPath(folderPath);
                if (!Directory.Exists(fullFolderPath))
                    Directory.CreateDirectory(fullFolderPath);

                string configPath = Path.Combine(AppDataPathManager.DataDirectory, "image_editor_config.json");
                bool useCustomBrowser = false;
                string browserPath = string.Empty;
                string browserArguments = string.Empty;

                if (File.Exists(configPath))
                {
                    using JsonDocument document = JsonDocument.Parse(File.ReadAllText(configPath));
                    JsonElement root = document.RootElement;
                    if (root.TryGetProperty("UseCustomBrowser", out JsonElement custom))
                        useCustomBrowser = custom.ValueKind == JsonValueKind.True;
                    if (root.TryGetProperty("BrowserPath", out JsonElement path) && path.ValueKind == JsonValueKind.String)
                        browserPath = path.GetString() ?? string.Empty;
                    if (root.TryGetProperty("BrowserArguments", out JsonElement args) && args.ValueKind == JsonValueKind.String)
                        browserArguments = args.GetString() ?? string.Empty;
                }

                if (!useCustomBrowser)
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = $"\"{fullFolderPath}\"",
                        UseShellExecute = true
                    });
                    return true;
                }

                if (string.IsNullOrWhiteSpace(browserPath) || !File.Exists(browserPath))
                    throw new FileNotFoundException("設定的自訂檔案瀏覽器不存在，請至「圖檔與說明書相關程式設定」確認。", browserPath);

                string quotedFolder = $"\"{fullFolderPath}\"";
                string arguments = browserArguments.Trim();
                arguments = arguments.Replace("{folder}", quotedFolder, StringComparison.OrdinalIgnoreCase)
                                     .Replace("{file}", quotedFolder, StringComparison.OrdinalIgnoreCase)
                                     .Replace("{image}", quotedFolder, StringComparison.OrdinalIgnoreCase);

                if (!arguments.Contains(quotedFolder, StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.IsNullOrWhiteSpace(arguments))
                        arguments += " ";
                    arguments += quotedFolder;
                }

                Process.Start(new ProcessStartInfo
                {
                    FileName = browserPath,
                    Arguments = arguments,
                    UseShellExecute = true
                });
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }
    }
}
