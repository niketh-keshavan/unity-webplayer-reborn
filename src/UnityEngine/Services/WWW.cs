// UnityEngine shim: WWW (documented Unity API semantics), SANDBOXED.
// Network access is disabled by default: every request resolves through IWwwHandler, and the
// default handler (DisabledWwwHandler) completes with error "network disabled".
// Runtime hook (internal): WWW.Handler (IWwwHandler) - set by Uwp.Runtime to perform real requests
//   if and when the host policy allows it.
// Blocking semantics: text/bytes/error/responseHeaders/size wait for completion, like Unity's WWW.
// texture/textureNonReadable/audioClip/movie are stubs (return null) until the texture/audio areas exist.
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;

namespace UnityEngine
{
    internal sealed class WwwRequest
    {
        public string Url;
        public string Method;                       // "GET" or "POST"
        public byte[] Body;                         // null for GET
        public Dictionary<string, string> Headers;  // never null
    }

    internal sealed class WwwResponse
    {
        public byte[] Bytes;                        // may be null on error
        public string Error;                        // null on success
        public Dictionary<string, string> Headers;  // never null
    }

    internal interface IWwwHandler
    {
        Task<WwwResponse> SendAsync(WwwRequest request);
    }

    internal sealed class DisabledWwwHandler : IWwwHandler
    {
        public Task<WwwResponse> SendAsync(WwwRequest request)
        {
            return Task.FromResult(new WwwResponse
            {
                Bytes = null,
                Error = "network disabled",
                Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            });
        }
    }

    public partial class WWW : IDisposable
    {
        internal static IWwwHandler Handler = new DisabledWwwHandler();

        private readonly string _url;
        private readonly Task<WwwResponse> _task;
        private ThreadPriority _threadPriority = ThreadPriority.Normal;

        public WWW(string url)
        {
            _url = url ?? string.Empty;
            _task = Start(new WwwRequest
            {
                Url = _url,
                Method = "GET",
                Body = null,
                Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            });
        }

        public WWW(string url, byte[] postData)
        {
            _url = url ?? string.Empty;
            _task = Start(new WwwRequest
            {
                Url = _url,
                Method = postData != null ? "POST" : "GET",
                Body = postData,
                Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            });
        }

        public WWW(string url, byte[] postData, Dictionary<string, string> headers)
        {
            _url = url ?? string.Empty;
            Dictionary<string, string> h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (headers != null) foreach (var kv in headers) h[kv.Key] = kv.Value;
            _task = Start(new WwwRequest
            {
                Url = _url,
                Method = postData != null ? "POST" : "GET",
                Body = postData,
                Headers = h
            });
        }

        public WWW(string url, WWWForm form)
        {
            _url = url ?? string.Empty;
            Dictionary<string, string> h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            byte[] body = null;
            if (form != null)
            {
                body = form.data;
                foreach (var kv in form.headers) h[kv.Key] = kv.Value;
            }
            _task = Start(new WwwRequest
            {
                Url = _url,
                Method = form != null ? "POST" : "GET",
                Body = body,
                Headers = h
            });
        }

        private static Task<WwwResponse> Start(WwwRequest request)
        {
            IWwwHandler handler = Handler ?? new DisabledWwwHandler();
            try
            {
                return handler.SendAsync(request) ?? Task.FromResult(ErrorResponse("handler returned no task"));
            }
            catch (Exception ex)
            {
                return Task.FromResult(ErrorResponse(ex.Message));
            }
        }

        private static WwwResponse ErrorResponse(string message)
        {
            return new WwwResponse
            {
                Bytes = null,
                Error = message,
                Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            };
        }

        private WwwResponse Result
        {
            get
            {
                WwwResponse r;
                try { r = _task.GetAwaiter().GetResult(); }
                catch (Exception ex) { r = ErrorResponse(ex.Message); }
                return r ?? ErrorResponse("no response");
            }
        }

        public string url { get { return _url; } }

        public bool isDone { get { return _task.IsCompleted; } }

        public float progress { get { return _task.IsCompleted ? 1f : 0f; } }

        public float uploadProgress { get { return _task.IsCompleted ? 1f : 0f; } }

        public float downloadProgress { get { return _task.IsCompleted ? 1f : 0f; } }

        public string error
        {
            get { return Result.Error; }
        }

        public byte[] bytes
        {
            get
            {
                WwwResponse r = Result;
                return r.Bytes ?? new byte[0];
            }
        }

        public string text
        {
            get
            {
                byte[] b = bytes;
                return b.Length == 0 ? string.Empty : Encoding.UTF8.GetString(b);
            }
        }

        public int size { get { return bytes.Length; } }

        public Dictionary<string, string> responseHeaders
        {
            get { return new Dictionary<string, string>(Result.Headers, StringComparer.OrdinalIgnoreCase); }
        }

        public ThreadPriority threadPriority
        {
            get { return _threadPriority; }
            set { _threadPriority = value; }
        }

        // Stubs: decoding textures and audio is provided by the texture/audio areas.
        public Texture2D texture { get { return null; } }
        public Texture2D textureNonReadable { get { return null; } }
        public AudioClip audioClip { get { return null; } }
        public MovieTexture movie { get { return null; } }

        public void Dispose()
        {
        }

        public static string EscapeURL(string s)
        {
            return EscapeURL(s, Encoding.UTF8);
        }

        public static string EscapeURL(string s, Encoding e)
        {
            if (s == null) return null;
            return WWWForm.PercentEncode(s, e ?? Encoding.UTF8);
        }

        public static string UnEscapeURL(string s)
        {
            return UnEscapeURL(s, Encoding.UTF8);
        }

        public static string UnEscapeURL(string s, Encoding e)
        {
            if (s == null) return null;
            return Uri.UnescapeDataString(s);
        }

        /// <summary>No asset cache exists in the shim; behaves like new WWW(url).</summary>
        public static WWW LoadFromCacheOrDownload(string url, int version)
        {
            return new WWW(url);
        }

        public static WWW LoadFromCacheOrDownload(string url, int version, uint crc)
        {
            return new WWW(url);
        }
    }
}
