namespace Hydra.Platform.Linux;

// a Linux clipboard as file managers use it, and as Hydra borrows it (BorrowableClipboard)
internal interface ILinuxClipboard : IClipboardSync
{
    // another client's file copy, null when the clipboard holds none or holds Hydra's own write; throws
    // ClipboardUnreadableException when it cannot be read
    CopiedFiles? ReadFiles();

    // the files offered as a file manager offers them, and as nothing else, so a paste into a text field takes nothing;
    // whether the clipboard took them
    bool WriteFiles(IReadOnlyList<string> paths, bool cut);

    // every type the clipboard offers and its bytes, whoever owns it, up to the clipboard's cap; throws
    // ClipboardUnreadableException when it cannot be read
    ClipboardOffer TakeOffer();

    // the offer served again as Hydra's write, as much of it as the clipboard can serve, an empty one as a clear; whether
    // it took
    bool RestoreOffer(ClipboardOffer offer);

    // how many times an app took Hydra's file write as files (a file manager's paste); null where Hydra cannot see it
    long? FileFetches() => null;

    // what a borrow left on the clipboard is no copy of the user's: a clipboard that keeps text copies as the selection
    // (CopiedPrimary) never keeps it
    void PassOver()
    {
    }
}

// a clipboard's offer, by MIME type (X11: target name); none is an empty clipboard
public sealed record ClipboardOffer(IReadOnlyDictionary<string, byte[]> Types)
{
    public static readonly ClipboardOffer None = new(new Dictionary<string, byte[]>());

    // the types in order, each kept while the total stays within the cap, so an offer never outgrows a clipboard
    public static ClipboardOffer Of(IEnumerable<KeyValuePair<string, byte[]>> types)
    {
        var kept = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        long left = ClipboardUtils.MaxClipboardBytes;
        foreach (var (type, data) in types)
        {
            if (data.Length == 0 || data.Length > left || kept.ContainsKey(type)) continue;
            kept[type] = data;
            left -= data.Length;
        }
        return new ClipboardOffer(kept);
    }
}
