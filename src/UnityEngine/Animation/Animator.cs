// UnityEngine shim: Mecanim Animator state bookkeeping (M2).
// Parameters round-trip; layer state/time/transitions advance in AnimationRuntime.Tick(dt).
// No state graph or pose evaluation until M5 (states resolve to a default length of 1s
// unless registered with RuntimeAnimatorController.AddState).
using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public partial class RuntimeAnimatorController
    {
        private readonly List<string> _layerNames = new List<string>();
        private readonly Dictionary<string, float> _stateLengths = new Dictionary<string, float>();

        public RuntimeAnimatorController()
        {
            _layerNames.Add("Base Layer");
        }

        /// <summary>Shim extension: declares a layer (index = count before the call).</summary>
        public void AddLayer(string layerName)
        {
            _layerNames.Add(layerName ?? string.Empty);
        }

        /// <summary>Shim extension: declares a state and its length in seconds.</summary>
        public void AddState(string stateName, float length)
        {
            _stateLengths[stateName ?? string.Empty] = length < 0f ? 0f : length;
        }

        internal int LayerCount { get { return _layerNames.Count; } }

        internal string LayerName(int index)
        {
            return index >= 0 && index < _layerNames.Count ? _layerNames[index] : string.Empty;
        }

        internal float StateLength(string stateName)
        {
            float len;
            return _stateLengths.TryGetValue(stateName ?? string.Empty, out len) ? len : 1f;
        }
    }

    public struct AnimatorStateInfo
    {
        internal int NameHash;
        internal int FullPathHash;
        internal int ShortNameHash;
        internal int TagHash;
        internal float Time;
        internal float Length;
        internal float Speed;
        internal bool Loop;
        internal string Name;
        internal string Tag;
        internal bool Valid;

        public int fullPathHash { get { return FullPathHash; } }
        public int shortNameHash { get { return ShortNameHash; } }
        public int nameHash { get { return NameHash; } }
        public int tagHash { get { return TagHash; } }
        public float normalizedTime { get { return Length > 0f ? Time / Length : 0f; } }
        public float length { get { return Length; } }
        public float speed { get { return Speed; } }
        public float speedMultiplier { get { return Speed; } }
        public bool loop { get { return Loop; } }

        public bool IsName(string name)
        {
            if (name == null || !Valid) return false;
            string n = name;
            int slash = n.LastIndexOf('/');
            string leaf = slash >= 0 ? n.Substring(slash + 1) : n;
            return Name == leaf || Name == n;
        }

        public bool IsTag(string tag)
        {
            return Valid && tag != null && Tag == tag;
        }
    }

    public struct AnimatorTransitionInfo
    {
        internal int NameHash;
        internal int UserNameHash;
        internal int FullPathHash;
        internal float NormalizedTime;
        internal float Duration;
        internal bool AnyState;
        internal string Name;
        internal string UserName;
        internal bool Valid;

        public int fullPathHash { get { return FullPathHash; } }
        public int nameHash { get { return NameHash; } }
        public int userNameHash { get { return UserNameHash; } }
        public float normalizedTime { get { return NormalizedTime; } }
        public float duration { get { return Duration; } }
        public bool anyState { get { return AnyState; } }

        public bool IsName(string name)
        {
            return Valid && name != null && Name == name;
        }

        public bool IsUserName(string name)
        {
            return Valid && name != null && UserName == name;
        }
    }

    public partial class Animator
    {
        private sealed class LayerState
        {
            public float Weight = 1f;
            public string State = string.Empty;
            public float Time;
            public float Speed = 1f;
            public bool Transitioning;
            public string Next = string.Empty;
            public float NextTime;
            public float TransitionDuration;
            public float TransitionElapsed;
        }

        private RuntimeAnimatorController _controller;
        private float _speed = 1f;
        private bool _applyRootMotion;
        private readonly LayerState[] _layers = new LayerState[32];
        private readonly Dictionary<string, float> _floats = new Dictionary<string, float>();
        private readonly Dictionary<string, int> _ints = new Dictionary<string, int>();
        private readonly Dictionary<string, bool> _bools = new Dictionary<string, bool>();

        public Animator()
        {
            for (int i = 0; i < _layers.Length; i++) _layers[i] = new LayerState();
            AnimationRuntime.Register(this);
        }

        public RuntimeAnimatorController runtimeAnimatorController
        {
            get { return _controller; }
            set { _controller = value; }
        }

        public float speed
        {
            get { return _speed; }
            set { _speed = value; }
        }

        public bool applyRootMotion
        {
            get { return _applyRootMotion; }
            set { _applyRootMotion = value; }
        }

        public int layerCount
        {
            get { return _controller != null ? _controller.LayerCount : 1; }
        }

        public string GetLayerName(int layerIndex)
        {
            if (_controller == null) return layerIndex == 0 ? "Base Layer" : string.Empty;
            return _controller.LayerName(layerIndex);
        }

        public float GetLayerWeight(int layerIndex)
        {
            return ValidLayer(layerIndex) ? _layers[layerIndex].Weight : 0f;
        }

        public void SetLayerWeight(int layerIndex, float weight)
        {
            if (!ValidLayer(layerIndex)) return;
            _layers[layerIndex].Weight = weight < 0f ? 0f : (weight > 1f ? 1f : weight);
        }

        // ---- parameters --------------------------------------------------------

        public void SetFloat(string name, float value) { _floats[name] = value; }
        public float GetFloat(string name) { float v; return _floats.TryGetValue(name, out v) ? v : 0f; }
        public void SetInteger(string name, int value) { _ints[name] = value; }
        public int GetInteger(string name) { int v; return _ints.TryGetValue(name, out v) ? v : 0; }
        public void SetBool(string name, bool value) { _bools[name] = value; }
        public bool GetBool(string name) { bool v; return _bools.TryGetValue(name, out v) && v; }
        public void SetTrigger(string name) { _bools[name] = true; }
        public void ResetTrigger(string name) { _bools[name] = false; }

        // ---- states ------------------------------------------------------------

        public void Play(string stateName)
        {
            Play(stateName, -1, float.NegativeInfinity);
        }

        public void Play(string stateName, int layer)
        {
            Play(stateName, layer, float.NegativeInfinity);
        }

        public void Play(string stateName, int layer, float normalizedTime)
        {
            foreach (int i in LayersFor(layer))
            {
                LayerState l = _layers[i];
                l.State = stateName ?? string.Empty;
                l.Time = NormalizedStart(normalizedTime, l.State);
                l.Transitioning = false;
                l.Next = string.Empty;
            }
        }

        public void CrossFade(string stateName, float transitionDuration)
        {
            CrossFade(stateName, transitionDuration, -1, float.NegativeInfinity);
        }

        public void CrossFade(string stateName, float transitionDuration, int layer)
        {
            CrossFade(stateName, transitionDuration, layer, float.NegativeInfinity);
        }

        public void CrossFade(string stateName, float transitionDuration, int layer, float normalizedTime)
        {
            foreach (int i in LayersFor(layer))
            {
                LayerState l = _layers[i];
                l.Next = stateName ?? string.Empty;
                l.NextTime = NormalizedStart(normalizedTime, l.Next);
                l.TransitionDuration = transitionDuration < 0f ? 0f : transitionDuration;
                l.TransitionElapsed = 0f;
                l.Transitioning = true;
                if (l.TransitionDuration <= 0f) CompleteTransition(l);
            }
        }

        public bool IsInTransition(int layerIndex)
        {
            return ValidLayer(layerIndex) && _layers[layerIndex].Transitioning;
        }

        public AnimatorStateInfo GetCurrentAnimatorStateInfo(int layerIndex)
        {
            if (!ValidLayer(layerIndex)) return new AnimatorStateInfo();
            LayerState l = _layers[layerIndex];
            return MakeStateInfo(l.State, l.Time, l.Speed);
        }

        public AnimatorStateInfo GetNextAnimatorStateInfo(int layerIndex)
        {
            if (!ValidLayer(layerIndex) || !_layers[layerIndex].Transitioning) return new AnimatorStateInfo();
            LayerState l = _layers[layerIndex];
            return MakeStateInfo(l.Next, l.NextTime, l.Speed);
        }

        public AnimatorTransitionInfo GetAnimatorTransitionInfo(int layerIndex)
        {
            AnimatorTransitionInfo info = new AnimatorTransitionInfo();
            if (!ValidLayer(layerIndex) || !_layers[layerIndex].Transitioning) return info;
            LayerState l = _layers[layerIndex];
            info.Valid = true;
            info.Name = l.Next;
            info.UserName = l.Next;
            info.NameHash = StringToHash(l.Next);
            info.UserNameHash = info.NameHash;
            info.FullPathHash = StringToHash(l.Next);
            info.Duration = l.TransitionDuration;
            info.NormalizedTime = l.TransitionDuration > 0f ? l.TransitionElapsed / l.TransitionDuration : 1f;
            info.AnyState = false;
            return info;
        }

        /// <summary>Deterministic 32-bit FNV-1a hash of the name. Values differ from Unity's internal hash
        /// but are stable across runs, which is all the shim needs.</summary>
        public static int StringToHash(string name)
        {
            unchecked
            {
                uint h = 2166136261;
                if (name != null)
                {
                    foreach (char c in name)
                    {
                        h ^= c;
                        h *= 16777619;
                    }
                }
                return (int)h;
            }
        }

        // ---- internals -----------------------------------------------------------

        internal void Tick(float dt)
        {
            float step = dt * _speed;
            for (int i = 0; i < _layers.Length; i++)
            {
                LayerState l = _layers[i];
                if (l.State.Length == 0 && !l.Transitioning) continue;
                if (l.State.Length > 0) l.Time += step * l.Speed;
                if (l.Transitioning)
                {
                    l.NextTime += step * l.Speed;
                    l.TransitionElapsed += dt;
                    if (l.TransitionElapsed >= l.TransitionDuration) CompleteTransition(l);
                }
            }
        }

        private void CompleteTransition(LayerState l)
        {
            l.State = l.Next;
            l.Time = l.NextTime;
            l.Next = string.Empty;
            l.Transitioning = false;
            l.TransitionElapsed = 0f;
        }

        private AnimatorStateInfo MakeStateInfo(string state, float time, float speed)
        {
            AnimatorStateInfo info = new AnimatorStateInfo();
            info.Valid = !string.IsNullOrEmpty(state);
            info.Name = state ?? string.Empty;
            info.NameHash = StringToHash(info.Name);
            info.ShortNameHash = info.NameHash;
            info.FullPathHash = info.NameHash;
            info.TagHash = StringToHash(string.Empty);
            info.Tag = string.Empty;
            info.Length = _controller != null ? _controller.StateLength(info.Name) : 1f;
            info.Time = time;
            info.Speed = speed;
            info.Loop = false;
            return info;
        }

        private float NormalizedStart(float normalizedTime, string state)
        {
            if (float.IsNegativeInfinity(normalizedTime)) return 0f;
            float len = _controller != null ? _controller.StateLength(state) : 1f;
            return normalizedTime * len;
        }

        private bool ValidLayer(int layerIndex)
        {
            return layerIndex >= 0 && layerIndex < _layers.Length;
        }

        private IEnumerable<int> LayersFor(int layer)
        {
            if (layer >= 0)
            {
                if (ValidLayer(layer)) yield return layer;
                yield break;
            }
            for (int i = 0; i < layerCount; i++) yield return i;
        }
    }
}
