using PoeShared.Modularity;
using System.Reactive.Concurrency;
using PoeShared.Audio;
using PoeShared.Audio.Windows;
using PoeShared.Configuration;
using PoeShared.Input;
using PoeShared.Input.Windows;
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

namespace PoeShared.Avalonia.Unity;

public sealed class WindowsDesktopRegistrations : UnityContainerExtension
{
    private readonly string? legacyStartupRunValue;
    private readonly (string Primary, string Legacy)? startupTaskAlias;

    public WindowsDesktopRegistrations(string? legacyStartupRunValue = null)
        : this(legacyStartupRunValue, null) { }

    public WindowsDesktopRegistrations(string? legacyStartupRunValue, (string Primary, string Legacy)? startupTaskAlias)
    {
        this.legacyStartupRunValue = legacyStartupRunValue;
        this.startupTaskAlias = startupTaskAlias;
    }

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
            c => new StartupManagerFactory(legacyStartupRunValue, startupTaskAlias,
                c.IsRegistered<IAppArguments>() ? c.Resolve<IAppArguments>().AutostartFlag : null,
                DesktopRegistration.PostOnUi(c), c.Resolve<ISessionDiagnostics>()));
    }

    private sealed class StartupManagerFactory(string? legacyRunValue, (string Primary, string Legacy)? taskAlias, string? autostartFlag, Action<Action> post, ISessionDiagnostics diagnostics)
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
                var arguments = string.Join(" ", new[] { args.AutostartFlag ?? autostartFlag, args.CommandLineArgs }.Where(arg => !string.IsNullOrWhiteSpace(arg)));
                var legacyTaskName = taskAlias is { } alias && string.Equals(alias.Primary, task, StringComparison.OrdinalIgnoreCase)
                    ? alias.Legacy : null;
                return instance = new WindowsStartupManager(executable, task, arguments, legacyRunValue, post, ex => diagnostics.Report(ex.Message), legacyTaskName);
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
