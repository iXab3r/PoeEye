using System.Reactive.Concurrency;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using PoeShared.ApplicationModel;
using PoeShared.Audio;
using PoeShared.Audio.Windows;
using PoeShared.Configuration;
using PoeShared.Input;
using PoeShared.Input.Windows;
using PoeShared.Modularity;
using PoeShared.Overlays;
using PoeShared.Overlays.Windows;
using PoeShared.Prism;
using PoeShared.Reporting;
using PoeShared.Reporting.Windows;
using PoeShared.Services;
using PoeShared.Services.Windows;
using PoeShared.Tray;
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
        DesktopRegistration.Register<IApplicationAccessor>(Container, _ => new AvaloniaApplicationAccessor(lifetime));
        DesktopRegistration.Register<IOverlayWindowController>(Container,
            c => new OverlayWindowController(() => c.Resolve<IApplicationAccessor>().MainWindow), WellKnownWindows.AllWindows);
        DesktopRegistration.Register<IFactory<IWindowViewController, Window>>(Container,
            _ => new DelegateFactory<IWindowViewController, Window>(window => new AvaloniaWindowViewController(window)));
        DesktopRegistration.Register<IFactory<IHotkeyTracker>>(Container, _ => new DelegateFactory<IHotkeyTracker>(() => new HotkeyTracker()));
        DesktopRegistration.Register<IFactory<IAudioNotificationSelectorViewModel>>(Container,
            c => new DelegateFactory<IAudioNotificationSelectorViewModel>(
                () => new AudioNotificationSelectorViewModel(c.Resolve<IAudioNotificationsManager>())));
        DesktopRegistration.Register(Container, c => new ProblemReportService(c.Resolve<IProblemReportPlatform>()));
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

public sealed class WindowsDesktopRegistrations(string? legacyStartupRunValue = null) : UnityContainerExtension
{
    protected override void Initialize()
    {
        Container.RegisterInstance<IScheduler>(WellKnownSchedulers.InputHook, ImmediateScheduler.Instance);
        DesktopRegistration.Register<IWindowTracker>(Container, _ => new WindowsWindowTracker(), WellKnownWindows.MainWindow);
        DesktopRegistration.Register<IGlobalHotkeys>(Container, c => new WindowsGlobalHotkeys(
            c.Resolve<IScheduler>(WellKnownSchedulers.InputHook), c.Resolve<IScheduler>(WellKnownSchedulers.UI),
            c.Resolve<IWindowTracker>(WellKnownWindows.MainWindow)));
        DesktopRegistration.Register<IOverlayInput>(Container, _ => new WindowsOverlayInput());
        DesktopRegistration.Register<IProblemReportPlatform>(Container, _ => new WindowsProblemReportPlatform());
        DesktopRegistration.Register<IAudioServices>(Container, c => new WindowsAudioServices(DesktopRegistration.PostOnUi(c)));
        DesktopRegistration.Register<IAudioDevices>(Container, c => c.Resolve<IAudioServices>().OpenDevices(AudioDirection.Capture),
            nameof(AudioDirection.Capture));
        DesktopRegistration.Register<IAudioDevices>(Container, c => c.Resolve<IAudioServices>().OpenDevices(AudioDirection.Playback),
            nameof(AudioDirection.Playback));
        DesktopRegistration.Register<ICaptureAudioDevicesProvider>(Container,
            c => new CaptureDeviceProvider(c.Resolve<IAudioDevices>(nameof(AudioDirection.Capture))));
        DesktopRegistration.Register<IRenderAudioDevicesProvider>(Container,
            c => new RenderDeviceProvider(c.Resolve<IAudioDevices>(nameof(AudioDirection.Playback))));
        DesktopRegistration.Register<NotificationAreaIconFactory>(Container, c =>
        {
            var post = DesktopRegistration.PostOnUi(c);
            return (title, png, click, doubleClick, menu) => NotificationAreaIcon.Create(title, png, click, doubleClick, menu, post);
        });
        DesktopRegistration.Register<IFactory<IStartupManager, StartupManagerArgs>>(Container,
            c => new StartupManagerFactory(legacyStartupRunValue, DesktopRegistration.PostOnUi(c), c.Resolve<ISessionDiagnostics>()));
    }

    private sealed class StartupManagerFactory(string? legacyRunValue, Action<Action> post, ISessionDiagnostics diagnostics)
        : IFactory<IStartupManager, StartupManagerArgs>
    {
        private readonly object gate = new();
        private IStartupManager? instance;

        public IStartupManager Create(StartupManagerArgs args)
        {
            lock (gate)
            {
                if (instance != null) return instance;
                var executable = args.ExecutablePath ?? throw new ArgumentException("Startup executable is required.", nameof(args));
                var task = args.UniqueAppName ?? throw new ArgumentException("Startup task name is required.", nameof(args));
                var arguments = string.Join(" ", new[] { args.AutostartFlag, args.CommandLineArgs }.Where(arg => !string.IsNullOrWhiteSpace(arg)));
                return instance = new WindowsStartupManager(executable, task, arguments, legacyRunValue, post, ex => diagnostics.Report(ex.Message));
            }
        }
    }

    private sealed class CaptureDeviceProvider(IAudioDevices devices) : ICaptureAudioDevicesProvider
    {
        public IAudioDevices Devices => devices;
    }

    private sealed class RenderDeviceProvider(IAudioDevices devices) : IRenderAudioDevicesProvider
    {
        public IAudioDevices Devices => devices;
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
