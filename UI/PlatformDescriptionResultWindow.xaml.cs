using System.Windows;
using QuickPlayCSharp.Core;

namespace QuickPlayCSharp.UI
{
    public partial class PlatformDescriptionResultWindow : Window
    {
        public string Description => TxtResult.Text;

        public PlatformDescriptionResultWindow(string result)
        {
            InitializeComponent();
            TxtResult.Text = result ?? string.Empty;
        }

        private void BtnConfirm_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(TxtResult.Text))
            {
                MessageBox.Show(LocalizationManager.GetString("PlatformAiEmptyResult"), LocalizationManager.GetString("DialogTitleNotice"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            DialogResult = true;
        }
    }
}
