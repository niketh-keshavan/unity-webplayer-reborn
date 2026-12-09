// Bounded LRU cache of baked atlases per (bold, pixel size). Shim Font objects carry no font
// data, so every Font maps to the bundled Liberation Sans faces. Italic styles use the regular face.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Uwp.Backend.SilkGL.Gui
{
    internal sealed class FontAtlasCache
    {
        /// <summary>Size used when a text style leaves fontSize at 0 (matches the shim's measurement default).</summary>
        public const int DefaultPixelSize = 12;
        public const int MaxPixelSize = 128;
        public const int DefaultCapacity = 16;

        private readonly byte[] _regular;
        private readonly byte[] _bold;
        private readonly int _maxEntries;
        private readonly Action<(bool Bold, int Size)>? _onEvict;
        private readonly Dictionary<(bool Bold, int Size), (FontAtlas Atlas, LinkedListNode<(bool Bold, int Size)> Node)> _atlases =
            new Dictionary<(bool, int), (FontAtlas, LinkedListNode<(bool, int)>)>();
        private readonly LinkedList<(bool Bold, int Size)> _lru = new LinkedList<(bool, int)>();

        public FontAtlasCache(byte[] regularTtf, byte[] boldTtf, int maxEntries = DefaultCapacity,
                              Action<(bool Bold, int Size)>? onEvict = null)
        {
            _regular = regularTtf ?? throw new ArgumentNullException(nameof(regularTtf));
            _bold = boldTtf ?? throw new ArgumentNullException(nameof(boldTtf));
            if (maxEntries < 1) throw new ArgumentOutOfRangeException(nameof(maxEntries));
            _maxEntries = maxEntries;
            _onEvict = onEvict;
        }

        /// <summary>
        /// Raised after an atlas leaves the cache. Several GL consumers (the 2D GUI pass and the 3D TextMesh pass) can
        /// share one cache and each release its own texture for the evicted key.
        /// </summary>
        public event Action<(bool Bold, int Size)>? Evicted;

        public int Count => _atlases.Count;
        public int Capacity => _maxEntries;

        public static bool IsBold(FontStyle style) => style == FontStyle.Bold || style == FontStyle.BoldAndItalic;

        public static int NormalizeSize(int fontSize)
        {
            if (fontSize <= 0) return DefaultPixelSize;
            return Math.Min(fontSize, MaxPixelSize);
        }

        public FontAtlas Get(FontStyle style, int fontSize) => Get(IsBold(style), NormalizeSize(fontSize));

        public FontAtlas Get(bool bold, int pixelSize)
        {
            int size = NormalizeSize(pixelSize);
            var key = (bold, size);
            if (_atlases.TryGetValue(key, out var cached))
            {
                _lru.Remove(cached.Node);
                _lru.AddFirst(cached.Node);
                return cached.Atlas;
            }

            while (_atlases.Count >= _maxEntries && _lru.Last != null)
            {
                var evictedKey = _lru.Last.Value;
                _lru.RemoveLast();
                _atlases.Remove(evictedKey);
                _onEvict?.Invoke(evictedKey);
                Evicted?.Invoke(evictedKey);
            }

            FontAtlas atlas = FontAtlas.Create(bold ? _bold : _regular, size, bold);
            var node = _lru.AddFirst(key);
            _atlases.Add(key, (atlas, node));
            return atlas;
        }
    }
}
