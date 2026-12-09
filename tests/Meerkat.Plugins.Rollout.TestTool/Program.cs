using System.Diagnostics;

// A stand-in program for the tests of the program runner. It is the same on every system, instead of
// sh, printf, seq and sleep, which are not on every system.
switch (args.FirstOrDefault())
{
    case "args":
        foreach (var argument in args.Skip(1))
        {
            Console.Out.Write($"[{argument}]\n");
        }

        break;
    case "streams":
        Console.Out.Write("out\n");
        Console.Out.Flush();
        Console.Error.Write("err\n");
        Console.Error.Flush();
        Console.Out.Write("\u001b[31mred\u001b[0m\n");
        Console.Out.Write("1%\r2%\r\n");
        Console.Out.Flush();
        return 3;
    case "ask":
        Console.Out.Write($"got:{Console.In.ReadLine()}\n");
        break;
    case "sleep":
        Thread.Sleep(TimeSpan.FromSeconds(double.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture)));
        break;
    case "leave":
        // Starts a program that keeps the output open for longer than this one lives. Standard input is
        // redirected so that the other two streams are handed on to it on every system.
        using (var left = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["sleep", "5"])
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
        }))
        {
            left!.StandardInput.Close();
        }

        Console.Out.Write("done\n");
        break;
    case "lines":
        for (var line = 1; line <= int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture); line++)
        {
            Console.Out.Write($"{line}\n");
        }

        break;
    case "env":
        Console.Out.Write($"{Environment.GetEnvironmentVariable(args[1])}-{Environment.GetEnvironmentVariable(args[2]) ?? "unset"}\n");
        break;
    case "preview":
        Console.Out.Write("ROLLOUT-PIN: abc123\n");
        Console.Out.Write("one commit\n");
        break;
    case "run":
        // What a run program does that fails: it says what it was handed, and why it broke.
        Console.Out.Write($"rolling out {Environment.GetEnvironmentVariable("MEERKAT_ROLLOUT_PIN")}\n");
        Console.Out.Flush();
        Console.Error.Write("it broke\n");
        return 4;
}

return 0;
