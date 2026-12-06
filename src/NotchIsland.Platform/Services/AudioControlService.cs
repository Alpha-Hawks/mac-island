using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NotchIsland.Core.Models;

namespace NotchIsland.Platform.Services;

/// <summary>
/// Full CoreAudio/WASAPI device manager for Master Volume/Mute, Microphone Mute,
/// device enumeration, real-time output & mic level metering, speaker test chime, and mic test monitor.
/// </summary>
public sealed class AudioControlService : IDisposable
{
    private readonly MMDeviceEnumerator _enumerator = new();
    private WaveOutEvent? _testPlayer;
    private WaveInEvent? _micMonitor;
    private BufferedWaveProvider? _micBuffer;
    private WaveOutEvent? _micLoopbackOut;
    private float _liveMicPeak;
    private bool _disposed;

    public float LiveMicLevel => _liveMicPeak;

    public int GetMasterVolumePercent()
    {
        try
        {
            using var dev = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return (int)Math.Round(dev.AudioEndpointVolume.MasterVolumeLevelScalar * 100f);
        }
        catch { return 50; }
    }

    public void SetMasterVolumePercent(int percent)
    {
        try
        {
            using var dev = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            dev.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(percent / 100f, 0f, 1f);
            if (percent > 0 && dev.AudioEndpointVolume.Mute)
                dev.AudioEndpointVolume.Mute = false;
        }
        catch { }
    }

    public bool IsOutputMuted()
    {
        try
        {
            using var dev = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return dev.AudioEndpointVolume.Mute;
        }
        catch { return false; }
    }

    public bool ToggleOutputMute()
    {
        try
        {
            using var dev = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            dev.AudioEndpointVolume.Mute = !dev.AudioEndpointVolume.Mute;
            return dev.AudioEndpointVolume.Mute;
        }
        catch { return false; }
    }

    public bool IsMicrophoneMuted()
    {
        try
        {
            using var dev = _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            return dev.AudioEndpointVolume.Mute;
        }
        catch { return false; }
    }

    public bool ToggleMicrophoneMute()
    {
        try
        {
            using var dev = _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            dev.AudioEndpointVolume.Mute = !dev.AudioEndpointVolume.Mute;
            return dev.AudioEndpointVolume.Mute;
        }
        catch { return false; }
    }

    public float GetCurrentOutputPeak(string? deviceId = null)
    {
        try
        {
            using var dev = string.IsNullOrEmpty(deviceId)
                ? _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
                : _enumerator.GetDevice(deviceId);
            return Math.Clamp(dev.AudioMeterInformation.MasterPeakValue, 0f, 1f);
        }
        catch { return 0f; }
    }

    public float GetCurrentInputPeak(string? deviceId = null)
    {
        try
        {
            using var dev = string.IsNullOrEmpty(deviceId)
                ? _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications)
                : _enumerator.GetDevice(deviceId);
            return Math.Clamp(Math.Max(_liveMicPeak, dev.AudioMeterInformation.MasterPeakValue), 0f, 1f);
        }
        catch { return _liveMicPeak; }
    }

    public bool IsAnyAppUsingMicrophone()
    {
        try
        {
            using var dev = _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            var sessions = dev.AudioSessionManager.Sessions;
            for (int i = 0; i < sessions.Count; i++)
            {
                if (sessions[i].State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive)
                    return true;
            }
        }
        catch { }
        return false;
    }

    public List<AudioEndpointInfo> GetOutputDevices() => EnumerateDevices(DataFlow.Render, Role.Multimedia);
    public List<AudioEndpointInfo> GetInputDevices() => EnumerateDevices(DataFlow.Capture, Role.Communications);

    private List<AudioEndpointInfo> EnumerateDevices(DataFlow flow, Role role)
    {
        var list = new List<AudioEndpointInfo>();
        try
        {
            string? defaultId = null;
            try
            {
                using var def = _enumerator.GetDefaultAudioEndpoint(flow, role);
                defaultId = def.ID;
            }
            catch { }

            foreach (var d in _enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
            {
                using (d)
                {
                    list.Add(new AudioEndpointInfo
                    {
                        Id = d.ID,
                        FriendlyName = d.FriendlyName,
                        IsDefault = d.ID == defaultId,
                        IsInput = flow == DataFlow.Capture
                    });
                }
            }
        }
        catch { }
        return list;
    }

    /// <summary>
    /// Plays a pleasant two-tone crystalline test chime so the user can verify speakers/headphones before joining a call.
    /// </summary>
    public void PlaySpeakerTestChime()
    {
        try
        {
            _testPlayer?.Stop();
            _testPlayer?.Dispose();

            var note1 = new SignalGenerator(44100, 2) { Frequency = 523.25, Gain = 0.16, Type = SignalGeneratorType.Sin }
                .Take(TimeSpan.FromMilliseconds(220));
            var note2 = new SignalGenerator(44100, 2) { Frequency = 659.25, Gain = 0.18, Type = SignalGeneratorType.Sin }
                .Take(TimeSpan.FromMilliseconds(320));
            var seq = note1.FollowedBy(note2);

            _testPlayer = new WaveOutEvent();
            _testPlayer.Init(seq);
            _testPlayer.Play();
        }
        catch { }
    }

    /// <summary>
    /// Monitors microphone input for 3 seconds (playing back gently so user can test their mic before a call).
    /// </summary>
    public async Task RunMicTestAsync(CancellationToken ct = default)
    {
        StopMicTest();
        try
        {
            _micBuffer = new BufferedWaveProvider(new WaveFormat(44100, 16, 1))
            {
                DiscardOnBufferOverflow = true,
                BufferDuration = TimeSpan.FromMilliseconds(350)
            };

            _micMonitor = new WaveInEvent { WaveFormat = new WaveFormat(44100, 16, 1), BufferMilliseconds = 40 };
            _micMonitor.DataAvailable += (_, e) =>
            {
                _micBuffer?.AddSamples(e.Buffer, 0, e.BytesRecorded);
                float max = 0;
                for (int i = 0; i < e.BytesRecorded - 1; i += 2)
                {
                    short sample = BitConverter.ToInt16(e.Buffer, i);
                    float abs = Math.Abs(sample / 32768f);
                    if (abs > max) max = abs;
                }
                _liveMicPeak = max;
            };

            _micLoopbackOut = new WaveOutEvent();
            _micLoopbackOut.Init(_micBuffer);
            _micMonitor.StartRecording();
            _micLoopbackOut.Play();

            await Task.Delay(3000, ct);
        }
        catch { }
        finally
        {
            StopMicTest();
        }
    }

    public void StopMicTest()
    {
        try
        {
            _micMonitor?.StopRecording();
            _micMonitor?.Dispose();
            _micMonitor = null;
            _micLoopbackOut?.Stop();
            _micLoopbackOut?.Dispose();
            _micLoopbackOut = null;
            _micBuffer = null;
            _liveMicPeak = 0;
        }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopMicTest();
        try { _testPlayer?.Stop(); _testPlayer?.Dispose(); } catch { }
        try { _enumerator.Dispose(); } catch { }
    }
}
