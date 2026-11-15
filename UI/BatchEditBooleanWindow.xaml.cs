using System.Windows;

using QuickPlayCSharp.Core;

namespace QuickPlayCSharp.UI
{
    public partial class BatchEditBooleanWindow : Window
    {
        public bool? SelectedValue { get; private set; }

        public BatchEditBooleanWindow(
            string title,
            int selectedCount)
        {
            InitializeComponent();

            Title = title;
            TxtTitle.Text = title;
            TxtCount.Text =
                string.Format(LocalizationManager.GetString("BEB_SelectedCount"), selectedCount);
        }

        private void BtnApply_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (RadioUnchanged.IsChecked == true)
            {
                SelectedValue = null;
            }
            else if (RadioYes.IsChecked == true)
            {
                SelectedValue = true;
            }
            else
            {
                SelectedValue = false;
            }

            DialogResult = true;
        }
    }
}