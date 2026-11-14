using QuickPlayCSharp.Core;
using System.Windows;

namespace QuickPlayCSharp.UI
{
    public partial class UiLanguageSettingsWindow : Window
    {
        public UiLanguageSettingsWindow()
        {
            InitializeComponent();
            CboLanguage.ItemsSource = LocalizationManager.SupportedLanguages;
            CboLanguage.DisplayMemberPath = "DisplayName";
            CboLanguage.SelectedValuePath = "CultureCode";
            CboLanguage.SelectedValue = LocalizationManager.CurrentCultureCode;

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
                LocalizationManager.SaveLanguage(cultureCode);
                MessageBox.Show(
                    LocalizationManager.GetString("UiLanguageSavedMessage"),
                    LocalizationManager.GetString("UiLanguageTitle"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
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
