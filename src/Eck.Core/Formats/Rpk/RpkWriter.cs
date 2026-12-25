using System.Buffers.Binary;
using Eck.Core.Diagnostics;
using Eck.Core.IO;

namespace Eck.Core.Formats.Rpk;

/// <summary>Data for one entry of a package being written: in memory or streamed from another package.</summary>
public abstract class RpkSource
{
    public abstract long Length { get; }
    public abstract void CopyTo(Stream destination);

    public static RpkSource FromBytes(byte[] data) => new BytesSource(data);
    public static RpkSource FromEntry(RpkArchive archive, RpkEntry entry) => new EntrySource(archive, entry);

    private sealed class BytesSource(byte[] data) : RpkSource
    {
        public override long Length => data.Length;
        public override void CopyTo(Stream destination) => destination.Write(data, 0, data.Length);
    }

    private sealed class EntrySource(RpkArchive archive, RpkEntry entry) : RpkSource
    {
        public override long Length => entry.Size;
        public override void CopyTo(Stream destination) => archive.CopyTo(entry, destination);
    }
}

public sealed record RpkItem(string Name, RpkSource Data);

/// <summary>
/// Writes RPK packages the way the game reads them: lowercase names, table sorted byte-wise,
/// data in table order right after the table. Files are written through <see cref="SafeFiles"/>
/// (temp file + atomic replace), never in place.
/// </summary>
public static class RpkWriter
{
    public static void Write(string path, IEnumerable<RpkItem> items)
    {
        var sorted = Prepare(items);
        SafeFiles.Write(path, s => WriteTo(s, sorted));
        Log.Info("rpk", $"Записан пакет {path}: {sorted.Count} записей");
    }

    public static byte[] Build(IEnumerable<RpkItem> items)
    {
        var sorted = Prepare(items);
        using var ms = new MemoryStream();
        WriteTo(ms, sorted);
        return ms.ToArray();
    }

    /// <summary>All entries of <paramref name="source"/>, with some replaced, added or removed.</summary>
    public static List<RpkItem> Rebuild(RpkArchive source, IReadOnlyDictionary<string, byte[]> replaceOrAdd, IEnumerable<string>? remove = null)
    {
        var removeSet = new HashSet<string>(remove ?? [], StringComparer.OrdinalIgnoreCase);
        var items = new List<RpkItem>();
        foreach (var e in source.Entries)
        {
            if (removeSet.Contains(e.Name) || replaceOrAdd.ContainsKey(e.Name))
                continue;
            items.Add(new RpkItem(e.Name, RpkSource.FromEntry(source, e)));
        }
        foreach (var (name, data) in replaceOrAdd)
            items.Add(new RpkItem(RpkNames.Normalize(name), RpkSource.FromBytes(data)));
        return items;
    }

    private static List<RpkItem> Prepare(IEnumerable<RpkItem> items)
    {
        var list = items.ToList();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        long total = 0;
        foreach (var item in list)
        {
            if (!RpkNames.IsValid(item.Name, out var problem))
                throw new ArgumentException(problem);
            if (!seen.Add(item.Name))
                throw new ArgumentException($"Повторяющееся имя записи «{item.Name}»");
            total += item.Data.Length;
        }
        if (8L + (long)list.Count * RpkArchive.EntrySize + total > uint.MaxValue)
            throw new ArgumentException("Пакет больше 4 ГБ — формат RPK хранит 32-битные смещения");
        list.Sort((a, b) => RpkNames.Compare(a.Name, b.Name));
        return list;
    }

    private static void WriteTo(Stream s, List<RpkItem> sorted)
    {
        uint tableBytes = (uint)(sorted.Count * RpkArchive.EntrySize);
        var head = new byte[8 + tableBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(head, RpkArchive.Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(4), tableBytes);
        long offset = 0;
        for (int i = 0; i < sorted.Count; i++)
        {
            var rec = head.AsSpan(8 + i * RpkArchive.EntrySize, RpkArchive.EntrySize);
            Name16.From(sorted[i].Name).Raw.CopyTo(rec);
            BinaryPrimitives.WriteUInt32LittleEndian(rec[16..], (uint)offset);
            BinaryPrimitives.WriteUInt32LittleEndian(rec[20..], (uint)sorted[i].Data.Length);
            offset += sorted[i].Data.Length;
        }
        s.Write(head);
        foreach (var item in sorted)
        {
            long before = s.CanSeek ? s.Position : -1;
            item.Data.CopyTo(s);
            if (before >= 0 && s.Position - before != item.Data.Length)
                throw new IOException($"Размер данных записи «{item.Name}» изменился во время записи");
        }
    }
}
