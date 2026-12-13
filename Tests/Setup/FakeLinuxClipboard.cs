using System.Text;
using Hydra.Platform;
using Hydra.Platform.Linux;

namespace Tests.Setup;

// A Linux clipboard as its sync sees it: another client's copy (its read, its offer and its files) or Hydra's own
// write, which reads as nothing (files as files) and serves what was written; a counter every copy and every write
// moves, null when the platform keeps none
internal sealed class FakeLinuxClipboard(bool counter = true, bool fetches = true) : ILinuxClipboard
{
    private const string TextType = "text/plain;charset=utf-8";

    private long _count;
    private long _wroteAt = -1;
    private bool _owned;
    private bool _unreadable;
    private ClipboardRead _read = ClipboardRead.Empty;
    private IReadOnlyDictionary<string, byte[]> _types = new Dictionary<string, byte[]>();
    private CopiedFiles? _files;
    private Dictionary<string, byte[]> _served = [];
    private CopiedFiles? _ownFiles;
    private long _fileFetches;

    // every one of Hydra's writes, by kind
    public List<string> Writes { get; } = [];
    // how many writes there were at each pass-over
    public List<int> PassedOver { get; } = [];
    public string? Primary { get; private set; }
    // the files Hydra last wrote
    public CopiedFiles? FilesWritten { get; private set; }
    public bool RefusesRestore { get; set; }
    public bool RefusesWrites { get; set; }
    // runs inside each restore, before its write and after it, as a peer's write or a copy landing then
    public Action? DuringRestore { get; set; }
    public Action? AfterRestore { get; set; }
    // runs as the offer is read, as a copy or a peer's write landing then
    public Action? DuringTakeOffer { get; set; }
    // while held, a write parks inside the clipboard, once WriteEntered
    public Gate WriteGate { get; } = new();
    private readonly TaskCompletionSource _writeEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task WriteEntered => _writeEntered.Task;

    // what an app pasting gets now, by type
    public IReadOnlyDictionary<string, byte[]> Served => _owned ? _served : _types;

    public void Copy(string text) => Take(new ClipboardRead(text, null, null, null, false), new() { [TextType] = Encoding.UTF8.GetBytes(text) });

    public void CopyConcealed(string text) =>
        Take(new ClipboardRead(text, null, null, null, true),
            new() { [TextType] = Encoding.UTF8.GetBytes(text), [WaylandMime.PasswordHint] = WaylandMime.Secret });

    // a file manager's copy, and the text it puts beside it
    public void CopyFiles(params string[] paths) => TakeFiles(new CopiedFiles(paths, false));

    public void CutFiles(params string[] paths) => TakeFiles(new CopiedFiles(paths, true));

    // a copy of files on another machine, as a URI of that scheme
    public void CopyRemoteFiles(string scheme) => TakeFiles(new CopiedFiles([], false, scheme));

    // a file manager pasting Hydra's files: what it gets, counted as a fetch
    public CopiedFiles? PasteFiles()
    {
        if (!_owned || _ownFiles == null) return null;
        _fileFetches++;
        return _ownFiles;
    }

    private void TakeFiles(CopiedFiles files)
    {
        Take(ClipboardRead.Files, new()
        {
            [FileClipboard.Gnome] = FileClipboard.GnomeBytes(files.Paths, files.Cut),
            [TextType] = Encoding.UTF8.GetBytes(string.Join('\n', files.Paths)),
        });
        _files = files;
    }

    public void BecomeUnreadable()
    {
        Take(ClipboardRead.Empty, []);
        _unreadable = true;
    }

    public ClipboardRead ReadAll()
    {
        if (_owned) return _ownFiles != null ? ClipboardRead.Files : ClipboardRead.Empty;
        if (_unreadable) throw new ClipboardUnreadableException("unreadable");
        return _read;
    }

    public ClipboardSnapshot? SetClipboard(ClipboardSnapshot contents)
    {
        _writeEntered.TrySetResult();
        WriteGate.Passed().Wait(TestBound.Bound);
        if (RefusesWrites) return null;
        if (contents.PrimaryText != null) Primary = contents.PrimaryText;
        Own(contents.Text is { } text ? new() { [TextType] = Encoding.UTF8.GetBytes(text) } : [], null);
        Writes.Add(contents.IsClear ? "clear" : $"text:{contents.Text}");
        return contents;
    }

    public string? GetPrimaryText() => Primary;

    public bool SetPrimaryText(string text)
    {
        Primary = text;
        return true;
    }

    public bool HasFileClipboard() => _owned ? _ownFiles != null : _files != null;

    public bool CanUseEchoFallback() => _owned;

    public long? ChangeCount() => counter ? _count : null;

    public long? WroteAt() => counter && _wroteAt >= 0 ? _wroteAt : null;

    public long? FileFetches() => fetches ? _fileFetches : null;

    public CopiedFiles? ReadFiles() => _owned ? null : _unreadable ? throw new ClipboardUnreadableException("unreadable") : _files;

    public bool WriteFiles(IReadOnlyList<string> paths, bool cut)
    {
        FilesWritten = new CopiedFiles(paths, cut);
        Own(new() { [FileClipboard.Gnome] = FileClipboard.GnomeBytes(paths, cut) }, FilesWritten);
        Writes.Add("files");
        return true;
    }

    public ClipboardOffer TakeOffer()
    {
        DuringTakeOffer?.Invoke();
        return _unreadable && !_owned ? throw new ClipboardUnreadableException("unreadable") : ClipboardOffer.Of(Served);
    }

    public void PassOver() => PassedOver.Add(Writes.Count);

    // an empty offer put back as a clear
    public bool RestoreOffer(ClipboardOffer offer)
    {
        DuringRestore?.Invoke();
        if (RefusesRestore) return false;
        if (offer.Types.Count == 0) return SetClipboard(ClipboardSnapshot.Placeholder) != null;
        Own(new Dictionary<string, byte[]>(offer.Types), FileClipboard.IsFiles(offer.Types.GetValueOrDefault) ? new CopiedFiles([], false) : null);
        Writes.Add("restore");
        AfterRestore?.Invoke();
        return true;
    }

    private void Take(ClipboardRead read, Dictionary<string, byte[]> types)
    {
        _read = read;
        _types = types;
        _files = null;
        _unreadable = false;
        _owned = false;
        _count++;
    }

    private void Own(Dictionary<string, byte[]> served, CopiedFiles? files)
    {
        _served = served;
        _ownFiles = files;
        _owned = true;
        _wroteAt = ++_count;
    }
}
