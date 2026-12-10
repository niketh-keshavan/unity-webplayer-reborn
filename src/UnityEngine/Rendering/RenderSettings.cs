// UnityEngine shim: RenderSettings (issue #181). Static scene-wide settings. The loader fills them from the
// scene's RenderSettings object (class 104). The renderer does not draw fog or ambient light yet: these values
// are stored and exposed only.
//
// Defaults: the initial values equal the RenderSettings objects the bundles serialize (fog off, colour 0.5 grey,
// density 0.01, linear range 0..300, ambient 0.2 grey, halo 0.5, flare 1, fog mode 3). Those are bundle data, not
// Unity's documented defaults, so they stay UNVERIFIED as defaults for a game with no RenderSettings object.
// The serialized FogMode value 3 is observed in three bundles; the name-to-value mapping is UNVERIFIED.

namespace UnityEngine
{
    public static partial class RenderSettings
    {
        private static bool s_fog;
        private static Color s_fogColor = new Color(0.5f, 0.5f, 0.5f, 1f);
        private static FogMode s_fogMode = FogMode.ExponentialSquared;
        private static float s_fogDensity = 0.01f;
        private static float s_fogStartDistance;
        private static float s_fogEndDistance = 300f;
        private static Color s_ambientLight = new Color(0.2f, 0.2f, 0.2f, 1f);
        private static Material s_skybox;
        private static float s_haloStrength = 0.5f;
        private static float s_flareStrength = 1f;

        /// <summary>Whether fog is enabled.</summary>
        public static bool fog
        {
            get { return s_fog; }
            set { s_fog = value; }
        }

        /// <summary>Colour of the fog.</summary>
        public static Color fogColor
        {
            get { return s_fogColor; }
            set { s_fogColor = value; }
        }

        /// <summary>Falloff of the fog.</summary>
        public static FogMode fogMode
        {
            get { return s_fogMode; }
            set { s_fogMode = value; }
        }

        /// <summary>Density used by the exponential fog modes.</summary>
        public static float fogDensity
        {
            get { return s_fogDensity; }
            set { s_fogDensity = value; }
        }

        /// <summary>Distance where linear fog starts.</summary>
        public static float fogStartDistance
        {
            get { return s_fogStartDistance; }
            set { s_fogStartDistance = value; }
        }

        /// <summary>Distance where linear fog ends.</summary>
        public static float fogEndDistance
        {
            get { return s_fogEndDistance; }
            set { s_fogEndDistance = value; }
        }

        /// <summary>Ambient light colour.</summary>
        public static Color ambientLight
        {
            get { return s_ambientLight; }
            set { s_ambientLight = value; }
        }

        /// <summary>Material used for the skybox, or null.</summary>
        public static Material skybox
        {
            get { return s_skybox; }
            set { s_skybox = value; }
        }

        /// <summary>Strength of the halo drawn around lights.</summary>
        public static float haloStrength
        {
            get { return s_haloStrength; }
            set { s_haloStrength = value; }
        }

        /// <summary>Strength of the lens flares.</summary>
        public static float flareStrength
        {
            get { return s_flareStrength; }
            set { s_flareStrength = value; }
        }
    }
}
