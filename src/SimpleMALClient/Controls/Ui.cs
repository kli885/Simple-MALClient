using SimpleMALClient.Services;
using Microsoft.UI.Xaml;

namespace SimpleMALClient.Controls;

/// <summary>Small helpers callable from x:Bind.</summary>
public static class Ui
{
    public static Visibility VisibleIf(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// The grey text beside a page's title that says how old its data is. Only while MyAnimeList can't be
    /// reached: otherwise pages refresh themselves, so it would just be clutter.
    /// </summary>
    /// <param name="at">When it was downloaded (null = nothing showing).</param>
    /// <param name="always">Show it while online too.</param>
    public static string LastUpdated(DateTime? at, bool always = false) =>
        at is null || (AppServices.Connection.IsReachable && !always) ? "" : $"Last updated {When(at.Value)}";

    /// <summary>"10:33 PM", "yesterday, 10:33 PM" or "Dec 20, 10:33 PM"</summary>
    public static string When(DateTime at)
    {
        var time = $"{at:t}".Replace(' ', '\u00A0'); // non-breaking space (&nbsp;), so "PM" stays with the time
        if (at.Date == DateTime.Today) return time;
        if (at.Date == DateTime.Today.AddDays(-1)) return $"yesterday, {time}";
        return at.Year == DateTime.Today.Year ? $"{at:MMM d}, {time}" : $"{at:MMM d yyyy}, {time}";
    }

    public static Visibility VisibleIfText(string? value) =>
        string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
}
