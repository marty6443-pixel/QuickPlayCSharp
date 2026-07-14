// App.xaml.cs
using System.Windows;

namespace QuickPlayCSharp.UI
{
    /// <summary>
    /// LoadingWindow.xaml 的互動邏輯
    /// </summary>
    public partial class LoadingWindow : Window
    {
        public LoadingWindow()
        {
            InitializeComponent();
        }

        /// <summary>
        /// 更新進度條與說明文字
        /// </summary>
        public void UpdateProgress(double value, string message)
        {
            // 使用 Dispatcher 確保跨執行緒 UI 更新安全
            Dispatcher.Invoke(() =>
            {
                if (PbLoading != null) PbLoading.Value = value;
                if (TxtLoading != null) TxtLoading.Text = message;
            });
        }
    }
}