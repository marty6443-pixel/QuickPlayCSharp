using System;
using System.IO;
using Microsoft.Win32;

namespace QuickPlayCSharp.Core
{
    internal static class PathBrowserHelper
    {
        /// <summary>
        /// 開啟檔案選擇視窗。
        ///
        /// 如果 currentPath 是有效檔案：
        ///     Dialog 直接進入該檔案所在資料夾。
        ///
        /// 如果 currentPath 沒有值或檔案不存在：
        ///     使用系統預設位置。
        /// </summary>
        public static string? BrowseFile(
            string? currentPath,
            string filter,
            string? title = null)
        {
            var dialog = new OpenFileDialog
            {
                Filter = filter
            };

            if (!string.IsNullOrWhiteSpace(title))
                dialog.Title = title;

            // -------------------------------------------------
            // 已經有設定的檔案路徑
            // → 直接讓 OpenFileDialog 進入該檔案所在資料夾
            // -------------------------------------------------
            if (!string.IsNullOrWhiteSpace(currentPath))
            {
                try
                {
                    string? directory =
                        Path.GetDirectoryName(currentPath);

                    if (!string.IsNullOrWhiteSpace(directory) &&
                        Directory.Exists(directory))
                    {
                        dialog.InitialDirectory = directory;
                    }
                }
                catch
                {
                    // 路徑格式異常時，使用 Dialog 預設位置
                }
            }

            return dialog.ShowDialog() == true
                ? dialog.FileName
                : null;
        }

        /// <summary>
        /// 開啟資料夾選擇視窗。
        ///
        /// 如果 currentPath 是有效資料夾：
        ///     Dialog 直接進入該資料夾。
        ///
        /// 如果 currentPath 沒有值或資料夾不存在：
        ///     使用系統預設位置。
        /// </summary>
        public static string? BrowseFolder(
            string? currentPath,
            string? title = null)
        {
#if NET8_0_OR_GREATER
            var dialog = new OpenFolderDialog();

            if (!string.IsNullOrWhiteSpace(title))
                dialog.Title = title;

            if (!string.IsNullOrWhiteSpace(currentPath))
            {
                try
                {
                    if (Directory.Exists(currentPath))
                        dialog.InitialDirectory = currentPath;
                }
                catch
                {
                    // 路徑格式異常時，使用 Dialog 預設位置
                }
            }

            return dialog.ShowDialog() == true
                ? dialog.FolderName
                : null;
#else
            // .NET 6 / Windows 7 相容路徑：使用 WinForms 資料夾選擇器。
            using var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                ShowNewFolderButton = true
            };

            if (!string.IsNullOrWhiteSpace(title))
                dialog.Description = title;

            if (!string.IsNullOrWhiteSpace(currentPath))
            {
                try
                {
                    if (Directory.Exists(currentPath))
                        dialog.SelectedPath = currentPath;
                }
                catch
                {
                    // 路徑格式異常時，使用 Dialog 預設位置
                }
            }

            return dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK
                ? dialog.SelectedPath
                : null;
#endif
        }
    }
}