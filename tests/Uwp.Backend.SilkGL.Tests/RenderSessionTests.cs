using System;
using Uwp.Backend.SilkGL.Window;
using UnityEngine;
using Xunit;

namespace Uwp.Backend.SilkGL.Tests
{
    /// <summary>
    /// Covers the window host's per-run GL object creation. Swaps the static GlBackendFactory seams, so the tests
    /// restore the defaults in finally and must not run in parallel with other GlBackendFactory users.
    /// </summary>
    public class RenderSessionTests
    {
        private sealed class DisposeTrackingCache : IGlTextureCache
        {
            public int Disposals { get; private set; }

            public uint White => 0;

            public uint Get(Texture? texture) => 0;

            public void Invalidate(Texture texture)
            {
            }

            public void Dispose() => Disposals++;
        }

        [Fact]
        public void RenderSession_DisposesTextureCache_WhenFrameRendererFactoryThrows()
        {
            var cache = new DisposeTrackingCache();
            Func<Silk.NET.OpenGL.GL, IGlTextureCache> previousTextures = GlBackendFactory.TextureCache;
            Func<Silk.NET.OpenGL.GL, Uwp.Runtime.Player.PlayerLoop, IGlFrameRenderer> previousRenderer = GlBackendFactory.FrameRenderer;
            try
            {
                GlBackendFactory.TextureCache = _ => cache;
                GlBackendFactory.FrameRenderer = (_, _) => throw new InvalidOperationException("factory boom");

                var ex = Assert.Throws<InvalidOperationException>(
                    () => new GlWindowHost.RenderSession(null!, 1, 1, null!));

                Assert.Equal("factory boom", ex.Message);
                Assert.Equal(1, cache.Disposals);
            }
            finally
            {
                GlBackendFactory.TextureCache = previousTextures;
                GlBackendFactory.FrameRenderer = previousRenderer;
            }
        }
    }
}
