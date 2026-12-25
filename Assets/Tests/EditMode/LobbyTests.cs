using NUnit.Framework;
using UnityEngine;
using WarOfNyx.Gameplay.Lobby;
using WarOfNyx.UI.Lobby;
using L = WarOfNyx.Gameplay.Lobby.BoathouseLayout;

namespace WarOfNyx.Tests
{
    /// <summary>The Tideglass Boathouse layout stays consistent (the bake and the runtime stage share these numbers).</summary>
    public sealed class LobbyTests
    {
        private static bool InsideRoom(Vector3 p) => p.x > L.MinX && p.x < L.MaxX && p.z > L.MinZ && p.z < L.MaxZ && p.y < L.RoofY(p.x);

        [Test]
        public void TheOperatorStandsOnTheApron_BesideTheSlipway()
        {
            var mark = L.OperatorMark;
            Assert.IsTrue(InsideRoom(mark + Vector3.up));
            Assert.Less(mark.x, L.SlipMinX - 0.4f, "on the concrete apron, clear of the slipway edge");
            Assert.AreEqual(0f, mark.y, 1e-4f, "on the floor");
        }

        [Test]
        public void TheCameraIsInsideAndLooksTowardTheDoorway()
        {
            Assert.IsTrue(InsideRoom(L.CameraPosition));
            var forward = (L.CameraTarget - L.CameraPosition).normalized;
            Assert.Greater(forward.z, 0.8f, "facing down the slipway toward the open doors");
            // The operator is in front of the camera and left of its centre line (centre-left framing).
            var toOperator = L.OperatorMark + Vector3.up - L.CameraPosition;
            Assert.Greater(Vector3.Dot(toOperator, forward), 2f);
            Assert.Less(Vector3.Dot(toOperator, Vector3.Cross(Vector3.up, forward)), 0f);
        }

        [Test]
        public void TheDaylightComesInThroughTheDoorway()
        {
            var travel = Quaternion.Euler(L.DaylightEuler) * Vector3.forward;
            Assert.Less(travel.y, 0f, "shines down");
            Assert.Less(travel.z, -0.8f, "from the basin into the room");
            // Traced back from the operator's chest, the light passes through the door opening.
            var chest = L.OperatorMark + Vector3.up * 1.3f;
            float t = (L.MaxZ - chest.z) / -travel.z;
            var atDoor = chest - travel * t;
            Assert.That(atDoor.x, Is.InRange(L.DoorMinX, L.DoorMaxX), "inside the doorway's width");
            Assert.That(atDoor.y, Is.InRange(0f, L.DoorTop), "under the lintel");
        }

        [Test]
        public void TheLampHangsInFrontOfTheOperatorAndInsideItsRange()
        {
            Assert.IsTrue(InsideRoom(L.LampHook));
            Assert.Less(L.LampHook.y, L.Eaves, "hangs from the truss tie beam");
            float d = Vector3.Distance(L.LampBulb, L.OperatorMark + Vector3.up * 1.4f);
            Assert.Less(d, L.LampRange * 0.5f, "its light reaches the operator's shoulder");
            Assert.Less(L.LampBulb.z, L.OperatorMark.z, "in front of the operator (toward the camera)");
        }

        [Test]
        public void TheSlipwayDipsUnderTheWaterInsideTheBoathouse()
        {
            Assert.Greater(L.SlipFloorY(L.SlipHeadZ), L.WaterY);
            Assert.Less(L.SlipFloorY(L.MaxZ), L.WaterY);
            Assert.That(L.WaterlineZ, Is.InRange(L.SlipHeadZ, L.MaxZ));
            Assert.AreEqual(L.WaterY, L.SlipFloorY(L.WaterlineZ), 1e-4f);
        }

        [Test]
        public void TheReflectionProbeBoxCoversTheRoom()
        {
            var box = L.ProbeBox;
            Assert.IsTrue(box.Contains(L.ProbeCenter));
            Assert.IsTrue(box.Contains(L.OperatorMark + Vector3.up));
            Assert.LessOrEqual(box.min.x, L.MinX + 0.01f);
            Assert.GreaterOrEqual(box.max.x, L.MaxX - 0.01f);
            Assert.LessOrEqual(box.min.z, L.MinZ + 0.01f);
            Assert.GreaterOrEqual(box.max.z, L.MaxZ - 0.01f);
        }

        [Test]
        public void SkylightsSitInTheRoof()
        {
            foreach (var s in L.Skylights)
            {
                Assert.That(s.x, Is.InRange(L.MinX + 0.7f, L.MaxX - 0.7f));
                Assert.That(L.RoofY(s.x), Is.InRange(L.Eaves, L.Ridge));
            }
            Assert.AreEqual(L.Ridge, L.RoofY(0f), 1e-4f);
            Assert.AreEqual(L.Eaves, L.RoofY(L.MaxX), 1e-4f);
        }

        [Test]
        public void TheOperatorUsesItsOwnRenderLayer()
        {
            Assert.That(L.OperatorLayer, Is.InRange(8, 31), "a user layer");
            Assert.AreNotEqual(UI.Common.UiFactory.UiLayer, L.OperatorLayer);
        }

        [Test]
        public void LobbyIconsAreDrawn()
        {
            foreach (var name in new[] { "gear", "speaker", "mute", "signal", "suit", "armory", "tag", "reset", "tidering", "left", "right" })
            {
                Assert.IsNotNull(LobbyArt.Icon(name), name);
                float coverage = LobbyArt.IconCoverage(name);
                Assert.Greater(coverage, 1f / 40f, $"{name} has a visible shape");
                Assert.Less(coverage, 0.75f, $"{name} is not a filled square");
            }
            Assert.IsNotNull(LobbyArt.Plate);
            Assert.AreNotEqual(Vector4.zero, LobbyArt.Plate.border, "plates are nine-sliced");
        }
    }
}
