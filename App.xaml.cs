using System.Configuration;
using System.Data;
using System.Windows;

namespace QuickPlayCSharp
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // 1. 手動建立 MainWindow (但不要在此呼叫 Show)
            var main = new QuickPlayCSharp.UI.MainWindow();

            // 2. 將它指派給 Application 的主視窗，這樣程式才不會自動結束
            this.MainWindow = main;

            // 3. 顯示 Loading
            var loader = new QuickPlayCSharp.UI.LoadingWindow();
            loader.Show();
        }
    }

}
