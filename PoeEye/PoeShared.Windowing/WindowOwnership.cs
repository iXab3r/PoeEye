namespace PoeShared.Windowing;

public static class WindowOwnership
{
    private static readonly object Gate = new();

    private static readonly Dictionary<WindowPlatformHandle, WeakReference<INativeWindow>> Windows = new();
    private static readonly List<(INativeWindow Dialog, WindowPlatformHandle Parent)> Dialogs = new();

    public static IDisposable Register(INativeWindow window, WindowPlatformHandle handle)
    {
        if (handle.Value == 0) return System.Reactive.Disposables.Disposable.Empty;
        var entry = new WeakReference<INativeWindow>(window);
        lock (Gate) Windows[handle] = entry;
        return System.Reactive.Disposables.Disposable.Create(() =>
        {
            lock (Gate)
                if (Windows.TryGetValue(handle, out var current) && ReferenceEquals(current, entry))
                    Windows.Remove(handle);
        });
    }

    public static INativeWindow? Find(WindowPlatformHandle handle)
    {
        lock (Gate)
            return Windows.TryGetValue(handle, out var reference) && reference.TryGetTarget(out var window) ? window : null;
    }

    public static IDisposable PresentDialog(INativeWindow dialog, WindowPlatformHandle parent)
    {
        lock (Gate) Dialogs.Add((dialog, parent));
        return System.Reactive.Disposables.Disposable.Create(() =>
        {
            lock (Gate) Dialogs.Remove((dialog, parent));
        });
    }

    public static INativeWindow? SelectOwner(INativeWindow child, INativeWindow? candidate)
    {
        (INativeWindow Dialog, WindowPlatformHandle Parent)[] dialogs;
        lock (Gate) dialogs = Dialogs.ToArray();
        var seen = new HashSet<INativeWindow>(ReferenceEqualityComparer.Instance) { child };
        while (candidate != null && seen.Add(candidate))
        {
            var handle = candidate.GetPlatformHandle();
            if (handle.Value == 0) return null;
            var blocker = Array.FindLast(dialogs, d => d.Parent == handle && !seen.Contains(d.Dialog)).Dialog;
            if (blocker == null) return candidate;
            candidate = blocker;
        }
        return null;
    }

    public static void SetOwner(INativeWindow child, ref INativeWindow? current, INativeWindow? owner)
    {
        lock (Gate)
        {
            var visited = new HashSet<INativeWindow>(ReferenceEqualityComparer.Instance) { child };
            for (var ancestor = owner; ancestor != null; ancestor = ancestor.Owner)
                if (!visited.Add(ancestor))
                    throw new ArgumentException("Window ownership must be acyclic.", nameof(owner));
            Volatile.Write(ref current, owner);
        }
    }

    public static nint GetOwnerHandle(INativeWindow? owner, nint fallback)
    {
        if (owner == null) return fallback;
        var handle = owner.GetPlatformHandle();
        if (handle.Kind != "HWND" || handle.Value == 0)
            throw new InvalidOperationException("Cross-backend ownership requires a live HWND.");
        return handle.Value;
    }
}
