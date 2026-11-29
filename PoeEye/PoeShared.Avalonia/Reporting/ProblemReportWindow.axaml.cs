using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace PoeShared.Reporting;

internal sealed partial class ProblemReportWindow : Window
{
    private readonly ProblemReport report;
    private readonly CancellationTokenSource closing = new();
    private Bitmap? image;
    private Task operation = Task.CompletedTask;
    private string? lastSaved;

    public ProblemReportWindow(ProblemReport report, string? error)
    {
        InitializeComponent();
        this.report = report;
        var request = report.Request;
        var prefix = request.IncludeProfileInTitle && !string.IsNullOrEmpty(request.Profile) ? $"[{request.Profile.ToUpperInvariant()}]" : "";
        Comment.Text = request.Dialog?.Comment;
        Title = request.Dialog?.Title ?? $"{prefix}{request.ApplicationName.ToUpperInvariant()} V{request.Version} Error Report";
        Timestamp.Text = $"{report.Timestamp:g} {report.Timestamp:zzz}";
        Opened += (_, _) =>
        {
            // WPF specifies the outer size. Avalonia specifies the client area.
            if (FrameSize is { } frame)
            {
                Width -= frame.Width - ClientSize.Width;
                Height -= frame.Height - ClientSize.Height;
            }
            Comment.Focus();
            operation = Prepare(error);
        };
        Closed += (_, _) => closing.Cancel();
        Attachments.SelectionChanged += (_, _) => Preview();
        CloseReport.Click += (_, _) => Close();
        SaveReport.Click += (_, _) => operation = Save();
        SendReport.Click += (_, _) => operation = Send();
        CopyStatus.Click += async (_, _) =>
        {
            try { if (Clipboard != null) await Clipboard.SetTextAsync(Status.Text); }
            catch (Exception ex) { SetStatus(ex.Message); }
        };
    }

    public async Task ShowReport(Window? owner)
    {
        try
        {
            if (owner != null) await ShowDialog(owner);
            else
            {
                var closed = new TaskCompletionSource();
                Closed += (_, _) => closed.TrySetResult();
                Show();
                await closed.Task;
            }
        }
        finally
        {
            closing.Cancel();
            await operation;
            image?.Dispose();
            closing.Dispose();
        }
    }

    private async Task Prepare(string? error)
    {
        SetStatus("Preparing report...", true);
        try
        {
            await Task.Run(() => report.CollectDiagnostics(error, closing.Token));
            if (closing.IsCancellationRequested) return;
            foreach (var item in report.Attachments.OrderByDescending(item => item.Included))
            {
                var check = new CheckBox { Content = item.Description ?? item.Name, IsEnabled = !item.Required, IsChecked = item.Included, Tag = item, MinHeight = 20 };
                AutomationProperties.SetName(check, item.Name);
                ToolTip.SetTip(check, $"{new FileInfo(item.Path).Length:N0} bytes");
                check.IsCheckedChanged += (_, _) => Attachments.SelectedItem = check;
                Attachments.Items.Add(check);
            }
            Attachments.SelectedIndex = Attachments.ItemCount > 0 ? 0 : -1;
            SetStatus(string.Join(Environment.NewLine, report.Warnings));
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception ex) { SetStatus(ex.Message); }
    }

    private void Preview()
    {
        PreviewImage.Source = null;
        image?.Dispose();
        image = null;
        if (Attachments.SelectedItem is not CheckBox { Tag: ReportAttachment item }) return;
        try
        {
            PreviewImage.IsVisible = item.Image;
            PreviewText.IsVisible = !item.Image;
            if (item.Image)
                PreviewImage.Source = image = new Bitmap(item.Path);
            else
            {
                using var reader = File.OpenText(item.Path);
                var buffer = new char[ushort.MaxValue];
                PreviewText.Text = new string(buffer, 0, reader.ReadBlock(buffer, 0, buffer.Length));
            }
        }
        catch (Exception ex) { SetStatus(ex.Message); }
    }

    private void SetStatus(string? message, bool busy = false)
    {
        Status.Text = message;
        ToolTip.SetTip(Status, message);
        Progress.IsVisible = busy;
        CopyStatus.IsVisible = !busy && !string.IsNullOrEmpty(message);
        SaveReport.IsVisible = !busy;
        SendReport.IsVisible = !busy && report.Request.Dialog?.ReportHandler != null;
        Attachments.IsEnabled = !busy;

    }

    private ReportAttachment[] Selected() => Attachments.Items.OfType<CheckBox>()
        .Where(c => c.IsChecked == true).Select(c => (ReportAttachment)c.Tag!).ToArray();

    private async Task Send()
    {
        if (report.Request.Dialog?.ReportHandler is not { } handler) return;
        SetStatus("Sending report...", true);
        DirectoryInfo? temp = null;
        try
        {
            temp = Directory.CreateTempSubdirectory("PoeShared-send-");
            var file = new FileInfo(Path.Combine(temp.FullName, "Report." + report.Platform.ArchiveExtension));
            await report.Save(file.FullName, Comment.Text, Selected(), closing.Token);
            SetStatus(await handler.Handle(file));
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception ex) { SetStatus(ex.Message); }
        finally
        {
            try { temp?.Delete(true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { SetStatus(ex.Message); }
        }
    }

    private async Task Save()
    {
        SetStatus("Selecting directory...", true);
        try
        {
            var folder = lastSaved == null
                ? await StorageProvider.TryGetWellKnownFolderAsync(WellKnownFolder.Downloads)
                : await StorageProvider.TryGetFolderFromPathAsync(Path.GetDirectoryName(lastSaved)!);
            var request = report.Request;
            var extension = report.Platform.ArchiveExtension;
            var name = string.Join("_", new[] { request.ApplicationName, request.Version, request.Profile, Guid.NewGuid().ToString("N") }
                .Where(part => !string.IsNullOrEmpty(part)));
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Select where to save report", SuggestedStartLocation = folder, DefaultExtension = extension,
                SuggestedFileName = string.Concat(name.Split(Path.GetInvalidFileNameChars())) + "." + extension,
                FileTypeChoices = [new($"{extension} Archive") { Patterns = ["*." + extension] }, FilePickerFileTypes.All],
                ShowOverwritePrompt = true
            });
            if (file == null) { SetStatus(null); return; }
            using (file)
            {
                var path = file.TryGetLocalPath() ?? throw new IOException("Select a local archive path.");
                SetStatus("Compressing report...", true);
                await report.Save(path, Comment.Text, Selected(), closing.Token);
                lastSaved = path;
                SetStatus("Report saved");
                report.Platform.RevealFile(path);
            }
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception ex) { SetStatus(ex.Message); }
    }
}
