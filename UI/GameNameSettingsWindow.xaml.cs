using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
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
            CbTranslationLanguage.Items.Clear();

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
                            CbTranslationLanguage.Items.Add(lang);
                        }
                    }
                }
                catch
                {
                    // 讀取失敗時的容錯處理
                }
            }

            // 如果清單為空或沒找到檔案，至少加入預設的 English。
            if (CbLanguage.Items.Count == 0)
            {
                CbLanguage.Items.Add("English");
            }

            // 翻譯語言直接複製「遊戲名稱語言」的實際清單，
            // 確保兩個下拉選單使用完全相同的 dats/language.txt 內容。
            CbTranslationLanguage.Items.Clear();
            foreach (object item in CbLanguage.Items)
            {
                if (item != null)
                    CbTranslationLanguage.Items.Add(item.ToString());
            }

            if (CbTranslationLanguage.Items.Count == 0)
            {
                CbTranslationLanguage.Items.Add("English");
            }

            // 預設選取第一個語言；若有 English 則優先使用 English。
            CbLanguage.SelectedItem =
                CbLanguage.Items.Cast<object>()
                    .FirstOrDefault(x => string.Equals(
                        x?.ToString(), "English", StringComparison.OrdinalIgnoreCase))
                ?? CbLanguage.Items[0];

            CbTranslationLanguage.SelectedItem =
                CbTranslationLanguage.Items.Cast<object>()
                    .FirstOrDefault(x => string.Equals(
                        x?.ToString(), "English", StringComparison.OrdinalIgnoreCase))
                ?? CbTranslationLanguage.Items[0];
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

        // 將模型清單放入可編輯 ComboBox。
        // 舊版 ai_config.json 若只有 ModelName、沒有 Models 清單，
        // 會自動把目前模型補進清單，保持舊設定相容。
        private void LoadModelCombo(ComboBox comboBox, List<string>? models, string? currentModel, string defaultModel)
        {
            comboBox.Items.Clear();

            var list = models ?? new List<string>();
            foreach (string model in list)
            {
                string value = model?.Trim() ?? string.Empty;
                if (!string.IsNullOrEmpty(value) &&
                    !comboBox.Items.Cast<object>().Any(x => string.Equals(x?.ToString(), value, StringComparison.OrdinalIgnoreCase)))
                {
                    comboBox.Items.Add(value);
                }
            }

            string selectedModel = string.IsNullOrWhiteSpace(currentModel) ? defaultModel : currentModel.Trim();

            if (!string.IsNullOrEmpty(selectedModel) &&
                !comboBox.Items.Cast<object>().Any(x => string.Equals(x?.ToString(), selectedModel, StringComparison.OrdinalIgnoreCase)))
            {
                comboBox.Items.Add(selectedModel);
            }

            comboBox.SelectedItem = comboBox.Items.Cast<object>()
                .FirstOrDefault(x => string.Equals(x?.ToString(), selectedModel, StringComparison.OrdinalIgnoreCase));

            if (comboBox.SelectedItem == null)
                comboBox.Text = selectedModel;
        }

        private static void AddModelToList(List<string> models, string? modelName)
        {
            string model = modelName?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(model)) return;

            if (!models.Any(x => string.Equals(x, model, StringComparison.OrdinalIgnoreCase)))
                models.Add(model);
        }

        private static string GetModelText(ComboBox comboBox, string defaultModel)
        {
            string model = comboBox.Text?.Trim() ?? string.Empty;
            return string.IsNullOrEmpty(model) ? defaultModel : model;
        }

        private void LoadConfig()
        {
            CurrentSettings.GeminiModels ??= new List<string>();
            CurrentSettings.GroqModels ??= new List<string>();
            CurrentSettings.OpenRouterModels ??= new List<string>();

            if (File.Exists(configPath))
            {
                try
                {
                    string json = File.ReadAllText(configPath);
                    var settings = JsonSerializer.Deserialize<GameAISettings>(json);
                    if (settings != null)
                    {
                        CurrentSettings = settings;
                        CurrentSettings.GeminiModels ??= new List<string>();
                        CurrentSettings.GroqModels ??= new List<string>();
                        CurrentSettings.OpenRouterModels ??= new List<string>();
                        this.DataContext = CurrentSettings;

                        if (!string.IsNullOrEmpty(settings.TargetLanguage) && CbLanguage.Items.Contains(settings.TargetLanguage))
                            CbLanguage.SelectedItem = settings.TargetLanguage;

                        if (!string.IsNullOrWhiteSpace(settings.TranslationLanguage) &&
                            CbTranslationLanguage.Items.Cast<object>().Any(x =>
                                string.Equals(
                                    x?.ToString(),
                                    settings.TranslationLanguage,
                                    StringComparison.OrdinalIgnoreCase)))
                        {
                            CbTranslationLanguage.SelectedItem =
                                CbTranslationLanguage.Items.Cast<object>()
                                    .FirstOrDefault(x => string.Equals(
                                        x?.ToString(),
                                        settings.TranslationLanguage,
                                        StringComparison.OrdinalIgnoreCase));
                        }
                        else if (CbTranslationLanguage.Items.Count > 0)
                        {
                            CbTranslationLanguage.SelectedIndex = 0;
                        }

                        if (settings.RenameAction == "ChangeToLangName") RbChangeToLangName.IsChecked = true;
                        else RbKeepName.IsChecked = true;

                        if (settings.SelectedService == "Groq") RbGroq.IsChecked = true;
                        else if (settings.SelectedService == "OpenRouter") RbOpenRouter.IsChecked = true;
                        else RbGemini.IsChecked = true;

                        TxtGeminiKey.Password = DecryptString(settings.GeminiKey);
                        TxtGroqKey.Password = DecryptString(settings.GroqKey);
                        TxtOpenRouterKey.Password = DecryptString(settings.OpenRouterKey);
                    }
                }
                catch
                {
                    // JSON 損壞時保留預設設定，不讓設定視窗直接崩潰。
                }
            }

            LoadModelCombo(CbGeminiModel, CurrentSettings.GeminiModels, CurrentSettings.GeminiModelName, "gemini-2.5-flash");
            LoadModelCombo(CbGroqModel, CurrentSettings.GroqModels, CurrentSettings.GroqModelName, "openai/gpt-oss-20b");
            LoadModelCombo(CbOpenRouterModel, CurrentSettings.OpenRouterModels, CurrentSettings.OpenRouterModelName, "openrouter/free");
            this.DataContext = CurrentSettings;
        }
        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            string geminiModel = GetModelText(CbGeminiModel, "gemini-2.5-flash");
            string groqModel = GetModelText(CbGroqModel, "openai/gpt-oss-20b");
            string openRouterModel = GetModelText(CbOpenRouterModel, "openrouter/free");

            CurrentSettings.GeminiModels ??= new List<string>();
            CurrentSettings.GroqModels ??= new List<string>();
            CurrentSettings.OpenRouterModels ??= new List<string>();

            // 使用者在可編輯下拉選單輸入新模型後，儲存時自動加入對應清單。
            AddModelToList(CurrentSettings.GeminiModels, geminiModel);
            AddModelToList(CurrentSettings.GroqModels, groqModel);
            AddModelToList(CurrentSettings.OpenRouterModels, openRouterModel);

            CurrentSettings.TargetLanguage = CbLanguage.SelectedItem?.ToString() ?? "English";
            CurrentSettings.TranslationLanguage = CbTranslationLanguage.SelectedItem?.ToString() ?? "English";
            CurrentSettings.RenameAction = RbChangeToLangName.IsChecked == true ? "ChangeToLangName" : "KeepName";
            CurrentSettings.SelectedService = RbGroq.IsChecked == true ? "Groq" : RbOpenRouter.IsChecked == true ? "OpenRouter" : "Gemini";
            CurrentSettings.GeminiKey = EncryptString(TxtGeminiKey.Password);
            CurrentSettings.GroqKey = EncryptString(TxtGroqKey.Password);
            CurrentSettings.OpenRouterKey = EncryptString(TxtOpenRouterKey.Password);

            // 保留目前模型名稱欄位，供 MainWindow 現有 AI 呼叫邏輯相容使用。
            CurrentSettings.GeminiModelName = geminiModel;
            CurrentSettings.GroqModelName = groqModel;
            CurrentSettings.OpenRouterModelName = openRouterModel;

            string json = JsonSerializer.Serialize(CurrentSettings, new JsonSerializerOptions { WriteIndented = true });
            string? directory = Path.GetDirectoryName(configPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(configPath, json);

            MessageBox.Show("遊戲名稱與 AI 設定已安全儲存！", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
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

        // 🎯 遊戲畫面翻譯功能使用的目標語言。
        // 與遊戲名稱管理的 TargetLanguage 分開，避免兩者互相影響。
        public string TranslationLanguage { get; set; } = "English";

        public string RenameAction { get; set; } = "KeepName";
        public string SelectedService { get; set; } = "Gemini";

        public string GeminiKey { get; set; } = "";
        public string GroqKey { get; set; } = "";
        public string OpenRouterKey { get; set; } = "";

        // 目前實際使用的模型名稱。保留這三個欄位以相容 MainWindow 現有程式碼。
        public string GeminiModelName { get; set; } = "gemini-2.5-flash";
        public string GroqModelName { get; set; } = "openai/gpt-oss-20b";
        public string OpenRouterModelName { get; set; } = "openrouter/free";

        // 新架構：各 AI 服務自己的模型下拉選單清單，直接保存到 ai_config.json。
        public List<string> GeminiModels { get; set; } = new List<string>
        {
            "gemini-2.5-flash"
        };

        public List<string> GroqModels { get; set; } = new List<string>
        {
            "openai/gpt-oss-20b"
        };

        public List<string> OpenRouterModels { get; set; } = new List<string>
        {
            "openrouter/free"
        };
    }
}
