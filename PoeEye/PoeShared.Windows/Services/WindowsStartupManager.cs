using System.ComponentModel;
using System.Security;
using System.Xml;
using System.Xml.Linq;

namespace PoeShared.Services.Windows;

/// <summary>Per-user logon task with optional migration of an existing Run entry.</summary>
public sealed class WindowsStartupManager : IStartupManager
{
    private static readonly XNamespace Schema = "http://schemas.microsoft.com/windows/2004/02/mit/task";
    private readonly string launcher, taskName, commandLineArguments;
    private readonly string[] taskNames;
    private readonly string? legacyRunValue;
    private readonly Action<Action> post;
    private readonly Action<Exception> reportError;
    private readonly IStartupTaskPlatform platform;
    private readonly object gate = new();
    private volatile bool registered, ready;

    public WindowsStartupManager(string launcher, string taskName, string commandLineArguments, string? legacyRunValue,
        Action<Action> post, Action<Exception> reportError)
        : this(launcher, taskName, commandLineArguments, legacyRunValue, post, reportError, null) { }

    public WindowsStartupManager(string launcher, string taskName, string commandLineArguments, string? legacyRunValue,
        Action<Action> post, Action<Exception> reportError, string? legacyTaskName)
        : this(launcher, taskName, commandLineArguments, legacyRunValue, post, reportError, legacyTaskName,
            new WindowsStartupTaskPlatform()) { }

    internal WindowsStartupManager(string launcher, string taskName, string commandLineArguments, string? legacyRunValue,
        Action<Action> post, Action<Exception> reportError, string? legacyTaskName, IStartupTaskPlatform platform)
    {
        this.launcher = launcher;
        this.taskName = taskName;
        this.commandLineArguments = commandLineArguments;
        this.legacyRunValue = legacyRunValue;
        this.post = post;
        this.reportError = reportError;
        this.platform = platform;
        taskNames = string.IsNullOrEmpty(legacyTaskName) || string.Equals(taskName, legacyTaskName, StringComparison.OrdinalIgnoreCase)
            ? [taskName] : [taskName, legacyTaskName];
        Initialization = Task.Run(() =>
        {
            Exception? failure;
            lock (gate) Refresh(out failure);
            Notify(failure);
        });
    }

    internal Task Initialization { get; }
    public event PropertyChangedEventHandler? PropertyChanged;
    public bool IsReady => ready;
    public bool IsRegistered => registered;

    private void Notify(Exception? failure) => post(() =>
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsReady)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsRegistered)));
        if (failure != null) reportError(failure);
    });

    private (List<TaskRegistration> Owned, bool PrimaryOccupied) ReadTasks(bool stopAtEnabled = false)
    {
        var registeredTasks = new List<TaskRegistration>(taskNames.Length);
        var primaryOccupied = false;
        foreach (var name in taskNames)
        {
            var xml = platform.ReadTask(name);
            if (xml == null) continue;
            var task = XElement.Parse(xml);
            if (IsOwnedTask(task))
            {
                var enabled = (bool?)task.Element(Schema + "Settings")?.Element(Schema + "Enabled") ?? true;
                registeredTasks.Add(new TaskRegistration(name, enabled));
                if (stopAtEnabled && enabled) break;
            }
            else if (name == taskName) primaryOccupied = true;
        }
        return (registeredTasks, primaryOccupied);
    }

    private bool IsOwnedTask(XElement task)
    {
        var actions = task.Element(Schema + "Actions");
        if (actions == null || actions.Elements().ToArray() is not [{ Name: var name } action] || name != Schema + "Exec")
            return false;

        var principals = task.Element(Schema + "Principals")?.Elements(Schema + "Principal").ToArray() ?? [];
        var context = (string?)actions.Attribute("Context");
        var principal = context == null
            ? principals.SingleOrDefault()
            : principals.SingleOrDefault(value => (string?)value.Attribute("id") == context);
        var owner = (string?)principal?.Element(Schema + "UserId");
        var executable = (string?)action.Element(Schema + "Command");
        return string.Equals(executable?.Trim('"'), launcher, StringComparison.OrdinalIgnoreCase) &&
            owner != null && platform.IsCurrentUser(owner);
    }

    private string? ReadPreviewEntry()
    {
        if (legacyRunValue == null) return null;
        var command = platform.ReadRunEntry(legacyRunValue);
        return command?.StartsWith($"\"{launcher}\" ", StringComparison.OrdinalIgnoreCase) == true ? command : null;
    }

    private bool Refresh(out Exception? error)
    {
        try
        {
            var (owned, occupied) = ReadTasks(stopAtEnabled: true);
            var available = !occupied || owned.Count != 0;
            registered = owned.Any(task => task.Enabled) || (available && ReadPreviewEntry() != null);
            ready = available;
            error = available ? null : TaskNotOwned();
            return true;
        }
        catch (Exception ex) when (IsTaskFailure(ex))
        {
            error = ex;
            return false;
        }
    }

    public bool Register() => SetEnabled(true);
    public bool Unregister() => SetEnabled(false);

    private bool SetEnabled(bool enabled)
    {
        Exception? failure = null;
        bool result;
        lock (gate)
        {
            try { ChangeRegistration(enabled); }
            catch (Exception ex) when (IsTaskFailure(ex)) { failure = ex; }

            var inspected = Refresh(out var inspectionError);
            result = failure == null && inspected && registered == enabled;
            failure ??= inspectionError;
        }
        Notify(failure);
        return result;
    }

    private void ChangeRegistration(bool enabled)
    {
        var (owned, occupied) = ReadTasks();
        if (occupied && owned.Count == 0) throw TaskNotOwned();
        if (enabled)
        {
            if (owned.Count == 0) CreateTask();
            else if (!owned.Any(task => task.Enabled)) platform.EnableTask(owned[0].Name);
        }
        else
        {
            foreach (var task in owned) platform.DeleteTask(task.Name);
        }

        if (ReadPreviewEntry() is { } entry)
            platform.RemoveRunEntry(legacyRunValue!, entry);
    }

    private void CreateTask()
    {
        var sid = platform.CurrentUserSid;
        XElement E(string name, params object[] children) => new(Schema + name, children);
        var document = E("Task", new XAttribute("version", "1.2"),
            E("Triggers", E("LogonTrigger", E("UserId", sid))),
            E("Principals", E("Principal", new XAttribute("id", "User"), E("UserId", sid),
                E("LogonType", "InteractiveToken"), E("RunLevel", "HighestAvailable"))),
            E("Settings", E("DisallowStartIfOnBatteries", false), E("StopIfGoingOnBatteries", false),
                E("StartWhenAvailable", true), E("ExecutionTimeLimit", "PT0S")),
            E("Actions", new XAttribute("Context", "User"), E("Exec", E("Command", launcher),
                E("Arguments", commandLineArguments), E("WorkingDirectory", Path.GetDirectoryName(launcher)!))));
        platform.CreateTask(taskName, document);
    }

    private InvalidOperationException TaskNotOwned() =>
        new($"The startup task {taskName} belongs to another user or installation.");

    private static bool IsTaskFailure(Exception error) =>
        error is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException or SecurityException or XmlException;

    private sealed record TaskRegistration(string Name, bool Enabled);
}
