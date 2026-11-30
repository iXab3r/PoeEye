using System.Reflection;

namespace PoeShared.Audio;

public sealed class NotificationSounds : IAudioNotificationsManager
{
    private readonly ISoundPlayer player;
    private readonly string folder;
    private readonly string[] folders;
    private readonly Dictionary<string, (Assembly Assembly, string Name)> embedded = new(StringComparer.OrdinalIgnoreCase);

    public NotificationSounds(ISoundPlayer player, Assembly resources, string folder, params string[] fallbackFolders)
        : this(player, [resources], folder, fallbackFolders) { }

    public NotificationSounds(ISoundPlayer player, IReadOnlyList<Assembly> resourceAssemblies, string folder, params string[] fallbackFolders)
    {
        this.player = player;
        this.folder = folder;
        folders = [folder, .. fallbackFolders];
        foreach (var assembly in resourceAssemblies)
        {
            foreach (var name in assembly.GetManifestResourceNames())
                if (name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                    embedded.TryAdd(Path.GetFileNameWithoutExtension(name), (assembly, name));
        }
    }

    private IEnumerable<string> Files() => folders.Where(Directory.Exists)
        .SelectMany(dir => Directory.EnumerateFiles(dir)).Where(path => IsSupported(Path.GetExtension(path)));

    public IEnumerable<string> Choices() => embedded.Keys
        .Concat(Files().Select(p => Path.GetFileNameWithoutExtension(p))).Distinct(StringComparer.OrdinalIgnoreCase);

    private static bool IsSupported(string extension) => extension.Equals(".wav", StringComparison.OrdinalIgnoreCase)
        || extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase);
    public async Task<string> Import(string name, Stream input)
    {
        var filename = Path.GetFileName(name);
        var extension = Path.GetExtension(filename);
        if (!IsSupported(extension)) throw new InvalidDataException("Select a WAV or MP3 file.");
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + extension);
        try
        {
            await using (var file = File.Create(temp)) await input.CopyToAsync(file);
            player.ValidateFile(temp);
            File.Move(temp, Path.Combine(folder, filename), true);
        }
        finally { File.Delete(temp); }
        return Path.GetFileNameWithoutExtension(filename);
    }

    public void Play(string name, string? outputDeviceId, float volume)
    {
        player.Stop();
        if (string.IsNullOrWhiteSpace(name) || name is "None" or "Disabled" or "Silence" || volume <= 0) return;
        var file = Files().FirstOrDefault(path =>
            string.Equals(Path.GetFileNameWithoutExtension(path), name, StringComparison.OrdinalIgnoreCase));
        if (file != null) player.PlayFile(file, outputDeviceId, volume);
        else if (embedded.TryGetValue(name, out var resource))
        {
            using var stream = resource.Assembly.GetManifestResourceStream(resource.Name)!;
            player.PlayWave(stream, outputDeviceId, volume);
        }
        else throw new FileNotFoundException("Notification sound is unavailable: " + name);
    }

    public async Task PlayAsync(string name, string? outputDeviceId, float volume, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Play(name, outputDeviceId, volume);
        var completion = player.PlaybackCompletion;
        try { await completion.WaitAsync(cancellationToken); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (ReferenceEquals(player.PlaybackCompletion, completion)) Stop();
            throw;
        }
    }

    public void Stop() => player.Stop();
    public void Dispose() => player.Dispose();
}
