// UnityEngine shim: Application (documented Unity API semantics, web-player subset).
// Runtime hooks (internal):
//   Application.Host (IApplicationHost)  - ExternalCall / ExternalEval / OpenURL / Quit.
//                                          Default: ExternalCall/ExternalEval are recorded no-ops, OpenURL is refused.
//   Application.Levels (ILevelLoader)    - level loading; default has zero levels and refuses loads.
//   Application.Configure(...)           - sets absoluteURL, srcValue, dataPath, unityVersion, platform.
//   Application.SetPlaying(bool)         - runtime marks the player running/stopped.
//   Application.SetLoadedLevel(...)     - runtime reports level change (via Levels or direct).
//   Application.DispatchLog(...)         - called by Debug to fan out to RegisterLogCallback handlers.
//   Application.SetStreamedBytes(int)    - runtime reports download progress.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace UnityEngine
{
    /// <summary>Documented Unity values (2.x-5.x): the host connection state reported by Application.</summary>
    public enum NetworkReachability
    {
        NotReachable = 0,
        ReachableViaCarrierDataNetwork = 1,
        ReachableViaLocalAreaNetwork = 2
    }

    internal interface IApplicationHost
    {
        void ExternalCall(string functionName, object[] args);
        void ExternalEval(string script);
        bool OpenURL(string url);
        void Quit();
    }

    internal sealed class NullApplicationHost : IApplicationHost
    {
        public void ExternalCall(string functionName, object[] args) { }
        public void ExternalEval(string script) { }
        public bool OpenURL(string url) { return false; }
        public void Quit() { }
    }

    /// <summary>Level request passed to the runtime. Exactly one of Index/Name is meaningful (Name != null means by name).</summary>
    internal struct LevelLoadRequest
    {
        public int Index;
        public string Name;
        public bool Additive;
    }

    internal interface ILevelLoader
    {
        int LevelCount { get; }
        int LoadedLevel { get; }
        string LoadedLevelName { get; }
        bool IsLoadingLevel { get; }
        void Load(LevelLoadRequest request);
        AsyncOperation LoadAsync(LevelLoadRequest request);
        bool CanStreamedLevelBeLoaded(int index);
        bool CanStreamedLevelBeLoaded(string name);
        float GetStreamProgressForLevel(int index);
        float GetStreamProgressForLevel(string name);
    }

    internal sealed class NullLevelLoader : ILevelLoader
    {
        public int LevelCount { get { return 0; } }
        public int LoadedLevel { get { return 0; } }
        public string LoadedLevelName { get { return string.Empty; } }
        public bool IsLoadingLevel { get { return false; } }
        public void Load(LevelLoadRequest request)
        {
            Debug.LogError("Application: no level loader is installed; cannot load level.");
        }
        public AsyncOperation LoadAsync(LevelLoadRequest request)
        {
            Load(request);
            return new AsyncOperation();
        }
        public bool CanStreamedLevelBeLoaded(int index) { return false; }
        public bool CanStreamedLevelBeLoaded(string name) { return false; }
        public float GetStreamProgressForLevel(int index) { return 0f; }
        public float GetStreamProgressForLevel(string name) { return 0f; }
    }

    public static partial class Application
    {
        /// <summary>Delegate type for RegisterLogCallback.</summary>
        public delegate void LogCallback(string condition, string stackTrace, LogType type);

        private static readonly object _sync = new object();
        private static readonly List<LogCallback> _logCallbacks = new List<LogCallback>();

        internal static IApplicationHost Host = new NullApplicationHost();
        internal static ILevelLoader Levels = new NullLevelLoader();

        private static bool _isPlaying = true;
        private static bool _runInBackground = true;
        private static int _targetFrameRate = -1;
        private static ThreadPriority _backgroundLoadingPriority = ThreadPriority.Normal;
        private static int _streamedBytes;
        private static bool _quitRequested;

        private static string _absoluteURL = string.Empty;
        private static string _srcValue = string.Empty;
        private static string _dataPath = Path.Combine(AppContext.BaseDirectory, "Data");
        private static string _persistentDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UnityWebPlayerShim", "persistent");
        private static string _unityVersion = "4.6.3f1";
        private static string _version = "1.0";
        private static string _companyName = "DefaultCompany";
        private static string _productName = "Game";

        // ---- Properties ----

        public static bool isWebPlayer { get { return true; } }
        public static bool isEditor { get { return false; } }

        /// <summary>The web player ran in a desktop browser; report a normal internet connection.</summary>
        public static NetworkReachability internetReachability { get { return NetworkReachability.ReachableViaLocalAreaNetwork; } }
        public static bool isPlaying { get { return _isPlaying; } }
        public static bool isShowingSplashScreen { get { return false; } }
        public static bool isLoadingLevel { get { return Levels.IsLoadingLevel; } }
        public static int streamedBytes { get { return _streamedBytes; } }
        public static int levelCount { get { return Levels.LevelCount; } }
        public static int loadedLevel { get { return Levels.LoadedLevel; } }
        public static string loadedLevelName { get { return Levels.LoadedLevelName; } }

        public static RuntimePlatform platform
        {
            get
            {
                return RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                    ? RuntimePlatform.OSXWebPlayer
                    : RuntimePlatform.WindowsWebPlayer;
            }
        }

        /// <summary>
        /// Language of the host. The headless player reports English. UNVERIFIED: Unity's value on the same host.
        /// </summary>
        public static SystemLanguage systemLanguage { get { return SystemLanguage.English; } }

        public static string unityVersion { get { return _unityVersion; } }
        public static string version { get { return _version; } }
        public static string companyName { get { return _companyName; } }
        public static string productName { get { return _productName; } }
        public static string absoluteURL { get { return _absoluteURL; } }
        public static string srcValue { get { return _srcValue; } }
        public static string dataPath { get { return _dataPath; } }
        public static string persistentDataPath { get { return _persistentDataPath; } }
        public static string temporaryCachePath { get { return Path.GetTempPath(); } }

        public static bool runInBackground
        {
            get { return _runInBackground; }
            set { _runInBackground = value; }
        }

        public static int targetFrameRate
        {
            get { return _targetFrameRate; }
            set { _targetFrameRate = value; }
        }

        public static ThreadPriority backgroundLoadingPriority
        {
            get { return _backgroundLoadingPriority; }
            set { _backgroundLoadingPriority = value; }
        }

        // ---- Level loading ----

        public static void LoadLevel(int index)
        {
            Levels.Load(new LevelLoadRequest { Index = index, Name = null, Additive = false });
        }

        public static void LoadLevel(string name)
        {
            Levels.Load(new LevelLoadRequest { Index = -1, Name = name, Additive = false });
        }

        public static void LoadLevelAdditive(int index)
        {
            Levels.Load(new LevelLoadRequest { Index = index, Name = null, Additive = true });
        }

        public static void LoadLevelAdditive(string name)
        {
            Levels.Load(new LevelLoadRequest { Index = -1, Name = name, Additive = true });
        }

        public static AsyncOperation LoadLevelAsync(int index)
        {
            return Levels.LoadAsync(new LevelLoadRequest { Index = index, Name = null, Additive = false });
        }

        public static AsyncOperation LoadLevelAsync(string name)
        {
            return Levels.LoadAsync(new LevelLoadRequest { Index = -1, Name = name, Additive = false });
        }

        public static AsyncOperation LoadLevelAdditiveAsync(int index)
        {
            return Levels.LoadAsync(new LevelLoadRequest { Index = index, Name = null, Additive = true });
        }

        public static AsyncOperation LoadLevelAdditiveAsync(string name)
        {
            return Levels.LoadAsync(new LevelLoadRequest { Index = -1, Name = name, Additive = true });
        }

        public static bool CanStreamedLevelBeLoaded(int index) { return Levels.CanStreamedLevelBeLoaded(index); }
        public static bool CanStreamedLevelBeLoaded(string name) { return Levels.CanStreamedLevelBeLoaded(name); }
        public static float GetStreamProgressForLevel(int index) { return Levels.GetStreamProgressForLevel(index); }
        public static float GetStreamProgressForLevel(string name) { return Levels.GetStreamProgressForLevel(name); }

        // ---- Browser / host bridge ----

        public static void ExternalCall(string functionName, params object[] args)
        {
            Host.ExternalCall(functionName, args ?? new object[0]);
        }

        public static void ExternalEval(string script)
        {
            Host.ExternalEval(script);
        }

        /// <summary>Opens a URL through the host. Returns false in the sandboxed default host.</summary>
        public static void OpenURL(string url)
        {
            Host.OpenURL(url);
        }

        public static void Quit()
        {
            PlayerPrefs.Save();
            _quitRequested = true;
            _isPlaying = false;
            Host.Quit();
        }

        /// <summary>True once game code has called Quit().</summary>
        public static bool quitRequested { get { return _quitRequested; } }

        // ---- Logging ----

        public static void RegisterLogCallback(LogCallback handler)
        {
            if (handler == null) return;
            lock (_sync) { _logCallbacks.Add(handler); }
        }

        public static void RegisterLogCallbackThreaded(LogCallback handler)
        {
            RegisterLogCallback(handler);
        }

        // ---- Runtime hooks (internal) ----

        /// <summary>Runtime hook: install the browser/host bridge. Null restores the sandboxed default.</summary>
        internal static void SetHost(IApplicationHost host)
        {
            Host = host ?? new NullApplicationHost();
        }

        /// <summary>Runtime hook: install the level loader. Null restores the default (no levels).</summary>
        internal static void SetLevelLoader(ILevelLoader loader)
        {
            Levels = loader ?? new NullLevelLoader();
        }

        /// <summary>Runtime hook: set page/player identity values reported to game code.</summary>
        internal static void Configure(string absoluteUrl, string src, string dataDirectory, string unityVer)
        {
            if (absoluteUrl != null) _absoluteURL = absoluteUrl;
            if (src != null) _srcValue = src;
            if (dataDirectory != null) _dataPath = dataDirectory;
            if (unityVer != null) _unityVersion = unityVer;
        }

        /// <summary>Runtime hook: set the persistent data directory.</summary>
        internal static void SetPersistentDataPath(string path)
        {
            if (!string.IsNullOrEmpty(path)) _persistentDataPath = path;
        }

        /// <summary>Runtime hook: mark the player as running or stopped.</summary>
        internal static void SetPlaying(bool playing)
        {
            _isPlaying = playing;
        }

        /// <summary>Runtime hook: report download progress in bytes.</summary>
        internal static void SetStreamedBytes(int bytes)
        {
            _streamedBytes = bytes;
        }

        /// <summary>Runtime hook: true if game code requested Quit; the host decides when to exit.</summary>
        internal static void ResetQuitRequest()
        {
            _quitRequested = false;
        }

        /// <summary>Fans a log message out to every registered LogCallback. Called by Debug.</summary>
        internal static void DispatchLog(string condition, string stackTrace, LogType type)
        {
            LogCallback[] snapshot;
            lock (_sync) { snapshot = _logCallbacks.ToArray(); }
            foreach (LogCallback cb in snapshot)
            {
                try { cb(condition, stackTrace ?? string.Empty, type); }
                catch (Exception) { /* a faulty game callback must not break logging */ }
            }
        }
    }
}
