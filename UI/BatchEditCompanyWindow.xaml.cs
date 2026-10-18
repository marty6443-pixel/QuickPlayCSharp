using System.Windows;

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
                $"已選取：{selectedCount} 款遊戲";
        }

        private void BtnApply_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(TxtCompany.Text))
            {
                TopmostMessageBox.Show(
                    "請輸入公司名稱。",
                    "提示",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }

            DialogResult = true;
        }
    }
}