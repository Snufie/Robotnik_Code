using Avans.StatisticalRobot;
using Robotnik.Sensors;

MultichannelGasSensor gasSensor = new(busId: 1);
while (true)
{

    var (NO2, Ethanol, VOC, CO) = gasSensor.GetAllReadings();
    Console.WriteLine($"NO2: {NO2}, C2H5OH: {Ethanol}, VOC: {VOC}, CO: {CO}");

}