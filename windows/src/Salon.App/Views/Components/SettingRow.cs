using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Salon.App.Views.Components;

/// <summary>A settings row (Swift's SettingRow): a title and an optional help line on the left, the control
/// (the row's content) on the right. Its look is the implicit style in Themes/Styles.xaml.</summary>
public sealed partial class SettingRow : ContentControl
{
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(SettingRow), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty HelpProperty =
        DependencyProperty.Register(nameof(Help), typeof(string), typeof(SettingRow), new PropertyMetadata(string.Empty, OnHelpChanged));

    public static readonly DependencyProperty HelpVisibilityProperty =
        DependencyProperty.Register(nameof(HelpVisibility), typeof(Visibility), typeof(SettingRow), new PropertyMetadata(Visibility.Collapsed));

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>The help line under the title; hidden when empty.</summary>
    public string Help
    {
        get => (string)GetValue(HelpProperty);
        set => SetValue(HelpProperty, value);
    }

    /// <summary>Follows <see cref="Help"/>: visible when it has text. Read by the template.</summary>
    public Visibility HelpVisibility
    {
        get => (Visibility)GetValue(HelpVisibilityProperty);
        private set => SetValue(HelpVisibilityProperty, value);
    }

    private static void OnHelpChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var row = (SettingRow)d;
        row.HelpVisibility = string.IsNullOrEmpty(e.NewValue as string) ? Visibility.Collapsed : Visibility.Visible;
    }
}
