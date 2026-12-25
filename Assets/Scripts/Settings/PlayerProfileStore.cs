using System;
using UnityEngine;
using WarOfNyx.Core.Progression;

namespace WarOfNyx.Settings
{
    /// <summary>
    /// Saves the player's progression (<see cref="PlayerProfile"/>) on this device as JSON in PlayerPrefs. Unreadable
    /// saves reset with a warning instead of breaking the menu; older versions are migrated by
    /// <see cref="PlayerProfile.Sanitize"/>. Display and local unlocks only: nothing here is trusted by a server.
    /// </summary>
    public static class PlayerProfileStore
    {
        private const string PrefsKey = "won.profile.v1";
        private static PlayerProfile _cache;

        public static event Action<PlayerProfile> Changed;

        public static PlayerProfile Load()
        {
            if (_cache != null)
                return _cache;
            try
            {
                string json = PlayerPrefs.GetString(PrefsKey, string.Empty);
                _cache = string.IsNullOrEmpty(json) ? new PlayerProfile() : JsonUtility.FromJson<PlayerProfile>(json) ?? new PlayerProfile();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[WarOfNyx] Profile was unreadable and has been reset: {e.Message}");
                _cache = new PlayerProfile();
            }
            _cache.Sanitize();
            return _cache;
        }

        public static void Save()
        {
            var profile = Load();
            profile.Sanitize();
            PlayerPrefs.SetString(PrefsKey, JsonUtility.ToJson(profile));
            PlayerPrefs.Save();
            Changed?.Invoke(profile);
        }

        /// <summary>Forgets the cached copy (tests, or after another process wrote the prefs).</summary>
        public static void Reload() => _cache = null;
    }
}
