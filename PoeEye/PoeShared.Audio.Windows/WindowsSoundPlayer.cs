using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace PoeShared.Audio.Windows;

internal sealed class WindowsSoundPlayer(Action<Action> post) : ISoundPlayer
{
    private WasapiPlayer? player;
    private WaveStream? source;
    private MMDevice? output;
    private MemoryStream? buffer;
    private bool disposed;
    private TaskCompletionSource? playback;

    public Task PlaybackCompletion => playback?.Task ?? Task.CompletedTask;

    private static WaveStream OpenFile(string path) =>
        Path.GetExtension(path).Equals(".wav", StringComparison.OrdinalIgnoreCase)
            ? new WaveFileReader(path) : new MediaFoundationReader(path);

    public void ValidateFile(string path)
    {
        using var file = OpenFile(path);
        _ = file.ToSampleProvider();
    }

    public void PlayFile(string path, string? outputDeviceId, float volume) =>
        Play(() => OpenFile(path), outputDeviceId, volume);

    public void PlayWave(Stream data, string? outputDeviceId, float volume) => Play(() =>
    {
        buffer = new MemoryStream();
        data.CopyTo(buffer);
        buffer.Position = 0;
        return new WaveFileReader(buffer);
    }, outputDeviceId, volume);

    private void Play(Func<WaveStream> open, string? outputDeviceId, float volume)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        Stop();
        try
        {
            using var devices = new MMDeviceEnumerator();
            output = !string.IsNullOrEmpty(outputDeviceId) ? devices.GetDevice(outputDeviceId)
                : devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            source = open();
            var gain = new VolumeSampleProvider(source.ToSampleProvider()) { Volume = volume };
            var current = player = new WasapiPlayerBuilder().WithDevice(output).WithLatency(80).Build();
            playback = new(TaskCreationOptions.RunContinuationsAsynchronously);
            current.PlaybackStopped += (_, args) => post(() =>
            {
                if (player != current) return;
                if (args.Exception != null && playback is { } failed)
                {
                    failed.TrySetException(args.Exception);
                    _ = failed.Task.Exception;
                }
                Stop();
            });
            current.Init(gain.ToWaveProvider());
            current.Play();
        }
        catch { Stop(); throw; }
    }

    public void Stop()
    {
        var completed = playback;
        playback = null;
        completed?.TrySetResult();
        var previous = player;
        player = null;
        previous?.Dispose();
        source?.Dispose();
        source = null;
        buffer?.Dispose();
        buffer = null;
        output?.Dispose();
        output = null;
    }

    public void Dispose() { disposed = true; Stop(); }
}
