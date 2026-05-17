namespace DualBluetoothAudio.Audio;

/// <summary>
/// Thread-safe queue that holds audio chunks for a configurable number of milliseconds
/// before releasing them, enabling real-time delay adjustment between two outputs.
/// </summary>
public class DelayBuffer
{
    private readonly Queue<(byte[] data, DateTime releaseAt)> _queue = new();
    private readonly object _lock = new();
    private volatile int _delayMs;

    public DelayBuffer(int delayMs) => _delayMs = delayMs;

    public void SetDelay(int ms) => _delayMs = ms;

    public void Add(byte[] data)
    {
        var copy = new byte[data.Length];
        Array.Copy(data, copy, data.Length);
        var releaseAt = DateTime.UtcNow.AddMilliseconds(_delayMs);
        lock (_lock)
            _queue.Enqueue((copy, releaseAt));
    }

    public List<byte[]> Drain()
    {
        var now = DateTime.UtcNow;
        var result = new List<byte[]>();
        lock (_lock)
        {
            while (_queue.Count > 0 && _queue.Peek().releaseAt <= now)
                result.Add(_queue.Dequeue().data);
        }
        return result;
    }

    public void Clear()
    {
        lock (_lock)
            _queue.Clear();
    }
}
