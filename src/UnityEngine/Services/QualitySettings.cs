// UnityEngine shim: QualitySettings (documented Unity API semantics).
// Six stock levels (Unity 4 names). Level index is stored; per-level properties are shared
// values for the active level and are get/set directly by game code.
// Runtime hook (internal): QualitySettings.OnLevelChanged(int) notified when level changes.
using System;

namespace UnityEngine
{
    public enum AnisotropicFiltering
    {
        Disable = 0,
        Enable = 1,
        ForceEnable = 2
    }

    /// <summary>Named quality levels of the stock project (Unity 4 numbering).</summary>
    public enum QualityLevel
    {
        Fastest = 0,
        Fast = 1,
        Simple = 2,
        Good = 3,
        Beautiful = 4,
        Fantastic = 5
    }

    public static partial class QualitySettings
    {
        private static readonly string[] _names = { "Fastest", "Fast", "Simple", "Good", "Beautiful", "Fantastic" };
        private static int _level = 3;
        private static int _pixelLightCount = 2;
        private static float _shadowDistance = 50f;
        private static int _shadowCascades = 1;
        private static int _masterTextureLimit;
        private static int _maxQueuedFrames = 3;
        private static int _vSyncCount;
        private static int _antiAliasing;
        private static bool _softVegetation;
        private static AnisotropicFiltering _anisotropicFiltering = AnisotropicFiltering.Enable;

        /// <summary>Runtime hook: invoked after SetQualityLevel/IncreaseLevel/DecreaseLevel.</summary>
        internal static Action<int> LevelChanged;

        public static string[] names { get { return (string[])_names.Clone(); } }

        public static int GetQualityLevel() { return _level; }

        public static void SetQualityLevel(int index)
        {
            SetQualityLevel(index, true);
        }

        public static void SetQualityLevel(int index, bool applyExpensiveChanges)
        {
            int clamped = index < 0 ? 0 : (index >= _names.Length ? _names.Length - 1 : index);
            _level = clamped;
            Notify();
        }

        public static void IncreaseLevel() { IncreaseLevel(false); }

        public static void IncreaseLevel(bool applyExpensiveChanges)
        {
            SetQualityLevel(_level + 1, applyExpensiveChanges);
        }

        public static void DecreaseLevel() { DecreaseLevel(false); }

        public static void DecreaseLevel(bool applyExpensiveChanges)
        {
            SetQualityLevel(_level - 1, applyExpensiveChanges);
        }

        public static int pixelLightCount { get { return _pixelLightCount; } set { _pixelLightCount = value; } }

        /// <summary>Active quality level as its named enum value (the index is clamped to the stock names).</summary>
        public static QualityLevel currentLevel
        {
            get { return (QualityLevel)_level; }
            set { SetQualityLevel((int)value); }
        }

        public static AnisotropicFiltering anisotropicFiltering { get { return _anisotropicFiltering; } set { _anisotropicFiltering = value; } }
        public static float shadowDistance { get { return _shadowDistance; } set { _shadowDistance = value; } }
        public static int shadowCascades { get { return _shadowCascades; } set { _shadowCascades = value; } }
        public static int masterTextureLimit { get { return _masterTextureLimit; } set { _masterTextureLimit = value; } }
        public static int maxQueuedFrames { get { return _maxQueuedFrames; } set { _maxQueuedFrames = value; } }
        public static int vSyncCount { get { return _vSyncCount; } set { _vSyncCount = value; } }
        public static int antiAliasing { get { return _antiAliasing; } set { _antiAliasing = value; } }
        public static bool softVegetation { get { return _softVegetation; } set { _softVegetation = value; } }

        private static void Notify()
        {
            Action<int> cb = LevelChanged;
            if (cb != null) cb(_level);
        }
    }
}
