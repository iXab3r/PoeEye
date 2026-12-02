using System.Runtime.CompilerServices;
using PoeShared.Blazor.Wpf;
using PoeShared.Blazor.Wpf.Automation;

[assembly: TypeForwardedTo(typeof(INativeWindow))]
[assembly: TypeForwardedTo(typeof(IBlazorWindowController))]
[assembly: TypeForwardedTo(typeof(IBlazorWindowNativeController))]
[assembly: TypeForwardedTo(typeof(IBlazorWindowAutomationIdentity))]
[assembly: TypeForwardedTo(typeof(IWindowAspectRatioController))]
[assembly: TypeForwardedTo(typeof(TitleBarDisplayMode))]
[assembly: TypeForwardedTo(typeof(TitleBarDisplayModeExtensions))]
[assembly: TypeForwardedTo(typeof(WindowResizeDirection))]
