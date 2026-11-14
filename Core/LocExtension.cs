using System;
using System.Windows.Markup;

namespace QuickPlayCSharp.Core
{
    /// <summary>在 XAML 載入時取得目前介面語言的文字資源。</summary>
    [MarkupExtensionReturnType(typeof(string))]
    public sealed class LocExtension : MarkupExtension
    {
        public string Key { get; set; }

        public LocExtension(string key) => Key = key;

        public override object ProvideValue(IServiceProvider serviceProvider) =>
            LocalizationManager.GetString(Key);
    }
}
