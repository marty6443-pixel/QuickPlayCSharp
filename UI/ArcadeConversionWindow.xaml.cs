using QuickPlayCSharp.Core;
using System.Windows;

namespace QuickPlayCSharp.UI
{
    public partial class ArcadeConversionWindow : Window
    {
        public string SelectedConversionType { get; private set; } = "General";

        public ArcadeConversionWindow(string sourcePlatformName, string version)
        {
            InitializeComponent();

            Title = LocalizationManager.GetString("ArcadeConversionDialogTitle");
            TxtDescription.Text = string.Format(
                LocalizationManager.GetString("ArcadeConversionDescription"),
                sourcePlatformName,
                version);
            CboConversionType.Items.Add(LocalizationManager.GetString("ArcadeConversionGeneralOption"));
            CboConversionType.SelectedIndex = 0;
            BtnOK.Content = LocalizationManager.GetString("CreatePlatformDialogOK");
            BtnCancel.Content = LocalizationManager.GetString("CreatePlatformDialogCancel");
        }

        private void BtnOK_Click(object sender, RoutedEventArgs e)
        {
            SelectedConversionType = "General";
            DialogResult = true;
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
