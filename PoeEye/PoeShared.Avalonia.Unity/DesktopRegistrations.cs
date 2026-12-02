using System.Reactive.Concurrency;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using PoeShared.ApplicationModel;
using PoeShared.Audio;
using PoeShared.Configuration;
using PoeShared.Input;
using PoeShared.Modularity;
using PoeShared.Overlays;
using PoeShared.Prism;
using PoeShared.Reporting;
using Unity;
using Unity.Extension;
using Unity.Lifetime;

namespace PoeShared.Avalonia.Unity;

public sealed class AvaloniaDesktopRegistrations(IClassicDesktopStyleApplicationLifetime lifetime) : UnityContainerExtension
{
    protected override void Initialize()
    {
        DesktopRegistration.Register<IScheduler>(Container, _ => new SynchronizationContextScheduler(new AvaloniaSynchronizationContext(), true),
            WellKnownSchedulers.UI);
        DesktopRegistration.Register<IScheduler>(Container, _ => new SynchronizationContextScheduler(
            new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Background), true), WellKnownSchedulers.UIIdle);
        DesktopRegistration.Register<IScheduler>(Container, _ => ThreadPoolScheduler.Instance.DisableOptimizations(),
            WellKnownSchedulers.Background);
        DesktopRegistration.Register<TaskScheduler>(Container, _ => new AvaloniaSynchronizationContext(
            Dispatcher.UIThread, DispatcherPriority.Normal).ToTaskScheduler(), WellKnownSchedulers.UI);
        DesktopRegistration.Register<IApplicationAccessor>(Container, _ => new AvaloniaApplicationAccessor(lifetime));
        DesktopRegistration.Register<IOverlayWindowController>(Container,
            c => new OverlayWindowController(() => c.Resolve<IApplicationAccessor>().MainWindow), WellKnownWindows.AllWindows);
        DesktopRegistration.Register<IFactory<IWindowViewController, Window>>(Container,
            _ => new DelegateFactory<IWindowViewController, Window>(window => new AvaloniaWindowViewController(window)));
        Container.RegisterProduct<IHotkeyTracker, HotkeyTracker>();
        Container.RegisterClosedFactory<IHotkeyTracker>();
        Container.RegisterProduct<IAudioNotificationSelectorViewModel, AudioNotificationSelectorViewModel>();
        Container.RegisterClosedFactory<IAudioNotificationSelectorViewModel>();
        DesktopRegistration.Register(Container, c => new ProblemReportService(c.Resolve<IProblemReportPlatform>()));
        DesktopRegistration.Register<IErrorMonitorViewModel>(Container, c => new AvaloniaErrorMonitorViewModel(
            c.Resolve<IAppArguments>(), c.Resolve<IErrorReportingService>(), c.Resolve<IScheduler>(WellKnownSchedulers.UI)));
        DesktopRegistration.Register<ISessionDiagnostics>(Container, c =>
        {
            var app = c.Resolve<IAppConfig>();
            var post = DesktopRegistration.PostOnUi(c);
            return new SessionDiagnostics(app.AppName, app.AppDataDirectory, app.RoamingAppDataDirectory, action =>
            {
                if (Dispatcher.UIThread.CheckAccess()) action();
                else post(action);
            });
        });
    }
}

internal static class DesktopRegistration
{
    public static void Register<T>(IUnityContainer container, Func<IUnityContainer, T> factory, string? name = null) where T : class =>
        container.RegisterFactory<T>(name, c => factory(c), new ContainerControlledLifetimeManager());

    public static Action<Action> PostOnUi(IUnityContainer container)
    {
        var scheduler = container.Resolve<IScheduler>(WellKnownSchedulers.UI);
        return action => scheduler.Schedule(action);
    }
}
