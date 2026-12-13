namespace Hydra.Platform.Linux;

// the clipboard as file managers use it: the files they copied, and files put there for one to paste
internal interface IFileClipboard
{
    // another client's file copy, null when the clipboard holds none or holds Hydra's own write; throws
    // ClipboardUnreadableException when it cannot be read
    CopiedFiles? ReadFiles();

    // the files offered as a file manager offers them, and as nothing else, so a paste into a text field takes nothing;
    // whether the clipboard took them
    bool WriteFiles(IReadOnlyList<string> paths, bool cut);
}
