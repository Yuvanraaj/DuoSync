using NAudio.CoreAudioApi;

namespace DualBluetoothAudio.Models;

public class AudioDeviceInfo
{
    public string Id { get; }
    public string FriendlyName { get; }
    public MMDevice Device { get; }

    public AudioDeviceInfo(MMDevice device)
    {
        Id = device.ID;
        FriendlyName = device.FriendlyName;
        Device = device;
    }

    public override string ToString() => FriendlyName;
}
