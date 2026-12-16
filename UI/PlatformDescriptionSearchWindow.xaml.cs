using QuickPlayCSharp.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace QuickPlayCSharp.UI
{
    public sealed class PlatformDescriptionSearchOptions
    {
        public string Service { get; init; } = "Gemini";
        public string LanguageCode { get; init; } = "zh-TW";
        public string LanguageName { get; init; } = "繁體中文";
        public IReadOnlyList<string> Requirements { get; init; } = Array.Empty<string>();
        public string AdditionalRequirements { get; init; } = string.Empty;
    }

    public partial class PlatformDescriptionSearchWindow : Window
    {
        public PlatformDescriptionSearchOptions? Result { get; private set; }

        public PlatformDescriptionSearchWindow(string platformName)
        {
            InitializeComponent();
            Title = LocalizationManager.GetString("PlatformContextSearchDescription");
            TxtPlatformName.Text = $"{LocalizationManager.GetString("PlatformAiSearchTarget")}: {platformName}";
            CmbLanguage.ItemsSource = LocalizationManager.SupportedLanguages;
            TxtAdditionalRequirements.ToolTip = LocalizationManager.GetString("PlatformAiOtherPlaceholder");
            CmbLanguage.SelectedValue = LocalizationManager.CurrentCultureCode;
            if (CmbLanguage.SelectedItem == null)
                CmbLanguage.SelectedValue = "zh-TW";
        }

        private void BtnStart_Click(object sender, RoutedEventArgs e)
        {
            var requirements = new List<string>();
            if (ChkHistory.IsChecked == true) requirements.Add("歷史");
            if (ChkHardware.IsChecked == true) requirements.Add("硬體配備");
            if (ChkSoftware.IsChecked == true) requirements.Add("軟體配備");
            if (ChkSpecifications.IsChecked == true) requirements.Add("規格");
            if (ChkMarket.IsChecked == true) requirements.Add("市場反應");
            if (ChkCurrent.IsChecked == true) requirements.Add("現況");
            if (requirements.Count == 0 && string.IsNullOrWhiteSpace(TxtAdditionalRequirements.Text))
            {
                MessageBox.Show(LocalizationManager.GetString("PlatformAiSelectRequirement"),
                    LocalizationManager.GetString("DialogTitleNotice"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var language = CmbLanguage.SelectedItem as LocalizationManager.LanguageOption;
            if (language == null) return;
            Result = new PlatformDescriptionSearchOptions
            {
                Service = RbGroq.IsChecked == true ? "Groq" : RbOpenRouter.IsChecked == true ? "OpenRouter" : "Gemini",
                LanguageCode = language.CultureCode,
                LanguageName = language.DisplayName,
                Requirements = requirements,
                AdditionalRequirements = TxtAdditionalRequirements.Text.Trim()
            };
            DialogResult = true;
        }
    }
}
