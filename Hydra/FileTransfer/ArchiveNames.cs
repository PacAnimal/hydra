namespace Hydra.FileTransfer;

// where each archive entry lands under the extraction root. a name is kept as sent wherever the filesystem takes it; on
// Windows one it cannot hold (a reserved character, a trailing dot or space, a device name such as CON) is made legal
// with '_'. a name that lands on one already there (two made the same, or differing only in case on a case-insensitive
// volume) is numbered as a pasted copy is. every entry under a folder follows that folder's name
internal sealed class ArchiveNames(string root, bool windows)
{
    private static readonly HashSet<string> DeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³",
    };

    private readonly string _root = Path.GetFullPath(root);

    // entry path as sent → its path under the root, '/'-separated
    private readonly Dictionary<string, string> _landed = new(StringComparer.Ordinal);

    public static ArchiveNames ForThisPlatform(string root) => new(root, OperatingSystem.IsWindows());

    // the entry's path under the root, or null for one that names nothing there: empty, a '.' or '..' step, a NUL
    public string? Resolve(string entryName)
    {
        var steps = entryName.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (steps.Length == 0 || steps.Any(s => s is "." or ".." || s.Contains('\0'))) return null;

        var sent = "";
        var landed = "";
        foreach (var step in steps)
        {
            sent = sent.Length == 0 ? step : $"{sent}/{step}";
            if (!_landed.TryGetValue(sent, out var path))
                _landed[sent] = path = Claim(landed, windows ? WindowsName(step) : step);
            landed = path;
        }
        var full = Path.GetFullPath(Path.Combine(_root, landed));
        return full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? full : null;
    }

    // the name made legal on Windows, unchanged when it already is
    internal static string WindowsName(string name)
    {
        var chars = name.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
            if (chars[i] < 0x20 || chars[i] is '<' or '>' or ':' or '"' or '\\' or '|' or '?' or '*')
                chars[i] = '_';
        for (var i = chars.Length - 1; i >= 0 && chars[i] is '.' or ' '; i--)
            chars[i] = '_';
        var legal = new string(chars);

        // a device name is reserved with any extension, and with spaces before it
        var dot = legal.IndexOf('.');
        var stem = dot < 0 ? legal : legal[..dot];
        return DeviceNames.Contains(stem.TrimEnd(' ')) ? stem + "_" + legal[stem.Length..] : legal;
    }

    private string Claim(string parent, string name)
    {
        var path = Join(parent, name);
        for (var n = 1; Path.Exists(Path.Combine(_root, path)); n++)
            path = Join(parent, FileUtils.Numbered(name, n));
        return path;
    }

    private static string Join(string parent, string name) => parent.Length == 0 ? name : $"{parent}/{name}";
}
