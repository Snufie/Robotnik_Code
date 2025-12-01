using Avans.StatisticalRobot;
using Robotnik.Sensors;
namespace Robotnik.ControlSystems
{

    public interface ISensorControl
    {
        void Initialize(CancellationToken? cancellationToken = null);

        void Shutdown();
    }
    /// <summary>
    /// Generic sensor control interface: lifecycle + typed Read result.
    /// </summary>
    /// <typeparam name="TReading">Type returned by Read()</typeparam>
    public interface ISensorControl<TReading> : ISensorControl
    {
        TReading Read();
    }

    public interface IActuatorControl<TCommand>
    {
        void Initialize();
        void ReceiveCommand(TCommand command);
        void ExecuteAction(Action command);
        void Shutdown();
    }

    /// <summary>
    /// Wraps the low-level MultichannelGasSensor driver to provide a clean lifecycle API
    /// and a typed Read result (tuple of channel ADC values).
    /// </summary>
    public sealed class MultichannelGasSensorControl(byte address = MultichannelGasSensor.DefaultI2cAddress) : ISensorControl<MultichannelGasSensor.GasReadout>
    {
        private readonly byte _address = address;
        private MultichannelGasSensor? _driver;

        /// <summary>
        /// Initializes the sensor by creating the underlying driver and performing any necessary startup actions (e.g., preheating).
        /// Is an asynchronous operation and can take a cancellation token.
        /// Preheating takes 10 minutes according to the datasheet.
        /// </summary>
        public async void Initialize(CancellationToken? cancellationToken = null)
        {
            // Create the hardware driver and perform any startup actions (preheat).
            _driver = new MultichannelGasSensor(_address);
            await _driver.Preheat(cancellationToken ?? default);
        }

        /// <summary>
        /// Calibrates the sensor to a clean-air baseline by invoking the underlying driver calibration routine.
        /// </summary>
        /// <remarks>
        /// Ensure the sensor has been initialized (call <see cref="Initialize"/> first) and is placed in a clean-air environment
        /// while calibration runs. The duration and exact behavior are implementation-dependent and determined by the driver.
        /// </remarks>
        /// <exception cref="InvalidOperationException">
        /// Thrown if the sensor driver has not been initialized (i.e., <see cref="Initialize"/> was not called).
        /// </exception>
        public void CalibrateCleanAir()
        {
            if (_driver == null)
            {
                throw new InvalidOperationException("Sensor not initialized. Call Initialize() before CalibrateCleanAir().");
            }
            try
            {
                bool success = _driver.Calibrate();
                if (!success)
                {
                    throw new InvalidOperationException("Calibration failed. Ensure the sensor is in a clean-air environment.");
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Calibration failed due to an error: " + ex.Message, ex);
            }
        }

        public MultichannelGasSensor.GasReadout Read()
        {
            if (_driver == null)
            {
                throw new InvalidOperationException("Sensor not initialized. Call Initialize() before Read().");
            }
            return _driver!.MeasureAll();
        }

        public void Shutdown()
        {
            _driver?.StopPreheat();
            _driver = null;
        }
    }

    public sealed class LEDButtonControl(int address) : IActuatorControl<bool>
    {
        private readonly int _address = address;
        private Led? _LEDdriver;
        private Button? _btnDriver;

        public void Initialize()
        {
            _btnDriver = new(_address + 1);
            _LEDdriver = new(_address); // As per the documentation
        }

        /// <summary>
        /// Recieves a command to turn the LED on or off.
        /// </summary>
        /// <param name="command">True to turn on the LED, false to turn it off.</param>
        /// <exception cref="InvalidOperationException"/> 
        public void ReceiveCommand(bool command)
        {
            if (_LEDdriver == null)
            {
                throw new InvalidOperationException("LED not initialized. Call Initialize() before SendCommand().");
            }
            if (command)
            {
                _LEDdriver.SetOn();
            }
            else
            {
                _LEDdriver.SetOff();
            }
        }

        /// <summary>
        /// Receives a command as an Action delegate and executes it.
        /// </summary>
        /// <param name="command">The Action delegate to be executed.</param>
        /// <exception cref="InvalidOperationException"/>
        public void ExecuteAction(Action command)
        {
            if (_btnDriver == null)
            {
                throw new InvalidOperationException("Button not initialized. Call Initialize() before ReceiveCommand().");
            }
            command();
        }
        public void Shutdown()
        {
            _LEDdriver = null;
            _btnDriver = null;
        }

        public bool IsPressed()
        {
            if (_btnDriver == null)
            {
                throw new InvalidOperationException("Button not initialized. Call Initialize() before IsPressed().");
            }
            Console.WriteLine("Button state: " + _btnDriver.GetState());
            return _btnDriver.GetState() == "Pressed";
        }

    }
}