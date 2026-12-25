using NUnit.Framework;
using WarOfNyx.Core.Progression;

namespace WarOfNyx.Tests
{
    public sealed class ProgressionTests
    {
        [Test]
        public void LevelOneStartsAtZero_AndTheFirstStepIs400()
        {
            Assert.AreEqual(1, LevelTable.LevelFor(0));
            Assert.AreEqual(1, LevelTable.LevelFor(399));
            Assert.AreEqual(2, LevelTable.LevelFor(400));
            Assert.AreEqual(0, LevelTable.TotalXpFor(1));
            Assert.AreEqual(400, LevelTable.TotalXpFor(2));
            Assert.AreEqual(400 + 520, LevelTable.TotalXpFor(3));
        }

        [Test]
        public void EachLevelNeedsMoreThanTheLast_UpToTheCap()
        {
            for (int level = 1; level < LevelTable.MaxLevel - 1; level++)
                Assert.Greater(LevelTable.XpToNext(level + 1), LevelTable.XpToNext(level));
            Assert.AreEqual(0, LevelTable.XpToNext(LevelTable.MaxLevel));
            Assert.AreEqual(LevelTable.MaxLevel, LevelTable.LevelFor(long.MaxValue / 4));
        }

        [Test]
        public void LevelForAndTotalXpAgreeAtEveryBoundary()
        {
            for (int level = 1; level <= LevelTable.MaxLevel; level++)
            {
                long at = LevelTable.TotalXpFor(level);
                Assert.AreEqual(level, LevelTable.LevelFor(at), $"exactly at level {level}");
                if (level > 1)
                    Assert.AreEqual(level - 1, LevelTable.LevelFor(at - 1), $"one XP short of level {level}");
            }
        }

        [Test]
        public void TheTopArmoryGateIsAboutSixtyThousandXp()
        {
            Assert.AreEqual(60320, LevelTable.TotalXpFor(30));
        }

        [Test]
        public void ProgressSplitsXpIntoTheCurrentLevel()
        {
            var p = LevelTable.Progress(400 + 260);
            Assert.AreEqual(2, p.Level);
            Assert.AreEqual(260, p.Into);
            Assert.AreEqual(520, p.Needed);
            Assert.AreEqual(0.5f, p.Fraction, 1e-4f);
            var capped = LevelTable.Progress(LevelTable.TotalXpFor(LevelTable.MaxLevel) + 5000);
            Assert.AreEqual(LevelTable.MaxLevel, capped.Level);
            Assert.AreEqual(1f, capped.Fraction);
        }

        [Test]
        public void ProfileSanitizeRepairsOldOrBrokenSaves()
        {
            var p = new PlayerProfile { version = 0, xp = -50, equippedBadge = null, rewardedMatches = null };
            p.Sanitize();
            Assert.AreEqual(PlayerProfile.CurrentVersion, p.version);
            Assert.AreEqual(0, p.xp);
            Assert.AreEqual(string.Empty, p.equippedBadge);
            Assert.IsNotNull(p.rewardedMatches);
            Assert.AreEqual(1, p.Level.Level);
        }
    }
}
