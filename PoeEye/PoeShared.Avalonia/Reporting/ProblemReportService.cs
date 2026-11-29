using Avalonia;
using Avalonia.Controls;

namespace PoeShared.Reporting;

public sealed record ProblemReportRequest(string ApplicationName, string Version)
{
    public PoeShared.UI.ExceptionDialogConfig? Dialog { get; init; }
    public string? Profile { get; init; }
    public bool IncludeProfileInTitle { get; init; }
    public IReadOnlyList<string> RecentMessages { get; init; } = [];
    public IReadOnlyList<string> ConfigurationFiles { get; init; } = [];
    public string? LogDirectory { get; init; }
    public Action<Stream>? WriteConfiguration { get; init; }
    public IReadOnlyList<Window> AdditionalWindows { get; init; } = [];
}

public sealed class ProblemReportService(IProblemReportPlatform platform)
{
    /// <summary>Capture the session on the UI thread and keep its attachments until the dialog closes.</summary>
    public async Task ShowAsync(Window owner, ProblemReportRequest request, Exception? exception = null)
    {
        using var report = new ProblemReport(request, platform);
        var bounds = owner.Screens.All.Select(screen => screen.Bounds)
            .Aggregate(default(PixelRect), (area, next) => area.Width == 0 ? next : area.Union(next));
        report.CaptureWindows(request.AdditionalWindows.Append(owner).Distinct(), bounds);
        report.AddSessionDetails(owner.Title ?? request.ApplicationName);
        var dialog = new ProblemReportWindow(report, exception?.ToString());
        await dialog.ShowReport(owner.IsVisible ? owner : null);
    }
}
