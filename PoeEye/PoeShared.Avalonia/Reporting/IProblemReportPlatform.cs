using Avalonia;

namespace PoeShared.Reporting;

public sealed record ReportDiagnostic(string FileName, Func<Stream, CancellationToken, Task> WriteAsync);

public interface IProblemReportPlatform
{
    string ArchiveExtension { get; }
    IEnumerable<ReportDiagnostic> SystemDiagnostics { get; }
    bool TryCaptureDesktop(PixelRect bounds, string destination);
    Task WriteArchiveAsync(string destination, string directory, IReadOnlyList<string> relativeFiles, CancellationToken token);
    void RevealFile(string path);
}
