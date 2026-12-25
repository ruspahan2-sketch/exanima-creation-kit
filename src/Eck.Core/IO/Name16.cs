using System.Text;

namespace Eck.Core.IO;

/// <summary>
/// A fixed 16-byte name as stored by the game (Latin-1, zero padded, no terminator when all 16 bytes are used).
/// Keeps the raw bytes so files round-trip exactly even if bytes after the terminator are not zero.
/// </summary>
public readonly struct Name16 : IEquatable<Name16>
{
    public const int Size = 16;
    private readonly byte[]? _raw;

    private Name16(byte[] raw, string text)
    {
        _raw = raw;
        Text = text;
    }

    public string Text { get; }
    public ReadOnlySpan<byte> Raw => _raw ?? new byte[Size];

    public static Name16 FromRaw(ReadOnlySpan<byte> raw)
    {
        if (raw.Length != Size)
            throw new ArgumentException("Имя должно занимать ровно 16 байт");
        int n = raw.IndexOf((byte)0);
        if (n < 0)
            n = Size;
        return new Name16(raw.ToArray(), Encoding.Latin1.GetString(raw[..n]));
    }

    /// <summary>Builds a zero-padded name. Throws when the text does not fit or is not Latin-1.</summary>
    public static Name16 From(string text)
    {
        if (!IsValid(text, out var problem))
            throw new ArgumentException(problem);
        var raw = new byte[Size];
        Encoding.Latin1.GetBytes(text, raw);
        return new Name16(raw, text);
    }

    public static bool IsValid(string text, out string problem)
    {
        problem = "";
        if (text.Length > Size)
            problem = $"Имя «{text}» длиннее 16 символов";
        else if (text.Any(c => c > 0xFF))
            problem = $"Имя «{text}» содержит символы вне Latin-1 (нужны латинские буквы и цифры)";
        else if (text.Contains('\0'))
            problem = "Имя содержит нулевой символ";
        return problem.Length == 0;
    }

    public bool Equals(Name16 other) => Raw.SequenceEqual(other.Raw);
    public override bool Equals(object? obj) => obj is Name16 n && Equals(n);
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Text);
    public override string ToString() => Text;
}
