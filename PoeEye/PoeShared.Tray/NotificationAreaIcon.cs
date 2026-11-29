namespace PoeShared.Tray;

/// <summary>A notification-area icon. Create, update and dispose it on the UI thread that pumps window messages.</summary>
public abstract class NotificationAreaIcon : IDisposable
{
    /// <param name="title">Text shown by the shell when pointing at the icon.</param>
    /// <param name="png">PNG data for the initial icon.</param>
    /// <param name="click">Primary activation, including keyboard activation.</param>
    /// <param name="doubleClick">Double-click action, exclusive of the single click.</param>
    /// <param name="menu">Context-menu entries in display order.</param>
    /// <param name="post">Enqueue an action on the UI thread, to run after the native callback returns.</param>
    public static NotificationAreaIcon Create(string title, ReadOnlySpan<byte> png, Action click, Action doubleClick,
        IReadOnlyList<TrayMenuItem> menu, Action<Action> post)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(click);
        ArgumentNullException.ThrowIfNull(doubleClick);
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(post);
        if (OperatingSystem.IsWindows())
            return new WindowsNotificationAreaIcon(title, png, click, doubleClick, menu, post);
        throw new PlatformNotSupportedException("The notification-area backend currently supports Windows.");
    }

    public abstract void SetImage(ReadOnlySpan<byte> png);
    public abstract void Dispose();
}

public sealed class TrayMenuItem
{
    public static TrayMenuItem Separator { get; } = new();
    public string? Text { get; }
    public Action? Execute { get; }

    private TrayMenuItem() { }

    public TrayMenuItem(string text, Action execute)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentNullException.ThrowIfNull(execute);
        Text = text;
        Execute = execute;
    }
}
