using System.Text.Json;
using Robotnik.DriveSystem.Core;
using Avans.StatisticalRobot;
using Robotnik.ObstacleDetection;
using Robotnik.Internals;
using Robotnik.ControlSystems;

namespace Robotnik.DriveSystem.Controllers
{
    /// <summary>
    /// Mode controller (keeps original behaviour).
    /// </summary>
    public class ModeController(MotorController motorController, ObstacleDetectionSystem obstacleDetectionSystem) : IUpdatable
    {
        private IMode? _currentMode;
        private readonly MotorController _motorController = motorController;
        private readonly ObstacleDetectionSystem _obstacleDetectionSystem = obstacleDetectionSystem;


        // This delegate allows modes to request mode changes back to the controller.
        //! DO NOT CALL SETMODE IN EXIT METHODS OF MODES TO AVOID RE-ENTRANCY ISSUES!
        public void SetMode(Mode? mode, List<ISensorControl>? sensors = null, Action? executionerAction = null, RobotnikShell? shell = null)
        {
            if (mode == Mode.Limbo)
            {
                if (shell == null) throw new ArgumentNullException(nameof(shell), "RobotnikShell must be provided when setting Limbo mode.");
                if (sensors == null) throw new ArgumentNullException(nameof(sensors), "Sensor list must be provided when setting Limbo mode.");
                if (executionerAction == null) throw new ArgumentNullException(nameof(executionerAction), "Executioner action must be provided when setting Limbo mode.");
            }
            _currentMode?.Exit();
            _currentMode = mode switch
            {
                Mode.Navigate => new NavigateMode(_motorController, _obstacleDetectionSystem, mode => SetMode(mode)),
                Mode.Emergency => new EmergencyMode(_motorController, _obstacleDetectionSystem, mode => SetMode(mode)),
                Mode.Limbo => new LimboMode(_motorController, sensors ?? [_obstacleDetectionSystem], executionerAction),
                _ => new IdleMode(_motorController),
            };
            _currentMode.Enter();
        }
        public void Update()
        {
            if (_currentMode == null)
            {
                throw new InvalidOperationException("No mode set in ModeController. Call SetMode() first.");
            }
            _currentMode.Update();
        }
    }

    /// <summary>
    /// MotorController: keeps logical wheel state, converts to hardware units, applies per-wheel calibration,
    /// handles I2C IO exceptions gracefully and supports recovery probes.
    /// </summary>
    public class MotorController
    {
        private readonly IMotorState _state;
        internal WatchDog MotorWatchDog = new(800);

        private bool _hardwareAvailable = true;
        private short _lastAppliedLeft = 0;
        private short _lastAppliedRight = 0;

        public bool HardwareAvailable => _hardwareAvailable;

        public MotorController(IMotorState state)
        {
            _state = state ?? throw new ArgumentNullException(nameof(state)); // ensure state is not null
            // mark the watchdog alive immediately on construction
            try { MotorWatchDog.Kick(); }
            catch
            {
                Console.WriteLine("MotorController: watchdog kick failed on initialization.");
                MotorWatchDog = new(800); // reset watchdog
            }
        }

        /// <summary>
        /// Attempts to recover the motor hardware by sending a zero command and reinitializing controller state.
        /// </summary>
        /// <param name="attempts">The maximum number of recovery attempts to perform. Default is 3.</param>
        /// <param name="delayMs">The number of milliseconds to wait between attempts. Default is 200.</param>
        /// <remarks>
        /// On success this method:
        /// - sends a zero command to the motors,
        /// - marks hardware as available,
        /// - resets the last-applied motor values to zero,
        /// - attempts to kick the motor watchdog (exceptions from the watchdog are ignored),
        /// - logs a success message to the console.
        /// 
        /// On failure it logs a failure message and returns false. IOExceptions encountered while
        /// contacting the hardware are swallowed and cause a retry after <paramref name="delayMs"/> milliseconds.
        /// The method is synchronous and will block the calling thread for the duration of the retry loop.
        /// </remarks>
        /// <returns>true if recovery succeeded within the allowed attempts; otherwise false.</returns>
        public bool TryRecoverHardware(int attempts = 3, int delayMs = 200)
        {
            for (int i = 0; i < attempts; i++)
            {
                try
                {
                    Robot.Motors(0, 0);
                    _hardwareAvailable = true;
                    _lastAppliedLeft = 0;
                    _lastAppliedRight = 0;
                    // recovered -> kick watchdog so controller loop won't immediately declare dead
                    try { MotorWatchDog.Kick(); }
                    catch
                    {
                        Console.WriteLine("MotorController: watchdog kick failed during recovery.");
                        MotorWatchDog = new(800); // reset watchdog
                    }
                    Console.WriteLine("MotorController: hardware recovery succeeded.");
                    return true;
                }
                catch (IOException)
                {
                    Console.WriteLine($"MotorController: recovery attempt {i + 1} failed, retrying...");
                    Thread.Sleep(delayMs);
                }
            }
            Console.WriteLine("MotorController: hardware recovery failed.");
            return false;
        }

        public void Drive(int speedLeft, int speedRight) // logical -100..100 forward/back
        {
            speedLeft = Math.Clamp(speedLeft, -100, 100);
            speedRight = Math.Clamp(speedRight, -100, 100);
            // hardware expects -400..400
            _state.LeftWheelSpeed = (short)(speedLeft * 4);
            _state.RightWheelSpeed = (short)(speedRight * 4);

            if (!_hardwareAvailable)
            {
                Console.WriteLine("MotorController: hardware not available. Hardware recovery needed.");
                return;
            }

            // only send new values if they differ from last applied
            if (_state.LeftWheelSpeed != _lastAppliedLeft || _state.RightWheelSpeed != _lastAppliedRight)
            {
                try
                {
                    Robot.Motors(_state.LeftWheelSpeed, _state.RightWheelSpeed);
                    _lastAppliedLeft = _state.LeftWheelSpeed;
                    _lastAppliedRight = _state.RightWheelSpeed;
                }
                // This means there is a hardware crash, so everything is set to zero and hardware is marked as unavailable.
                catch (IOException ex)
                {
                    Console.WriteLine("MotorController: I2C write failed (Drive): " + ex.Message);
                    _hardwareAvailable = false;
                    _state.LeftWheelSpeed = 0;
                    _state.RightWheelSpeed = 0;
                    _lastAppliedLeft = 0;
                    _lastAppliedRight = 0;
                }
            }
            MotorWatchDog.Kick();
        }

        /// <summary>
        /// Causes the robot to back off by driving both wheels backward at the specified speed for the specified duration.
        /// </summary>
        /// <param name="speed">The speed at which to back off (logical 0...100, values are negated internally to indicate backward).</param>
        /// <param name="durationMs">The duration in milliseconds to back off.</param>
        public void BackOff(ushort speed = 50, ushort durationMs = 350)
        {
            Drive(-speed, -speed);
            Thread.Sleep(durationMs);
            Drive(0, 0);
        }
    }

    /// <summary>
    /// Controls the high-level drive behavior of the Robotnik platform by coordinating motor hardware,
    /// obstacle detection, and operational modes.
    /// </summary>
    /// <remarks>
    /// Responsibilities:
    /// - Owns and manages the motor state and motor controller.
    /// - Owns and updates the obstacle detection subsystem (ultrasonic sensor).
    /// - Delegates behavioral decisions to a <c>ModeController</c>.
    /// - Monitors motor hardware availability and a motor watchdog, and can initiate recovery or emergency actions.
    ///
    /// The controller encapsulates safety and recovery logic (watchdog kicking, sensor-update handling,
    /// motor hardware recovery attempts, and mode transitions to idle or emergency when necessary).
    /// It is intended to be invoked periodically via its <c>Update</c> method as part of the robot's main loop.
    /// </remarks>
    public class RobotnikDriveController : IUpdatable
    {
        private readonly IMotorState _state;
        private readonly MotorController _motorController;
        private readonly ModeController _modeController;
        private readonly ObstacleDetectionSystem _obstacleDetectionSystem;
        private const int RecoveryIntervalMs = 2000;
        private DateTime _lastRecoveryAttempt = DateTime.MinValue;

        // expose internals so shell (Program.cs) can register them as updatables
        public ObstacleDetectionSystem ObstacleDetection => _obstacleDetectionSystem;
        public ModeController ModeController => _modeController;


        /// <summary>
        /// Initializes a new instance of the RobotnikDriveController.
        /// </summary>
        /// <param name="ultrasonicPin">The GPIO/analog pin identifier used by the obstacle detection (ultrasonic) sensor.</param>
        /// <remarks>
        /// Construction actions:
        /// - Creates internal <c>MotorState</c> and <c>MotorController</c> instances.
        /// - Creates and wires an <c>ObstacleDetectionSystem</c> backed by the provided ultrasonic pin.
        /// - Creates a <c>ModeController</c> that coordinates the motor controller and obstacle detector.
        /// - Sets the initial mode on the mode controller (currently a null/default mode).
        /// - Attempts to initialize the obstacle detection hardware; initialization failures are caught and ignored
        ///   to allow the system to continue in a degraded state.
        /// - Logs an initialization message to the console.
        /// </remarks>
        public RobotnikDriveController(int ultrasonicPin, int thresholdDistance = 12, Mode initialMode = Mode.Idle)
        {
            _state = new MotorState();
            _motorController = new MotorController(_state);
            _obstacleDetectionSystem = new ObstacleDetectionSystem(ultrasonicPin, thresholdDistance);
            _modeController = new ModeController(_motorController, _obstacleDetectionSystem);

            _modeController.SetMode(initialMode);
            try { _obstacleDetectionSystem.Initialize(); }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Failed to initialize ObstacleDetectionSystem.", ex);
            }
            Console.WriteLine("RobotnikDriveController initialized.");
        }

        /// <summary>
        /// Sets the drive system's operating mode by delegating the request to the internal mode controller.
        /// </summary>
        /// <param name="mode">The target <see cref="Mode"/> to apply to the drive system.</param>
        /// <remarks>
        /// This method forwards the mode change to the underlying mode controller; any validation or state transitions are handled by that controller.
        /// </remarks>
        public void SetMode(Mode mode, List<ISensorControl>? sensors = null, Action? executionerAction = null, RobotnikShell? shell = null)
        {
            _modeController.SetMode(mode, sensors, executionerAction, shell);
        }

        /// <summary>
        /// Performs one periodic update cycle for the drive system.
        /// </summary>
        /// <remarks>
        /// The update sequence performs safety, sensor, and recovery checks before delegating decision-making:
        /// 1. Kicks the motor watchdog to indicate the controller is alive. Exceptions from the watchdog kick are ignored.
        /// 2. Updates the obstacle detection system. If the sensor update throws an exception, the controller:
        ///    - Logs "Sensor update failed." to the console,
        ///    - Sets the drive mode to <c>Mode.Idle</c>,
        ///    - Returns early without further actions for this cycle.
        /// 3. If the motor hardware is currently unavailable and the time elapsed since the last recovery attempt
        ///    exceeds an internal recovery interval, attempts to recover the motor hardware via the motor controller.
        /// 4. Checks the motor watchdog liveness. If the watchdog is not alive, sets the drive mode to <c>Mode.Emergency</c>
        ///    and returns early.
        /// 5. If all checks pass, delegates runtime decision-making to the active <c>ModeController</c> by invoking its <c>Update</c>.
        /// <br/>
        /// <br/>
        /// Side effects:
        /// - May call <c>SetMode(Mode.Idle)</c> when sensors fail.
        /// - May call <c>SetMode(Mode.Emergency)</c> when the motor watchdog is not alive.
        /// - May attempt motor hardware recovery via the motor controller.
        /// - Writes diagnostic messages to the console.
        /// - Interacts with the motor watchdog, motor controller, obstacle detection system, and mode controller.
        /// </remarks>
        public void Update()
        {
            try { _motorController.MotorWatchDog.Kick(); }
            catch
            {
                Console.WriteLine("Motor watchdog kick failed. System might terminate");
            }

            // try recover motors if offline.
            if (!_motorController.HardwareAvailable && (DateTime.Now - _lastRecoveryAttempt).TotalMilliseconds > RecoveryIntervalMs)
            {
                _lastRecoveryAttempt = DateTime.Now;
                _motorController.TryRecoverHardware();
            }

            // watchdog check, if failed -> enter Emergency mode.
            if (!_motorController.MotorWatchDog.IsAlive())
            {
                SetMode(Mode.Emergency); return;
            }
        }
    }
}

