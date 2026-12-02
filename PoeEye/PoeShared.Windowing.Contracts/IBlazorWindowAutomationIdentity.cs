#nullable enable

namespace PoeShared.Blazor.Wpf.Automation;

/// <summary>
/// Defines a stable automation identity for an EyeAuras Blazor window.
/// Implementations expose the window-level identifier that is used to derive stable browser view identifiers.
/// </summary>
public interface IBlazorWindowAutomationIdentity
{
    /// <summary>
    /// Gets or sets the stable automation identifier assigned to the window.
    /// </summary>
    string AutomationId { get; set; }
}
