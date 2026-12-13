using System.Text;

namespace Hydra.Platform.Linux;

// How Linux file managers put copied files on the clipboard. GNOME's (Nautilus, Nemo, Caja, Thunar) is
// x-special/gnome-copied-files, "copy" or "cut" then a URI a line; KDE's (Dolphin) is text/uri-list (RFC 2483, CRLF,
// '#' comments) beside application/x-kde-cutselection, "1" for a cut. Both read and write all three, so a write offers
// all three and a read prefers GNOME's, which carries its own verb. Nautilus 3.30 to 42 offered its copy as text alone,
// x-special/nautilus-clipboard then GNOME's lines, which a read takes too (Text, a sync's own text type).
internal static class FileClipboard
{
    internal const string Gnome = "x-special/gnome-copied-files";
    internal const string UriList = "text/uri-list";
    internal const string KdeCut = "application/x-kde-cutselection";
    // not a MIME type: what a reader answers with the clipboard's UTF-8 text, however its owner offers it
    internal const string Text = "text";

    private const string NautilusHeader = "x-special/nautilus-clipboard";
    private static readonly UTF8Encoding Strict = new(false, throwOnInvalidBytes: true);

    // the types a file write offers, and nothing else, so a paste into a text field takes nothing
    internal static readonly string[] Offered = [Gnome, UriList, KdeCut];

    // what GLib's g_filename_to_uri leaves unescaped in a path, besides letters and digits
    private const string Unescaped = "-._~!$&'()*+,;=:@/";

    // the files on the clipboard, null when it holds none: read gives a type's bytes, null when it is not offered, and
    // throws ClipboardUnreadableException when an offered one cannot be read, so a file copy is never taken for text. A
    // uri-list may be a browser's copied link, so it is files only when every entry is a file: URI
    internal static CopiedFiles? Read(Func<string, byte[]?> read) =>
        FromFileTypes(read) ?? (read(Text) is { } text ? ParseNautilus(text) : null);

    // whether the file types say files, as Read without the text, which a sync reads anyway and asks IsNautilus of
    internal static bool IsFiles(Func<string, byte[]?> read) => FromFileTypes(type => type == KdeCut ? null : read(type)) != null;

    // whether text is Nautilus 3.30-42's copy
    internal static bool IsNautilus(string? text) =>
        text != null && text.StartsWith(NautilusHeader, StringComparison.Ordinal) && ParseNautilus(Encoding.UTF8.GetBytes(text)) != null;

    // unknown is no files: a file copy that cannot be read is no reason to keep a peer's copy off the clipboard
    internal static bool Holds(Func<bool> check)
    {
        try
        {
            return check();
        }
        catch (ClipboardUnreadableException)
        {
            return false;
        }
    }

    private static CopiedFiles? FromFileTypes(Func<string, byte[]?> read)
    {
        if (read(Gnome) is { Length: > 0 } gnome && ParseGnome(gnome) is { } copied) return copied;
        return read(UriList) is { } list && AllFileUris(list) ? ParseUriList(list, IsKdeCut(read(KdeCut))) : null;
    }

    private static CopiedFiles? ParseNautilus(byte[] text)
    {
        var lines = Lines(text);
        return lines.Count > 1 && lines[0] == NautilusHeader ? ParseGnome([.. lines.Skip(1)]) : null;
    }

    // a GNOME copy, null when the data is not one: no verb, or one that is neither copy nor cut
    internal static CopiedFiles? ParseGnome(byte[] data) => ParseGnome(Lines(data));

    private static CopiedFiles? ParseGnome(List<string?> lines)
    {
        if (lines.Count == 0 || lines[0] is not ("copy" or "cut")) return null;
        return FromUris(lines.Skip(1), lines[0] == "cut");
    }

    internal static CopiedFiles ParseUriList(byte[] data, bool cut) => FromUris(Lines(data).Where(l => l?.StartsWith('#') != true), cut);

    // KDE's mark, "1" for a cut
    internal static bool IsKdeCut(byte[]? data) => data != null && Encoding.ASCII.GetString(data).Trim() == "1";

    internal static byte[] GnomeBytes(IEnumerable<string> paths, bool cut) =>
        Encoding.UTF8.GetBytes(string.Join('\n', [cut ? "cut" : "copy", .. paths.Select(ToUri)]));

    internal static byte[] UriListBytes(IEnumerable<string> paths) => Encoding.UTF8.GetBytes(string.Concat(paths.Select(p => ToUri(p) + "\r\n")));

    internal static byte[] KdeCutBytes(bool cut) => cut ? "1"u8.ToArray() : "0"u8.ToArray();

    // the bytes a write serves for one of the offered types, null for any other
    internal static byte[]? Serve(string type, IReadOnlyList<string> paths, bool cut) => type switch
    {
        Gnome => GnomeBytes(paths, cut),
        UriList => UriListBytes(paths),
        KdeCut => KdeCutBytes(cut),
        _ => null,
    };

    // file:// and the path, every byte outside GLib's unescaped set as %XX of its UTF-8
    internal static string ToUri(string path)
    {
        var uri = new StringBuilder("file://");
        foreach (var b in Encoding.UTF8.GetBytes(path))
        {
            if (char.IsAsciiLetterOrDigit((char)b) || Unescaped.Contains((char)b)) uri.Append((char)b);
            else uri.Append('%').Append(b.ToString("X2"));
        }
        return uri.ToString();
    }

    // the local path a file: URI names (file:///p, file://localhost/p, file:/p, or this host's own name), null for any
    // other: another scheme, another host, an escape that is not one, or a name that is not UTF-8
    internal static string? ToPath(string uri)
    {
        if (!uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return null;
        var rest = uri["file:".Length..];
        if (rest.StartsWith("//"))
        {
            var slash = rest.IndexOf('/', 2);
            if (slash < 0) return null;
            var host = rest[2..slash];
            if (host.Length > 0 && !host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                && !host.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase))
                return null;
            rest = rest[slash..];
        }
        return rest.StartsWith('/') ? Unescape(rest) : null;
    }

    // the escapes decoded and the bytes read as UTF-8, null when an escape is not one or the bytes are not UTF-8
    private static string? Unescape(string escaped)
    {
        var bytes = new List<byte>(escaped.Length);
        var i = 0;
        while (i < escaped.Length)
        {
            var percent = escaped.IndexOf('%', i);
            var end = percent < 0 ? escaped.Length : percent;
            // a run of plain characters at once, so a surrogate pair stays one code point
            if (Encode(escaped[i..end]) is not { } run) return null;
            bytes.AddRange(run);
            if (percent < 0) break;
            if (percent + 2 >= escaped.Length
                || !byte.TryParse(escaped.AsSpan(percent + 1, 2), System.Globalization.NumberStyles.AllowHexSpecifier, null, out var b))
                return null;
            bytes.Add(b);
            i = percent + 3;
        }
        var path = Decode([.. bytes]);
        return path?.Contains('\0') == true ? null : path;
    }

    private static bool AllFileUris(byte[] uriList)
    {
        var uris = Lines(uriList).Where(l => l?.StartsWith('#') != true).ToList();
        return uris.Count > 0 && uris.All(u => u?.StartsWith("file:", StringComparison.OrdinalIgnoreCase) == true);
    }

    // a line that is not UTF-8 names no local file
    private static CopiedFiles FromUris(IEnumerable<string?> uris, bool cut)
    {
        var paths = new List<string>();
        string? notLocal = null;
        foreach (var uri in uris)
        {
            if (uri == null || ToPath(uri) is not { } path) notLocal ??= uri ?? "(not UTF-8)";
            else if (!paths.Contains(path, StringComparer.Ordinal)) paths.Add(path);
        }
        return new CopiedFiles(paths, cut, notLocal);
    }

    // the non-empty lines, each null when it is not UTF-8
    private static List<string?> Lines(byte[] data)
    {
        var lines = new List<string?>();
        foreach (var line in ((ReadOnlySpan<byte>)data).Split((byte)'\n'))
        {
            var bytes = data.AsSpan(line).TrimEnd((byte)'\r');
            if (bytes.Length > 0) lines.Add(Decode(bytes));
        }
        return lines;
    }

    // null for a lone surrogate
    private static byte[]? Encode(string text)
    {
        try
        {
            return Strict.GetBytes(text);
        }
        catch (EncoderFallbackException)
        {
            return null;
        }
    }

    private static string? Decode(ReadOnlySpan<byte> bytes)
    {
        try
        {
            return Strict.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }
}

// files a file manager copied: their local paths in order, each once, and whether they were cut; NotLocal is the first
// entry that names no local file (sftp://host/p, trash:///p, a file on another host), when there was one
public sealed record CopiedFiles(IReadOnlyList<string> Paths, bool Cut, string? NotLocal = null);
