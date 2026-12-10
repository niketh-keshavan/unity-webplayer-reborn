// UnityEngine shim: Camera (state + projection math), Light, Skybox, lightmap containers.
// Conventions follow Unity: left-handed world, camera looks down local +Z, screen origin bottom-left,
// pixel rect taken from the normalized viewport rect and the screen size. Rendering goes to RenderHooks.Draw.

using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public partial class Camera : Behaviour
    {
        private static readonly List<Camera> Registry = new List<Camera>();
        private static Camera _current;

        private float _fieldOfView = 60f;
        private float _orthographicSize = 5f;
        private float _nearClip = 0.3f;
        private float _farClip = 1000f;
        private float _depth = -1f;
        private float _aspectOverride;
        private bool _orthographic;
        private int _cullingMask = -1;
        private int _eventMask = -1; // UNVERIFIED default: Everything (-1)
        private Color _backgroundColor = new Color(0.19215686f, 0.3019608f, 0.4745098f, 0.019607844f);
        private CameraClearFlags _clearFlags = CameraClearFlags.Skybox;
        private Rect _rect = new Rect(0f, 0f, 1f, 1f);
        private RenderTexture _targetTexture;
        private RenderingPath _renderingPath = RenderingPath.UsePlayerSettings;
        private DepthTextureMode _depthTextureMode = DepthTextureMode.None;
        private TransparencySortMode _transparencySortMode = TransparencySortMode.Default;
        private Matrix4x4 _projectionOverride;
        private bool _hasProjectionOverride;
        private Matrix4x4 _worldToCameraOverride;
        private bool _hasWorldToCameraOverride;

        public bool useOcclusionCulling { get; set; } = true;

        public Camera()
        {
            lock (Registry) Registry.Add(this);
        }

        /// <summary>
        /// Instantiate copies a camera with MemberwiseClone, which skips the constructor. The copy joins the
        /// registry here so Camera.main and Camera.allCameras see it.
        /// </summary>
        internal override Object CreateClone()
        {
            var copy = (Camera)base.CreateClone();
            lock (Registry) Registry.Add(copy);
            return copy;
        }

        // ---- static accessors ----

        /// <summary>
        /// The first active, enabled camera tagged "MainCamera", else the first active, enabled camera.
        /// Unity's documented result is null when no enabled camera carries the tag. The fallback is kept
        /// because the loop tests depend on it; it has not been checked against the engine.
        /// </summary>
        public static Camera main
        {
            get
            {
                Camera fallback = null;
                lock (Registry)
                {
                    foreach (Camera c in Registry)
                    {
                        // ObjectLifetime removes a camera from Registry when it is destroyed, so the registry holds
                        // only live cameras. The check stays as a cheap backstop.
                        if (c.m_IsDestroyed || !c.isActiveAndEnabled) continue;
                        if (c.gameObject != null && c.gameObject.tag == "MainCamera") return c;
                        if (fallback == null) fallback = c;
                    }
                }
                return fallback;
            }
        }

        /// <summary>Unity 2.x-4.x spelling of <see cref="main"/>.</summary>
        public static Camera mainCamera
        {
            get { return main; }
        }

        public static Camera current
        {
            get { return _current; }
        }

        public static Camera[] allCameras
        {
            get
            {
                lock (Registry)
                {
                    List<Camera> result = new List<Camera>();
                    foreach (Camera c in Registry) if (!c.m_IsDestroyed && c.isActiveAndEnabled) result.Add(c);
                    return result.ToArray();
                }
            }
        }

        /// <summary>
        /// Fills cameras with the live cameras (same set as allCameras) and returns the number written. Larger arrays
        /// are filled from the front; an array shorter than allCamerasCount throws ArgumentException, and null throws
        /// NullReferenceException (both as the public docs describe).
        /// </summary>
        public static int GetAllCameras(Camera[] cameras)
        {
            if (cameras == null) throw new NullReferenceException("cameras is null");
            Camera[] all = allCameras;
            if (cameras.Length < all.Length)
                throw new ArgumentException("Array is smaller than allCamerasCount", "cameras");
            for (int i = 0; i < all.Length; i++) cameras[i] = all[i];
            return all.Length;
        }

        public static int allCamerasCount
        {
            get { return allCameras.Length; }
        }

        // ---- lens and viewport ----

        public float fieldOfView
        {
            get { return _fieldOfView; }
            set { _fieldOfView = value; }
        }

        public bool orthographic
        {
            get { return _orthographic; }
            set { _orthographic = value; }
        }

        /// <summary>
        /// Pre-5.x name for orthographic (game MemberRef: Camera.get_isOrthoGraphic()). Alias only.
        /// UNVERIFIED: whether the target version treated it as deprecated.
        /// </summary>
        public bool isOrthoGraphic
        {
            get { return _orthographic; }
            set { _orthographic = value; }
        }

        public float orthographicSize
        {
            get { return _orthographicSize; }
            set { _orthographicSize = value; }
        }

        public float nearClipPlane
        {
            get { return _nearClip; }
            set { _nearClip = value; }
        }

        public float farClipPlane
        {
            get { return _farClip; }
            set { _farClip = value; }
        }

        public float depth
        {
            get { return _depth; }
            set { _depth = value; }
        }

        public int cullingMask
        {
            get { return _cullingMask; }
            set { _cullingMask = value; }
        }

        /// <summary>
        /// Layer mask for the camera's event handling (used by GUI/event code such as NGUI's UICamera). Stored only:
        /// the shim does not route events through it. Default -1 (Everything) is UNVERIFIED.
        /// </summary>
        public int eventMask
        {
            get { return _eventMask; }
            set { _eventMask = value; }
        }

        public Color backgroundColor
        {
            get { return _backgroundColor; }
            set { _backgroundColor = value; }
        }

        public CameraClearFlags clearFlags
        {
            get { return _clearFlags; }
            set { _clearFlags = value; }
        }

        /// <summary>Normalized viewport rectangle.</summary>
        public Rect rect
        {
            get { return _rect; }
            set { _rect = value; }
        }

        /// <summary>Viewport rectangle in screen pixels.</summary>
        public Rect pixelRect
        {
            get
            {
                return new Rect(_rect.x * Screen.width, _rect.y * Screen.height,
                                _rect.width * Screen.width, _rect.height * Screen.height);
            }
            set
            {
                _rect = new Rect(value.x / Screen.width, value.y / Screen.height,
                                 value.width / Screen.width, value.height / Screen.height);
            }
        }

        // Unity 4.x exposes these as float (games' MemberRefs expect float).
        public float pixelWidth
        {
            get { return pixelRect.width; }
        }

        // Unity 4.x exposes these as float (games' MemberRefs expect float).
        public float pixelHeight
        {
            get { return pixelRect.height; }
        }

        /// <summary>Width/height of the viewport. Setting it overrides the pixel-derived aspect.</summary>
        public float aspect
        {
            get
            {
                if (_aspectOverride > 0f) return _aspectOverride;
                Rect pr = pixelRect;
                return pr.height > 0f ? pr.width / pr.height : 1f;
            }
            set { _aspectOverride = value; }
        }

        public RenderTexture targetTexture
        {
            get { return _targetTexture; }
            set { _targetTexture = value; }
        }

        public RenderingPath renderingPath
        {
            get { return _renderingPath; }
            set { _renderingPath = value; }
        }

        public DepthTextureMode depthTextureMode
        {
            get { return _depthTextureMode; }
            set { _depthTextureMode = value; }
        }

        public TransparencySortMode transparencySortMode
        {
            get { return _transparencySortMode; }
            set { _transparencySortMode = value; }
        }

        public Matrix4x4 projectionMatrix
        {
            get { return _hasProjectionOverride ? _projectionOverride : ComputeProjectionMatrix(); }
            set { _projectionOverride = value; _hasProjectionOverride = true; }
        }

        public void ResetProjectionMatrix()
        {
            _hasProjectionOverride = false;
        }

        public Matrix4x4 worldToCameraMatrix
        {
            get { return _hasWorldToCameraOverride ? _worldToCameraOverride : ComputeWorldToCameraMatrix(); }
            set { _worldToCameraOverride = value; _hasWorldToCameraOverride = true; }
        }

        public void ResetWorldToCameraMatrix()
        {
            _hasWorldToCameraOverride = false;
        }

        public void ResetAspect()
        {
            _aspectOverride = 0f;
        }

        // ---- rendering ----

        public void Render()
        {
            Camera previous = _current;
            _current = this;
            try
            {
                RenderHooks.Draw.RenderCamera(this, null, null);
            }
            finally
            {
                _current = previous;
            }
        }

        public void RenderWithShader(Shader shader, string replacementTag)
        {
            Camera previous = _current;
            _current = this;
            try
            {
                RenderHooks.Draw.RenderCamera(this, shader, replacementTag);
            }
            finally
            {
                _current = previous;
            }
        }

        // ---- coordinate conversions (Unity conventions) ----

        public Vector3 WorldToScreenPoint(Vector3 position)
        {
            return ViewportToScreenPoint(WorldToViewportPoint(position));
        }

        public Vector3 WorldToViewportPoint(Vector3 position)
        {
            Vector3 view = WorldToView(position);
            float z = view.z;
            float nx, ny;
            if (orthographic)
            {
                nx = view.x / (orthographicSize * aspect);
                ny = view.y / orthographicSize;
            }
            else
            {
                float d = TanHalfFov * (Math.Abs(z) < 1e-6f ? 1e-6f : z);
                nx = view.x / (d * aspect);
                ny = view.y / d;
            }
            return new Vector3((nx + 1f) * 0.5f, (ny + 1f) * 0.5f, z);
        }

        public Vector3 ScreenToWorldPoint(Vector3 position)
        {
            return ViewportToWorldPoint(ScreenToViewportPoint(position));
        }

        public Vector3 ScreenToViewportPoint(Vector3 position)
        {
            Rect pr = pixelRect;
            return new Vector3((position.x - pr.x) / pr.width, (position.y - pr.y) / pr.height, position.z);
        }

        public Vector3 ViewportToScreenPoint(Vector3 position)
        {
            Rect pr = pixelRect;
            return new Vector3(pr.x + position.x * pr.width, pr.y + position.y * pr.height, position.z);
        }

        public Vector3 ViewportToWorldPoint(Vector3 position)
        {
            float nx = position.x * 2f - 1f;
            float ny = position.y * 2f - 1f;
            float z = position.z;
            Vector3 view;
            if (orthographic)
            {
                view = new Vector3(nx * orthographicSize * aspect, ny * orthographicSize, z);
            }
            else
            {
                view = new Vector3(nx * z * TanHalfFov * aspect, ny * z * TanHalfFov, z);
            }
            return ViewToWorld(view);
        }

        public Ray ScreenPointToRay(Vector3 position)
        {
            return ViewportPointToRay(ScreenToViewportPoint(position));
        }

        public Ray ViewportPointToRay(Vector3 position)
        {
            if (orthographic)
            {
                Vector3 origin = ViewportToWorldPoint(new Vector3(position.x, position.y, nearClipPlane));
                Vector3 fwd, r, u;
                Basis(out r, out u, out fwd);
                return new Ray(origin, fwd);
            }
            Vector3 eye = transform.position;
            Vector3 far = ViewportToWorldPoint(new Vector3(position.x, position.y, 1f));
            return new Ray(eye, (far - eye).normalized);
        }

        // ---- internal math ----

        private float TanHalfFov
        {
            get { return (float)Math.Tan(fieldOfView * Math.PI / 360.0); }
        }

        /// <summary>Camera basis vectors in world space from the transform rotation (columns of the rotation matrix).</summary>
        private void Basis(out Vector3 right, out Vector3 up, out Vector3 forward)
        {
            Quaternion q = transform.rotation;
            float x = q.x, y = q.y, z = q.z, w = q.w;
            right = new Vector3(1f - 2f * (y * y + z * z), 2f * (x * y + z * w), 2f * (x * z - y * w));
            up = new Vector3(2f * (x * y - z * w), 1f - 2f * (x * x + z * z), 2f * (y * z + x * w));
            forward = new Vector3(2f * (x * z + y * w), 2f * (y * z - x * w), 1f - 2f * (x * x + y * y));
        }

        private Vector3 WorldToView(Vector3 world)
        {
            Vector3 right, up, fwd;
            Basis(out right, out up, out fwd);
            Vector3 d = world - transform.position;
            return new Vector3(Vector3.Dot(d, right), Vector3.Dot(d, up), Vector3.Dot(d, fwd));
        }

        private Vector3 ViewToWorld(Vector3 view)
        {
            Vector3 right, up, fwd;
            Basis(out right, out up, out fwd);
            return transform.position + right * view.x + up * view.y + fwd * view.z;
        }

        private Matrix4x4 ComputeWorldToCameraMatrix()
        {
            Vector3 right, up, fwd;
            Basis(out right, out up, out fwd);
            Vector3 p = transform.position;
            Matrix4x4 m = Matrix4x4.identity;
            m[0, 0] = right.x; m[0, 1] = right.y; m[0, 2] = right.z; m[0, 3] = -Vector3.Dot(right, p);
            m[1, 0] = up.x; m[1, 1] = up.y; m[1, 2] = up.z; m[1, 3] = -Vector3.Dot(up, p);
            m[2, 0] = fwd.x; m[2, 1] = fwd.y; m[2, 2] = fwd.z; m[2, 3] = -Vector3.Dot(fwd, p);
            m[3, 0] = 0f; m[3, 1] = 0f; m[3, 2] = 0f; m[3, 3] = 1f;
            return m;
        }

        /// <summary>Left-handed projection with depth mapped to [0,1] (D3D-style), matching the view math above.</summary>
        private Matrix4x4 ComputeProjectionMatrix()
        {
            float n = nearClipPlane, f = farClipPlane;
            Matrix4x4 m = new Matrix4x4();
            if (orthographic)
            {
                m[0, 0] = 1f / (orthographicSize * aspect);
                m[1, 1] = 1f / orthographicSize;
                m[2, 2] = 1f / (f - n);
                m[2, 3] = -n / (f - n);
                m[3, 3] = 1f;
            }
            else
            {
                float t = TanHalfFov;
                m[0, 0] = 1f / (t * aspect);
                m[1, 1] = 1f / t;
                m[2, 2] = f / (f - n);
                m[2, 3] = -n * f / (f - n);
                m[3, 2] = 1f;
            }
            return m;
        }

        /// <summary>
        /// Called when the camera is destroyed. Matches by reference: Object.Equals treats a destroyed object as
        /// null, so List.Remove would not find the camera once m_IsDestroyed is set. Idempotent.
        /// </summary>
        internal static void Unregister(Camera camera)
        {
            lock (Registry) Registry.RemoveAll(c => ReferenceEquals(c, camera));
        }

        /// <summary>Number of cameras held by the registry (live ones only; destroyed cameras are removed). For tests.</summary>
        internal static int RegistryCount
        {
            get { lock (Registry) return Registry.Count; }
        }
    }

    public partial class Light : Behaviour
    {
        public Light()
        {
            color = new Color(1f, 1f, 1f, 1f);
            intensity = 1f;
            range = 10f;
            spotAngle = 30f;
        }

        public LightType type { get; set; }

        public Color color { get; set; }

        public float intensity { get; set; }

        public float range { get; set; }

        public float spotAngle { get; set; }

        public LightShadows shadows { get; set; }
    }

    public partial class Skybox : Behaviour
    {
        public Material material { get; set; }
    }

    public class LightmapData
    {
        public Texture2D lightmapFar { get; set; }

        public Texture2D lightmapNear { get; set; }
    }

    public static partial class LightmapSettings
    {
        private static LightmapData[] _lightmaps = new LightmapData[0];

        public static LightmapData[] lightmaps
        {
            get { return _lightmaps; }
            set { _lightmaps = value ?? new LightmapData[0]; }
        }
    }

    public partial class LightProbeGroup : Component
    {
        private Vector3[] _probePositions = new Vector3[0];

        public Vector3[] probePositions
        {
            get { return _probePositions; }
            set { _probePositions = value ?? new Vector3[0]; }
        }
    }
}
