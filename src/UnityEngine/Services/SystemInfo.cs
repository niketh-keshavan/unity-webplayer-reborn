// UnityEngine shim: SystemInfo (plausible constants for a web-player host).
// Values are get-only to game code. Runtime hook (internal): SystemInfo.Configure(...) lets
// Uwp.Runtime report real device and GPU facts; defaults describe a generic desktop.
using System;
using System.Runtime.InteropServices;

namespace UnityEngine
{
    /// <summary>Documented Unity values (3.x-5.x).</summary>
    public enum DeviceType
    {
        Unknown = 0,
        Handheld = 1,
        Console = 2,
        Desktop = 3
    }

    public static partial class SystemInfo
    {
        private static string _operatingSystem = RuntimeInformation.OSDescription;
        private static string _processorType = RuntimeInformation.OSArchitecture.ToString();
        private static int _processorCount = Environment.ProcessorCount;
        private static int _processorFrequency = 2000;
        private static int _systemMemorySize = 4096;
        private static string _deviceModel = "Generic Desktop";
        private static string _deviceName = Environment.MachineName;
        private static string _deviceUniqueIdentifier = "uwp-shim-device";
        private static string _graphicsDeviceName = "Shim Software Renderer";
        private static string _graphicsDeviceVendor = "UnityWebPlayerPort";
        private static string _graphicsDeviceVersion = "OpenGL 2.1";
        private static int _graphicsMemorySize = 512;
        private static int _graphicsPixelFillrate = 1000;
        private static int _graphicsShaderLevel = 20;
        private static bool _supportsShadows = true;
        private static bool _supportsRenderTextures = true;
        private static bool _supportsImageEffects = true;
        private static int _maxTextureSize = 4096;
        private static int _supportedRenderTargetCount = 4;
        private static bool _supports3DTextures = false;
        private static bool _supportsComputeShaders = false;
        private static bool _supportsInstancing = false;
        private static bool _supportsAudio = true;
        private static bool _supportsLocationService = false;
        private static bool _supportsVibration = false;
        private static bool _supportsAccelerometer = false;
        private static bool _supportsGyroscope = false;
        private static bool _supportsSetRenderTarget = true;
        private static int _graphicsDeviceID = 0;
        private static int _graphicsDeviceVendorID = 0;

        /// <summary>Runtime hook: report real device/GPU facts. Null arguments keep the current value.</summary>
        internal static void Configure(string operatingSystem, string graphicsDeviceName, string graphicsDeviceVersion,
            int systemMemoryMB, int graphicsMemoryMB)
        {
            if (operatingSystem != null) _operatingSystem = operatingSystem;
            if (graphicsDeviceName != null) _graphicsDeviceName = graphicsDeviceName;
            if (graphicsDeviceVersion != null) _graphicsDeviceVersion = graphicsDeviceVersion;
            if (systemMemoryMB > 0) _systemMemorySize = systemMemoryMB;
            if (graphicsMemoryMB > 0) _graphicsMemorySize = graphicsMemoryMB;
        }

        public static string operatingSystem { get { return _operatingSystem; } }
        public static DeviceType deviceType { get { return DeviceType.Desktop; } }
        public static string processorType { get { return _processorType; } }
        public static int processorCount { get { return _processorCount; } }
        public static int processorFrequency { get { return _processorFrequency; } }
        public static int systemMemorySize { get { return _systemMemorySize; } }
        public static string deviceModel { get { return _deviceModel; } }
        public static string deviceName { get { return _deviceName; } }
        public static string deviceUniqueIdentifier { get { return _deviceUniqueIdentifier; } }
        public static int graphicsMemorySize { get { return _graphicsMemorySize; } }
        public static string graphicsDeviceName { get { return _graphicsDeviceName; } }
        public static string graphicsDeviceVendor { get { return _graphicsDeviceVendor; } }
        public static int graphicsDeviceVendorID { get { return _graphicsDeviceVendorID; } }
        public static int graphicsDeviceID { get { return _graphicsDeviceID; } }
        public static string graphicsDeviceVersion { get { return _graphicsDeviceVersion; } }
        public static int graphicsPixelFillrate { get { return _graphicsPixelFillrate; } }
        public static int graphicsShaderLevel { get { return _graphicsShaderLevel; } }
        public static int maxTextureSize { get { return _maxTextureSize; } }
        public static int supportedRenderTargetCount { get { return _supportedRenderTargetCount; } }
        public static bool supportsShadows { get { return _supportsShadows; } }
        public static bool supportsRenderTextures { get { return _supportsRenderTextures; } }
        public static bool supportsImageEffects { get { return _supportsImageEffects; } }
        public static bool supportsRenderToCubemap { get { return false; } }
        public static bool supports3DTextures { get { return _supports3DTextures; } }
        public static bool supportsComputeShaders { get { return _supportsComputeShaders; } }
        public static bool supportsInstancing { get { return _supportsInstancing; } }
        public static bool supportsAudio { get { return _supportsAudio; } }
        public static bool supportsLocationService { get { return _supportsLocationService; } }
        public static bool supportsVibration { get { return _supportsVibration; } }
        public static bool supportsAccelerometer { get { return _supportsAccelerometer; } }
        public static bool supportsGyroscope { get { return _supportsGyroscope; } }
        public static bool supportsSetRenderTarget { get { return _supportsSetRenderTarget; } }

        // Format support: the shim reports render texture formats as supported only when render textures are.
        public static bool SupportsRenderTextureFormat(RenderTextureFormat format)
        {
            return _supportsRenderTextures && format == RenderTextureFormat.ARGB32;
        }
    }
}
