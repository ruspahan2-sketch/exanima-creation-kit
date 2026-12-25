using System.Buffers.Binary;
using BsDiff;

namespace Eck.Core.Mods;

/// <summary>
/// Binary difference of two files: bsdiff 4 through the BsDiff package (LogosBible, MIT; bzip2 by SharpZipLib, MIT).
/// Small edits of a level (moved objects, a few added records) give a patch of a few kilobytes, and the patch holds
/// only the bytes the old file does not have.
/// </summary>
public static class Delta
{
    public static byte[] Create(byte[] oldData, byte[] newData)
    {
        // A file that is as long as the old one and differs from it here and there (a ground of fifty megabytes with a hill moved): byte by byte, in the same format. Sorting all of the old one takes minutes.
        if (newData.Length > 0 && oldData.Length == newData.Length)
        {
            var differs = new byte[newData.Length];
            int same = 0;
            for (int i = 0; i < newData.Length; i++)
                if ((differs[i] = (byte)(newData[i] - oldData[i])) == 0)
                    same++;
            if (same >= newData.Length * 0.97)
                return InPlace(differs);
        }
        using var ms = new MemoryStream();
        BinaryPatch.Create(oldData, newData, ms);
        return ms.ToArray();
    }

    /// <summary>A bsdiff 4 patch of one step: all of the old file with these numbers added to it (magic, the lengths of the packed parts, the new length; the steps, what is added, what is new).</summary>
    private static byte[] InPlace(byte[] differs)
    {
        static byte[] Pack(byte[] data)
        {
            using var to = new MemoryStream();
            using (var bz = new ICSharpCode.SharpZipLib.BZip2.BZip2OutputStream(to) { IsStreamOwner = false })
                bz.Write(data, 0, data.Length);
            return to.ToArray();
        }
        var steps = new byte[24];
        BinaryPrimitives.WriteInt64LittleEndian(steps, differs.Length);
        var (step, added, extra) = (Pack(steps), Pack(differs), Pack([]));
        var head = new byte[32];
        "BSDIFF40"u8.CopyTo(head);
        BinaryPrimitives.WriteInt64LittleEndian(head.AsSpan(8), step.Length);
        BinaryPrimitives.WriteInt64LittleEndian(head.AsSpan(16), added.Length);
        BinaryPrimitives.WriteInt64LittleEndian(head.AsSpan(24), differs.Length);
        return [.. head, .. step, .. added, .. extra];
    }

    /// <summary>
    /// The new file from <paramref name="oldData"/> and the patch; a damaged patch, or one that would make more than
    /// <paramref name="expectedSize"/> bytes, gives <see cref="InvalidDataException"/>.
    /// </summary>
    public static byte[] Apply(byte[] oldData, byte[] patch, long expectedSize)
    {
        using var input = new MemoryStream(oldData, writable: false);
        using var output = new CappedStream(expectedSize);
        try
        {
            BinaryPatch.Apply(input, () => new MemoryStream(patch, writable: false), output);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not InvalidDataException)
        {
            throw new InvalidDataException($"Разница повреждена: {ex.Message}", ex);
        }
        return output.ToArray();
    }

    /// <summary>A memory stream that refuses to grow past a limit (a damaged patch must not fill the memory).</summary>
    private sealed class CappedStream(long cap) : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count)
        {
            Check(count);
            base.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Check(buffer.Length);
            base.Write(buffer);
        }

        public override void WriteByte(byte value)
        {
            Check(1);
            base.WriteByte(value);
        }

        private void Check(int count)
        {
            if (Position + count > cap)
                throw new InvalidDataException($"Разница даёт файл больше заявленного ({cap:N0} байт)");
        }
    }
}
