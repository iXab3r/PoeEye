using System.Diagnostics;
using System.Text;
using Avalonia;

namespace PoeShared.Reporting.Windows;

public sealed class WindowsProblemReportPlatform : IProblemReportPlatform
{
    public string ArchiveExtension => "7z";

    public bool TryCaptureDesktop(PixelRect bounds, string destination)
    {
        DesktopScreenshot.Save(bounds, destination);
        return true;
    }

    public IEnumerable<ReportDiagnostic> SystemDiagnostics
    {
        get
        {
            foreach (var journal in new[] { "Application", "System" })
                yield return new($"EventLog_{journal}.log", async (output, token) =>
                {
                    var command = SystemTool("wevtutil.exe", "qe", journal, "/q:*[System[TimeCreated[timediff(@SystemTime) <= 86400000]]]", "/rd:true", "/f:text", "/uni:true");
                    command.RedirectStandardOutput = true;
                    await output.WriteAsync(Encoding.Unicode.GetPreamble(), token);
                    await RunTool(command, output, token);
                });
        }
    }

    public Task WriteArchiveAsync(string destination, string directory, IReadOnlyList<string> relativeFiles, CancellationToken token)
    {
        var command = SystemTool("tar.exe", "--format=7zip", "-cf", destination, "-C", directory, "--");
        foreach (var name in relativeFiles)
            command.ArgumentList.Add(name.StartsWith('@') ? "./" + name : name);
        return RunTool(command, null, token);
    }

    public void RevealFile(string path)
    {
        using var explorer = Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
            $"/select,\"{path}\"") { UseShellExecute = false });
    }

    private static ProcessStartInfo SystemTool(string name, params string[] arguments)
    {
        var command = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, name))
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var argument in arguments) command.ArgumentList.Add(argument);
        return command;
    }

    private static async Task RunTool(ProcessStartInfo command, Stream? output, CancellationToken token)
    {
        using var process = Process.Start(command) ?? throw new IOException($"Could not start {command.FileName}.");
        using var cancellation = token.Register(() => { try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) { } });
        var errors = process.StandardError.ReadToEndAsync();
        try
        {
            if (output != null) await process.StandardOutput.BaseStream.CopyToAsync(output, token);
            await process.WaitForExitAsync(token);
        }
        catch (OperationCanceledException)
        {
            await process.WaitForExitAsync();
            throw;
        }
        var message = (await errors).Trim();
        if (process.ExitCode != 0) throw new IOException(string.IsNullOrEmpty(message) ? $"{command.FileName} exited with code {process.ExitCode}." : message);
    }

}
