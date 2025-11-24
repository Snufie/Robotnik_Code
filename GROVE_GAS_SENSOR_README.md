# Grove Multichannel Gas Sensor V2 - C# Driver

This project includes a C# driver for the Seeed Studio Grove Multichannel Gas Sensor V2.

Files

- `grove_gas_sensor_lib.cs` - The main driver class: `Robotnik.Sensors.GroveMultichannelGasSensor`.

Dependencies

- The driver uses `System.Device.I2c` for I2C communication. Add the NuGet package if your project does not already reference it:

```powershell
dotnet add package System.Device.Gpio
```

(Recent .NET IoT packages include I2C functionality; on some platforms you may need a different package.)

Usage example

```csharp
using System;
using System.Device.I2c;
using Robotnik.Sensors;

class Program
{
    static void Main()
    {
        // Bus id depends on platform. On Raspberry Pi 4 the bus is usually 1.
        int busId = 1;
        int address = GroveMultichannelGasSensor.DefaultI2cAddress;

        using var sensor = GroveMultichannelGasSensor.Create(busId, address);

        // Optional: preheat sensor once at startup
        sensor.Preheat();

        // Read raw ADC values
        uint no2 = sensor.GetGM102B();
        uint ethanol = sensor.GetGM302B();
        uint voc = sensor.GetGM502B();
        uint co = sensor.GetGM702B();

        Console.WriteLine($"NO2 ADC: {no2}\nEthanol ADC: {ethanol}\nVOC ADC: {voc}\nCO ADC: {co}");

        // Convert to voltage (example)
        float no2Volts = GroveMultichannelGasSensor.CalcVoltage(no2);
        Console.WriteLine($"NO2 voltage: {no2Volts:F3} V");
    }
}
```

Notes

- The sensor returns qualitative ADC values. The conversion to real concentrations depends on the sensor type and requires calibration and/or lookup tables which are not provided here.
- The original Arduino library issues a preheat command automatically before reads; on embedded projects you should ensure the sensor has been preheated for stable readings.
- To change the sensor I2C address use `ChangeAddress(byte newAddr)`. After changing the address, recreate the `I2cDevice` using the new address.

References

- SeeedStudio wiki: <https://wiki.seeedstudio.com/Grove-Multichannel-Gas-Sensor-V2/>
- Seeed Arduino library: <https://github.com/Seeed-Studio/Seeed_Arduino_MultiGas>

License

- The driver implemented here is based on the Seeed library protocol. The code in this repository is provided under your project's license.
