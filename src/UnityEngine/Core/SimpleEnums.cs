// UnityEngine shim: small enums the games bind (issue #181).
// Member names follow the ScriptReference pages. Numeric values: the games' IL compiles enum members to
// integer constants, so a value is "observed" when the bundles compare or pass that constant next to the
// member (scanned from the extracted game DLLs, see the PR notes). Every other value is the documented order
// starting at 0 and is UNVERIFIED.
namespace UnityEngine
{
    /// <summary>Device orientation reported by Input.deviceOrientation.</summary>
    public enum DeviceOrientation
    {
        Unknown = 0,
        // Observed: the bundles compare Input.deviceOrientation against 1..6. Name-to-value mapping UNVERIFIED.
        Portrait = 1,
        PortraitUpsideDown = 2,
        LandscapeLeft = 3,
        LandscapeRight = 4,
        FaceUp = 5,
        FaceDown = 6,
    }

    /// <summary>Fog falloff used by RenderSettings.fogMode.</summary>
    public enum FogMode
    {
        // Observed: the bundles pass 1 to RenderSettings.fogMode. Name-to-value mapping UNVERIFIED.
        Linear = 1,
        Exponential = 2,
        ExponentialSquared = 3,
    }

    /// <summary>Verbosity of the networking log (UNVERIFIED numbering).</summary>
    public enum NetworkLogLevel
    {
        Off = 0,
        Informational = 1,
        Full = 2,
    }

    /// <summary>Target set of a networked RPC call (UNVERIFIED numbering).</summary>
    public enum RPCMode
    {
        Server = 0,
        Others = 1,
        All = 2,
        OthersBuffered = 3,
        AllBuffered = 4,
    }

    /// <summary>Skinned mesh bone quality (UNVERIFIED numbering).</summary>
    public enum SkinQuality
    {
        Auto = 0,
        Bone1 = 1,
        Bone2 = 2,
        Bone4 = 4,
    }

    /// <summary>
    /// Language reported by Application.systemLanguage. Values follow the public ScriptReference field pages.
    /// The bundles compare Application.systemLanguage against 30 at two sites; no member name is confirmed for that value.
    /// </summary>
    public enum SystemLanguage
    {
        Afrikaans = 0,
        Arabic = 1,
        Basque = 2,
        Belarusian = 3,
        Bulgarian = 4,
        Catalan = 5,
        Chinese = 6,
        Czech = 7,
        Danish = 8,
        Dutch = 9,
        English = 10,
        Estonian = 11,
        Faroese = 12,
        Finnish = 13,
        French = 14,
        German = 15,
        Greek = 16,
        Hebrew = 17,
        Hungarian = 18,
        Icelandic = 19,
        Indonesian = 20,
        Italian = 21,
        Japanese = 22,
        Korean = 23,
        Latvian = 24,
        Lithuanian = 25,
        Norwegian = 26,
        Polish = 27,
        Portuguese = 28,
        Romanian = 29,
        Russian = 30,
        SerboCroatian = 31,
        Slovak = 32,
        Slovenian = 33,
        Spanish = 34,
        Swedish = 35,
        Thai = 36,
        Turkish = 37,
        Ukrainian = 38,
        Vietnamese = 39,
        ChineseSimplified = 40,
        ChineseTraditional = 41,
        Hindi = 42,
        Unknown = 43,
    }

    /// <summary>Speaker layout used by AudioSettings.speakerMode (UNVERIFIED numbering).</summary>
    public enum AudioSpeakerMode
    {
        Raw = 0,
        Mono = 1,
        Stereo = 2,
        Quad = 3,
        Surround = 4,
        Mode5point1 = 5,
        Mode7point1 = 6,
        Prologic = 7,
    }

    /// <summary>
    /// Keyboard focus type passed to GUIUtility.GetControlID. The public ScriptReference documents Keyboard=1 and Passive=2;
    /// Native is not listed there and remains UNVERIFIED. The bundles' argument 2 is therefore Passive.
    /// </summary>
    public enum FocusType
    {
        Native = 0, // UNVERIFIED: reserved non-colliding value; not listed in the ScriptReference.
        Keyboard = 1,
        Passive = 2,
    }
}
