namespace UnityEngine
{
    // These components retain their serialized values for scripts. They have no draw pass yet.
    public sealed partial class Projector : Behaviour
    {
        public float nearClipPlane { get; set; } = 0.1f;
        public float farClipPlane { get; set; } = 100f;
        public float fieldOfView { get; set; } = 60f;
        public float aspectRatio { get; set; } = 1f;
        public bool orthographic { get; set; }
        public float orthographicSize { get; set; } = 5f;
        public Material material { get; set; }
        public int ignoreLayers { get; set; }
        public bool isOrthoGraphic { get => orthographic; set => orthographic = value; }
        public float orthoGraphicSize { get => orthographicSize; set => orthographicSize = value; }
    }

    public sealed partial class LensFlare
    {
        public Flare flare { get; set; }
        public Color color { get; set; } = Color.white;
        public float brightness { get; set; } = 1f;
        public float fadeSpeed { get; set; }
        public int ignoreLayers { get; set; }
        public bool directional { get; set; }
    }

    public sealed class Halo : Behaviour
    {
        public Color color { get; set; } = Color.white;
        public float size { get; set; } = 1f;
    }
}
