using Character;
using ILLGAMES.Unity;
using UnityEngine;

namespace ALMMD;

internal enum HandPropKind { None, DrinkBottle, Vibrator }
internal enum PropHand { Right, Left }

internal sealed class StageHandProp : IDisposable
{
    private GameObject instance;
    private HandPropKind current;
    private BottleGrip grip;

    public void Set(Human human, MapStageOptions options)
    {
        var kind = options.HandProp.Value;
        if (kind != current) Dispose();
        if (kind == HandPropKind.None) return;

        try
        {
            bool left = options.HoldingHand.Value == PropHand.Left;
            string wristName = left ? "cf_j_hand_L" : "cf_j_hand_R";
            var skeleton = human.Body.GetObjBone();
            var root = skeleton ? skeleton.transform : human.Transform;
            var wrist = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == wristName);
            if (!wrist) throw new InvalidOperationException($"Could not find wrist {wristName}.");
            if (!instance)
            {
                instance = kind == HandPropKind.DrinkBottle
                    ? CommonLib.LoadAsset<GameObject>("ani/pre/000_00.unity3d", "P_al_bottle", true, "lib000_00")
                    : CommonLib.LoadAsset<GameObject>("h/item/000_01.unity3d", "p_item_vibe", true, "lib000_01");
                if (!instance) throw new InvalidOperationException($"Could not load native hand prop {kind}.");
                if (kind == HandPropKind.Vibrator) RestoreToyBindPose(instance);
                current = kind;
            }

            var prop = instance.transform;
            prop.SetParent(wrist, false);
            // The right-hand grip comes from AL's drinking clip al_f_act_00_20_M.
            // The mirrored wrist uses the same palm offset and upright prop axis.
            float sign = left ? -1f : 1f;
            prop.localPosition = new(sign * .52047676f, -.44376150f, .05873102f);
            prop.localRotation = new(.66325265f, sign * .38115463f, sign * .15722659f, .62457734f);
            bool hold = kind == HandPropKind.DrinkBottle && options.LockBottleGrip.Value;
            if (grip != null && (!hold || grip.Wrist != wrist)) ReleaseGrip();
            if (hold)
            {
                grip ??= new BottleGrip(wrist, left);
                grip.Apply();
            }
        }
        catch (Exception ex)
        {
            Dispose();
            Plugin.LogError($"Attaching {kind} to the {options.HoldingHand.Value} hand", ex);
        }
    }

    private static void RestoreToyBindPose(GameObject model)
    {
        // The native item animation normally expands the prefab's shortened bone offsets.
        // Its mesh lists the joints parent first, so restore their bind positions once.
        var skin = model.GetComponentInChildren<SkinnedMeshRenderer>();
        var joints = skin.bones;
        var bind = skin.sharedMesh.bindposes;
        for (int i = 0; i < joints.Length; i++)
        {
            var position = bind[i].inverse.MultiplyPoint3x4(Vector3.zero);
            joints[i].position = skin.transform.TransformPoint(position);
        }
    }

    public void ApplyGrip() => grip?.Apply();

    private void ReleaseGrip()
    {
        grip?.Restore();
        grip = null;
    }

    public void Dispose()
    {
        ReleaseGrip();
        if (instance)
        {
            instance.SetActive(false);
            UnityEngine.Object.Destroy(instance);
        }
        instance = null;
        current = HandPropKind.None;
    }
}
