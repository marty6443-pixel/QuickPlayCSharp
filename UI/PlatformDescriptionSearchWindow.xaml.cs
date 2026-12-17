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

        public PlatformDescriptionSearchWindow(string platformName, bool seriesMode = false)
        {
            InitializeComponent();
            Title = LocalizationManager.GetString("PlatformContextSearchDescription");
            TxtPlatformName.Text = $"{LocalizationManager.GetString("PlatformAiSearchTarget")}: {platformName}";
            CmbLanguage.ItemsSource = LocalizationManager.SupportedLanguages;
            TxtAdditionalRequirements.ToolTip = LocalizationManager.GetString("PlatformAiOtherPlaceholder");
            if (seriesMode)
            {
                Title = LocalizationManager.GetString("SeriesAiSearchTitle");
                ChkHistory.Content = LocalizationManager.GetString("SeriesAiWorks");
                ChkHardware.Content = LocalizationManager.GetString("SeriesAiFeatures");
                ChkSoftware.Content = LocalizationManager.GetString("SeriesAiCharacters");
                ChkSpecifications.Content = LocalizationManager.GetString("SeriesAiReviews");
                ChkMarket.Visibility = Visibility.Collapsed;
                ChkCurrent.Visibility = Visibility.Collapsed;
                ChkHistory.IsChecked = true;
                ChkHardware.IsChecked = true;
                ChkSoftware.IsChecked = true;
                ChkSpecifications.IsChecked = true;
            }
            CmbLanguage.SelectedValue = LocalizationManager.CurrentCultureCode;
            if (CmbLanguage.SelectedItem == null)
                CmbLanguage.SelectedValue = "zh-TW";
        }

        private void BtnStart_Click(object sender, RoutedEventArgs e)
        {
            var requirements = new List<string>();
            bool seriesMode = ChkHistory.Content?.ToString()?.StartsWith(LocalizationManager.GetString("SeriesAiWorksPrefix"), StringComparison.Ordinal) == true;
            if (ChkHistory.IsChecked == true) requirements.Add(seriesMode ? LocalizationManager.GetString("SeriesAiWorksRequirement") : LocalizationManager.GetString("PlatformAiHistory"));
            if (ChkHardware.IsChecked == true) requirements.Add(seriesMode ? LocalizationManager.GetString("SeriesAiFeaturesRequirement") : LocalizationManager.GetString("PlatformAiHardware"));
            if (ChkSoftware.IsChecked == true) requirements.Add(seriesMode ? LocalizationManager.GetString("SeriesAiCharactersRequirement") : LocalizationManager.GetString("PlatformAiSoftware"));
            if (ChkSpecifications.IsChecked == true) requirements.Add(seriesMode ? LocalizationManager.GetString("SeriesAiReviewsRequirement") : LocalizationManager.GetString("PlatformAiSpecifications"));
            if (!seriesMode && ChkMarket.IsChecked == true) requirements.Add(LocalizationManager.GetString("PlatformAiMarket"));
            if (!seriesMode && ChkCurrent.IsChecked == true) requirements.Add(LocalizationManager.GetString("PlatformAiCurrent"));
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
