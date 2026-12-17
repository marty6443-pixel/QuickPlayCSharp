using System.Windows;
using QuickPlayCSharp.Core;

namespace QuickPlayCSharp.UI
{
    public partial class PlatformDescriptionResultWindow : Window
    {
        public string Description => TxtResult.Text;

        private readonly bool _seriesMode;

        public PlatformDescriptionResultWindow(string result, bool seriesMode = false)
        {
            InitializeComponent();
            _seriesMode = seriesMode;
            TxtResult.Text = result ?? string.Empty;

            if (_seriesMode)
            {
                Title = LocalizationManager.GetString("SeriesAiResultTitle");
                TxtHint.Text = LocalizationManager.GetString("SeriesAiResultHint");
                BtnConfirm.Content = LocalizationManager.GetString("SeriesAiResultConfirm");
                BtnConfirm.Width = 220;
            }
        }

        private void BtnConfirm_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(TxtResult.Text))
            {
                string messageKey = _seriesMode ? "SeriesAiResultEmpty" : "PlatformAiEmptyResult";
                TopmostMessageBox.Show(this, LocalizationManager.GetString(messageKey), LocalizationManager.GetString("DialogTitleNotice"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            DialogResult = true;
        }
    }
}
