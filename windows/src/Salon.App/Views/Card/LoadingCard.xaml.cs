using System.Globalization;
using Microsoft.UI.Xaml.Controls;
using Salon.App.Model;

namespace Salon.App.Views.Card;

/// <summary>"Choosing a work" → "Fetching from &lt;shortName&gt;", the next "No.", a skeleton.</summary>
public sealed partial class LoadingCard : UserControl
{
    public LoadingCard() => InitializeComponent();

    public void Update(AppModel model)
    {
        var culture = CultureInfo.CurrentCulture;
        var name = model.Phase.Kind == PhaseKind.Loading ? model.Phase.SourceName : null;
        StatusText.Text = (name is null ? "Choosing a work" : $"Fetching from {name}").ToUpper(culture);
        NumberText.Text = $"No. {model.NextNumber}".ToUpper(culture);
    }
}
