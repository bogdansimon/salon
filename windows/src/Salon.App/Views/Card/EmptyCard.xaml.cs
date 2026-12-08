using System.Globalization;
using Microsoft.UI.Xaml.Controls;
using Salon.App.Model;

namespace Salon.App.Views.Card;

/// <summary>The card before the first work has been hung.</summary>
public sealed partial class EmptyCard : UserControl
{
    public EmptyCard() => InitializeComponent();

    public void Update(AppModel model) =>
        CaptionText.Text = $"Salon · No. {model.NextNumber}".ToUpper(CultureInfo.CurrentCulture);
}
