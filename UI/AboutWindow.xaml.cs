using System.Windows;

using QuickPlayCSharp.Core;
namespace QuickPlayCSharp.UI
{
    public partial class AboutWindow : Window
    {
        // 🎯 統一定義版本號（未來只要在這裏修改版號即可）
        public static readonly string AppVersion = "1.0.0"; // 或者用 "1.0.1" 等

        public AboutWindow()
        {
            InitializeComponent();

            // 顯示帶有版號的標題
            TxtTitleVersion.Text = string.Format(LocalizationManager.GetString("About_VersionTitleFormat"), AppVersion);
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }
    }
}