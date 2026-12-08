namespace Uwp.Backend.OpenAL
{
    /// <summary>
    /// Unity uses a left-handed system (+Z forward); OpenAL uses a right-handed one (-Z forward).
    /// Reflecting Z converts positions and direction vectors (forward, up, velocity) between them.
    /// </summary>
    internal static class OpenALCoordinates
    {
        public static System.Numerics.Vector3 ToOpenAL(UnityEngine.Vector3 v)
        {
            return new System.Numerics.Vector3(v.x, v.y, -v.z);
        }
    }
}
