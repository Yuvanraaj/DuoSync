using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using DualBluetoothAudio.Models;

namespace DualBluetoothAudio.Audio;

public record OutputDeviceConfig(MMDevice Device, int DelayMs);

public class AudioEngine : IDisposable
{
    private MMDeviceEnumerator? _enumerator;
    private WasapiLoopbackCapture? _capture;
    private readonly List<WasapiOut> _outputs = new();
    private readonly List<BufferedWaveProvider> _buffers = new();
    private readonly List<DelayBuffer?> _delays = new();
    private System.Threading.Timer? _drainTimer;
    private volatile bool _streaming;
    private MMDevice? _sourceDevice;
    private bool _sourceMuted;
    private string? _previousDefaultDeviceId;

    public event Action<string>? StatusChanged;
    public event Action<string>? ErrorOccurred;
    public event Action<float>? LevelChanged;

    public WaveFormat? ActiveFormat { get; private set; }

    public List<AudioDeviceInfo> GetOutputDevices()
    {
        _enumerator?.Dispose();
        _enumerator = new MMDeviceEnumerator();
        return _enumerator
            .EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
            .Select(d => new AudioDeviceInfo(d))
            .ToList();
    }

    public void Start(MMDevice sourceDevice, IReadOnlyList<OutputDeviceConfig> outputConfigs)
    {
        StopInternal();

        try
        {
            _capture = new WasapiLoopbackCapture(sourceDevice);
            var fmt = _capture.WaveFormat;
            ActiveFormat = fmt;

            // 200 ms silence pre-fill prevents underrun pops on first buffer read
            int silenceBytes = (int)(fmt.AverageBytesPerSecond * 0.2);
            silenceBytes = (silenceBytes / fmt.BlockAlign) * fmt.BlockAlign;
            var silence = new byte[silenceBytes];

            for (int i = 0; i < outputConfigs.Count; i++)
            {
                var config = outputConfigs[i];

                var buffer = new BufferedWaveProvider(fmt)
                    { BufferDuration = TimeSpan.FromSeconds(5), DiscardOnBufferOverflow = true };
                buffer.AddSamples(silence, 0, silence.Length);
                _buffers.Add(buffer);

                var output = new WasapiOut(config.Device, AudioClientShareMode.Shared, false, 200);
                output.Init(buffer);
                _outputs.Add(output);

                // Index 0 gets null delay (direct feed), others get delay buffers
                if (i == 0)
                    _delays.Add(null);
                else
                    _delays.Add(new DelayBuffer(config.DelayMs));
            }

            // Redirect Windows default output to the capture source so that all
            // system audio flows through loopback
            _previousDefaultDeviceId = AudioPolicyConfig.GetDefaultDeviceId();
            string? routingWarning = null;
            if (_previousDefaultDeviceId != sourceDevice.ID)
            {
                string? err = AudioPolicyConfig.SetDefaultDevice(sourceDevice.ID);
                if (err != null)
                {
                    routingWarning = $"Auto-routing failed: {err}";
                    _previousDefaultDeviceId = null;
                }
                else
                {
                    System.Threading.Thread.Sleep(300);
                    string? newDefault = AudioPolicyConfig.GetDefaultDeviceId();
                    if (newDefault != sourceDevice.ID)
                    {
                        routingWarning = "Windows default did not switch — echo on Output 1 may persist. " +
                            $"Manually set \"{sourceDevice.FriendlyName}\" as your default output in Windows Sound Settings.";
                        _previousDefaultDeviceId = null;
                    }
                }
            }
            else
            {
                _previousDefaultDeviceId = null;
            }

            System.Threading.Thread.Sleep(200);

            foreach (var output in _outputs)
                output.Play();

            _streaming = true;
            _capture.DataAvailable += OnDataAvailable;
            _capture.RecordingStopped += OnRecordingStopped;
            _capture.StartRecording();

            _drainTimer = new System.Threading.Timer(_ => DrainDelayBuffers(), null, 0, 10);

            _sourceDevice = sourceDevice;
            try
            {
                _sourceDevice.AudioEndpointVolume.Mute = true;
                _sourceMuted = true;
            }
            catch { /* device may not support endpoint volume control */ }

            if (routingWarning != null)
                ErrorOccurred?.Invoke($"⚠ {routingWarning}");
            else
            {
                string status = $"Streaming \"{sourceDevice.FriendlyName}\" → {string.Join(" + ", outputConfigs.Select(c => $"\"{c.Device.FriendlyName}\""))}";
                status += (_sourceMuted ? "  (echo prevention active)" : "");
                StatusChanged?.Invoke(status);
            }
        }
        catch (Exception ex)
        {
            StopInternal();
            ErrorOccurred?.Invoke($"Failed to start: {ex.Message}");
        }
    }

    public void SetDelayMs(int outputIndex, int ms)
    {
        if (outputIndex >= 0 && outputIndex < _delays.Count)
            _delays[outputIndex]?.SetDelay(ms);
    }

    public void Stop()
    {
        StopInternal();
        StatusChanged?.Invoke("Stopped. Ready to stream again.");
    }

    private void StopInternal()
    {
        _streaming = false;
        ActiveFormat = null;

        if (_previousDefaultDeviceId != null)
        {
            AudioPolicyConfig.SetDefaultDevice(_previousDefaultDeviceId);
            _previousDefaultDeviceId = null;
        }

        if (_sourceDevice != null && _sourceMuted)
        {
            try { _sourceDevice.AudioEndpointVolume.Mute = false; } catch { }
            _sourceMuted = false;
            _sourceDevice = null;
        }

        _drainTimer?.Dispose();
        _drainTimer = null;

        if (_capture != null)
        {
            _capture.DataAvailable -= OnDataAvailable;
            _capture.RecordingStopped -= OnRecordingStopped;
            try { _capture.StopRecording(); } catch { }
            _capture.Dispose();
            _capture = null;
        }

        foreach (var output in _outputs)
        {
            output.Stop();
            output.Dispose();
        }
        _outputs.Clear();
        _buffers.Clear();

        foreach (var delay in _delays)
            delay?.Clear();
        _delays.Clear();
    }

    public void PlayTestTone(string deviceId, int durationMs = 1500)
    {
        Task.Run(() =>
        {
            MMDeviceEnumerator? enumerator = null;
            WasapiOut? output = null;
            try
            {
                enumerator = new MMDeviceEnumerator();
                var device = enumerator.GetDevice(deviceId);

                output = new WasapiOut(device, AudioClientShareMode.Shared, false, 300);

                var sine = new SignalGenerator { Frequency = 440, Gain = 0.5 };
                using var done = new System.Threading.ManualResetEventSlim(false);
                output.PlaybackStopped += (_, _) => done.Set();

                output.Init(sine.Take(TimeSpan.FromMilliseconds(durationMs)));
                output.Play();

                done.Wait(durationMs + 2000);
            }
            catch (Exception ex)
            {
                ErrorOccurred?.Invoke($"Test tone failed: {ex.Message}");
            }
            finally
            {
                output?.Stop();
                output?.Dispose();
                enumerator?.Dispose();
            }
        });
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (!_streaming || e.BytesRecorded == 0) return;

        var data = new byte[e.BytesRecorded];
        Array.Copy(e.Buffer, data, e.BytesRecorded);

        // Feed index-0 buffer directly, others via delay buffer
        for (int i = 0; i < _buffers.Count; i++)
        {
            if (i == 0 || _delays[i] == null)
                _buffers[i].AddSamples(data, 0, data.Length);
            else
                _delays[i]!.Add(data);
        }

        // Compute and fire level
        float level = ComputeRmsLevel(data);
        LevelChanged?.Invoke(level);
    }

    private float ComputeRmsLevel(byte[] data)
    {
        if (data.Length < 2) return 0f;

        int sampleCount = data.Length / 2;
        double sumSquares = 0.0;

        for (int i = 0; i < sampleCount; i++)
        {
            short sample = (short)(data[i * 2] | (data[i * 2 + 1] << 8));
            double normalized = sample / 32768.0;
            sumSquares += normalized * normalized;
        }

        float rms = (float)Math.Sqrt(sumSquares / sampleCount);
        // Multiply by 3 for visual amplification, clamp to 0-1
        return Math.Clamp(rms * 3f, 0f, 1f);
    }

    private void DrainDelayBuffers()
    {
        if (!_streaming) return;

        for (int i = 0; i < _delays.Count; i++)
        {
            var delay = _delays[i];
            if (delay == null) continue;
            if (i >= _buffers.Count) continue;

            foreach (var chunk in delay.Drain())
                _buffers[i].AddSamples(chunk, 0, chunk.Length);
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception != null)
            ErrorOccurred?.Invoke($"Capture stopped unexpectedly: {e.Exception.Message}");
    }

    public void Dispose()
    {
        StopInternal();
        _enumerator?.Dispose();
        _enumerator = null;
    }
}
