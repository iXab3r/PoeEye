namespace PoeShared.Windowing;

/// <summary>Backend hook. All changes to an owner's input state run on its dispatcher.</summary>
public interface IModalWindowHost
{
    WindowModality Modality { get; }
}

public sealed class WindowModality
{
    private readonly INativeWindow owner;
    private readonly Func<bool> disable;
    private readonly Action enable;
    private int depth;
    private bool restoreEnabled;

    public WindowModality(INativeWindow owner, Func<bool> disable, Action enable)
    {
        this.owner = owner;
        this.disable = disable;
        this.enable = enable;
    }

    public Task AcquireAsync() => Dispatch(Acquire);
    public Task ReleaseAsync() => Dispatch(Release);

    public void Acquire()
    {
        if (!owner.Dispatcher.CheckAccess()) throw new InvalidOperationException("Expected owner dispatcher.");
        if (depth == 0) restoreEnabled = disable();
        depth++;
    }

    public void Release()
    {
        if (!owner.Dispatcher.CheckAccess() || depth == 0) throw new InvalidOperationException("Unbalanced modal release.");
        if (--depth == 0 && restoreEnabled) enable();
    }

    // HWNDs from other applications have no managed dispatcher. Serialize their transitions
    // without holding a lock across EnableWindow, which can synchronously send messages.
    private static readonly TaskFactory ExternalQueue = new(CancellationToken.None, TaskCreationOptions.None,
        TaskContinuationOptions.None, new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler);
    private static readonly Dictionary<WindowPlatformHandle, (int Count, bool Restore)> ExternalOwners = new();

    public static async Task<IAsyncDisposable> BlockOwnerAsync(WindowPlatformHandle handle, Func<bool> disable, Action enable)
    {
        if (handle.Value == 0) return new Lease(() => Task.CompletedTask);
        if (WindowOwnership.Find(handle) is IModalWindowHost managed)
        {
            await managed.Modality.AcquireAsync().ConfigureAwait(false);
            return new Lease(managed.Modality.ReleaseAsync);
        }
        await ExternalQueue.StartNew(() =>
        {
            ExternalOwners[handle] = ExternalOwners.TryGetValue(handle, out var state)
                ? (state.Count + 1, state.Restore) : (1, disable());
        }).ConfigureAwait(false);
        return new Lease(() => ExternalQueue.StartNew(() =>
        {
            var state = ExternalOwners[handle];
            if (state.Count > 1) ExternalOwners[handle] = (state.Count - 1, state.Restore);
            else
            {
                ExternalOwners.Remove(handle);
                if (state.Restore) enable();
            }
        }));
    }

    private sealed class Lease(Func<Task> release) : IAsyncDisposable
    {
        private Func<Task>? remaining = release;
        public ValueTask DisposeAsync() => new(Interlocked.Exchange(ref remaining, null)?.Invoke() ?? Task.CompletedTask);
    }

    private Task Dispatch(Action action)
    {
        if (owner.Dispatcher.CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        owner.Dispatcher.Post(() =>
        {
            try { action(); completion.SetResult(); }
            catch (Exception ex) { completion.SetException(ex); }
        });
        return completion.Task;
    }
}
