using System;
using System.Collections.Generic;

namespace WarOfNyx.Core.Progression
{
    /// <summary>
    /// The player's progression on this device: total XP, the badge shown beside the callsign, and the match ids whose
    /// rewards were already granted (posting the same result twice changes nothing). Plain data for JSON; versioned so
    /// older saves migrate forward. Offline practice and online play are kept apart by the results that feed it.
    /// </summary>
    [Serializable]
    public sealed class PlayerProfile
    {
        public const int CurrentVersion = 1;

        public int version = CurrentVersion;
        public long xp;
        public string equippedBadge = string.Empty;
        public List<string> rewardedMatches = new List<string>();

        public LevelProgress Level => LevelTable.Progress(xp);

        /// <summary>Repairs a loaded profile (missing lists, negative XP) and brings it to the current version.</summary>
        public void Sanitize()
        {
            if (xp < 0)
                xp = 0;
            equippedBadge ??= string.Empty;
            rewardedMatches ??= new List<string>();
            if (version < 1)
                version = 1;
            version = CurrentVersion;
        }
    }
}
