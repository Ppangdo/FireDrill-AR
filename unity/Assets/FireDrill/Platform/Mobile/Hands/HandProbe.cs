using System;
using System.IO;
using FireDrill.Core.Hands;
using FireDrill.Platform.Mobile.Input;
using FireDrill.Runtime;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace FireDrill.Platform.Mobile
{
    /// <summary>One hand detection for the gesture logic (Core.Hands.HandInteraction): landmarks and palm in building
    /// coordinates, plus the world ray along the hand (wrist → middle knuckle) for aiming.</summary>
    public sealed class HandObservation
    {
        public HandFrame Frame;
        /// <summary>Input on, same alignment generation, not too old, tracking (same test as the handle check).</summary>
        public bool Fresh;
        public bool HasAim;
        public Ray Aim;
    }

    // IHandPointer is the shared contract in FireDrill.Platform.Mobile.Input (wearable display branch).
    public sealed class HandProbe : MonoBehaviour, IHandPointer, IInteractionSource
    {
        [Serializable] class Settings
        {
            public float handle_check_radius_m, handle_hold_s, targetHz, maxAgeMs, syncMs, maxSpreadM, pinchM, abandonMs;
            public int inputWidth, minConfidence;
            public int[] labelsCm;
        }
        [Serializable] class Observation
        {
            public long timestampNs, frameId;
            public int generation, labelCm, trial, handedness;
            public string session;
            public Vector3 cameraPosition;
            public Quaternion cameraRotation;
            public Vector3[] landmarks = new Vector3[21], joints = new Vector3[21];
            public float[] depth = new float[21];
            public int[] confidence = new int[21];
            public float distance, latencyMs, holdSeconds;
            public bool found, depthValid, fired;
        }

        // Integration supplies the registered building root, edge, input gate and alignment generation.
        public bool InputEnabled { get; private set; } = true;
        public void SetInputEnabled(bool enabled)
        {
            if (InputEnabled == enabled) return;
            InputEnabled = enabled; generation++; pointer = false; hold.Clear();
        }
        public bool probeMode;
        public TextAsset config;
        public TextAsset mobileInput;
        // The main app reads the packed config files and passes their text here (no TextAssets in the APK).
        public string configJson, mobileInputJson;
        public Transform building;
        public event Action<Intent> IntentRaised;
        /// <summary>Every finished detection (found or not), after the handle check.</summary>
        public event Action<HandObservation> Observed;
        public string FocusedTargetId { get; private set; }
        public void SetHandle(string edge, Vector3 buildingPoint, int alignmentGeneration)
        {
            FocusedTargetId = edge; handle = buildingPoint; generation = alignmentGeneration;
            hold.Clear(); pointer = false;
        }

        readonly HandHold hold = new HandHold();
        readonly Observation row = new Observation();
        Settings settings;
        ARCameraManager rgb;
        AROcclusionManager occlusion;
        Camera view;
        HandDetector detector;
        StreamWriter log;
        XRCpuImage depth, confidence;
        XRCpuImage.AsyncConversion conversion;
        XRCameraIntrinsics intrinsics;
        Matrix4x4 worldToBuilding;
        int generation, width, height, phase;
        long latest, stamp, id, pointerTime;
        double arrival, nextCapture, pointerExpiry;
        Vector3 handle;
        Ray pointerRay;
        bool pointer, pinch, synced;
        string trialSession;
        int label, trial;
        float LastAge => (float)((Time.realtimeSinceStartupAsDouble-arrival)*1000);

        void OnEnable()
        {
            settings = JsonUtility.FromJson<Settings>(config != null ? config.text : configJson);
            string inputText = mobileInput != null ? mobileInput.text : mobileInputJson;
            if (!string.IsNullOrEmpty(inputText))
            {
                var input = JsonUtility.FromJson<Settings>(inputText);
                settings.handle_check_radius_m = input.handle_check_radius_m;
                settings.handle_hold_s = input.handle_hold_s;
            }
            rgb = GetComponent<ARCameraManager>(); view = GetComponent<Camera>();
            occlusion = GetComponent<AROcclusionManager>();
            occlusion.requestedEnvironmentDepthMode = EnvironmentDepthMode.Best;
            occlusion.environmentDepthTemporalSmoothingRequested = false;
            detector = new HandDetector();
            trialSession = Guid.NewGuid().ToString("N");
            if (probeMode)
            {
                log = File.AppendText(Path.Combine(Application.persistentDataPath,"hand-diag.jsonl"));
                log.AutoFlush = true;
            }
            rgb.frameReceived += Frame;
        }
        void OnDisable()
        {
            if (rgb) rgb.frameReceived -= Frame;
            detector?.Dispose(); detector = null;
            Release(); log?.Dispose(); pointer = false; hold.Clear();
        }
        void Release()
        {
            if (phase != 0) conversion.Dispose();
            if (depth.valid) depth.Dispose();
            if (confidence.valid) confidence.Dispose();
            phase = 0;
        }
        void Frame(ARCameraFrameEventArgs frame)
        {
            if (!frame.timestampNs.HasValue) return;
            latest = frame.timestampNs.Value;
            if (phase != 0 || !InputEnabled || ARSession.state != ARSessionState.SessionTracking ||
                Time.realtimeSinceStartupAsDouble < nextCapture || !rgb.TryAcquireLatestCpuImage(out var image)) return;
            using (image)
            {
                long time = (long)Math.Round(image.timestamp * 1e9);
                if (time <= stamp || Math.Abs(time-latest) > settings.syncMs*1e6 || !rgb.TryGetIntrinsics(out intrinsics)) return;
                stamp = time; arrival = Time.realtimeSinceStartupAsDouble; nextCapture = arrival + 1/settings.targetHz;
                row.cameraPosition = transform.position; row.cameraRotation = transform.rotation;
                row.generation = generation; row.labelCm = label; row.trial = trial; row.session = trialSession;
                worldToBuilding = building.worldToLocalMatrix;
                width = settings.inputWidth; height = Mathf.RoundToInt((float)image.height*width/image.width);
                conversion = image.ConvertAsync(new XRCpuImage.ConversionParams(image,TextureFormat.RGBA32,
                    XRCpuImage.Transformation.None) { outputDimensions = new Vector2Int(width,height) });
                phase = 1; id++;
                synced = !occlusion.environmentDepthTemporalSmoothingEnabled &&
                    occlusion.TryAcquireEnvironmentDepthCpuImage(out depth) &&
                    occlusion.TryAcquireEnvironmentDepthConfidenceCpuImage(out confidence) &&
                    Math.Abs(depth.timestamp-image.timestamp)*1000 <= settings.syncMs &&
                    Math.Abs(confidence.timestamp-depth.timestamp)*1000 <= settings.syncMs &&
                    depth.dimensions == confidence.dimensions && confidence.format == XRCpuImage.Format.OneComponent8;
            }
        }
        void Update()
        {
            if (ARSession.state != ARSessionState.SessionTracking)
            {
                if (FocusedTargetId != null) SetHandle(null,default,generation+1);
                pointer = false; hold.Clear();
            }
            if (phase == 1 && conversion.status.IsDone())
            {
                if (conversion.status != XRCpuImage.AsyncConversionStatus.Ready) { hold.Clear(); pointer=false; Release(); return; }
                detector.Submit(conversion.GetData<byte>(),width,height,id,stamp);
                phase = 2;
            }
            if (phase == 2 && detector.Poll() == id)
            {
                try { Observe(); }
                finally { Release(); }
            }
            else if (phase == 2 && LastAge > settings.abandonMs)
            {
                // No result in time (dropped by the graph or a lost callback): never wait forever.
                detector.Abandon();
                hold.Clear(); pointer = false;
                Release();
            }
        }

        float ReadDepth(XRCpuImage.Plane plane, int x, int y)
        {
            int i = y*plane.rowStride + x*plane.pixelStride;
            if (depth.format == XRCpuImage.Format.DepthFloat32)
                return plane.data.Reinterpret<float>(1)[i/sizeof(float)];
            if (depth.format == XRCpuImage.Format.DepthUint16)
                return plane.data.Reinterpret<ushort>(1)[i/sizeof(ushort)]*.001f;
            return 0;
        }
        bool Point(float u,float v,out Vector3 world,out float z,out int quality)
        {
            world = default; z = 0; quality = 0;
            if (!synced || !HandHold.Pixel(u,v,depth.width,depth.height,out int x,out int y) ||
                x<1 || y<1 || x+1>=depth.width || y+1>=depth.height) return false;
            var dp = depth.GetPlane(0); var cp = confidence.GetPlane(0);
            float center = ReadDepth(dp,x,y);
            quality = cp.data[y*cp.rowStride+x*cp.pixelStride];
            for (int j=y-1;j<=y+1;j++)
            for (int i=x-1;i<=x+1;i++)
            {
                float sample = ReadDepth(dp,i,j);
                if (!(sample>0 && Mathf.Abs(sample-center)<=settings.maxSpreadM) ||
                    cp.data[j*cp.rowStride+i*cp.pixelStride]<settings.minConfidence) return false;
            }
            var p = intrinsics.principalPoint; var f = intrinsics.focalLength; var r = intrinsics.resolution;
            z = center;
            world = row.cameraPosition + row.cameraRotation * new Vector3((u*r.x-p.x)*z/f.x,(p.y-v*r.y)*z/f.y,z);
            return true;
        }
        readonly Vector3[] worldJoints = new Vector3[21];
        readonly Vector2[] overlay = new Vector2[21];
        void Observe()
        {
            var values = detector.Result;
            row.timestampNs = stamp; row.frameId = id; row.latencyMs = LastAge;
            int previousHand = row.handedness;
            row.found = values[63] != 0; row.handedness = row.found ? (int)values[64] : 0;
            if (previousHand != row.handedness) hold.Clear();
            bool fresh = InputEnabled && generation == row.generation && row.latencyMs <= settings.maxAgeMs &&
                ARSession.state == ARSessionState.SessionTracking;
            for (int i=0;i<21;i++)
            {
                var point = row.found ? new Vector3(values[3*i],values[3*i+1],values[3*i+2]) : default;
                row.landmarks[i] = point; row.depth[i]=0; row.confidence[i]=0; row.joints[i]=default;
                if (!row.found) continue;
                var r = intrinsics.resolution; var p = intrinsics.principalPoint; var f = intrinsics.focalLength;
                Vector3 local = new Vector3((point.x*r.x-p.x)/f.x,(p.y-point.y*r.y)/f.y,1);
                overlay[i] = view.WorldToScreenPoint(row.cameraPosition+row.cameraRotation*local);
                if (Point(point.x,point.y,out worldJoints[i],out row.depth[i],out row.confidence[i]))
                    row.joints[i] = worldToBuilding.MultiplyPoint3x4(worldJoints[i]);
            }
            row.depthValid = row.depth[0]>0 && row.depth[5]>0 && row.depth[17]>0;
            row.distance = -1; float dot = 0;
            if (row.depthValid && FocusedTargetId != null)
            {
                var wrist=row.joints[0]; var index=row.joints[5]; var pinky=row.joints[17];
                var toHandle=handle-(wrist+index+pinky)/3f;
                row.distance=toHandle.magnitude;
                // Model labels assume a mirrored selfie. Raw rear-camera RGB reverses that convention.
                var palm=Vector3.Cross(index-wrist,pinky-wrist)*row.handedness;
                dot=Vector3.Dot(palm,toHandle);
            }
            row.fired=hold.Observe(fresh ? FocusedTargetId : null,generation,stamp,Math.Max(stamp,latest),
                (long)(settings.maxAgeMs*1e6),row.distance,dot,settings.handle_check_radius_m,settings.handle_hold_s);
            row.holdSeconds=hold.Seconds;
            if(row.fired) IntentRaised?.Invoke(new Intent(IntentKind.HandleCheck,FocusedTargetId,hold.Seconds));
            pointer=fresh && row.depth[8]>0 && row.depth[6]>0 && (worldJoints[8]-worldJoints[6]).sqrMagnitude>0;
            if(pointer)
            {
                pointerRay=new Ray(worldJoints[8],(worldJoints[8]-worldJoints[6]).normalized);
                pinch=row.depth[4]>0 && Vector3.Distance(worldJoints[8],worldJoints[4])<=settings.pinchM;
                pointerTime=stamp; pointerExpiry=arrival+settings.maxAgeMs/1000;
            }
            if (fresh && pendingTap && tapGeneration==generation)
            {
                pendingTap=false;
                var direction=Quaternion.Inverse(row.cameraRotation)*view.ScreenPointToRay(tapPixel).direction;
                var r=intrinsics.resolution; var p=intrinsics.principalPoint; var f=intrinsics.focalLength;
                if(direction.z>0 && Point((direction.x*f.x/direction.z+p.x)/r.x,(p.y-direction.y*f.y/direction.z)/r.y,
                    out var target,out _,out _)) SetHandle("probe-door",worldToBuilding.MultiplyPoint3x4(target),generation+1);
            }
            if (log != null) log.WriteLine(JsonUtility.ToJson(row));
            if (Observed != null) Observed(Snapshot(fresh));
        }
        readonly HandObservation observation = new HandObservation();
        readonly FireDrill.Core.Vec3[] frameLandmarks = new FireDrill.Core.Vec3[21];
        HandObservation Snapshot(bool fresh)
        {
            for (int i=0;i<21;i++) frameLandmarks[i]=new FireDrill.Core.Vec3(row.landmarks[i].x,row.landmarks[i].y,row.landmarks[i].z);
            FireDrill.Core.Vec3? palm=null;
            if (row.depthValid)
            {
                var c=(row.joints[0]+row.joints[5]+row.joints[17])/3f;
                palm=new FireDrill.Core.Vec3(c.x,c.y,c.z);
            }
            observation.Frame=new HandFrame { Ns=stamp, Found=row.found, Landmarks=frameLandmarks,
                Aspect=width>0 ? (float)height/width : 1f, Palm=palm };
            observation.Fresh=fresh;
            observation.HasAim=row.depthValid && row.depth[9]>0 && (worldJoints[9]-worldJoints[0]).sqrMagnitude>0;
            if (observation.HasAim)
                observation.Aim=new Ray((worldJoints[0]+worldJoints[5]+worldJoints[17])/3f,(worldJoints[9]-worldJoints[0]).normalized);
            return observation;
        }
        bool pendingTap;
        int tapGeneration;
        Vector2 tapPixel;
        void LateUpdate()
        {
            if (!probeMode) return;
            var touch=Touchscreen.current?.primaryTouch;
            if(touch != null && touch.press.wasPressedThisFrame && touch.position.ReadValue().y>Screen.height*.2f)
            { pendingTap=true; tapGeneration=generation; tapPixel=touch.position.ReadValue(); }
        }
        public bool TryGetPointer(out Ray ray,out bool pressed,out long timestampNs)
        {
            bool ok=pointer && Time.realtimeSinceStartupAsDouble<=pointerExpiry;
            ray=ok?pointerRay:default; pressed=ok && pinch; timestampNs=ok?pointerTime:0; return ok;
        }
        void OnGUI()
        {
            if (!probeMode || settings == null) return;
            GUI.Label(new Rect(10,10,Screen.width,50),$"Depth {row.depthValid}   Handle {row.distance:F3} m   Hold {row.holdSeconds:F2} s   Trial {trial} / {label} cm");
            if(row.found && LastAge<=settings.maxAgeMs)
                foreach(var xy in overlay) GUI.Label(new Rect(xy.x,Screen.height-xy.y,20,20),"●");
            int count=settings.labelsCm.Length+1;
            for(int i=0;i<count;i++)
                if(GUI.Button(new Rect(i*Screen.width/count,Screen.height*.85f,Screen.width/count,Screen.height*.15f),i==settings.labelsCm.Length ? "End trial" : settings.labelsCm[i]+" cm"))
                { label=i==settings.labelsCm.Length ? 0 : settings.labelsCm[i]; trial++; SetHandle(FocusedTargetId,handle,generation+1); }
        }
    }
}
