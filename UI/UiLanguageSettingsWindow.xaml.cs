using QuickPlayCSharp.Core;
using System.Windows;

namespace QuickPlayCSharp.UI
{
    public partial class UiLanguageSettingsWindow : Window
    {
        public bool RestartRequested { get; private set; }

        public UiLanguageSettingsWindow()
        {
            InitializeComponent();
            CboLanguage.ItemsSource = LocalizationManager.GetLanguageOptions();
            CboLanguage.DisplayMemberPath = "DisplayName";
            CboLanguage.SelectedValuePath = "CultureCode";
            CboLanguage.SelectedValue = LocalizationManager.SelectedLanguageCode;

            Title = LocalizationManager.GetString("UiLanguageTitle");
            TxtDescription.Text = LocalizationManager.GetString("UiLanguageDescription");
            TxtRestartNote.Text = LocalizationManager.GetString("UiLanguageRestartNote");
            BtnSave.Content = LocalizationManager.GetString("Save");
            BtnCancel.Content = LocalizationManager.GetString("Cancel");
        }

        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            if (CboLanguage.SelectedValue is not string cultureCode)
                return;

            try
            {
                bool languageChanged = !string.Equals(
                    cultureCode,
                    LocalizationManager.SelectedLanguageCode,
                    System.StringComparison.OrdinalIgnoreCase);

                LocalizationManager.SaveLanguage(cultureCode);

                if (languageChanged)
                {
                    RestartRequested = MessageBox.Show(
                        LocalizationManager.GetString("UiLanguageRestartPrompt"),
                        LocalizationManager.GetString("UiLanguageTitle"),
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question) == MessageBoxResult.Yes;
                }
                else
                {
                    MessageBox.Show(
                        LocalizationManager.GetString("UiLanguageSavedMessage"),
                        LocalizationManager.GetString("UiLanguageTitle"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    string.Format(LocalizationManager.GetString("UiLanguageSaveError"), ex.Message),
                    LocalizationManager.GetString("Error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }
    }
}
