namespace PoeShared.Audio;

public enum AudioDirection { Capture, Playback }

public sealed record AudioDevice(string Id, string Name)
{
    public static readonly AudioDevice All = new("all", "All devices");
    public override string ToString() => Name;
}

public interface IAudioDevices : IDisposable
{
    IReadOnlyList<AudioDevice> Devices { get; }
    string SelectedId { get; }
    /// <summary>Propagate external level and mute changes between devices selected as a group.</summary>
    bool SynchronizeGroupChanges { get; set; }
    /// <summary>Apply the current mute state when selecting the group or adding an endpoint, even when ongoing synchronization is disabled.</summary>
    bool ApplyGroupMuteOnJoin { get; set; }
    bool Connected { get; }
    bool? Muted { get; }
    float? Level { get; }
    event Action? ListChanged;
    event Action? StateChanged;
    event Action<string>? Failed;
    void Refresh();
    void Select(string id);
    void SetMute(bool value);
    void SetLevel(float value);
}
