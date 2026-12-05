namespace ALMMD;

// ReadParts is the production song/model-binding implementation. Only its
// unrelated audio and facial-preparation dependencies are replaced here.
internal sealed class PreparedGaze { public PreparedGaze(VmdMotion motion,VmdMotion face) {} }
internal static class VorbisAudio {public static PcmAudio Load(string p)=>throw new NotSupportedException();}
internal static class MediaFoundationAudio {public static PcmAudio Load(string p)=>throw new NotSupportedException();}
internal static class Plugin {public static readonly TestLog Logger=new();}
internal sealed class TestLog
{
    public readonly List<string> Warnings=new();
    public void LogInfo(object value) {}
    public void LogWarning(object value)=>Warnings.Add(value.ToString());
}
