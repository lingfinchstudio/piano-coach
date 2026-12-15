using System.Security.Cryptography;
using System.Text;

namespace PianoCoach.Score;

/// <summary>
/// Verovio's own output for one score at one layout: its timemap, its MEI, its pages' SVG, and what it was asked note by
/// note (the page of a played note no page draws, the pitch of a note the MEI does not spell). With it a score opens
/// without Verovio loading, laying out or rendering it (which is most of a long score's load time).
/// </summary>
public sealed record VerovioLayout(
    string Timemap,
    string Mei,
    IReadOnlyList<string> PageSvgs,
    IReadOnlyDictionary<string, int> UndrawnPages,
    IReadOnlyDictionary<string, int> Pitches);

/// <summary>
/// Keeps <see cref="VerovioLayout"/>s on disk, one file per key (a hash of the MusicXML, the layout and Verovio's version),
/// the <see cref="Keep"/> most recently used. A file that cannot be read is treated as missing and removed (as is one
/// whose content then does not parse, see <see cref="Remove"/>); a failure to
/// write only means the next load asks Verovio again.
/// </summary>
public sealed class LayoutCache(string directory)
{
    // Bump when what a layout holds changes.
    private const int Format = 2;

    private static readonly byte[] Magic = "PCLC"u8.ToArray();

    public string Directory { get; } = directory;

    /// <summary>How many layouts are kept.</summary>
    public int Keep { get; init; } = 60;

    /// <summary>The key of a score laid out with these Verovio options by this Verovio version.</summary>
    public static string KeyFor(string musicXml, string verovioOptions, string verovioVersion) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{Format}\n{verovioVersion}\n{verovioOptions}\n{musicXml}")));

    private string PathOf(string key) => Path.Combine(Directory, key + ".layout");

    public VerovioLayout? TryRead(string key)
    {
        var path = PathOf(key);
        try
        {
            using var reader = new BinaryReader(File.OpenRead(path), Encoding.UTF8);
            if (!reader.ReadBytes(Magic.Length).AsSpan().SequenceEqual(Magic) || reader.ReadInt32() != Format || reader.ReadString() != key)
            {
                throw new InvalidDataException("Not this layout");
            }

            var timemap = reader.ReadString();
            var mei = reader.ReadString();
            var pages = new string[Count(reader)];
            for (var i = 0; i < pages.Length; i++)
            {
                pages[i] = reader.ReadString();
            }

            var undrawn = ReadMap(reader);
            var pitches = ReadMap(reader);
            if (reader.BaseStream.Position != reader.BaseStream.Length)
            {
                throw new InvalidDataException("Trailing data");
            }

            reader.Dispose();
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            return new VerovioLayout(timemap, mei, pages, undrawn, pitches);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or OverflowException or FormatException)
        {
            TryDelete(path);
            return null;
        }
    }

    private static Dictionary<string, int> ReadMap(BinaryReader reader)
    {
        var count = Count(reader);
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < count; i++)
        {
            map[reader.ReadString()] = reader.ReadInt32();
        }

        return map;
    }

    private static void WriteMap(BinaryWriter writer, IReadOnlyDictionary<string, int> map)
    {
        writer.Write(map.Count);
        foreach (var (id, value) in map)
        {
            writer.Write(id);
            writer.Write(value);
        }
    }

    // A count no bigger than the bytes left, so a damaged file cannot ask for a huge array.
    private static int Count(BinaryReader reader)
    {
        var count = reader.ReadInt32();
        return count >= 0 && count <= reader.BaseStream.Length - reader.BaseStream.Position ? count : throw new InvalidDataException("Bad count");
    }

    /// <summary>Forgets a layout whose content turned out unusable (the file itself read well).</summary>
    public void Remove(string key) => TryDelete(PathOf(key));

    public void Write(string key, VerovioLayout layout)
    {
        var path = PathOf(key);
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            using (var writer = new BinaryWriter(File.Create(temp), Encoding.UTF8))
            {
                writer.Write(Magic);
                writer.Write(Format);
                writer.Write(key);
                writer.Write(layout.Timemap);
                writer.Write(layout.Mei);
                writer.Write(layout.PageSvgs.Count);
                foreach (var svg in layout.PageSvgs)
                {
                    writer.Write(svg);
                }

                WriteMap(writer, layout.UndrawnPages);
                WriteMap(writer, layout.Pitches);
            }

            File.Move(temp, path, overwrite: true);
            Prune();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            TryDelete(temp);
        }
    }

    private void Prune()
    {
        foreach (var old in new DirectoryInfo(Directory).GetFiles("*.layout").OrderByDescending(f => f.LastWriteTimeUtc).Skip(Keep))
        {
            TryDelete(old.FullName);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
