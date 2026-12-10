// UnityEngine shim: Screen (documented Unity API semantics).
// Runtime hooks (internal):
//   Screen.SetSize(int w, int h)          - runtime reports the canvas/window size (updates width/height/currentResolution).
//   Screen.SetDpi(float dpi)              - runtime reports DPI.
//   Screen.SetAvailableResolutions(Resolution[]) - runtime reports supported modes.
//   Screen.Host (IScreenHost)             - receives SetResolution / fullScreen / cursor requests.
// Default host records requests locally and otherwise does nothing.
using System;

namespace UnityEngine
{
    /// <summary>Runtime-side receiver for screen-related requests from game code.</summary>
    internal interface IScreenHost
    {
        void SetResolution(int width, int height, bool fullScreen);
        void SetFullScreen(bool fullScreen);
        void SetShowCursor(bool show);
        void SetLockCursor(bool locked);
    }

    internal sealed class NullScreenHost : IScreenHost
    {
        public void SetResolution(int width, int height, bool fullScreen) { }
        public void SetFullScreen(bool fullScreen) { }
        public void SetShowCursor(bool show) { }
        public void SetLockCursor(bool locked) { }
    }

    public static partial class Screen
    {
        private static int _width = 800;
        private static int _height = 600;
        private static float _dpi = 96f;
        private static bool _fullScreen;
        private static bool _showCursor = true;
        private static bool _lockCursor;
        private static int _sleepTimeout = -2; // SleepTimeout.SystemSetting
        private static bool _autorotateToPortrait;
        private static bool _autorotateToPortraitUpsideDown;
        private static bool _autorotateToLandscapeLeft = true;
        private static bool _autorotateToLandscapeRight = true;
        private static ScreenOrientation _orientation = ScreenOrientation.AutoRotation;
        private static Resolution[] _resolutions = new Resolution[0];

        internal static IScreenHost Host = new NullScreenHost();

        public static int width { get { return _width; } }
        public static int height { get { return _height; } }
        public static float dpi { get { return _dpi; } }

        public static Resolution currentResolution
        {
            get
            {
                Resolution r = new Resolution();
                r.width = _width;
                r.height = _height;
                r.refreshRate = 60;
                return r;
            }
        }

        public static Resolution[] resolutions
        {
            get { return (Resolution[])_resolutions.Clone(); }
        }

        public static bool fullScreen
        {
            get { return _fullScreen; }
            set { _fullScreen = value; Host.SetFullScreen(value); }
        }

        public static bool showCursor
        {
            get { return _showCursor; }
            set { _showCursor = value; Host.SetShowCursor(value); }
        }

        public static bool lockCursor
        {
            get { return _lockCursor; }
            set { _lockCursor = value; Host.SetLockCursor(value); }
        }

        public static ScreenOrientation orientation
        {
            get { return _orientation; }
            set { _orientation = value; }
        }

        public static int sleepTimeout
        {
            get { return _sleepTimeout; }
            set { _sleepTimeout = value; }
        }

        public static bool autorotateToPortrait { get { return _autorotateToPortrait; } set { _autorotateToPortrait = value; } }
        public static bool autorotateToPortraitUpsideDown { get { return _autorotateToPortraitUpsideDown; } set { _autorotateToPortraitUpsideDown = value; } }
        public static bool autorotateToLandscapeLeft { get { return _autorotateToLandscapeLeft; } set { _autorotateToLandscapeLeft = value; } }
        public static bool autorotateToLandscapeRight { get { return _autorotateToLandscapeRight; } set { _autorotateToLandscapeRight = value; } }

        /// <summary>Request a display mode. Updates width/height immediately and forwards to the host.</summary>
        public static void SetResolution(int width, int height, bool fullscreen)
        {
            if (width <= 0 || height <= 0) return;
            _width = width;
            _height = height;
            _fullScreen = fullscreen;
            Host.SetResolution(width, height, fullscreen);
        }

        /// <summary>Runtime hook: report the current canvas size in pixels.</summary>
        internal static void SetSize(int width, int height)
        {
            _width = width;
            _height = height;
        }

        /// <summary>Runtime hook: report the DPI of the display.</summary>
        internal static void SetDpi(float dpi)
        {
            _dpi = dpi;
        }

        /// <summary>Runtime hook: report the supported display modes.</summary>
        internal static void SetAvailableResolutions(Resolution[] modes)
        {
            _resolutions = modes == null ? new Resolution[0] : (Resolution[])modes.Clone();
        }
    }
}
