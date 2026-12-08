using Microsoft.UI.Xaml.Controls;
using Salon.App.Model;
using Salon.App.Views.Components;
using Salon.Core.Storage;

namespace Salon.App.Views.Card;

/// <summary>The museum card (Swift's MuseumCard).</summary>
public sealed partial class IdleCard : UserControl
{
    public IdleCard()
    {
        InitializeComponent();
        Plate.MaxWorkWidth = Themes.Tokens.Double("SalonCardWorkMaxWidth", 300);
        Plate.MaxWorkHeight = Themes.Tokens.Double("SalonCardWorkMaxHeight", 192);
    }

    public void Update(AppModel model, HistoryEntry entry)
    {
        Plate.Show(model.ImageFile(entry));
        var header = DateText.Hung(entry.ShownAt) + (model.IsPaused ? " · Paused" : "");
        Label.Show(entry, model.Source(entry.Artwork.SourceId), header, collapsible: true);
    }
}
