using Robotnik.ControlSystems;
using Robotnik.DriveSystem.Controllers;
using Robotnik.DriveSystem.Core;

namespace Robotnik.Internals
{
    /// <summary>
    /// Interface for updatable components that require periodic updates.
    /// </summary>
    public interface IUpdatable
    {
        void Update();
    }

    public class RobotnikShell(RobotnikDriveController driveController)
    {
        private readonly CancellationTokenSource _cancellationTokenSource = new();
        public CancellationToken CancellationToken => _cancellationTokenSource.Token;
        private readonly List<IUpdatable> _updatables = [];
        public List<IUpdatable> Updatables => _updatables;

        private readonly RobotnikDriveController _driveController = driveController ?? throw new ArgumentNullException(nameof(driveController));

        public void RegisterUpdatable(IUpdatable updatable)
        {
            Updatables.Add(updatable);
        }
        public void UnregisterUpdatable(IUpdatable updatable)
        {
            Updatables.Remove(updatable);
        }
        public void ClearUpdatables()
        {
            Updatables.Clear();
        }
        public void UpdateAll()
        {
            foreach (var updatable in Updatables)
            {
                updatable.Update();
            }
        }

        public void StartUp(List<IUpdatable> initialUpdatables, Mode? initialMode)
        {
            // Register initial updatables or throw an error if not provided
            if (initialUpdatables != null)
            {
                foreach (var updatable in initialUpdatables)
                {
                    RegisterUpdatable(updatable);
                }
                // Set initial mode if provided or default to Idle
                if (initialMode != null)
                {
                    _driveController.SetMode(initialMode.Value, sensors: [.. initialUpdatables.OfType<ISensorControl>()], shell: this);
                }
                else
                {
                    _driveController.SetMode(Mode.Idle, sensors: [.. initialUpdatables.OfType<ISensorControl>()], shell: this);
                }
            }
            else
            {
                throw new ArgumentNullException(nameof(initialUpdatables), "Initial updatables list cannot be null.");
            }
        }

        /// <summary>
        /// Gracefully kills the robot's operations by setting its mode to Idle.
        /// The Idle mode should ensure all motors are stopped and sensors remain active.
        /// </summary>
        internal void Kill()
        {
            Console.WriteLine("RobotnikShell: Kill invoked; gracefully terminating all operations.");
            _driveController.SetMode(Mode.Idle);
        }

        internal void InstaKill(Action? onKilled = null)
        {
            Console.WriteLine("RobotnikShell: InstaKill invoked; terminating all operations.");
            _cancellationTokenSource.Cancel();
            foreach (var updatable in Updatables)
            {
                if (updatable is IDisposable disposable)
                {
                    disposable.Dispose();
                }
            }
            Updatables.Clear();
            _driveController.SetMode(Mode.Limbo, sensors: [.. Updatables.OfType<ISensorControl>()], executionerAction: () => onKilled?.Invoke(), shell: this);
        }
        internal static void Shutdown()
        {
            Console.WriteLine("RobotnikShell: Shutdown invoked; terminating all operations.");
            Console.ForegroundColor = ConsoleColor.Magenta;
            Console.WriteLine("Goodbye sarge...");
            Environment.Exit(1);
        }
    }

    /// <summary>
    /// Internal watchdog class to monitor system responsiveness.
    /// Is used to ensure periodic tasks are running as expected. And provide a way to kill anomalous processes.
    /// </summary>
    /// <param name="defaultTimeout">The time in ms after which the watchdog kills the process if not kicked</param>
    internal class WatchDog(int defaultTimeout = 500)
    {
        private DateTime _lastKickTime = DateTime.Now;
        private readonly TimeSpan _defaultTimeout = TimeSpan.FromMilliseconds(defaultTimeout);

        public void Kick()
        {
            _lastKickTime = DateTime.Now;
        }

        public bool IsAlive()
        {
            return (DateTime.Now - _lastKickTime) <= _defaultTimeout;
        }
    }
}