using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Navigation;

namespace QuickPlayCSharp.UI
{
    public partial class GameNameSettingsWindow : Window
    {
        private readonly string configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "ai_config.json");
        private readonly string languageFilePath = "dats/language.txt";

        // 🌟 宣告一個用來給 XAML 繫結的全域設定物件
        public GameAISettings CurrentSettings { get; set; } = new GameAISettings();
        public GameNameSettingsWindow()
        {
            InitializeComponent();
            LoadLanguages();
            LoadConfig();
        }

        // 載入 dats/language.txt 內容到下拉選單
        private void LoadLanguages()
        {
            CbLanguage.Items.Clear();

            if (File.Exists(languageFilePath))
            {
                try
                {
                    var lines = File.ReadAllLines(languageFilePath);
                    foreach (var line in lines)
                    {
                        string lang = line.Trim();
                        if (!string.IsNullOrEmpty(lang))
                        {
                            CbLanguage.Items.Add(lang);
                        }
                    }
                }
                catch
                {
                    // 讀取失敗時的容錯處理
                }
            }

            // 如果清單為空或沒找到檔案，至少加入預設的 English
            if (CbLanguage.Items.Count == 0)
            {
                CbLanguage.Items.Add("English");
            }

            CbLanguage.SelectedItem = "English"; // 預設值
        }

        // 加密
        private string EncryptString(string plainText)
        {
            if (string.IsNullOrEmpty(plainText)) return "";
            try
            {
                byte[] plainBytes = Encoding.UTF8.GetBytes(plainText);
                byte[] encryptedBytes = ProtectedData.Protect(plainBytes, null, DataProtectionScope.CurrentUser);
                return Convert.ToBase64String(encryptedBytes);
            }
            catch { return ""; }
        }

        // 解密
        private string DecryptString(string encryptedText)
        {
            if (string.IsNullOrEmpty(encryptedText)) return "";
            try
            {
                byte[] encryptedBytes = Convert.FromBase64String(encryptedText);
                byte[] plainBytes = ProtectedData.Unprotect(encryptedBytes, null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(plainBytes);
            }
            catch { return ""; }
        }

        private void LoadConfig()
        {
            if (File.Exists(configPath))
            {
                try
                {
                    string json = File.ReadAllText(configPath);
                    var settings = JsonSerializer.Deserialize<GameAISettings>(json);
                    if (settings != null)
                    {
                        // 🌟 直接將讀出來的設定指定給 CurrentSettings，畫面上的 TextBox 就會自動帶入模型名稱！
                        CurrentSettings = settings;
                        this.DataContext = CurrentSettings; // 重新整理繫結目標

                        // 還原語言設定
                        if (!string.IsNullOrEmpty(settings.TargetLanguage) && CbLanguage.Items.Contains(settings.TargetLanguage))
                        {
                            CbLanguage.SelectedItem = settings.TargetLanguage;
                        }

                        // 還原重新命名行為
                        if (settings.RenameAction == "ChangeToLangName") RbChangeToLangName.IsChecked = true;
                        else RbKeepName.IsChecked = true;

                        // 還原 AI 選擇
                        if (settings.SelectedService == "Groq") RbGroq.IsChecked = true;
                        else if (settings.SelectedService == "OpenRouter") RbOpenRouter.IsChecked = true;
                        else RbGemini.IsChecked = true;

                        // 還原並解密金鑰
                        TxtGeminiKey.Password = DecryptString(settings.GeminiKey);
                        TxtGroqKey.Password = DecryptString(settings.GroqKey);
                        TxtOpenRouterKey.Password = DecryptString(settings.OpenRouterKey);
                    }
                }
                catch { }
            }
        }
        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            var settings = new GameAISettings
            {
                TargetLanguage = CbLanguage.SelectedItem?.ToString() ?? "English",
                RenameAction = RbChangeToLangName.IsChecked == true ? "ChangeToLangName" : "KeepName",
                SelectedService = RbGroq.IsChecked == true ? "Groq" :
                                  RbOpenRouter.IsChecked == true ? "OpenRouter" : "Gemini",
                GeminiKey = EncryptString(TxtGeminiKey.Password),
                GroqKey = EncryptString(TxtGroqKey.Password),
                OpenRouterKey = EncryptString(TxtOpenRouterKey.Password),
                // 🌟 補上這三個模型名稱的存檔
                
                GeminiModelName = TxtGeminiModel.Text.Trim(),
                GroqModelName = TxtGroqModel.Text.Trim(),
                OpenRouterModelName = TxtOpenRouterModel.Text.Trim()
            };

            string json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(configPath, json);

            MessageBox.Show("遊戲名稱與 AI 設定已安全儲存！", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            // 🌟 關鍵：必須回傳 true，主視窗的 ShowDialog() 才會成立並進入大括號內！
            this.DialogResult = true; 
            this.Close();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }

        private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            e.Handled = true;
        }
    }

    public class GameAISettings
    {
        public string TargetLanguage { get; set; } = "English";
        public string RenameAction { get; set; } = "KeepName"; // "KeepName" 或 "ChangeToLangName"
        public string SelectedService { get; set; } = "Gemini";
        public string GeminiKey { get; set; } = "";
        public string GroqKey { get; set; } = "";
        public string OpenRouterKey { get; set; } = "";
        public string GeminiModelName { get; set; } = "gemini-2.5-flash";
        public string GroqModelName { get; set; } = "llama-3.3-70b-versatile";
        public string OpenRouterModelName { get; set; } = "openrouter/free";
    }
}