using System.Runtime.InteropServices;

namespace Tests.Setup;

/// <summary>
/// Sets variables in the C environment, where native libraries (Xlib, libwayland) read them and
/// Environment.SetEnvironmentVariable never writes, and in .NET's own, which the processes it starts inherit, until
/// disposed: each is then restored as it was, or unset.
/// </summary>
public sealed partial class NativeEnvironment : IDisposable
{
    private readonly Dictionary<string, string?> _before = [];

    private NativeEnvironment(IReadOnlyDictionary<string, string> set, IEnumerable<string> unset)
    {
        foreach (var (name, value) in set)
        {
            _before[name] = Environment.GetEnvironmentVariable(name);
            Set(name, value);
        }
        foreach (var name in unset.Where(n => !set.ContainsKey(n)))
        {
            _before[name] = Environment.GetEnvironmentVariable(name);
            Set(name, null);
        }
    }

    // the variables set, and those named in unset left out, so a client sees only the desktop it is given
    public static NativeEnvironment Swap(IReadOnlyDictionary<string, string> set, params string[] unset) => new(set, unset);

    public void Dispose()
    {
        foreach (var (name, value) in _before)
            Set(name, value);
        _before.Clear();
    }

    private static void Set(string name, string? value)
    {
        _ = value != null ? SetEnv(name, value, 1) : UnsetEnv(name);
        Environment.SetEnvironmentVariable(name, value);
    }

    [LibraryImport("libc", EntryPoint = "setenv", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int SetEnv(string name, string value, int overwrite);

    [LibraryImport("libc", EntryPoint = "unsetenv", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int UnsetEnv(string name);
}
