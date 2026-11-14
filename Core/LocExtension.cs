using System;
using System.Windows.Markup;

namespace QuickPlayCSharp.Core
{
    /// <summary>在 XAML 載入時取得目前介面語言的文字資源。</summary>
    [MarkupExtensionReturnType(typeof(string))]
    public sealed class LocExtension : MarkupExtension
    {
        [ConstructorArgument("Key")]
        public string Key { get; set; } = string.Empty;

        // XAML designer and parser require a public parameterless constructor.
        public LocExtension() { }

        public LocExtension(string key) => Key = key;

        public override object ProvideValue(IServiceProvider serviceProvider) =>
            LocalizationManager.GetString(Key);
    }
}
