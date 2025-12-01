using Robotnik.DriveSystem.Controllers;
using Avans.StatisticalRobot;
using Robotnik.ObstacleDetection;
using Robotnik.Internals;
using Robotnik.ControlSystems;
namespace Robotnik.DriveSystem.Core
{
    public enum Mode
    {
        Idle,
        Navigate,
        Emergency,
        Limbo
    }

    // Mode interface
    internal interface IMode : IUpdatable
    {
        void Enter();
        void Exit();
    }

    // Movement modes

    /// <summary>
    /// Represents the Idle mode where the robot's motors are stopped and the system is in a safe state.
    /// The Idle mode ensures that the robot does not move and is ready for further commands, while keeping sensors active.
    /// </summary>
    public class IdleMode(MotorController motors) : IMode
    {
        private readonly MotorController _motorController = motors ?? throw new ArgumentNullException(nameof(motors));
        public void Enter()
        {
            Robot.Motors(0, 0); // hard stop motors
            _motorController.Drive(0, 0);// ensure motors are stopped (redundant but safe)
        }
        public void Update()
        {
            // In Idle mode, nothing happens. I think...
        }

        public void Exit()
        {
            // Optional debug
            Console.WriteLine("IdleMode: Exit");
        }
    }

    /// <summary>
    /// NavigateMode: primary autonomous navigation mode with obstacle avoidance.
    /// Uses ObstacleDetectionSystem to read distances and adjusts motor commands accordingly.
    /// </summary>
    /// <param name="motors">A motor controller to manage the robot's motors.</param>
    /// <param name="sensor">An obstacle detection system to sense obstacles.</param>
    /// <param name="setMode">An action to change the robot's mode.</param> 
    /// <typeparam name="Mode">The type representing different modes of the system.</typeparam>
    public class NavigateMode(MotorController motors, ObstacleDetectionSystem sensor, Action<Mode> setMode) : IMode
    {
        private readonly MotorController _motorController = motors ?? throw new ArgumentNullException(nameof(motors));
        private readonly ObstacleDetectionSystem _obstacleDetectionSystem = sensor ?? throw new ArgumentNullException(nameof(sensor));
        private readonly Action<Mode> _setMode = setMode;

        // speed/turn targets and current (logical -100..100)
        private short _currentSpeed = 0;
        private short _targetSpeed = 0;
        private short _currentTurn = 0;
        private short _targetTurn = 0;

        private readonly Random _rng = new();

        // tuning
        private const short SmallDriveTurn = 15;
        private const int VeryCloseCm = 20;   // stop forward, turn in place
        private const int ArcDistanceCm = 40; // gentle steering while moving
        private const int msPerDegree = 6;    // tune for your robot
        private const short TurnWheelSpeed = 30;

        // avoidance "state machine"
        private bool _isAvoiding = false;

        // turning-in-place non-blocking fields
        private DateTime _turnStart;
        private int _turnDurationMs;
        private int _turnDir; // +1 clockwise, -1 ccw

        public void Enter()
        {
            // reset internal targets
            _currentSpeed = _targetSpeed = 0;
            _currentTurn = _targetTurn = 0;
            _isAvoiding = false;
        }
        public void Update()
        {
            if (_obstacleDetectionSystem == null)
            {
                throw new InvalidOperationException("NavigateMode: ObstacleDetectionSystem is null.");
            }
            // process any non-blocking avoidance actions first
            StepTurningInPlace();

            // If we're currently performing an avoid action, do not start new ones or override its motor outputs.
            if (_isAvoiding) return;

            // decision logic
            HandleObstacle(); // handles updating _targetSpeed and _targetTurn
            AcceleratedDrive(); // applies _targetSpeed/_targetTurn to motors with acceleration
        }

        public void Exit()
        {
            _motorController.Drive(0, 0); // stop motors on exit, to prevent funny accidents :)
            Console.WriteLine("NavigateMode: Exit. Pre emptively stopping motors.");
        }

        /// <summary>
        /// Smooth ramping and combine forward+turn into left/right wheel commands.
        /// Must be called every Update() tick to maintain smooth motion.
        /// </summary>
        private void AcceleratedDrive()
        {
            Console.WriteLine($"AcceleratedDrive: CurrentSpeed={_currentSpeed}, TargetSpeed={_targetSpeed}, CurrentTurn={_currentTurn}, TargetTurn={_targetTurn}");
            short step = _targetSpeed == 0 ? (short)10 : (short)5; // Brakes faster than acceleration

            // adjust current speed towards target (acceleration)
            if (_currentSpeed < _targetSpeed)
            {
                _currentSpeed = (short)Math.Min(_currentSpeed + step, _targetSpeed);
            }
            // adjust current speed towards target (braking)
            else if (_currentSpeed > _targetSpeed)
            {
                _currentSpeed = (short)Math.Max(_currentSpeed - step, _targetSpeed);
            }

            short turnStep = 5; // Turning speed step
            // adjust current turn towards target (accelerated turning)
            if (_currentTurn < _targetTurn)
            {
                _currentTurn = (short)Math.Min(_currentTurn + turnStep, _targetTurn);
            }
            // adjust current turn towards target (decelerated turning)
            else if (_currentTurn > _targetTurn)
            {
                _currentTurn = (short)Math.Max(_currentTurn - turnStep, _targetTurn);
            }
            // combine speed and turn into left/right wheel commands
            // _currentTurn can be negative, which will reverse turning direction
            int left = _currentSpeed + _currentTurn;
            int right = _currentSpeed - _currentTurn;
            // clamp to valid range
            left = Math.Clamp(left, -100, 100);
            right = Math.Clamp(right, -100, 100);

            _motorController.Drive(left, right);
        }

        private void StartTurningInPlace(int degrees, int dir)
        {
            if (_isAvoiding) return; // already turning
            // begin turning-in-place state
            _isAvoiding = true;
            _turnDir = dir >= 0 ? 1 : -1; // normalize direction (i.e. -90 ccw, +90 cw)
            _turnDurationMs = Math.Max(60, Math.Abs(degrees) * msPerDegree); // minimum 60ms, maximum based on degrees times tuning
            _turnStart = DateTime.Now;
            // set wheels to opposite signs for in-place rotation
            _motorController.Drive(_turnDir * TurnWheelSpeed, -_turnDir * TurnWheelSpeed);
            Console.WriteLine($"StartTurningInPlace: {degrees}° dir {_turnDir} dur {_turnDurationMs}ms");
        }

        private void StepTurningInPlace()
        {
            if (!_isAvoiding) return; // not in this state
            // Re-issue the turn command on every tick while in this state so the motors remain driven.
            // This prevents short single-pulse writes that can cause clicking on some drivers.
            _motorController.Drive(_turnDir * TurnWheelSpeed, -_turnDir * TurnWheelSpeed);

            // check if turn duration elapsed
            if ((DateTime.Now - _turnStart).TotalMilliseconds >= _turnDurationMs)
            {
                _motorController.Drive(0, 0);
                _isAvoiding = false;
                _turnDir = 0; // <- clear turn direction so previous value doesn't persist
                // after in-place turn, give a small forward nudge
                _targetSpeed = 20;
                _targetTurn = 0;
                Console.WriteLine("TurningInPlace complete.");
            }
        }

        /// <summary>
        /// Main obstacle handling. Does not block — it sets targets or starts non-blocking actions.
        /// This function updates _targetSpeed and _targetTurn as appropriate.
        /// </summary>
        public void HandleObstacle()
        {
            int distance = _obstacleDetectionSystem.Distance ?? 500;
            Console.WriteLine($"HandleObstacle: Distance={distance}");
            short scaled = ScaleSpeed(distance);

            // critical hardware-protection threshold -> emergency
            if (distance <= _obstacleDetectionSystem.ThresholdDistance)
            {
                Console.WriteLine($"HandleObstacle: CRITICAL distance {distance} -> EmergencyStop");
                _setMode(Mode.Emergency);
                return;
            }

            // very close -> stop forward and turn in place
            if (distance <= VeryCloseCm)
            {
                Console.WriteLine($"HandleObstacle: very close {distance} -> in-place turn");
                _targetSpeed = 0;
                // begin a timed in-place turn (random 45 or 90)
                int deg = (_rng.Next(0, 2) == 0) ? 45 : 90;
                int dir = (_rng.Next(0, 2) == 0) ? -1 : 1;
                StartTurningInPlace(deg, dir);
                return;
            }

            // closeish -> drive slowly and steer gently (arc while driving)
            if (distance < ArcDistanceCm)
            {
                _targetSpeed = scaled;
                if (_targetTurn == 0) _targetTurn = (short)(_rng.Next(0, 2) == 0 ? -SmallDriveTurn : SmallDriveTurn);
                // keep AcceleratedDrive applying combined speeds
                return;
            }

            // normal: path clear
            _targetTurn = 0;
            _targetSpeed = scaled;
        }

        public short ScaleSpeed(int distance)
        {
            if (distance <= _obstacleDetectionSystem.ThresholdDistance) return 0; // emergency stop
            if (distance < 20) return 0;       // too close, no movement
            if (distance < 50) return 15;      // very slow
            if (distance < 80) return 35;      // slow
            if (distance < 120) return 50;     // medium
            if (distance < 180) return 60;     // medium-fast
            if (distance < 250) return 70;     // fast
            if (distance < 320) return 90;     // very fast
            return 100;                         // full power
        }
    }

    // EmergencyMode: dedicated non-blocking emergency procedure (stop -> backoff -> turn -> recover -> return to Navigate)
    /// <summary>
    /// EmergencyMode: dedicated non-blocking emergency procedure (stop -> backoff -> turn -> recover -> return to Navigate).
    /// </summary>
    /// <param name="motors">Motor controller for driving the robot.</param>
    /// <param name="sensor">Obstacle detection system for sensing obstacles.</param>
    /// <param name="setMode">Action to change the current mode of the system.</param>
    /// <param name="returnTo">Mode to return to after emergency handling is complete.</param>
    /// <param name="initialDelayMs">Initial delay in milliseconds before starting the emergency procedure.</param>
    /// <typeparam name="Mode">The type representing different modes of the system.</typeparam>
    public class EmergencyMode(MotorController motors, ObstacleDetectionSystem sensor, Action<Mode> setMode, Mode returnTo = Mode.Navigate, int initialDelayMs = 700) : IMode
    {
        private readonly MotorController _motors = motors ?? throw new ArgumentNullException(nameof(motors));
        private readonly ObstacleDetectionSystem _sensor = sensor ?? throw new ArgumentNullException(nameof(sensor));
        private readonly Action<Mode> _setMode = setMode ?? throw new ArgumentNullException(nameof(setMode));
        private readonly Mode _returnToAfterSuccess = returnTo;
        private readonly int _initialDelayMs = Math.Max(0, initialDelayMs);

        private enum State { Delay, BackingOff, Turning90, CheckAfter90, Turning180, CheckAfter180, ReturnToOriginal90, Done }
        private State _state = State.Delay;
        private DateTime _stateStart;
        private int _stateDurationMs;
        private int _firstTurnDir = 1; // +1 = clockwise, -1 = ccw
        private readonly Random _rng = new();
        private const int BackOffDurationMs = 500;
        private const int BackOffSpeed = -40;
        private const int TurnDegrees90 = 90;
        private const int TurnDegrees180 = 180;
        private const int msPerDegree = 6; // Unified with NavigateMode for consistent turn behavior
        private const short TurnWheelSpeed = 40;
        private const int ObstacleCheckMargin = 8; // cm margin above threshold

        public void Enter()
        {
            Console.WriteLine("EmergencyMode: Enter — immediate stop.");
            try { _motors.Drive(0, 0); } catch { }
            _state = State.Delay;
            _stateStart = DateTime.Now;
            _stateDurationMs = _initialDelayMs;
        }

        public void Update()
        {
            int distance = _sensor.Distance ?? int.MaxValue;
            var elapsed = (DateTime.Now - _stateStart).TotalMilliseconds;

            switch (_state)
            {
                case State.Delay:
                    if (elapsed >= _stateDurationMs)
                    {
                        // start backing off
                        Console.WriteLine($"EmergencyMode: Delay elapsed ({_stateDurationMs}ms) -> BackingOff");
                        _state = State.BackingOff;
                        _stateStart = DateTime.Now;
                        _stateDurationMs = BackOffDurationMs;
                        try { _motors.Drive(BackOffSpeed, BackOffSpeed); } catch { }
                    }
                    break;

                case State.BackingOff:
                    // re-issue backoff command
                    _motors.Drive(BackOffSpeed, BackOffSpeed);
                    if (elapsed >= _stateDurationMs)
                    {
                        // finish backoff, start 90° turn in random direction
                        _motors.Drive(0, 0);
                        _firstTurnDir = (_rng.Next(0, 2) == 0) ? -1 : 1;
                        _state = State.Turning90;
                        _stateStart = DateTime.Now;
                        _stateDurationMs = Math.Max(60, TurnDegrees90 * msPerDegree);
                        Console.WriteLine($"EmergencyMode: BackOff complete -> Turning90 dir={_firstTurnDir} dur={_stateDurationMs}ms");
                        try { _motors.Drive(_firstTurnDir * TurnWheelSpeed, -_firstTurnDir * TurnWheelSpeed); } catch { }
                    }
                    break;

                case State.Turning90:
                    // re-issue 90 turn command
                    _motors.Drive(_firstTurnDir * TurnWheelSpeed, -_firstTurnDir * TurnWheelSpeed);
                    if (elapsed >= _stateDurationMs)
                    {
                        _motors.Drive(0, 0);
                        _state = State.CheckAfter90;
                        _stateStart = DateTime.Now;
                        Console.WriteLine("EmergencyMode: Turn90 complete -> checking obstacle");
                    }
                    break;

                case State.CheckAfter90:
                    // check sensor once (or allow a tiny settle time)
                    if (!IsObstructed(distance))
                    {
                        Console.WriteLine("EmergencyMode: Path clear after 90° -> resuming to " + _returnToAfterSuccess);
                        _setMode(_returnToAfterSuccess);
                        return;
                    }
                    // obstructed -> turn 180 in the opposite direction (i.e., back toward original by turning other way 180)
                    Console.WriteLine("EmergencyMode: Obstructed after 90° -> performing 180° in opposite direction");
                    _state = State.Turning180;
                    _stateStart = DateTime.Now;
                    _stateDurationMs = Math.Max(60, TurnDegrees180 * msPerDegree);
                    int secondDir = -_firstTurnDir; // opposite direction for 180
                    try { _motors.Drive(secondDir * TurnWheelSpeed, -secondDir * TurnWheelSpeed); } catch { }
                    break;

                case State.Turning180:
                    // re-issue 180 turn command
                    int secondDir2 = -_firstTurnDir;
                    _motors.Drive(secondDir2 * TurnWheelSpeed, -secondDir2 * TurnWheelSpeed);
                    if (elapsed >= _stateDurationMs)
                    {
                        _motors.Drive(0, 0);
                        _state = State.CheckAfter180;
                        _stateStart = DateTime.Now;
                        Console.WriteLine("EmergencyMode: Turn180 complete -> checking obstacle");
                    }
                    break;

                case State.CheckAfter180:
                    if (!IsObstructed(distance))
                    {
                        Console.WriteLine("EmergencyMode: Path clear after 180° -> resuming to " + _returnToAfterSuccess);
                        _setMode(_returnToAfterSuccess);
                        return;
                    }
                    // still blocked -> rotate 90° back to original orientation then go Idle
                    Console.WriteLine("EmergencyMode: Still obstructed after 180° -> returning to original and going Idle");
                    _state = State.ReturnToOriginal90;
                    _stateStart = DateTime.Now;
                    _stateDurationMs = Math.Max(60, TurnDegrees90 * msPerDegree);
                    // returning to original orientation is turning same direction as first turn (90)
                    _motors.Drive(_firstTurnDir * TurnWheelSpeed, -_firstTurnDir * TurnWheelSpeed);
                    break;

                case State.ReturnToOriginal90:
                    _motors.Drive(_firstTurnDir * TurnWheelSpeed, -_firstTurnDir * TurnWheelSpeed);
                    if (elapsed >= _stateDurationMs)
                    {
                        _motors.Drive(0, 0);
                        Console.WriteLine("EmergencyMode: Returned to original orientation -> setting Idle");
                        _setMode(Mode.Idle);
                        return;
                    }
                    break;

                default:
                    break;
            }
        }

        private bool IsObstructed(int distance)
        {
            // treat null as obstructed; allow margin
            if (distance == 0) return true;
            return distance <= (_sensor.ThresholdDistance + ObstacleCheckMargin);
        }

        public void Exit()
        {
            Console.WriteLine("EmergencyMode: Exit");
            try { _motors.Drive(0, 0); } catch { }
        }
    }

    // LimboMode: hard immediate shutdown - no updates, sensors/actuators are stopped.
    // Use Instakill -> ModeController.SetMode(Mode.Limbo)

    /// <summary>
    /// LimboMode: hard immediate shutdown - no updates, sensors/actuators are stopped.
    /// Use Instakill -> ModeController.SetMode(Mode.Limbo)
    /// </summary>
    /// <param name="motors">Motor controller for driving the robot.</param>
    /// <param name="sensors">List of sensor controls to be shut down.</param>
    /// <param name="executionerAction">Optional action to execute during the system's final moments...</param>
    /// <typeparam name="ISensorControl">Interface for sensor control implementations.</typeparam>
    public class LimboMode(MotorController motors, List<ISensorControl> sensors, Action? executionerAction) : IMode
    {
        private readonly MotorController _motors = motors;
        private readonly List<ISensorControl> _sensors = sensors;
        public readonly Action? _ExecutionerAction = executionerAction;
        public void Enter()
        {
            Console.WriteLine("LimboMode: Enter - immediate shutdown of motors & sensors.");
            const int maxRetries = 5;
            int attempt = 0;
            while (attempt < maxRetries)
            {
                try { _motors.Drive(0, 0); } catch { }
                try
                {
                    _ExecutionerAction?.Invoke(); // e.g., logging, final messages, etc.

                    // shutdown all sensors
                    foreach (var sensor in _sensors)
                    {
                        sensor.Shutdown();
                    }
                    // If we reach here, shutdown succeeded
                    break;
                }
                catch (Exception ex)
                {
                    attempt++;
                    Console.WriteLine("LimboMode: Exception during shutdown actions. Attempt " + attempt + " of " + maxRetries + ". " + ex.Message);
                    if (attempt >= maxRetries)
                    {
                        Console.WriteLine("LimboMode: Maximum shutdown attempts reached. Giving up.");
                    }
                }
            }
        }
        public void Update()
        {
            // No-op: nothing runs in Limbo.
        }
        public void Exit()
        {
            Console.WriteLine("LimboMode: Exit (should be rare).");
        }
    }

    public interface IMotorState
    {
        short LeftWheelSpeed { get; set; }
        short RightWheelSpeed { get; set; }
    }

    public class MotorState : IMotorState
    {
        public short LeftWheelSpeed { get; set; }
        public short RightWheelSpeed { get; set; }
    }
}