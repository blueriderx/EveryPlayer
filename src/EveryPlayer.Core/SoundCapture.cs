using System.Runtime.InteropServices;

namespace EveryPlayer.Core;

/// <summary>
/// Listens to what this app itself is playing (its child processes included, which is where YouTube plays). Windows
/// hands out the sound of a single program since version 2004; nothing of other programs or the microphone is heard.
/// </summary>
public sealed unsafe class SoundCapture : IDisposable
{
    public const int Rate = 44100;

    private const int Channels = 2;
    private readonly Action<ReadOnlySpan<short>> _onSamples;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _stop = new();

    /// <param name="onSamples">Gets interleaved stereo samples, on a thread of its own.</param>
    public SoundCapture(Action<ReadOnlySpan<short>> onSamples)
    {
        _onSamples = onSamples;
        _thread = new Thread(Run) { IsBackground = true, Name = "sound capture" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    /// <summary>Why nothing can be heard, or null.</summary>
    public string? Problem { get; private set; }

    public void Dispose()
    {
        _stop.Set();
        if (Thread.CurrentThread != _thread)
        {
            _thread.Join(TimeSpan.FromSeconds(1));
        }
    }

    private void Run()
    {
        try
        {
            Listen();
        }
        catch (Exception e)
        {
            Problem = e.Message; // an older Windows: the effects simply stay still
        }
    }

    private void Listen()
    {
        var client = Activate();
        var format = new WaveFormat
        {
            Tag = 1, Channels = Channels, Rate = Rate, BytesPerSecond = Rate * Channels * 2, BlockAlign = Channels * 2, BitsPerSample = 16,
        };
        const int shared = 0, loopback = 0x00020000;
        const long tenthOfASecond = 1_000_000;
        client.Initialize(shared, loopback, tenthOfASecond, 0, &format, null);
        var capture = (IAudioCaptureClient)client.GetService(typeof(IAudioCaptureClient).GUID);
        client.Start();
        try
        {
            while (!_stop.Wait(10))
            {
                while (capture.GetNextPacketSize() > 0)
                {
                    if (capture.GetBuffer(out var data, out var frames, out var flags, out _, out _) != 0)
                    {
                        break;
                    }

                    const int silent = 2;
                    if ((flags & silent) != 0)
                    {
                        new Span<short>((void*)data, frames * Channels).Clear();
                    }

                    _onSamples(new ReadOnlySpan<short>((void*)data, frames * Channels));
                    capture.ReleaseBuffer(frames);
                }
            }
        }
        finally
        {
            client.Stop();
        }
    }

    private static IAudioClient Activate()
    {
        var parameters = new ActivationParameters { Type = 1, ProcessId = Environment.ProcessId, Mode = 0 }; // this process and its children
        var variant = new BlobVariant { Type = 65, Size = sizeof(ActivationParameters), Data = (nint)(&parameters) };
        var done = new Completion();
        ActivateAudioInterfaceAsync("VAD\\Process_Loopback", typeof(IAudioClient).GUID, &variant, done, out var operation);
        if (!done.Finished.Wait(TimeSpan.FromSeconds(5)))
        {
            throw new TimeoutException("no answer from the sound system");
        }

        operation.GetActivateResult(out var result, out var client);
        Marshal.ThrowExceptionForHR(result);
        return (IAudioClient)client;
    }

    private sealed class Completion : IActivateCompletion
    {
        public ManualResetEventSlim Finished { get; } = new();

        public void ActivateCompleted(IActivateOperation operation) => Finished.Set();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ActivationParameters
    {
        public int Type;
        public int ProcessId;
        public int Mode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlobVariant
    {
        public ushort Type;
        public ushort Reserved1;
        public ushort Reserved2;
        public ushort Reserved3;
        public int Size;
        public nint Data;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public short Tag;
        public short Channels;
        public int Rate;
        public int BytesPerSecond;
        public short BlockAlign;
        public short BitsPerSample;
        public short Extra;
    }

    [DllImport("mmdevapi", ExactSpelling = true, PreserveSig = false)]
    private static extern void ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)] string device, in Guid iid, BlobVariant* parameters,
        IActivateCompletion completion, out IActivateOperation operation);

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateCompletion
    {
        void ActivateCompleted(IActivateOperation operation);
    }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateOperation
    {
        void GetActivateResult(out int result, [MarshalAs(UnmanagedType.IUnknown)] out object client);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        void Initialize(int shareMode, int flags, long duration, long period, WaveFormat* format, Guid* session);
        int GetBufferSize();
        long GetStreamLatency();
        int GetCurrentPadding();
        void IsFormatSupported();
        void GetMixFormat();
        void GetDevicePeriod();
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle(nint handle);

        [return: MarshalAs(UnmanagedType.IUnknown)]
        object GetService(in Guid iid);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig]
        int GetBuffer(out nint data, out int frames, out int flags, out long devicePosition, out long time);

        void ReleaseBuffer(int frames);
        int GetNextPacketSize();
    }
}
