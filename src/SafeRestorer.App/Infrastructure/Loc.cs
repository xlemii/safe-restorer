using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;

namespace SafeRestorer.App.Infrastructure;

/// <summary>Very small localization service: Polish and English, switchable at runtime.</summary>
public sealed class Loc : INotifyPropertyChanged
{
    public static Loc Instance { get; } = new();

    private Dictionary<string, string> _table = Strings.Polish;

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? LanguageChanged;

    public string Language { get; private set; } = "pl";
    public CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("pl-PL");

    public string this[string key] =>
        _table.TryGetValue(key, out var text) ? text
        : Strings.English.TryGetValue(key, out var fallback) ? fallback
        : key;

    public string Format(string key, params object?[] args) => string.Format(Culture, this[key], args);

    public void SetLanguage(string language)
    {
        Language = language == "en" ? "en" : "pl";
        _table = Language == "en" ? Strings.English : Strings.Polish;
        Culture = CultureInfo.GetCultureInfo(Language == "en" ? "en-US" : "pl-PL");
        Thread.CurrentThread.CurrentCulture = Culture;
        Thread.CurrentThread.CurrentUICulture = Culture;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(Binding.IndexerName));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
        LanguageChanged?.Invoke();
    }

    public static string DefaultLanguage =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "pl" ? "pl" : "en";
}

/// <summary>XAML shortcut: <c>Text="{l:T Backup_Title}"</c> binds to the current translation.</summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class T(string key) : MarkupExtension
{
    public string Key { get; set; } = key;

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding($"[{Key}]") { Source = Loc.Instance, Mode = BindingMode.OneWay }.ProvideValue(serviceProvider);
}
