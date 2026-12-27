using PianoCoach.Input;

namespace PianoCoach.Tests;

/// <summary>
/// A connected piano whose notes do not arrive (user report 2026-12-26: an FP-10 connected over Bluetooth, both through
/// the app's own route and Windows' MIDI port, and not one note reached the app). The input stages are checked one by
/// one: the parsers (running status, velocity 0, every channel), the route choice between the piano's two routes (no
/// note twice), the one-entry-per-piano device list, the drop diagnostics and the silent-piano hint.
/// </summary>
public class SilentPianoTests
{
    private const ulong Fp10 = 0xD6243548BAE0;
    private static readonly Guid Fp10Container = Guid.Parse("4bd7b1b5-6f5c-4f05-9a46-1e1cbbd1a2c1");

    // ---- Parsers ----

    [Fact]
    public void TheBluetoothParserExpandsRunningStatusAcrossNotes()
    {
        var parser = new BleMidiParser();
        // Header, timestamp, Note On E4; then running status: G4 on, E4 off (velocity 0), with and without timestamps.
        var messages = parser.Feed([0x80, 0x81, 0x90, 64, 80, 67, 70, 0x82, 64, 0]);
        Assert.Equal([[0x90, 64, 80], [0x90, 67, 70], [0x90, 64, 0]], messages);
        // Running status carries on into the next packet.
        Assert.Equal([[0x90, 60, 90]], parser.Feed([0x80, 0x83, 60, 90]));
    }

    [Fact]
    public void ANoteOnWithVelocityZeroIsANoteOff()
    {
        var off = MidiParser.ParseMidi1([0x90, 64, 0]);
        Assert.Equal(new NoteMessage(NoteKind.Off, 64, 0, 0), off);
        Assert.False(off!.Value.IsPlayedNote);
        Assert.True(MidiParser.ParseMidi1([0x90, 64, 1])!.Value.IsPlayedNote);
    }

    [Fact]
    public void NotesOnEveryChannelAreTaken()
    {
        for (var channel = 0; channel < 16; channel++)
        {
            var on = MidiParser.ParseMidi1([(byte)(0x90 | channel), 60, 100]);
            var off = MidiParser.ParseMidi1([(byte)(0x80 | channel), 60, 64]);
            Assert.Equal(new NoteMessage(NoteKind.On, 60, 100, channel), on);
            Assert.Equal(NoteKind.Off, off!.Value.Kind);
            Assert.Equal(64, MidiParser.ParsePedal([(byte)(0xB0 | channel), 64, 64]));
        }
    }

    // ---- The two routes of one piano ----

    [Fact]
    public void TheFirstRouteToDeliverANoteIsUsedAndTheOtherIsDropped()
    {
        var selector = new InputPathSelector();
        selector.Opened("gatt");
        selector.Opened("port");
        var chosen = new List<string>();
        selector.PathChosen += (path, _) => chosen.Add(path);

        // Active sensing on one route chooses nothing (it is not a key), and passes.
        Assert.True(selector.Offer("gatt", [0xFE]));
        Assert.Null(selector.Chosen);
        Assert.True(selector.Offer("port", [0x90, 64, 80]));
        Assert.Equal("port", selector.Chosen);
        // The same note arriving over the direct route too is not counted twice.
        Assert.False(selector.Offer("gatt", [0x90, 64, 80]));
        Assert.True(selector.Offer("port", [0x80, 64, 0]));
        Assert.Equal(["port"], chosen);
    }

    [Fact]
    public void ThePianoIsLostOnlyWithItsChosenRouteOrWithAllRoutes()
    {
        var before = new InputPathSelector();
        before.Opened("gatt");
        before.Opened("port");
        Assert.False(before.Gone("port"));
        Assert.True(before.Gone("gatt"));

        var after = new InputPathSelector();
        after.Opened("gatt");
        after.Opened("port");
        after.Offer("gatt", [0x90, 60, 70]);
        Assert.False(after.Gone("port"));
        Assert.True(after.Gone("gatt"));
        Assert.False(after.Gone("never opened"));
    }

    [Fact]
    public async Task NotesFromTwoRoutesReachTheAppOnceThroughTheConnection()
    {
        using var input = new InputConnections<string, RouteLink>();
        var notes = new List<NoteMessage>();
        var heard = 0;
        input.NoteReceived += (_, n) => notes.Add(n);
        input.PlayedNoteReceived += _ => heard++;
        RouteLink? link = null;
        Assert.True(await input.ConnectAsync("FP-10 (Bluetooth)", a => link = new RouteLink(a), l =>
        {
            l.Selector.Opened("gatt");
            l.Selector.Opened("port");
            return Task.CompletedTask;
        }));

        // Windows' port and the direct route both deliver the same key press; the app grades it once.
        link!.Deliver("gatt", [0x90, 64, 80]);
        link.Deliver("port", [0x90, 64, 80]);
        link.Deliver("gatt", [0x90, 64, 0]);
        link.Deliver("port", [0x90, 64, 0]);

        Assert.Equal([new NoteMessage(NoteKind.On, 64, 80, 0), new NoteMessage(NoteKind.Off, 64, 0, 0)], notes);
        Assert.Equal(1, heard); // the key press; its release is not a played note
    }

    // ---- Drop diagnostics ----

    [Fact]
    public async Task MessagesDroppedBeforeDecodingAreLoggedWithTheirReasonAndThrottled()
    {
        using var input = new InputConnections<string, RouteLink>();
        var lines = new List<string>();
        input.Diagnostic = lines.Add;
        RouteLink? old = null;
        Assert.True(await input.ConnectAsync("FP-10", a => old = new RouteLink(a), _ => Task.CompletedTask));
        old!.Attempt.Emit([0xB0, 7, 100]); // volume: neither a note nor the pedal
        for (var i = 0; i < 50; i++)
        {
            old.Attempt.Emit([0xFE]); // active sensing, many times a second
        }
        Assert.True(await input.ConnectAsync("FP-10 again", a => new RouteLink(a), _ => Task.CompletedTask));
        old.Attempt.Emit([0x90, 60, 80]); // a late note from the replaced connection

        Assert.Contains(lines, l => l.Contains("B00764", StringComparison.Ordinal) && l.Contains("other than a note", StringComparison.Ordinal));
        Assert.Single(lines, l => l.Contains("real-time", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("903C50", StringComparison.Ordinal) && l.Contains("no longer the current", StringComparison.Ordinal));
    }

    [Fact]
    public void TheThrottleLetsOneLinePerIntervalThroughAndCountsTheRest()
    {
        var now = new DateTime(2026, 12, 26, 14, 0, 0, DateTimeKind.Utc);
        var throttle = new LogThrottle(TimeSpan.FromSeconds(5), () => now);
        Assert.Equal("a", throttle.Next("k", "a"));
        Assert.Null(throttle.Next("k", "a"));
        Assert.Null(throttle.Next("k", "a"));
        Assert.Equal("b", throttle.Next("other", "b"));
        now = now.AddSeconds(6);
        Assert.Equal("a (+2 more like it held back)", throttle.Next("k", "a"));
    }

    // ---- One entry per piano ----

    [Fact]
    public void WindowsBluetoothMidiPortAndTheScannedPianoAreOneBluetoothEntry()
    {
        // As on the user's PC: Windows' BLE MIDI 1.0 driver made "FP-10 (Bluetooth MIDI IN)" and the scan finds the FP-10.
        var ports = new[]
        {
            new MidiPortInfo(@"\\?\SWD#MMDEVAPI#MIDII_8A2D7C11.BLE10#{6dc23320-ab33-4ce4-80d4-bbb3ebbf2814}", "FP-10 (Bluetooth MIDI IN)", Fp10Container),
            new MidiPortInfo(@"\\?\SWD#MMDEVAPI#MIDII_12345678.USB#{6dc23320}", "Digital Piano", Guid.NewGuid()),
        };
        var paired = new[] { new BlePianoInfo(Fp10, "FP-10", Fp10Container) };
        var scanned = new[] { new BlePianoInfo(Fp10, "FP-10") };

        var list = PianoPortMerge.Merge(ports, paired, scanned);

        Assert.Equal(2, list.Count);
        Assert.Equal(new PianoListing("Digital Piano", false, 0, ports[1].Id), list[0]);
        Assert.Equal(new PianoListing("FP-10", true, Fp10, ports[0].Id, Paired: true), list[1]);
    }

    [Fact]
    public void ABluetoothPortIsMatchedByNameWithoutAContainer()
    {
        var ports = new[] { new MidiPortInfo("SWD#MMDEVAPI#MIDII_ABC.BLE10#x", "FP-10 (Bluetooth MIDI IN)", null) };
        var list = PianoPortMerge.Merge(ports, [], [new BlePianoInfo(Fp10, "FP-10")]);
        Assert.Equal([new PianoListing("FP-10", true, Fp10, ports[0].Id)], list);
    }

    [Fact]
    public void ABluetoothPortWithoutAScannedPianoIsStillBluetoothNeverUsb()
    {
        var ports = new[]
        {
            new MidiPortInfo("SWD#MMDEVAPI#MIDII_ABC.BLE10#x", "FP-10 (Bluetooth MIDI IN)", null),
            new MidiPortInfo("SWD#MMDEVAPI#MIDII_ABD.BLE20#x", "FP-10 (Bluetooth MIDI IN)", null),
        };
        var list = PianoPortMerge.Merge(ports, [], []);
        Assert.Equal([new PianoListing("FP-10", true, 0, ports[0].Id)], list);
    }

    [Fact]
    public void AScannedPianoWithoutAPortIsListedAsBefore()
    {
        var list = PianoPortMerge.Merge([], [], [new BlePianoInfo(Fp10, "FP-10")]);
        Assert.Equal([new PianoListing("FP-10", true, Fp10, null)], list);
    }

    [Theory]
    [InlineData("FP-10 (Bluetooth MIDI IN)", "FP-10")]
    [InlineData("FP-10 Bluetooth MIDI IN", "FP-10")]
    [InlineData("FP-10", "FP-10")]
    public void ThePianoNameIsTakenFromItsPortName(string port, string name) => Assert.Equal(name, PianoPortMerge.BaseName(port));

    // ---- The silent piano hint ----

    [Fact]
    public void AConnectedPianoThatSendsNothingForTenSecondsOfPracticeGetsTheHint()
    {
        var watcher = new SilentPianoWatcher();
        watcher.Connected(1, Seconds(0));
        Assert.False(watcher.Silent(Seconds(60))); // not practising: no hint
        watcher.TakingNotes(true, Seconds(60));
        Assert.False(watcher.Silent(Seconds(69)));
        Assert.True(watcher.Silent(Seconds(70)));
        watcher.Heard(1);
        Assert.False(watcher.Silent(Seconds(71))); // the piano spoke: the hint goes
    }

    [Fact]
    public void PausesAndDemosRestartTheWait()
    {
        var watcher = new SilentPianoWatcher();
        watcher.Connected(1, Seconds(0));
        watcher.TakingNotes(true, Seconds(0));
        watcher.TakingNotes(false, Seconds(8)); // a demo
        Assert.False(watcher.Silent(Seconds(30)));
        watcher.TakingNotes(true, Seconds(30));
        Assert.False(watcher.Silent(Seconds(39)));
        Assert.True(watcher.Silent(Seconds(40)));
    }

    [Fact]
    public void PlayingTheOnScreenKeyboardWithASilentPianoGetsTheHintAtOnce()
    {
        var watcher = new SilentPianoWatcher();
        watcher.OnScreenKey(); // no piano: nothing to explain
        Assert.False(watcher.Silent(Seconds(1)));
        watcher.Connected(1, Seconds(1));
        watcher.OnScreenKey();
        Assert.True(watcher.Silent(Seconds(2)));
        watcher.Disconnected();
        Assert.False(watcher.Silent(Seconds(3)));
    }

    [Fact]
    public void AReconnectStartsOver()
    {
        var watcher = new SilentPianoWatcher();
        watcher.Connected(1, Seconds(0));
        watcher.Heard(1);
        watcher.Connected(2, Seconds(5));
        watcher.TakingNotes(true, Seconds(5));
        Assert.True(watcher.Silent(Seconds(15)));
    }

    [Fact]
    public void TheHintNamesWhatToTryInBothLanguages()
    {
        foreach (var chinese in new[] { true, false })
        {
            var body = PianoCoach.App.Strings.Format(chinese, "NPianoSilentBody", "FP-10 (Bluetooth)");
            Assert.Contains("FP-10 (Bluetooth)", body, StringComparison.Ordinal);
            Assert.Contains(chinese ? "其他手机或平板" : "other phones or tablets", body, StringComparison.Ordinal);
            Assert.Contains("USB", body, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(true, true, true, SilentPianoCause.WindowsDriverMayHoldPiano)]
    [InlineData(true, false, true, SilentPianoCause.Unknown)] // not bonded: Windows' port is stale, the driver holds nothing
    [InlineData(true, true, false, SilentPianoCause.Unknown)] // bonded without a Windows port (the FP-10 as first verified)
    [InlineData(true, false, false, SilentPianoCause.Unknown)]
    [InlineData(false, true, true, SilentPianoCause.Unknown)] // USB: no Bluetooth driver involved
    public void ABondedBluetoothPianoWithAWindowsMidiPortSuggestsRemovingItInSettingsFirst(
        bool bluetooth, bool paired, bool windowsPort, SilentPianoCause expected) =>
        Assert.Equal(expected, SilentPianoAdvice.Cause(bluetooth, paired, windowsPort));

    [Fact]
    public void TheDriverHintGivesItsReasonAndTheManualStepInBothLanguages()
    {
        foreach (var chinese in new[] { true, false })
        {
            var body = PianoCoach.App.Strings.Format(chinese, "NPianoSilentDriverBody", "FP-10 (Bluetooth)");
            Assert.Contains("FP-10 (Bluetooth)", body, StringComparison.Ordinal);
            Assert.Contains(chinese ? "蓝牙 MIDI 驱动可能" : "Bluetooth MIDI driver may be holding the piano", body, StringComparison.Ordinal);
            Assert.Contains(chinese ? "设置 > 蓝牙中删除 FP-10" : "remove FP-10 in Windows Settings > Bluetooth, then reconnect here", body, StringComparison.Ordinal);
        }
    }

    // ---- Review #479: route choice by notes, heard while opening, late routes ----

    [Fact]
    public void AVolumeControlOnTheWindowsPortDoesNotLockOutTheDirectRoute()
    {
        var selector = new InputPathSelector();
        selector.Opened("gatt");
        selector.Opened("port");

        Assert.True(selector.Offer("port", [0xB0, 0x07, 0x64])); // Windows' port sends a volume control when it opens
        Assert.True(selector.Offer("port", [0x90, 0x3C, 0x00])); // a note off chooses nothing either
        Assert.Null(selector.Chosen);
        Assert.True(selector.Offer("gatt", [0x90, 0x3C, 0x64])); // the key, over the direct route
        Assert.Equal("gatt", selector.Chosen);
        Assert.False(selector.Offer("port", [0x90, 0x3C, 0x64]));
    }

    [Fact]
    public async Task OnlyPlayedNotesCountAsHearingThePiano()
    {
        using var input = new InputConnections<string, RouteLink>();
        var heard = new List<int>();
        var notes = new List<NoteMessage>();
        input.PlayedNoteReceived += heard.Add;
        input.NoteReceived += (_, n) => notes.Add(n);
        RouteLink? link = null;
        Assert.True(await input.ConnectAsync("FP-10 (Bluetooth)", a => link = new RouteLink(a), l =>
        {
            l.Selector.Opened("gatt");
            l.Selector.Opened("port");
            return Task.CompletedTask;
        }));

        link!.Deliver("port", [0xB0, 0x07, 0x64]); // volume
        link.Deliver("port", [0xB0, 0x40, 0x7F]); // pedal
        link.Deliver("port", [0xFE]); // active sensing
        link.Deliver("port", [0x80, 0x3C, 0x40]); // note off
        Assert.Empty(heard);
        var watcher = new SilentPianoWatcher();
        watcher.Connected(input.ConnectedConnection!.Value, Seconds(0));
        watcher.TakingNotes(true, Seconds(0));
        Assert.True(watcher.Silent(Seconds(10))); // the controls did not hide the hint

        link.Deliver("gatt", [0x90, 0x3C, 0x64]);
        Assert.Equal([input.ConnectedConnection!.Value], heard);
        Assert.Equal([new NoteMessage(NoteKind.Off, 60, 64, 0), new NoteMessage(NoteKind.On, 60, 100, 0)], notes);
        watcher.Heard(heard[0]);
        Assert.False(watcher.Silent(Seconds(11)));
    }

    [Fact]
    public async Task ANotePlayedWhileTheConnectionIsOpeningCountsForThatConnection()
    {
        using var input = new InputConnections<string, RouteLink>();
        var watcher = new SilentPianoWatcher();
        var heard = new List<int>();
        input.PlayedNoteReceived += heard.Add;
        var opening = new TaskCompletionSource();
        RouteLink? link = null;
        var connect = input.ConnectAsync("FP-10 (Bluetooth)", a => link = new RouteLink(a), l =>
        {
            l.Selector.Opened("gatt");
            return opening.Task;
        });

        // A key arrives while Open is still awaiting; the window passes it on (as the UI thread would, checking the
        // connection is still current) before it learns the connection succeeded.
        link!.Deliver("gatt", [0x90, 64, 80]);
        Assert.Single(heard);
        Assert.True(input.IsCurrent(heard[0]));
        watcher.Heard(heard[0]);
        opening.SetResult();
        Assert.True(await connect);
        Assert.Equal(heard[0], input.ConnectedConnection);
        watcher.Connected(input.ConnectedConnection!.Value, Seconds(0));
        watcher.TakingNotes(true, Seconds(0));

        // More notes follow; the window reports a connection once, so they add nothing, and no hint is shown.
        link.Deliver("gatt", [0x90, 67, 80]);
        Assert.False(watcher.Silent(Seconds(10)));
        Assert.False(watcher.Silent(Seconds(60)));
        watcher.OnScreenKey();
        Assert.False(watcher.Silent(Seconds(61)));
    }

    [Fact]
    public void ANoteFromAnEarlierConnectionDoesNotCountForTheNextOne()
    {
        var watcher = new SilentPianoWatcher();
        watcher.Heard(1);
        watcher.Connected(2, Seconds(0));
        watcher.TakingNotes(true, Seconds(0));
        Assert.True(watcher.Silent(Seconds(10)));
    }

    [Fact]
    public async Task ALateRouteThatFailsReleasesOnlyItsOwnResources()
    {
        var gatt = new TaskCompletionSource();
        var released = 0;
        var lines = new List<string>();
        var owned = LateRoute.Own(gatt.Task, () => true, () => released++, lines.Add);
        Assert.Equal(0, released);
        gatt.SetException(new InvalidOperationException("FP-10 refused MIDI notifications"));
        await owned;
        Assert.Equal(1, released);
        Assert.Contains(lines, l => l.Contains("refused MIDI notifications", StringComparison.Ordinal) && l.EndsWith("released", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ALateRouteThatOpensAfterADisconnectIsReleased()
    {
        var gatt = new TaskCompletionSource();
        var current = true;
        var released = 0;
        var owned = LateRoute.Own(gatt.Task, () => current, () => released++);
        current = false; // Disconnect released the link; the route then set up its device, session and service
        gatt.SetResult();
        await owned;
        Assert.Equal(1, released);
    }

    [Fact]
    public async Task ALateRouteCancelledByTheDisconnectIsReleased()
    {
        var gatt = new TaskCompletionSource();
        var released = 0;
        var owned = LateRoute.Own(gatt.Task, () => false, () => released++);
        gatt.SetCanceled(); // EnsureCurrent threw after the route assigned resources
        await owned;
        Assert.Equal(1, released);
    }

    [Fact]
    public async Task ALateRouteThatOpensOnTheCurrentConnectionIsKept()
    {
        var gatt = new TaskCompletionSource();
        var released = 0;
        var owned = LateRoute.Own(gatt.Task, () => true, () => released++);
        gatt.SetResult();
        await owned;
        Assert.Equal(0, released);
    }

    [Fact]
    public async Task AFailingReleaseIsReportedAndNeverFaults()
    {
        var lines = new List<string>();
        await LateRoute.Own(Task.FromException(new TimeoutException("late")), () => true, () => throw new ObjectDisposedException("device"), lines.Add);
        Assert.Contains(lines, l => l.Contains("releasing it failed", StringComparison.Ordinal));
    }

    // ---- Real FP-10 log 2026-12-26 17:27: paired, Windows port, direct lookup AccessDenied ----

    [Fact]
    public void APianoInWindowsPairedListIsReportedPairedByAddressOrContainer()
    {
        var port = new MidiPortInfo(@"\\?\SWD#MMDEVAPI#MIDII_8A2D7C11.BLE10#{6dc23320}", "FP-10 (Bluetooth MIDI IN)", Fp10Container);
        // As in the log: the paired FP-10 is found by its container, and not in the scan (a bound piano may not advertise).
        Assert.True(PianoPortMerge.Merge([port], [new BlePianoInfo(Fp10, "FP-10", Fp10Container)], []).Single().Paired);
        // By address, when the paired entry carries no container.
        Assert.True(PianoPortMerge.Merge([], [new BlePianoInfo(Fp10, "FP-10")], [new BlePianoInfo(Fp10, "FP-10")]).Single().Paired);
        Assert.False(PianoPortMerge.Merge([], [], [new BlePianoInfo(Fp10, "FP-10")]).Single().Paired);
    }

    [Fact]
    public void ThePairedPianoWithAWindowsPortFromTheLogGetsTheDriverSuggestion()
    {
        var port = new MidiPortInfo(@"\\?\SWD#MMDEVAPI#MIDII_8A2D7C11.BLE10#{6dc23320}", "FP-10 (Bluetooth MIDI IN)", Fp10Container);
        var listing = PianoPortMerge.Merge([port], [new BlePianoInfo(Fp10, "FP-10", Fp10Container)], []).Single();
        Assert.Equal(SilentPianoCause.WindowsDriverMayHoldPiano,
            SilentPianoAdvice.Cause(listing.Bluetooth, listing.Paired, listing.WindowsPortId is not null));
    }

    [Theory]
    [InlineData("AccessDenied", true, true, true)] // the real FP-10: the lookup is denied while Windows' driver holds it
    [InlineData("AccessDenied", false, true, true)] // denied even if the pairing was not seen
    [InlineData("Unreachable", true, true, true)]
    [InlineData("Unreachable", false, true, false)] // unpaired and out of reach: just out of reach
    [InlineData("AccessDenied", true, false, false)] // no Windows port: not the driver
    [InlineData("ProtocolError", true, true, false)]
    [InlineData(null, true, true, false)] // the lookup succeeded
    public void ADeniedDirectRouteWithAWindowsPortMeansTheDriverHoldsThePiano(string? status, bool paired, bool windowsPort, bool holds) =>
        Assert.Equal(holds, SilentPianoAdvice.DriverHoldsPiano(status, paired, windowsPort));

    [Fact]
    public void TheDriverHoldNoticeGivesTheUsersStepInBothLanguages()
    {
        foreach (var chinese in new[] { true, false })
        {
            var body = PianoCoach.App.Strings.Format(chinese, "NDriverHoldsBody", "FP-10", "FP-10 (Bluetooth)");
            Assert.Contains(chinese ? "目前占用着 FP-10，在这台电脑上它不传送任何按键" : "currently holds the FP-10 and delivers no notes on this PC", body, StringComparison.Ordinal);
            Assert.Contains(chinese ? "蓝牙和其他设备中删除 FP-10 后，本应用就能直接连接它" : "Removing FP-10 in Windows Settings > Bluetooth & devices lets Piano Coach connect to it directly", body, StringComparison.Ordinal);
            Assert.Contains(chinese ? "再次连接“FP-10 (Bluetooth)”" : "connect 'FP-10 (Bluetooth)' here again", body, StringComparison.Ordinal);
            Assert.Contains(chinese ? "不会再次配对" : "won't pair it again", body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AnUnpairedDirectRouteDeliversNotesFromItsNotificationsToThePractice()
    {
        // The direct route without any pairing: notification packets -> BLE-MIDI parser -> route choice -> decoded notes.
        using var input = new InputConnections<string, RouteLink>();
        var notes = new List<NoteMessage>();
        input.NoteReceived += (_, n) => notes.Add(n);
        RouteLink? link = null;
        Assert.True(await input.ConnectAsync("FP-10 (Bluetooth)", a => link = new RouteLink(a), l =>
        {
            l.Selector.Opened("gatt");
            return Task.CompletedTask;
        }));
        var parser = new BleMidiParser();
        foreach (var packet in new byte[][] { [0x80, 0x80, 0xFE], [0x80, 0x81, 0x90, 64, 80], [0x80, 0x82, 0x80, 64, 0] })
        {
            foreach (var message in parser.Feed(packet))
            {
                link!.Deliver("gatt", message);
            }
        }
        Assert.Equal("gatt", link!.Selector.Chosen);
        Assert.Equal([new NoteMessage(NoteKind.On, 64, 80, 0), new NoteMessage(NoteKind.Off, 64, 0, 0)], notes);
    }

    [Theory]
    [InlineData(true, true, DemoOutRoute.Direct)]
    [InlineData(false, true, DemoOutRoute.WindowsPort)] // paired FP-10: Windows' BLE out port played the demo (2b612b9)
    [InlineData(false, false, DemoOutRoute.Pc)] // unpaired FP-10 over the direct route: it drops the writes
    public void AWorkingRouteToThePianoIsNeverReplacedByThePcSpeaker(bool directAccepted, bool windowsPortOpened, DemoOutRoute expected) =>
        Assert.Equal(expected, DemoOutChoice.Choose(directAccepted, windowsPortOpened));

    private static TimeSpan Seconds(double s) => TimeSpan.FromSeconds(s);    /// <summary>A link with two routes, like a Bluetooth piano read directly and through Windows' MIDI port.</summary>
    private sealed class RouteLink(InputAttempt attempt) : IDisposable
    {
        public InputAttempt Attempt { get; } = attempt;
        public InputPathSelector Selector { get; } = new();

        public void Deliver(string path, byte[] message)
        {
            if (Selector.Offer(path, message))
            {
                Attempt.Emit(message);
            }
        }

        public void Dispose()
        {
        }
    }
}
