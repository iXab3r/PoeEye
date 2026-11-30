using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace PoeShared.Configuration;

public interface ISessionDiagnostics
{
    event Action<string>? Error;
    void Report(string message);
    void Record(string message);
    void RecordFatal(Exception exception);
    string[] Snapshot();
}

/// <summary>Profile log, recent error notification, and in-process counters for a desktop session.</summary>
public sealed class SessionDiagnostics : ISessionDiagnostics, IDisposable
{
    private readonly string logDirectory;
    private readonly string sessionFile;
    private readonly Action<Action> post;
    private readonly Queue<string> messages = new();
    private readonly object gate = new();
    private readonly Timer housekeeping;
    private readonly Meter meter;
    private readonly Counter<long> errors, crashes;

    public SessionDiagnostics(string applicationName, string profileDirectory, string sharedDirectory, Action<Action> post)
    {
        this.post = post;
        logDirectory = Path.Combine(profileDirectory, "logs");
        sessionFile = Path.Combine(logDirectory, $"session-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Environment.ProcessId}.log");
        meter = new(applicationName);
        errors = meter.CreateCounter<long>("session.errors");
        crashes = meter.CreateCounter<long>("session.crashes");
        string[] directories = [logDirectory, Path.Combine(sharedDirectory, "logs")];
        housekeeping = new Timer(_ => PruneLogs(directories), null, TimeSpan.FromHours(12), TimeSpan.FromHours(12));
    }

    public event Action<string>? Error;

    public void Report(string message)
    {
        errors.Add(1);
        Record(message);
        post(() => Error?.Invoke(message));
    }

    public void Record(string message)
    {
        lock (gate)
        {
            var line = $"{DateTimeOffset.Now:O} {message}";
            if (messages.Count == 100) messages.Dequeue();
            messages.Enqueue(line);
            TryLog(() =>
            {
                Directory.CreateDirectory(logDirectory);
                File.AppendAllText(sessionFile, line + Environment.NewLine);
            });
        }
    }

    public string[] Snapshot()
    {
        lock (gate) return messages.ToArray();
    }

    public void RecordFatal(Exception exception)
    {
        crashes.Add(1);
        Record(exception.ToString());
        WriteFatalLog(logDirectory, exception);
    }

    /// <summary>Writes to the profile crash log before the session service is available.</summary>
    public static void RecordTerminalFailure(string profileDirectory, Exception exception) =>
        WriteFatalLog(Path.Combine(profileDirectory, "logs"), exception);

    private static void WriteFatalLog(string directory, Exception exception) => TryLog(() =>
    {
        Directory.CreateDirectory(directory);
        File.AppendAllText(Path.Combine(directory, $"crash-{Environment.ProcessId}.log"),
            $"{DateTimeOffset.Now:O} {exception}{Environment.NewLine}");
    });
    private void PruneLogs(string[] directories)
    {
        var expires = DateTime.UtcNow.AddDays(-14);
        foreach (var directory in directories.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            TryLog(() =>
            {
                if (!Directory.Exists(directory)) return;
                foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.log"))
                {
                    if (!file.FullName.Equals(sessionFile, StringComparison.OrdinalIgnoreCase) &&
                        file.LastWriteTimeUtc < expires && !file.IsReadOnly)
                        TryLog(file.Delete);
                }
            });
        }
    }

    private static void TryLog(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Trace.TraceWarning(ex.Message); }
    }

    public void Dispose()
    {
        housekeeping.Dispose();
        meter.Dispose();
    }
}
