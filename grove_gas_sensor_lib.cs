using System.Device.I2c;

namespace Robotnik.Sensors
{
    // ! Made by Snufie github.com/Snufie
    /// <summary>
    /// Driver for the SeeedStudio Grove Multichannel Gas Sensor V2 (I2C).
    /// <br/>
    /// <br/>
    /// This class implements the same protocol used by Seeed's Arduino
    /// library: send a single command byte (selecting a channel or action)
    /// and read 4 bytes (LSB-first) which represent a 32-bit ADC measurement.
    /// <br/>
    /// <br/>
    /// Notes: <br/>
    /// - The default I2C address is 0x08. <br/>
    /// - The sensor provides qualitative ADC readings. To convert to voltage
    ///   use <see cref="CalcVoltage"/> with a reference voltage and ADC
    ///   resolution (default 3.3V and 1023 resolution to match the Arduino
    ///   behaviour in the original library). <br/>
    /// - This class depends on <c>System.Device.I2c</c>. If you're running on
    ///   a device that doesn't support that package, you can wrap your own
    ///   I2C reads/writes and pass a compatible <see cref="I2cDevice"/>.
    /// </summary>
    public sealed class MultichannelGasSensor : IDisposable
    {
        // Commands (matching Seeed's Arduino library)
        private const byte CMD_GM_102B = 0x01; // NO2
        private const byte CMD_GM_302B = 0x03; // C2H5OH
        private const byte CMD_GM_502B = 0x05; // VOC
        private const byte CMD_GM_702B = 0x07; // CO
        private const byte CMD_CHANGE_I2C_ADDR = 0x55;
        private const byte CMD_WARMING_UP = 0xFE;
        private const byte CMD_WARMING_DOWN = 0xFF;

        /// <summary>
        /// Default I2C address for the module.
        /// </summary>
        public const int DefaultI2cAddress = 0x08;

        private readonly I2cDevice _device;
        private bool _disposed;

        /// <summary>
        /// Convenience factory that creates an <see cref="I2cDevice"/> for the
        /// provided bus id and optional address.
        /// </summary>
        /// <param name="busId">I2C bus id (platform specific).</param>
        /// <param name="address">I2C address (default is 0x08).</param>
        /// <returns>A new <see cref="GroveMultichannelGasSensor"/> instance.</returns>
        public MultichannelGasSensor(int busId, int address = DefaultI2cAddress)
        {
            var settings = new I2cConnectionSettings(busId, address);
            _device = I2cDevice.Create(settings);
        }

        /// <summary>
        /// Send the preheat (warm up) command to the module.
        /// The Arduino library calls this automatically before reads; you may
        /// call it once during startup to ensure the sensor is heating.
        /// </summary>
        public void Preheat()
        {
            EnsureNotDisposed();
            WriteByte(CMD_WARMING_UP);
        }

        /// <summary>
        /// Stop preheating the module.
        /// </summary>
        public void StopPreheat()
        {
            EnsureNotDisposed();
            WriteByte(CMD_WARMING_DOWN);
        }

        /// <summary>
        /// Read the ADC value for the GM102B (NO2) channel.
        /// </summary>
        /// <returns>Raw 32-bit ADC value (LSB-first as returned by the sensor).</returns>
        public uint GetNO2()
        {
            EnsureNotDisposed();
            WriteByte(CMD_GM_102B);
            return ReadUInt32LE();
        }

        /// <summary>
        /// Read the ADC value for the GM302B (C2H5OH / Ethanol) channel.
        /// </summary>
        public uint GetEthanol()
        {
            EnsureNotDisposed();
            WriteByte(CMD_GM_302B);
            return ReadUInt32LE();
        }

        /// <summary>
        /// Read the ADC value for the GM502B (VOC) channel.
        /// VOC = Volatile Organic Compound
        /// </summary>
        public uint GetVOC()
        {
            EnsureNotDisposed();
            WriteByte(CMD_GM_502B);
            return ReadUInt32LE();
        }

        /// <summary>
        /// Read the ADC value for the GM702B (CO) channel.
        /// </summary>
        public uint GetCO()
        {
            EnsureNotDisposed();
            WriteByte(CMD_GM_702B);
            return ReadUInt32LE();
        }

        /// <summary>
        /// Read all four gas channel ADC values in a single call.
        /// </summary>
        /// <returns>Tuple with (NO2, Ethanol, VOC, CO) ADC values.</returns>
        public (uint NO2, uint Ethanol, uint VOC, uint CO) GetAllReadings()
        {
            return (GetNO2(), GetEthanol(), GetVOC(), GetCO());
        }

        /// <summary>
        /// Change the I2C address of the module. The command writes the
        /// special change address command followed by the new address byte.
        /// After changing the address the underlying <see cref="I2cDevice"/>
        /// instance will still be configured for the old address; recreate the
        /// device if you want to communicate using the new address.
        /// </summary>
        /// <param name="newAddress">New 7-bit address (1..127). If invalid, 0x08 is used.</param>
        public void ChangeAddress(int newAddress)
        {
            EnsureNotDisposed();
            if (newAddress == 0 || newAddress > 127)
            {
                newAddress = DefaultI2cAddress;
            }

            // Write two bytes: command and new address (cast to byte)
            _device.Write(new byte[] { CMD_CHANGE_I2C_ADDR, (byte)newAddress });
        }

        /// <summary>
        /// Convert a raw ADC reading (as returned by the sensor) to a voltage.
        /// Matches the Arduino helper: voltage = (adc * verf) / resolution.
        /// Default values are 3.3V and 1023 resolution (10-bit ADC).
        /// </summary>
        /// <param name="adc">Raw ADC value.</param>
        /// <param name="verf">Reference voltage (default 3.3V).</param>
        /// <param name="resolution">ADC resolution (default 1023).</param>
        /// <returns>Voltage in volts.</returns>
        public static float CalcVoltage(uint adc, float verf = 3.3f, int resolution = 1023)
        {
            if (resolution <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(resolution));
            }

            return (adc * verf) / (resolution * 1.0f);
        }

        private void WriteByte(byte b)
        {
            _device.Write(new[] { b });
        }

        private uint ReadUInt32LE()
        {
            // Sensor returns 4 bytes LSB first (Arduino code requests 4 bytes)
            Span<byte> buffer = stackalloc byte[4];
            _device.Read(buffer);

            // Construct little-endian 32-bit unsigned integer
            return (uint)(buffer[0] | (buffer[1] << 8) | (buffer[2] << 16) | (buffer[3] << 24));
        }

        private void EnsureNotDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(MultichannelGasSensor));
            }
        }

        /// <summary>
        /// Dispose the underlying I2C device.
        /// </summary>
        public void Dispose()
        {
            if (!_disposed)
            {
                _device?.Dispose();
                _disposed = true;
            }
        }
    }
}

