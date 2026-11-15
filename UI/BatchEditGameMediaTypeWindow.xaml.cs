using System.Windows;
using System.Windows.Controls;

using QuickPlayCSharp.Core;

namespace QuickPlayCSharp.UI
{
    /// <summary>
    /// 批次修改一般平台遊戲的媒體種類。
    /// MAME / Softlist 不會開啟此視窗，因其媒體種類固定為 Default。
    /// </summary>
    public partial class BatchEditGameMediaTypeWindow : Window
    {
        private static readonly (string Value, string DisplayKey, string DescriptionKey)[] Options =
        {
            ("Default", "BEM_Default", "BEM_DefaultDesc"),
            ("PhysicalWithManual", "BEM_PhysicalWithManual", "BEM_PhysicalWithManualDesc"),
            ("PhysicalNoManual", "BEM_PhysicalNoManual", "BEM_PhysicalNoManualDesc"),
            ("DigitalWithManual", "BEM_DigitalWithManual", "BEM_DigitalWithManualDesc"),
            ("DigitalNoManual", "BEM_DigitalNoManual", "BEM_DigitalNoManualDesc")
        };

        public string? SelectedValue { get; private set; }

        public BatchEditGameMediaTypeWindow(int selectedCount)
        {
            InitializeComponent();

            TxtSelectedCount.Text = string.Format(LocalizationManager.GetString("BEM_SelectedCount"), selectedCount);
            foreach (var option in Options)
            {
                CmbMediaType.Items.Add(new ComboBoxItem
                {
                    Content = LocalizationManager.GetString(option.DisplayKey),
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
            TxtDescription.Text = string.IsNullOrEmpty(option.Value) ? string.Empty : LocalizationManager.GetString(option.DescriptionKey);
        }

        private void BtnApply_Click(object sender, RoutedEventArgs e)
        {
            SelectedValue = (CmbMediaType.SelectedItem as ComboBoxItem)?.Tag?.ToString();
            if (string.IsNullOrWhiteSpace(SelectedValue))
            {
                MessageBox.Show(LocalizationManager.GetString("BEM_SelectMediaType"), LocalizationManager.GetString("BEM_Notice"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            DialogResult = true;
        }
    }
}
