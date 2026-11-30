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
using System.ComponentModel;
using PoeShared.Reporting;
using PoeShared.Reporting.Windows;
using PoeShared.Services;
using PoeShared.Services.Windows;
using PoeShared.Tray;
using Unity;
using Unity.Extension;
using Unity.Lifetime;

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
        DesktopRegistration.Register(Container, c =>
        {
            var fallbackFlag = c.IsRegistered<IAppArguments>() ? c.Resolve<IAppArguments>().AutostartFlag : null;
            var diagnostics = c.Resolve<ISessionDiagnostics>();
            return new StartupOptions(legacyStartupRunValue, startupTaskAlias, fallbackFlag, DesktopRegistration.PostOnUi(c),
                ex => diagnostics.Report(ex.Message));
        });
        Container.RegisterProduct<IStartupManager, ConfiguredStartupManager>(new ContainerControlledLifetimeManager());
        Container.RegisterClosedFactory<IStartupManager, StartupManagerArgs>();
    }

    private sealed record StartupOptions(string? LegacyRunValue, (string Primary, string Legacy)? TaskAlias,
        string? FallbackFlag, Action<Action> PostOnUi, Action<Exception> ReportError);

    private sealed class ConfiguredStartupManager : IStartupManager
    {
        private readonly WindowsStartupManager manager;

        public ConfiguredStartupManager(StartupManagerArgs args, StartupOptions options)
        {
            var executable = args.ExecutablePath ?? throw new ArgumentException("Startup executable is required.", nameof(args));
            var task = args.UniqueAppName ?? throw new ArgumentException("Startup task name is required.", nameof(args));
            var arguments = string.Join(" ", new[] { args.AutostartFlag ?? options.FallbackFlag, args.CommandLineArgs }
                .Where(arg => !string.IsNullOrWhiteSpace(arg)));
            var legacyTask = options.TaskAlias is { } alias && string.Equals(alias.Primary, task, StringComparison.OrdinalIgnoreCase)
                ? alias.Legacy : null;
            manager = new WindowsStartupManager(executable, task, arguments, options.LegacyRunValue,
                options.PostOnUi, options.ReportError, legacyTask);
            manager.PropertyChanged += (_, e) => PropertyChanged?.Invoke(this, e);
        }

        public bool IsReady => manager.IsReady;
        public bool IsRegistered => manager.IsRegistered;
        public event PropertyChangedEventHandler? PropertyChanged;
        public bool Register() => manager.Register();
        public bool Unregister() => manager.Unregister();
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
