using PoeShared.Blazor.Wpf;
using Unity;


namespace PoeShared.Windowing;

public static class AvaloniaWindowRegistrations
{
    public const string Shell = "WindowShell";

    public static void RegisterAvaloniaWindows(this IUnityContainer container, bool suppressActivation = false)
    {
        container.RegisterFactory<IAvaloniaWindow>(c =>
        {
            var controller = new AvaloniaNativeWindow(c);
            try
            {
                if (c.IsRegistered<IAvaloniaWindowConfigurator>())
                    c.Resolve<IAvaloniaWindowConfigurator>().Configure(controller);
                controller.SuppressActivation = suppressActivation;
                return controller;
            }
            catch
            {
                controller.Dispose();
                throw;
            }
        });
        container.RegisterFactory<INativeWindow>(c => c.Resolve<IAvaloniaWindow>());
    }
}
