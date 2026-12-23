using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BimmerDock.Ista;
using ESeriesRepair.Controls;
using ESeriesRepair.Core.Library;
using ESeriesRepair.Core.Pages;
using ESeriesRepair.Localization;
using ESeriesRepair.Services;

namespace ESeriesRepair.ViewModels;

/// <param name="Label">"34 11 2AZ"</param>
/// <param name="Rows">Those for this car, or all with the number when there are only values for others.</param>
/// <param name="Note">What the reader has to check; null: nothing.</param>
public sealed record TorqueChoice(string Label, IReadOnlyList<TorqueRow> Rows, string? Note)
{
    public bool Names(TorqueRow row) => Rows.Any(r => ReferenceEquals(r, row));
}

/// <summary>Everything a page needs from the library, read in one go.</summary>
public sealed record LoadedPage(Page Page, ILookup<string, Document> Links, ILookup<string, ImageSource> Pictures, IReadOnlyDictionary<(NeedKind, string), string> Equipment)
{
    public static LoadedPage Read(RepairLibrary library, Document document, VehicleFilter vehicle, bool showOthers)
    {
        var page = new PageFilter(library.Parts(document.Id), vehicle, library.Cars, library.FitOf(document.Fit), showOthers).Apply(PageReader.Read(library.ReadPage(document.Id)));
        // The same picture often stands on a page more than once
        var images = new Dictionary<int, ImageSource>();
        var pictures = library.Pictures(document.Id).Where(p => p.Film.Length == 0).ToList();
        foreach (int id in pictures.Select(p => p.Id).Distinct())
        {
            if (ImageOf(library.ReadPicture(id)) is { } image)
                images[id] = image;
        }
        // A target for other cars is no choice, unless all of them are
        var links = library.Links(document.Id).SelectMany(l =>
        {
            var mine = l.Where(d => vehicle.IsEmpty || library.FitOf(d.Fit)?.Applies(vehicle) != false).ToList();
            return (mine.Count > 0 ? mine : l.ToList()).Select(d => (l.Key, d));
        });
        return new LoadedPage(page, links.ToLookup(l => l.Key, l => l.d, StringComparer.OrdinalIgnoreCase),
            pictures.Where(p => images.ContainsKey(p.Id)).ToLookup(p => p.Link, p => images[p.Id], StringComparer.OrdinalIgnoreCase), library.Equipment);
    }

    static BitmapImage? ImageOf(byte[] data)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = new MemoryStream(data);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException or OverflowException)
        {
            Log.Error("A picture cannot be read", ex);
            return null;
        }
    }

    /// <summary>The entries of the page with the number that a link named; one can have several rows.</summary>
    public IReadOnlyList<TorqueRow> RowsWith(string number) =>
        Page.Blocks.OfType<Table>().SelectMany(t => t.Rows).Select(r => r.Torque).OfType<TorqueRow>().Where(r => r.Number == number).Distinct<TorqueRow>(ReferenceEqualityComparer.Instance).ToList();

    /// <summary>What a link to the page of tightening torques means for this car; null: it names no row, or this is no such page.</summary>
    public TorqueChoice? TorqueFor(Document target, string text, VehicleFilter car)
    {
        if (target.Kind != DocumentKind.Torque || TorqueRow.NumberIn(text) is not { } number)
            return null;
        // "refer to tightening torques 34 32 1AZ"
        string label = Regex.Match(text.Trim(), @"(\d\d\s\d\d\s)?\S+$").Value;
        // Each "2AZ" can stand there several times, for different cars: what to take is for the reader to see
        var rows = RowsWith(number);
        var fitting = rows.Where(r => r.MayBeFor(car)).ToList();
        string? note = rows.Count == 0 ? Loc.T("Row.None", label)
            : fitting.Count == 0 ? Loc.T("Row.Others", label)
            : fitting.Count > 1 ? Loc.T("Row.Several", label, fitting.Count)
            : fitting[0].LimitsFor(car) is { Count: > 0 } limits ? Loc.T("Row.Limits", label, string.Join(", ", limits)) : null;
        return new TorqueChoice(label, fitting.Count > 0 ? fitting : rows, note);
    }

    public PageContext Context(Action<FollowedLink> open, Action<ImageSource> enlarge, Action<string> play, Action showOthers, Predicate<TorqueRow>? wanted = null) =>
        new(link => Links[link].ToList(), link => Pictures[link].ToList(), open, enlarge, play, showOthers) { Equipment = Equipment, Wanted = wanted };
}
