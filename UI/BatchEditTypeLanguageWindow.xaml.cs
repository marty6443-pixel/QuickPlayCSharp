using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

using QuickPlayCSharp.Core;

namespace QuickPlayCSharp.UI
{
    /// <summary>
    /// 批次修改類型／語言的模式。
    /// </summary>
    public enum BatchEditTypeLanguageMode
    {
        Type,
        Language,
        Series
    }

    /// <summary>
    /// 批次修改類型／語言視窗。
    /// 同一個視窗依 Mode 決定顯示「類型」或「語言」。
    /// </summary>
    public partial class BatchEditTypeLanguageWindow : Window
    {
        /// <summary>
        /// 目前修改的項目類型。
        /// </summary>
        public BatchEditTypeLanguageMode Mode { get; }

        /// <summary>
        /// 使用者最後選取的值。
        /// </summary>
        public string? SelectedValue { get; private set; }

        public BatchEditTypeLanguageWindow(
            BatchEditTypeLanguageMode mode,
            IEnumerable<string> values,
            int selectedCount)
        {
            InitializeComponent();

            Mode = mode;

            // 設定視窗標題與說明文字
            if (mode == BatchEditTypeLanguageMode.Type)
            {
                Title = LocalizationManager.GetString("BET_TypeTitle");
                TxtTitle.Text = LocalizationManager.GetString("BET_TypeTitle");
            }
            else if (mode == BatchEditTypeLanguageMode.Language)
            {
                Title = LocalizationManager.GetString("BET_LanguageTitle");
                TxtTitle.Text = LocalizationManager.GetString("BET_LanguageTitle");
            }
            else
            {
                Title = LocalizationManager.GetString("BET_SeriesTitle");
                TxtTitle.Text = LocalizationManager.GetString("BET_SeriesTitle");

                // 經典系列只能選擇已登錄的系列（包含空白），
                // 不允許在這個批次視窗直接輸入未登錄的系列名稱。
                CmbValue.IsEditable = false;
                CmbValue.IsTextSearchEnabled = true;
            }

            TxtSelectedCount.Text = string.Format(LocalizationManager.GetString("BET_SelectedCount"), selectedCount);

            // 填入下拉選單
            CmbValue.ItemsSource = values?.ToList() ?? new List<string>();

            // 預設選取第一個項目
            if (CmbValue.Items.Count > 0)
            {
                CmbValue.SelectedIndex = 0;
            }

            // 套用按鈕取得鍵盤焦點
            Loaded += (_, _) =>
            {
                BtnApply.Focus();
            };
        }

        /// <summary>
        /// 按下「套用」。
        /// </summary>
        private void BtnApply_Click(object sender, RoutedEventArgs e)
        {
            string value = CmbValue.Text?.Trim() ?? string.Empty;

            SelectedValue = value;

            DialogResult = true;
        }

        /// <summary>
        /// 按下「取消」。
        /// </summary>
        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}