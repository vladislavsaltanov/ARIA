using System.Text;
using Aria.Audio.Native;

namespace Aria.Audio;

public sealed record InputDevice(string Id, string Name, bool IsDefault)
{
    public override string ToString() => Name;
}

public static class InputDevices
{
    private const int NameCapacity = 512;

    public static IReadOnlyList<InputDevice> List()
    {
        try
        {
            var count = AriaShim.InputCount();
            if (count <= 0)
            {
                return [];
            }
            var idSize = AriaShim.OutputDeviceIdSize();
            if (idSize <= 0)
            {
                return [];
            }
            var devices = new List<InputDevice>(count);
            var nameBuffer = new byte[NameCapacity];
            var idBuffer = new byte[idSize];
            for (var index = 0; index < count; index++)
            {
                if (AriaShim.InputInfo(index, nameBuffer, nameBuffer.Length, idBuffer, idBuffer.Length, out var isDefault) != 0)
                {
                    continue;
                }
                var nul = Array.IndexOf(nameBuffer, (byte)0);
                var name = Encoding.UTF8.GetString(nameBuffer, 0, nul >= 0 ? nul : nameBuffer.Length);
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }
                devices.Add(new InputDevice(Convert.ToBase64String(idBuffer), name, isDefault != 0));
            }
            return devices;
        }
        catch
        {
            return [];
        }
    }
}

public sealed class InputCapture : IDisposable
{
    private IntPtr _handle;

    public int SampleRate { get; }

    public int Channels { get; }

    public InputCapture(InputDevice? device = null, int sampleRate = 48000, int channels = 1)
    {
        SampleRate = sampleRate;
        Channels = channels;
        var id = device is null ? null : Convert.FromBase64String(device.Id);
        var result = AriaShim.CaptureCreate(sampleRate, channels, 2, id, id?.Length ?? 0, out _handle);
        if (result != 0 || _handle == IntPtr.Zero)
        {
            throw new InvalidOperationException($"Input capture could not be opened ({result}).");
        }
    }

    public void Start()
    {
        if (_handle != IntPtr.Zero)
        {
            AriaShim.CaptureStart(_handle);
        }
    }

    public void Stop()
    {
        if (_handle != IntPtr.Zero)
        {
            AriaShim.CaptureStop(_handle);
        }
    }

    public int Read(float[] frames)
    {
        if (_handle == IntPtr.Zero || frames.Length < Channels)
        {
            return 0;
        }
        return AriaShim.CaptureRead(_handle, frames, frames.Length / Channels);
    }

    public void Dispose()
    {
        if (_handle != IntPtr.Zero)
        {
            AriaShim.CaptureStop(_handle);
            AriaShim.CaptureDestroy(_handle);
            _handle = IntPtr.Zero;
        }
    }
}
