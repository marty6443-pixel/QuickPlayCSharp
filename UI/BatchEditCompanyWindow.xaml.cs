using System.Windows;

using QuickPlayCSharp.Core;

namespace QuickPlayCSharp.UI
{
    public partial class BatchEditCompanyWindow : Window
    {
        public string CompanyValue =>
            TxtCompany.Text.Trim();

        public BatchEditCompanyWindow(int selectedCount)
        {
            InitializeComponent();

            TxtCount.Text =
                string.Format(LocalizationManager.GetString("BEC_SelectedCount"), selectedCount);
        }

        private void BtnApply_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(TxtCompany.Text))
            {
                TopmostMessageBox.Show(
                    LocalizationManager.GetString("BEC_EnterCompany"),
                    LocalizationManager.GetString("BEC_Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }

            DialogResult = true;
        }
    }
}