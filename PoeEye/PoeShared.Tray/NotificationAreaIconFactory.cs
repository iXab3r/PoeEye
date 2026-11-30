namespace PoeShared.Tray;

public delegate NotificationAreaIcon NotificationAreaIconFactory(string title, byte[] png, Action click,
    Action doubleClick, IReadOnlyList<TrayMenuItem> menu);
