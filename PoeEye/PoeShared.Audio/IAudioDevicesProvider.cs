namespace PoeShared.Audio;

/// <summary>Supplies the live endpoint session used by an audio controller.</summary>
public interface IAudioDevicesProvider
{
    IAudioDevices Devices { get; }
}

public interface ICaptureAudioDevicesProvider : IAudioDevicesProvider;
public interface IRenderAudioDevicesProvider : IAudioDevicesProvider;

/// <summary>Allows a group controller to inspect and change one endpoint without changing selection.</summary>
public interface IAudioEndpointDevices : IAudioDevices
{
    bool? ReadMute(string id);
    float? ReadLevel(string id);
    void SetMute(string id, bool value);
    void SetLevel(string id, float value);
}
