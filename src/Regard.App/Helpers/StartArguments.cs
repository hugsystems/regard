namespace Regard.App.Helpers;

/// <summary>
/// Command line of the app: <c>--demo</c> (fictional data, own data folder), <c>--demo-reset</c> (demo, regenerate the data) and
/// <c>--page contacts|calendar|tasks|settings</c> (start page) and, for screenshots: <c>--select N</c> (select the N-th contact, 0-based), <c>--tab overview|history|appointments|notes|files</c> (detail tab of the contacts page),
/// <c>--capture file.png</c> (render the window content to a PNG and exit), <c>--capture-delay seconds</c>, <c>--lang en|de|system</c> (language of this run, wins over the setting and REGARD_LANG), <c>--dialog new-contact|edit-contact</c> (screenshots: open the contact editor on the contacts page), <c>--size WxH</c> (window size in device-independent pixels for the capture, default 1360x840, smallest 1000x650). Unknown arguments are ignored.
/// </summary>
public sealed record StartArguments(bool Demo, bool DemoReset, string? Page, int? Select = null, string? Capture = null, double CaptureDelay = 4, string? Tab = null,
    int? Width = null, int? Height = null, string? Lang = null, string? Dialog = null)
{
    public static StartArguments Empty { get; } = new(false, false, null);

    /// <summary>Parses "1000x650" (device-independent pixels); null for anything else or sizes outside 400..4000.</summary>
    public static (int Width, int Height)? ParseSize(string? text)
    {
        if (text is null) return null;
        var parts = text.Trim().ToLowerInvariant().Split('x');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var w) || !int.TryParse(parts[1], out var h)) return null;
        return w is >= 400 and <= 4000 && h is >= 300 and <= 4000 ? (w, h) : null;
    }

    public static StartArguments Parse(IEnumerable<string> args)
    {
        bool demo = false, reset = false;
        string? page = null, capture = null, tab = null, lang = null, dialog = null;
        int? select = null, width = null, height = null;
        var delay = 4.0;
        var list = args.ToList();
        string? ValueAfter(int i) => i + 1 < list.Count && !list[i + 1].StartsWith("--", StringComparison.Ordinal) ? list[i + 1] : null;
        for (var i = 0; i < list.Count; i++)
        {
            var arg = list[i];
            if (arg.Equals("--demo", StringComparison.OrdinalIgnoreCase)) demo = true;
            else if (arg.Equals("--demo-reset", StringComparison.OrdinalIgnoreCase)) { demo = true; reset = true; }
            else if (arg.Equals("--page", StringComparison.OrdinalIgnoreCase) && ValueAfter(i) is { } p) { page = p.Trim().ToLowerInvariant(); i++; }
            else if (arg.Equals("--select", StringComparison.OrdinalIgnoreCase) && ValueAfter(i) is { } s) { if (int.TryParse(s, out var n) && n >= 0) select = n; i++; }
            else if (arg.Equals("--tab", StringComparison.OrdinalIgnoreCase) && ValueAfter(i) is { } t) { tab = t.Trim().ToLowerInvariant(); i++; }
            else if (arg.Equals("--capture", StringComparison.OrdinalIgnoreCase) && ValueAfter(i) is { } c) { capture = c; i++; }
            else if (arg.Equals("--dialog", StringComparison.OrdinalIgnoreCase) && ValueAfter(i) is { } dlg) { dialog = dlg.Trim().ToLowerInvariant(); i++; }
            else if (arg.Equals("--lang", StringComparison.OrdinalIgnoreCase) && ValueAfter(i) is { } lg) { lang = lg.Trim(); i++; }
            else if (arg.Equals("--size", StringComparison.OrdinalIgnoreCase) && ValueAfter(i) is { } sz)
            {
                if (ParseSize(sz) is { } size) { width = size.Width; height = size.Height; }
                i++;
            }
            else if (arg.Equals("--capture-delay", StringComparison.OrdinalIgnoreCase) && ValueAfter(i) is { } d)
            {
                if (double.TryParse(d, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var secs) && secs >= 0) delay = secs;
                i++;
            }
        }
        return new StartArguments(demo, reset, page, select, capture, delay, tab, width, height, lang, dialog);
    }
}

/// <summary>Key of the single instance: the demo mode never hands its start over to a real instance (and the other way round).</summary>
public static class InstanceKey
{
    public const string Main = "regard-main";
    public const string Demo = "regard-demo";

    public static string For(bool demo) => demo ? Demo : Main;
}
