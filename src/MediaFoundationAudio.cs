using System.Buffers;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace ALMMD;

[SupportedOSPlatform("windows")]
internal static class MediaFoundationAudio
{
    private const uint FirstAudioStream = 0xfffffffd;
    private const uint AllStreams = 0xfffffffe;
    private static readonly Guid MajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid Subtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid Audio = new("73647561-0000-0010-8000-00aa00389b71");
    private static readonly Guid Pcm = new("00000001-0000-0010-8000-00aa00389b71");
    private static readonly Guid ChannelCount = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    private static readonly Guid SampleRate = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    private static readonly Guid BitsPerSample = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");

    private readonly record struct PcmFormat(int Channels, int Rate, int Bits);

    public static PcmAudio Load(string path)
    {
        try
        {
            Marshal.ThrowExceptionForHR(CoInitializeEx(IntPtr.Zero, 0)); // COINIT_MULTITHREADED
            try
            {
                Marshal.ThrowExceptionForHR(MFStartup(0x00020070, 1)); // MF_VERSION, MFSTARTUP_NOSOCKET
                try
                {
                    Marshal.ThrowExceptionForHR(MFCreateSourceReaderFromURL(Path.GetFullPath(path), IntPtr.Zero, out var reader));
                    try { return Decode(reader); }
                    finally { Marshal.ReleaseComObject(reader); }
                }
                finally { MFShutdown(); }
            }
            finally { CoUninitialize(); }
        }
        catch (Exception ex) when (ex is COMException or DllNotFoundException)
        {
            throw new InvalidDataException($"Windows Media Foundation could not decode {path}: {ex.Message}", ex);
        }
    }

    private static PcmAudio Decode(SourceReader reader)
    {
        reader.SetStreamSelection(AllStreams, false);
        reader.SetStreamSelection(FirstAudioStream, true);
        Marshal.ThrowExceptionForHR(MFCreateMediaType(out var requested));
        try
        {
            requested.SetGuid(MajorType, Audio);
            requested.SetGuid(Subtype, Pcm);
            reader.SetCurrentMediaType(FirstAudioStream, IntPtr.Zero, requested);
        }
        finally { Marshal.ReleaseComObject(requested); }

        var format = GetFormat(reader);
        if (format.Channels <= 0 || format.Rate <= 0 || format.Bits is not (8 or 16 or 24 or 32))
            throw new InvalidDataException("Invalid decoded PCM format.");

        var samples = new ArrayBufferWriter<float>();
        while (true)
        {
            reader.ReadSample(FirstAudioStream, 0, IntPtr.Zero, out var flags, IntPtr.Zero, out var sample);
            try
            {
                if ((flags & ReaderFlags.Error) != 0) throw new InvalidDataException("Audio decoding failed.");
                if ((flags & ReaderFlags.CurrentMediaTypeChanged) != 0 && GetFormat(reader) != format)
                    throw new InvalidDataException("The audio format changed within the track.");
                if (sample != null) ReadSamples(sample, format, samples);
            }
            finally { if (sample != null) Marshal.ReleaseComObject(sample); }
            if ((flags & ReaderFlags.EndOfStream) != 0) break;
        }

        if (samples.WrittenCount == 0) throw new InvalidDataException("The music file contains no audio samples.");
        return new PcmAudio(format.Channels, format.Rate, samples.WrittenSpan.ToArray());
    }

    private static PcmFormat GetFormat(SourceReader reader)
    {
        reader.GetCurrentMediaType(FirstAudioStream, out var type);
        try
        {
            type.GetUInt32(ChannelCount, out int channels);
            type.GetUInt32(SampleRate, out int rate);
            type.GetUInt32(BitsPerSample, out int bits);
            return new PcmFormat(channels, rate, bits);
        }
        finally { Marshal.ReleaseComObject(type); }
    }

    private static unsafe void ReadSamples(MediaSample sample, PcmFormat format, ArrayBufferWriter<float> samples)
    {
        sample.ConvertToContiguousBuffer(out var buffer);
        try
        {
            buffer.Lock(out IntPtr data, IntPtr.Zero, out int length);
            try
            {
                int bytesPerSample = format.Bits / 8;
                if (length % (format.Channels * bytesPerSample) != 0)
                    throw new InvalidDataException("The decoded audio has an incomplete PCM frame.");
                int count = length / bytesPerSample;
                PcmAudio.DecodeSamples(new ReadOnlySpan<byte>((void*)data, length), samples.GetSpan(count).Slice(0, count), format.Bits, false);
                samples.Advance(count);
            }
            finally { buffer.Unlock(); }
        }
        finally { Marshal.ReleaseComObject(buffer); }
    }

    [Flags]
    private enum ReaderFlags : uint { Error = 1, EndOfStream = 2, CurrentMediaTypeChanged = 0x20 }

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoInitializeEx(IntPtr reserved, uint flags);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void CoUninitialize();

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFStartup(uint version, uint flags);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFShutdown();

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateMediaType(out MediaType type);

    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MFCreateSourceReaderFromURL(string path, IntPtr attributes, out SourceReader reader);

    // Vtable gaps skip the unused methods of each Windows Media Foundation interface.
    [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface SourceReader
    {
        void _VtblGap1_1();
        void SetStreamSelection(uint stream, [MarshalAs(UnmanagedType.Bool)] bool selected);
        void _VtblGap2_1();
        void GetCurrentMediaType(uint stream, out MediaType type);
        void SetCurrentMediaType(uint stream, IntPtr reserved, MediaType type);
        void _VtblGap3_1();
        void ReadSample(uint stream, uint controlFlags, IntPtr actualStream, out ReaderFlags flags, IntPtr timestamp, out MediaSample sample);
    }

    [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface MediaType
    {
        void _VtblGap1_4();
        void GetUInt32(in Guid key, out int value);
        void _VtblGap2_16();
        void SetGuid(in Guid key, in Guid value);
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface MediaSample
    {
        void _VtblGap1_38();
        void ConvertToContiguousBuffer(out MediaBuffer buffer);
    }

    [ComImport, Guid("045fa593-8799-42b8-bc8d-8968c6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface MediaBuffer
    {
        void Lock(out IntPtr data, IntPtr maximumLength, out int currentLength);
        void Unlock();
    }
}
