using System.Globalization;
using System.Text.RegularExpressions;

namespace PianoCoach.Input;

/// <summary>A Bluetooth LE MIDI device: found by scanning, or paired with Windows (then with its device container).</summary>
public sealed record BlePianoInfo(ulong Address, string Name, Guid? Container = null);

/// <summary>
/// One piano in the device list. A Bluetooth piano may carry the MIDI port Windows' own Bluetooth MIDI driver made for
/// it (<see cref="WindowsPortId"/>) besides its address; <see cref="Address"/> is 0 if only that port is known. A
/// cabled (USB) piano has only its port. <see cref="Paired"/>: the Bluetooth piano is in Windows' list of paired devices
/// (matched by address, or its port by device container).
/// </summary>
public sealed record PianoListing(string Name, bool Bluetooth, ulong Address, string? WindowsPortId, bool Paired = false);

/// <summary>
/// Builds the device list with one entry per piano. Once Windows pairs a Bluetooth MIDI piano, its Bluetooth MIDI driver
/// adds MIDI ports for it ("FP-10 (Bluetooth MIDI IN)"), so the same piano shows up both as a port and in the Bluetooth
/// scan. A port is recognised as Bluetooth by its id (Windows' BLE MIDI driver: "BLE10", "BLE20") or its name, and joined
/// with the scanned or paired device by device container, by the address in the port id, or by name.
/// </summary>
public static partial class PianoPortMerge
{
    public static IReadOnlyList<PianoListing> Merge(IReadOnlyList<MidiPortInfo> ports, IReadOnlyList<BlePianoInfo> paired, IReadOnlyList<BlePianoInfo> scanned)
    {
        ArgumentNullException.ThrowIfNull(ports);
        ArgumentNullException.ThrowIfNull(paired);
        ArgumentNullException.ThrowIfNull(scanned);
        var cabled = new List<PianoListing>();
        var bluetooth = new List<PianoListing>();
        foreach (var port in ports)
        {
            if (!IsBluetoothPort(port))
            {
                cabled.Add(new PianoListing(port.Name, false, 0, port.Id));
                continue;
            }
            var name = BaseName(port.Name);
            var address = AddressOf(port, name, paired, scanned);
            var known = address == 0 ? -1 : bluetooth.FindIndex(b => b.Address == address);
            if (known >= 0)
            {
                continue; // a second port of the same piano (e.g. a MIDI 2.0 one); the first is enough
            }
            if (address == 0 && bluetooth.Any(b => b.Address == 0 && string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            var shown = scanned.FirstOrDefault(s => address != 0 && s.Address == address)?.Name ?? name;
            var isPaired = (address != 0 && paired.Any(p => p.Address == address)) || (port.Container is { } c && paired.Any(p => p.Container == c));
            bluetooth.Add(new PianoListing(shown, true, address, port.Id, isPaired));
        }
        foreach (var device in scanned)
        {
            if (!bluetooth.Any(b => b.Address == device.Address))
            {
                bluetooth.Add(new PianoListing(device.Name, true, device.Address, null, paired.Any(p => p.Address == device.Address)));
            }
        }
        return [.. cabled, .. bluetooth];
    }

    /// <summary>Whether a MIDI port belongs to Windows' Bluetooth LE MIDI driver.</summary>
    public static bool IsBluetoothPort(MidiPortInfo port)
    {
        ArgumentNullException.ThrowIfNull(port);
        return BleDriverId().IsMatch(port.Id) || port.Name.Contains("Bluetooth MIDI", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The piano's own name in a Bluetooth port's name: "FP-10 (Bluetooth MIDI IN)" is "FP-10".</summary>
    public static string BaseName(string portName)
    {
        ArgumentNullException.ThrowIfNull(portName);
        var name = BluetoothSuffix().Replace(portName, "").Trim();
        return name.Length == 0 ? portName.Trim() : name;
    }

    private static ulong AddressOf(MidiPortInfo port, string name, IReadOnlyList<BlePianoInfo> paired, IReadOnlyList<BlePianoInfo> scanned)
    {
        if (port.Container is { } container && paired.FirstOrDefault(p => p.Container == container) is { } byContainer)
        {
            return byContainer.Address;
        }
        foreach (Match hex in HexAddress().Matches(port.Id))
        {
            var value = ulong.Parse(hex.Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            if (paired.Concat(scanned).Any(d => d.Address == value))
            {
                return value;
            }
        }
        var byName = scanned.Concat(paired).Where(d => string.Equals(BaseName(d.Name), name, StringComparison.OrdinalIgnoreCase))
            .Select(d => d.Address).Distinct().ToList();
        return byName.Count == 1 ? byName[0] : 0;
    }

    [GeneratedRegex(@"BLE\d{2}", RegexOptions.IgnoreCase)]
    private static partial Regex BleDriverId();

    [GeneratedRegex(@"\s*\(?\s*Bluetooth MIDI( IN| OUT)?\s*\)?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex BluetoothSuffix();

    [GeneratedRegex(@"(?<![0-9A-Fa-f])[0-9A-Fa-f]{12}(?![0-9A-Fa-f])")]
    private static partial Regex HexAddress();
}
