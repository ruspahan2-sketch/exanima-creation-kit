using System.Buffers.Binary;
using Eck.Core.Diagnostics;
using Eck.Core.IO;
using Microsoft.Win32.SafeHandles;

namespace Eck.Core.Formats.Rpk;

/// <summary>One entry of an RPK table.</summary>
public sealed class RpkEntry
{
    public required string Name { get; init; }
    /// <summary>Absolute offset of the data inside the container (file or nested buffer).</summary>
    public required long DataOffset { get; init; }
    public required int Size { get; init; }
    /// <summary>Position in the on-disk table.</summary>
    public required int Index { get; init; }
    public uint Reserved1 { get; init; }
    public uint Reserved2 { get; init; }

    public override string ToString() => Name;
}

/// <summary>
/// Read-only RPK package (magic 0xAFBF0C01): <c>u32 magic, u32 table_bytes, 32-byte entries
/// {name[16], u32 offset (from data start = 8 + table_bytes), u32 size, u32 0, u32 0}, data</c>.
/// The game finds entries by binary search over lowercase 16-byte names, so the table must stay sorted.
/// File-backed archives use positional reads and are safe to read from several threads.
/// </summary>
public sealed class RpkArchive : IDisposable
{
    public const uint Magic = 0xAFBF0C01;
    public const int EntrySize = 32;

    private readonly SafeFileHandle? _file;
    private readonly byte[]? _memory;
    private readonly List<RpkEntry> _entries;
    private readonly Dictionary<string, RpkEntry> _byName;

    private RpkArchive(string displayName, string? path, SafeFileHandle? file, byte[]? memory, long length)
    {
        DisplayName = displayName;
        FilePath = path;
        _file = file;
        _memory = memory;
        Length = length;
        (_entries, IsSorted, HasUppercase) = ReadTable();
        _byName = new Dictionary<string, RpkEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in _entries)
            _byName.TryAdd(e.Name, e);
    }

    public string DisplayName { get; }
    public string? FilePath { get; }
    public long Length { get; }
    public IReadOnlyList<RpkEntry> Entries => _entries;
    /// <summary>Table order is the byte order the game's binary search needs.</summary>
    public bool IsSorted { get; }
    public bool HasUppercase { get; }

    public static RpkArchive Open(string path)
    {
        var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        try
        {
            var a = new RpkArchive(Path.GetFileName(path), path, handle, null, RandomAccess.GetLength(handle));
            Log.Debug("rpk", $"Открыт пакет {a.DisplayName}: {a.Entries.Count} записей, {a.Length / 1048576.0:F1} МБ");
            return a;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    public static RpkArchive FromMemory(byte[] data, string displayName) =>
        new(displayName, null, null, data, data.Length);

    public static bool LooksLikeRpk(ReadOnlySpan<byte> head) =>
        head.Length >= 8 && BinaryPrimitives.ReadUInt32LittleEndian(head) == Magic;

    public RpkEntry? Find(string name) => _byName.GetValueOrDefault(name);

    public byte[] Read(RpkEntry entry)
    {
        var buf = new byte[entry.Size];
        ReadAt(entry.DataOffset, buf);
        return buf;
    }

    /// <summary>Reads up to <paramref name="max"/> first bytes of an entry (type detection).</summary>
    public byte[] ReadHead(RpkEntry entry, int max)
    {
        var buf = new byte[Math.Min(max, entry.Size)];
        ReadAt(entry.DataOffset, buf);
        return buf;
    }

    /// <summary>Copies an entry to a stream in blocks (big sounds and textures).</summary>
    public void CopyTo(RpkEntry entry, Stream destination)
    {
        var buf = new byte[Math.Min(entry.Size, 1 << 20)];
        long pos = entry.DataOffset, left = entry.Size;
        while (left > 0)
        {
            int n = (int)Math.Min(left, buf.Length);
            ReadAt(pos, buf.AsSpan(0, n));
            destination.Write(buf, 0, n);
            pos += n;
            left -= n;
        }
    }

    /// <summary>Opens an entry that is itself an RPK (.rml material libraries, .fds, actors.rpk).</summary>
    public RpkArchive OpenNested(RpkEntry entry) => FromMemory(Read(entry), DisplayName + "/" + entry.Name);

    public void Dispose() => _file?.Dispose();

    private void ReadAt(long offset, Span<byte> dst)
    {
        if (offset < 0 || offset + dst.Length > Length)
            throw new EckFormatException($"Чтение за пределами пакета {DisplayName}", offset);
        if (_memory != null)
        {
            _memory.AsSpan((int)offset, dst.Length).CopyTo(dst);
            return;
        }
        int done = 0;
        while (done < dst.Length)
        {
            int n = RandomAccess.Read(_file!, dst.Slice(done), offset + done);
            if (n <= 0)
                throw new EndOfStreamException($"Пакет {DisplayName} обрывается на 0x{offset + done:X}");
            done += n;
        }
    }

    private (List<RpkEntry>, bool sorted, bool upper) ReadTable()
    {
        Span<byte> head = stackalloc byte[8];
        if (Length < 8)
            throw new EckFormatException($"{DisplayName}: слишком короткий файл для пакета RPK");
        ReadAt(0, head);
        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(head);
        if (magic != Magic)
            throw new EckFormatException($"{DisplayName}: не пакет RPK (сигнатура {magic:X8})", 0);
        uint tableBytes = BinaryPrimitives.ReadUInt32LittleEndian(head[4..]);
        if (tableBytes % EntrySize != 0 || 8L + tableBytes > Length)
            throw new EckFormatException($"{DisplayName}: неверный размер таблицы {tableBytes}", 4);
        var table = new byte[tableBytes];
        ReadAt(8, table);
        long dataStart = 8L + tableBytes;
        int count = (int)(tableBytes / EntrySize);
        var list = new List<RpkEntry>(count);
        bool sorted = true, upper = false;
        ReadOnlySpan<byte> prev = default;
        for (int i = 0; i < count; i++)
        {
            var rec = table.AsSpan(i * EntrySize, EntrySize);
            var name = Name16.FromRaw(rec[..16]);
            uint off = BinaryPrimitives.ReadUInt32LittleEndian(rec[16..]);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(rec[20..]);
            long abs = dataStart + off;
            if (abs + size > Length || size > int.MaxValue)
                throw new EckFormatException($"{DisplayName}: запись «{name.Text}» выходит за конец файла", 8 + i * EntrySize);
            if (i > 0 && RpkNames.CompareRaw(prev, rec[..16]) > 0)
                sorted = false;
            if (name.Text.Any(char.IsUpper))
                upper = true;
            prev = rec[..16];
            list.Add(new RpkEntry
            {
                Name = name.Text,
                DataOffset = abs,
                Size = (int)size,
                Index = i,
                Reserved1 = BinaryPrimitives.ReadUInt32LittleEndian(rec[24..]),
                Reserved2 = BinaryPrimitives.ReadUInt32LittleEndian(rec[28..]),
            });
        }
        return (list, sorted, upper);
    }
}

/// <summary>Name rules shared by the reader and the writer.</summary>
public static class RpkNames
{
    /// <summary>Byte-wise comparison of 16-byte names, as the game's lookup does.</summary>
    public static int CompareRaw(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        for (int i = 0; i < Name16.Size; i++)
        {
            int d = a[i] - b[i];
            if (d != 0)
                return d;
        }
        return 0;
    }

    public static int Compare(string a, string b) => CompareRaw(Name16.From(a).Raw, Name16.From(b).Raw);

    /// <summary>The game lowercases the requested name before the search, so stored names must be lowercase.</summary>
    public static string Normalize(string name) => name.ToLowerInvariant();

    public static bool IsValid(string name, out string problem)
    {
        if (string.IsNullOrEmpty(name))
        {
            problem = "Пустое имя записи";
            return false;
        }
        if (!Name16.IsValid(name, out problem))
            return false;
        if (name != Normalize(name))
        {
            problem = $"Имя «{name}» должно быть в нижнем регистре";
            return false;
        }
        return true;
    }
}
