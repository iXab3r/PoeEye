using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;
using Microsoft.Win32;

namespace PoeShared.Services.Windows;

/// <summary>Per-user logon task with optional migration of an existing Run entry.</summary>
public sealed class WindowsStartupManager : IStartupManager
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static readonly XNamespace Schema = "http://schemas.microsoft.com/windows/2004/02/mit/task";
    private readonly string launcher, taskName, commandLineArguments;
    private readonly string? legacyRunValue;
    private readonly Action<Action> post;
    private readonly object gate = new();
    private volatile bool registered, ready;

    public WindowsStartupManager(string launcher, string taskName, string commandLineArguments, string? legacyRunValue,
        Action<Action> post, Action<Exception> reportError)
    {
        this.launcher = launcher;
        this.taskName = taskName;
        this.commandLineArguments = commandLineArguments;
        this.legacyRunValue = legacyRunValue;
        this.post = post;
        _ = Task.Run(() =>
        {
            try
            {
                lock (gate)
                {
                    registered = QueryRegistration();
                    ready = true;
                }
                Notify();
            }
            catch (Exception ex) { post(() => reportError(ex)); }
        });
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public bool IsReady => ready;
    public bool IsRegistered => registered;
    private void Notify() => post(() =>
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsReady)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsRegistered)));
    });

    private bool? ReadTask()
    {
        var query = Run("/query", "/tn", taskName, "/xml");
        if (query.Code != 0) return null;
        var task = XElement.Parse(query.Output);
        var executable = (string?)task.Element(Schema + "Actions")?.Element(Schema + "Exec")?.Element(Schema + "Command");
        var owner = (string?)task.Descendants(Schema + "Principal").FirstOrDefault()?.Element(Schema + "UserId");
        using var user = WindowsIdentity.GetCurrent();
        if (!string.Equals(executable?.Trim('"'), launcher, StringComparison.OrdinalIgnoreCase) ||
            !(string.Equals(owner, user.Name, StringComparison.OrdinalIgnoreCase) || owner == user.User?.Value))
            throw new InvalidOperationException($"The startup task {taskName} belongs to another user or installation.");
        return (bool?)task.Element(Schema + "Settings")?.Element(Schema + "Enabled") ?? true;
    }

    private bool HasPreviewEntry(RegistryKey? key) =>
        legacyRunValue != null && key?.GetValue(legacyRunValue) is string command &&
        command.StartsWith($"\"{launcher}\" ", StringComparison.OrdinalIgnoreCase);

    private bool QueryRegistration()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return ReadTask() == true || HasPreviewEntry(key);
    }

    public bool Register() => SetEnabled(true);
    public bool Unregister() => SetEnabled(false);

    private bool SetEnabled(bool enabled)
    {
        lock (gate)
        {
            ChangeRegistration(enabled);
            registered = QueryRegistration();
            ready = true;
        }
        Notify();
        return registered == enabled;
    }

    private void ChangeRegistration(bool enabled)
    {
        var registered = ReadTask();
        if (enabled && registered == null) CreateTask();
        else if (enabled && registered == false) Change("/change", "/tn", taskName, "/enable");
        else if (!enabled && registered.HasValue) Change("/delete", "/tn", taskName, "/f");

        using var existing = Registry.CurrentUser.OpenSubKey(RunKey);
        if (HasPreviewEntry(existing))
        {
            using var writable = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (HasPreviewEntry(writable)) writable!.DeleteValue(legacyRunValue!, false);
        }
    }

    private void CreateTask()
    {
        using var user = WindowsIdentity.GetCurrent();
        var sid = user.User!.Value;
        XElement E(string name, params object[] children) => new(Schema + name, children);
        var document = E("Task", new XAttribute("version", "1.2"),
            E("Triggers", E("LogonTrigger", E("UserId", sid))),
            E("Principals", E("Principal", new XAttribute("id", "User"), E("UserId", sid),
                E("LogonType", "InteractiveToken"), E("RunLevel", "HighestAvailable"))),
            E("Settings", E("DisallowStartIfOnBatteries", false), E("StopIfGoingOnBatteries", false),
                E("StartWhenAvailable", true), E("ExecutionTimeLimit", "PT0S")),
            E("Actions", new XAttribute("Context", "User"), E("Exec", E("Command", launcher),
                E("Arguments", commandLineArguments), E("WorkingDirectory", Path.GetDirectoryName(launcher)!))));
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, document.ToString(), Encoding.Unicode);
            Change("/create", "/tn", taskName, "/xml", path);
        }
        finally { File.Delete(path); }
    }

    private static void Change(params string[] arguments)
    {
        var result = Run(arguments);
        if (result.Code != 0) throw new IOException($"Task Scheduler: {result.Error.Trim()}");
    }

    private static (int Code, string Output, string Error) Run(params string[] arguments)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (string arg in arguments) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new IOException("Could not open Task Scheduler.");
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        return (process.ExitCode, output.GetAwaiter().GetResult(), error.GetAwaiter().GetResult());
    }
}
