using System.Globalization;
using Microsoft.UI.Xaml.Controls;
using Salon.App.Model;

namespace Salon.App.Views.Card;

/// <summary>"&lt;source&gt; · not responding", "Couldn’t fetch a new work", the retry time, and the ways out.</summary>
public sealed partial class FailedCard : UserControl
{
    private AppModel? _model;

    public FailedCard()
    {
        InitializeComponent();
        TryAgainButton.Click += (_, _) => _model?.TryAgain();
        AnotherButton.Click += (_, _) => _model?.UseAnotherMuseum();
        SettingsLink.Click += (_, _) => CheckSourcesRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>"Check sources in Settings…".</summary>
    public event EventHandler? CheckSourcesRequested;

    public void Update(AppModel model)
    {
        _model = model;
        var phase = model.Phase;
        var name = phase.SourceId is { } id ? model.Source(id)?.Info.Name : null;
        SourceText.Text = $"{name ?? "Museums"} · not responding".ToUpper(CultureInfo.CurrentCulture);
        var message = (phase.Message ?? "").Trim();
        var retry = model.RetryMinutes is { } minutes
            ? $" Salon will try again in {minutes} minute{(minutes == 1 ? "" : "s")}."
            : "";
        ExplanationText.Text = $"{message} Your wallpaper stays as it is.{retry}".Trim();
    }

    /// <summary>Puts keyboard focus on Try Again (the default action) when the card opens.</summary>
    public void FocusDefault() => TryAgainButton.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
}
