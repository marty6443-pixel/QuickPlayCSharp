using System;
using System.ComponentModel.DataAnnotations;

namespace QuickPlayCSharp.Models
{
    public class Emulator
    {
        [Key]
        public Guid Id { get; set; }
        public string EmulatorName { get; set; }
        public string ExecutablePath { get; set; }
        public string BaseArguments { get; set; }
        public string Platform { get; set; }
        // Softlist 地區變體的識別資料；一般模擬器維持空值。
        public string SoftlistCompatibility { get; set; } = string.Empty;
        public string SoftlistMachineName { get; set; } = string.Empty;
        // ⭕ 【全新進階參數】
        public bool MountDiscBeforeRun { get; set; } = false;              // 執行前掛載光碟
        public bool UnmountDiscAfterExit { get; set; } = false;            // 執行後卸載光碟
        public bool LaunchJoy2Key { get; set; } = false;                   // 開啟 Joy2Key
        public bool? UseShellExecute { get; set; } = true;                  // 是否使用 ShellExecute 啟動
        // 🎯【自動化擴充欄位】：對應 XAML 的命令列輸入文字框
        public string MountCommand { get; set; } = string.Empty;
        public string UnmountCommand { get; set; } = string.Empty;
        public string JoyToKeyCommand { get; set; } = string.Empty;
        public bool UseShortcutLaunch { get; set; } = false; // 記錄是否使用捷徑模式

        // 🎯 前導介面設定：
        // 不為空時，表示 Emulator Executable 本身是前導介面，
        // 實際遊戲視窗標題需從這個名稱開始比對。
        public string GameWindowName { get; set; } = string.Empty;

        // 🎯 多視窗截圖設定：只有勾選時，才將同一 Process 的多個遊戲視窗合併。
        // 預設 false，避免沒有明確設定的模擬器被誤判為 3DS 雙視窗。
        public bool MergeMultipleWindowsForScreenshot { get; set; } = false;

        // 建構函式
        public Emulator(string emulatorName, string executablePath, string baseArguments, string platform)
        {
            Id = Guid.NewGuid();
            EmulatorName = emulatorName;
            ExecutablePath = executablePath;
            BaseArguments = baseArguments;
            Platform = platform;
            UseShortcutLaunch = false;
        }

        // 方法：生成啟動命令
        public string GenerateLaunchCommand(string romPath)
        {
            if (string.IsNullOrEmpty(ExecutablePath) || string.IsNullOrEmpty(BaseArguments) || string.IsNullOrEmpty(romPath))
            {
                throw new ArgumentException("ExecutablePath, BaseArguments and romPath must be provided.");
            }

            return $"{ExecutablePath} {BaseArguments} \"{romPath}\"";
        }
    }
}