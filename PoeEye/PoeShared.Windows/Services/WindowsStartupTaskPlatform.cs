using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;
using Microsoft.Win32;

namespace PoeShared.Services.Windows;

internal interface IStartupTaskPlatform
{
    string CurrentUserSid { get; }
    bool IsCurrentUser(string owner);
    string? ReadTask(string name);
    void CreateTask(string name, XElement task);
    void EnableTask(string name);
    void DeleteTask(string name);
    string? ReadRunEntry(string name);
    void RemoveRunEntry(string name, string expectedValue);
}

internal sealed class WindowsStartupTaskPlatform : IStartupTaskPlatform
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private const int TaskNotFound = unchecked((int)0x80070002);
    private readonly Func<string[], (int Code, string Output, string Error)> run;

    public WindowsStartupTaskPlatform() : this(Run) { }

    internal WindowsStartupTaskPlatform(Func<string[], (int Code, string Output, string Error)> run) => this.run = run;

    public string CurrentUserSid
    {
        get
        {
            using var user = WindowsIdentity.GetCurrent();
            return user.User?.Value ?? throw new InvalidOperationException("The current Windows account has no SID.");
        }
    }

    public bool IsCurrentUser(string owner)
    {
        using var user = WindowsIdentity.GetCurrent();
        return string.Equals(owner, user.Name, StringComparison.OrdinalIgnoreCase) || owner == user.User?.Value;
    }

    public string? ReadTask(string name)
    {
        var query = run(["/query", "/tn", name, "/xml", "/HRESULT"]);
        return query.Code switch
        {
            0 => query.Output,
            TaskNotFound => null,
            _ => throw new IOException($"Task Scheduler query for '{name}' failed (0x{query.Code:X8}): {query.Error.Trim()}")
        };
    }

    public void CreateTask(string name, XElement task)
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, task.ToString(), Encoding.Unicode);
            // An unsuccessful query can also indicate access denied. Do not overwrite an existing task.
            Change("/create", "/tn", name, "/xml", path);
        }
        finally { File.Delete(path); }
    }

    public void EnableTask(string name) => Change("/change", "/tn", name, "/enable");
    public void DeleteTask(string name) => Change("/delete", "/tn", name, "/f");

    public string? ReadRunEntry(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(name) as string;
    }

    public void RemoveRunEntry(string name, string expectedValue)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key?.GetValue(name) is string current && current == expectedValue) key.DeleteValue(name, false);
    }

    private void Change(params string[] arguments)
    {
        var result = run(arguments);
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
