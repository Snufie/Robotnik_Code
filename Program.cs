using System.Diagnostics;
using Robotnik.DriveSystem.Controllers;
using Robotnik.DriveSystem.Core;
using Robotnik.Internals;



RobotnikDriveController driveController = new(ultrasonicPin: 5, initialMode: Mode.Navigate);


RobotnikShell shell = new(driveController);
shell.RegisterUpdatable(driveController.ObstacleDetection); // Sensors first
shell.RegisterUpdatable(driveController.ModeController); // Then controllers
shell.RegisterUpdatable(driveController); // Finally the drive controller itself

while (true)
{
    Stopwatch stopwatch = new();
    stopwatch.Start();
    while (stopwatch.Elapsed.TotalSeconds <= 60)
    {
        shell.UpdateAll();
        Thread.Sleep(100); // Main loop delay
    }
    shell.Kill();
    Thread.Sleep(1000); // Wait before restarting
    Console.WriteLine("Restarting drive controller...");
    shell.ClearUpdatables(); // Ensure no duplicates before re-registering
    shell.StartUp([driveController.ObstacleDetection, driveController.ModeController, driveController], Mode.Navigate);
    while (true)
    {
        stopwatch.Restart();
        while (stopwatch.Elapsed.TotalSeconds <= 10)
        {
            // Idle wait before next InstaKill
            shell.UpdateAll();
            Thread.Sleep(100);
        }
        shell.InstaKill(() => RobotnikShell.Shutdown());
    }
}
