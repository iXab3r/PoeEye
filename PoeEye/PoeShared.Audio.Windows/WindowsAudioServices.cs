using NAudio.CoreAudioApi;

namespace PoeShared.Audio.Windows;

/// <param name="post">Schedules callbacks on the same thread that owns the audio services.</param>
public sealed class WindowsAudioServices(Action<Action> post) : IAudioServices
{
    public IAudioDevices OpenDevices(AudioDirection direction) => new WindowsAudioDevices(direction switch
    {
        AudioDirection.Capture => DataFlow.Capture,
        AudioDirection.Playback => DataFlow.Render,
        _ => throw new ArgumentOutOfRangeException(nameof(direction))
    }, post);

    public ISoundPlayer CreatePlayer() => new WindowsSoundPlayer(post);
}
