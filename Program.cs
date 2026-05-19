using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;

class Master
{
    const string PipeName = "NumberGuessPipe";

    static async Task Main(string[] args)
    {
        int agentCount = 2;
        if (args.Length > 0 && int.TryParse(args[0], out int parsed))
            agentCount = Math.Max(1, Math.Min(parsed, 16));

        int processorCount = Environment.ProcessorCount;
        var rng = new Random();
        int secret = rng.Next(1, 1001);

        PrintHeader();
        Console.WriteLine($"  Secret number : {secret}");
        Console.WriteLine($"  Agent count   : {agentCount}");
        Console.WriteLine($"  CPU cores     : {processorCount}");
        Console.WriteLine(new string('─', 46));

        // Create one NamedPipeServerStream per agent (same pipe name, multiple instances)
        var servers  = new NamedPipeServerStream[agentCount];
        var timers   = new Stopwatch[agentCount];
        var messages = new string[agentCount];

        for (int i = 0; i < agentCount; i++)
        {
            servers[i] = new NamedPipeServerStream(
                PipeName,
                PipeDirection.In,
                agentCount,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous);
            timers[i] = new Stopwatch();
        }

        // Launch all agent processes
        for (int i = 0; i < agentCount; i++)
        {
            string agentName = (i + 1).ToString();
            int    coreIndex  = i % processorCount;

            var psi = new ProcessStartInfo
            {
                FileName       = "Agent.exe",
                Arguments      = $"{agentName} {secret} {coreIndex}",
                UseShellExecute = true
            };

            timers[i].Start();
            Process.Start(psi);
            Console.WriteLine($"[{Now()}] Launched Agent {agentName} → Core {coreIndex}");
        }

        Console.WriteLine(new string('─', 46));
        Console.WriteLine("Waiting for agents to connect to pipe...");

        // Wait for every agent to connect
        var connectTasks = new Task[agentCount];
        for (int i = 0; i < agentCount; i++)
            connectTasks[i] = servers[i].WaitForConnectionAsync();

        await Task.WhenAll(connectTasks);
        Console.WriteLine($"[{Now()}] All {agentCount} agent(s) connected.\n");

        // Race: read result from each agent concurrently
        int  winnerIndex = -1;
        var  readTasks   = new Task[agentCount];
        var  syncLock    = new object();

        for (int i = 0; i < agentCount; i++)
        {
            int idx = i;
            readTasks[idx] = Task.Run(async () =>
            {
                try
                {
                    using var reader = new StreamReader(servers[idx]);
                    string? line = await reader.ReadLineAsync();
                    timers[idx].Stop();

                    if (string.IsNullOrWhiteSpace(line)) return;
                    messages[idx] = line;

                    lock (syncLock)
                    {
                        Console.WriteLine($"[{Now()}] {line}");
                        Console.WriteLine($"         └─ Elapsed: {timers[idx].ElapsedMilliseconds} ms");

                        if (winnerIndex == -1)
                        {
                            winnerIndex = idx;
                            AnnounceWinner(line);
                        }
                    }
                }
                catch (IOException) { /* pipe closed/agent exited */ }
            });
        }

        await Task.WhenAll(readTasks);

        // Final summary
        Console.WriteLine(new string('─', 46));
        Console.WriteLine("Final timing summary:");
        for (int i = 0; i < agentCount; i++)
        {
            string flag = (i == winnerIndex) ? " ← WINNER" : "";
            long   ms   = timers[i].IsRunning ? timers[i].ElapsedMilliseconds : timers[i].ElapsedMilliseconds;
            Console.WriteLine($"  Agent {i + 1} : {ms,6} ms{flag}");
        }

        Console.WriteLine("\nPress any key to exit...");
        Console.ReadKey();

        foreach (var s in servers) s.Dispose();
    }

    static void AnnounceWinner(string message)
    {
        // Expected format: "Agent <name> guessed the number <X>."
        var parts = message.Split(' ');
        string winnerLabel = parts.Length >= 2 ? $"{parts[0]} {parts[1]}" : "Unknown";

        Console.WriteLine();
        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine($"  ★  Winner: {winnerLabel}  ★");
        Console.ResetColor();
        Console.WriteLine();
    }

    static void PrintHeader()
    {
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine("╔══════════════════════════════════════════════╗");
        Console.WriteLine("║         MASTER — Number Guessing Game        ║");
        Console.WriteLine("╚══════════════════════════════════════════════╝");
        Console.ResetColor();
    }

    static string Now() => DateTime.Now.ToString("HH:mm:ss.fff");
}
