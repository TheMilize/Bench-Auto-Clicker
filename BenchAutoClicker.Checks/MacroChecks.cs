using System.Globalization;
using System.Drawing;
using BenchAutoClicker;

internal static class MacroChecks
{
    public static (string Name, Action Run)[] All =>
    [
        ("Macro parser accepts every command", ParserAcceptsEveryCommand),
        ("Macro parser reports line numbers", ParserReportsLines),
        ("Macro parser rejects unbalanced blocks", ParserRejectsBlocks),
        ("Macro durations accept units and ranges", Durations),
        ("Macro key combos parse names and codes", Combos),
        ("Macro strings keep quotes and escapes", Strings),
        ("Macro estimate covers loops", Estimate),
        ("Macro plays shortcuts in press order", () => PlaysShortcut().GetAwaiter().GetResult()),
        ("Macro loops, break and stop", () => LoopsBreakStop().GetAwaiter().GetResult()),
        ("Macro conditions read pixels and windows", () => Conditions().GetAwaiter().GetResult()),
        ("Macro call runs another program", () => Calls().GetAwaiter().GetResult()),
        ("Macro repeat count and endless loop yield", () => RepeatCount().GetAwaiter().GetResult()),
        ("Macro stop releases held keys and buttons", () => ReleasesOnStop().GetAwaiter().GetResult()),
        ("Macro click limit ends the session", () => ClickLimit().GetAwaiter().GetResult()),
        ("Macro blocked input is reported", () => BlockedInput().GetAwaiter().GetResult()),
        ("Macro waitpixel timeout faults with line", () => WaitTimeout().GetAwaiter().GetResult()),
        ("Macro speed scales waits", () => SpeedScales().GetAwaiter().GetResult()),
        ("Recorder folds shortcuts and holds", RecorderShortcuts),
        ("Recorder folds clicks, double-clicks and drags", RecorderMouse),
        ("Recorded drags take as long as the real ones", RecorderDragTime),
        ("Recorder keeps a click whole when the mouse trembles", RecorderTremblingClick),
        ("Recorder keeps modifiers around mouse input", RecorderModifierClick),
        ("Recorder output always parses", RecorderOutputParses),
        ("Recorder keeps short holds and long mouse presses exact", RecorderExactHolds),
        ("Recorder turns a mouse path into a few timed moves", RecorderMousePath),
        ("Recorder keeps the speed of a mouse path and never pauses inside it", RecorderPathSpeed),
        ("Recorder turns game camera motion into relative moves", RecorderLockedCursor),
        ("Recorder never sweeps the cursor when a game moves it (closing a chest)", RecorderGameJump),
        ("Absolute moves are skipped while a game holds the cursor", () => LockedAbsolutePlayback().GetAwaiter().GetResult()),
        ("Recorded paths play back smoothly at their recorded speed", () => PathPlayback().GetAwaiter().GetResult()),
        ("Macro hands the mouse back during its closing moves", () => TailHandsMouseBack().GetAwaiter().GetResult()),
        ("Macro clicks are held long enough for games", () => ClickIsHeld().GetAwaiter().GetResult()),
        ("Relative moves with a locked cursor are sent as raw motion", () => LockedPlayback().GetAwaiter().GetResult()),
        ("Steps describe commands in words", () => English(StepsDescribe)),
        ("Steps move, copy and delete whole blocks", StepsStructure),
        ("Selections, clipboard fragments and embedded macros keep blocks whole", () => English(StepsRanges)),
        ("Step fields rebuild the same command", () => English(StepFields)),
        ("Step fields keep text made of spaces", () => English(StepSpaces)),
        ("Undo and redo return every version of a macro", HistoryVersions),
        ("Undo takes back a joined action at once and forgets only the oldest changes", HistoryLimits),
        ("Macro library saves, renames and deletes", Library),
        ("Renaming a macro updates the calls to it and nothing else", RenameCalls),
        ("Switched-off macros follow renames and never affect new ones", DisabledMacros),
        ("Long and awkward macro names always give a free, valid name", LongNames),
        ("Bundled example macros parse", Examples),
        ("Shared file carries called macros", PackageRoundTrip),
        ("Plain macro file imports under its file name", PlainImport),
        ("Import skips duplicates and renames conflicts with their calls", ImportConflicts),
        ("Import never drops a macro whose name a renamed one would take", ImportNumberedNames),
        ("Import finds a free name for the longest names", ImportLongNames),
        ("Import preview names risky commands", ImportRisks),
        ("Import preview sees risky keys however they are pressed", ImportRiskyKeys)
    ];

    private const string EveryCommand = """
        # comment
        key Ctrl+Shift+S
        key Tab x3 // trailing comment
        down Shift
        up Shift
        hold W 1.5s
        type "Hello \"world\"\n" 10
        click
        click right 10 20
        click 5 5 x2
        dclick 1 2
        rclick
        mclick 3 4
        mdown left 1 1
        mup x2 2 2
        move 100 200
        move 100 200 300
        moverel -5 5
        wheel -3
        hwheel 2 10 10
        wait 250
        wait 100..200
        repeat 3
            if pixel 1 2 #FF00aa 5
                break
            else
                status "no"
            end
        end
        repeat
            while not window "Notepad"
                wait 1s
            end
            stop
        end
        waitpixel 1 1 #000000 timeout 2s
        waitwindow "Chrome" timeout 1m
        waituntil not pixel 3 3 #FFFFFF 0
        focus "Notepad"
        call "Other"
        """;

    private static void ParserAcceptsEveryCommand()
    {
        var result = MacroParser.Parse(EveryCommand);
        Assert(result.Success, string.Join("; ", result.Errors));
        Assert(result.Program!.Calls.SequenceEqual(["Other"]), "Calls were not collected.");
        Assert(result.Program.Nodes.OfType<MacroRepeat>().Count() == 2, "Top-level repeat blocks are missing.");
        var type = result.Program.Nodes.OfType<MacroType>().Single();
        Assert(type.Text == "Hello \"world\"\n" && type.CharacterDelayMilliseconds == 10, "Type text or delay is wrong.");
    }

    private static void ParserReportsLines()
    {
        var result = MacroParser.Parse("key A\nwait 10\nfrobnicate\nclick 1\nkey NoSuchKey");
        Assert(!result.Success, "Invalid script was accepted.");
        Assert(result.Errors.Select(error => error.Line).SequenceEqual([3, 4, 5]), string.Join("; ", result.Errors));
    }

    private static void ParserRejectsBlocks()
    {
        Assert(MacroParser.Parse("repeat 2\nkey A").Errors.Single().Line == 1, "Unclosed repeat was accepted.");
        Assert(!MacroParser.Parse("end").Success, "Stray end was accepted.");
        Assert(!MacroParser.Parse("else").Success, "else outside if was accepted.");
        Assert(!MacroParser.Parse("break").Success, "break outside a loop was accepted.");
        Assert(!MacroParser.Parse("if pixel 1 1 #GGGGGG\nend").Success, "Bad color was accepted.");
        Assert(!MacroParser.Parse("type \"open").Success, "Unclosed quote was accepted.");
        Assert(!MacroParser.Parse("repeat 0\nend").Success, "repeat 0 was accepted.");
        Assert(!MacroParser.Parse("wait 25h").Success, "A wait over 24 hours was accepted.");
    }

    private static void Durations()
    {
        Assert(MacroParser.Duration("500") == new MacroDuration(500, 500), "500");
        Assert(MacroParser.Duration("1.5s") == new MacroDuration(1500, 1500), "1.5s");
        Assert(MacroParser.Duration("2m") == new MacroDuration(120_000, 120_000), "2m");
        Assert(MacroParser.Duration("250ms") == new MacroDuration(250, 250), "250ms");
        Assert(MacroParser.Duration("1,5s") == new MacroDuration(1500, 1500), "decimal comma");
        Assert(MacroParser.Duration("300..900") == new MacroDuration(300, 900), "range");
        Throws(() => MacroParser.Duration("900..300"));
        Throws(() => MacroParser.Duration("abc"));
    }

    private static void Combos()
    {
        Assert(MacroKeys.TryParseCombo("Ctrl+Shift+S", out var keys) && keys.SequenceEqual(new ushort[] { 0x11, 0x10, 0x53 }), "Ctrl+Shift+S");
        Assert(MacroKeys.TryParseCombo("ctrl+-", out keys) && keys.SequenceEqual(new ushort[] { 0x11, 0xBD }), "Ctrl+-");
        Assert(MacroKeys.TryParseCombo("Alt+F4", out keys) && keys.SequenceEqual(new ushort[] { 0x12, 0x73 }), "Alt+F4");
        Assert(MacroKeys.TryParseCombo("vk0x41", out keys) && keys.Single() == 0x41, "vk0x41");
        Assert(MacroKeys.TryParseCombo("Num7", out keys) && keys.Single() == 0x67, "Num7");
        Assert(!MacroKeys.TryParseCombo("Ctrl+Ctrl", out _), "Duplicate key accepted.");
        Assert(!MacroKeys.TryParseCombo("Ctrl+Bogus", out _), "Unknown key accepted.");
        Assert(MacroKeys.Name(0xA2) == "Ctrl" && MacroKeys.Name(0x0D) == "Enter", "Canonical names are wrong.");
    }

    private static void Strings()
    {
        var tokens = MacroParser.Tokenize("type \"a \\\\ b \\\" c\\t\"  50");
        Assert(tokens.SequenceEqual(["type", "a \\ b \" c\t", "50"]), string.Join("|", tokens));
        Assert(MacroParser.Quote("a\"b\\c\nd") == "\"a\\\"b\\\\c\\nd\"", MacroParser.Quote("a\"b\\c\nd"));
        var round = MacroParser.Parse("type " + MacroParser.Quote("x\"y\\z\nw"));
        Assert(round.Program!.Nodes.OfType<MacroType>().Single().Text == "x\"y\\z\nw", "Quote does not round-trip.");
    }

    private static void Estimate()
    {
        var program = MacroParser.Parse("wait 100\nrepeat 3\nwait 1s\nend\nhold A 200").Program!;
        Assert(Math.Abs(program.EstimateDuration()!.Value.TotalMilliseconds - 3300) < 0.1, "Estimate is wrong.");
        Assert(MacroParser.Parse("repeat\nwait 1\nend").Program!.EstimateDuration() is null, "Endless loop had an estimate.");
        Assert(program.CountActions() == 4, $"Counted {program.CountActions()} actions.");
    }

    private static async Task PlaysShortcut()
    {
        var input = new FakeInput();
        await Run("key Ctrl+Shift+S\ntype \"hi\"\nclick right 5 6", input);
        Assert(input.Log.SequenceEqual([
            "down 11", "down 10", "down 53", "up 53", "up 10", "up 11",
            "type hi", "move 5,6", "bdown Right", "bup Right"]), string.Join(", ", input.Log));
    }

    private static async Task LoopsBreakStop()
    {
        var input = new FakeInput();
        await Run("""
            repeat 5
                key A
                repeat
                    key B
                    break
                end
            end
            repeat
                key C
                stop
            end
            key D
            """, input);
        var keys = input.Log.Where(entry => entry.StartsWith("down")).ToArray();
        Assert(keys.Count(entry => entry == "down 41") == 5 && keys.Count(entry => entry == "down 42") == 5 &&
               keys.Count(entry => entry == "down 43") == 1 && !keys.Contains("down 44"), string.Join(", ", keys));
    }

    private static async Task Conditions()
    {
        var input = new FakeInput { Pixel = 0x10FF20, Title = "Untitled - Notepad" };
        await Run("""
            if pixel 0 0 #12FD20 4
                key A
            else
                key B
            end
            if pixel 0 0 #000000
                key C
            end
            if not window "chrome"
                key D
            end
            while window "Notepad"
                key E
                status "changing"
            end
            """, input, onStatus: () => input.Title = "Chrome");
        var keys = input.Log.Where(entry => entry.StartsWith("down")).ToArray();
        Assert(keys.SequenceEqual(["down 41", "down 44", "down 45"]), string.Join(", ", keys));
    }

    private static async Task Calls()
    {
        var input = new FakeInput();
        var other = MacroParser.Parse("key B\nrepeat\nbreak\nend\nkey C").Program!;
        await Run("key A\ncall \"other\"\nkey D", input, resolve: name => name == "other" ? other : null);
        var keys = input.Log.Where(entry => entry.StartsWith("down")).ToArray();
        Assert(keys.SequenceEqual(["down 41", "down 42", "down 43", "down 44"]), string.Join(", ", keys));

        var self = MacroParser.Parse("call \"self\"").Program!;
        var fault = await RunExpectFault("call \"self\"", new FakeInput(), name => self);
        Assert(fault is MacroRuntimeException, $"Recursion produced {fault?.GetType().Name}.");
    }

    private static async Task RepeatCount()
    {
        var input = new FakeInput();
        var reason = await Run("key A", input, repeat: 4);
        Assert(reason == SessionEndReason.MacroCompleted && input.Log.Count(entry => entry == "down 41") == 4, $"{reason} {input.Log.Count}");

        // An endless macro without waits must still be stoppable and must not spin without yielding.
        var endless = new FakeInput();
        await using var engine = new ClickEngine(_ => ClickResult.Sent(Point.Empty, 1), macroInput: endless);
        engine.Start(Configuration("key A", 0));
        await Task.Delay(150);
        await engine.StopAsync().WaitAsync(TimeSpan.FromSeconds(2));
        var presses = endless.Log.Count(entry => entry == "down 41");
        Assert(presses > 0 && presses < 1000, $"Endless loop produced {presses} presses in 150 ms.");
    }

    private static async Task ReleasesOnStop()
    {
        var input = new FakeInput();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        input.OnLog = entry => { if (entry == "bdown Left") started.TrySetResult(); };
        await using var engine = new ClickEngine(_ => ClickResult.Sent(Point.Empty, 1), macroInput: input);
        engine.Start(Configuration("down Ctrl+Shift\nmdown left\nwait 1h", 1));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await engine.StopAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert(input.Log.Contains("bup Left") && input.Log.Contains("up 10") && input.Log.Contains("up 11"),
            string.Join(", ", input.Log));
    }

    private static async Task ClickLimit()
    {
        var input = new FakeInput();
        var reason = await Run("repeat\nclick\ndclick\nend", input, maxClicks: 5);
        var downs = input.Log.Count(entry => entry == "bdown Left");
        Assert(reason == SessionEndReason.ClickLimit && downs == 4, $"{reason}, {downs} physical clicks.");
    }

    private static async Task BlockedInput()
    {
        var input = new FakeInput { BlockKeys = true };
        var blocked = 0;
        await using var engine = new ClickEngine(_ => ClickResult.Sent(Point.Empty, 1), macroInput: input);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.ClickCompleted += result => { if (result.WasBlocked) Interlocked.Increment(ref blocked); };
        engine.Stopped += () => stopped.TrySetResult();
        engine.Start(Configuration("key Ctrl+A\nkey B", 1));
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert(blocked == 2 && !input.Log.Any(entry => entry.StartsWith("down")), $"blocked={blocked}: {string.Join(", ", input.Log)}");
    }

    private static async Task WaitTimeout()
    {
        var fault = await RunExpectFault("key A\nwaitpixel 1 1 #FFFFFF 0 timeout 120", new FakeInput { Pixel = 0 });
        Assert(fault is MacroRuntimeException { Line: 2 }, $"Got {fault}.");
    }

    private static async Task SpeedScales()
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        await Run("wait 400", new FakeInput(), speed: 4);
        Assert(timer.ElapsedMilliseconds is >= 80 and < 350, $"Scaled wait took {timer.ElapsedMilliseconds} ms.");
    }

    private static void RecorderShortcuts()
    {
        var events = new List<RecordedEvent>
        {
            Key(0, 0xA2, true), Key(10, 0x43, true), Key(40, 0x43, false),
            Key(60, 0x56, true), Key(90, 0x56, false), Key(100, 0xA2, false),
            Key(1000, 0x57, true), Key(1050, 0x57, true), Key(1100, 0x57, true), Key(2600, 0x57, false),
            Key(2700, 0x12, true), Key(2750, 0x12, false)
        };
        var script = MacroRecordingCompiler.Compile(events);
        Expect(script, "key Ctrl+C", "wait 20", "key Ctrl+V", "wait 910", "hold W 1.6s", "wait 100", "key Alt");

        var compact = MacroRecordingCompiler.Compile(events, new RecordingOptions(KeepTiming: false));
        // Compact pauses shorten long gaps to 50 ms but never lengthen a shorter real one.
        Expect(compact, "key Ctrl+C", "wait 20", "key Ctrl+V", "wait 50", "hold W 1.6s", "wait 50", "key Alt");
    }

    private static void RecorderMouse()
    {
        var events = new List<RecordedEvent>
        {
            Button(0, MacroButton.Left, true, 100, 100), Move(20, 101, 100), Button(60, MacroButton.Left, false, 101, 100),
            Button(200, MacroButton.Left, true, 101, 101), Button(250, MacroButton.Left, false, 101, 101),
            Button(1000, MacroButton.Right, true, 50, 50), Button(1040, MacroButton.Right, false, 50, 50),
            Button(2000, MacroButton.Left, true, 10, 10), Move(2100, 100, 10), Button(2400, MacroButton.Left, false, 300, 10),
            new(3000, RecordedKind.Wheel, Position: new Point(5, 5), Delta: -120),
            new(3050, RecordedKind.Wheel, Position: new Point(5, 5), Delta: -120)
        };
        var script = MacroRecordingCompiler.Compile(events);
        Expect(script, "dclick 100 100", "wait 750", "click right 50 50", "wait 960", "mdown left 10 10",
            "move 300 10 400", "mup left 300 10", "wait 600", "wheel -2 5 5");
    }

    private static void RecorderDragTime()
    {
        // The path is not recorded, so the drag becomes one move: it already lasts as long as the button was held.
        var drag = new List<RecordedEvent> { Button(0, MacroButton.Left, true, 10, 10), Button(900, MacroButton.Left, false, 300, 10), Key(1000, 0x41, true), Key(1050, 0x41, false) };
        Expect(MacroRecordingCompiler.Compile(drag), "mdown left 10 10", "move 300 10 900", "mup left 300 10", "wait 100", "key A");
        Expect(MacroRecordingCompiler.Compile(drag, new RecordingOptions(KeepTiming: false)),
            "mdown left 10 10", "move 300 10 900", "mup left 300 10", "wait 50", "key A");
        // A key pressed on the way keeps its moment; the move takes the time that is left.
        var withKey = new List<RecordedEvent>
        {
            Button(0, MacroButton.Left, true, 10, 10), Key(300, 0x20, true), Key(350, 0x20, false), Button(900, MacroButton.Left, false, 300, 10)
        };
        Expect(MacroRecordingCompiler.Compile(withKey), "mdown left 10 10", "wait 300", "key Space", "move 300 10 550", "mup left 300 10");
    }

    private static void RecorderTremblingClick()
    {
        var path = new RecordingOptions(IncludeMoves: true);
        var click = new List<RecordedEvent>
        {
            Button(0, MacroButton.Left, true, 100, 100), Raw(10, 1, 0), Move(11, 101, 100), Raw(20, 0, 1), Move(21, 101, 101),
            Button(80, MacroButton.Left, false, 101, 101)
        };
        Expect(MacroRecordingCompiler.Compile(click, path), "click 100 100");

        // In a game the cursor stands still while the camera turns: that turn must not be folded away.
        var camera = new List<RecordedEvent> { Button(0, MacroButton.Left, true, 100, 100) with { Locked = true } };
        for (var step = 1; step <= 10; step++) camera.Add(Raw(step * 10, 12, 0) with { Locked = true });
        camera.Add(Button(120, MacroButton.Left, false, 100, 100) with { Locked = true });
        var script = MacroRecordingCompiler.Compile(camera, path);
        Assert(script.Contains("mdown left", StringComparison.Ordinal) && script.Contains("moverel 1", StringComparison.Ordinal) &&
               script.Contains("mup left", StringComparison.Ordinal), script);
    }

    private static void RecorderModifierClick()
    {
        var events = new List<RecordedEvent>
        {
            Key(0, 0xA2, true), Button(100, MacroButton.Left, true, 7, 8), Button(150, MacroButton.Left, false, 7, 8),
            Key(300, 0xA2, false), Key(400, 0x41, true)
        };
        var script = MacroRecordingCompiler.Compile(events);
        Expect(script, "down Ctrl", "wait 100", "click 7 8", "wait 150", "up Ctrl", "wait 100", "down A", "up A");
    }

    private static void RecorderExactHolds()
    {
        // 300 ms is a hold, 80 ms a tap; a long press without moving stays a press, not a click.
        var events = new List<RecordedEvent>
        {
            Key(0, 0x57, true), Key(300, 0x57, false),
            Key(500, 0x41, true), Key(580, 0x41, false),
            Button(1000, MacroButton.Left, true, 10, 10), Button(1800, MacroButton.Left, false, 10, 10)
        };
        Expect(MacroRecordingCompiler.Compile(events),
            "hold W 300", "wait 200", "key A", "wait 420", "mdown left 10 10", "wait 800", "mup left 10 10");

        // With compact pauses the time a key or button stays held is still real.
        var held = new List<RecordedEvent>
        {
            Key(0, 0x57, true), Key(100, 0x20, true), Key(150, 0x20, false), Key(2000, 0x57, false),
            Button(3000, MacroButton.Left, true, 10, 10), Button(3700, MacroButton.Left, false, 10, 10)
        };
        Expect(MacroRecordingCompiler.Compile(held, new RecordingOptions(KeepTiming: false)),
            "down W", "wait 50", "key Space", "wait 1850", "up W", "wait 50", "mdown left 10 10", "wait 700", "mup left 10 10");
    }

    private static void RecorderMousePath()
    {
        // A straight 100 px stroke sampled every 10 ms, a 1 s rest, then a stroke down.
        var events = new List<RecordedEvent>();
        for (var step = 0; step <= 10; step++) events.Add(Move(step * 10, step * 10, 0));
        for (var step = 1; step <= 5; step++) events.Add(Move(1100 + step * 10, 100, step * 20));
        var script = MacroRecordingCompiler.Compile(events, new RecordingOptions(IncludeMoves: true));
        Expect(script, "move 0 0", "move 100 0 100", "wait 1010", "move 100 20", "move 100 100 40");
        Assert(MacroParser.Parse(script).Success, script);
    }

    private static RecordedEvent Raw(long time, int dx, int dy) => new(time, RecordedKind.RawMove, Position: new Point(dx, dy));

    private static void RecorderPathSpeed()
    {
        // Slow for 500 ms (50 px), then fast (200 px in 100 ms) along one straight line.
        var events = new List<RecordedEvent>();
        for (var step = 0; step <= 50; step++) events.Add(Move(step * 10, step, 0));
        for (var step = 1; step <= 10; step++) events.Add(Move(500 + step * 10, 50 + step * 20, 0));
        var script = MacroRecordingCompiler.Compile(events, new RecordingOptions(IncludeMoves: true));
        Assert(script.Contains("move 50 0 500", StringComparison.Ordinal) && script.Contains("move 250 0 100", StringComparison.Ordinal),
            "The change of speed must survive simplification:\n" + script);
        var compact = MacroRecordingCompiler.Compile(events, new RecordingOptions(IncludeMoves: true, KeepTiming: false));
        Assert(!compact.Contains("wait", StringComparison.Ordinal), "No pause may interrupt a continuous path in compact mode:\n" + compact);
    }

    private static void RecorderLockedCursor()
    {
        // A game keeps the cursor at the centre while the mouse turns the camera 300 counts right and 60 up.
        var events = new List<RecordedEvent>();
        for (var step = 1; step <= 30; step++)
        {
            events.Add(Raw(step * 5, 10, -2));
            events.Add(Move(step * 5, 960 + step % 2, 540));
        }
        events.Add(new RecordedEvent(200, RecordedKind.ButtonDown, Button: MacroButton.Left, Position: new Point(960, 540)));
        events.Add(new RecordedEvent(230, RecordedKind.ButtonUp, Button: MacroButton.Left, Position: new Point(960, 540)));
        var script = MacroRecordingCompiler.Compile(events, new RecordingOptions(IncludeMoves: true));
        var lines = script.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var relative = lines.Where(line => line.StartsWith("moverel ", StringComparison.Ordinal)).Select(line => line.Split(' ')).ToArray();
        Assert(relative.Length > 0 && relative.Sum(parts => int.Parse(parts[1], CultureInfo.InvariantCulture)) == 300 &&
               relative.Sum(parts => int.Parse(parts[2], CultureInfo.InvariantCulture)) == -60, "Raw motion must be kept exactly:\n" + script);
        Assert(!lines.Any(line => line.StartsWith("move ", StringComparison.Ordinal)) && lines.Contains("click"),
            "With a locked cursor there are no absolute moves and the click has no position:\n" + script);
        Assert(MacroParser.Parse(script).Success, script);

        // On the desktop the cursor follows the mouse: the raw motion is ignored.
        var desktop = new List<RecordedEvent>();
        for (var step = 1; step <= 30; step++)
        {
            desktop.Add(Raw(step * 5, 10, 0));
            desktop.Add(Move(step * 5, step * 15, 100));
        }
        var absolute = MacroRecordingCompiler.Compile(desktop, new RecordingOptions(IncludeMoves: true));
        Assert(!absolute.Contains("moverel", StringComparison.Ordinal) && absolute.Contains("move 450 100", StringComparison.Ordinal), absolute);
    }

    private static void RecorderGameJump()
    {
        var events = new List<RecordedEvent>();
        // In the chest: the cursor follows the mouse from (500, 500) to (700, 500).
        for (var step = 0; step <= 20; step++)
        {
            if (step > 0) events.Add(Raw(step * 10, 10, 0));
            events.Add(Move(step * 10, 500 + step * 10, 500));
        }
        // The chest closes: the game hides the cursor and puts it in the centre, then the mouse turns the camera.
        for (var step = 1; step <= 20; step++)
        {
            events.Add(Raw(200 + step * 10, -5, 3) with { Locked = true });
            events.Add(Move(200 + step * 10, 1920 + step % 2, 1080) with { Locked = true });
        }
        events.Add(new RecordedEvent(420, RecordedKind.ButtonDown, Button: MacroButton.Left, Position: new Point(1920, 1080), Locked: true));
        events.Add(new RecordedEvent(450, RecordedKind.ButtonUp, Button: MacroButton.Left, Position: new Point(1920, 1080), Locked: true));
        var script = MacroRecordingCompiler.Compile(events, new RecordingOptions(IncludeMoves: true));
        var lines = script.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert(lines.Contains("move 500 500") && lines.Contains("move 700 500 200"), "The chest part keeps its cursor path:\n" + script);
        Assert(!lines.Any(line => line.StartsWith("move 1920", StringComparison.Ordinal) || line.StartsWith("move 1921", StringComparison.Ordinal)),
            "The game's own jump to the centre must not be played:\n" + script);
        var relative = lines.Where(line => line.StartsWith("moverel ", StringComparison.Ordinal)).Select(line => line.Split(' ')).ToArray();
        Assert(relative.Sum(parts => int.Parse(parts[1], CultureInfo.InvariantCulture)) == -100 &&
               relative.Sum(parts => int.Parse(parts[2], CultureInfo.InvariantCulture)) == 60 && lines.Contains("click"),
            "The camera part is the mouse's own motion, the click has no position:\n" + script);

        // The game moves a visible cursor itself (no lock): the new spot is set at once, never swept to.
        var menu = new List<RecordedEvent>();
        for (var step = 0; step <= 10; step++)
        {
            if (step > 0) menu.Add(Raw(step * 10, 2, 0));
            menu.Add(Move(step * 10, 100 + step * 2, 100));
        }
        menu.Add(Move(105, 1500, 900));
        for (var step = 1; step <= 10; step++)
        {
            menu.Add(Raw(105 + step * 10, 2, 0));
            menu.Add(Move(105 + step * 10, 1500 + step * 2, 900));
        }
        var jump = MacroRecordingCompiler.Compile(menu, new RecordingOptions(IncludeMoves: true));
        var jumpLines = jump.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert(jumpLines.Contains("move 1500 900") && !jumpLines.Any(line => line.StartsWith("move 1500 900 ", StringComparison.Ordinal)) &&
               jumpLines.Contains("move 1520 900 100"), "A jump made by the app is set instantly:\n" + jump);
        Assert(MacroParser.Parse(script).Success && MacroParser.Parse(jump).Success, script + jump);
    }

    private static async Task LockedAbsolutePlayback()
    {
        var input = new FakeInput { Locked = true };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await Run("move 100 100\nmove 300 100 150\nmoverel 20 0 50", input);
        watch.Stop();
        Assert(!input.Log.Any(entry => entry.StartsWith("move ", StringComparison.Ordinal)) &&
               input.Log.Where(entry => entry.StartsWith("by ", StringComparison.Ordinal)).Sum(entry => int.Parse(entry[3..].Split(',')[0], CultureInfo.InvariantCulture)) == 20,
            string.Join(" | ", input.Log));
        Assert(watch.ElapsedMilliseconds >= 190, $"Skipped moves must still take their time: {watch.ElapsedMilliseconds} ms.");
    }

    private static async Task TailHandsMouseBack()
    {
        // Three seconds of drifting moves after the last key; the person grabs the mouse 150 ms into them.
        var tail = string.Join("\n", Enumerable.Range(1, 10).Select(step => $"moverel {step} 1 300"));
        var input = new FakeInput();
        input.OnLog = entry => { if (entry == "up 41") _ = Task.Delay(150).ContinueWith(_ => input.UserTakeovers++); };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var reason = await Run("key A\n" + tail, input);
        Assert(reason == SessionEndReason.MacroCompleted && watch.ElapsedMilliseconds < 900, $"{reason} after {watch.ElapsedMilliseconds} ms.");

        // Before the last action the person's mouse does not interrupt anything.
        var busy = new FakeInput();
        busy.OnLog = entry => { if (entry == "up 41") busy.UserTakeovers++; };
        await Run("key A\nmove 50 50 100\nkey B", busy);
        Assert(busy.Log.Contains("down 42"), "A macro with actions left must continue: " + string.Join(" | ", busy.Log));
    }

    private static async Task ClickIsHeld()
    {
        var input = new FakeInput();
        var times = new Dictionary<string, long>();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        input.OnLog = entry => times.TryAdd(entry, watch.ElapsedMilliseconds);
        await Run("click 10 20", input);
        Assert(times["bup Left"] - times["bdown Left"] >= 15, $"Held {times["bup Left"] - times["bdown Left"]} ms.");
    }

    private static async Task PathPlayback()
    {
        var input = new FakeInput();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        // A recorded path: many short pieces, several shorter than a default timer tick.
        var script = "move 0 0\n" + string.Join("\n", Enumerable.Range(1, 40).Select(step => $"move {step * 10} 0 10"));
        await Run(script, input);
        watch.Stop();
        var xs = input.Log.Where(entry => entry.StartsWith("move ", StringComparison.Ordinal))
            .Select(entry => int.Parse(entry[5..entry.IndexOf(',')], CultureInfo.InvariantCulture)).ToArray();
        Assert(xs[^1] == 400 && xs.Zip(xs.Skip(1)).All(pair => pair.Second >= pair.First), "The path must only move forward: " + string.Join(",", xs));
        Assert(watch.ElapsedMilliseconds is >= 380 and < 700, $"400 ms of path took {watch.ElapsedMilliseconds} ms.");
        Assert(xs.Length >= 30, $"The path must be played in many small steps, not jumps: {xs.Length}.");
    }

    private static async Task LockedPlayback()
    {
        var input = new FakeInput { Locked = true };
        await Run("moverel 100 -40 100\nmoverel 50 0 50", input);
        var by = input.Log.Where(entry => entry.StartsWith("by ", StringComparison.Ordinal))
            .Select(entry => entry[3..].Split(',').Select(value => int.Parse(value, CultureInfo.InvariantCulture)).ToArray()).ToArray();
        Assert(by.Length > 2 && by.Sum(item => item[0]) == 150 && by.Sum(item => item[1]) == -40 &&
               !input.Log.Any(entry => entry.StartsWith("move ", StringComparison.Ordinal)), string.Join(" | ", input.Log));
    }

    private static void English(Action check)
    {
        var (ui, culture) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try { check(); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, culture); }
    }

    private static void StepsDescribe()
    {
        var steps = MacroSteps.Build("# Farm\nrepeat 3\n  hold W 1.5s\n\n  click right 10 20\n  wait 200..400\nend\nfrobnicate");
        string Row(MacroStep step) => $"{step.Depth}|{step.Kind}|{step.Title}|{step.Detail}";
        var rows = steps.Select(Row).ToArray();
        string[] expected =
        [
            "0|Comment|Farm|",
            "0|Flow|Repeat 3 times|",
            "1|Keyboard|Hold W|1.5 s",
            "1|Mouse|Click right|10, 20",
            "1|Wait|Wait|200 ms – 400 ms",
            "0|End|End of block|",
            "0|Other|frobnicate|"
        ];
        Assert(rows.SequenceEqual(expected), string.Join("\n", rows));
        Assert(steps[2].Line == 2 && steps[3].Line == 4, "Steps must keep their script line numbers.");
        Assert(steps[^1].Error is not null && steps.Take(6).All(step => step.Error is null), "Only the unknown command is an error.");
        Assert(MacroSteps.Describe("if not window \"Chat\"").Title == "If the window is not «Chat»", MacroSteps.Describe("if not window \"Chat\"").Title);
        Assert(MacroSteps.Describe("wheel -3").Title == "Scroll down ×3", MacroSteps.Describe("wheel -3").Title);
    }

    private static void StepsRanges()
    {
        string[] lines = ["key A", "repeat 2", "    key B", "    if window \"x\"", "        key C", "    end", "end", "", "key D"];
        Assert(MacroSteps.Span(lines, 2, 2) == (2, 2), "A plain step is its own span.");
        Assert(MacroSteps.Span(lines, 4, 8) == (1, 8), "A span leaving a block must take the whole block: " + MacroSteps.Span(lines, 4, 8));
        Assert(MacroSteps.Span(lines, 0, 3) == (0, 6), "A span entering a block must take it whole: " + MacroSteps.Span(lines, 0, 3));
        Assert(MacroSteps.Span(lines, 2, 4) == (2, 5), "A span inside a block must only close the inner one: " + MacroSteps.Span(lines, 2, 4));

        var fragment = MacroSteps.Fragment(lines, 3, 4);
        Assert(fragment.SequenceEqual(["if window \"x\"", "    key C", "end"]), "Fragment: " + string.Join(" | ", fragment));
        Assert(MacroParser.Parse(string.Join("\n", MacroSteps.Fragment(lines, 0, 8))).Success, "The whole macro copies as a valid script.");

        Assert(MacroSteps.Clean("\r\n\r\nkey A  \r\n\r\nwait 5\r\n\r\n").SequenceEqual(["key A", "", "wait 5"]), "Clean must trim the edges only.");
        Assert(MacroSteps.Clean("  \n ").Length == 0 && MacroSteps.Embed("X", "\n").Length == 0, "Nothing to insert must stay empty.");
        var embed = MacroSteps.Embed("Login", "key A\nwait 5\n");
        Assert(embed.Length == 3 && embed[0].StartsWith('#') && embed[0].Contains("Login", StringComparison.Ordinal) && embed[2] == "wait 5",
            "Embed: " + string.Join(" | ", embed));

        // Pasting a fragment inside a block indents it to the block.
        var pasted = MacroSteps.InsertAfter(lines, 2, fragment, out var at);
        Assert(at == 3 && pasted[3] == "    if window \"x\"" && pasted[4] == "        key C" && MacroParser.Parse(string.Join("\n", pasted)).Success,
            "Paste: " + string.Join(" | ", pasted));

        var removed = MacroSteps.RemoveRange(lines, 2, 3, out var first, out var count);
        Assert(first == 2 && count == 4 && removed.SequenceEqual(["key A", "repeat 2", "end", "", "key D"]), "RemoveRange: " + string.Join(" | ", removed));
        var copy = MacroSteps.DuplicateRange(lines, 0, 0, out var newFirst, out var copied);
        Assert(newFirst == 1 && copied == 1 && copy[1] == "key A" && copy.Length == 10, "DuplicateRange: " + string.Join(" | ", copy));

        var down = MacroSteps.MoveRange(lines, 0, 1, 1, out var downFirst)!;
        Assert(downFirst == 1 && down.SequenceEqual(["key D", "key A", "repeat 2", "    key B", "    if window \"x\"", "        key C", "    end", "end", ""]),
            "MoveRange down: " + string.Join(" | ", down) + " @" + downFirst);
        Assert(MacroSteps.MoveRange(lines, 0, 8, -1, out _) is null && MacroSteps.MoveRange(lines, 0, 8, 1, out _) is null, "The whole macro cannot move.");
        Assert(MacroSteps.Move(lines, 8, -1, out var single)!.SequenceEqual(MacroSteps.MoveRange(lines, 8, 8, -1, out var range)!) && single == range,
            "Move and MoveRange must agree for one step.");
    }

    private static void StepsStructure()
    {
        string[] lines = ["key A", "repeat 2", "    key B", "    if window \"x\"", "        key C", "    end", "end", "", "key D"];
        Assert(MacroSteps.Unit(lines, 1) == (1, 6) && MacroSteps.Unit(lines, 5) == (3, 5) && MacroSteps.Unit(lines, 2) == (2, 2), "Block units are wrong.");

        var up = MacroSteps.Move(lines, 8, -1, out var upIndex)!;
        // Blank lines stay where they are; the step moves past them into the block above.
        Assert(up.SequenceEqual(["key A", "repeat 2", "    key B", "    if window \"x\"", "        key C", "    end", "", "    key D", "end"]) && upIndex == 7,
            string.Join(" | ", up) + " @" + upIndex);
        var block = MacroSteps.Move(lines, 1, -1, out var blockIndex)!;
        Assert(block.SequenceEqual(["repeat 2", "    key B", "    if window \"x\"", "        key C", "    end", "end", "key A", "", "key D"]) && blockIndex == 0,
            string.Join(" | ", block));
        Assert(MacroSteps.Move(lines, 0, -1, out _) is null && MacroSteps.Move(lines, 8, 1, out _) is null, "Moving past the edge must be refused.");

        var removed = MacroSteps.Remove(lines, 6, out var count);
        Assert(count == 6 && removed.SequenceEqual(["key A", "", "key D"]), string.Join(" | ", removed));
        var copy = MacroSteps.Duplicate(lines, 3, out var copyIndex);
        Assert(copyIndex == 6 && copy.Length == 12 && copy[6] == "    if window \"x\"" && MacroParser.Parse(string.Join("\n", copy)).Success, string.Join(" | ", copy));
        var inserted = MacroSteps.InsertAfter(lines, 1, ["wait 5"], out var insertIndex);
        Assert(insertIndex == 2 && inserted[2] == "    wait 5", string.Join(" | ", inserted));
        var appended = MacroSteps.InsertAfter([""], -1, ["key Z"], out var appendIndex);
        Assert(appended.SequenceEqual(["key Z"]) && appendIndex == 0, string.Join(" | ", appended));
    }

    private static void StepFields()
    {
        string[] lines =
        [
            "key Ctrl+C x3", "key A", "hold W 1.5s", "down Shift", "type \"Hi \\\"you\\\"\" 30", "click 10 20", "click right",
            "dclick 5 6 x2", "mdown right 1 2", "mup left", "move 300 400 250", "moverel -5 5", "wheel -3 7 8", "hwheel 2",
            "wait 200..400", "repeat 5", "repeat", "focus \"Notepad\"", "call \"Other\"", "status \"Step\"",
            "waitwindow \"Game\" timeout 10s", "if pixel 1 2 #FFFFFF 5"
        ];
        foreach (var line in lines)
        {
            var template = MacroSteps.Template(line);
            Assert(template.Compose() == line, $"{line} → {template.Compose()}");
            Assert(MacroSteps.Validate(line) is null, $"{line}: {MacroSteps.Validate(line)}");
        }
        Assert(MacroSteps.Template("if pixel 1 2 #FFFFFF 5").IsRaw, "Conditions are edited as a command line.");

        var hold = MacroSteps.Template("hold W 1.5s");
        hold.Fields[0].Value = "Ctrl+Space";
        hold.Fields[1].Value = "800";
        Assert(hold.Compose() == "hold Ctrl+Space 800", hold.Compose());
        var click = MacroSteps.Template("click 10 20");
        click.Fields[0].Value = "middle";
        click.Fields[1].Value = "";
        click.Fields[2].Value = "2";
        Assert(click.Compose() == "click middle x2", click.Compose());
        Assert(MacroSteps.Validate("hold W") is not null && MacroSteps.Validate("repeat 0") is not null, "Bad steps must not validate.");
        Assert(!MacroSteps.CanEdit("end") && !MacroSteps.CanEdit("  else") && MacroSteps.CanEdit("break"), "else/end are not editable on their own.");
    }

    private static void StepSpaces()
    {
        foreach (var line in new[] { "type \" \"", "type \"  \" 30", "type \" word \"", "type \"a\\n\"", "type \"\\t\"" })
        {
            var composed = MacroSteps.Template(line).Compose();
            Assert(composed == line, $"{line} → {composed}");
        }
    }

    private static void RecorderOutputParses()
    {
        var random = new Random(7);
        for (var trial = 0; trial < 200; trial++)
        {
            var events = new List<RecordedEvent>();
            long time = 0;
            for (var index = 0; index < 40; index++)
            {
                time += random.Next(1, 700);
                var kind = (RecordedKind)random.Next(0, 6);
                var keys = new ushort[] { 0xA2, 0xA0, 0x12, 0x41, 0x42, 0x0D, 0x77 };
                events.Add(new RecordedEvent(time, kind, keys[random.Next(keys.Length)],
                    (MacroButton)random.Next(0, 5), new Point(random.Next(0, 50), random.Next(0, 50)),
                    random.Next(-2, 3) * 120, random.Next(2) == 0));
            }
            var script = MacroRecordingCompiler.Compile(events, new RecordingOptions(random.Next(2) == 0, random.Next(2) == 0));
            var result = MacroParser.Parse(script);
            Assert(result.Success, $"Trial {trial}: {string.Join("; ", result.Errors)}\n{script}");
        }
    }

    private static void Library()
    {
        var directory = Path.Combine(Path.GetTempPath(), "bench-macro-checks-" + Guid.NewGuid().ToString("N"));
        try
        {
            var library = new MacroLibrary(directory);
            Assert(library.List().Count == 0, "New library is not empty.");
            library.Save("First", "key A");
            library.Save("second", "key B");
            Assert(library.List().SequenceEqual(["First", "second"]), string.Join(", ", library.List()));
            Assert(library.UniqueName("First") == "First 2", library.UniqueName("First"));
            library.Rename("First", "Renamed");
            Assert(library.Load("Renamed") == "key A" && !library.Exists("First"), "Rename lost content.");
            Assert(library.Resolve("Renamed") is not null, "Resolve failed.");
            library.Save("Broken", "nonsense");
            Assert(library.Resolve("Broken") is null, "Broken macro resolved.");
            Throws(() => library.Save("bad/name", "key A"));
            Throws(() => library.Rename("Renamed", "second"));
            library.Delete("Renamed");
            Assert(!library.Exists("Renamed"), "Delete failed.");
            Assert(MacroLibrary.Clean("a:b*c ") == "a_b_c", MacroLibrary.Clean("a:b*c "));
        }
        finally
        {
            try { Directory.Delete(directory, true); } catch { }
        }
    }

    private static void HistoryVersions()
    {
        var history = new ScriptHistory("key A\r\nkey B\r\nkey C");
        Assert(!history.CanUndo && !history.CanRedo && history.Undo() is null && history.Redo() is null, "A new history has nothing to undo.");
        history.Record("key A\r\nkey B\r\nkey C");
        Assert(!history.CanUndo, "The same text is not a change.");
        history.Record("key A\r\nkey C", before: (1, 1), after: (1, 1));
        history.Record("key A\r\nkey C\r\nwait 150\r\nwait 160");
        Assert(history.Undo() is { FirstLine: 1, LastLine: 1 } && history.Text == "key A\r\nkey C", "Undo of typed lines.");
        Assert(history.Redo() is { FirstLine: 2, LastLine: 3 } && !history.CanRedo, "Redo shows the typed lines.");
        history.Undo();
        Assert(history.Undo() is { FirstLine: 1, LastLine: 1 } && history.Text == "key A\r\nkey B\r\nkey C" && !history.CanUndo,
            "Undo selects the step that returned.");
        history.Record("key Z");
        Assert(history.CanUndo && !history.CanRedo, "A new change replaces the undone ones.");

        // Any series of edits comes back step by step, also when neighbouring lines look alike.
        string[] lines = ["key A", "key A", "key B", "wait 100", "wait 110", "", "    key A", "type \"😀\"", "type \"😁\"", "type \"🙀\""];
        var random = new Random(26);
        for (var run = 0; run < 300; run++)
        {
            var script = Enumerable.Range(0, random.Next(6)).Select(_ => lines[random.Next(lines.Length)]).ToList();
            var versions = new List<string> { string.Join("\r\n", script) };
            history = new ScriptHistory(versions[0]);
            for (var step = 0; step < 25; step++)
            {
                var at = random.Next(script.Count + 1);
                if (random.Next(3) == 0 && at < script.Count) script.RemoveRange(at, random.Next(1, script.Count - at + 1));
                else if (random.Next(2) == 0 && at < script.Count) script[at] = lines[random.Next(lines.Length)];
                else script.InsertRange(at, Enumerable.Range(0, random.Next(1, 4)).Select(_ => lines[random.Next(lines.Length)]));
                var next = string.Join("\r\n", script);
                if (next == versions[^1]) continue;
                history.Record(next);
                versions.Add(next);
            }
            var shown = versions[^1];
            for (var index = versions.Count - 2; index >= 0; index--) Follow(history.Undo(), versions[index]);
            Assert(!history.CanUndo && history.CanRedo == versions.Count > 1, "Everything is undone.");
            for (var index = 1; index < versions.Count; index++) Follow(history.Redo(), versions[index]);
            Assert(!history.CanRedo, "Everything is redone.");

            // The same replacement in the text box must lead to the same text.
            void Follow(ScriptEdit? edit, string expected)
            {
                Assert(edit is not null, "A step is missing.");
                var removed = shown.Substring(edit!.Start, edit.Length);
                foreach (var part in new[] { removed, edit.Text })
                    Assert(part.Length == 0 || part[0] != '\n' && part[^1] != '\r' && !char.IsLowSurrogate(part[0]) && !char.IsHighSurrogate(part[^1]),
                        $"“{part}” splits a character.");
                shown = shown.Remove(edit.Start, edit.Length).Insert(edit.Start, edit.Text);
                Assert(shown == expected && history.Text == expected, $"Got:\n{shown}\nExpected:\n{expected}");
                Assert(edit.FirstLine <= edit.LastLine && edit.LastLine <= expected.Count(character => character == '\n'), $"Lines {edit.FirstLine}–{edit.LastLine}.");
            }
        }
    }

    private static void HistoryLimits()
    {
        var history = new ScriptHistory("key A");
        history.Record("key A\r\nkey C", before: (0, 0), after: (1, 1));
        history.Record("key A\r\nkey Ctrl+V", before: (1, 1), after: (1, 1));
        history.Join();
        Assert(history.Text == "key A\r\nkey Ctrl+V" && !history.CanRedo, history.Text);
        Assert(history.Undo() is { FirstLine: 0, LastLine: 0 } && history.Text == "key A" && !history.CanUndo, "One step back removes the added step.");
        Assert(history.Redo() is { FirstLine: 1, LastLine: 1 } && history.Text == "key A\r\nkey Ctrl+V", "One step forward brings it back filled in.");
        history.Join();
        Assert(history.CanUndo && history.Undo() is not null && history.Text == "key A", "A single change has nothing to join with.");

        // Every one of these replaces the whole text: about half of the limit each.
        history = new ScriptHistory(string.Empty);
        for (var version = 'a'; version <= 'f'; version++) history.Record(new string(version, ScriptHistory.MaximumCharacters / 4));
        var steps = 0;
        while (history.Undo() is not null) steps++;
        Assert(steps == 2 && history.Text[0] == 'd', $"{steps} steps back to “{history.Text[..1]}”.");
        history.Record(new string('z', ScriptHistory.MaximumCharacters * 2));
        Assert(history.Undo() is not null && history.Text[0] == 'd', "The last change can always be undone.");
    }

    private static void RenameCalls()
    {
        var directory = Path.Combine(Path.GetTempPath(), "bench-macro-checks-" + Guid.NewGuid().ToString("N"));
        var readOnly = Path.Combine(directory, "Main" + MacroLibrary.Extension);
        try
        {
            var library = new MacroLibrary(directory);
            library.Save("Farm", "wait 1s\ncall \"farm\"\n");
            library.Save("Farm 2", "key B");
            library.Save("Main", "# call \"Farm\"\r\nrepeat 2\r\n    CALL   farm   // twice\r\n    call \"Farm\"// again\r\nend\r\n" +
                "type \"call Farm\"\r\ncall \"Farm 2\"\r\nrun Farm");
            library.Save("Broken", "call \"Farm\" extra\r\ncall \"Farm\r\ncall Farm");
            library.SetDisabled(["Main"]);
            var untouched = File.GetLastWriteTimeUtc(Path.Combine(directory, "Farm 2" + MacroLibrary.Extension));

            var (updated, failed) = library.Rename("Farm", "Ore #1 & 50%");
            Assert(updated.Order().SequenceEqual(["Broken", "Main", "Ore #1 & 50%"]) && failed.Count == 0, string.Join(", ", updated));
            Assert(library.Load("Ore #1 & 50%") == "wait 1s\ncall \"Ore #1 & 50%\"\n", library.Load("Ore #1 & 50%")!);
            Assert(library.Load("Main") == "# call \"Farm\"\r\nrepeat 2\r\n    CALL   \"Ore #1 & 50%\"   // twice\r\n    call \"Ore #1 & 50%\"// again\r\nend\r\n" +
                "type \"call Farm\"\r\ncall \"Farm 2\"\r\nrun \"Ore #1 & 50%\"", library.Load("Main")!);
            Assert(library.Resolve("Main")!.Calls.Order().SequenceEqual(["Farm 2", "Ore #1 & 50%"]) && !library.IsEnabled("Main"),
                "The updated macro must stay valid and switched off.");
            Assert(library.Load("Broken") == "call \"Farm\" extra\r\ncall \"Farm\r\ncall \"Ore #1 & 50%\"", "Lines with errors stay as they are.");
            Assert(File.GetLastWriteTimeUtc(Path.Combine(directory, "Farm 2" + MacroLibrary.Extension)) == untouched, "Other macros are not written.");

            File.SetAttributes(readOnly, FileAttributes.ReadOnly);
            (updated, failed) = library.Rename("Ore #1 & 50%", "Ore");
            Assert(library.Exists("Ore") && !library.Exists("Ore #1 & 50%") && failed.SequenceEqual(["Main"]) && updated.Order().SequenceEqual(["Broken", "Ore"]),
                "A macro that cannot be written is named and does not stop the rename.");
            Assert(Directory.GetFiles(directory, "*.tmp").Length == 0, "No temporary files are left.");
        }
        finally
        {
            try { File.SetAttributes(readOnly, FileAttributes.Normal); } catch { }
            try { Directory.Delete(directory, true); } catch { }
        }
    }

    private static void DisabledMacros()
    {
        var directory = Path.Combine(Path.GetTempPath(), "bench-macro-checks-" + Guid.NewGuid().ToString("N"));
        try
        {
            var library = new MacroLibrary(directory);
            library.Save("One", "key A");
            library.Save("Two", "key B");
            library.SetDisabled(["ONE", null, "Gone"]);
            Assert(!library.IsEnabled("One") && library.IsEnabled("Two"), "Names are compared without case.");
            Assert(library.List().SequenceEqual(["One", "Two"]) && library.Resolve("One") is not null,
                "A macro that is off stays in the library and can be called.");
            library.Rename("One", "Renamed");
            Assert(!library.IsEnabled("Renamed") && library.IsEnabled("One"), "The switch must follow a rename.");
            library.Save("Renamed", "key C");
            Assert(!library.IsEnabled("Renamed"), "Editing must not switch a macro on.");
            library.SetDisabled(library.Disabled);
            Assert(!library.IsEnabled("Renamed"), "Setting the same names must keep them.");
            library.Delete("Renamed");
            library.Save("Renamed", "key D");
            library.Save("Gone", "key E");
            Assert(library.IsEnabled("Renamed") && library.IsEnabled("Gone"), "A new macro starts switched on.");
            library.SetDisabled(null);
            Assert(library.Disabled.Count == 0, "Settings without the list switch nothing off.");
        }
        finally
        {
            try { Directory.Delete(directory, true); } catch { }
        }
    }

    private static void LongNames()
    {
        var directory = Path.Combine(Path.GetTempPath(), "bench-macro-checks-" + Guid.NewGuid().ToString("N"));
        try
        {
            var library = new MacroLibrary(directory);
            for (var length = 50; length <= 62; length++)
            {
                var name = MacroLibrary.Clean(new string((char)('A' + length - 50), length));
                for (var copy = 0; copy < 12; copy++) library.Save(library.UniqueName(name), "key A");
            }
            Assert(library.List().Count == 13 * 12, $"Saved {library.List().Count} macros.");
            foreach (var awkward in new[] { "a . .", " . ", "...", "a/b?", new string('x', 59) + ". y", new string('x', 58) + "  .y", "\t", null })
                Assert(MacroLibrary.IsValidName(MacroLibrary.Clean(awkward)), $"Clean gave “{MacroLibrary.Clean(awkward)}”.");
        }
        finally
        {
            try { Directory.Delete(directory, true); } catch { }
        }
    }

    private static void Examples()
    {
        foreach (var culture in new[] { "ru-RU", "en-US" })
        {
            var previous = System.Globalization.CultureInfo.CurrentUICulture;
            var directory = Path.Combine(Path.GetTempPath(), "bench-macro-example-" + Guid.NewGuid().ToString("N"));
            try
            {
                System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo(culture);
                var library = new MacroLibrary(directory);
                library.SeedIfEmpty();
                var name = library.List().Single();
                var result = MacroParser.Parse(library.Load(name));
                Assert(result.Success, $"{culture}: {string.Join("; ", result.Errors)}");
            }
            finally
            {
                System.Globalization.CultureInfo.CurrentUICulture = previous;
                try { Directory.Delete(directory, true); } catch { }
            }
        }
    }

    private static void PackageRoundTrip()
    {
        var store = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Main"] = "key A\r\ncall \"Helper\"\r\ncall \"Missing\"",
            ["Helper"] = "repeat 2\r\n    call \"Leaf\"\r\nend",
            ["Leaf"] = "# leaf\r\nclick 10 20",
            ["Unrelated"] = "key Z"
        };
        var text = MacroPackage.Pack("Main", name => store.GetValueOrDefault(name), new Size(1920, 1080), out var missing);
        var content = MacroPackage.Unpack(text, "ignored");
        Assert(missing.SequenceEqual(["Missing"]), string.Join(",", missing));
        Assert(content.Screen == new Size(1920, 1080), $"Screen {content.Screen}.");
        Assert(content.Entries.Select(entry => entry.Name).SequenceEqual(["Main", "Helper", "Leaf"]),
            string.Join(",", content.Entries.Select(entry => entry.Name)));
        foreach (var entry in content.Entries)
            Assert(entry.Script == store[entry.Name], $"{entry.Name} changed:\n{entry.Script}");
    }

    private static void PlainImport()
    {
        var content = MacroPackage.Unpack("key A\nwait 10", "Friend's: macro");
        Assert(content.Entries.Single().Name == "Friend's_ macro" && content.Entries[0].Script == "key A\r\nwait 10" && content.Screen is null,
            content.Entries.Single().Name);
    }

    private static void ImportConflicts()
    {
        var existing = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Main"] = "key OTHER_VERSION_IS_MINE",
            ["Main 2"] = "key B",
            ["Leaf"] = "click 10 20"
        };
        var plan = MacroPackage.PlanImport([
            new MacroPackageEntry("Main", "call \"Helper\"\r\n    CALL \"leaf\""),
            new MacroPackageEntry("Helper", "call \"Main\" // the one from this file"),
            new MacroPackageEntry("Leaf", "click 10 20\r\n")
        ], name => existing.GetValueOrDefault(name));
        Assert(plan[0].Status == MacroImportStatus.Renamed && plan[0].TargetName == "Main 3", $"{plan[0].Status} {plan[0].TargetName}");
        Assert(plan[1].Status == MacroImportStatus.New && plan[1].Script == "call \"Main 3\" // the one from this file", plan[1].Script);
        Assert(plan[2].Status == MacroImportStatus.AlreadyPresent, plan[2].Status.ToString());
        Assert(plan[0].Script == "call \"Helper\"\r\n    CALL \"leaf\"", plan[0].Script);
        Assert(plan.All(item => item.Errors.Count == 0), "Unexpected parse errors.");
    }

    private static void ImportRisks()
    {
        var risks = MacroPackage.DescribeRisks(["repeat\r\n    key Win+R\r\n    type \"cmd\"\r\nend", "key Alt+F4"]);
        Assert(risks.Count == 4, string.Join(" | ", risks));
        Assert(MacroPackage.UsesScreenCoordinates("repeat 2\r\nclick 5 5\r\nend") &&
               !MacroPackage.UsesScreenCoordinates("click\r\nmoverel 5 5\r\nkey A"), "Coordinate detection is wrong.");
    }

    private static void ImportRiskyKeys()
    {
        foreach (var script in new[] { "key Win+R", "hold Win+R 100", "key RWin+R", "down Win", "down RWin", "hold RWin 1s" })
            Assert(MacroPackage.DescribeRisks([script]).Count == 1, $"“{script}” must be pointed out as a Windows shortcut.");
        foreach (var script in new[] { "key Alt+F4", "key RAlt+F4", "hold Alt+F4 50" })
            Assert(MacroPackage.DescribeRisks([script]).Count == 1, $"“{script}” must be pointed out as closing windows.");
        Assert(MacroPackage.DescribeRisks(["key A\r\nhold Shift+W 1s\r\ndown Ctrl\r\nup Ctrl\r\nkey F4"]).Count == 0, "Ordinary keys are not risky.");
    }

    private static void ImportNumberedNames()
    {
        var mine = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Recording"] = "key Z" };
        var plan = MacroPackage.PlanImport(
            [new MacroPackageEntry("Recording", "call \"Recording 2\""), new MacroPackageEntry("Recording 2", "key A")], mine.GetValueOrDefault);
        Assert(plan.Count == 2, $"Imported {plan.Count} of 2 macros.");
        Assert(plan.Select(item => item.TargetName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 2, "Two macros got one name.");
        var second = plan.Single(item => item.SourceName == "Recording 2");
        Assert(plan.Single(item => item.SourceName == "Recording").Script == $"call \"{second.TargetName}\"", "The call must reach the second macro.");
    }

    private static void ImportLongNames()
    {
        for (var length = 55; length <= 60; length++)
        {
            var name = new string('n', length);
            var mine = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [name] = "key Z" };
            for (var copy = 0; copy < 12; copy++)
            {
                var script = $"key A x{copy + 2}";
                var plan = Task.Run(() => MacroPackage.PlanImport([new MacroPackageEntry(name, script)], mine.GetValueOrDefault));
                Assert(plan.Wait(TimeSpan.FromSeconds(2)), $"No free name was found for a name of {length} characters.");
                var item = plan.Result.Single();
                Assert(MacroLibrary.IsValidName(item.TargetName) && mine.TryAdd(item.TargetName, script), $"“{item.TargetName}” is not a free valid name.");
            }
        }
    }

    // ----- helpers -----

    private static ClickConfiguration Configuration(string script, int repeat, Func<string, MacroProgram?>? resolve = null,
        long maxClicks = 0, double speed = 1)
    {
        var parsed = MacroParser.Parse(script);
        Assert(parsed.Success, string.Join("; ", parsed.Errors));
        return new ClickConfiguration(ClickMode.Macro, MouseAction.Left, TargetMode.Cursor, Point.Empty, 0, 20, 0.1, 0.1, 2, 50, 0.1,
            IntPtr.Zero, maxClicks, 0, new MacroRunOptions(parsed.Program!, repeat, speed, 0, resolve));
    }

    private static async Task<SessionEndReason?> Run(string script, FakeInput input, int repeat = 1,
        Func<string, MacroProgram?>? resolve = null, long maxClicks = 0, double speed = 1, Action? onStatus = null)
    {
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        SessionEndReason? reason = null;
        Exception? fault = null;
        await using var engine = new ClickEngine(_ => ClickResult.Sent(Point.Empty, 1), macroInput: input);
        engine.SessionCompleted += completed => reason = completed;
        engine.Faulted += error => fault = error;
        engine.Stopped += () => stopped.TrySetResult();
        engine.MacroStatus += _ => onStatus?.Invoke();
        engine.Start(Configuration(script, repeat, resolve, maxClicks, speed));
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (fault is not null) throw new InvalidOperationException("Macro faulted.", fault);
        return reason;
    }

    private static async Task<Exception?> RunExpectFault(string script, FakeInput input, Func<string, MacroProgram?>? resolve = null)
    {
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Exception? fault = null;
        await using var engine = new ClickEngine(_ => ClickResult.Sent(Point.Empty, 1), macroInput: input);
        engine.Faulted += error => fault = error;
        engine.Stopped += () => stopped.TrySetResult();
        engine.Start(Configuration(script, 1, resolve));
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5));
        return fault;
    }

    private static RecordedEvent Key(long time, ushort key, bool down) =>
        new(time, down ? RecordedKind.KeyDown : RecordedKind.KeyUp, key);

    private static RecordedEvent Button(long time, MacroButton button, bool down, int x, int y) =>
        new(time, down ? RecordedKind.ButtonDown : RecordedKind.ButtonUp, Button: button, Position: new Point(x, y));

    private static RecordedEvent Move(long time, int x, int y) => new(time, RecordedKind.Move, Position: new Point(x, y));

    private static void Expect(string script, params string[] lines)
    {
        var actual = script.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert(actual.SequenceEqual(lines), $"Expected:\n{string.Join("\n", lines)}\nGot:\n{string.Join("\n", actual)}");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Throws(Action action)
    {
        try
        {
            action();
        }
        catch (Exception)
        {
            return;
        }
        throw new InvalidOperationException("Expected an exception.");
    }

    private sealed class FakeInput : IMacroInput
    {
        private readonly object _gate = new();
        private readonly List<string> _log = [];
        private Point _cursor;

        public int Pixel { get; set; } = -1;
        public string Title { get; set; } = string.Empty;
        public bool BlockKeys { get; set; }
        public Action<string>? OnLog { get; set; }

        public IReadOnlyList<string> Log
        {
            get { lock (_gate) return _log.ToArray(); }
        }

        private void Add(string entry)
        {
            lock (_gate) _log.Add(entry);
            OnLog?.Invoke(entry);
        }

        public bool Key(ushort virtualKey, bool down)
        {
            if (down && BlockKeys) return false;
            Add($"{(down ? "down" : "up")} {virtualKey:X2}");
            return true;
        }

        public bool TypeText(string text)
        {
            Add("type " + text);
            return true;
        }

        public void MoveTo(Point point)
        {
            _cursor = point;
            Add($"move {point.X},{point.Y}");
        }

        public bool Locked { get; set; }

        public bool IsPointerLocked() => Locked;

        public int UserTakeovers { get; set; }

        public void MoveBy(int dx, int dy) => Add($"by {dx},{dy}");

        public Point GetCursor() => _cursor;

        public bool Button(MacroButton button, bool down)
        {
            Add($"{(down ? "bdown" : "bup")} {button}");
            return true;
        }

        public bool Wheel(int delta, bool horizontal)
        {
            Add($"wheel {delta}");
            return true;
        }

        public int GetPixel(Point point) => Pixel;

        public string GetForegroundTitle() => Title;

        public bool Focus(string titleContains) => Title.Contains(titleContains, StringComparison.OrdinalIgnoreCase);
    }
}
