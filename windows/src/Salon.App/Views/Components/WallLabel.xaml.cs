using System.Globalization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Salon.App.Model;
using Salon.App.Themes;
using Salon.Core.Models;
using Salon.Core.Sources;
using Salon.Core.Storage;

namespace Salon.App.Views.Components;

/// <summary>The wall label (Swift's WallLabel, DescriptionText, SummaryCredit and MuseumLink together).</summary>
public sealed partial class WallLabel : UserControl
{
    private HistoryEntry? _entry;
    private IArtSource? _source;
    private string _header = "";
    private bool _collapsible;
    private bool _expanded;
    private bool _trimmed;

    public WallLabel()
    {
        InitializeComponent();
        DescriptionText.IsTextTrimmedChanged += (_, _) => UpdateMore();
        MoreButton.Click += (_, _) => SetExpanded(!_expanded);
        CreditLink.Click += (_, _) => Launch.OpenUri(_entry?.Artwork.SummaryUrl);
        MuseumLink.Click += (_, _) => Launch.OpenUri(_entry?.Artwork.ObjectUrl);
        // The inline links take their colours from the theme when built; rebuild them when it changes.
        ActualThemeChanged += (_, _) => { if (_entry is not null) Render(); };
    }

    /// <summary>Raised when More / Less changes the label's height.</summary>
    public event EventHandler? ExpandedChanged;

    /// <summary>Shows an entry. <paramref name="header"/> is the left caps line ("8 November · Paused");
    /// <paramref name="collapsible"/> cuts the description to five lines with a fade and More (the card).
    /// The More state is kept while the same work is shown.</summary>
    public void Show(HistoryEntry entry, IArtSource? source, string header, bool collapsible)
    {
        if (_entry?.Id != entry.Id) _expanded = false;
        _entry = entry;
        _source = source;
        _header = header;
        _collapsible = collapsible;
        Render();
    }

    private void Render()
    {
        if (_entry is not { } entry) return;
        var artwork = entry.Artwork;
        var culture = CultureInfo.CurrentCulture;

        HeaderText.Text = _header.ToUpper(culture);
        NumberText.Text = $"No. {entry.Number}".ToUpper(culture);

        // "REMBRANDT (1606–1669)": only the name is the link; the nationality goes below.
        ArtistText.Inlines.Clear();
        if (artwork.Artist is { } artist)
        {
            var details = new ArtistDetails(artwork.ArtistDetails);
            ArtistBlock.Visibility = Visibility.Visible;
            ArtistText.Inlines.Add(LinkOrRun(artist.ToUpper(culture), artwork.ArtistWikipediaUrl, "SalonInk2Brush"));
            if (details.Lifespan is { } lifespan)
                ArtistText.Inlines.Add(new Run { Text = $" ({lifespan})".ToUpper(culture), Foreground = Brush("SalonInk3Brush") });
            NationalityText.Text = details.Nationality ?? "";
            NationalityText.Visibility = details.Nationality is null ? Visibility.Collapsed : Visibility.Visible;
        }
        else
        {
            ArtistBlock.Visibility = Visibility.Collapsed;
        }

        // The title (linked when matched), then ", <date>" in ink2, not underlined.
        TitleText.Inlines.Clear();
        TitleText.Inlines.Add(LinkOrRun(artwork.Title, artwork.TitleWikipediaUrl, "SalonInkBrush"));
        if (artwork.Date is { } date)
            TitleText.Inlines.Add(new Run { Text = $", {date}", Foreground = Brush("SalonInk2Brush") });

        // "Oil on canvas · 45.5 × 41 cm", then the museum (linked when matched).
        MetaText.Inlines.Clear();
        var line = string.Join(" · ", new[] { artwork.Medium, artwork.Dimensions }.Where(s => !string.IsNullOrEmpty(s)));
        if (line.Length > 0)
        {
            MetaText.Inlines.Add(new Run { Text = line });
            MetaText.Inlines.Add(new LineBreak());
        }
        MetaText.Inlines.Add(LinkOrRun(artwork.Museum, artwork.MuseumWikipediaUrl, "SalonInk3Brush"));

        // The description, its credit.
        var hasSummary = !string.IsNullOrWhiteSpace(artwork.Summary);
        DescriptionRule.Visibility = Show(hasSummary);
        DescriptionBlock.Visibility = Show(hasSummary);
        DescriptionText.Text = artwork.Summary ?? "";
        ApplyDescriptionLimit();

        var credit = hasSummary ? artwork.SummaryCredit : null;
        CreditLink.Content = credit is null ? null : $"From {credit}".ToUpper(culture);
        CreditText.Text = credit is null ? "" : $"From {credit}".ToUpper(culture);
        CreditLink.Visibility = Show(credit is not null && artwork.SummaryUrl is not null);
        CreditText.Visibility = Show(credit is not null && artwork.SummaryUrl is null);

        // "View at the Rijksmuseum ↗".
        if (artwork.ObjectUrl is { } url)
        {
            MuseumLink.Visibility = Visibility.Visible;
            MuseumLink.Content = MuseumLabel(artwork, url) + " ↗";
            ToolTipService.SetToolTip(MuseumLink, $"Open {Launch.DisplayHost(url)} in your browser");
        }
        else
        {
            MuseumLink.Visibility = Visibility.Collapsed;
        }
    }

    private string MuseumLabel(Artwork artwork, Uri url)
    {
        if (url.Host.Contains("wikipedia.org", StringComparison.OrdinalIgnoreCase)) return "Read on Wikipedia";
        if (artwork.SourceId == WikidataSource.SourceId) return "View at the museum";
        return "View at " + (_source?.Info.ShortName ?? artwork.Museum);
    }

    private void SetExpanded(bool expanded)
    {
        _expanded = expanded;
        ApplyDescriptionLimit();
        ExpandedChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Five lines (105 px) with a fade while collapsed; in full when expanded or not collapsible.</summary>
    private void ApplyDescriptionLimit()
    {
        var limit = _collapsible && !_expanded;
        DescriptionText.MaxLines = limit ? 5 : 0;
        DescriptionText.TextTrimming = limit ? TextTrimming.CharacterEllipsis : TextTrimming.None;
        UpdateMore();
    }

    private void UpdateMore()
    {
        if (_collapsible && !_expanded) _trimmed = DescriptionText.IsTextTrimmed;
        var needsMore = _collapsible && (_expanded || _trimmed);
        MoreButton.Visibility = Show(needsMore);
        DescriptionFade.Visibility = Show(needsMore && !_expanded);
        MoreText.Text = _expanded ? "Less" : "More";
        MoreChevronRotation.Angle = _expanded ? 180 : 0;
        ToolTipService.SetToolTip(MoreButton, _expanded ? "Show less of the description" : "Read the full description");
    }

    /// <summary>A Wikipedia link inside wrapping text, or plain text when there is no checked match.</summary>
    private Inline LinkOrRun(string text, Uri? url, string brushKey)
    {
        var run = new Run { Text = text };
        if (url is null)
        {
            run.Foreground = Brush(brushKey);
            return run;
        }
        var link = new Hyperlink { Foreground = Brush(brushKey), UnderlineStyle = UnderlineStyle.Single };
        link.Inlines.Add(run);
        link.Click += (_, _) => Launch.OpenUri(url);
        ToolTipService.SetToolTip(link, "Open on Wikipedia");
        return link;
    }

    private SolidColorBrush Brush(string key) => Tokens.ThemeBrush(key, this);

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
}
