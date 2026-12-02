using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PInvoke;

namespace PoeShared.Blazor.Wpf;

partial class NativeWindow
{
    private IntPtr registryHandle;
    private bool modalPresentationPending;
    // A Hide ends the modal presentation; retain subsequent Show/Hide until its blockers are released.
    private bool? visibilityAfterModal;
    private bool automaticOwnerResolved;
    private WeakReference<PoeShared.Windowing.INativeWindow> automaticOwner;
    private bool hasBeenPresented;
    // Accessed only on this owner's dispatcher, including requests from dialogs on other dispatchers.
    public PoeShared.Windowing.WindowModality Modality { get; }

    internal long RegistryId => windowId;
    internal IntPtr RegistryHandle => Volatile.Read(ref registryHandle);
    internal bool RegistryClosed => isClosedTcs.Task.IsCompleted;

    private IntPtr ResolveAutomaticOwner()
    {
        if (!AutoOwner) return IntPtr.Zero;
        if (!automaticOwnerResolved)
        {
            automaticOwnerResolved = true;
            var candidate = PoeShared.Windowing.WindowOwnership.Find(new("HWND", User32.GetForegroundWindow()));
            if (candidate == this || candidate?.IsVisible != true) candidate = NativeWindowRegistry.Instance.GetMainWindow();
            var selected = PoeShared.Windowing.WindowOwnership.SelectOwner(this, candidate);
            if (selected == null || !selected.IsVisible) return IntPtr.Zero;
            automaticOwner = new(selected);
        }
        return automaticOwner != null && automaticOwner.TryGetTarget(out var owner)
            ? owner.GetPlatformHandle().Value : IntPtr.Zero;
    }

    private void PreparePresentation(WindowView window)
    {
        if (window.IsVisible)
        {
            ReconcileTopmost(window);
            return;
        }
        PrepareOwnership(window);
        if (!hasBeenPresented)
        {
            hasBeenPresented = true;
            ApplyWindowStartupLocation(window, WindowStartupLocation);
        }
    }

    private async Task CompleteModalShowAsync(WindowView window, ShowDialogCommand command)
    {
        try
        {
            await ShowDialogCore(window, command.CancellationToken);
            command.CompletionSource.TrySetResult(true);
        }
        catch (Exception error)
        {
            command.CompletionSource.TrySetException(error);
        }
    }
}
