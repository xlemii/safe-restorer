using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;

namespace SafeRestorer.App.Infrastructure;

/// <summary>
/// Central place for UI texts (English). Keeping texts in one table makes wording consistent and leaves the
/// door open for translations later.
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    public static Loc Instance { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    public CultureInfo Culture { get; } = CultureInfo.GetCultureInfo("en-US");

    public string this[string key] => Strings.Table.TryGetValue(key, out var text) ? text : key;

    public string Format(string key, params object?[] args) => string.Format(Culture, this[key], args);

    /// <summary>Use English number and date formats everywhere, regardless of the Windows language.</summary>
    public void Apply()
    {
        Thread.CurrentThread.CurrentCulture = Culture;
        Thread.CurrentThread.CurrentUICulture = Culture;
        CultureInfo.DefaultThreadCurrentCulture = Culture;
        CultureInfo.DefaultThreadCurrentUICulture = Culture;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(Binding.IndexerName));
    }
}

/// <summary>XAML shortcut: <c>Text="{l:T Backup_Title}"</c> binds to the text with that key.</summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class T(string key) : MarkupExtension
{
    public string Key { get; set; } = key;

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding($"[{Key}]") { Source = Loc.Instance, Mode = BindingMode.OneWay }.ProvideValue(serviceProvider);
}
