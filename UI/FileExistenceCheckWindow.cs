using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace QuickPlayCSharp.UI
{
    /// <summary>手動遊戲檔案存在性檢查進度視窗。</summary>
    public sealed class FileExistenceCheckWindow : Window
    {
        private readonly TextBlock _status;
        private readonly TextBlock _counts;
        private readonly ProgressBar _progress;
        private readonly Button _cancel;
        public event EventHandler? CancelRequested;

        public FileExistenceCheckWindow(string title, string checkingText, string cancelText)
        {
            Title = title;
            Width = 430;
            Height = 205;
            MinWidth = 390;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Background = System.Windows.SystemColors.WindowBrush;

            var root = new StackPanel { Margin = new Thickness(22) };
            _status = new TextBlock { Text = checkingText, FontSize = 14, Margin = new Thickness(0, 0, 0, 14) };
            _progress = new ProgressBar { Minimum = 0, Maximum = 100, Height = 18, IsIndeterminate = false };
            _counts = new TextBlock { Text = "0 / 0", Margin = new Thickness(0, 10, 0, 14), HorizontalAlignment = HorizontalAlignment.Right };
            _cancel = new Button { Content = cancelText, Width = 110, Height = 32, HorizontalAlignment = HorizontalAlignment.Right, IsCancel = false };
            _cancel.Click += (_, _) => { _cancel.IsEnabled = false; CancelRequested?.Invoke(this, EventArgs.Empty); };
            root.Children.Add(_status);
            root.Children.Add(_progress);
            root.Children.Add(_counts);
            root.Children.Add(_cancel);
            Content = root;
            Closing += (_, e) =>
            {
                if (_cancel.IsEnabled) CancelRequested?.Invoke(this, EventArgs.Empty);
            };
        }

        public void UpdateProgress(int checkedCount, int total, int missing, int restored, string progressFormat)
        {
            _progress.Value = total <= 0 ? 0 : checkedCount * 100.0 / total;
            _counts.Text = string.Format(progressFormat, checkedCount.ToString("N0"), total.ToString("N0"), missing.ToString("N0"), restored.ToString("N0"));
        }
    }
}
