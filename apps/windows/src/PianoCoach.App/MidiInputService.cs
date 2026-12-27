using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using PianoCoach.Input;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Devices.Midi;
using Windows.Foundation;

namespace PianoCoach.App;

public enum MidiDeviceKind { Usb, Bluetooth, Fake, ComputerKeyboard }

/// <summary>
/// A device in the list. A Bluetooth piano has its address and, once Windows paired it, the MIDI port Windows' own
/// Bluetooth MIDI driver made for it (<paramref name="WindowsPortId"/>); both routes are opened on connect, the direct
/// one preferred, and the one that delivers notes first is used (<see cref="InputPathSelector"/>). <paramref name="BluetoothAddress"/> is 0 if only that
/// port is known.
/// </summary>
public sealed record MidiDeviceEntry(MidiDeviceKind Kind, string Id, string Name, ulong BluetoothAddress = 0, string? WindowsPortId = null,
    bool Paired = false)
{
    public override string ToString() => $"{Name} ({Kind switch { MidiDeviceKind.Usb => "USB", MidiDeviceKind.Bluetooth => Strings.Get("NBluetooth"), MidiDeviceKind.ComputerKeyboard => "QWERTY", _ => "test" }})";
}

/// <summary>
/// Input context, Windows side: discovery and explicit connection (D5, R2.3).
/// USB/OS MIDI via WinRT Windows.Devices.Midi; Bluetooth LE MIDI over GATT directly (no system pairing step).
/// Never opens a device by itself and never swaps a lost device for another one.
/// Every note carries the connection it arrived on; the consumer must check <see cref="IsCurrent"/> right before
/// grading, so notes queued from an old, switched or lost connection are dropped.
/// Events are raised on background threads.
/// </summary>
public sealed class MidiInputService : IDisposable
{
    private const int ServiceAttempts = 4;
    private static readonly TimeSpan ServiceRetryDelay = TimeSpan.FromSeconds(1.5);

    private readonly InputConnections<MidiDeviceEntry, Link> _core = new() { Diagnostic = line => AppLog.Current.Debug(line) };

    /// <summary>A note and the connection it arrived on.</summary>
    public event Action<int, NoteMessage>? NoteReceived
    {
        add => _core.NoteReceived += value;
        remove => _core.NoteReceived -= value;
    }

    /// <summary>A sustain pedal value (0–127) and the connection it arrived on.</summary>
    public event Action<int, int>? PedalReceived
    {
        add => _core.PedalReceived += value;
        remove => _core.PedalReceived -= value;
    }

    /// <summary>A key was played on a connection (the piano is heard), before decoding; also while it is still opening.</summary>
    public event Action<int>? PlayedNoteReceived
    {
        add => _core.PlayedNoteReceived += value;
        remove => _core.PlayedNoteReceived -= value;
    }

    public event Action<MidiDeviceEntry>? ConnectionLost
    {
        add => _core.ConnectionLost += value;
        remove => _core.ConnectionLost -= value;
    }

    public MidiDeviceEntry? Connected => _core.Connected;

    public bool IsCurrent(int connection) => _core.IsCurrent(connection);

    /// <summary>The connected device's connection number, or null if none is connected.</summary>
    public int? ConnectedConnection => _core.ConnectedConnection;

    private const string ContainerProperty = "System.Devices.ContainerId";
    private const string AepContainerProperty = "System.Devices.Aep.ContainerId";
    private const string AepAddressProperty = "System.Devices.Aep.DeviceAddress";
    private const string PortPath = "Windows MIDI port";
    private const string GattPath = "Bluetooth MIDI service";

    /// <summary>How long Windows may take to open a MIDI port before it is given up (seen hanging on a Bluetooth MIDI port).</summary>
    private static readonly TimeSpan PortOpenTimeout = TimeSpan.FromSeconds(10);

    /// <summary>How long a Bluetooth piano's direct route may take once its Windows MIDI port is open; then the port alone is used.</summary>
    private static readonly TimeSpan GattGrace = TimeSpan.FromSeconds(20);

    private static readonly LogThrottle RawLog = new(TimeSpan.FromSeconds(5));

    private static AppLog Log => AppLog.Current;

    /// <summary>
    /// Lists the pianos: MIDI ports, paired Bluetooth MIDI devices and a Bluetooth scan of <paramref name="scan"/>, one
    /// entry per piano (<see cref="PianoPortMerge"/>): a Bluetooth piano Windows also made a MIDI port for is one
    /// Bluetooth entry, never a "USB" one. A failed Bluetooth scan is returned, with the devices found otherwise.
    /// </summary>
    public static async Task<(IReadOnlyList<MidiDeviceEntry> Devices, Exception? ScanError)> FindPianosAsync(TimeSpan scan)
    {
        var portsTask = FindPortsAsync();
        var pairedTask = FindPairedBluetoothAsync();
        var scannedTask = ScanBluetoothAsync(scan);
        var ports = await portsTask;
        var paired = await pairedTask;
        IReadOnlyList<BlePianoInfo> scanned = [];
        Exception? scanError = null;
        try
        {
            scanned = await scannedTask;
        }
        catch (Exception e) when (e is InvalidOperationException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            scanError = e;
        }
        var devices = PianoPortMerge.Merge(ports, paired, scanned).Select(p => !p.Bluetooth
            ? new MidiDeviceEntry(MidiDeviceKind.Usb, p.WindowsPortId!, p.Name)
            : new MidiDeviceEntry(MidiDeviceKind.Bluetooth,
                p.Address != 0 ? p.Address.ToString("X12", CultureInfo.InvariantCulture) : p.WindowsPortId!, p.Name, p.Address, p.WindowsPortId, p.Paired)).ToList();
        Log.Info($"Devices: {ports.Count} MIDI ports ({string.Join("; ", ports.Select(p => $"{p.Name} = {p.Id}, container {p.Container}"))}), "
            + $"{paired.Count} paired Bluetooth ({string.Join("; ", paired.Select(p => $"{p.Name} {p.Address:X12}, container {p.Container}"))}), "
            + $"{scanned.Count} scanned ({string.Join("; ", scanned.Select(p => $"{p.Name} {p.Address:X12}"))}) -> "
            + string.Join("; ", devices.Select(d => $"{d} [{d.BluetoothAddress:X12}{(d.WindowsPortId is null ? "" : ", Windows port")}{(d.Paired ? ", paired" : "")}]")));
        return (devices, scanError);
    }

    private static async Task<IReadOnlyList<MidiPortInfo>> FindPortsAsync()
    {
        var found = await DeviceInformation.FindAllAsync(MidiInPort.GetDeviceSelector(), [ContainerProperty]);
        return [.. found.Select(d => new MidiPortInfo(d.Id, d.Name, d.Properties.TryGetValue(ContainerProperty, out var c) && c is Guid g ? g : null))];
    }

    /// <summary>The Bluetooth LE devices paired with Windows, with their device containers (to recognise their MIDI ports).</summary>
    private static async Task<IReadOnlyList<BlePianoInfo>> FindPairedBluetoothAsync()
    {
        try
        {
            var found = await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true),
                [AepContainerProperty, AepAddressProperty, ContainerProperty]);
            var paired = new List<BlePianoInfo>();
            foreach (var d in found)
            {
                var text = d.Properties.TryGetValue(AepAddressProperty, out var a) && a is string s ? s : d.Id[^Math.Min(17, d.Id.Length)..];
                if (!ulong.TryParse(text.Replace(":", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal),
                    NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var address))
                {
                    continue;
                }
                Guid? container = d.Properties.TryGetValue(AepContainerProperty, out var c) && c is Guid g ? g
                    : d.Properties.TryGetValue(ContainerProperty, out var c2) && c2 is Guid g2 ? g2 : null;
                paired.Add(new BlePianoInfo(address, d.Name, container));
            }
            return paired;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or ArgumentException)
        {
            Log.Info($"Paired Bluetooth devices could not be listed: {e.Message}");
            return [];
        }
    }

    /// <summary>
    /// Scans BLE advertisements for <paramref name="duration"/> and lists devices offering the MIDI service (03B80E5A-…).
    /// Unfiltered on purpose: the name can arrive in a packet without the service UUID (see <see cref="BleScanResults"/>).
    /// </summary>
    private static async Task<IReadOnlyList<BlePianoInfo>> ScanBluetoothAsync(TimeSpan duration)
    {
        var results = new BleScanResults();
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        watcher.Received += (_, a) =>
            results.Observe(a.BluetoothAddress, a.Advertisement.LocalName, a.Advertisement.ServiceUuids.Contains(BleMidiParser.ServiceUuid));
        watcher.Start();
        try
        {
            await Task.Delay(duration);
        }
        finally
        {
            watcher.Stop();
        }
        var found = new List<BlePianoInfo>();
        foreach (var (address, advertised) in results.MidiDevices())
        {
            var name = advertised ?? await CachedNameAsync(address);
            found.Add(new BlePianoInfo(address, string.IsNullOrEmpty(name) ? Strings.Format("NMidiDeviceAt", address) : name));
        }
        return found;
    }

    /// <summary>The name Windows already knows for an address, without connecting; null if none.</summary>
    private static async Task<string?> CachedNameAsync(ulong address)
    {
        try
        {
            using var device = await BluetoothLEDevice.FromBluetoothAddressAsync(address);
            return string.IsNullOrWhiteSpace(device?.Name) ? null : device.Name;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Closes the current connection and opens <paramref name="device"/> as a new one. Returns false if a later
    /// connect, a disconnect or disposal replaced this attempt while it was waiting; its resources are then released.
    /// </summary>
    public Task<bool> ConnectAsync(MidiDeviceEntry device) => _core.ConnectAsync(
        device,
        attempt => new Link(device, attempt),
        link => device.Kind switch
        {
            MidiDeviceKind.Fake => OpenFake(link),
            MidiDeviceKind.ComputerKeyboard => OpenKeys(link),
            // Off the UI thread: a Windows MIDI or Bluetooth call that blocks (seen with the FP-10's Windows BLE MIDI
            // port) must not freeze the window, and the timeout and Disconnect must still work.
            MidiDeviceKind.Usb => Task.Run(() => OpenPortAsync(link, device.Id, openOut: true)),
            MidiDeviceKind.Bluetooth when device.BluetoothAddress == 0 => Task.Run(() => OpenPortAsync(link, device.WindowsPortId ?? device.Id, openOut: true)),
            MidiDeviceKind.Bluetooth when device.WindowsPortId is { } port => Task.Run(() => OpenBothAsync(link, port)),
            _ => Task.Run(() => OpenBluetoothAsync(link)),
        },
        link => link.Fake?.Start(),
        OpenTimeout(device));

    /// <summary>
    /// Opens both routes of a Bluetooth piano Windows made a MIDI port for: the direct one over its MIDI service and
    /// Windows' port. Connected once either is open (the port alone if the direct route fails or still waits
    /// <see cref="GattGrace"/> later); the first to deliver a note is used from then on (<see cref="InputPathSelector"/>).
    /// The direct route is preferred: it is waited for <see cref="GattGrace"/> even after the port opened. The demo plays
    /// over the direct route (if the piano takes MIDI from this PC; the app never pairs it), else over the port.
    /// </summary>
    private static async Task OpenBothAsync(Link link, string portId)
    {
        var gatt = OpenBluetoothAsync(link);
        var port = OpenPortAsync(link, portId, openOut: false);
        var gattSettled = gatt.ContinueWith(_ => { }, TaskScheduler.Default);
        var portSettled = port.ContinueWith(_ => { }, TaskScheduler.Default);
        await Task.WhenAny(gattSettled, portSettled);
        if (!gatt.IsCompleted && port.IsCompletedSuccessfully)
        {
            await Task.WhenAny(gattSettled, Task.Delay(GattGrace));
        }
        else
        {
            await portSettled; // bounded by PortOpenTimeout
        }
        link.Attempt.EnsureCurrent();
        var name = link.Device.Name;
        if (port.IsFaulted)
        {
            Log.Info($"Connect {name}: {PortPath} failed: {port.Exception!.GetBaseException().Message}");
        }
        if (gatt.IsCompletedSuccessfully)
        {
            Log.Info($"Connect {name}: {GattPath} open{(port.IsCompletedSuccessfully ? $", {PortPath} open too" : "")}");
            if (link.BleOut is null && port.IsCompletedSuccessfully)
            {
                // The piano did not take MIDI over the direct route (an unpaired FP-10 drops it); Windows' out port of the
                // paired piano may still play the demo on it, and a working route to the piano beats the PC speaker.
                var (portOut, portProblem) = await OpenPortOutAsync(portId);
                link.UsbOut = portOut;
                link.Attempt.EnsureCurrent();
                var route = DemoOutChoice.Choose(directAccepted: false, windowsPortOpened: portOut is not null);
                Log.Info($"Connect {name}: demo out {route}: {GattPath} refused ({link.OutProblem}){(portOut is null ? $", {PortPath} out: {portProblem}" : "")}");
                if (portOut is not null)
                {
                    link.OutProblem = null;
                }
            }
            else
            {
                Log.Info($"Connect {name}: demo out {DemoOutChoice.Choose(link.BleOut is not null, false)}{(link.OutProblem is { } problem ? $" ({problem})" : "")}");
            }
            return;
        }
        if (!port.IsCompletedSuccessfully)
        {
            await gatt; // both failed: the direct route's error says more (or the attempt's time limit ends it)
            return;
        }
        // The direct route goes on opening without the connection waiting for it; it owns what it sets up from now on.
        _ = LateRoute.Own(gatt, () => link.Attempt.IsCurrent, link.ReleaseBluetooth, line => Log.Info($"Input {link.Attempt.Connection}: {GattPath} {line}"));
        Log.Info($"Connect {name}: {GattPath} {(gatt.IsFaulted ? $"failed: {gatt.Exception!.GetBaseException().Message}" : "still not open")}; using {PortPath}");
        (link.UsbOut, link.OutProblem) = await OpenPortOutAsync(portId);
        link.Attempt.EnsureCurrent();
        Log.Info($"Connect {name}: demo out {DemoOutChoice.Choose(false, link.UsbOut is not null)}{(link.OutProblem is { } outProblem ? $" ({outProblem})" : "")}");
    }

    /// <summary>
    /// How long opening <paramref name="device"/> may take (looking up the piano, its MIDI service, pairing, turning on
    /// notifications) before it is given up and reported, so a call Windows never completes cannot leave Connect waiting
    /// for ever. The fake piano that never answers gives up sooner, for the tests.
    /// </summary>
    public static TimeSpan? OpenTimeout(MidiDeviceEntry device) => device.Kind switch
    {
        MidiDeviceKind.Usb or MidiDeviceKind.Bluetooth => TimeSpan.FromSeconds(30),
        MidiDeviceKind.Fake when device.Id == FakeHangsId => TimeSpan.FromSeconds(10),
        _ => null,
    };

    /// <summary>The fake piano is offered only when the environment variable PIANOCOACH_FAKE_PIANO is 1 (testing without hardware).</summary>
    public static bool FakePianoEnabled => Environment.GetEnvironmentVariable("PIANOCOACH_FAKE_PIANO") == "1";

    /// <summary>
    /// Fake pianos for testing: one that stays connected, one that drops the connection after playing, one that, like
    /// an unpaired FP-10, refuses MIDI from this PC (the demo then plays on the PC), and one that never answers, like a
    /// Bluetooth piano whose connection Windows never completes.
    /// </summary>
    public static IReadOnlyList<MidiDeviceEntry> FakeDevices() =>
    [
        new(MidiDeviceKind.Fake, FakeId, "Fake piano"),
        new(MidiDeviceKind.Fake, FakeDropsId, "Fake piano, drops after playing"),
        new(MidiDeviceKind.Fake, FakeDropsMidId, "Fake piano, drops mid-pass"),
        new(MidiDeviceKind.Fake, FakeDropsCountInId, "Fake piano, drops in the count-in"),
        new(MidiDeviceKind.Fake, FakeRefusesId, "Fake piano, refuses MIDI from this PC"),
        new(MidiDeviceKind.Fake, FakeHangsId, "Fake piano, never answers"),
        new(MidiDeviceKind.Fake, FakeDrillId, "Fake piano, reads notes"),
        new(MidiDeviceKind.Fake, FakeKeysId, "Fake piano, finds keys"),
        new(MidiDeviceKind.Fake, FakeEarId, "Fake piano, plays it back"),
        new(MidiDeviceKind.Fake, FakeIntervalsId, "Fake piano, hears intervals"),
        new(MidiDeviceKind.Fake, FakePerformId, "Fake piano, performs"),
        new(MidiDeviceKind.Fake, FakeSightId, "Fake piano, sight-reads"),
    ];

    /// <summary>The computer keyboard as a piano (W17); always offered, next to the MIDI devices.</summary>
    public static MidiDeviceEntry ComputerKeyboardDevice { get; } = new(MidiDeviceKind.ComputerKeyboard, "keys", Strings.Get("NComputerKeyboard"));

    /// <summary>The connected computer keyboard, if the current device is it; the window feeds it its key presses.</summary>
    public ComputerKeyboard? ConnectedKeyboard => _core.ConnectedLink?.Keys;

    private const string FakeId = "fake";
    private const string FakeDropsId = "fake-drops";
    private const string FakeDropsMidId = "fake-drops-mid";
    private const string FakeDropsCountInId = "fake-drops-count-in";
    private const string FakeRefusesId = "fake-refuses";
    private const string FakeHangsId = "fake-hangs";
    private const string FakeDrillId = "fake-drill";
    private const string FakeKeysId = "fake-keys";
    private const string FakeEarId = "fake-ear";
    private const string FakeIntervalsId = "fake-intervals";
    private const string FakePerformId = "fake-perform";
    private const string FakeSightId = "fake-sight";

    /// <summary>The script a fake piano plays when connected; the argument tells whether it should drop the connection at the end.</summary>
    public Func<bool, FakePianoScript>? FakeScript { get; set; }

    /// <summary>The script of the fake piano that plays part of a pass and then drops the connection (ST-6).</summary>
    public Func<FakePianoScript>? FakeDropsMidScript { get; set; }

    /// <summary>What the piano that drops during the count-in does (ST-6).</summary>
    public Func<FakePianoScript>? FakeDropsCountInScript { get; set; }

    /// <summary>The script of the fake piano that answers the note reading drill.</summary>
    public Func<FakePianoScript>? FakeDrillScript { get; set; }

    /// <summary>The script of the fake piano that answers the finding keys drill.</summary>
    public Func<FakePianoScript>? FakeKeysScript { get; set; }

    /// <summary>The script of the fake piano that plays Play it back phrases back.</summary>
    public Func<FakePianoScript>? FakeEarScript { get; set; }

    /// <summary>The script of the fake piano that answers Intervals and chords.</summary>
    public Func<FakePianoScript>? FakeIntervalsScript { get; set; }

    /// <summary>The script of the fake piano that plays a performance (P20) once it begins.</summary>
    public Func<FakePianoScript>? FakePerformScript { get; set; }

    /// <summary>The script of the fake piano that plays a sight-reading excerpt (P12) once it begins.</summary>
    public Func<FakePianoScript>? FakeSightScript { get; set; }

    /// <summary>MIDI out to the connected piano (the demo plays there), or null if none is connected or it has no MIDI in.</summary>
    public PianoOut? ConnectedOut => _core.ConnectedLink?.Out;

    /// <summary>
    /// Why the connected piano's MIDI out is unavailable although it may have one (lookup, open or the Bluetooth check
    /// write failed), else null. The demo then plays on the PC, and the app says why.
    /// </summary>
    public string? ConnectedOutProblem => _core.ConnectedLink?.OutProblem;

    /// <summary>Whether the connected Bluetooth piano is bonded to Windows (the app itself never pairs it).</summary>
    public bool ConnectedPaired => _core.ConnectedLink?.Paired ?? false;

    /// <summary>Why the connected piano's direct Bluetooth route was refused (the GATT status), or null.</summary>
    public string? ConnectedGattRefusal => _core.ConnectedLink?.GattRefusal;

    /// <summary>The connected fake piano, if the current device is one.</summary>
    public FakePiano? ConnectedFakePiano => _core.ConnectedLink?.Fake?.Piano;

    private Task OpenFake(Link link)
    {
        if (link.Device.Id == FakeHangsId)
        {
            return new TaskCompletionSource().Task;
        }
        if (link.Device.Id == FakeRefusesId)
        {
            link.Fake = new FakePianoLink(new FakePiano(new FakePianoScript([])), link.Attempt);
            link.FakeRefuses = true;
            link.OutProblem = BleMidiOutCheck.Problem(false, true, BleMidiOutCheck.InsufficientAuthentication, paired: false);
            return Task.CompletedTask;
        }
        var script = link.Device.Id switch
        {
            FakeDrillId => FakeDrillScript?.Invoke(),
            FakeDropsMidId => FakeDropsMidScript?.Invoke(),
            FakeDropsCountInId => FakeDropsCountInScript?.Invoke(),
            FakeKeysId => FakeKeysScript?.Invoke(),
            FakeEarId => FakeEarScript?.Invoke(),
            FakeIntervalsId => FakeIntervalsScript?.Invoke(),
            FakePerformId => FakePerformScript?.Invoke(),
            FakeSightId => FakeSightScript?.Invoke(),
            _ => FakeScript?.Invoke(link.Device.Id == FakeDropsId),
        };
        link.Fake = new FakePianoLink(new FakePiano(script ?? new FakePianoScript([])), link.Attempt);
        return Task.CompletedTask;
    }

    private static Task OpenKeys(Link link)
    {
        link.Keys = new ComputerKeyboard(link.Attempt.Emit);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Opens a Windows MIDI in port (a cabled piano, or the port Windows' Bluetooth MIDI driver made for a Bluetooth one)
    /// as one route of <paramref name="link"/>; with <paramref name="openOut"/> also the same device's MIDI out.
    /// </summary>
    private static async Task OpenPortAsync(Link link, string portId, bool openOut)
    {
        var device = link.Device;
        var opening = MidiInPort.FromIdAsync(portId).AsTask();
        MidiInPort? opened;
        try
        {
            opened = await opening.WaitAsync(PortOpenTimeout);
        }
        catch (TimeoutException)
        {
            _ = opening.ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully)
                {
                    t.Result?.Dispose();
                }
                _ = t.Exception;
            }, TaskScheduler.Default);
            throw new InvalidOperationException(
                $"Windows did not open the MIDI port of {device.Name} within {PortOpenTimeout.TotalSeconds:0} seconds.");
        }
        link.UsbPort = opened ?? throw new InvalidOperationException($"Could not open {device.Name}. Another app may be using it.");
        link.Attempt.EnsureCurrent();
        var connection = link.Attempt.Connection;
        link.UsbMessage = (_, a) =>
        {
            var bytes = a.Message.RawData.ToArray();
            RawLine(connection, PortPath, bytes, bytes.Length > 0 && bytes[0] >= 0xF8);
            link.Deliver(PortPath, bytes);
        };
        link.UsbPort.MessageReceived += link.UsbMessage;
        link.Selector.Opened(PortPath);
        link.UsbWatcher = DeviceInformation.CreateWatcher(MidiInPort.GetDeviceSelector());
        link.UsbAdded = (_, _) => { };
        link.UsbRemoved = (_, u) =>
        {
            if (u.Id == portId)
            {
                Log.Info($"Input {connection}: {PortPath} of {device.Name} removed");
                if (link.Selector.Gone(PortPath))
                {
                    link.Attempt.Lost();
                }
            }
        };
        if (openOut)
        {
            (link.UsbOut, link.OutProblem) = await OpenPortOutAsync(portId);
            link.Attempt.EnsureCurrent();
        }
        link.UsbWatcher.Added += link.UsbAdded;
        link.UsbWatcher.Removed += link.UsbRemoved;
        link.UsbWatcher.Start();
    }

    /// <summary>
    /// Stage (a) of the input log: the bytes a device callback handed over, before any decoding or gate. Real-time bytes
    /// (clock, active sensing) arrive several times a second and are counted rather than each written.
    /// </summary>
    private static void RawLine(int connection, string path, byte[] bytes, bool realTime)
    {
        var line = $"Input {connection}: raw {Convert.ToHexString(bytes)} on {path}";
        if (!realTime)
        {
            Log.Debug(line);
        }
        else if (RawLog.Next($"{connection}:{path}:real-time", line + " (real-time)") is { } held)
        {
            Log.Debug(held);
        }
    }

    /// <summary>The MIDI out port of the same device as the input port <paramref name="portId"/> (<see cref="PianoOutSelection"/>).</summary>
    private static Task<PianoOutResult> OpenPortOutAsync(string portId)
    {
        static MidiPortInfo Info(DeviceInformation d) =>
            new(d.Id, d.Name, d.Properties.TryGetValue(ContainerProperty, out var c) && c is Guid g ? g : null);
        return PianoOutSelection.OpenAsync(
            async () => Info(await DeviceInformation.CreateFromIdAsync(portId, [ContainerProperty])),
            async () => [.. (await DeviceInformation.FindAllAsync(MidiOutPort.GetDeviceSelector(), [ContainerProperty])).Select(Info)],
            async port => await MidiOutPort.FromIdAsync(port.Id) is { } opened ? new UsbPianoOut(opened) : null);
    }

    private static async Task OpenBluetoothAsync(Link link)
    {
        var device = link.Device;
        link.BleDevice = await BluetoothLEDevice.FromBluetoothAddressAsync(device.BluetoothAddress)
            ?? throw new InvalidOperationException($"{device.Name} is not reachable.");
        link.Attempt.EnsureCurrent();
        link.BleSession = await GattSession.FromDeviceIdAsync(link.BleDevice.BluetoothDeviceId);
        link.Attempt.EnsureCurrent();
        link.BleSession.MaintainConnection = true;
        // Input never pairs: the FP-10 sends notes to an unpaired PC, and a bond lets Windows attach its own Bluetooth MIDI
        // driver, which then holds the piano's MIDI service (seen on the FP-10: the lookup below is denied). An unpaired
        // FP-10 refuses the demo, which then plays on the PC with the reason shown. Pairing is read from Windows' list of
        // paired devices (the one discovery uses), or from the device itself.
        var paired = device.Paired || link.BleDevice.DeviceInformation.Pairing.IsPaired;
        link.Paired = paired;

        // Right after a previous connection to the same piano closes, Windows reconnects in a flapping state for a
        // couple of seconds and reports no services (seen on the FP-10). Retry briefly before giving up.
        GattDeviceServicesResult services;
        for (var attempt = 1; ; attempt++)
        {
            services = await link.BleDevice.GetGattServicesForUuidAsync(BleMidiParser.ServiceUuid, BluetoothCacheMode.Uncached);
            // Every service object handed out is ours to dispose, used or not, whatever happens next.
            foreach (var service in services.Services)
            {
                link.AddBleService(service);
            }
            link.Attempt.EnsureCurrent();
            if ((services.Status == GattCommunicationStatus.Success && services.Services.Count > 0) || attempt == ServiceAttempts)
            {
                break;
            }
            await Task.Delay(ServiceRetryDelay);
            link.Attempt.EnsureCurrent();
        }
        if (services.Status != GattCommunicationStatus.Success || services.Services.Count == 0)
        {
            link.GattRefusal = services.Status.ToString();
            Log.Info($"Input {link.Attempt.Connection}: {GattPath} MIDI service lookup of {device.Name}: {services.Status}, {services.Services.Count} services (paired {paired})");
            throw new InvalidOperationException($"{device.Name} has no MIDI service ({services.Status}).");
        }
        var characteristics = await services.Services[0].GetCharacteristicsForUuidAsync(BleMidiParser.CharacteristicUuid, BluetoothCacheMode.Uncached);
        link.Attempt.EnsureCurrent();
        if (characteristics.Status != GattCommunicationStatus.Success || characteristics.Characteristics.Count == 0)
        {
            link.GattRefusal = characteristics.Status.ToString();
            Log.Info($"Input {link.Attempt.Connection}: {GattPath} MIDI I/O characteristic lookup of {device.Name}: {characteristics.Status} (paired {paired})");
            throw new InvalidOperationException($"{device.Name} has no MIDI I/O characteristic ({characteristics.Status}).");
        }

        var characteristic = characteristics.Characteristics[0];
        var parser = new BleMidiParser();
        var connection = link.Attempt.Connection;
        link.BleCharacteristic = characteristic;
        link.BleValueChanged = (_, a) =>
        {
            var packet = a.CharacteristicValue.ToArray();
            List<byte[]> messages;
            lock (parser)
            {
                messages = [.. parser.Feed(packet)];
            }
            RawLine(connection, GattPath, packet, messages.Count > 0 && messages.All(m => m.Length > 0 && m[0] >= 0xF8));
            if (messages.Count == 0)
            {
                Log.Debug($"Input {connection}: packet {Convert.ToHexString(packet)} on {GattPath} held no complete message");
            }
            foreach (var message in messages)
            {
                link.Deliver(GattPath, message);
            }
        };
        characteristic.ValueChanged += link.BleValueChanged;
        var status = await characteristic.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify);
        link.Attempt.EnsureCurrent();
        if (status != GattCommunicationStatus.Success)
        {
            throw new InvalidOperationException($"{device.Name} refused MIDI notifications ({status}).");
        }
        link.Selector.Opened(GattPath);
        Log.Info($"Input {connection}: {GattPath} of {device.Name} notifying (paired {paired})");
        link.BleStatusChanged = (d, _) =>
        {
            if (d.ConnectionStatus == BluetoothConnectionStatus.Disconnected)
            {
                Log.Info($"Input {connection}: {device.Name} disconnected its Bluetooth link");
                if (link.Selector.Gone(GattPath))
                {
                    link.Attempt.Lost();
                }
            }
        };
        link.BleDevice.ConnectionStatusChanged += link.BleStatusChanged;
        var properties = characteristic.CharacteristicProperties;
        if (!properties.HasFlag(GattCharacteristicProperties.WriteWithoutResponse) && !properties.HasFlag(GattCharacteristicProperties.Write))
        {
            link.OutProblem = Strings.Get("NNoMidiWrites");
            return;
        }
        var check = await characteristic.WriteValueWithResultAsync(
            BleMidiParser.Encode([.. PianoOut.AllNotesOff], Environment.TickCount64).AsBuffer(), GattWriteOption.WriteWithResponse);
        link.Attempt.EnsureCurrent();
        link.OutProblem = BleMidiOutCheck.Problem(check.Status == GattCommunicationStatus.Success,
            check.Status != GattCommunicationStatus.Unreachable, check.ProtocolError, paired, check.Status.ToString());
        Log.Info($"Input {connection}: {GattPath} MIDI out check: {check.Status}{(check.ProtocolError is { } error ? $" (protocol error {error})" : "")}, paired {paired}: "
            + (link.OutProblem is null ? "the demo can play on the piano over it" : $"not over it: {link.OutProblem}"));
        if (link.OutProblem is null)
        {
            link.BleOut = BlePianoOut.Create(characteristic);
        }
    }

    public void Disconnect() => _core.Disconnect();

    public void Dispose() => _core.Dispose();

    /// <summary>The resources and callbacks of one connection; released together, at most once.</summary>
    private sealed class Link : IDisposable
    {
        private readonly LogThrottle _ignoredLog = new(TimeSpan.FromSeconds(5));
        private readonly object _resources = new();

        public Link(MidiDeviceEntry device, InputAttempt attempt)
        {
            Device = device;
            Attempt = attempt;
            Selector.PathChosen += (path, first) => Log.Info(
                $"Input {attempt.Connection}: first message {Convert.ToHexString(first)} from {device.Name} on {path}; using {path}");
        }

        public MidiDeviceEntry Device { get; }
        public InputAttempt Attempt { get; }

        /// <summary>Which of the piano's routes delivers (one route for most devices; two for a Bluetooth piano Windows made a port for).</summary>
        public InputPathSelector Selector { get; } = new();

        /// <summary>One complete MIDI message from <paramref name="path"/>: passed on if that route is the one used.</summary>
        public void Deliver(string path, byte[] message)
        {
            if (Selector.Offer(path, message))
            {
                Attempt.Emit(message);
            }
            else if (_ignoredLog.Next(path, $"Input {Attempt.Connection}: ignored {Convert.ToHexString(message)} on {path}: {Selector.Chosen} is used") is { } line)
            {
                Log.Debug(line);
            }
        }
        public MidiInPort? UsbPort { get; set; }
        public TypedEventHandler<MidiInPort, MidiMessageReceivedEventArgs>? UsbMessage { get; set; }
        public DeviceWatcher? UsbWatcher { get; set; }
        public TypedEventHandler<DeviceWatcher, DeviceInformation>? UsbAdded { get; set; }
        public TypedEventHandler<DeviceWatcher, DeviceInformationUpdate>? UsbRemoved { get; set; }
        public BluetoothLEDevice? BleDevice { get; set; }
        public TypedEventHandler<BluetoothLEDevice, object>? BleStatusChanged { get; set; }
        public GattSession? BleSession { get; set; }
        public List<GattDeviceService> BleServices { get; } = [];
        public GattCharacteristic? BleCharacteristic { get; set; }
        public TypedEventHandler<GattCharacteristic, GattValueChangedEventArgs>? BleValueChanged { get; set; }
        public FakePianoLink? Fake { get; set; }
        public ComputerKeyboard? Keys { get; set; }
        public PianoOut? UsbOut { get; set; }
        public PianoOut? BleOut { get; set; }
        public string? OutProblem { get; set; }

        /// <summary>The Bluetooth piano was already bonded to Windows when its MIDI service was opened.</summary>
        public bool Paired { get; set; }

        /// <summary>The status of the direct route's MIDI service or characteristic lookup when it failed (e.g. AccessDenied).</summary>
        public string? GattRefusal { get; set; }
        public bool FakeRefuses { get; set; }

        public PianoOut? Out => FakeRefuses ? null : Fake?.Out ?? UsbOut ?? BleOut;

        /// <summary>
        /// Releases what the link holds. It can run again: an open that was given up on (timed out or replaced) may still
        /// finish and set more resources, which the next call releases.
        /// </summary>
        public void Dispose()
        {
            lock (_resources)
            {
                DisposeLocked();
            }
        }

        /// <summary>
        /// Releases the direct Bluetooth route only (its MIDI out, notifications, service, session and device), leaving
        /// Windows' port and everything else open: for a route that opened late or failed (<see cref="LateRoute"/>).
        /// </summary>
        public void ReleaseBluetooth()
        {
            lock (_resources)
            {
                ReleaseBluetoothLocked();
            }
        }

        /// <summary>Keeps a service object handed out while opening, to be released with the link.</summary>
        public void AddBleService(GattDeviceService service)
        {
            lock (_resources)
            {
                BleServices.Add(service);
            }
        }

        private void DisposeLocked()
        {
            // First, while the device is still open: release the piano's notes and send All Notes Off.
            UsbOut?.Dispose();
            UsbOut = null;
            BleOut?.Dispose();
            BleOut = null;
            Fake?.Dispose();
            Fake = null;
            Keys?.ReleaseAll();
            if (UsbWatcher is not null)
            {
                if (UsbAdded is not null)
                {
                    UsbWatcher.Added -= UsbAdded;
                }
                if (UsbRemoved is not null)
                {
                    UsbWatcher.Removed -= UsbRemoved;
                }
                if (UsbWatcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
                {
                    UsbWatcher.Stop();
                }
                UsbWatcher = null;
            }
            if (UsbPort is not null)
            {
                if (UsbMessage is not null)
                {
                    UsbPort.MessageReceived -= UsbMessage;
                }
                UsbPort.Dispose();
                UsbPort = null;
            }
            ReleaseBluetoothLocked();
        }

        private void ReleaseBluetoothLocked()
        {
            BleOut?.Dispose();
            BleOut = null;
            if (BleCharacteristic is not null && BleValueChanged is not null)
            {
                BleCharacteristic.ValueChanged -= BleValueChanged;
            }
            BleCharacteristic = null;
            if (BleDevice is not null && BleStatusChanged is not null)
            {
                BleDevice.ConnectionStatusChanged -= BleStatusChanged;
            }
            BleStatusChanged = null;
            foreach (var service in BleServices)
            {
                service.Dispose();
            }
            BleServices.Clear();
            BleSession?.Dispose();
            BleSession = null;
            BleDevice?.Dispose();
            BleDevice = null;
        }
    }
}

/// <summary>MIDI out over the piano's USB MIDI port.</summary>
internal sealed class UsbPianoOut(IMidiOutPort port) : PianoOut
{
    protected override void Write(byte[] message) => port.SendBuffer(message.AsBuffer());

    protected override void Release() => port.Dispose();
}

/// <summary>
/// MIDI out over BLE-MIDI: each message is one packet written to the MIDI I/O characteristic (without response if the
/// piano allows it), queued and written in order (<see cref="QueuedPianoOut"/>). A write the piano does not accept
/// (any status other than Success) faults the output; closing waits at most 500 ms for All Notes Off to be written.
/// </summary>
internal static class BlePianoOut
{
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromMilliseconds(500);

    public static QueuedPianoOut Create(GattCharacteristic characteristic)
    {
        var option = characteristic.CharacteristicProperties.HasFlag(GattCharacteristicProperties.WriteWithoutResponse)
            ? GattWriteOption.WriteWithoutResponse
            : GattWriteOption.WriteWithResponse;
        return new QueuedPianoOut(async message =>
        {
            var result = await characteristic.WriteValueWithResultAsync(BleMidiParser.Encode(message, Environment.TickCount64).AsBuffer(), option);
            if (result.Status != GattCommunicationStatus.Success)
            {
                throw new IOException($"the piano did not accept a MIDI write ({result.Status}" +
                    (result.ProtocolError is { } p ? $", protocol error {p}" : "") + ")");
            }
        }, DrainTimeout);
    }
}
