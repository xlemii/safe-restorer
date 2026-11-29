using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace SafeRestorer.App.Infrastructure;

/// <summary>
/// Gives screen readers a name for buttons, check boxes and radio buttons whose content is a layout
/// (icon + text, title + description) instead of plain text. The first text becomes the name and the rest
/// the help text; icon glyphs are ignored. Controls that already have a name are left alone.
/// Turned on by the control styles: <c>&lt;Setter Property="l:AccessibleNames.Auto" Value="True" /&gt;</c>.
/// </summary>
public static class AccessibleNames
{
    public static readonly DependencyProperty AutoProperty = DependencyProperty.RegisterAttached(
        "Auto", typeof(bool), typeof(AccessibleNames), new PropertyMetadata(false, OnAutoChanged));

    public static bool GetAuto(DependencyObject d) => (bool)d.GetValue(AutoProperty);
    public static void SetAuto(DependencyObject d, bool value) => d.SetValue(AutoProperty, value);

    private static void OnAutoChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ContentControl control || e.NewValue is not true) return;
        control.Loaded -= OnLoaded;
        control.Loaded += OnLoaded;
    }

    private static void OnLoaded(object sender, RoutedEventArgs e) => Apply((ContentControl)sender);

    private static void Apply(ContentControl control)
    {
        if (!string.IsNullOrWhiteSpace(AutomationProperties.GetName(control))) return;
        if (control.Content is string or null) return; // plain text is announced already

        var texts = new List<string>();
        Collect(control, texts);
        if (texts.Count == 0) return;
        control.SetCurrentValue(AutomationProperties.NameProperty, texts[0]);
        if (texts.Count > 1 && string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(control)))
            control.SetCurrentValue(AutomationProperties.HelpTextProperty, string.Join(" ", texts.Skip(1)));
    }

    private static void Collect(DependencyObject node, List<string> texts)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is TextBlock { Text.Length: > 0 } text && !IsIcon(text) && text.Visibility == Visibility.Visible)
                texts.Add(text.Text.Trim());
            Collect(child, texts);
        }
    }

    private static bool IsIcon(TextBlock text) =>
        text.FontFamily.Source.Contains("Icons", StringComparison.OrdinalIgnoreCase)
        || text.FontFamily.Source.Contains("MDL2", StringComparison.OrdinalIgnoreCase);
}
