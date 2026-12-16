using System.Security.Cryptography;
using System.Text;

namespace PianoCoach.Score;

/// <summary>
/// Verovio's own output for one score at one layout: its timemap, its MEI, its pages (already normalized for Direct2D),
/// and what it was asked note by note (the page of a played note no page draws, the pitch of a note the MEI does not
/// spell). With it a score opens without Verovio loading, laying out or rendering it, or its pages being normalized
/// (which is most of a long score's load time).
/// </summary>
public sealed record VerovioLayout(
    string Timemap,
    string Mei,
    IReadOnlyList<SvgForDirect2D.Page> Pages,
    IReadOnlyDictionary<string, int> UndrawnPages,
    IReadOnlyDictionary<string, int> Pitches);

/// <summary>
/// Keeps <see cref="VerovioLayout"/>s on disk, one file per key (a hash of the MusicXML, the layout and Verovio's version),
/// the <see cref="Keep"/> most recently used. Each file ends with a hash of what it holds. A file that cannot be read or
/// whose hash does not match is treated as missing and removed (as is one
/// whose content then does not parse, see <see cref="Remove"/>); a failure to
/// write only means the next load asks Verovio again.
/// </summary>
public sealed class LayoutCache(string directory)
{
    // Bump when what a layout holds changes.
    private const int Format = 3;

    // The pages are normalized by this build of PianoCoach.Score: another build may normalize them otherwise.
    private static readonly Guid Build = typeof(LayoutCache).Assembly.ManifestModule.ModuleVersionId;

    private static readonly byte[] Magic = "PCLC"u8.ToArray();

    public string Directory { get; } = directory;

    /// <summary>How many layouts are kept.</summary>
    public int Keep { get; init; } = 60;

    /// <summary>The key of a score laid out with these Verovio options by this Verovio version (and normalized by this build).</summary>
    public static string KeyFor(string musicXml, string verovioOptions, string verovioVersion) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{Format}\n{Build}\n{verovioVersion}\n{verovioOptions}\n{musicXml}")));

    private string PathOf(string key) => Path.Combine(Directory, key + ".layout");

    public VerovioLayout? TryRead(string key)
    {
        var path = PathOf(key);
        try
        {
            var bytes = File.ReadAllBytes(path);
            const int HashSize = SHA256.HashSizeInBytes;
            if (bytes.Length < HashSize || !SHA256.HashData(bytes.AsSpan(0, bytes.Length - HashSize)).AsSpan().SequenceEqual(bytes.AsSpan(bytes.Length - HashSize)))
            {
                throw new InvalidDataException("Damaged layout");
            }

            using var reader = new BinaryReader(new MemoryStream(bytes, 0, bytes.Length - HashSize), Encoding.UTF8);
            if (!reader.ReadBytes(Magic.Length).AsSpan().SequenceEqual(Magic) || reader.ReadInt32() != Format || reader.ReadString() != key)
            {
                throw new InvalidDataException("Not this layout");
            }

            var timemap = reader.ReadString();
            var mei = reader.ReadString();
            var pages = ReadList(reader, ReadPage);
            var undrawn = ReadMap(reader);
            var pitches = ReadMap(reader);
            if (reader.BaseStream.Position != reader.BaseStream.Length)
            {
                throw new InvalidDataException("Trailing data");
            }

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

    private static SvgForDirect2D.Page ReadPage(BinaryReader reader)
    {
        var svg = reader.ReadString();
        var width = reader.ReadDouble();
        var height = reader.ReadDouble();
        var measures = reader.ReadBoolean()
            ? ReadList(reader, r => new SvgForDirect2D.MeasureBox(r.ReadString(), r.ReadInt32(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble()))
            : null;
        var measureOfNote = reader.ReadBoolean() ? ReadMap(reader) : null;
        var systems = reader.ReadBoolean()
            ? ReadList(reader, r => new SvgForDirect2D.SystemBox(r.ReadInt32(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble()))
            : null;
        var heads = reader.ReadBoolean() ? ReadList(reader, r => new SvgForDirect2D.NoteHead(r.ReadString(), r.ReadDouble(), r.ReadDouble())) : null;
        return new SvgForDirect2D.Page(svg, width, height, measures, measureOfNote, systems, heads);
    }

    private static void WritePage(BinaryWriter writer, SvgForDirect2D.Page page)
    {
        writer.Write(page.Svg);
        writer.Write(page.Width);
        writer.Write(page.Height);
        WriteOptional(writer, page.Measures, m => WriteList(writer, m, b =>
        {
            writer.Write(b.Id);
            writer.Write(b.System);
            writer.Write(b.Left);
            writer.Write(b.Top);
            writer.Write(b.Right);
            writer.Write(b.Bottom);
        }));
        WriteOptional(writer, page.MeasureOfNote, m => WriteMap(writer, m));
        WriteOptional(writer, page.Systems, m => WriteList(writer, m, b =>
        {
            writer.Write(b.Index);
            writer.Write(b.Top);
            writer.Write(b.Bottom);
            writer.Write(b.StaffTop);
            writer.Write(b.StaffBottom);
        }));
        WriteOptional(writer, page.Heads, m => WriteList(writer, m, h =>
        {
            writer.Write(h.Id);
            writer.Write(h.X);
            writer.Write(h.Y);
        }));
    }

    private static void WriteOptional<T>(BinaryWriter writer, T? value, Action<T> write)
        where T : class
    {
        writer.Write(value is not null);
        if (value is not null)
        {
            write(value);
        }
    }

    private static List<T> ReadList<T>(BinaryReader reader, Func<BinaryReader, T> read)
    {
        var count = Count(reader);
        var list = new List<T>(count);
        for (var i = 0; i < count; i++)
        {
            list.Add(read(reader));
        }

        return list;
    }

    private static void WriteList<T>(BinaryWriter writer, IReadOnlyList<T> list, Action<T> write)
    {
        writer.Write(list.Count);
        foreach (var item in list)
        {
            write(item);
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

    // A count no bigger than the bytes left, so a damaged file cannot ask for a huge list.
    private static int Count(BinaryReader reader)
    {
        var count = reader.ReadInt32();
        return count >= 0 && count <= reader.BaseStream.Length - reader.BaseStream.Position ? count : throw new InvalidDataException("Bad count");
    }

    /// <summary>Forgets a layout whose content turned out unusable (its file read well).</summary>
    public void Remove(string key) => TryDelete(PathOf(key));

    public void Write(string key, VerovioLayout layout)
    {
        var path = PathOf(key);
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            var content = new MemoryStream();
            using (var writer = new BinaryWriter(content, Encoding.UTF8, leaveOpen: true))
            {
                writer.Write(Magic);
                writer.Write(Format);
                writer.Write(key);
                writer.Write(layout.Timemap);
                writer.Write(layout.Mei);
                WriteList(writer, layout.Pages, p => WritePage(writer, p));
                WriteMap(writer, layout.UndrawnPages);
                WriteMap(writer, layout.Pitches);
            }

            content.Write(SHA256.HashData(content.GetBuffer().AsSpan(0, (int)content.Length)));
            System.IO.Directory.CreateDirectory(Directory);
            using (var file = File.Create(temp))
            {
                content.WriteTo(file);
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
