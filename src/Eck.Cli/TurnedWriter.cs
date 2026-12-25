using System.Text;
using Eck.Core.Language;

namespace Eck.Cli;

/// <summary>What the program writes, in English: a line is turned when it is whole (<see cref="Tongue"/>).</summary>
internal sealed class TurnedWriter(TextWriter to) : TextWriter
{
    private readonly StringBuilder _line = new();

    public override Encoding Encoding => to.Encoding;

    public override void Write(char value)
    {
        if (value != '\n')
        {
            _line.Append(value);
            return;
        }
        var line = _line.ToString().TrimEnd('\r');
        _line.Clear();
        to.WriteLine(Tongue.T(line));
    }

    public override void Write(string? value)
    {
        foreach (char c in value ?? "")
            Write(c);
    }

    public override void Flush()
    {
        if (_line.Length > 0)
        {
            to.Write(Tongue.T(_line.ToString()));
            _line.Clear();
        }
        to.Flush();
    }
}
