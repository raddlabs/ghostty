namespace Ghostty.Core;

/// <summary>
/// Host-side log, next to libghostty's own log in
/// %LOCALAPPDATA%\ghostty\logs (app.log).
/// </summary>
internal static class AppLog
{
    static readonly object Lock = new();
    static StreamWriter? _writer;

    public static string Directory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ghostty", "logs");

    public static void Write(string message)
    {
        lock (Lock)
        {
            try
            {
                if (_writer is null)
                {
                    System.IO.Directory.CreateDirectory(Directory);
                    var path = Path.Combine(Directory, "app.log");
                    var info = new FileInfo(path);
                    var append = !info.Exists || info.Length < 5 * 1024 * 1024;
                    _writer = new StreamWriter(
                        new FileStream(path, append ? FileMode.Append : FileMode.Create,
                            FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                    { AutoFlush = true };
                }
                _writer.WriteLine($"{DateTime.Now:HH:mm:ss.fff} [{Environment.CurrentManagedThreadId}] {message}");
            }
            catch
            {
                // Logging must never take the app down.
            }
        }
    }
}
