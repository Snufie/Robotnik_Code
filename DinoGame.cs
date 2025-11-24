// using Avans.StatisticalRobot;
// using System.Device.I2c;

// /* 
//    Dit project kun je gebruiken als start voor je robot project.
//    Voordat je aan de slag kunt moet je verbinding maken met je robot. 
//    Gebruik hiervoor de Avans-StatisticalRobot extensie die je in VS code kunt installeren.

//    Verbinding?
//     Probeer eens wat sensoren en actuatoren en kijk wat de mogelijkheden zijn. 

//    Klaar met experimenteren?
//     Ga vervolgens aan de slag met een ontwerp van de applicatie: hoe ga jij je code structureren? 
//     Dat betekent ook dat niet alles in Program.CS terecht komt. Start eens met een eenvoudige klassendiagram.
//     Om te communiceren via MQTT moet je een extra package en de SimpleMQTTclient aan je project toevoegen.
//     Veel succes en oh ja: het lampje mag je gerust weer weghalen :-)
// */

// Console.WriteLine("Hello Robot!");

// Led redLed = new(5); // kies wel de juiste pin!
// LCD16x2 lcd = new(0x3e);
// Button button = new(6); // kies wel de juiste pin!



// // Chrome Dinosaur-like game on 16x2 LCD (text only)
// int lcdCols = 16;
// int dinoCol = 0;
// int dinoRow = 1; // 1 = ground (bottom), 0 = jump (top)
// int obstacleCol = lcdCols - 1;
// bool jumping = false;
// int jumpTicks = 0;
// int score = 0;
// Random rnd = new Random();

// // Speed control
// int startDelay = 200; // ms
// int minDelay = 60;    // ms
// int delayStep = 10;    // ms per point

// void DrawGame()
// {
//     // Prepare both rows as char arrays
//     char[] row0 = new string(' ', lcdCols).ToCharArray();
//     char[] row1 = new string(' ', lcdCols).ToCharArray();

//     // Place dinosaur
//     if (dinoRow == 1)
//         row1[dinoCol] = 'D'; // ground
//     else
//         row0[dinoCol] = 'D'; // jump

//     // Place obstacle (always on ground)
//     if (obstacleCol >= 0 && obstacleCol < lcdCols)
//         row1[obstacleCol] = '|';

//     // Show score on bottom row (right)
//     string scoreStr = $"{score}";
//     int scoreStart = lcdCols - scoreStr.Length;
//     for (int i = 0; i < scoreStr.Length && scoreStart + i < lcdCols; i++)
//         row1[scoreStart + i] = scoreStr[i];

//     // Show game state using \n
//     lcd.SetTextNoRefresh(new string(row0) + "\n" + new string(row1));
// }

// void GameOver()
// {
//     lcd.Clear();
//     lcd.SetTextNoRefresh($"Game Over!      \nScore: {score}      ");
//     redLed.SetOn();
//     // Wait for button press to restart
//     while (button.GetState().ToString() != "Pressed")
//     {
//         Robot.Wait(50);
//     }
//     // Wait for button release to avoid instant jump
//     while (button.GetState().ToString() == "Pressed")
//     {
//         Robot.Wait(50);
//     }
//     redLed.SetOff();
// }

// while (true)
// {
//     var state = button.GetState();
//     // Jump if button pressed and not already jumping
//     if (state.ToString() == "Pressed" && !jumping)
//     {
//         jumping = true;
//         dinoRow = 0; // jump (top row)
//         jumpTicks = 5; // How long the jump lasts
//     }

//     // Handle jump duration
//     if (jumping)
//     {
//         jumpTicks--;
//         if (jumpTicks <= 0)
//         {
//             jumping = false;
//             dinoRow = 1; // back to ground
//         }
//     }

//     // Move obstacle
//     obstacleCol--;
//     if (obstacleCol < 0)
//     {
//         // Respawn obstacle at random interval
//         obstacleCol = lcdCols - 1 + rnd.Next(0, 5);
//         score++;
//     }

//     // Collision detection (obstacle always on ground)

//     if (obstacleCol == dinoCol && dinoRow == 1)
//     {
//         GameOver();
//         // Reset game
//         dinoRow = 1;
//         obstacleCol = lcdCols - 1;
//         score = 0;
//         jumping = false;
//         jumpTicks = 0;
//     }

//     DrawGame();
//     // Make the game faster as score increases
//     int frameDelay = Math.Max(minDelay, startDelay - score * delayStep);
//     Robot.Wait(frameDelay);
// }