using System;

namespace WarOfNyx.Core.Movement
{
    /// <summary>
    /// Tunable movement values (master spec section 8). Serializable so Unity can edit it inside
    /// a ScriptableObject (MovementConfig), while staying engine-independent for tests, the
    /// Fusion server and the offline simulation. All values are starting points [T].
    /// </summary>
    [Serializable]
    public sealed class MovementSettings
    {
        // Speeds (m/s). Analog stick magnitude scales the target, so a light push is a slow walk.
        public float walkSpeed = 4f;
        public float sprintSpeed = 6.5f;
        public float crouchSpeed = 2.5f;
        public float aimSpeedMultiplier = 0.75f;

        /// <summary>Sprint needs this much of the input pointing forward (0..1 of the normalized stick).</summary>
        public float sprintForwardThreshold = 0.5f;
        public float inputDeadzone = 0.1f;

        // Acceleration (m/s²). Legacy single rates: no longer used by the model (kept for old config assets).
        public float groundAcceleration = 40f;
        public float groundDeceleration = 50f;
        /// <summary>Air steering (m/s²): how quickly the stick can bend a jump. Low, so a jump commits you.</summary>
        public float airAcceleration = 7f;

        // Gaits: how quickly each pace is gained and lost. Braking is gentler than acceleration, so speed carries for
        // a moment when the stick is released (most from a sprint: about 1.5 m to a stop).
        /// <summary>Target speeds at or below this are a walk (walk key, light stick push); above it a jog.</summary>
        public float walkGaitSpeed = 2.2f;
        public float walkAcceleration = 16f;
        public float walkBraking = 20f;
        public float jogAcceleration = 22f;
        public float jogBraking = 18f;
        /// <summary>Applies above jog speed: building up to a sprint takes about a quarter of a second more.</summary>
        public float sprintAcceleration = 9f;
        public float sprintBraking = 14f;
        public float crouchAcceleration = 12f;
        public float crouchBraking = 16f;
        /// <summary>Changes of speed across the facing (strafing) are this much slower than along it.</summary>
        public float strafeAccelerationScale = 0.8f;

        // Vertical
        /// <summary>Legacy gravity, used only when <see cref="jumpApexTime"/> is 0.</summary>
        public float gravity = 20f;
        public float jumpHeight = 1.5f;
        /// <summary>Seconds from take-off to the top of a jump. With <see cref="jumpHeight"/> it sets gravity: g = 2h / t².</summary>
        public float jumpApexTime = 0.39f;
        public float terminalFallSpeed = 40f;
        /// <summary>Small downward speed while grounded so the capsule stays glued to slopes and steps.</summary>
        public float groundStickSpeed = 2f;
        public float coyoteTime = 0.12f;
        public float jumpBufferTime = 0.12f;

        // Slide
        public float slideDuration = 0.7f;
        public float slideStartSpeed = 9f;
        public float slideEndSpeed = 2.5f;
        public float slideCooldown = 0.4f;
        /// <summary>Minimum horizontal speed to start a slide (in practice: sprinting).</summary>
        public float slideMinEntrySpeed = 5f;
        /// <summary>Pressing crouch while sprinting starts a slide (common mobile/PC convention).</summary>
        public bool crouchWhileSprintingSlides = true;

        // Landing: a hard landing costs control for a moment (none below the threshold impact speed). An ordinary jump
        // lands at about 2h/t = 7.7 m/s (a little more on a tick boundary), so the threshold sits above it: ~2 m falls.
        public float hardLandingSpeed = 9f;
        public float landingRecoveryMax = 0.35f;
        /// <summary>Speed multiplier while recovering from a landing.</summary>
        public float landingRecoverySpeedScale = 0.55f;

        // Dodge-roll (directional shoulder roll). One tap: a fixed distance over a fixed time, then a short recovery.
        public float rollDistance = 2f;
        public float rollDuration = 0.65f;
        /// <summary>After the roll: reduced speed, no sprint, no weapons, no seat entry.</summary>
        public float rollRecovery = 0.15f;
        public float rollRecoverySpeedScale = 0.6f;
        /// <summary>Earliest next roll after the previous one ends (on top of its recovery).</summary>
        public float rollCooldown = 0.2f;

        // Capsule
        public float standingHeight = 1.8f;
        public float crouchHeight = 1.15f;
        public float capsuleRadius = 0.35f;

        /// <summary>Gravity (m/s²) consistent with the jump: 2h / t² from height and time to apex.</summary>
        public float Gravity => jumpApexTime > 0f ? 2f * jumpHeight / (jumpApexTime * jumpApexTime) : gravity;

        /// <summary>Initial upward speed that reaches <see cref="jumpHeight"/>: v = 2h / t (= sqrt(2 g h)).</summary>
        public float JumpVelocity => jumpApexTime > 0f ? 2f * jumpHeight / jumpApexTime : MathF.Sqrt(2f * gravity * jumpHeight);

        /// <summary>Recovery seconds after landing at <paramref name="impactSpeed"/> m/s (0 below the hard-landing threshold).</summary>
        public float LandingRecovery(float impactSpeed)
        {
            float t = (impactSpeed - hardLandingSpeed) / MathF.Max(0.01f, hardLandingSpeed);
            return landingRecoveryMax * MathF.Max(0f, MathF.Min(1f, t));
        }

        public MovementSettings Clone() => (MovementSettings)MemberwiseClone();
    }
}
