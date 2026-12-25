using System;

namespace WarOfNyx.Core.Movement
{
    /// <summary>
    /// Deterministic movement state machine (master spec section 8): Standing, Crouching, Sliding, Airborne and
    /// Rolling. It turns (previous state, command, ground facts, dt) into the next state and the velocity the
    /// physics layer should try to apply.
    ///
    /// Collision is NOT handled here. The caller moves a capsule (Unity CharacterController now, a Fusion KCC
    /// online) by <see cref="MovementState.VelocityX"/>, <see cref="MovementState.StepVelocityY"/> and
    /// <see cref="MovementState.VelocityZ"/> for dt, then feeds back what actually happened via
    /// <see cref="ApplyCollisionResult"/>. Keeping this pure lets the same code run on the dedicated server, in
    /// client prediction, in the offline simulation and in unit tests.
    ///
    /// Each step runs in a fixed order so states can't fight each other:
    ///   1 timers → 2 ground enter/leave → 3 roll end / start → 4 crouch/slide input → 5 slide end → 6 jump
    ///   → 7 sprint → 8 horizontal velocity → 9 vertical velocity
    ///
    /// Feel: each pace (walk, jog, sprint, crouch) has its own acceleration and a gentler braking, so speed
    /// carries briefly when the stick is released; strafing changes speed a little slower; the jump is defined by
    /// height and time to apex (gravity follows) and integrated exactly; a hard landing costs control for a
    /// moment. The dodge-roll covers a fixed distance over a fixed time with an exact displacement profile (fast
    /// start, slowing into the recovery), so its travel does not depend on the tick rate.
    /// </summary>
    public static class MovementModel
    {
        /// <summary>Roll speed profile: v(u) = A − B·u over u ∈ [0,1] (average 1): a fast tuck that slows into the get-up.</summary>
        private const float RollStartFactor = 1.6f;
        private const float RollEndFactor = 0.4f;

        public static MovementState Step(MovementState previous, in MovementCommand command, in GroundInfo ground,
            MovementSettings settings, float dt)
        {
            if (settings == null)
                throw new ArgumentNullException(nameof(settings));

            var s = previous;
            s.JumpedThisStep = false;
            s.LandedThisStep = false;
            s.SlideStartedThisStep = false;
            s.RollStartedThisStep = false;
            s.RollEndedThisStep = false;
            s.Yaw = command.Yaw;

            if (dt <= 0f)
                return s;

            float verticalBefore = s.VelocityY;

            // 1. Timers and buffered input
            s.SlideCooldownRemaining = MathF.Max(0f, s.SlideCooldownRemaining - dt);
            s.CoyoteTimeRemaining = MathF.Max(0f, s.CoyoteTimeRemaining - dt);
            s.JumpBufferRemaining = MathF.Max(0f, s.JumpBufferRemaining - dt);
            s.RollCooldownRemaining = MathF.Max(0f, s.RollCooldownRemaining - dt);
            s.RollRecoveryRemaining = MathF.Max(0f, s.RollRecoveryRemaining - dt);
            s.LandingRecoveryRemaining = MathF.Max(0f, s.LandingRecoveryRemaining - dt);
            if (command.JumpPressed && s.Mode != LocomotionMode.Rolling)
                s.JumpBufferRemaining = settings.jumpBufferTime;

            ReadMoveInput(command, settings, out float inputX, out float inputZ, out float inputMagnitude, out float forwardFraction);

            // 2. Ground enter / leave
            if (s.Mode == LocomotionMode.Airborne)
            {
                if (ground.IsGrounded && s.VelocityY <= 0f)
                {
                    s.Mode = s.CrouchToggled ? LocomotionMode.Crouching : LocomotionMode.Standing;
                    s.LandedThisStep = true;
                    s.LandingImpact = MathF.Max(0f, -verticalBefore);
                    s.LandingRecoveryRemaining = settings.LandingRecovery(s.LandingImpact);
                }
            }

            if (s.Mode != LocomotionMode.Airborne)
            {
                if (ground.IsGrounded)
                    s.CoyoteTimeRemaining = settings.coyoteTime;
                else if (s.CoyoteTimeRemaining <= 0f)
                {
                    // Off a ledge: fall with the current horizontal speed (a roll keeps its momentum).
                    if (s.Mode == LocomotionMode.Rolling)
                        EndRoll(ref s, settings, toAirborne: true, canStand: true);
                    s.Mode = LocomotionMode.Airborne;
                    s.SlideTimeRemaining = 0f;
                }
            }

            // 3. Roll: finish a running one, or start one (grounded, standing or crouched, not in cooldown)
            if (s.Mode == LocomotionMode.Rolling && (s.RollElapsed >= settings.rollDuration || s.RollBlocked))
                EndRoll(ref s, settings, toAirborne: false, canStand: ground.CanStand);
            else if (command.RollPressed && CanStartRoll(s, ground))
                StartRoll(ref s, settings, inputX, inputZ, inputMagnitude, command.Yaw);

            bool rolling = s.Mode == LocomotionMode.Rolling;

            // 4. Crouch toggle / slide request (not during a roll)
            if (!rolling)
            {
                bool slideRequested = command.SlidePressed;
                if (command.CrouchPressed)
                {
                    if (s.Mode == LocomotionMode.Standing && s.IsSprinting && settings.crouchWhileSprintingSlides)
                        slideRequested = true;
                    else if (s.Mode != LocomotionMode.Sliding)
                        s.CrouchToggled = !s.CrouchToggled;
                }

                if (slideRequested && CanStartSlide(s, ground, settings))
                    StartSlide(ref s, settings);

                switch (s.Mode)
                {
                    case LocomotionMode.Standing when s.CrouchToggled:
                        s.Mode = LocomotionMode.Crouching;
                        break;
                    case LocomotionMode.Crouching when !s.CrouchToggled && ground.CanStand:
                        s.Mode = LocomotionMode.Standing;
                        break;
                }
            }

            // 5. Slide end
            if (s.Mode == LocomotionMode.Sliding && !s.SlideStartedThisStep)
            {
                s.SlideTimeRemaining -= dt;
                if (s.SlideTimeRemaining <= 0f)
                {
                    s.SlideTimeRemaining = 0f;
                    s.Mode = ground.CanStand && !s.CrouchToggled ? LocomotionMode.Standing : LocomotionMode.Crouching;
                }
            }

            // 6. Jump (grounded or within coyote time; needs headroom when crouched/sliding; not mid-roll)
            if (s.JumpBufferRemaining > 0f && s.Mode != LocomotionMode.Airborne && s.Mode != LocomotionMode.Rolling
                && s.CoyoteTimeRemaining > 0f && (!s.IsLowStance || ground.CanStand))
            {
                s.Mode = LocomotionMode.Airborne;
                s.VelocityY = settings.JumpVelocity;
                s.JumpBufferRemaining = 0f;
                s.CoyoteTimeRemaining = 0f;
                s.SlideTimeRemaining = 0f;
                s.CrouchToggled = false;
                s.JumpedThisStep = true;
            }

            // 7. Sprint: only standing, moving mostly forward, not aiming, not recovering from a roll
            s.IsSprinting = s.Mode == LocomotionMode.Standing && command.SprintHeld && !command.AimHeld
                            && s.RollRecoveryRemaining <= 0f
                            && inputMagnitude > 0f && forwardFraction >= settings.sprintForwardThreshold;

            // 8. Horizontal velocity
            switch (s.Mode)
            {
                case LocomotionMode.Standing:
                case LocomotionMode.Crouching:
                {
                    bool crouched = s.Mode == LocomotionMode.Crouching;
                    float speed = crouched ? settings.crouchSpeed : s.IsSprinting ? settings.sprintSpeed : settings.walkSpeed;
                    if (command.SpeedMultiplier > 0f)
                        speed *= command.SpeedMultiplier;
                    if (command.AimHeld)
                        speed *= settings.aimSpeedMultiplier;
                    if (s.RollRecoveryRemaining > 0f)
                        speed *= settings.rollRecoverySpeedScale;
                    if (s.LandingRecoveryRemaining > 0f)
                        speed *= settings.landingRecoverySpeedScale;

                    float targetX = inputX * speed;
                    float targetZ = inputZ * speed;
                    float targetSpeed = speed * inputMagnitude;
                    float current = s.HorizontalSpeed;
                    bool speedingUp = targetSpeed > current + 1e-4f;
                    float rate = GaitRate(settings, crouched, speedingUp, current, targetSpeed);

                    // Strafing (velocity change across the facing) is a little slower than along it.
                    YawToBasis(command.Yaw, out float fx, out float fz, out float rx, out float rz);
                    float dvx = targetX - s.VelocityX, dvz = targetZ - s.VelocityZ;
                    float dvLength = MathF.Sqrt(dvx * dvx + dvz * dvz);
                    if (dvLength > 1e-5f)
                    {
                        float across = MathF.Abs(dvx * rx + dvz * rz) / dvLength;
                        rate *= 1f - (1f - settings.strafeAccelerationScale) * across;
                    }
                    MoveTowards(ref s.VelocityX, ref s.VelocityZ, targetX, targetZ, rate * dt);
                    break;
                }
                case LocomotionMode.Sliding:
                {
                    float t = 1f - s.SlideTimeRemaining / MathF.Max(settings.slideDuration, 0.0001f);
                    float speed = Lerp(settings.slideStartSpeed, settings.slideEndSpeed, Clamp01(t));
                    s.VelocityX = s.SlideDirX * speed;
                    s.VelocityZ = s.SlideDirZ * speed;
                    break;
                }
                case LocomotionMode.Rolling:
                {
                    // Exact displacement profile: the distance covered this step is the profile's integral over
                    // [elapsed, elapsed + dt], so the whole roll covers rollDistance at any tick rate.
                    float duration = MathF.Max(settings.rollDuration, 0.05f);
                    float u0 = Clamp01(s.RollElapsed / duration);
                    float u1 = Clamp01((s.RollElapsed + dt) / duration);
                    float speed = settings.rollDistance * (RollProfile(u1) - RollProfile(u0)) / dt;
                    s.VelocityX = s.RollDirX * speed;
                    s.VelocityZ = s.RollDirZ * speed;
                    s.RollElapsed += dt;
                    break;
                }
                case LocomotionMode.Airborne:
                {
                    // Air control: steer toward the input, never faster than walking or the take-off speed.
                    if (inputMagnitude > 0f)
                    {
                        float maxSpeed = MathF.Max(settings.walkSpeed, s.HorizontalSpeed);
                        MoveTowards(ref s.VelocityX, ref s.VelocityZ, inputX * maxSpeed, inputZ * maxSpeed,
                            settings.airAcceleration * dt);
                    }
                    break;
                }
            }

            // 9. Vertical velocity (the move uses the average over the step: an exact arc at any tick rate)
            if (s.Mode == LocomotionMode.Airborne || !ground.IsGrounded)
            {
                float start = s.VelocityY;
                s.VelocityY -= settings.Gravity * dt;
                if (s.VelocityY < -settings.terminalFallSpeed)
                    s.VelocityY = -settings.terminalFallSpeed;
                s.StepVelocityY = (start + s.VelocityY) * 0.5f;
            }
            else
            {
                s.VelocityY = -settings.groundStickSpeed;
                s.StepVelocityY = s.VelocityY;
            }

            return s;
        }

        /// <summary>Fraction of the roll distance covered after fraction <paramref name="u"/> of its duration.</summary>
        public static float RollProfile(float u) => RollStartFactor * u - (RollStartFactor - RollEndFactor) * 0.5f * u * u;

        /// <summary>
        /// Acceleration (speeding up) or braking (slowing down), m/s², for the pace being reached or left: up to jog
        /// speed at the walk or jog rate, beyond it (sprinting) at the slower sprint rate; braking from a sprint is
        /// the gentlest, so a released sprint coasts about 1.5 m.
        /// </summary>
        private static float GaitRate(MovementSettings settings, bool crouched, bool speedingUp, float current, float target)
        {
            if (crouched)
                return speedingUp ? settings.crouchAcceleration : settings.crouchBraking;
            if (speedingUp)
            {
                if (current >= settings.walkSpeed - 0.05f && target > settings.walkSpeed + 0.05f)
                    return settings.sprintAcceleration;
                return target <= settings.walkGaitSpeed ? settings.walkAcceleration : settings.jogAcceleration;
            }
            if (current > settings.walkSpeed + 0.05f)
                return settings.sprintBraking;
            return current <= settings.walkGaitSpeed ? settings.walkBraking : settings.jogBraking;
        }

        /// <summary>
        /// Called after the physics layer moved the capsule. Replaces the intended velocity with what really
        /// happened, so speed doesn't keep building against walls or ceilings; a roll that runs into something ends.
        /// </summary>
        public static void ApplyCollisionResult(ref MovementState state, float actualVelocityX, float actualVelocityZ, bool hitCeiling)
        {
            // Only ever reduce horizontal speed (collision can block, not accelerate).
            // Small losses (stairs, step-offset climbs, slope projection) are ignored so movement
            // doesn't feel sticky; only a real block (more than 10 % lost) feeds back.
            float intended = state.HorizontalSpeed;
            float actual = MathF.Sqrt(actualVelocityX * actualVelocityX + actualVelocityZ * actualVelocityZ);
            if (actual < intended * 0.9f - 0.01f)
            {
                state.VelocityX = actualVelocityX;
                state.VelocityZ = actualVelocityZ;
                if (state.Mode == LocomotionMode.Sliding && actual < 0.5f)
                    state.SlideTimeRemaining = 0f; // slid into a wall: end the slide next step
                if (state.Mode == LocomotionMode.Rolling && actual < intended * 0.25f)
                    state.RollBlocked = true; // rolled into a wall: get up instead of tumbling in place
            }

            if (hitCeiling && state.VelocityY > 0f)
                state.VelocityY = 0f;
        }

        /// <summary>Capsule height for the current stance.</summary>
        public static float CapsuleHeight(in MovementState state, MovementSettings settings) =>
            state.IsLowStance ? settings.crouchHeight : settings.standingHeight;

        /// <summary>World-space unit vectors for a yaw angle (Unity convention: 0° = +Z, 90° = +X).</summary>
        public static void YawToBasis(float yawDegrees, out float forwardX, out float forwardZ, out float rightX, out float rightZ)
        {
            float rad = yawDegrees * (MathF.PI / 180f);
            forwardX = MathF.Sin(rad);
            forwardZ = MathF.Cos(rad);
            rightX = forwardZ;
            rightZ = -forwardX;
        }

        private static bool CanStartRoll(in MovementState s, in GroundInfo ground) =>
            (s.Mode == LocomotionMode.Standing || s.Mode == LocomotionMode.Crouching)
            && ground.IsGrounded
            && s.RollCooldownRemaining <= 0f;

        private static void StartRoll(ref MovementState s, MovementSettings settings, float inputX, float inputZ, float inputMagnitude, float yaw)
        {
            float dx = inputX, dz = inputZ;
            float length = MathF.Sqrt(dx * dx + dz * dz);
            if (inputMagnitude <= 0f || length < 1e-4f)
            {
                YawToBasis(yaw, out dx, out dz, out _, out _); // neutral stick: roll the way you face
                length = 1f;
            }
            s.RollDirX = dx / length;
            s.RollDirZ = dz / length;
            s.RollElapsed = 0f;
            s.RollBlocked = false;
            s.Mode = LocomotionMode.Rolling;
            s.IsSprinting = false;
            s.SlideTimeRemaining = 0f;
            s.LandingRecoveryRemaining = 0f; // rolling out of a landing absorbs it
            s.JumpBufferRemaining = 0f;
            // A long cooldown while rolling: further taps (or a duplicated input) can never restart the roll.
            s.RollCooldownRemaining = float.MaxValue;
            s.RollStartedThisStep = true;
        }

        private static void EndRoll(ref MovementState s, MovementSettings settings, bool toAirborne, bool canStand)
        {
            s.RollEndedThisStep = true;
            s.RollBlocked = false;
            s.RollRecoveryRemaining = toAirborne ? 0f : settings.rollRecovery;
            s.RollCooldownRemaining = settings.rollRecovery + settings.rollCooldown;
            if (!toAirborne)
            {
                // No headroom (rolled under a low ceiling): come up crouched; step 4 stands up once there is room
                // (the player's crouch toggle is left as it was).
                s.Mode = canStand && !s.CrouchToggled ? LocomotionMode.Standing : LocomotionMode.Crouching;
            }
        }

        private static bool CanStartSlide(in MovementState s, in GroundInfo ground, MovementSettings settings) =>
            s.Mode == LocomotionMode.Standing
            && ground.IsGrounded
            && s.SlideCooldownRemaining <= 0f
            && s.HorizontalSpeed >= settings.slideMinEntrySpeed;

        private static void StartSlide(ref MovementState s, MovementSettings settings)
        {
            float speed = s.HorizontalSpeed;
            s.SlideDirX = s.VelocityX / speed;
            s.SlideDirZ = s.VelocityZ / speed;
            s.Mode = LocomotionMode.Sliding;
            s.SlideTimeRemaining = settings.slideDuration;
            s.SlideCooldownRemaining = settings.slideDuration + settings.slideCooldown;
            s.IsSprinting = false;
            s.SlideStartedThisStep = true;
        }

        /// <summary>Converts the local stick to a world direction scaled by stick magnitude (0..1).</summary>
        private static void ReadMoveInput(in MovementCommand command, MovementSettings settings,
            out float worldX, out float worldZ, out float magnitude, out float forwardFraction)
        {
            float x = command.MoveX;
            float y = command.MoveY;
            if (float.IsNaN(x) || float.IsInfinity(x)) x = 0f;
            if (float.IsNaN(y) || float.IsInfinity(y)) y = 0f;

            magnitude = MathF.Sqrt(x * x + y * y);
            if (magnitude < settings.inputDeadzone)
            {
                worldX = worldZ = magnitude = forwardFraction = 0f;
                return;
            }

            if (magnitude > 1f)
            {
                x /= magnitude;
                y /= magnitude;
                magnitude = 1f;
            }

            forwardFraction = y / magnitude;
            YawToBasis(command.Yaw, out float fx, out float fz, out float rx, out float rz);
            worldX = rx * x + fx * y;
            worldZ = rz * x + fz * y;

            // Outside-circle instability: bend the direction sideways, keep the length (no speed change).
            float wobble = command.LateralWobble;
            if (wobble != 0f && !float.IsNaN(wobble) && !float.IsInfinity(wobble))
            {
                wobble = Math.Clamp(wobble, -0.25f, 0.25f);
                float bentX = worldX + worldZ * wobble;
                float bentZ = worldZ - worldX * wobble;
                float norm = 1f / MathF.Sqrt(1f + wobble * wobble);
                worldX = bentX * norm;
                worldZ = bentZ * norm;
            }
        }

        private static void MoveTowards(ref float x, ref float z, float targetX, float targetZ, float maxDelta)
        {
            float dx = targetX - x;
            float dz = targetZ - z;
            float distance = MathF.Sqrt(dx * dx + dz * dz);
            if (distance <= maxDelta || distance < 1e-6f)
            {
                x = targetX;
                z = targetZ;
                return;
            }

            x += dx / distance * maxDelta;
            z += dz / distance * maxDelta;
        }

        private static float Lerp(float a, float b, float t) => a + (b - a) * t;

        private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }
}
