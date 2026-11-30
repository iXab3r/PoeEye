namespace PoeShared.Audio;

public interface IAudioServices
{
    IAudioDevices OpenDevices(AudioDirection direction);
    ISoundPlayer CreatePlayer();
}

public interface ISoundPlayer : IDisposable
{
    Task PlaybackCompletion => Task.CompletedTask;
    void ValidateFile(string path);
    void PlayFile(string path, string? outputDeviceId, float volume);
    /// <summary>The caller owns the stream and may dispose it when this method returns.</summary>
    void PlayWave(Stream source, string? outputDeviceId, float volume);
    void Stop();
}
