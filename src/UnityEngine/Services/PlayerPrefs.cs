// UnityEngine shim: PlayerPrefs (documented Unity API semantics).
// Persistence: one JSON file per game id under StorageDirectory (sandboxed: only this directory is touched).
// Values are held in memory; Save() writes to disk. Application.Quit() also saves.
// Runtime hooks (internal):
//   PlayerPrefs.Configure(string gameId, string storageDirectory)  - call before first access.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnityEngine
{
    public static class PlayerPrefs
    {
        private sealed class Entry
        {
            [JsonPropertyName("t")] public string Type { get; set; }   // "i" int, "f" float, "s" string
            [JsonPropertyName("v")] public string Value { get; set; }
        }

        private static readonly object _sync = new object();
        private static Dictionary<string, Entry> _data;
        private static string _gameId = "default";
        private static string _storageDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UnityWebPlayerShim", "PlayerPrefs");

        /// <summary>Runtime hook: set the game id and storage directory. Drops any cached data.</summary>
        internal static void Configure(string gameId, string storageDirectory)
        {
            lock (_sync)
            {
                if (!string.IsNullOrEmpty(gameId)) _gameId = gameId;
                if (!string.IsNullOrEmpty(storageDirectory)) _storageDirectory = storageDirectory;
                _data = null;
            }
        }

        /// <summary>Runtime hook: full path of the backing file for the current game id.</summary>
        internal static string StoragePath
        {
            get { return Path.Combine(_storageDirectory, SanitizeFileName(_gameId) + ".prefs.json"); }
        }

        public static int GetInt(string key)
        {
            return GetInt(key, 0);
        }

        public static int GetInt(string key, int defaultValue)
        {
            lock (_sync)
            {
                Entry e = Find(key, "i");
                int v;
                return e != null && int.TryParse(e.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : defaultValue;
            }
        }

        public static float GetFloat(string key)
        {
            return GetFloat(key, 0f);
        }

        public static float GetFloat(string key, float defaultValue)
        {
            lock (_sync)
            {
                Entry e = Find(key, "f");
                float v;
                return e != null && float.TryParse(e.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : defaultValue;
            }
        }

        public static string GetString(string key)
        {
            return GetString(key, string.Empty);
        }

        public static string GetString(string key, string defaultValue)
        {
            lock (_sync)
            {
                Entry e = Find(key, "s");
                return e != null ? e.Value : defaultValue;
            }
        }

        public static void SetInt(string key, int value)
        {
            Put(key, "i", value.ToString(CultureInfo.InvariantCulture));
        }

        public static void SetFloat(string key, float value)
        {
            Put(key, "f", value.ToString("R", CultureInfo.InvariantCulture));
        }

        public static void SetString(string key, string value)
        {
            if (value == null) throw new ArgumentNullException("value");
            Put(key, "s", value);
        }

        public static bool HasKey(string key)
        {
            lock (_sync) { return Load().ContainsKey(key ?? string.Empty); }
        }

        public static void DeleteKey(string key)
        {
            lock (_sync) { Load().Remove(key ?? string.Empty); }
        }

        public static void DeleteAll()
        {
            lock (_sync) { Load().Clear(); }
        }

        /// <summary>Writes all values to the backing file.</summary>
        public static void Save()
        {
            lock (_sync)
            {
                Dictionary<string, Entry> data = Load();
                string path = StoragePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(data));
                File.Move(tmp, path, true);
            }
        }

        private static void Put(string key, string type, string value)
        {
            if (key == null) throw new ArgumentNullException("key");
            lock (_sync)
            {
                Load()[key] = new Entry { Type = type, Value = value };
            }
        }

        // Caller must hold _sync.
        private static Entry Find(string key, string type)
        {
            if (key == null) return null;
            Entry e;
            return Load().TryGetValue(key, out e) && e.Type == type ? e : null;
        }

        // Caller must hold _sync.
        private static Dictionary<string, Entry> Load()
        {
            if (_data != null) return _data;
            _data = new Dictionary<string, Entry>(StringComparer.Ordinal);
            try
            {
                string path = StoragePath;
                if (File.Exists(path))
                {
                    Dictionary<string, Entry> stored = JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(path));
                    if (stored != null) _data = stored;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
            {
                // Corrupt or unreadable prefs file: start empty rather than crash the game.
                Debug.LogWarning("PlayerPrefs: could not read storage, starting empty: " + ex.Message);
            }
            return _data;
        }

        private static string SanitizeFileName(string id)
        {
            char[] chars = id.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (!(char.IsLetterOrDigit(chars[i]) || chars[i] == '-' || chars[i] == '_' || chars[i] == '.'))
                    chars[i] = '_';
            }
            return new string(chars);
        }
    }
}
