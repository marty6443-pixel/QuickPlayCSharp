using System.Windows;

namespace QuickPlayCSharp.UI
{
    public partial class AboutWindow : Window
    {
        // 🎯 統一定義版本號（未來只要在這裏修改版號即可）
        public static readonly string AppVersion = "0.5.0"; // 或者用 "1.0.1" 等

        public AboutWindow()
        {
            InitializeComponent();

            // 顯示帶有版號的標題
            TxtTitleVersion.Text = $"Game Power Center - 復古遊戲管理前端 v{AppVersion}";
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }
    }
}