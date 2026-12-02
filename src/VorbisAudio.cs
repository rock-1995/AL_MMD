using System.Runtime.InteropServices;

namespace ALMMD;

internal static unsafe class VorbisAudio
{
    private const string Decoder = @"Vorbis\vorbisfile.dll";
    private const DllImportSearchPath DecoderSearchPath = DllImportSearchPath.AssemblyDirectory |
        DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.System32;

    // OggVorbis_File from the bundled libvorbisfile 1.3.7 Windows x64 build.
    [StructLayout(LayoutKind.Sequential, Size = 840)]
    private struct VorbisFile { public IntPtr DataSource; }

    [StructLayout(LayoutKind.Sequential)]
    private struct VorbisInfo
    {
        public int Version;
        public int Channels;
        public int SampleRate;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nuint ReadCallback(IntPtr buffer, nuint size, nuint count, IntPtr handle);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SeekCallback(IntPtr handle, long offset, int origin);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int TellCallback(IntPtr handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct Callbacks
    {
        public ReadCallback Read;
        public SeekCallback Seek;
        public IntPtr Close;
        public TellCallback Tell;
    }

    private static readonly Callbacks FileCallbacks = new() { Read = Read, Seek = Seek, Tell = Tell };

    public static PcmAudio Load(string path)
    {
        using var file = File.OpenHandle(path);
        var state = default(VorbisFile);
        int result = ov_open_callbacks(file.DangerousGetHandle(), &state, IntPtr.Zero, 0, FileCallbacks);
        if (result != 0) throw new InvalidDataException($"Unable to open {path} as Ogg Vorbis (code {result}).");
        try { return Decode(&state, path); }
        finally { ov_clear(&state); }
    }

    private static PcmAudio Decode(VorbisFile* state, string path)
    {
        var info = ov_info(state, 0);
        long length = ov_pcm_total(state, -1);
        if (info == null || info->Channels <= 0 || info->SampleRate <= 0 || length <= 0)
            throw new InvalidDataException($"{path} contains no playable Vorbis audio.");

        int channels = info->Channels;
        int sampleRate = info->SampleRate;
        ReadOnlySpan<int> channelOrder = WaveChannelOrder(channels);
        var samples = new float[checked((int)(length * channels))];
        int offset = 0, previousLink = 0;
        while (true)
        {
            int frames = ov_read_float(state, out float** block, 4096, out int link);
            if (frames == 0) break;
            if (frames < 0 || frames > (samples.Length - offset) / channels)
                throw new InvalidDataException($"Unable to decode Vorbis audio in {path} (code {frames}).");
            if (link != previousLink)
            {
                info = ov_info(state, link);
                if (info == null || info->Channels != channels || info->SampleRate != sampleRate)
                    throw new InvalidDataException($"The audio format changes within {path}.");
                previousLink = link;
            }
            for (int channel = 0; channel < channels; channel++)
            {
                float* input = block[channelOrder.IsEmpty ? channel : channelOrder[channel]];
                int index = offset + channel;
                for (int frame = 0; frame < frames; frame++, index += channels) samples[index] = input[frame];
            }
            offset += frames * channels;
        }

        if (offset == 0) throw new InvalidDataException($"{path} contains no playable Vorbis audio.");
        if (offset != samples.Length) Array.Resize(ref samples, offset);
        return new PcmAudio(channels, sampleRate, samples);
    }

    // Vorbis and Windows PCM order multichannel speakers differently.
    private static ReadOnlySpan<int> WaveChannelOrder(int channels) => channels switch
    {
        3 => new[] { 0, 2, 1 },
        5 => new[] { 0, 2, 1, 3, 4 },
        6 => new[] { 0, 2, 1, 5, 3, 4 },
        7 => new[] { 0, 2, 1, 6, 5, 3, 4 },
        8 => new[] { 0, 2, 1, 7, 5, 6, 3, 4 },
        _ => default
    };

    private static nuint Read(IntPtr buffer, nuint size, nuint count, IntPtr handle)
    {
        if (size == 0) return 0;
        return ReadFile(handle, buffer, (uint)(size * count), out uint read, IntPtr.Zero) ? read / size : 0;
    }

    private static int Seek(IntPtr handle, long offset, int origin) =>
        SetFilePointerEx(handle, offset, out _, origin) ? 0 : -1;

    private static int Tell(IntPtr handle) =>
        SetFilePointerEx(handle, 0, out long position, 1) && position <= int.MaxValue ? (int)position : -1;

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadFile(IntPtr handle, IntPtr buffer, uint size, out uint read, IntPtr overlapped);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFilePointerEx(IntPtr handle, long offset, out long position, int origin);

    [DllImport(Decoder, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DecoderSearchPath)]
    private static extern int ov_open_callbacks(IntPtr source, VorbisFile* state, IntPtr initial, int length, Callbacks callbacks);

    [DllImport(Decoder, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DecoderSearchPath)]
    private static extern VorbisInfo* ov_info(VorbisFile* state, int link);

    [DllImport(Decoder, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DecoderSearchPath)]
    private static extern long ov_pcm_total(VorbisFile* state, int link);

    [DllImport(Decoder, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DecoderSearchPath)]
    private static extern int ov_read_float(VorbisFile* state, out float** pcm, int frames, out int link);

    [DllImport(Decoder, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DecoderSearchPath)]
    private static extern int ov_clear(VorbisFile* state);
}
