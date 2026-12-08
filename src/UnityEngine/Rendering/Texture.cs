// Clean-room UnityEngine shim: textures. Pixel data lives in managed memory (Color per texel,
// row 0 = bottom, as in Unity). No GPU upload happens in M2; Apply() notifies the render backend.

using System;

namespace UnityEngine
{
    public partial class Texture : Object
    {
        private int _width;
        private int _height;

        public Texture()
        {
            filterMode = FilterMode.Bilinear;
            wrapMode = TextureWrapMode.Repeat;
            anisoLevel = 1;
        }

        public int width
        {
            get { return _width; }
            protected set { _width = value; }
        }

        public int height
        {
            get { return _height; }
            protected set { _height = value; }
        }

        public Vector2 texelSize
        {
            get
            {
                return new Vector2(_width > 0 ? 1f / _width : 0f, _height > 0 ? 1f / _height : 0f);
            }
        }

        public FilterMode filterMode { get; set; }

        public TextureWrapMode wrapMode { get; set; }

        public int anisoLevel { get; set; }
    }

    public partial class Texture2D : Texture
    {
        private Color[] _pixels;
        private TextureFormat _format;

        // Top-mip bytes exactly as stored in the bundle, set only for block-compressed (DXT) textures so the
        // renderer can upload them directly. RawFormat is the Unity TextureFormat id (10 = DXT1, 12 = DXT5).
        internal byte[] RawData;
        internal int RawFormat;

        public Texture2D(int width, int height)
            : this(width, height, TextureFormat.RGBA32, true)
        {
        }

        public Texture2D(int width, int height, TextureFormat format, bool mipChain)
        {
            if (width <= 0 || height <= 0)
                throw new ArgumentException("Texture2D size must be positive.");
            this.width = width;
            this.height = height;
            _format = format;
            _pixels = new Color[width * height];
        }

        public TextureFormat format
        {
            get { return _format; }
        }

        public Color GetPixel(int x, int y)
        {
            return _pixels[Index(x, y)];
        }

        public Color GetPixelBilinear(float u, float v)
        {
            float fx = Clamp01(u) * (width - 1);
            float fy = Clamp01(v) * (height - 1);
            int x0 = (int)fx, y0 = (int)fy;
            int x1 = Math.Min(x0 + 1, width - 1), y1 = Math.Min(y0 + 1, height - 1);
            float tx = fx - x0, ty = fy - y0;
            Color c00 = _pixels[y0 * width + x0], c10 = _pixels[y0 * width + x1];
            Color c01 = _pixels[y1 * width + x0], c11 = _pixels[y1 * width + x1];
            Color bottom = Color.LerpUnclamped(c00, c10, tx);
            Color top = Color.LerpUnclamped(c01, c11, tx);
            return Color.LerpUnclamped(bottom, top, ty);
        }

        public Color[] GetPixels()
        {
            Color[] copy = new Color[_pixels.Length];
            Array.Copy(_pixels, copy, _pixels.Length);
            return copy;
        }

        public Color[] GetPixels(int x, int y, int blockWidth, int blockHeight)
        {
            Color[] block = new Color[blockWidth * blockHeight];
            for (int j = 0; j < blockHeight; j++)
                for (int i = 0; i < blockWidth; i++)
                    block[j * blockWidth + i] = _pixels[Index(x + i, y + j)];
            return block;
        }

        public void SetPixel(int x, int y, Color color)
        {
            _pixels[Index(x, y)] = color;
        }

        public void SetPixels(Color[] colors)
        {
            if (colors == null) throw new ArgumentNullException("colors");
            if (colors.Length != _pixels.Length)
                throw new ArgumentException("Color array length must equal width * height.");
            Array.Copy(colors, _pixels, colors.Length);
        }

        public void SetPixels(int x, int y, int blockWidth, int blockHeight, Color[] colors)
        {
            if (colors == null) throw new ArgumentNullException("colors");
            if (colors.Length < blockWidth * blockHeight)
                throw new ArgumentException("Color array too short for block.");
            for (int j = 0; j < blockHeight; j++)
                for (int i = 0; i < blockWidth; i++)
                    _pixels[Index(x + i, y + j)] = colors[j * blockWidth + i];
        }

        public void Apply()
        {
            Apply(true, false);
        }

        public void Apply(bool updateMipmaps)
        {
            Apply(updateMipmaps, false);
        }

        public void Apply(bool updateMipmaps, bool makeNoLongerReadable)
        {
            RawData = null;
            RawFormat = 0;
            RenderHooks.NotifyTextureChanged(this);
        }

        public void ReadPixels(Rect source, int destX, int destY)
        {
            RenderHooks.Draw.ReadPixels(this, source, destX, destY);
        }

        /// <summary>Decode PNG data into this texture (resizes it to the image). JPEG/other formats return false.</summary>
        public bool LoadImage(byte[] data)
        {
            int w, h;
            Color[] rows;
            if (!PngDecoder.TryDecode(data, out w, out h, out rows)) return false;
            // PNG rows run top-to-bottom; Unity pixel row 0 is the bottom row.
            Color[] flipped = new Color[w * h];
            for (int y = 0; y < h; y++)
                Array.Copy(rows, y * w, flipped, (h - 1 - y) * w, w);
            width = w;
            height = h;
            _pixels = flipped;
            RawData = null;
            RawFormat = 0;
            RenderHooks.NotifyTextureChanged(this);
            return true;
        }

        internal void CopyRegionFromBackend(int x, int y, int blockWidth, int blockHeight, Color[] colors)
        {
            SetPixels(x, y, blockWidth, blockHeight, colors);
        }

        private int Index(int x, int y)
        {
            if (x < 0 || y < 0 || x >= width || y >= height)
                throw new ArgumentOutOfRangeException("x/y", "Pixel coordinate outside texture.");
            return y * width + x;
        }

        private static float Clamp01(float v)
        {
            return v < 0f ? 0f : (v > 1f ? 1f : v);
        }
    }

    public partial class Cubemap : Texture
    {
        public Cubemap(int size, TextureFormat format, bool mipChain)
        {
            if (size <= 0) throw new ArgumentException("Cubemap size must be positive.");
            width = size;
            height = size;
            format_ = format;
        }

        private TextureFormat format_;

        public TextureFormat format
        {
            get { return format_; }
        }
    }

    public partial class RenderTexture : Texture
    {
        private static RenderTexture _active;

        private int _depth;
        private RenderTextureFormat _format;
        private bool _created;

        public RenderTexture(int width, int height, int depth)
            : this(width, height, depth, RenderTextureFormat.ARGB32)
        {
        }

        public RenderTexture(int width, int height, int depth, RenderTextureFormat format)
        {
            if (width <= 0 || height <= 0)
                throw new ArgumentException("RenderTexture size must be positive.");
            this.width = width;
            this.height = height;
            _depth = depth;
            _format = format;
            _created = true;
        }

        public static RenderTexture active
        {
            get { return _active; }
            set { _active = value; }
        }

        public int depth
        {
            get { return _depth; }
            set { _depth = value; }
        }

        public RenderTextureFormat format
        {
            get { return _format; }
        }

        public bool isPowerOfTwo { get; set; }

        public bool IsCreated()
        {
            return _created;
        }

        public bool Create()
        {
            _created = true;
            RenderHooks.NotifyTextureChanged(this);
            return true;
        }

        public void Release()
        {
            _created = false;
        }

        public void DiscardContents()
        {
        }

        public void SetGlobalShaderProperty(string propertyName)
        {
            Shader.SetGlobalTexture(propertyName, this);
        }

        public static RenderTexture GetTemporary(int width, int height, int depth)
        {
            return GetTemporary(width, height, depth, RenderTextureFormat.ARGB32);
        }

        public static RenderTexture GetTemporary(int width, int height)
        {
            return GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
        }

        public static RenderTexture GetTemporary(int width, int height, int depth, RenderTextureFormat format)
        {
            return new RenderTexture(width, height, depth, format);
        }

        public static void ReleaseTemporary(RenderTexture temp)
        {
            if (temp != null) temp.Release();
        }
    }

    public partial class MovieTexture : Texture
    {
        public MovieTexture()
        {
        }

        public bool isPlaying { get; private set; }

        public bool isReadyToPlay
        {
            get { return false; }
        }

        public bool loop { get; set; }

        public float duration
        {
            get { return 0f; }
        }

        public AudioClip audioClip
        {
            get { return null; }
        }

        public void Play()
        {
            isPlaying = true;
        }

        public void Pause()
        {
            isPlaying = false;
        }

        public void Stop()
        {
            isPlaying = false;
        }
    }
}
