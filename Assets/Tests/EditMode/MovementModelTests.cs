using NUnit.Framework;
using WarOfNyx.Core.Movement;

namespace WarOfNyx.Tests
{
    /// <summary>
    /// Movement state machine tests. A tiny fake world stands in for physics:
    /// a flat floor at y = 0 and an optional low ceiling that blocks standing up.
    /// </summary>
    public class MovementModelTests
    {
        private const float Dt = 1f / 60f;
        private const float SpeedTolerance = 0.05f;

        private MovementSettings _settings;
        private Sim _sim;

        [SetUp]
        public void SetUp()
        {
            _settings = new MovementSettings();
            _sim = new Sim(_settings);
        }

        private sealed class Sim
        {
            private readonly MovementSettings _settings;
            public MovementState State = MovementState.Initial(0f);
            public float Y;
            public float MaxY;
            public bool Grounded = true;
            public bool LowCeiling;
            /// <summary>When false the floor is gone (walked off a ledge).</summary>
            public bool FloorExists = true;

            public Sim(MovementSettings settings) => _settings = settings;

            public MovementState Step(MovementCommand cmd)
            {
                State = MovementModel.Step(State, cmd, new GroundInfo(Grounded, !LowCeiling), _settings, Dt);
                Y += State.StepVelocityY * Dt; // the model's per-step displacement (exact jump arc)
                if (FloorExists && Y <= 0f)
                {
                    Y = 0f;
                    Grounded = true;
                }
                else
                {
                    Grounded = false;
                }

                if (Y > MaxY)
                    MaxY = Y;
                return State;
            }

            public MovementState Run(MovementCommand cmd, float seconds)
            {
                int steps = (int)System.Math.Round(seconds / Dt);
                for (int i = 0; i < steps; i++)
                    Step(cmd);
                return State;
            }
        }

        private static MovementCommand Forward(bool sprint = false, bool aim = false) =>
            new MovementCommand { MoveY = 1f, SprintHeld = sprint, AimHeld = aim };

        // ------------------------------------------------------------ speeds

        [Test]
        public void WalkReachesWalkSpeed()
        {
            var s = _sim.Run(Forward(), 1f);
            Assert.AreEqual(LocomotionMode.Standing, s.Mode);
            Assert.AreEqual(4f, s.HorizontalSpeed, SpeedTolerance);
            Assert.IsFalse(s.IsSprinting);
        }

        [Test]
        public void SprintReachesSprintSpeed()
        {
            var s = _sim.Run(Forward(sprint: true), 1f);
            Assert.IsTrue(s.IsSprinting);
            Assert.AreEqual(6.5f, s.HorizontalSpeed, SpeedTolerance);
        }

        [Test]
        public void SprintRequiresMovingForward()
        {
            var s = _sim.Run(new MovementCommand { MoveY = -1f, SprintHeld = true }, 1f);
            Assert.IsFalse(s.IsSprinting);
            Assert.AreEqual(4f, s.HorizontalSpeed, SpeedTolerance);

            s = _sim.Run(new MovementCommand { MoveX = 1f, SprintHeld = true }, 1f);
            Assert.IsFalse(s.IsSprinting, "pure strafe cannot sprint");
        }

        [Test]
        public void AimingCancelsSprintAndSlowsDown()
        {
            var s = _sim.Run(Forward(sprint: true, aim: true), 1f);
            Assert.IsFalse(s.IsSprinting);
            Assert.AreEqual(4f * 0.75f, s.HorizontalSpeed, SpeedTolerance);
        }

        [Test]
        public void AnalogStickScalesSpeed()
        {
            var s = _sim.Run(new MovementCommand { MoveY = 0.5f }, 1f);
            Assert.AreEqual(2f, s.HorizontalSpeed, SpeedTolerance);
        }

        [Test]
        public void DiagonalInputIsNotFaster()
        {
            var s = _sim.Run(new MovementCommand { MoveX = 1f, MoveY = 1f }, 1f);
            Assert.AreEqual(4f, s.HorizontalSpeed, SpeedTolerance);
        }

        [Test]
        public void InputInsideDeadzoneIsIgnored()
        {
            var s = _sim.Run(new MovementCommand { MoveY = 0.05f }, 0.5f);
            Assert.AreEqual(0f, s.HorizontalSpeed, 1e-4f);
        }

        [Test]
        public void ReleasingInputStops()
        {
            _sim.Run(Forward(sprint: true), 1f);
            var s = _sim.Run(default, 0.5f);
            Assert.AreEqual(0f, s.HorizontalSpeed, 1e-4f);
        }

        [Test]
        public void YawRotatesMovement()
        {
            var s = _sim.Run(new MovementCommand { MoveY = 1f, Yaw = 90f }, 1f);
            Assert.AreEqual(4f, s.VelocityX, SpeedTolerance, "yaw 90 forward = +X");
            Assert.AreEqual(0f, s.VelocityZ, SpeedTolerance);

            s = _sim.Run(new MovementCommand { MoveX = 1f, Yaw = 0f }, 1f);
            Assert.AreEqual(4f, s.VelocityX, SpeedTolerance, "yaw 0 strafe right = +X");
        }

        [Test]
        public void InvalidInputIsSanitized()
        {
            var s = _sim.Run(new MovementCommand { MoveX = float.NaN, MoveY = float.PositiveInfinity }, 0.2f);
            Assert.IsFalse(float.IsNaN(s.VelocityX) || float.IsNaN(s.VelocityZ));
            Assert.AreEqual(0f, s.HorizontalSpeed, 1e-4f);
        }

        // ------------------------------------------------------------ crouch

        [Test]
        public void CrouchToggles()
        {
            _sim.Step(new MovementCommand { CrouchPressed = true });
            var s = _sim.Run(Forward(), 1f);
            Assert.AreEqual(LocomotionMode.Crouching, s.Mode);
            Assert.AreEqual(2.5f, s.HorizontalSpeed, SpeedTolerance);
            Assert.AreEqual(_settings.crouchHeight, MovementModel.CapsuleHeight(s, _settings));

            _sim.Step(new MovementCommand { MoveY = 1f, CrouchPressed = true });
            s = _sim.Run(Forward(), 1f);
            Assert.AreEqual(LocomotionMode.Standing, s.Mode);
            Assert.AreEqual(_settings.standingHeight, MovementModel.CapsuleHeight(s, _settings));
        }

        [Test]
        public void CannotStandUpWithoutHeadroom()
        {
            _sim.Step(new MovementCommand { CrouchPressed = true });
            _sim.LowCeiling = true;
            _sim.Step(new MovementCommand { CrouchPressed = true }); // try to stand
            var s = _sim.Run(Forward(), 0.5f);
            Assert.AreEqual(LocomotionMode.Crouching, s.Mode, "blocked by the ceiling");

            _sim.LowCeiling = false;
            s = _sim.Step(default);
            Assert.AreEqual(LocomotionMode.Standing, s.Mode, "stands automatically once there is room");
        }

        [Test]
        public void CannotJumpWithoutHeadroom()
        {
            _sim.Step(new MovementCommand { CrouchPressed = true });
            _sim.LowCeiling = true;
            var s = _sim.Step(new MovementCommand { JumpPressed = true });
            Assert.AreNotEqual(LocomotionMode.Airborne, s.Mode);
            Assert.IsFalse(s.JumpedThisStep);
        }

        // ------------------------------------------------------------ jump

        [Test]
        public void JumpReachesConfiguredHeightAndLands()
        {
            var s = _sim.Step(new MovementCommand { JumpPressed = true });
            Assert.IsTrue(s.JumpedThisStep);
            Assert.AreEqual(LocomotionMode.Airborne, s.Mode);

            bool landed = false;
            for (int i = 0; i < 120 && !landed; i++)
                landed = _sim.Step(default).LandedThisStep;

            Assert.IsTrue(landed, "landed within 2 s");
            Assert.AreEqual(1.5f, _sim.MaxY, 0.1f, "apex height");
            Assert.AreEqual(LocomotionMode.Standing, _sim.State.Mode);
        }

        [Test]
        public void NoDoubleJump()
        {
            _sim.Step(new MovementCommand { JumpPressed = true });
            _sim.Run(default, 0.2f); // rising, buffer expired
            float vy = _sim.State.VelocityY;
            var s = _sim.Step(new MovementCommand { JumpPressed = true });
            Assert.IsFalse(s.JumpedThisStep);
            Assert.Less(s.VelocityY, vy);
        }

        [Test]
        public void CoyoteTimeAllowsLateJump()
        {
            _sim.Run(Forward(), 0.5f);
            _sim.FloorExists = false; // walked off a ledge
            _sim.Run(Forward(), 0.05f);
            var s = _sim.Step(new MovementCommand { MoveY = 1f, JumpPressed = true });
            Assert.IsTrue(s.JumpedThisStep);
        }

        [Test]
        public void NoJumpAfterCoyoteTimeExpires()
        {
            _sim.Run(Forward(), 0.5f);
            _sim.FloorExists = false;
            _sim.Run(Forward(), 0.25f);
            Assert.AreEqual(LocomotionMode.Airborne, _sim.State.Mode);
            var s = _sim.Step(new MovementCommand { MoveY = 1f, JumpPressed = true });
            Assert.IsFalse(s.JumpedThisStep);
        }

        [Test]
        public void BufferedJumpFiresOnLanding()
        {
            _sim.Step(new MovementCommand { JumpPressed = true });
            // Fall until just before landing, then press jump slightly early.
            for (int i = 0; i < 200; i++)
            {
                _sim.Step(default);
                if (_sim.State.VelocityY < 0f && _sim.Y < 0.25f)
                    break;
            }

            _sim.Step(new MovementCommand { JumpPressed = true });
            bool jumpedAgain = false;
            for (int i = 0; i < 10 && !jumpedAgain; i++)
                jumpedAgain = _sim.Step(default).JumpedThisStep;
            Assert.IsTrue(jumpedAgain);
        }

        [Test]
        public void SprintMomentumIsKeptInTheAir()
        {
            _sim.Run(Forward(sprint: true), 1f);
            _sim.Step(new MovementCommand { MoveY = 1f, SprintHeld = true, JumpPressed = true });
            var s = _sim.Run(Forward(sprint: true), 0.3f);
            Assert.AreEqual(LocomotionMode.Airborne, s.Mode);
            Assert.AreEqual(6.5f, s.HorizontalSpeed, SpeedTolerance);
        }

        // ------------------------------------------------------------ slide

        [Test]
        public void SlideFromSprintLastsSlideDuration()
        {
            _sim.Run(Forward(sprint: true), 1f);
            var s = _sim.Step(new MovementCommand { MoveY = 1f, SprintHeld = true, SlidePressed = true });
            Assert.IsTrue(s.SlideStartedThisStep);
            Assert.AreEqual(LocomotionMode.Sliding, s.Mode);
            Assert.AreEqual(9f, s.HorizontalSpeed, 0.2f);
            Assert.AreEqual(_settings.crouchHeight, MovementModel.CapsuleHeight(s, _settings));

            int slideSteps = 1;
            while (_sim.Step(Forward(sprint: true)).Mode == LocomotionMode.Sliding && slideSteps < 200)
                slideSteps++;

            Assert.AreEqual(0.7f, slideSteps * Dt, 2 * Dt, "slide duration");
            Assert.AreEqual(LocomotionMode.Standing, _sim.State.Mode);
        }

        [Test]
        public void CrouchWhileSprintingStartsSlide()
        {
            _sim.Run(Forward(sprint: true), 1f);
            var s = _sim.Step(new MovementCommand { MoveY = 1f, SprintHeld = true, CrouchPressed = true });
            Assert.AreEqual(LocomotionMode.Sliding, s.Mode);
            Assert.IsFalse(s.CrouchToggled, "a slide is not a crouch toggle");
        }

        [Test]
        public void CannotSlideFromWalking()
        {
            _sim.Run(Forward(), 1f);
            var s = _sim.Step(new MovementCommand { MoveY = 1f, SlidePressed = true });
            Assert.AreNotEqual(LocomotionMode.Sliding, s.Mode);
        }

        [Test]
        public void SlideHasCooldown()
        {
            _sim.Run(Forward(sprint: true), 1f);
            _sim.Step(new MovementCommand { MoveY = 1f, SprintHeld = true, SlidePressed = true });
            while (_sim.Step(Forward(sprint: true)).Mode == LocomotionMode.Sliding) { }

            _sim.Run(Forward(sprint: true), 0.2f);
            var s = _sim.Step(new MovementCommand { MoveY = 1f, SprintHeld = true, SlidePressed = true });
            Assert.AreNotEqual(LocomotionMode.Sliding, s.Mode, "still cooling down");

            _sim.Run(Forward(sprint: true), 0.5f);
            s = _sim.Step(new MovementCommand { MoveY = 1f, SprintHeld = true, SlidePressed = true });
            Assert.AreEqual(LocomotionMode.Sliding, s.Mode, "cooldown over");
        }

        [Test]
        public void SlideEndsInCrouchUnderLowCeiling()
        {
            _sim.Run(Forward(sprint: true), 1f);
            _sim.Step(new MovementCommand { MoveY = 1f, SprintHeld = true, SlidePressed = true });
            _sim.LowCeiling = true; // slid into a tunnel
            _sim.Run(Forward(sprint: true), 1f);
            Assert.AreEqual(LocomotionMode.Crouching, _sim.State.Mode);
        }

        [Test]
        public void SlidingIntoAWallEndsTheSlide()
        {
            _sim.Run(Forward(sprint: true), 1f);
            var s = _sim.Step(new MovementCommand { MoveY = 1f, SprintHeld = true, SlidePressed = true });
            MovementModel.ApplyCollisionResult(ref s, 0f, 0f, false);
            _sim.State = s;
            s = _sim.Step(Forward(sprint: true));
            Assert.AreNotEqual(LocomotionMode.Sliding, s.Mode);
        }

        [Test]
        public void JumpCancelsSlide()
        {
            _sim.Run(Forward(sprint: true), 1f);
            _sim.Step(new MovementCommand { MoveY = 1f, SprintHeld = true, SlidePressed = true });
            var s = _sim.Step(new MovementCommand { MoveY = 1f, JumpPressed = true });
            Assert.IsTrue(s.JumpedThisStep);
            Assert.AreEqual(LocomotionMode.Airborne, s.Mode);
        }

        // ------------------------------------------------------------ collision feedback / determinism

        [Test]
        public void CollisionOnlyReducesSpeed()
        {
            var s = _sim.Run(Forward(), 1f);
            MovementModel.ApplyCollisionResult(ref s, 0f, 10f, false);
            Assert.AreEqual(4f, s.HorizontalSpeed, SpeedTolerance, "collision never adds speed");

            MovementModel.ApplyCollisionResult(ref s, 0f, 1f, false);
            Assert.AreEqual(1f, s.HorizontalSpeed, SpeedTolerance);
        }

        [Test]
        public void CeilingStopsUpwardVelocity()
        {
            var s = _sim.Step(new MovementCommand { JumpPressed = true });
            MovementModel.ApplyCollisionResult(ref s, s.VelocityX, s.VelocityZ, hitCeiling: true);
            Assert.AreEqual(0f, s.VelocityY);
        }

        [Test]
        public void SameInputsGiveIdenticalResults()
        {
            var commands = new[]
            {
                Forward(sprint: true), new MovementCommand { MoveY = 1f, SprintHeld = true, SlidePressed = true },
                new MovementCommand { MoveX = 0.3f, MoveY = 0.8f, Yaw = 33f, JumpPressed = true },
                new MovementCommand { MoveX = -1f, Yaw = 270f, CrouchPressed = true },
            };

            var a = new Sim(_settings);
            var b = new Sim(_settings);
            for (int i = 0; i < 600; i++)
            {
                var cmd = commands[(i / 37) % commands.Length];
                var sa = a.Step(cmd);
                var sb = b.Step(cmd);
                Assert.AreEqual(sa, sb, $"diverged at step {i}");
            }
        }

        // ------------------------------------------------------------ feel upgrade (2026-12): gaits, jump arc, landing, roll

        /// <summary>A flat floor with optional walls, positions integrated at any tick rate (for tick-independence checks).</summary>
        private sealed class World
        {
            private readonly MovementSettings _settings;
            private readonly float _dt;
            public MovementState State = MovementState.Initial(0f);
            public float X, Y, Z, MaxY;
            public bool Grounded = true;
            public bool LowCeiling;
            /// <summary>A wall across +Z at this distance (blocks the capsule); infinity = none.</summary>
            public float WallZ = float.PositiveInfinity;
            /// <summary>The floor ends at this Z (a ledge); beyond it the character falls.</summary>
            public float LedgeZ = float.PositiveInfinity;

            public World(MovementSettings settings, float dt)
            {
                _settings = settings;
                _dt = dt;
            }

            public MovementState Step(MovementCommand cmd)
            {
                State = MovementModel.Step(State, cmd, new GroundInfo(Grounded, !LowCeiling), _settings, _dt);
                float vx = State.VelocityX, vz = State.VelocityZ;
                float nz = Z + vz * _dt;
                if (nz > WallZ - 0.35f)
                    nz = System.Math.Max(Z, WallZ - 0.35f);
                float actualZ = (nz - Z) / _dt;
                X += vx * _dt;
                Z = nz;
                Y += State.StepVelocityY * _dt;
                bool floor = Z < LedgeZ;
                if (floor && Y <= 0f)
                {
                    Y = 0f;
                    Grounded = true;
                }
                else
                {
                    Grounded = false;
                }
                MaxY = System.Math.Max(MaxY, Y);
                MovementModel.ApplyCollisionResult(ref State, vx, actualZ, false);
                return State;
            }

            public void Run(MovementCommand cmd, float seconds)
            {
                int steps = (int)System.Math.Round(seconds / _dt);
                for (int i = 0; i < steps; i++)
                    Step(cmd);
            }
        }

        private static float RollDistance(MovementSettings settings, float dt, MovementCommand roll)
        {
            // The roll's own travel: from the tap to the step where it ends (the get-up coast after it is separate).
            var w = new World(settings, dt);
            w.Step(roll);
            for (int i = 0; i < 400 && !w.State.RollEndedThisStep; i++)
                w.Step(new MovementCommand { Yaw = roll.Yaw });
            return (float)System.Math.Sqrt(w.X * w.X + w.Z * w.Z);
        }

        [Test]
        public void RollCoversTheTunedDistance_AtAnyTickRate()
        {
            var roll = new MovementCommand { RollPressed = true };
            float at60 = RollDistance(_settings, 1f / 60f, roll);
            float at30 = RollDistance(_settings, 1f / 30f, roll);
            float at20 = RollDistance(_settings, 1f / 20f, roll);
            Assert.AreEqual(2f, at60, 0.02f, "about 2 m on flat ground");
            Assert.AreEqual(at60, at30, at60 * 0.05f, "under 5 % between 30 and 60 Hz");
            Assert.AreEqual(at60, at20, at60 * 0.05f);
        }

        [Test]
        public void RollTakesTheTunedTime_ThenRecovers()
        {
            var w = new World(_settings, Dt);
            var s = w.Step(new MovementCommand { RollPressed = true });
            Assert.AreEqual(LocomotionMode.Rolling, s.Mode);
            Assert.IsTrue(s.RollStartedThisStep);
            Assert.IsTrue(s.IsLowStance, "the roll uses the short capsule");
            int steps = 1;
            while (w.State.Mode == LocomotionMode.Rolling && steps < 200)
            {
                w.Step(default);
                steps++;
            }
            Assert.AreEqual(0.65f, (steps - 1) * Dt, 2.5f * Dt, "duration");
            Assert.IsTrue(w.State.RollEndedThisStep);
            Assert.AreEqual(LocomotionMode.Standing, w.State.Mode);
            Assert.IsTrue(w.State.IsRollingOrRecovering, "short recovery after the roll");
        }

        [Test]
        public void RollFollowsTheStick_OrTheFacingAtNeutral()
        {
            var w = new World(_settings, Dt);
            w.Step(new MovementCommand { RollPressed = true, MoveX = 1f, Yaw = 0f });
            w.Run(default, 0.7f);
            Assert.Greater(w.X, 1.9f, "rolls right with the stick");
            Assert.AreEqual(0f, w.Z, 0.01f);

            var n = new World(_settings, Dt);
            n.Step(new MovementCommand { RollPressed = true, Yaw = 180f });
            n.Run(new MovementCommand { Yaw = 180f }, 0.7f);
            Assert.Less(n.Z, -1.9f, "neutral stick rolls the way you face (yaw 180 = -Z)");
        }

        [Test]
        public void RepeatedTaps_NeverAddTravel()
        {
            var w = new World(_settings, Dt);
            for (int i = 0; i < 39; i++) // tap on every step for the whole roll
                w.Step(new MovementCommand { RollPressed = true });
            w.Run(default, 0.1f);
            Assert.AreEqual(2f, w.Z, 0.05f);
        }

        [Test]
        public void RollIntoAWall_StopsShortAndGetsUp()
        {
            var w = new World(_settings, Dt) { WallZ = 1.2f };
            w.Step(new MovementCommand { RollPressed = true });
            int steps = 1;
            while (!w.State.RollEndedThisStep && steps < 200)
            {
                w.Step(default);
                steps++;
            }
            Assert.Less(steps * Dt, 0.4f, "a blocked roll ends early (not after the full roll duration)");
            Assert.LessOrEqual(w.Z, 0.86f, "travel shortened by the wall");
            Assert.AreNotEqual(LocomotionMode.Rolling, w.State.Mode);
        }

        [Test]
        public void RollOffALedge_FallsWithItsMomentum()
        {
            var w = new World(_settings, Dt) { LedgeZ = 0.8f };
            w.Step(new MovementCommand { RollPressed = true });
            w.Run(default, 0.4f);
            Assert.AreEqual(LocomotionMode.Airborne, w.State.Mode);
            Assert.Greater(w.State.VelocityZ, 0.5f, "keeps rolling forward over the edge");
        }

        [Test]
        public void RollUnderALowCeiling_ComesUpCrouched()
        {
            var w = new World(_settings, Dt) { LowCeiling = true };
            w.Step(new MovementCommand { RollPressed = true });
            w.Run(default, 0.7f);
            Assert.AreEqual(LocomotionMode.Crouching, w.State.Mode, "no headroom: stays low");
            Assert.IsFalse(w.State.CrouchToggled, "the player's crouch toggle is untouched");
            w.Run(default, 0.5f);
            Assert.AreEqual(LocomotionMode.Crouching, w.State.Mode, "still low while the ceiling is there");
            w.LowCeiling = false;
            w.Step(default);
            Assert.AreEqual(LocomotionMode.Standing, w.State.Mode, "stands up once there is room");
        }

        [Test]
        public void RollNeedsTheGround_AndNotASlide()
        {
            var w = new World(_settings, Dt);
            w.Step(new MovementCommand { JumpPressed = true });
            w.Step(default);
            var s = w.Step(new MovementCommand { RollPressed = true });
            Assert.AreEqual(LocomotionMode.Airborne, s.Mode, "no roll in the air");

            var c = new World(_settings, Dt);
            c.Step(new MovementCommand { CrouchPressed = true });
            s = c.Step(new MovementCommand { RollPressed = true });
            Assert.AreEqual(LocomotionMode.Rolling, s.Mode, "rolls from a crouch");
        }

        [Test]
        public void NoJumpMidRoll()
        {
            var w = new World(_settings, Dt);
            w.Step(new MovementCommand { RollPressed = true });
            var s = w.Step(new MovementCommand { JumpPressed = true });
            Assert.AreEqual(LocomotionMode.Rolling, s.Mode);
            Assert.IsFalse(s.JumpedThisStep);
        }

        [Test]
        public void JumpHeightAndApexTime_MatchTheSettings_AtAnyTickRate()
        {
            foreach (float dt in new[] { 1f / 60f, 1f / 30f })
            {
                var w = new World(_settings, dt);
                w.Step(new MovementCommand { JumpPressed = true });
                float t = dt;
                float apexTime = 0f;
                float best = 0f;
                for (int i = 0; i < 200 && (w.Y > 0f || i == 0); i++)
                {
                    w.Step(default);
                    t += dt;
                    if (w.Y > best)
                    {
                        best = w.Y;
                        apexTime = t;
                    }
                }
                Assert.AreEqual(_settings.jumpHeight, w.MaxY, _settings.jumpHeight * 0.05f, $"apex height at {1f / dt:0} Hz");
                Assert.AreEqual(_settings.jumpApexTime, apexTime, dt * 1.5f, $"time to apex at {1f / dt:0} Hz");
            }
        }

        [Test]
        public void ReleasedSprint_CoastsAboutOnePointFiveMetres()
        {
            var w = new World(_settings, Dt);
            w.Run(Forward(sprint: true), 1f);
            float before = w.Z;
            w.Run(default, 1f);
            Assert.AreEqual(1.5f, w.Z - before, 0.3f, "momentum carries after the stick is released");
            Assert.AreEqual(0f, w.State.HorizontalSpeed, 1e-4f);
        }

        [Test]
        public void SprintBuildsUpAfterTheJogPace()
        {
            var w = new World(_settings, Dt);
            w.Run(Forward(sprint: true), 0.2f);
            Assert.Less(w.State.HorizontalSpeed, 4.3f, "jog pace first: the sprint builds up from there");
            w.Run(Forward(sprint: true), 0.5f);
            Assert.AreEqual(6.5f, w.State.HorizontalSpeed, SpeedTolerance);
        }

        [Test]
        public void StrafingAcceleratesSlowerThanForward()
        {
            var forward = new World(_settings, Dt);
            forward.Run(new MovementCommand { MoveY = 1f }, 0.1f);
            var strafe = new World(_settings, Dt);
            strafe.Run(new MovementCommand { MoveX = 1f }, 0.1f);
            Assert.Greater(forward.State.HorizontalSpeed, strafe.State.HorizontalSpeed + 0.2f);
        }

        [Test]
        public void HardLandings_CostControl_ScaledByImpact()
        {
            // A normal jump lands cleanly at any tick rate (it lands at ~7.7-8.1 m/s on a tick boundary).
            foreach (float dt in new[] { 1f / 60f, 1f / 30f, 1f / 20f })
            {
                var hop = new World(_settings, dt);
                hop.Step(new MovementCommand { JumpPressed = true });
                for (int i = 0; i < 400 && !hop.State.LandedThisStep; i++)
                    hop.Step(default);
                Assert.IsTrue(hop.State.LandedThisStep);
                Assert.AreEqual(0f, hop.State.LandingRecoveryRemaining, $"a normal jump lands cleanly at {1f / dt:0} Hz (impact {hop.State.LandingImpact:0.00})");
            }
            Assert.Greater(_settings.LandingRecovery(14f), _settings.LandingRecovery(10f));
            var w = new World(_settings, Dt) { Grounded = false, Y = 6f };
            w.State.Mode = LocomotionMode.Airborne;
            for (int i = 0; i < 200 && !w.State.LandedThisStep; i++)
                w.Step(default);
            Assert.IsTrue(w.State.LandedThisStep);
            Assert.Greater(w.State.LandingImpact, 10f);
            Assert.Greater(w.State.LandingRecoveryRemaining, 0f);
            w.Run(Forward(), 0.1f);
            var control = new World(_settings, Dt);
            control.Run(Forward(), 0.1f);
            Assert.Less(w.State.HorizontalSpeed, control.State.HorizontalSpeed - 0.4f, "slowed while recovering (against the same start without a landing)");
        }

        [Test]
        public void RollPressedSurvivesTheNetworkCodec()
        {
            var cmd = new MovementCommand { MoveY = 1f, RollPressed = true };
            uint bits = Core.Networking.InputCodec.PackButtons(cmd);
            var back = Core.Networking.InputCodec.Unpack(0f, 1f, 0f, 0f, bits);
            Assert.IsTrue(back.RollPressed);
            Assert.IsFalse(Core.Networking.InputCodec.Unpack(0f, 1f, 0f, 0f, Core.Networking.InputCodec.PackButtons(new MovementCommand())).RollPressed);
        }

        [Test]
        public void ZeroDeltaTimeChangesNothing()
        {
            var before = _sim.Run(Forward(sprint: true), 0.5f);
            var after = MovementModel.Step(before, Forward(sprint: true), new GroundInfo(true, true), _settings, 0f);
            Assert.AreEqual(before.VelocityX, after.VelocityX);
            Assert.AreEqual(before.VelocityZ, after.VelocityZ);
            Assert.AreEqual(before.Mode, after.Mode);
        }
    }
}
