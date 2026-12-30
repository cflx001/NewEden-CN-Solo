using System.Text;

namespace Eden.Protocol.PilotSessions;

// The one-click launcher hides the console. Record call boundaries, never arguments or account data.
public static class SoloDiagnostics
{
    private const long Limit = 2 * 1024 * 1024;
    private static readonly Lock s_gate = new();

    public static void Write(string stage, Exception? error = null)
    {
        try
        {
            var now = DateTime.UtcNow;
            string directory = Path.Combine(AppContext.BaseDirectory, "logs");
            string path = Path.Combine(directory, $"solo-{now:yyyyMMdd}-{Environment.ProcessId}.log");
            lock (s_gate)
            {
                Directory.CreateDirectory(directory);
                if (File.Exists(path) && new FileInfo(path).Length >= Limit)
                {
                    return;
                }
                string detail = error is null ? "" : $" {error.GetType().FullName} {error.StackTrace}";
                File.AppendAllText(path, $"{now:O} {stage}{detail}{Environment.NewLine}", Encoding.UTF8);
            }
        }
        catch (Exception ex)
            when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
        {
            // Logging failures must not disconnect a client.
        }
    }
}
