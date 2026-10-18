using System;
using System.Linq;
using System.Windows;

namespace QuickPlayCSharp
{
    /// <summary>
    /// Displays WPF message boxes owned by the active application window and temporarily
    /// raises that owner to Topmost so the message is not hidden behind other windows.
    /// Existing MessageBox.Show call signatures are accepted through positional arguments.
    /// </summary>
    public static class TopmostMessageBox
    {
        public static MessageBoxResult Show(params object[] args)
        {
            args ??= Array.Empty<object>();
            int i = 0;
            Window? owner = null;
            if (args.Length > 0 && args[0] is Window explicitOwner)
            {
                owner = explicitOwner;
                i++;
            }

            string text = i < args.Length ? args[i++] as string ?? Convert.ToString(args[i - 1]) ?? string.Empty : string.Empty;
            string caption = "";
            MessageBoxButton buttons = MessageBoxButton.OK;
            MessageBoxImage image = MessageBoxImage.None;
            MessageBoxResult defaultResult = MessageBoxResult.None;
            MessageBoxOptions options = MessageBoxOptions.None;

            if (i < args.Length && args[i] is string captionArg) { caption = captionArg; i++; }
            if (i < args.Length && args[i] is MessageBoxButton buttonArg) { buttons = buttonArg; i++; }
            if (i < args.Length && args[i] is MessageBoxImage imageArg) { image = imageArg; i++; }
            if (i < args.Length && args[i] is MessageBoxResult resultArg) { defaultResult = resultArg; i++; }
            if (i < args.Length && args[i] is MessageBoxOptions optionsArg) { options = optionsArg; }

            if (owner == null && Application.Current != null)
            {
                owner = Application.Current.Windows.Cast<Window>().FirstOrDefault(w => w.IsActive)
                    ?? Application.Current.MainWindow
                    ?? Application.Current.Windows.Cast<Window>().FirstOrDefault(w => w.IsVisible);
            }

            if (owner == null || !owner.IsVisible)
            {
                return MessageBox.Show(text, caption, buttons, image, defaultResult, options);
            }

            bool wasTopmost = owner.Topmost;
            try
            {
                owner.Topmost = true;
                owner.Activate();
                return MessageBox.Show(owner, text, caption, buttons, image, defaultResult, options);
            }
            finally
            {
                if (!wasTopmost && owner.IsLoaded)
                    owner.Topmost = false;
            }
        }
    }
}
