using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace PoeShared.Audio.Windows;

// Owns the live endpoints for one direction. Device notifications and UI commands are serialized on the UI thread.
internal sealed class WindowsAudioDevices : IAudioEndpointDevices
{
    private sealed class Line : IDisposable
    {
        private readonly MMDevice device;
        public readonly AudioEndpointVolume Volume;
        public bool LastMute;
        public float LastLevel;

        public Line(MMDevice device, Guid context, Action<Line> changed, Action<Action> post)
        {
            this.device = device;
            Volume = device.AudioEndpointVolume;
            LastMute = Volume.Mute;
            LastLevel = Volume.MasterVolumeLevelScalar;
            Volume.NotificationGuid = context;
            Volume.OnVolumeNotification += data =>
            {
                if (data.EventContext != context) post(() => changed(this));
            };
        }

        public void Dispose() => device.Dispose();
    }

    private readonly DataFlow flow;
    private readonly MMDeviceEnumerator enumerator = new();
    private readonly MMDeviceNotificationClient notifications;
    private readonly Dictionary<string, Line> lines = new();
    private readonly Guid context = Guid.NewGuid();
    private readonly Action<Action> post;
    private readonly Timer refresh;
    private bool refreshPending;
    private bool disposed;
    private bool? groupMute;
    private float? groupLevel;

    public WindowsAudioDevices(DataFlow flow, Action<Action> post)
    {
        this.flow = flow;
        this.post = post;
        refresh = new Timer(_ => post(() =>
        {
            if (disposed) return;
            refreshPending = false;
            try { Refresh(); }
            catch (Exception ex) when (IsDeviceError(ex)) { Failed?.Invoke(ex.Message); }
        }));
        notifications = enumerator.CreateNotificationClient(false);
        notifications.DeviceAdded += (_, _) => QueueRefresh();
        notifications.DeviceRemoved += (_, _) => QueueRefresh();
        notifications.DeviceStateChanged += (_, _) => QueueRefresh();
        notifications.PropertyValueChanged += (_, _) => QueueRefresh();
    }

    public IReadOnlyList<AudioDevice> Devices { get; private set; } = [AudioDevice.All];
    public string SelectedId { get; private set; } = AudioDevice.All.Id;
    public bool SynchronizeGroupChanges { get; set; }
    public bool ApplyGroupMuteOnJoin { get; set; }
    public bool Connected => Group ? lines.Count != 0 : lines.ContainsKey(SelectedId);
    public bool? Muted => Connected ? (Group ? groupMute : lines[SelectedId].LastMute) : null;
    public float? Level => Connected ? (Group ? groupLevel : lines[SelectedId].LastLevel) : null;
    public event Action? ListChanged, StateChanged;
    public event Action<string>? Failed;
    private bool Group => SelectedId == AudioDevice.All.Id;
    private IEnumerable<Line> Selected => Group ? lines.Values :
        lines.TryGetValue(SelectedId, out var line) ? [line] : [];

    private void QueueRefresh() => post(() =>
    {
        if (disposed || refreshPending) return;
        refreshPending = true;
        refresh.Change(100, Timeout.Infinite);
    });

    public void Refresh()
    {
        using var active = enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active);
        var choices = new List<AudioDevice> { AudioDevice.All };
        var present = new HashSet<string>();
        foreach (var device in active)
        {
            var keep = false;
            try
            {
                var id = device.ID;
                choices.Add(new(id, device.FriendlyName));
                present.Add(id);
                if (lines.ContainsKey(id)) continue;
                var line = new Line(device, context, OnExternalChange, post);
                keep = true;
                lines.Add(id, line);
                if (Group && (ApplyGroupMuteOnJoin || SynchronizeGroupChanges) && groupMute is bool mute) WriteMute(line, mute);
                if (Group && SynchronizeGroupChanges && groupLevel is float level) WriteLevel(line, level);
            }
            catch (Exception ex) when (IsDeviceError(ex)) { Failed?.Invoke(ex.Message); }
            finally { if (!keep) device.Dispose(); }
        }
        foreach (var id in lines.Keys.Where(id => !present.Contains(id)).ToArray())
        {
            lines[id].Dispose();
            lines.Remove(id);
        }
        if (Group && lines.Values.FirstOrDefault() is { } first)
        {
            groupMute ??= first.LastMute;
            groupLevel ??= first.LastLevel;
        }
        if (!Devices.SequenceEqual(choices))
        {
            Devices = choices;
            ListChanged?.Invoke();
        }
        StateChanged?.Invoke();
    }

    public void Select(string id)
    {
        if (SelectedId == id) return;
        var previousMute = Muted;
        var previousLevel = Level;
        SelectedId = id;
        if (Group)
        {
            groupMute = previousMute ?? lines.Values.FirstOrDefault()?.LastMute;
            groupLevel = previousLevel ?? lines.Values.FirstOrDefault()?.LastLevel;
            if (previousMute.HasValue && (ApplyGroupMuteOnJoin || SynchronizeGroupChanges)) SetMute(previousMute.Value);
            if (SynchronizeGroupChanges && previousLevel.HasValue) SetLevel(previousLevel.Value);
        }
        StateChanged?.Invoke();
    }

    public void SetMute(bool value)
    {
        if (Group) groupMute = value;
        foreach (var line in Selected)
            TryDevice(() => WriteMute(line, value));
        StateChanged?.Invoke();
    }

    public void SetLevel(float value)
    {
        value = Math.Clamp(value, 0, 1);
        if (Group) groupLevel = value;
        foreach (var line in Selected)
            TryDevice(() => WriteLevel(line, value));
        StateChanged?.Invoke();
    }

    public bool? ReadMute(string id) => lines.TryGetValue(id, out var line) ? line.LastMute : null;
    public float? ReadLevel(string id) => lines.TryGetValue(id, out var line) ? line.LastLevel : null;

    public void SetMute(string id, bool value)
    {
        if (!lines.TryGetValue(id, out var line)) return;
        TryDevice(() => WriteMute(line, value));
        StateChanged?.Invoke();
    }

    public void SetLevel(string id, float value)
    {
        if (!lines.TryGetValue(id, out var line)) return;
        TryDevice(() => WriteLevel(line, Math.Clamp(value, 0, 1)));
        StateChanged?.Invoke();
    }

    private void OnExternalChange(Line line)
    {
        if (disposed || !Selected.Contains(line))
        {
            if (!disposed && lines.ContainsValue(line)) TryDevice(() => Read(line));
            return;
        }
        TryDevice(() =>
        {
            var oldMute = line.LastMute;
            var oldLevel = line.LastLevel;
            Read(line);
            if (Group && oldMute != line.LastMute)
            {
                groupMute = line.LastMute;
                if (SynchronizeGroupChanges) SetMute(line.LastMute);
            }
            if (Group && oldLevel != line.LastLevel)
            {
                groupLevel = line.LastLevel;
                if (SynchronizeGroupChanges) SetLevel(line.LastLevel);
            }
            StateChanged?.Invoke();
        });
    }

    private static void Read(Line line)
    {
        line.LastMute = line.Volume.Mute;
        line.LastLevel = line.Volume.MasterVolumeLevelScalar;
    }

    private static void WriteMute(Line line, bool value)
    {
        if (line.Volume.Mute != value) line.Volume.Mute = value;
        line.LastMute = line.Volume.Mute;
    }

    private static void WriteLevel(Line line, float value)
    {
        if (Math.Abs(line.Volume.MasterVolumeLevelScalar - value) > 0.0001f)
            line.Volume.MasterVolumeLevelScalar = value;
        line.LastLevel = line.Volume.MasterVolumeLevelScalar;
    }

    private static bool IsDeviceError(Exception ex) => ex is COMException or UnauthorizedAccessException;
    private void TryDevice(Action operation)
    {
        try { operation(); }
        catch (Exception ex) when (IsDeviceError(ex)) { Failed?.Invoke(ex.Message); }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        refresh.Dispose();
        notifications.Dispose();
        foreach (var line in lines.Values) line.Dispose();
        enumerator.Dispose();
    }
}
