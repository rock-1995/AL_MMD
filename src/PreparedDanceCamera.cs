using System.Diagnostics;
using System.Numerics;

namespace ALMMD;

internal readonly record struct PreparedCameraPose(
    Vector3 Position, Quaternion Rotation, float FieldOfView, bool Perspective, float OrthographicSize);

internal sealed class PreparedDanceCamera
{
    private readonly int samplesPerSourceFrame;
    private readonly PreparedCameraPose[] poses;
    private readonly bool[] cuts;
    private readonly CameraTrack track;
    private readonly Vector3 origin;
    private readonly Quaternion stageBasis;
    private CameraSubjectWeights weights;
    private int next;

    public PreparedDanceCamera(CameraTrack track, VmdMotion[] motions, float[] scales, Vector3 origin, Quaternion stageRotation, float[] heights = null)
    {
        this.track = track;
        this.origin = origin;
        stageBasis = stageRotation * new Quaternion(0, 1, 0, 0);
        weights = new CameraSubjectWeights(motions, scales, heights);
        // Subdivide source frames so authored cuts stay exact on the roughly 240 Hz cache.
        samplesPerSourceFrame = Math.Max(1, checked((int)Math.Round(8.0 / track.SourceFramesPerFrame)));
        poses = new PreparedCameraPose[checked((int)track.LastFrame * samplesPerSourceFrame + 1)];
        cuts = new bool[poses.Length];
        foreach (uint frame in track.CutFrames())
            cuts[(int)frame * samplesPerSourceFrame] = true;
    }

    public float Progress => (float)next / poses.Length;

    public bool Advance()
    {
        long budget = Stopwatch.Frequency * 4 / 1000;
        long start = Stopwatch.GetTimestamp();
        while (next < poses.Length)
        {
            poses[next] = Evaluate(next / (float)samplesPerSourceFrame);
            next++;
            if (Stopwatch.GetTimestamp() - start >= budget) break;
        }
        if (next < poses.Length) return false;
        weights = null;
        return true;
    }

    private PreparedCameraPose Evaluate(float sourceFrame)
    {
        var pose = track.SampleSourceFrame(sourceFrame);
        var angles = -pose.RotationRadians;
        // Unity Euler uses Z, then X, then Y. Reflect the VMD X/Z axes
        // into stage coordinates with a half turn around Y.
        var raw = Quaternion.CreateFromYawPitchRoll(angles.Y, angles.X, angles.Z);
        var forward = Vector3.Transform(Vector3.UnitZ, raw);
        var position = pose.Position + pose.Distance * forward;
        float timelineFrame = (float)(sourceFrame / track.SourceFramesPerFrame);
        var blend = weights.At(timelineFrame, pose, position, forward);
        float scale = blend.Scale;
        return new(origin + Vector3.Transform(position * scale + Vector3.UnitY * blend.Height, stageBasis),
            stageBasis * raw, pose.FieldOfView, pose.Perspective,
            MathF.Abs(pose.Distance * scale) * MathF.Tan(pose.FieldOfView * (MathF.PI / 360)));
    }

    public PreparedCameraPose Sample(float frame)
    {
        float sample = Math.Clamp((float)(frame * track.SourceFramesPerFrame * samplesPerSourceFrame), 0, poses.Length - 1);
        int index = (int)sample;
        float t = sample - index;
        var a = poses[index];
        if (t == 0 || cuts[index + 1]) return a;
        var b = poses[index + 1];
        return new(Vector3.Lerp(a.Position, b.Position, t), Quaternion.Slerp(a.Rotation, b.Rotation, t),
            FrameSearch.Mix(a.FieldOfView, b.FieldOfView, t), a.Perspective,
            FrameSearch.Mix(a.OrthographicSize, b.OrthographicSize, t));
    }
}

internal sealed class CameraSubjectWeights
{
    private const double Width = 18.0 / 4;
    private const double Radius = 18.0 / 9;
    private static readonly (string Name, float RestY)[] Skeleton =
    {
        ("全ての親", 0), ("センター", 10), ("グルーブ", 0), ("腰", 0), ("体の重心", 0),
        ("上半身", 2), ("上半身2", 2), ("上半身3", 0), ("首", 2.5f), ("頭", 1.5f)
    };
    private readonly BoneTrack[][] bones;
    private readonly Vector3[,] points;
    private readonly float[] scales;
    private readonly float[] heights;

    public CameraSubjectWeights(VmdMotion[] motions, float[] scales, float[] heights = null)
    {
        this.scales = scales;
        this.heights = heights ?? new float[scales.Length];
        bones = motions.Select(m => Skeleton.Select(b => m.Bones.GetValueOrDefault(b.Name)).ToArray()).ToArray();
        points = new Vector3[motions.Length, 3];
    }

    public float ScaleAt(float frame, CameraPose pose, Vector3 camera, Vector3 forward)
        => At(frame, pose, camera, forward).Scale;

    public (float Scale, float Height) At(float frame, CameraPose pose, Vector3 camera, Vector3 forward)
    {
        double direction = 0, scaledDirection = 0, pivot = 0, scaledPivot = 0, mean = 0;
        double heightDirection = 0, heightPivot = 0, heightMean = 0;
        double forwardConfidence = 0;
        double spread = pose.FieldOfView * (Math.PI / 720);
        double front = Math.Max(0, -pose.Distance);
        double proximity = double.PositiveInfinity;
        for (int i = 0; i < bones.Length; i++)
        {
            SampleBody(i, frame);
            mean += scales[i];
            heightMean += heights[i];
            for (int k = 0; k < 3; k++)
            {
                var point = points[i, k];
                var offset = point - camera;
                double depth = Vector3.Dot(offset, forward);
                if (depth > 0)
                {
                    // Fade evidence over one body radius at the camera plane.
                    double fraction = Math.Min(1, depth / Radius);
                    double visibility = fraction * fraction * (3 - 2 * fraction);
                    forwardConfidence = Math.Max(forwardConfidence, visibility);
                    double range = Math.Max(offset.Length(), 1e-9);
                    double angle = Math.Acos(Math.Clamp(depth / range, 0, 1));
                    double bodyAngle = Math.Atan2(Radius, range);
                    double heavy = 1 + 0.25 * angle * angle / (spread * spread + bodyAngle * bodyAngle);
                    double score = visibility * Radius * Radius / (range * range * heavy * heavy);
                    direction += score;
                    scaledDirection += score * scales[i];
                    heightDirection += score * heights[i];
                }
                if (front == 0) continue;
                double focus = Math.Exp(-0.5 * Vector3.DistanceSquared(pose.Position, point) / (Width * Width));
                pivot += focus;
                scaledPivot += focus * scales[i];
                heightPivot += focus * heights[i];
                if (k > 0)
                    proximity = Math.Min(proximity, SegmentDistanceSquared(pose.Position, points[i, k - 1], point));
                for (int j = 0; j < i; j++)
                    proximity = Math.Min(proximity, SegmentDistanceSquared(pose.Position, points[j, k], point));
            }
        }

        // Each body contributes three points, so the common 1/3 cancels.
        double neutral = mean / scales.Length;
        double fromDirection = direction > 0 ? neutral + forwardConfidence * (scaledDirection / direction - neutral) : neutral;
        double neutralHeight = heightMean / scales.Length;
        double fromHeight = direction > 0 ? neutralHeight + forwardConfidence * (heightDirection / direction - neutralHeight) : neutralHeight;
        if (pivot == 0) return ((float)fromDirection, (float)fromHeight);
        double alpha = front * front / (front * front + Width * Width) * Math.Exp(-0.5 * proximity / (Width * Width));
        return ((float)(alpha * (scaledPivot / pivot) + (1 - alpha) * fromDirection),
            (float)(alpha * (heightPivot / pivot) + (1 - alpha) * fromHeight));
    }

    private void SampleBody(int slot, float frame)
    {
        Vector3 position = Vector3.Zero;
        Quaternion rotation = Quaternion.Identity;
        for (int i = 0; i < Skeleton.Length; i++)
        {
            var offset = Vector3.UnitY * Skeleton[i].RestY;
            var track = bones[slot][i];
            var pose = track?.Sample(frame) ?? new BonePose(Vector3.Zero, Quaternion.Identity);
            position += Vector3.Transform(offset + pose.Position, rotation);
            rotation = Quaternion.Normalize(rotation * pose.Rotation);
            if (i == 4) points[slot, 0] = position;
            if (i == 7) points[slot, 1] = position;
        }
        points[slot, 2] = position;
    }

    private static double SegmentDistanceSquared(Vector3 point, Vector3 a, Vector3 b)
    {
        Vector3 segment = b - a;
        float length = segment.LengthSquared();
        float t = length > 0 ? Math.Clamp(Vector3.Dot(point - a, segment) / length, 0, 1) : 0;
        return Vector3.DistanceSquared(point, a + t * segment);
    }
}



