// Tests for the S3 engine services shim: Time, Input, KeyCode, Screen, Application, Debug,
// PlayerPrefs, WWW/WWWForm, SystemInfo, QualitySettings, and the enums.
// All tests share static state, so they run in one serialized collection and reset what they touch.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace UnityEngine.Tests
{
    [Collection("ServicesStatic")]
    public class ServicesTests : IDisposable
    {
        public ServicesTests()
        {
            Time.Reset();
            Input.SetSource(null);
            Input.LoadAxes(null);
            Input.LoadAxes(DefaultAxesForTests());
            Screen.Host = new NullScreenHost();
        }

        public void Dispose()
        {
            Input.SetSource(null);
            Input.LoadAxes(null);
            Application.SetLevelLoader(null);
            Application.SetHost(null);
            Application.SetPlaying(true);
            Application.ResetQuitRequest();
            Screen.Host = new NullScreenHost();
            WWW.Handler = new DisabledWwwHandler();
        }

        // Minimal InputManager subset used by the Input tests; the shim's stock axes are private.
        private static IEnumerable<InputAxisDefinition> DefaultAxesForTests()
        {
            yield return new InputAxisDefinition { name = "Horizontal", positiveButton = "right", negativeButton = "left", altPositiveButton = "d", altNegativeButton = "a", sensitivity = 3f, gravity = 3f, dead = 0.001f, type = InputAxisType.KeyOrMouseButton, axis = 1 };
            yield return new InputAxisDefinition { name = "Fire1", positiveButton = "left ctrl", altPositiveButton = "mouse 0", sensitivity = 1000f, gravity = 1000f, type = InputAxisType.KeyOrMouseButton };
            yield return new InputAxisDefinition { name = "Mouse X", type = InputAxisType.MouseMovement, axis = 0, sensitivity = 0.1f };
        }

        private sealed class FakeSource : IInputSource
        {
            public readonly HashSet<KeyCode> Held = new HashSet<KeyCode>();
            public float MouseX { get; set; }
            public float MouseY { get; set; }
            public float MouseDeltaX { get; set; }
            public float MouseDeltaY { get; set; }
            public float ScrollDelta { get; set; }
            public string InputString { get; set; } = string.Empty;
            public Touch[] Touches { get; set; } = new Touch[0];
            public Vector3 Acceleration { get; set; }
            public float Joy { get; set; }
            public bool IsKeyHeld(KeyCode key) { return Held.Contains(key); }
            public float JoystickAxis(int joystick, int axis) { return Joy; }
        }

        private sealed class CapturingSink : IDebugSink
        {
            public readonly List<string> Messages = new List<string>();
            public readonly List<LogType> Types = new List<LogType>();
            public int Lines;
            public void Write(LogType type, string message, Object context) { Types.Add(type); Messages.Add(message); }
            public void DrawLine(Vector3 start, Vector3 end, Color color, float duration) { Lines++; }
        }

        private sealed class FakeHost : IApplicationHost
        {
            public readonly List<string> Calls = new List<string>();
            public void ExternalCall(string functionName, object[] args) { Calls.Add("call:" + functionName + ":" + args.Length); }
            public void ExternalEval(string script) { Calls.Add("eval:" + script); }
            public bool OpenURL(string url) { Calls.Add("open:" + url); return true; }
            public void Quit() { Calls.Add("quit"); }
        }

        private sealed class FakeLevels : ILevelLoader
        {
            public readonly List<LevelLoadRequest> Requests = new List<LevelLoadRequest>();
            public int LevelCount { get { return 3; } }
            public int LoadedLevel { get { return 2; } }
            public string LoadedLevelName { get { return "Forest"; } }
            public bool IsLoadingLevel { get { return false; } }
            public void Load(LevelLoadRequest request) { Requests.Add(request); }
            public AsyncOperation LoadAsync(LevelLoadRequest request) { Requests.Add(request); return new AsyncOperation(); }
            public bool CanStreamedLevelBeLoaded(int index) { return index == 1; }
            public bool CanStreamedLevelBeLoaded(string name) { return name == "Forest"; }
            public float GetStreamProgressForLevel(int index) { return 0.5f; }
            public float GetStreamProgressForLevel(string name) { return 0.25f; }
        }

        private sealed class EchoWwwHandler : IWwwHandler
        {
            public WwwRequest Last;
            public Task<WwwResponse> SendAsync(WwwRequest request)
            {
                Last = request;
                return Task.FromResult(new WwwResponse
                {
                    Bytes = Encoding.UTF8.GetBytes("hello " + request.Method),
                    Error = null,
                    Headers = new Dictionary<string, string> { { "X-Test", "1" } }
                });
            }
        }

        // ---- KeyCode / enums ----

        [Fact]
        public void KeyCode_UsesUnityNumericValues()
        {
            Assert.Equal(8, (int)KeyCode.Backspace);
            Assert.Equal(32, (int)KeyCode.Space);
            Assert.Equal(48, (int)KeyCode.Alpha0);
            Assert.Equal(57, (int)KeyCode.Alpha9);
            Assert.Equal(97, (int)KeyCode.A);
            Assert.Equal(122, (int)KeyCode.Z);
            Assert.Equal(273, (int)KeyCode.UpArrow);
            Assert.Equal(276, (int)KeyCode.LeftArrow);
            Assert.Equal(282, (int)KeyCode.F1);
            Assert.Equal(296, (int)KeyCode.F15);
            Assert.Equal(323, (int)KeyCode.Mouse0);
            Assert.Equal(329, (int)KeyCode.Mouse6);
            Assert.Equal(330, (int)KeyCode.JoystickButton0);
            Assert.Equal(350, (int)KeyCode.Joystick1Button0);
            Assert.Equal(509, (int)KeyCode.Joystick8Button19);
        }

        [Fact]
        public void SmallEnums_UseUnityValues()
        {
            Assert.Equal(0, (int)LogType.Error);
            Assert.Equal(4, (int)LogType.Exception);
            Assert.Equal(4, (int)ThreadPriority.High);
            Assert.Equal(5, (int)ScreenOrientation.AutoRotation);
            Assert.Equal(3, (int)RuntimePlatform.OSXWebPlayer - 0);
            Assert.Equal(5, (int)RuntimePlatform.WindowsWebPlayer);
            Assert.Equal(0, (int)TouchPhase.Began);
        }

        [Theory]
        [InlineData("a", 97)]
        [InlineData("/", 47)]
        [InlineData("space", 32)]
        [InlineData("left shift", 304)]
        [InlineData("up", 273)]
        [InlineData("mouse 0", 323)]
        [InlineData("joystick button 3", 333)]
        [InlineData("joystick 2 button 1", 371)]
        [InlineData("f5", 286)]
        [InlineData("keypad 7", 263)]
        [InlineData("return", 13)]
        public void KeyNames_ParseToKeyCodes(string name, int expected)
        {
            KeyCode k;
            Assert.True(Input.TryParseKeyName(name, out k));
            Assert.Equal(expected, (int)k);
        }

        [Fact]
        public void KeyNames_UnknownIsRejected()
        {
            KeyCode k;
            Assert.False(Input.TryParseKeyName("not a key", out k));
            Assert.False(Input.TryParseKeyName("", out k));
        }

        // ---- Time ----

        [Fact]
        public void Time_AppliesTimeScaleAndAccumulates()
        {
            Time.timeScale = 0.5f;
            Time.BeginFrame(0.1f);
            Assert.True(Math.Abs(Time.deltaTime - 0.05f) < 1e-5f);
            Assert.True(Math.Abs(Time.unscaledDeltaTime - 0.1f) < 1e-5f);
            Assert.True(Math.Abs(Time.time - 0.05f) < 1e-5f);
            Assert.True(Math.Abs(Time.realtimeSinceStartup - 0.1f) < 1e-5f);
            Assert.True(Math.Abs(Time.timeSinceLevelLoad - 0.05f) < 1e-5f);
            Assert.Equal(1, Time.frameCount);
            Time.timeScale = 1f;
        }

        [Fact]
        public void Time_ClampsDeltaAndTracksFixedSteps()
        {
            Time.BeginFrame(5f);
            Assert.True(Math.Abs(Time.deltaTime - Time.maximumDeltaTime) < 1e-5f);
            Assert.True(Math.Abs(Time.fixedDeltaTime - 0.02f) < 1e-6f);
            Time.fixedDeltaTime = 0.01f;
            Time.BeginFixedStep();
            Time.BeginFixedStep();
            Assert.True(Math.Abs(Time.fixedTime - 0.02f) < 1e-5f);
        }

        [Fact]
        public void Time_NegativeTimeScaleClampsToZero()
        {
            Time.timeScale = -3f;
            Assert.Equal(0f, Time.timeScale);
            Time.timeScale = 1f;
        }

        // ---- Input ----

        [Fact]
        public void Input_EdgeDetectionAcrossFrames()
        {
            FakeSource src = new FakeSource();
            Input.SetSource(src);

            src.Held.Add(KeyCode.Space);
            Input.BeginFrame();
            Assert.True(Input.GetKey(KeyCode.Space));
            Assert.True(Input.GetKeyDown(KeyCode.Space));
            Assert.False(Input.GetKeyUp(KeyCode.Space));
            Assert.True(Input.anyKey);
            Assert.True(Input.anyKeyDown);

            Input.BeginFrame();
            Assert.True(Input.GetKey("space"));
            Assert.False(Input.GetKeyDown(KeyCode.Space));

            src.Held.Clear();
            Input.BeginFrame();
            Assert.False(Input.GetKey(KeyCode.Space));
            Assert.True(Input.GetKeyUp(KeyCode.Space));
            Assert.False(Input.anyKey);
        }

        [Fact]
        public void Input_MouseButtonsAndPositionFlipYToBottomLeft()
        {
            FakeSource src = new FakeSource();
            src.Held.Add(KeyCode.Mouse0);
            src.MouseX = 10f;
            src.MouseY = 20f;
            Input.SetSource(src);
            Screen.SetSize(800, 600);

            Input.BeginFrame();
            Assert.True(Input.GetMouseButton(0));
            Assert.True(Input.GetMouseButtonDown(0));
            Assert.False(Input.GetMouseButtonDown(1));
            Assert.False(Input.GetMouseButton(7));

            Vector3 p = Input.mousePosition;
            Assert.Equal(10f, p.x);
            Assert.Equal(580f, p.y);
        }

        [Fact]
        public void Input_ButtonsAndAxesUseVirtualAxes()
        {
            FakeSource src = new FakeSource();
            src.Held.Add(KeyCode.D);            // Horizontal alt positive
            src.Held.Add(KeyCode.Mouse0);       // Fire1 alt positive
            Input.SetSource(src);
            Time.BeginFrame(0.1f);
            Input.BeginFrame();

            Assert.Equal(1f, Input.GetAxisRaw("Horizontal"));
            Assert.True(Math.Abs(Input.GetAxis("Horizontal") - 0.3f) < 1e-5f); // 3/s * 0.1s
            Assert.True(Input.GetButton("Fire1"));
            Assert.True(Input.GetButtonDown("Fire1"));
            Assert.False(Input.GetButtonUp("Fire1"));
            Assert.Equal(0f, Input.GetAxisRaw("Nonexistent"));
        }

        [Fact]
        public void Input_MouseAxisScalesDelta()
        {
            FakeSource src = new FakeSource();
            src.MouseDeltaX = 20f;
            Input.SetSource(src);
            Input.BeginFrame();
            Assert.Equal(20f, Input.GetAxisRaw("Mouse X"));
            Assert.True(Math.Abs(Input.GetAxis("Mouse X") - 2f) < 1e-5f);
        }

        [Fact]
        public void Input_GetKeyByStringMatchesKeyCode()
        {
            FakeSource src = new FakeSource();
            src.Held.Add(KeyCode.LeftShift);
            Input.SetSource(src);
            Input.BeginFrame();
            Assert.True(Input.GetKey("left shift"));
            Assert.True(Input.GetKeyDown("left shift"));
            Assert.False(Input.GetKey("bogus key"));
        }

        // ---- Screen ----

        [Fact]
        public void Screen_SizeAndResolutionRequestsReachHost()
        {
            Screen.SetSize(1024, 768);
            Assert.Equal(1024, Screen.width);
            Assert.Equal(768, Screen.height);
            Assert.Equal(1024, Screen.currentResolution.width);

            List<string> calls = new List<string>();
            Screen.Host = new RecordingScreenHost(calls);
            Screen.SetResolution(640, 480, true);
            Screen.showCursor = false;
            Assert.Equal(640, Screen.width);
            Assert.True(Screen.fullScreen);
            Assert.Equal("res:640x480:True", calls[0]);
            Assert.Equal("cursor:False", calls[1]);
        }

        [Fact]
        public void Screen_ResolutionsAreCopied()
        {
            Screen.SetAvailableResolutions(new[] { new Resolution { width = 800, height = 600, refreshRate = 60 } });
            Resolution[] r = Screen.resolutions;
            Assert.Single(r);
            r[0].width = 1;
            Assert.Equal(800, Screen.resolutions[0].width);
            Screen.SetAvailableResolutions(null);
        }

        private sealed class RecordingScreenHost : IScreenHost
        {
            private readonly List<string> _calls;
            public RecordingScreenHost(List<string> calls) { _calls = calls; }
            public void SetResolution(int w, int h, bool fs) { _calls.Add("res:" + w + "x" + h + ":" + fs); }
            public void SetFullScreen(bool fs) { _calls.Add("fs:" + fs); }
            public void SetShowCursor(bool show) { _calls.Add("cursor:" + show); }
            public void SetLockCursor(bool locked) { _calls.Add("lock:" + locked); }
        }

        // ---- Application ----

        [Fact]
        public void Application_PlatformAndFlags()
        {
            Assert.True(Application.isWebPlayer);
            Assert.False(Application.isEditor);
            Assert.True(Application.platform == RuntimePlatform.OSXWebPlayer ||
                        Application.platform == RuntimePlatform.WindowsWebPlayer);
            Assert.True(Application.runInBackground);
            Application.targetFrameRate = 30;
            Assert.Equal(30, Application.targetFrameRate);
            Application.targetFrameRate = -1;
        }

        [Fact]
        public void Application_LevelCallsRouteToLoader()
        {
            FakeLevels levels = new FakeLevels();
            Application.SetLevelLoader(levels);

            Application.LoadLevel(4);
            Application.LoadLevel("Town");
            Application.LoadLevelAdditive("Cave");
            AsyncOperation op = Application.LoadLevelAsync("Town");
            Assert.NotNull(op);

            Assert.Equal(4, levels.Requests[0].Index);
            Assert.False(levels.Requests[0].Additive);
            Assert.Equal("Town", levels.Requests[1].Name);
            Assert.True(levels.Requests[2].Additive);
            Assert.Equal("Town", levels.Requests[3].Name);

            Assert.Equal(3, Application.levelCount);
            Assert.Equal(2, Application.loadedLevel);
            Assert.Equal("Forest", Application.loadedLevelName);
            Assert.True(Application.CanStreamedLevelBeLoaded("Forest"));
            Assert.Equal(0.5f, Application.GetStreamProgressForLevel(1));
        }

        [Fact]
        public void Application_DefaultLoaderRefusesLoads()
        {
            Application.SetLevelLoader(null);
            Assert.Equal(0, Application.levelCount);
            Application.LoadLevel(1); // logs an error; must not throw
            Assert.False(Application.CanStreamedLevelBeLoaded(1));
        }

        [Fact]
        public void Application_HostBridgeAndQuit()
        {
            FakeHost host = new FakeHost();
            Application.SetHost(host);
            Application.ExternalCall("fn", 1, "two");
            Application.ExternalEval("1+1");
            Application.OpenURL("https://example.invalid/");
            Application.Quit();

            Assert.Equal("call:fn:2", host.Calls[0]);
            Assert.Equal("eval:1+1", host.Calls[1]);
            Assert.Equal("open:https://example.invalid/", host.Calls[2]);
            Assert.Equal("quit", host.Calls[3]);
            Assert.False(Application.isPlaying);
            Assert.True(Application.quitRequested);
        }

        [Fact]
        public void Application_LogCallbackReceivesDebugLogs()
        {
            CapturingSink sink = new CapturingSink();
            IDebugSink previous = Debug.Sink;
            Debug.Sink = sink;
            List<string> got = new List<string>();
            Application.LogCallback cb = (condition, stack, type) => got.Add(type + ":" + condition);
            Application.RegisterLogCallback(cb);
            try
            {
                Debug.LogWarning("careful");
                Debug.LogError("boom");
                Assert.Contains("Warning:careful", got);
                Assert.Contains("Error:boom", got);
                Assert.Equal(LogType.Warning, sink.Types[0]);
            }
            finally
            {
                Debug.Sink = previous;
            }
        }

        // ---- Debug ----

        [Fact]
        public void Debug_RoutesToSinkAndDraws()
        {
            CapturingSink sink = new CapturingSink();
            IDebugSink previous = Debug.Sink;
            Debug.Sink = sink;
            try
            {
                Debug.Log(42);
                Debug.LogException(new InvalidOperationException("bad"));
                Debug.DrawLine(Vector3.zero, Vector3.one);
                Debug.DrawRay(Vector3.zero, Vector3.one, Color.white, 1f);
                Assert.Equal("42", sink.Messages[0]);
                Assert.Equal(LogType.Exception, sink.Types[1]);
                Assert.Equal(2, sink.Lines);
                Assert.False(Debug.isDebugBuild);
                Debug.Break();
            }
            finally
            {
                Debug.Sink = previous;
            }
        }

        // ---- PlayerPrefs ----

        [Fact]
        public void PlayerPrefs_RoundTripsAndPersists()
        {
            string dir = Path.Combine(Path.GetTempPath(), "uwp-prefs-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                PlayerPrefs.Configure("test-game", dir);
                Assert.Equal(7, PlayerPrefs.GetInt("missing", 7));
                PlayerPrefs.SetInt("lives", 3);
                PlayerPrefs.SetFloat("volume", 0.25f);
                PlayerPrefs.SetString("name", "yoda");
                Assert.Equal(3, PlayerPrefs.GetInt("lives"));
                Assert.Equal(0.25f, PlayerPrefs.GetFloat("volume"));
                Assert.Equal("yoda", PlayerPrefs.GetString("name"));
                Assert.True(PlayerPrefs.HasKey("lives"));
                // Type mismatch falls back to the default.
                Assert.Equal(string.Empty, PlayerPrefs.GetString("lives"));

                PlayerPrefs.Save();
                Assert.True(File.Exists(PlayerPrefs.StoragePath));

                // Reload from disk.
                PlayerPrefs.Configure("test-game", dir);
                Assert.Equal(3, PlayerPrefs.GetInt("lives"));

                PlayerPrefs.DeleteKey("lives");
                Assert.False(PlayerPrefs.HasKey("lives"));
                PlayerPrefs.DeleteAll();
                Assert.False(PlayerPrefs.HasKey("name"));
            }
            finally
            {
                PlayerPrefs.Configure("default", Path.Combine(Path.GetTempPath(), "uwp-prefs-reset"));
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        // ---- WWW / WWWForm ----

        [Fact]
        public void WWW_DefaultIsSandboxedAndReportsNetworkDisabled()
        {
            WWW.Handler = new DisabledWwwHandler();
            WWW www = new WWW("http://example.invalid/data.txt");
            Assert.Equal("network disabled", www.error);
            Assert.True(www.isDone);
            Assert.Equal(string.Empty, www.text);
            Assert.Empty(www.bytes);
            Assert.Equal(1f, www.progress);
            www.Dispose();
        }

        [Fact]
        public void WWW_PostUsesFormBodyAndHeaders()
        {
            EchoWwwHandler echo = new EchoWwwHandler();
            WWW.Handler = echo;
            WWWForm form = new WWWForm();
            form.AddField("user", "yoda");
            WWW www = new WWW("http://example.invalid/post", form);
            Assert.Equal("hello POST", www.text);
            Assert.Equal("POST", echo.Last.Method);
            Assert.Equal("user=yoda", Encoding.ASCII.GetString(echo.Last.Body));
            Assert.Equal("application/x-www-form-urlencoded", echo.Last.Headers["Content-Type"]);
            Assert.Equal("1", www.responseHeaders["X-Test"]);
        }

        [Fact]
        public void WWW_GetWithoutBodyIsGet()
        {
            EchoWwwHandler echo = new EchoWwwHandler();
            WWW.Handler = echo;
            WWW www = new WWW("http://example.invalid/");
            Assert.Equal("hello GET", www.text);
            Assert.Equal("GET", echo.Last.Method);
        }

        [Fact]
        public void WWW_HandlerExceptionBecomesError()
        {
            WWW.Handler = new ThrowingWwwHandler();
            WWW www = new WWW("http://example.invalid/");
            Assert.Equal("kaboom", www.error);
        }

        private sealed class ThrowingWwwHandler : IWwwHandler
        {
            public Task<WwwResponse> SendAsync(WwwRequest request) { throw new InvalidOperationException("kaboom"); }
        }

        [Fact]
        public void WWW_EscapeRoundTrip()
        {
            Assert.Equal("a%20b%26c%3D1", WWW.EscapeURL("a b&c=1"));
            Assert.Equal("a b&c=1", WWW.UnEscapeURL("a%20b%26c%3D1"));
            Assert.Equal("~-_.", WWW.EscapeURL("~-_."));
        }

        [Fact]
        public void WWWForm_UrlEncodesFields()
        {
            WWWForm form = new WWWForm();
            form.AddField("a", "1");
            form.AddField("b", "x y");
            form.AddField("n", 42);
            Assert.Equal("a=1&b=x%20y&n=42", Encoding.ASCII.GetString(form.data));
            Assert.Equal("application/x-www-form-urlencoded", form.headers["Content-Type"]);
        }

        [Fact]
        public void WWWForm_BinaryUsesMultipart()
        {
            WWWForm form = new WWWForm();
            form.AddField("title", "hi");
            form.AddBinaryData("blob", new byte[] { 1, 2, 3 }, "x.bin", "application/x-test");
            string ct = form.headers["Content-Type"];
            Assert.StartsWith("multipart/form-data; boundary=", ct);
            string boundary = ct.Substring("multipart/form-data; boundary=".Length);

            byte[] body = form.data;
            string text = Encoding.Latin1.GetString(body);
            Assert.Contains("--" + boundary + "\r\n", text);
            Assert.Contains("name=\"title\"\r\n\r\nhi\r\n", text);
            Assert.Contains("filename=\"x.bin\"", text);
            Assert.Contains("Content-Type: application/x-test", text);
            Assert.EndsWith("--" + boundary + "--\r\n", text);

            // The binary payload appears verbatim.
            int idx = text.IndexOf("\r\n\r\n", text.IndexOf("filename=\"x.bin\""), StringComparison.Ordinal) + 4;
            Assert.Equal(new byte[] { 1, 2, 3 }, new[] { body[idx], body[idx + 1], body[idx + 2] });
        }

        // ---- SystemInfo / QualitySettings ----

        [Fact]
        public void SystemInfo_ReportsPlausibleValues()
        {
            Assert.True(SystemInfo.systemMemorySize > 0);
            Assert.True(SystemInfo.processorCount > 0);
            Assert.False(string.IsNullOrEmpty(SystemInfo.operatingSystem));
            Assert.False(string.IsNullOrEmpty(SystemInfo.graphicsDeviceName));
            Assert.True(SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGB32) == SystemInfo.supportsRenderTextures);
        }

        [Fact]
        public void QualitySettings_LevelsClampAndNotify()
        {
            Assert.Equal(6, QualitySettings.names.Length);
            Assert.Equal("Fastest", QualitySettings.names[0]);

            int notified = -1;
            QualitySettings.LevelChanged = l => notified = l;
            try
            {
                QualitySettings.SetQualityLevel(99);
                Assert.Equal(5, QualitySettings.GetQualityLevel());
                Assert.Equal(5, notified);
                QualitySettings.DecreaseLevel();
                Assert.Equal(4, QualitySettings.GetQualityLevel());
                QualitySettings.SetQualityLevel(-4);
                Assert.Equal(0, QualitySettings.GetQualityLevel());
            }
            finally
            {
                QualitySettings.LevelChanged = null;
                QualitySettings.SetQualityLevel(3);
            }

            QualitySettings.pixelLightCount = 4;
            Assert.Equal(4, QualitySettings.pixelLightCount);
            QualitySettings.pixelLightCount = 2;
        }
    }
}
