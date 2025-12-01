using Avans.StatisticalRobot;
using Robotnik.ControlSystems;
using Robotnik.Internals;

namespace Robotnik.ObstacleDetection
{
    public class ObstacleDetectionSystem(int pin, int thresholdDistance = 12) : ISensorControl<int>, IUpdatable
    {
        // Implementation of obstacle detection system

        private Ultrasonic? _ultrasonicSensor;
        public int ThresholdDistance { get; init; } = thresholdDistance; // in centimeters
        public int? Distance { get; private set; }
        private WatchDog? _watchDog = new(3000);

        public void Initialize(CancellationToken? cancellationToken = null)
        {
            _ultrasonicSensor = new(pin);
            _watchDog?.Kick();
            Console.WriteLine("ObstacleDetectionSystem initialized.");
        }

        public int Read()
        {
            if (_ultrasonicSensor == null)
            {
                throw new InvalidOperationException("ObstacleDetectionSystem not initialized. Call Initialize() first.");
            }
            int distance = Math.Clamp(_ultrasonicSensor.GetUltrasoneDistance(), 0, 500);
            return distance;
        }

        public void Shutdown()
        {
            // Cleanup resources if necessary
            _ultrasonicSensor = null;
            _watchDog = null;
        }

        /// <summary>
        /// Periodic update: keeps Distance fresh, handles sensor failures and avoids watchdog expiry.
        /// - If watchdog has already expired, attempt reinitialization and return.
        /// - Otherwise Kick the watchdog before performing the blocking Read, then Kick again on success.
        /// Any read error results in a graceful shutdown and reinitialization attempt on next Update.
        /// </summary>
        public void Update()
        {
            // Ensure watchdog exists
            _watchDog ??= new WatchDog(3000);

            // If the watchdog already expired, try to reinitialize the sensor and bail out this tick.
            if (!(_watchDog?.IsAlive() ?? false))
            {
                Console.WriteLine("ObstacleDetectionSystem: watchdog expired — attempting reinitialization.");
                try
                {
                    Shutdown();
                    _watchDog = new WatchDog(3000);
                    Initialize();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"ObstacleDetectionSystem: reinitialization failed: {ex.Message}");
                    Distance = null;
                }
                return;
            }

            // Kick BEFORE a potentially blocking read so the watchdog does not time out during the call.
            _watchDog.Kick();

            // Make sure sensor is initialized
            if (_ultrasonicSensor == null)
            {
                try
                {
                    Initialize();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"ObstacleDetectionSystem: Initialize failed: {ex.Message}");
                    Distance = null;
                    return;
                }
            }

            // Try to read; handle errors gracefully
            try
            {
                Distance = Read();
                _watchDog.Kick(); // mark successful read
                // optional debug:
                Console.WriteLine($"ObstacleDetectionSystem: distance={Distance} cm");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"ObstacleDetectionSystem: Read failed: {ex.Message}. Shutting down sensor for recovery.");
                Shutdown();
                _watchDog = new(3000);
                Distance = null;
            }
        }
    }
}