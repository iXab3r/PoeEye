namespace PoeShared.Audio;

public interface IAudioNotificationsManager : IDisposable
{
    IEnumerable<string> Choices();
    Task<string> Import(string name, Stream input);
    void Play(string name, string? outputDeviceId, float volume);
    Task PlayAsync(string name, string? outputDeviceId, float volume, CancellationToken cancellationToken = default);
    void Stop();
}

public interface IAudioNotificationSelectorViewModel
{
    IEnumerable<string> Choices { get; }
    string SelectedSound { get; set; }
    void Connect(Func<string> read, Action<string> write, Func<string?> output, Func<float> volume);
    void Preview(string sound);
}

public sealed class AudioNotificationSelectorViewModel(IAudioNotificationsManager notifications) : IAudioNotificationSelectorViewModel
{
    private Func<string> read = () => "Silence";
    private Action<string> write = _ => { };
    private Func<string?> output = () => null;
    private Func<float> volume = () => 1;

    public IEnumerable<string> Choices => notifications.Choices().Prepend("Silence").Distinct(StringComparer.OrdinalIgnoreCase);
    public string SelectedSound { get => read(); set => write(value); }

    public void Connect(Func<string> read, Action<string> write, Func<string?> output, Func<float> volume)
    {
        this.read = read;
        this.write = write;
        this.output = output;
        this.volume = volume;
    }

    public void Preview(string sound) => notifications.Play(sound, output(), volume());
}

public interface IWaveOutDeviceSelectorViewModel
{
    IEnumerable<AudioDevice> Devices { get; }
    string SelectedId { get; }
    void Select(string id);
}

public sealed class WaveOutDeviceSelectorViewModel(
    IAudioDevices outputs, Func<string?> selectedId, Action<string> select) : IWaveOutDeviceSelectorViewModel
{
    public IEnumerable<AudioDevice> Devices => outputs.Devices.Where(device => device != AudioDevice.All).Prepend(new("", "Default"));
    public string SelectedId => selectedId() ?? "";
    public void Select(string id) => select(id);
}
