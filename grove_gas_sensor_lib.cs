using System.Device.I2c;
using Avans.StatisticalRobot;

namespace Robotnik.Sensors
{
    // ! Made by Snufie | https://github.com/Snufie
    /// <summary>
    /// Driver for the SeeedStudio Grove Multichannel Gas Sensor V2 (I2C).
    /// <br/>
    /// <br/>
    /// This sensor module is based on the MiCS-6814 sensor chip, which
    /// is designed for detecting various gases, including CO, NO2, and VOCs.
    /// This driver provides methods to read raw ADC values from the sensor's
    /// channels and convert them into gas concentration estimates.
    /// So they're actually useful and readable to end users.
    /// <br/>
    /// <br/>
    /// The values are derived using logarithmic regression curves from the
    /// MiCS-6814 datasheet provided to us by SeeedStudio. These curves
    /// map the sensor's resistance values to gas concentrations.
    /// The driver also includes a calibration method to set baseline
    /// resistance values (R0) for clean air, which is essential for accurate
    /// gas concentration measurements.
    /// <br/>
    /// <br/>
    /// Notes:
    /// - The default I2C address is 0x08.
    /// - Use <see cref="Calibrate"/> to set baseline R0 values in clean air.
    /// - Use <see cref="MeasureAll"/> to get all gas readings at once.
    /// - This file uses the project's I2C extension helpers (I2cDeviceExtensions).
    /// </summary>
    /// <remarks>
    /// Create the sensor using the project's Robot helper to create an I2C device.
    /// </remarks>
    /// <param name="address">7-bit I2C address (defaults to 0x08)</param>
    public sealed class MultichannelGasSensor(byte address = 0x08)
    {
        // Commands (matching Seeed's Arduino library)
        private const byte CMD_GM_102B = 0x01; // NO2 or Nitrogen Dioxide
        private const byte CMD_GM_302B = 0x03; // C2H5OH or Ethanol
        private const byte CMD_GM_502B = 0x05; // VOC or Volatile Organic Compound
        private const byte CMD_GM_702B = 0x07; // CO or Carbon Monoxide
        private const byte CMD_CHANGE_I2C_ADDR = 0x55; // Change I2C address
        private const byte CMD_WARMING_UP = 0xFE; // Start preheating
        private const byte CMD_WARMING_DOWN = 0xFF; // Stop preheating

        // Constants for Rs calculation
        private const double RL = 10000.0; // Load resistor value on the sensor board

        // Logarithmic regression constants derived from the MiCS-6814 datasheet
        private const double A_CO = -0.77, B_CO = 1.47;
        private const double A_NO2 = 1.10, B_NO2 = -2.10;
        private const double A_VOC = -1.50, B_VOC = 1.30;

        // Calibration resistances (R0 values) for clean air
        // Baseline clean-air resistances for each channel (must be calibrated)
        private double r0CO = 10000;
        private double r0NO2 = 10000;
        private double r0VOC = 10000;

        /// <summary>
        /// Default I2C address for the module.
        /// </summary>
        public const byte DefaultI2cAddress = 0x08;

        // Hold I2cDevice as a property
        private I2cDevice Device { get; } = Robot.CreateI2cDevice(address);

        /// <summary>
        /// Send the preheat (warm up) command to the module.
        /// According to the documentation, the sensor requires a warm-up period
        /// after power-up to stabilize readings. This command starts that process and takes hold of it for the required preheat time.
        /// Preheating is suggested to take 10 minutes.
        /// </summary>
        public async Task Preheat(CancellationToken cancellationToken = default)
        {
            Device.WriteRegister(CMD_WARMING_UP);
            // Wait for 10 minutes (600,000 ms) or until cancelled
            try
            {
                await Task.Delay(600000, cancellationToken);
            }
            catch (TaskCanceledException)
            {
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine("Preheat was cancelled.");
                Console.ResetColor();
            }
        }

        /// <summary>
        /// Stop preheating the module.
        /// </summary>
        public void StopPreheat()
        {
            Device.WriteRegister(CMD_WARMING_DOWN);
        }

        /// <summary>
        /// Converts a raw ADC value into a sensor resistance value (Rs) 
        /// using the standard MiCS-6814 formula.
        /// </summary>
        /// <param name="adc">Raw ADC value (0–1023).</param>
        /// <returns>Calculated sensor resistance in ohms.</returns>
        private static double ConvertAdcToRs(uint adc)
        {
            if (adc <= 0)
                adc = 1; // Avoid division by zero

            return RL * (1023.0 - adc) / adc;
        }

        /// <summary>
        /// Converts the ratio Rs/R0 into a gas concentration estimate (ppm)
        /// using a logarithmic regression curve from the sensor datasheet.
        /// ! There is a chance the result turns to infinity or NaN if inputs are invalid.
        /// </summary>
        /// <param name="rs">Measured sensor resistance.</param>
        /// <param name="r0">Calibrated clean-air resistance.</param>
        /// <param name="a">Slope constant from datasheet.</param>
        /// <param name="b">Intercept constant from datasheet.</param>
        /// <returns>Estimated gas concentration in ppm.</returns>
        private static double EstimatePpm(double rs, double r0, double a, double b)
        {
            double ratio = rs / r0;
            if (ratio <= 0)
            {
                ratio = 0.0001; // Avoid log of zero or negative}
            }
            else if (double.IsInfinity(ratio) || double.IsNaN(ratio))
            {
                ratio = 0.0001; // Avoid log of infinity or NaN
            }
            return Math.Pow(10, a * Math.Log10(ratio) + b);
        }

        /// <summary>
        /// Read the ADC value for the GM102B (NO2) channel.
        /// </summary>
        public uint GetNO2() => ReadUInt32LE(CMD_GM_102B);

        /// <summary>
        /// Read the ADC value for the GM302B (C2H5OH / Ethanol) channel.
        /// </summary>
        public uint GetEthanol() => ReadUInt32LE(CMD_GM_302B);

        /// <summary>
        /// Read the ADC value for the GM502B (VOC) channel.
        /// </summary>
        public uint GetVOC() => ReadUInt32LE(CMD_GM_502B);

        /// <summary>
        /// Read the ADC value for the GM702B (CO) channel.
        /// </summary>
        public uint GetCO() => ReadUInt32LE(CMD_GM_702B);

        /// <summary>
        /// Read all four gas channel ADC values in a single call.
        /// </summary>
        /// <returns>Tuple with (NO2, Ethanol, VOC, CO) ADC values.</returns>
        public GasReadout MeasureAll()
        {

            double rsCO = ConvertAdcToRs(GetCO());
            double rsNO2 = ConvertAdcToRs(GetNO2());
            double rsVOC = ConvertAdcToRs(GetVOC());

            double ppmCO = EstimatePpm(rsCO, r0CO, A_CO, B_CO);
            double ppmNO2 = EstimatePpm(rsNO2, r0NO2, A_NO2, B_NO2);
            double ppmVOC = EstimatePpm(rsVOC, r0VOC, A_VOC, B_VOC);

            return new GasReadout
            {
                Resistance_CO = rsCO,
                Resistance_NO2 = rsNO2,
                Resistance_VOC = rsVOC,
                CO_ppm = ppmCO,
                NO2_ppm = ppmNO2,
                VOC_ppm = ppmVOC // VOCs are estimated from VOC channel
            };
        }

        /// <summary>
        /// Stores newly measured clean-air Rs values as baseline R0 values for calibration.
        /// This should be called while the sensor is in a known clean-air environment.
        /// </summary>
        /// <returns>True if calibration succeeded; false otherwise.</returns>
        public bool Calibrate()
        {
            try
            {
                // Read current Rs values for all channels
                var values = MeasureAll();

                // Store them as R0 baseline values
                r0CO = values.Resistance_CO;
                r0NO2 = values.Resistance_NO2;
                r0VOC = values.Resistance_VOC;

                return true;
            }
            catch
            {
                // Calibration failed
                return false;
            }
        }


        /// <summary>
        /// Contains resistance and ppm values produced by the MiCS-6814 sensor.
        /// </summary>
        public struct GasReadout
        {
            /// <summary>Raw calculated resistance of the CO channel.</summary>
            public double Resistance_CO;

            /// <summary>Raw calculated resistance of the NO2 channel.</summary>
            public double Resistance_NO2;

            /// <summary>Raw calculated resistance of the NH3/VOC channel.</summary>
            public double Resistance_VOC;

            /// <summary>Estimated CO concentration (ppm).</summary>
            public double CO_ppm;

            /// <summary>Estimated NO2 concentration (ppm).</summary>
            public double NO2_ppm;

            /// <summary>Estimated VOC concentration (ppm), derived from the NH3 channel.</summary>
            public double VOC_ppm;
        }

        /// <summary>
        /// Change the I2C address of the module.
        /// After changing the address the I2C device created by Robot.CreateI2cDevice
        /// will still be configured for the old address; recreate the device to use the new address.
        /// </summary>
        /// <param name="newAddress">New 7-bit address (1..127). If invalid, DefaultI2cAddress is used.</param>
        public void ChangeAddress(byte newAddress)
        {
            if (newAddress == 0 || newAddress > 127)
            {
                newAddress = DefaultI2cAddress;
            }

            // Write two bytes: command and new address
            Device.WriteRegister(CMD_CHANGE_I2C_ADDR, [(byte)newAddress]);
        }

        /// <summary>
        /// Convert a raw ADC reading (as returned by the sensor) to a voltage.
        /// Default values are 3.3V and 1023 resolution (10-bit ADC).
        /// </summary>
        public static float CalcVoltage(uint adc, float verf = 3.3f, int resolution = 1023)
        {
            if (resolution <= 0) throw new ArgumentOutOfRangeException(nameof(resolution));
            return adc * verf / (resolution * 1.0f);
        }

        private uint ReadUInt32LE(byte command)
        {
            Span<byte> buffer = stackalloc byte[4];
            // Use extension helper to write command and read 4 bytes
            Device.ReadRegister(command, buffer);

            return (uint)(buffer[0] | (buffer[1] << 8) | (buffer[2] << 16) | (buffer[3] << 24));
        }
    }
}