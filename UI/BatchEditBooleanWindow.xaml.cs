using System.Windows;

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
                $"已選取：{selectedCount} 款遊戲";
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