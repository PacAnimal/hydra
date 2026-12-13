using System.Globalization;

namespace Hydra.FileTransfer;

// a transfer as every progress panel words it, the same as the macOS shield's Swift panel: binary units, one decimal
// from MB up, whole KB and bytes
public static class TransferFormat
{
    public const string WindowTitle = "Hydra File Transfer";
    public const string Transferring = "Transferring…";
    public const string Complete = "Transfer complete";

    private const double Kb = 1024, Mb = Kb * 1024, Gb = Mb * 1024;

    // "Sending 3 files", "Receiving 1 file"
    public static string Title(FileTransferInfo info) =>
        $"{(info.IsSender ? "Sending" : "Receiving")} {info.FileCount} file{(info.FileCount == 1 ? "" : "s")}";

    // the first three names, then how many more
    public static string Names(IReadOnlyList<string> names)
    {
        var joined = string.Join(", ", names.Take(3));
        return names.Count > 3 ? $"{joined} +{names.Count - 3} more" : joined;
    }

    public static string Bytes(long bytes) => bytes switch
    {
        >= (long)Gb => Invariant($"{bytes / Gb:0.0} GB"),
        >= (long)Mb => Invariant($"{bytes / Mb:0.0} MB"),
        >= (long)Kb => Invariant($"{bytes / Kb:0} KB"),
        _ => Invariant($"{bytes} B"),
    };

    public static string Speed(double bytesPerSecond) => bytesPerSecond switch
    {
        >= Mb => Invariant($"{bytesPerSecond / Mb:0.0} MB/s"),
        >= Kb => Invariant($"{bytesPerSecond / Kb:0} KB/s"),
        _ => Invariant($"{Math.Max(0, bytesPerSecond):0} B/s"),
    };

    // how far it is and how fast; the total left out while unknown (0)
    public static string Status(long bytes, long totalBytes, double bytesPerSecond) =>
        totalBytes > 0
            ? $"{Bytes(bytes)} / {Bytes(totalBytes)}  ·  {Speed(bytesPerSecond)}"
            : $"{Bytes(bytes)}  ·  {Speed(bytesPerSecond)}";

    public static string Error(string message) => $"Error: {message}";

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
