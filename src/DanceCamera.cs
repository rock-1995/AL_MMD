using AL;
using ILLGAMES.Unity;
using ILLGAMES.Unity.Component;
using UnityEngine;

namespace ALMMD;

internal sealed class DanceCamera
{
    private readonly RestoreScope state = new();
    private Camera camera;
    private CameraControllerEX controller;
    private readonly Il2CppSystem.Func<bool> blockInput = (Func<bool>)(() => true);
    public Vector3 Position { get; private set; }
    public Quaternion Rotation { get; private set; }
    public Transform Target => camera ? camera.transform : null;
    private bool isFree;

    public void CaptureFree(ActionMapCameraManager manager, Vector3 waist, Quaternion facing, float distance)
    {
        CaptureView(manager, 0.05f);
        var c = controller;
        if (!c) throw new InvalidOperationException("The map camera has no native CameraControllerEX.");

        var basis = c.BaseTransform;
        var output = c._transformCache;
        var target = c._targetTrans;
        var data = c._cameraData;
        var reset = c._resetData;
        var keys = c._inputKeyUse;
        var buttons = c._isButtons;
        var drags = c._isDrags;
        var noCtrl = c.NoCtrlCondition;
        var zoom = c._zoomCondition;
        var key = c._keyCondition;
        var rotationCalc = c.RotationCalc;
        float fov = c.CameraFov, moveSpeed = c._moveSpeed, keySpeed = c._keySpeed;
        bool limitPos = c.IsLimitPos, limitRot = c.IsLimitRot, limitDir = c.IsLimitDir;
        bool middle = c.RotationMouseMiddle, resetOnly = c.ResetKeyOnly;
        bool lockCursor = c.IsCursorLock, outside = c.IsOutsideTargetTex;
        bool controlNow = c._isControlNow, ctrlNow = c._isCtrlNow, enabled = c.enabled;
        state.Add(() =>
        {
            if (!c) return;
            c.BaseTransform = basis;
            c.SetSelfTransform(output);
            c._targetTrans = target;
            c._cameraData = data; c._resetData = reset; c.CameraFov = fov;
            c._inputKeyUse = keys; c._isButtons = buttons; c._isDrags = drags;
            c.NoCtrlCondition = noCtrl; c.ZoomCondition = zoom; c.KeyCondition = key;
            c.RotationCalc = rotationCalc; c._moveSpeed = moveSpeed; c._keySpeed = keySpeed;
            c.IsLimitPos = limitPos; c.IsLimitRot = limitRot; c.IsLimitDir = limitDir;
            c.RotationMouseMiddle = middle; c.ResetKeyOnly = resetOnly;
            c.IsCursorLock = lockCursor; c.IsOutsideTargetTex = outside;
            c._isControlNow = controlNow; c.SetCtrlNow(ctrlNow);
            c.enabled = enabled;
        });

        // The conversation controller normally writes to a Cinemachine shot.
        // Give the same component the rendered camera and a world-space orbit.
        c.BaseTransform = null;
        c.SetSelfTransform(camera.transform);
        c._targetTrans = null;
        c._cameraData = new CameraController.CameraData();
        c._isButtons = new bool[buttons.Length];
        c._isDrags = new bool[drags.Length];
        c.NoCtrlCondition = null; c.ZoomCondition = null; c.KeyCondition = null;
        c.SetCtrlNow(false); c.ResetIsControlNow();

        // Normal HScene camera settings from hscene.prefab. The map and HScene
        // both apply the player's inversion and sensitivity to GetRotateMove().
        c._inputKeyUse = new CameraControllerEX.InputKeyUseInfo();
        c.ResetKeyOnly = false;
        c.RotationMouseMiddle = false;
        c._moveSpeed = 0.25f;
        c._keySpeed = 10f;
        c.IsLimitPos = false; c.IsLimitRot = false; c.IsLimitDir = false;
        c.RotationCalc = CameraControllerEX.RotationCalcPattern.Pattern0;
        c.IsOutsideTargetTex = true;
        c.IsCursorLock = true;
        CaptureFreeCursor(c);
        // HScene's controller is on its Camera and binds FOV in Awake. The
        // ActionMap controller lives on the map root, so bind its lens here.
        if (c.NowCamera != camera)
        {
            var view = camera;
            var lens = R3.ObservableSubscribeExtensions.Subscribe<float>(c._fov,
                (Action<float>)(value => { if (view) view.fieldOfView = value; }));
            state.Add(lens.Dispose);
        }
        camera.orthographic = false;
        c.SetPosition(new(waist), new((facing * Quaternion.Euler(0, 180, 0)).eulerAngles),
            new(Vector3.back * distance), new(45f), true);
        camera.fieldOfView = c.CameraFov;
        c.CameraUpdate();
        c.enabled = true;
        isFree = true;
    }

    private void CaptureFreeCursor(CameraControllerEX c)
    {
        var cursor = c._gameCursor;
        if (!cursor && Singleton<GameCursor>.IsInstance()) cursor = Singleton<GameCursor>.Instance;
        if (cursor)
        {
            var lockPos = cursor._lockPos;
            state.Add(() =>
            {
                if (!cursor) return;
                cursor.SetCursorLock(false);
                cursor._lockPos = lockPos;
            });
            cursor.SetCursorLock(false);
        }
        GameCursor.MouseLocked = false;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    public bool UsesFreeController(CameraControllerEX instance) => isFree && controller == instance;

    private void CaptureView(ActionMapCameraManager manager, float nearClip)
    {
        CursorLockMode lockMode = Cursor.lockState;
        bool visible = Cursor.visible, nativeLock = GameCursor.IsLock, mouseLocked = GameCursor.MouseLocked;
        state.Add(() =>
        {
            GameCursor.IsLock = nativeLock; GameCursor.MouseLocked = mouseLocked;
            Cursor.lockState = lockMode; Cursor.visible = visible;
        });
        camera = manager ? manager.NowCamera : Camera.main;
        if (!camera) throw new InvalidOperationException("No map camera");
        controller = manager ? manager._camCtrl : null;
        if (!controller) controller = camera.GetComponent<CameraControllerEX>();
        var saved = camera;
        var t = saved.transform;
        Vector3 position = t.position;
        Quaternion rotation = t.rotation;
        float fov = saved.fieldOfView, near = saved.nearClipPlane, orthoSize = saved.orthographicSize;
        bool ortho = saved.orthographic;
        state.Add(() =>
        {
            if (!saved) return;
            t.SetPositionAndRotation(position, rotation);
            saved.fieldOfView = fov; saved.nearClipPlane = near;
            saved.orthographic = ortho; saved.orthographicSize = orthoSize;
        });
        camera.nearClipPlane = Mathf.Min(near, nearClip);
        var brain = manager ? manager._cineBrain : null;
        if (brain)
        {
            bool enabled = brain.enabled;
            state.Add(() => { if (brain) brain.enabled = enabled; });
            brain.enabled = false;
        }
    }

    public void Capture(ActionMapCameraManager manager)
    {
        CaptureView(manager, 0.03f);
        if (controller)
        {
            var c = controller;
            Vector3 pivot = c.CameraPos, direction = c.CameraDir, angles = c.CameraRot;
            var target = c._targetTrans;
            var noCtrl = c.NoCtrlCondition;
            bool locked = c.IsCursorLock;
            state.Add(() =>
            {
                if (!c) return;
                c.NoCtrlCondition = noCtrl; c.IsCursorLock = locked;
                c.CameraPos = pivot; c.CameraDir = direction; c.CameraRot = angles; c._targetTrans = target;
            });
            c.NoCtrlCondition = blockInput;
            c.IsCursorLock = false;
            c.SetCtrlNow(false);
            c.ResetIsControlNow();
            if ((GameCursor.IsLock || GameCursor.MouseLocked) && c._gameCursor)
            {
                c._gameCursor.SetCursorLock(false);
                c._gameCursor.UnLockCursor();
            }
        }
        GameCursor.IsLock = false;
        GameCursor.MouseLocked = false;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = false;
    }

    public void Apply(CameraPose pose, Vector3 origin, Quaternion stageRotation, float scale)
    {
        if (!camera) return;
        var p = pose.Position;
        var r = pose.RotationRadians;
        var raw = Quaternion.Euler(-r.X * Mathf.Rad2Deg, -r.Y * Mathf.Rad2Deg, -r.Z * Mathf.Rad2Deg);
        var localRotation = Quaternion.Euler(0, 180, 0) * raw;
        // Scale the complete MMD camera about the stage origin: interest point
        // and orbit distance share the same calibrated conversion scale.
        Vector3 localPosition = (new Vector3(-p.X, p.Y, -p.Z) +
            localRotation * (Vector3.forward * pose.Distance)) * scale;
        float orthographicSize = pose.Perspective ? 0 :
            Mathf.Abs(pose.Distance * scale) * Mathf.Tan(pose.FieldOfView * Mathf.Deg2Rad * 0.5f);
        ApplyPose(origin + stageRotation * localPosition, stageRotation * localRotation,
            pose.FieldOfView, pose.Perspective, orthographicSize);
    }

    public void Apply(PreparedCameraPose pose)
    {
        if (!camera) return;
        var p = pose.Position;
        var r = pose.Rotation;
        ApplyPose(new Vector3(p.X, p.Y, p.Z), new Quaternion(r.X, r.Y, r.Z, r.W),
            pose.FieldOfView, pose.Perspective, pose.OrthographicSize);
    }

    private void ApplyPose(Vector3 position, Quaternion rotation, float fieldOfView, bool perspective, float orthographicSize)
    {
        Position = position;
        Rotation = rotation;
        if (controller)
        {
            controller._targetTrans = null;
            controller.CameraPos = Position;
            controller.CameraDir = Vector3.zero;
            var basis = controller._transBase;
            controller.CameraRot = (basis ? Quaternion.Inverse(basis.rotation) * Rotation : Rotation).eulerAngles;
        }
        camera.transform.SetPositionAndRotation(Position, Rotation);
        camera.orthographic = !perspective;
        camera.fieldOfView = fieldOfView;
        if (!perspective) camera.orthographicSize = orthographicSize;
    }

    public void Restore()
    {
        isFree = false;
        state.Restore();
        camera = null; controller = null;
    }
}
