using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;

namespace PoeShared.Reporting;

internal sealed record ReportAttachment(string Path, bool Included, bool Image = false, bool Required = false, string? Description = null)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

internal sealed class ProblemReport(ProblemReportRequest request, IProblemReportPlatform platform) : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("PoeShared-report-");
    private readonly List<ReportAttachment> attachments = [];
    public IReadOnlyList<ReportAttachment> Attachments => attachments;
    public List<string> Warnings { get; } = [];
    public ProblemReportRequest Request => request;
    public IProblemReportPlatform Platform => platform;
    public DateTimeOffset Timestamp { get; } = request.Dialog is { Timestamp: var time } && time != default ? time : DateTimeOffset.Now;

    public void CaptureWindows(IEnumerable<Window> windows, PixelRect desktop)
    {
        foreach (var window in windows.Where(w => w.IsVisible && w.Bounds.Width > 0 && w.Bounds.Height > 0))
            Collect(() =>
            {
                var size = PixelSize.FromSize(window.Bounds.Size, window.RenderScaling);
                var title = string.Concat((window.Title ?? request.ApplicationName).Split(Path.GetInvalidFileNameChars()));
                var path = Path.Combine(directory.FullName, $"Wnd {title} {size.Width}x{size.Height} 0x{window.TryGetPlatformHandle()?.Handle.ToInt64():x8}.png");
                using var bitmap = new RenderTargetBitmap(size, new Vector(96, 96) * window.RenderScaling);
                bitmap.Render(window);
                bitmap.Save(path, new PngBitmapEncoderOptions());
                attachments.Add(new(path, true, true));
            });
        if (desktop.Width > 0 && desktop.Height > 0)
            Collect(() =>
            {
                var path = Path.Combine(directory.FullName, $"Screen {desktop.Width}x{desktop.Height}.png");
                if (platform.TryCaptureDesktop(desktop, path)) attachments.Add(new(path, false, true));
            });
    }

    public void AddSessionDetails(string title)
    {
        if (request.WriteConfiguration != null) Collect(() =>
        {
            var path = Path.Combine(directory.FullName, "configDump.cfg");
            using (var file = File.Create(path)) request.WriteConfiguration(file);
            attachments.Add(new(path, false));
        });
        var appName = string.Concat(request.ApplicationName.Split(Path.GetInvalidFileNameChars()));
        var log = Path.Combine(directory.FullName, $"{appName}-session-{Environment.ProcessId}.log");
        var header = new List<string> { title };
        if (request.Profile != null) header.Add($"Profile: {request.Profile}");
        header.Add($"OS: {Environment.OSVersion}");
        header.Add($"Report time: {Timestamp:O}");
        File.WriteAllLines(log, header.Concat(request.RecentMessages));
        attachments.Add(new(log, true));
    }

    public async Task CollectDiagnostics(string? error, CancellationToken token)
    {
        if (!string.IsNullOrEmpty(error))
        {
            var path = Path.Combine(directory.FullName, "stacktrace.txt");
            await File.WriteAllTextAsync(path, error, token);
            attachments.Insert(0, new(path, true));
        }
        foreach (var file in request.ConfigurationFiles.Where(File.Exists))
            Collect(() => Copy(Path.GetDirectoryName(Path.GetFullPath(file))!, Path.GetFileName(file), false));

        if (request.LogDirectory is { } logDirectory && Directory.Exists(logDirectory)) Collect(() =>
        {
            var logs = new DirectoryInfo(logDirectory);
            var recent = logs.EnumerateFiles("*.log", SearchOption.AllDirectories)
                .OrderByDescending(file => file.LastWriteTimeUtc).Take(7).ToArray();
            for (int i = 0; i < recent.Length; i++)
                Copy(logs.FullName, Path.GetRelativePath(logs.FullName, recent[i].FullName), i < 5);
            foreach (var file in logs.EnumerateFiles("metrics*.txt"))
                Copy(logs.FullName, file.Name, true);
        });

        if (request.Dialog is { } dialog)
        {
            foreach (var item in dialog.ReportItems ?? [])
                Collect(() => AddItem(item));
            foreach (var provider in dialog.ItemProviders ?? [])
            {
                token.ThrowIfCancellationRequested();
                Collect(() =>
                {
                    var output = directory.CreateSubdirectory(Guid.NewGuid().ToString("N"));
                    foreach (var item in provider.Prepare(output)) AddItem(item);
                });
            }
        }

        foreach (var diagnostic in platform.SystemDiagnostics)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (string.IsNullOrWhiteSpace(diagnostic.FileName) || diagnostic.FileName is "." or ".." ||
                    diagnostic.FileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Path.GetFileName(diagnostic.FileName) != diagnostic.FileName)
                    throw new InvalidDataException("A diagnostic must supply a file name.");
                var path = AttachmentPath(diagnostic.FileName);
                await using (var output = File.Create(path))
                    await diagnostic.WriteAsync(output, token);
                attachments.Add(new(path, true));
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { Warnings.Add(ex.Message); }
        }
    }

    private void AddItem(ExceptionReportItem item)
    {
        if (item.Attachment == null) throw new InvalidDataException("Report item is missing its attachment.");
        var path = AttachmentPath(item.Attachment.Name);
        using (var input = File.OpenRead(item.Attachment.FullName))
        using (var output = File.Create(path))
            input.CopyTo(output);
        var ext = Path.GetExtension(path);
        attachments.Add(new(path, item.Attached || item.IsRequired,
            ext.Equals(".png", StringComparison.OrdinalIgnoreCase), item.IsRequired, item.Description));
    }

    private string AttachmentPath(string relative)
    {
        var path = Path.Combine(directory.FullName, relative);
        if (!File.Exists(path) && !string.Equals(relative, "comment.txt", StringComparison.OrdinalIgnoreCase)) return path;
        var parent = Path.GetDirectoryName(path)!;
        for (int i = 2; ; i++)
        {
            var alternative = Path.Combine(parent, $"{Path.GetFileNameWithoutExtension(path)} ({i}){Path.GetExtension(path)}");
            if (!File.Exists(alternative)) return alternative;
        }
    }

    private void Copy(string root, string relative, bool included)
    {
        var path = AttachmentPath(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var source = File.Open(Path.Combine(root, relative), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var destination = File.Create(path))
        {
            source.CopyTo(destination);
        }
        attachments.Add(new(path, included));
    }

    private void Collect(Action action)
    {
        try { action(); }
        catch (Exception e) { Warnings.Add(e.Message); }
    }

    public async Task Save(string destination, string? comment, IEnumerable<ReportAttachment> selected, CancellationToken token)
    {
        var names = selected.Select(item => Path.GetRelativePath(directory.FullName, item.Path)).ToList();
        if (!string.IsNullOrEmpty(comment))
        {
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "comment.txt"), comment, token);
            names.Add("comment.txt");
        }
        if (names.Count == 0) throw new InvalidOperationException("Select an attachment or enter a comment.");
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".report-{Guid.NewGuid():N}.tmp");
        try
        {
            await platform.WriteArchiveAsync(temporary, directory.FullName, names, token);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, true);
        }
        finally { File.Delete(temporary); }
    }

    public void Dispose() => directory.Delete(true);
}
