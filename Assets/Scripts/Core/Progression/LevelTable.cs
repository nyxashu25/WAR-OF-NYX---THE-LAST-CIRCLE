using System;

namespace WarOfNyx.Core.Progression
{
    /// <summary>
    /// Player levels from total XP (engine-independent; the level-gated armory reads it). Each level needs a little more
    /// than the last: 400 XP from level 1 to 2, then +120 per level, so level 30 (the top armory gate) is about 60,000 XP
    /// and the cap is level <see cref="MaxLevel"/>. Pure arithmetic: the same XP always gives the same level.
    /// </summary>
    public static class LevelTable
    {
        public const int MaxLevel = 50;
        public const int FirstStep = 400;
        public const int StepGrowth = 120;

        /// <summary>XP needed to go from <paramref name="level"/> to the next (0 at the cap).</summary>
        public static int XpToNext(int level)
        {
            if (level < 1)
                level = 1;
            return level >= MaxLevel ? 0 : FirstStep + StepGrowth * (level - 1);
        }

        /// <summary>Total XP needed to reach <paramref name="level"/> from zero (level 1 = 0 XP).</summary>
        public static long TotalXpFor(int level)
        {
            level = Math.Max(1, Math.Min(MaxLevel, level));
            long n = level - 1;
            // Sum over k = 1..n-1 of (FirstStep + StepGrowth * (k - 1)) for the n steps below the level.
            return n * FirstStep + StepGrowth * n * (n - 1) / 2;
        }

        /// <summary>Level reached with <paramref name="xp"/> total XP (1 .. MaxLevel).</summary>
        public static int LevelFor(long xp)
        {
            if (xp <= 0)
                return 1;
            int level = 1;
            while (level < MaxLevel && xp >= TotalXpFor(level + 1))
                level++;
            return level;
        }

        /// <summary>Level, XP earned into it and XP still needed for the next (0 / 0 at the cap).</summary>
        public static LevelProgress Progress(long xp)
        {
            xp = Math.Max(0, xp);
            int level = LevelFor(xp);
            if (level >= MaxLevel)
                return new LevelProgress(level, 0, 0);
            long into = xp - TotalXpFor(level);
            return new LevelProgress(level, (int)into, XpToNext(level));
        }
    }

    public readonly struct LevelProgress
    {
        public readonly int Level;
        public readonly int Into;
        public readonly int Needed;

        public LevelProgress(int level, int into, int needed)
        {
            Level = level;
            Into = into;
            Needed = needed;
        }

        /// <summary>0..1 toward the next level (1 at the cap).</summary>
        public float Fraction => Needed <= 0 ? 1f : Into / (float)Needed;
    }
}
