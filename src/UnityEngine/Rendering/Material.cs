// UnityEngine shim: Shader registry and Material property store.
// Property values are kept in managed dictionaries. Shader.Find returns a registered shader or,
// when none is registered, a placeholder (so games keep running headless) that is cached by name.

using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public partial class Shader : Object
    {
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, Shader> Registry = new Dictionary<string, Shader>(StringComparer.Ordinal);
        private static readonly Dictionary<string, object> GlobalValues = new Dictionary<string, object>(StringComparer.Ordinal);
        private static readonly HashSet<string> GlobalKeywords = new HashSet<string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, int> PropertyIds = new Dictionary<string, int>(StringComparer.Ordinal);
        private static readonly Dictionary<int, string> PropertyNames = new Dictionary<int, string>();
        private static int _nextPropertyId = 1;
        private static int _globalMaximumLOD = int.MaxValue;

        private readonly string _name;
        private readonly List<string> _properties = new List<string>();

        public Shader()
        {
        }

        internal Shader(string name, params string[] properties)
        {
            _name = name;
            m_Name = name; // Object.name, so Material.shader.name reports the resolved shader.
            if (properties != null) _properties.AddRange(properties);
        }

        public string shaderName
        {
            get { return _name ?? name ?? string.Empty; }
        }

        public bool isSupported
        {
            get { return true; }
        }

        public int maximumLOD { get; set; }

        public static int globalMaximumLOD
        {
            get { lock (Gate) return _globalMaximumLOD; }
            set { lock (Gate) _globalMaximumLOD = value; }
        }

        internal IList<string> DeclaredProperties
        {
            get { return _properties; }
        }

        /// <summary>Look up a shader by name in the internal registry; unknown names yield a cached placeholder.</summary>
        public static Shader Find(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            lock (Gate)
            {
                Shader shader;
                if (!Registry.TryGetValue(name, out shader))
                {
                    shader = new Shader(name);
                    Registry[name] = shader;
                }
                return shader;
            }
        }

        /// <summary>Runtime hook: register (or replace) a shader with its declared property names.</summary>
        internal static Shader Register(string name, params string[] properties)
        {
            lock (Gate)
            {
                Shader shader = new Shader(name, properties);
                Registry[name] = shader;
                return shader;
            }
        }

        internal static bool IsRegistered(string name)
        {
            lock (Gate) return Registry.ContainsKey(name);
        }

        /// <summary>
        /// Stable process-wide name-to-id map used by materials and property blocks. The ids are not the engine's
        /// FNV hashes; only the contract matters here: the same name always yields the same non-zero id and
        /// distinct names yield distinct ids for the life of the process.
        /// </summary>
        public static int PropertyToID(string name)
        {
            if (name == null) return 0;
            lock (Gate)
            {
                int id;
                if (PropertyIds.TryGetValue(name, out id)) return id;
                id = _nextPropertyId++;
                PropertyIds[name] = id;
                PropertyNames[id] = name;
                return id;
            }
        }

        internal static bool TryGetPropertyName(int id, out string name)
        {
            lock (Gate) return PropertyNames.TryGetValue(id, out name);
        }

        public static void EnableKeyword(string keyword)
        {
            lock (Gate) GlobalKeywords.Add(keyword);
        }

        public static void DisableKeyword(string keyword)
        {
            lock (Gate) GlobalKeywords.Remove(keyword);
        }

        public static bool IsKeywordEnabled(string keyword)
        {
            lock (Gate) return GlobalKeywords.Contains(keyword);
        }

        public static void SetGlobalFloat(string name, float value) { SetGlobal(name, value); }
        public static void SetGlobalInt(string name, int value) { SetGlobal(name, value); }
        public static void SetGlobalColor(string name, Color value) { SetGlobal(name, value); }
        public static void SetGlobalVector(string name, Vector4 value) { SetGlobal(name, value); }
        public static void SetGlobalMatrix(string name, Matrix4x4 value) { SetGlobal(name, value); }
        public static void SetGlobalTexture(string name, Texture value) { SetGlobal(name, value); }

        public static float GetGlobalFloat(string name)
        {
            object v = GetGlobal(name);
            return v is float ? (float)v : 0f;
        }

        public static Vector4 GetGlobalVector(string name)
        {
            object v = GetGlobal(name);
            return v is Vector4 ? (Vector4)v : new Vector4(0f, 0f, 0f, 0f);
        }

        public static Color GetGlobalColor(string name)
        {
            object v = GetGlobal(name);
            return v is Color ? (Color)v : new Color(0f, 0f, 0f, 0f);
        }

        public static Texture GetGlobalTexture(string name)
        {
            return GetGlobal(name) as Texture;
        }

        internal static object GetGlobal(string name)
        {
            lock (Gate)
            {
                object v;
                return GlobalValues.TryGetValue(name, out v) ? v : null;
            }
        }

        private static void SetGlobal(string name, object value)
        {
            lock (Gate) GlobalValues[name] = value;
        }
    }

    public partial class Material : Object
    {
        private Shader _shader;
        private readonly Dictionary<string, object> _values = new Dictionary<string, object>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _tags = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly HashSet<string> _keywords = new HashSet<string>(StringComparer.Ordinal);

        public Material(Shader shader)
        {
            _shader = shader;
            renderQueue = 2000;
        }

        public Material(Material source)
        {
            if (source == null) throw new ArgumentNullException("source");
            _shader = source._shader;
            renderQueue = source.renderQueue;
            foreach (var kv in source._values) _values[kv.Key] = kv.Value;
            foreach (var kv in source._tags) _tags[kv.Key] = kv.Value;
            foreach (var k in source._keywords) _keywords.Add(k);
        }

        /// <summary>Material built from shader source text. The shader is a placeholder named after the source's first line.</summary>
        public Material(string contents)
        {
            string firstLine = contents == null ? string.Empty : contents.Split('\n')[0].Trim();
            _shader = new Shader(firstLine.Length == 0 ? "Inline" : firstLine);
            renderQueue = 2000;
        }

        public Shader shader
        {
            get { return _shader; }
            set { _shader = value; }
        }

        public int renderQueue { get; set; }

        /// <summary>
        /// Copies the property values, shader keywords and render queue of source into this material. The shader is
        /// left unchanged. Tags are not copied (the docs list values, keywords, render queue and GI flags).
        /// </summary>
        public void CopyPropertiesFromMaterial(Material source)
        {
            if (source == null) throw new ArgumentNullException("source");
            foreach (var kv in source._values) _values[kv.Key] = kv.Value;
            foreach (var k in source._keywords) _keywords.Add(k);
            renderQueue = source.renderQueue;
        }

        public int passCount
        {
            get { return 1; }
        }

        public Color color
        {
            get { return GetColorOr("_Color", new Color(1f, 1f, 1f, 1f)); }
            set { SetColor("_Color", value); }
        }

        public Texture mainTexture
        {
            get { return GetTexture("_MainTex"); }
            set { SetTexture("_MainTex", value); }
        }

        public Vector2 mainTextureOffset
        {
            get { return GetTextureOffset("_MainTex"); }
            set { SetTextureOffset("_MainTex", value); }
        }

        public Vector2 mainTextureScale
        {
            get { return GetTextureScale("_MainTex"); }
            set { SetTextureScale("_MainTex", value); }
        }

        public bool HasProperty(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (_values.ContainsKey(name)) return true;
            if (_shader != null)
            {
                foreach (string p in _shader.DeclaredProperties)
                    if (p == name) return true;
            }
            return false;
        }

        public bool HasProperty(int nameID)
        {
            string name;
            return Shader.TryGetPropertyName(nameID, out name) && HasProperty(name);
        }

        public bool SetPass(int pass)
        {
            return RenderHooks.Draw.SetPass(this, pass);
        }

        public Color GetColor(string name)
        {
            return GetColorOr(name, new Color(0f, 0f, 0f, 0f));
        }

        public Color GetColor(int nameID)
        {
            string name;
            return Shader.TryGetPropertyName(nameID, out name) ? GetColor(name) : new Color(0f, 0f, 0f, 0f);
        }

        public void SetColor(string name, Color value)
        {
            _values[name] = value;
        }

        public void SetColor(int nameID, Color value)
        {
            string name;
            if (Shader.TryGetPropertyName(nameID, out name)) _values[name] = value;
        }

        public float GetFloat(string name)
        {
            object v;
            return _values.TryGetValue(name, out v) && v is float ? (float)v : 0f;
        }

        public void SetFloat(string name, float value)
        {
            _values[name] = value;
        }

        public void SetFloat(int nameID, float value)
        {
            string name;
            if (Shader.TryGetPropertyName(nameID, out name)) _values[name] = value;
        }

        public int GetInt(string name)
        {
            return (int)GetFloat(name);
        }

        public void SetInt(string name, int value)
        {
            _values[name] = (float)value;
        }

        public Vector4 GetVector(string name)
        {
            object v;
            return _values.TryGetValue(name, out v) && v is Vector4 ? (Vector4)v : new Vector4(0f, 0f, 0f, 0f);
        }

        public void SetVector(string name, Vector4 value)
        {
            _values[name] = value;
        }

        public void SetVector(int nameID, Vector4 value)
        {
            string name;
            if (Shader.TryGetPropertyName(nameID, out name)) _values[name] = value;
        }

        public Matrix4x4 GetMatrix(string name)
        {
            object v;
            return _values.TryGetValue(name, out v) && v is Matrix4x4 ? (Matrix4x4)v : Matrix4x4.identity;
        }

        public void SetMatrix(string name, Matrix4x4 value)
        {
            _values[name] = value;
        }

        public Texture GetTexture(string name)
        {
            object v;
            return _values.TryGetValue(name, out v) ? v as Texture : null;
        }

        public void SetTexture(string name, Texture value)
        {
            _values[name] = value;
        }

        /// <summary>Texture offset/scale are stored Unity-style in "name_ST" = (scale.x, scale.y, offset.x, offset.y).</summary>
        public Vector2 GetTextureOffset(string name)
        {
            Vector4 st = GetVector(name + "_ST");
            return new Vector2(st.z, st.w);
        }

        public void SetTextureOffset(string name, Vector2 value)
        {
            Vector2 scale = GetTextureScale(name);
            SetVector(name + "_ST", new Vector4(scale.x, scale.y, value.x, value.y));
        }

        public Vector2 GetTextureScale(string name)
        {
            Vector4 st = GetVector(name + "_ST");
            if (st.x == 0f && st.y == 0f && st.z == 0f && st.w == 0f) return new Vector2(1f, 1f);
            return new Vector2(st.x, st.y);
        }

        public void SetTextureScale(string name, Vector2 value)
        {
            Vector4 st = GetVector(name + "_ST");
            SetVector(name + "_ST", new Vector4(value.x, value.y, st.z, st.w));
        }

        public string GetTag(string tag, bool searchFallbacks)
        {
            string v;
            return _tags.TryGetValue(tag, out v) ? v : string.Empty;
        }

        public void SetOverrideTag(string tag, string value)
        {
            _tags[tag] = value;
        }

        public void EnableKeyword(string keyword)
        {
            _keywords.Add(keyword);
        }

        public void DisableKeyword(string keyword)
        {
            _keywords.Remove(keyword);
        }

        public bool IsKeywordEnabled(string keyword)
        {
            return _keywords.Contains(keyword);
        }

        /// <summary>
        /// Non-null snapshot of the enabled keywords (sorted for stable output). The setter replaces the set;
        /// EnableKeyword/DisableKeyword/IsKeywordEnabled all read and write the same set.
        /// </summary>
        public string[] shaderKeywords
        {
            get
            {
                var keywords = new List<string>(_keywords);
                keywords.Sort(StringComparer.Ordinal);
                return keywords.ToArray();
            }
            set
            {
                _keywords.Clear();
                if (value == null) return;
                foreach (string keyword in value)
                    if (keyword != null) _keywords.Add(keyword);
            }
        }

        private Color GetColorOr(string name, Color fallback)
        {
            object v;
            return _values.TryGetValue(name, out v) && v is Color ? (Color)v : fallback;
        }
    }
}
