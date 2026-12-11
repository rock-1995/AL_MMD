using System.Collections;
using System.Reflection;
using System.Text.Json;
using ALMMD;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Character;
using ILLGAMES.Unity;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

[BepInPlugin("local.al.fingerprobe", "Finger retargeting verification", "1.0.0")]
[BepInDependency("local.al.mmd")]
public sealed class FingerProbe : BasePlugin { public override void Load() => AddComponent<FingerRunner>(); }

public sealed class FingerRunner : MonoBehaviour
{
    public FingerRunner(IntPtr p) : base(p) { }
    const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    static string Base => Path.GetFullPath(Path.Combine(Paths.BepInExRootPath,".."));
    static string Output => Path.Combine(Base,"results",typeof(DanceRig).Assembly.GetName().Version.ToString());
    static object Field(object obj,string name) => obj.GetType().GetField(name,Flags).GetValue(obj);
    static string LogFile => Path.Combine(Output,Environment.GetEnvironmentVariable("FINGER_PROBE_CAPTURE_ONLY")=="1"?"visual-checks.txt":"checks.txt");
    static void Log(string message) => File.AppendAllText(LogFile,message+Environment.NewLine);
    static void Check(bool success,string message) { Log((success?"PASS ":"FAIL ")+message);if(!success)throw new Exception(message); }
    static float[] Q(Quaternion q)=>new[]{q.x,q.y,q.z,q.w};
    static float[] V(Vector3 p)=>new[]{p.x,p.y,p.z};
    readonly string[] paths = {"synthetic.vmd",@"E:\mmd\02_Conqueror\motion.vmd",@"E:\mmd\01_Girls\motion.vmd"};
    int phase,pause,song,sex=1,sample,samples;
    Human actor;
    DanceRig rig;
    VmdMotion motion;
    Transform[] targets;
    (Transform Bone,Quaternion Q,Vector3 P)[] saved;
    BinaryWriter writer;
    Camera camera;
    RenderTexture screen;
    Material material;
    Light sun;
    float step;
    bool captureOnly=Environment.GetEnvironmentVariable("FINGER_PROBE_CAPTURE_ONLY")=="1";

    void Update()
    {
        try
        {
            if(phase==0)
            {
                if(!AssetBundleManager.Initialized || !UnityEngine.SceneManagement.SceneManager.GetActiveScene().name.Contains("Title") || Time.realtimeSinceStartup<8)return;
                Directory.CreateDirectory(Output);File.WriteAllText(LogFile,"AL_MMD "+typeof(DanceRig).Assembly.GetName().Version+"\n");
                AssetBundleManager.ManifestAdd("al_lib000_08");AssetBundleManager.ManifestAdd("al_lib000_09");
                foreach(var c in Object.FindObjectsOfType<Camera>())c.enabled=false;
                camera=new GameObject("Finger test camera").AddComponent<Camera>();camera.enabled=false;
                camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new(.12f,.15f,.2f);camera.orthographic=true;
                camera.nearClipPlane=.001f;camera.farClipPlane=100;camera.cullingMask=1<<30;
                screen=new RenderTexture(1000,800,24);screen.Create();camera.targetTexture=screen;
                var shader=Shader.Find("Universal Render Pipeline/Lit");Check(shader,"diagnostic Lit shader available");
                material=new Material(shader);material.SetColor("_BaseColor",new(.8f,.84f,.9f));material.SetFloat("_Smoothness",.25f);
                RenderSettings.ambientMode=AmbientMode.Flat;RenderSettings.ambientLight=new(.5f,.5f,.5f);
                sun=new GameObject("Finger test sun").AddComponent<Light>();sun.type=LightType.Directional;sun.intensity=1.2f;
                Application.targetFrameRate=60;CreateActor();return;
            }
            if(phase==9 || pause-->0 || actor.IsReloading)return;
            if(phase==1)
            {
                string path=Path.IsPathRooted(paths[song])?paths[song]:Path.Combine(Base,paths[song]);
                motion=VmdMotion.Load(path);
                saved=actor.Body.GetObjBone().transform.GetComponentsInChildren<Transform>(true).Select(t=>(t,t.localRotation,t.localPosition)).ToArray();
                rig=new DanceRig(actor,motion,sourceTorsoHeight:16.573190689f);rig.Prepare();
                var nodes=((IList)Field(rig,"nodes")).Cast<object>().ToArray();
                targets=nodes.Select(n=>(Transform)Field(n,"Target")).Where(t=>t).ToArray();
                File.WriteAllText(Path.Combine(Output,$"sex{sex}-song{song}-names.json"),JsonSerializer.Serialize(targets.Select(t=>t.name)));
                File.WriteAllText(Path.Combine(Output,$"sex{sex}-song{song}-rest.json"),JsonSerializer.Serialize(targets.Select(t=>new{Name=t.name,Q=Q(t.localRotation),P=V(t.localPosition)})));
                phase=2;return;
            }
            if(phase==2)
            {
                if(!rig.AdvancePreprocessing())return;
                step=song==2?30f:.5f; // Conqueror and synthetic: 60 Hz. Girls: once per second.
                samples=(int)Math.Ceiling(motion.DurationSeconds*30/step)+1;sample=0;
                if(!captureOnly){writer=new BinaryWriter(File.Create(Path.Combine(Output,$"sex{sex}-song{song}.bin")));
                writer.Write(samples);writer.Write(targets.Length);writer.Write(step);}
                Log($"START sex={sex} song={song} samples={samples} sourceFps={motion.SourceFramesPerSecond}");phase=3;return;
            }
            if(phase==3)
            {
                for(int batch=0;batch<100 && sample<samples;batch++,sample++)
                {
                    float frame=sample*step;
                    bool capture=sex==1 && ((song==0 && frame is 0 or 30 or 60 or 90) || (song==1 && frame is 2190 or 2220 or 2250));
                    if(captureOnly && !capture)continue;
                    rig.Apply(frame/30.0);
                    if(writer!=null)foreach(var t in targets)
                    {
                        foreach(float v in Q(t.localRotation))writer.Write(v);
                        foreach(float v in V(t.position))writer.Write(v);
                    }
                    if(capture)
                        foreach(string side in new[]{"L","R"})CaptureHand(side,$"song{song}-f{frame}-{side}");
                }
                if(sample<samples)return;
                writer?.Dispose();writer=null;rig.Restore();rig=null;
                float qerror=0,perror=0;
                foreach(var s in saved){qerror=Math.Max(qerror,1-Math.Abs(Quaternion.Dot(s.Q,s.Bone.localRotation)));perror=Math.Max(perror,Vector3.Distance(s.P,s.Bone.localPosition));}
                Check(qerror<1e-5f && perror<1e-5f,$"restore sex={sex} song={song} rotationDotError={qerror} positionError={perror}");
                if(++song<(captureOnly?2:paths.Length)){phase=1;return;}
                actor.Dispose();if(sex==1 && !captureOnly){sex=0;song=0;CreateActor();return;}
                Log("ALL PASS");phase=9;Application.Quit();
            }
        }
        catch(Exception ex){Directory.CreateDirectory(Output);Log("FAIL "+ex);writer?.Dispose();phase=9;Application.Quit(1);}
    }
    void CreateActor()
    {
        var data=new HumanData((byte)sex);Check(data.LoadFromPreset((byte)sex),"load native preset sex="+sex);
        actor=Human.Create(data);actor.VisibleAll=true;actor.UpdateVisible();pause=8;phase=1;
    }
    void CaptureHand(string side,string name)
    {
        var wrist=targets.Single(t=>t.name=="cf_j_hand_"+side);
        var objects=new List<GameObject>();var meshes=new List<Mesh>();
        Bounds bounds=new Bounds();bool have=false;
        foreach(var skin in actor.GameObject.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if(!skin.enabled || !skin.gameObject.activeInHierarchy || !skin.sharedMesh)continue;
            var weights=skin.sharedMesh.boneWeights;var sb=skin.bones;
            if(weights.Length==0 || sb.Length==0)continue;
            var hand=sb.Select(t=>t && (t==wrist || t.IsChildOf(wrist))).ToArray();
            if(!hand.Any(x=>x))continue;
            bool IsHand(BoneWeight w)=> (hand[w.boneIndex0]?w.weight0:0)+(hand[w.boneIndex1]?w.weight1:0)+(hand[w.boneIndex2]?w.weight2:0)+(hand[w.boneIndex3]?w.weight3:0)>.5f;
            var chosen=weights.Select(IsHand).ToArray();var triangles=skin.sharedMesh.triangles.ToArray();var kept=new List<int>();
            for(int i=0;i<triangles.Length;i+=3)if(chosen[triangles[i]] && chosen[triangles[i+1]] && chosen[triangles[i+2]])kept.AddRange(new[]{triangles[i],triangles[i+1],triangles[i+2]});
            if(kept.Count==0)continue;
            var baked=new Mesh();skin.BakeMesh(baked);var vertices=baked.vertices.ToArray();
            var indices=kept.Distinct().ToArray();var remap=indices.Select((v,i)=>(v,i)).ToDictionary(x=>x.v,x=>x.i);
            var local=indices.Select(i=>wrist.InverseTransformPoint(skin.transform.TransformPoint(vertices[i]))).ToArray();
            var mesh=new Mesh();mesh.vertices=local;mesh.subMeshCount=skin.sharedMesh.subMeshCount;
            for(int sub=0;sub<mesh.subMeshCount;sub++)
            {
                var src=skin.sharedMesh.GetTriangles(sub).ToArray();var dst=new List<int>();
                for(int i=0;i<src.Length;i+=3)if(chosen[src[i]]&&chosen[src[i+1]]&&chosen[src[i+2]])dst.AddRange(new[]{remap[src[i]],remap[src[i+1]],remap[src[i+2]]});
                mesh.SetTriangles(dst.ToArray(),sub);
            }
            var uv=baked.uv.ToArray();mesh.uv=indices.Select(i=>uv[i]).ToArray();
            mesh.RecalculateNormals();mesh.RecalculateTangents();mesh.RecalculateBounds();
            if(!have){bounds=mesh.bounds;have=true;}else bounds.Encapsulate(mesh.bounds);
            var go=new GameObject("Baked hand "+skin.name);go.layer=30;go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterials=skin.sharedMaterials;objects.Add(go);meshes.Add(mesh);Object.Destroy(baked);
            File.WriteAllText(Path.Combine(Output,name+"-"+skin.name+"-mesh.json"),JsonSerializer.Serialize(new{Vertices=local.Select(V),Triangles=kept.Select(i=>remap[i])}));
            Log("MATERIAL "+skin.name+" "+string.Join(",",skin.sharedMaterials.Select(m=>m.shader.name)));
        }
        Check(have,"baked hand "+name);
        File.WriteAllText(Path.Combine(Output,name+"-joints.json"),JsonSerializer.Serialize(targets.Where(t=>t==wrist||t.IsChildOf(wrist)).Select(t=>new{Name=t.name,P=V(wrist.InverseTransformPoint(t.position)),Q=Q(Quaternion.Inverse(wrist.rotation)*t.rotation)})));
        Vector3 along=(wrist.InverseTransformPoint(targets.Single(t=>t.name=="cf_j_middle01_"+side).position)).normalized;
        // Use the rest palm frame, independent of curling fingers.
        Vector3 across=(wrist.InverseTransformPoint(targets.Single(t=>t.name=="cf_j_little01_"+side).position)-wrist.InverseTransformPoint(targets.Single(t=>t.name=="cf_j_index01_"+side).position)).normalized;
        Vector3 normal=Vector3.Cross(along,across).normalized*(side=="L"?1:-1);
        float size=Math.Max(bounds.size.x,Math.Max(bounds.size.y,bounds.size.z));
        for(int view=0;view<2;view++)
        {
            Vector3 direction=(normal*(view==0?1:-1)+along*.3f+across*.4f).normalized;
            camera.transform.position=bounds.center+direction*size*3;camera.transform.rotation=Quaternion.LookRotation(bounds.center-camera.transform.position,along);
            camera.orthographicSize=size*.6f;sun.transform.rotation=camera.transform.rotation*Quaternion.Euler(25,-25,0);
            camera.Render();var previous=RenderTexture.active;RenderTexture.active=screen;
            var tex=new Texture2D(screen.width,screen.height,TextureFormat.RGB24,false);tex.ReadPixels(new Rect(0,0,screen.width,screen.height),0,0);tex.Apply();
            File.WriteAllBytes(Path.Combine(Output,name+$"-view{view}.png"),tex.EncodeToPNG());Object.Destroy(tex);RenderTexture.active=previous;
        }
        foreach(var go in objects){go.SetActive(false);Object.Destroy(go);}foreach(var mesh in meshes)Object.Destroy(mesh);
    }
}
