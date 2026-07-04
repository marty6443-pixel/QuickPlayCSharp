using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static QuickPlayCSharp.UI.MainWindow;

namespace QuickPlayCSharp.UI
{
    public partial class SeriesWindow : Window
    {
        public string SeriesNameResult => TxtSeriesName.Text.Trim();
        public string SeriesIconResult => CboSeriesIcon.SelectedItem?.ToString() ?? "series.ico";
        public bool IsDeleted { get; private set; } = false;

        public SeriesWindow(CustomSeriesConfig? existingConfig = null)
        {
            InitializeComponent();
            LoadIconList();

            if (existingConfig != null)
            {
                // 修改模式
                TxtSeriesName.Text = existingConfig.SeriesName;
                CboSeriesIcon.SelectedItem = Path.GetFileName(existingConfig.SeriesIcon);

                // 變更按鈕排版，秀出刪除按鈕
                ButtonGrid.Columns = 3;
                BtnDelete.Visibility = Visibility.Visible;
            }
            else
            {
                // 新增模式
                CboSeriesIcon.SelectedItem = "series.ico";
            }
        }

        private void LoadIconList()
        {
            try
            {
                string iconsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "icons");
                if (Directory.Exists(iconsDir))
                {
                    var files = Directory.GetFiles(iconsDir, "*.ico")
                                         .Select(Path.GetFileName)
                                         .ToList();
                    CboSeriesIcon.ItemsSource = files;
                }
            }
            catch { /* 放行 */ }
        }

        private void BtnConfirm_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(TxtSeriesName.Text))
            {
                MessageBox.Show("請輸入正確的系列名稱！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            DialogResult = true;
        }

        private void BtnDelete_Click(object sender, RoutedEventArgs e)
        {
            var res = MessageBox.Show($"確定要刪除系列【{TxtSeriesName.Text}】嗎？\n移除後該系列旗下的遊戲將全部回歸無系列狀態。", "刪除確認", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (res == MessageBoxResult.Yes)
            {
                IsDeleted = true;
                DialogResult = true;
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    }
}
