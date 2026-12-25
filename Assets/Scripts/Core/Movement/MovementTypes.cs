namespace WarOfNyx.Core.Movement
{
    /// <summary>The movement state machine's states. Exactly one is active at a time.</summary>
    public enum LocomotionMode
    {
        Standing = 0,
        Crouching = 1,
        Sliding = 2,
        Airborne = 3,
        /// <summary>Directional shoulder dodge-roll: a fixed, authored displacement on the ground (append-only id).</summary>
        Rolling = 4,
    }

    /// <summary>
    /// One tick of movement intent. Produced identically by the human input router
    /// (touch, keyboard/mouse, gamepad) and by AI bots, then simulated by the authority.
    /// "Pressed" fields are edges: true only on the tick the button went down.
    /// </summary>
    public struct MovementCommand
    {
        /// <summary>Local stick: X = strafe right, Y = forward. Magnitude is clamped to 1.</summary>
        public float MoveX;
        public float MoveY;

        /// <summary>Aim direction in degrees. Yaw 0 = world +Z, increasing clockwise seen from above (Unity convention).</summary>
        public float Yaw;
        public float Pitch;

        public bool SprintHeld;
        public bool AimHeld;
        public bool JumpPressed;
        public bool CrouchPressed;
        public bool SlidePressed;
        /// <summary>Dodge-roll: rolls toward the stick direction, or the facing direction at neutral.</summary>
        public bool RollPressed;

        /// <summary>
        /// Authority-applied speed multiplier (active weapon, later outside-circle effects). Set by the
        /// server/simulation after decoding input, never taken from the client. 0 or less means 1.
        /// </summary>
        public float SpeedMultiplier;

        /// <summary>
        /// Authority-applied sideways disturbance of the movement direction (outside the Nyx Circle,
        /// spec 12), as a fraction: 0.06 bends the direction about 6 % to the right. Speed is kept.
        /// Never taken from the client.
        /// </summary>
        public float LateralWobble;
    }

    /// <summary>Facts about the world that the physics layer reports before a step.</summary>
    public struct GroundInfo
    {
        public bool IsGrounded;
        /// <summary>False when there is no headroom for a standing capsule (e.g. inside a low tunnel).</summary>
        public bool CanStand;

        public GroundInfo(bool isGrounded, bool canStand)
        {
            IsGrounded = isGrounded;
            CanStand = canStand;
        }
    }

    /// <summary>
    /// Complete movement state of one character. A plain value type so it can be copied into
    /// networked state, rolled back for prediction, and compared in tests.
    /// </summary>
    public struct MovementState
    {
        public LocomotionMode Mode;

        public float VelocityX;
        public float VelocityY;
        public float VelocityZ;
        public float Yaw;

        /// <summary>The player's crouch toggle. The capsule auto-stands when it clears and there is headroom.</summary>
        public bool CrouchToggled;
        public bool IsSprinting;

        public float SlideTimeRemaining;
        public float SlideDirX;
        public float SlideDirZ;
        public float SlideCooldownRemaining;

        public float CoyoteTimeRemaining;
        public float JumpBufferRemaining;

        // Dodge-roll: time into the roll, its world direction, the recovery after it and the cooldown before the next.
        public float RollElapsed;
        public float RollDirX;
        public float RollDirZ;
        public float RollRecoveryRemaining;
        public float RollCooldownRemaining;
        /// <summary>Set by the collision feedback when the roll ran into something: it ends on the next step.</summary>
        public bool RollBlocked;

        /// <summary>Landing: reduced control for a moment after a hard landing (longer the harder the impact).</summary>
        public float LandingRecoveryRemaining;
        /// <summary>Vertical speed (m/s, positive) of the last landing: animation and audio scale with it.</summary>
        public float LandingImpact;

        /// <summary>
        /// Vertical velocity to move the capsule by during this step: the average over the step while airborne, so
        /// the jump arc (height, time to apex) is the same at any tick rate. Equal to <see cref="VelocityY"/> on the ground.
        /// </summary>
        public float StepVelocityY;

        // One-step event flags for animation, audio and VFX. Reset at the start of every step.
        public bool JumpedThisStep;
        public bool LandedThisStep;
        public bool SlideStartedThisStep;
        public bool RollStartedThisStep;
        public bool RollEndedThisStep;

        public float HorizontalSpeed => System.MathF.Sqrt(VelocityX * VelocityX + VelocityZ * VelocityZ);

        public bool IsRolling => Mode == LocomotionMode.Rolling;

        /// <summary>A roll or its recovery: weapons stay down and seats cannot be entered.</summary>
        public bool IsRollingOrRecovering => Mode == LocomotionMode.Rolling || RollRecoveryRemaining > 0f;

        /// <summary>True when the capsule should use the short (crouch) height.</summary>
        public bool IsLowStance => Mode == LocomotionMode.Crouching || Mode == LocomotionMode.Sliding || Mode == LocomotionMode.Rolling;

        public static MovementState Initial(float yaw) => new MovementState { Mode = LocomotionMode.Standing, Yaw = yaw };
    }
}
