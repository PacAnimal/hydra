using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Tests.Desktops;

// a user's copy in a desktop's app, done once the display server serves it, and pastes there
internal static class DesktopClipboard
{
    // the probe answers once it has asked for the selection, before the display server has taken its copy; a user's copy
    // is done before they move, so wait until the display server serves it (mutter has no data-control for wl-paste, so
    // gnome, and kde alike, ask the fake portal backend, which hears the compositor's owner changes whether or not hydra
    // listens yet)
    internal static async Task Copy(Probe probe, DesktopKind kind, Desktop desktop, object command, string reply,
        string? text)
    {
        var before = kind is DesktopKind.Gnome or DesktopKind.Kde
            ? (await Selection(desktop))?.Serial
              ?? throw new AssertionException($"{desktop.Name}'s fake portal backend did not answer Control.Selection")
            : 0;
        var reader = ReaderFor(kind);
        var typesBefore = reader != null && text != null ? await Output(desktop, reader.File, reader.Types, Bound) : null;
        await probe.Command(command, reply);
        if (kind is DesktopKind.Gnome or DesktopKind.Kde)
            await OwnerTaken(desktop, before, text);
        else if (reader != null)
            await Served(desktop, reader, typesBefore, text);
    }

    // how a desktop's clipboard is read from outside it: the type listing, and the text
    private sealed record ClipboardReader(string File, string[] Types, string[] Text);

    private static ClipboardReader? ReaderFor(DesktopKind kind) => kind switch
    {
        DesktopKind.Openbox or DesktopKind.KdeX11 => new ClipboardReader("xclip",
            ["-o", "-selection", "clipboard", "-t", "TARGETS"], ["-o", "-selection", "clipboard"]),
        DesktopKind.Hyprland => new ClipboardReader("wl-paste", ["--list-types"], ["--no-newline"]),
        _ => null,
    };

    private static readonly string[] TextTypes = ["text/plain;charset=utf-8", "text/plain", "UTF8_STRING", "STRING"];

    private static bool ListsText(string? types) =>
        types != null && types.Split('\n', StringSplitOptions.TrimEntries).Any(TextTypes.Contains);

    // a full read of a large copy pulls it all through the app, so text is read only once the listing has gained a text
    // type, or (text listed already before the copy) at most this often
    private static readonly TimeSpan FullReadEvery = TimeSpan.FromMilliseconds(500);

    // polls until the display server serves text, or for a png lists image/png, bounded; a reader is never killed before
    // the bound, as gtk can wedge when the far end of a large transfer goes away
    private static async Task Served(Desktop desktop, ClipboardReader reader, string? typesBefore, string? text)
    {
        var bound = Stopwatch.StartNew();
        var readText = text != null && ListsText(typesBefore);
        Stopwatch? sinceRead = null;
        string? last = null;
        while (bound.Elapsed < Bound)
        {
            if (text == null)
            {
                last = await Output(desktop, reader.File, reader.Types, Remaining(bound));
                if (last != null && last.Contains("image/png"))
                    return;
            }
            else if (!readText)
            {
                readText = ListsText(await Output(desktop, reader.File, reader.Types, Remaining(bound)));
            }
            if (text != null && readText && (sinceRead == null || sinceRead.Elapsed >= FullReadEvery))
            {
                sinceRead = Stopwatch.StartNew();
                last = await Output(desktop, reader.File, reader.Text, Remaining(bound));
                if (last == text)
                    return;
            }
            await Task.Delay(50);
        }
        var wanted = text != null ? $"{text.Length} chars starting '{Prefix(text)}'" : "image/png";
        var got = last != null ? $"{last.Length} chars starting '{Prefix(last)}'" : "nothing";
        Assert.Fail($"{desktop.Name} never served the copy over {Bound} through {reader.File}: wanted {wanted}, got {got}");
    }

    private static TimeSpan Remaining(Stopwatch bound) =>
        Bound - bound.Elapsed > TimeSpan.FromSeconds(1) ? Bound - bound.Elapsed : TimeSpan.FromSeconds(1);

    private static string Prefix(string s) => s.Length <= 40 ? s : s[..40];

    // the stdout of a run, or null if it failed, printed nothing or outlasted timeout: not served yet
    private static async Task<string?> Output(Desktop desktop, string file, string[] args, TimeSpan timeout)
    {
        using var process = Process.Start(desktop.Process(file, args))
            ?? throw new InvalidOperationException($"{file} did not start");
        process.StandardInput.Close();
        _ = process.StandardError.ReadToEndAsync();
        using var timeoutSource = new CancellationTokenSource(timeout);
        try
        {
            var output = await process.StandardOutput.ReadToEndAsync(timeoutSource.Token);
            await process.WaitForExitAsync(timeoutSource.Token);
            return process.ExitCode == 0 && output.Length > 0 ? output : null;
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            return null;
        }
    }

    // polls the fake portal backend until a change after serial before is another client's, offering the copy's type
    private static async Task OwnerTaken(Desktop desktop, uint before, string? text)
    {
        string[] wanted = text != null ? ["text/plain;charset=utf-8", "text/plain"] : ["image/png"];
        var bound = Stopwatch.StartNew();
        PortalSelection? last;
        do
        {
            last = await Selection(desktop);
            if (last is { SessionOwns: false } && last.Serial > before && last.MimeTypes.Intersect(wanted).Any())
                return;
            await Task.Delay(50);
        } while (bound.Elapsed < Bound);
        var got = last != null
            ? $"serial {last.Serial}, session owns: {last.SessionOwns}, types [{string.Join(", ", last.MimeTypes)}]"
            : "no answer";
        Assert.Fail($"{desktop.Name}'s compositor never reported another client's copy after serial {before} over {Bound}: " +
                    $"wanted one of [{string.Join(", ", wanted)}], got {got}");
    }

    // the latest owner change the fake portal backend heard of, or null if gdbus failed or its answer did not parse
    private static async Task<PortalSelection?> Selection(Desktop desktop)
    {
        var output = await Output(desktop, "gdbus", ["call", "--session",
            "--dest", "org.freedesktop.impl.portal.desktop.hydratest", "--object-path", "/org/hydratest/Control",
            "--method", "org.hydratest.Control.Selection"], TimeSpan.FromSeconds(2));
        var match = output != null ? SelectionReply.Match(output) : null;
        if (match is not { Success: true })
            return null;
        var types = Regex.Matches(match.Groups["types"].Value, @"'((?:[^'\\]|\\.)*)'").Select(m => m.Groups[1].Value);
        return new PortalSelection(uint.Parse(match.Groups["serial"].Value), match.Groups["owns"].Value == "true",
            [.. types]);
    }

    // gdbus's text for (ubas): (uint32 3, false, ['text/plain', 'text/plain;charset=utf-8']), an empty list as @as []
    private static readonly Regex SelectionReply = new(
        @"^\(\s*(?:uint32\s+)?(?<serial>\d+)\s*,\s*(?<owns>true|false)\s*,\s*(?:@as\s+)?\[(?<types>.*)\]\s*,?\s*\)\s*$",
        RegexOptions.CultureInvariant | RegexOptions.Singleline);

    private sealed record PortalSelection(uint Serial, bool SessionOwns, string[] MimeTypes);

    // pastes until the app reads expected, bounded; the last read
    internal static async Task<string> PasteUntil(Probe probe, string expected)
    {
        var bound = Stopwatch.StartNew();
        string pasted;
        do
        {
            var reply = await probe.Command(new { paste = true }, "pasted");
            pasted = reply.GetProperty("pasted").GetString() ?? "";
        } while (pasted != expected && bound.Elapsed < Bound);
        return pasted;
    }
}
