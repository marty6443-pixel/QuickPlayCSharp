using System.Windows;
using System.Windows.Controls;

namespace QuickPlayCSharp.UI
{
    /// <summary>
    /// 批次修改一般平台遊戲的媒體種類。
    /// MAME / Softlist 不會開啟此視窗，因其媒體種類固定為 Default。
    /// </summary>
    public partial class BatchEditGameMediaTypeWindow : Window
    {
        private static readonly (string Value, string Display, string Description)[] Options =
        {
            ("Default", "預設", "全圖檔完整定義：依平台實際定義的圖檔種類與說明書設定。"),
            ("PhysicalWithManual", "實體版，有說明書", "全圖檔完整定義：7 種標準圖檔，並包含 Manual。"),
            ("PhysicalNoManual", "實體版，無說明書", "全圖檔完整定義：7 種標準圖檔，不包含 Manual。"),
            ("DigitalWithManual", "網路下載版，有說明書", "全圖檔完整定義：Title、ScreenShot、Front、Flyer，以及 Manual。"),
            ("DigitalNoManual", "網路下載版，無說明書", "全圖檔完整定義：Title、ScreenShot、Front、Flyer；不包含 Manual。")
        };

        public string? SelectedValue { get; private set; }

        public BatchEditGameMediaTypeWindow(int selectedCount)
        {
            InitializeComponent();

            TxtSelectedCount.Text = $"已選取：{selectedCount} 款遊戲";
            foreach (var option in Options)
            {
                CmbMediaType.Items.Add(new ComboBoxItem
                {
                    Content = option.Display,
                    Tag = option.Value
                });
            }

            CmbMediaType.SelectedIndex = 0;
            UpdateDescription();
            CmbMediaType.SelectionChanged += (_, _) => UpdateDescription();
        }

        private void UpdateDescription()
        {
            string? value = (CmbMediaType.SelectedItem as ComboBoxItem)?.Tag?.ToString();
            var option = System.Array.Find(Options, x => x.Value == value);
            TxtDescription.Text = option.Description ?? string.Empty;
        }

        private void BtnApply_Click(object sender, RoutedEventArgs e)
        {
            SelectedValue = (CmbMediaType.SelectedItem as ComboBoxItem)?.Tag?.ToString();
            if (string.IsNullOrWhiteSpace(SelectedValue))
            {
                MessageBox.Show("請選擇遊戲媒體種類。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            DialogResult = true;
        }
    }
}
