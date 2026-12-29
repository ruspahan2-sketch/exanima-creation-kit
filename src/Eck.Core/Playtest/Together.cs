using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Eck.Core.Formats.Rdb;
using Eck.Core.Levels;

namespace Eck.Core.Playtest;

/// <summary>A game together over the kit's own network (spec §16, 0.9.66): who this copy is in it.</summary>
/// <param name="Host">It begins the game, its creatures are everybody's; else a guest.</param>
/// <param name="Address">A guest: where the host is. The host: the address of this computer it listens at, empty — all of them.</param>
/// <param name="Name">Over the head of the character in the games of the others.</param>
public sealed record TogetherOptions(bool Host, string Address, int Port = TogetherFile.DefaultPort, string Name = TogetherFile.DefaultName, int Most = TogetherFile.MostPlayers);

/// <summary>An address of this computer a friend can come to, and whose it is (the network card's name).</summary>
public sealed record TogetherAddress(string Address, string Card, bool Near);

/// <summary>The file beside the exe of a copy that the module of the game reads (<c>src/Eck.Runtime/eck_net.c</c>), and what goes with it.</summary>
public static class TogetherFile
{
    public const string FileName = "eck_net.txt";
    public const string DefaultName = "Игрок";
    public const int DefaultPort = 27960, MostPlayers = 4, NameMax = 24;

    /// <summary>Two games on one computer speak at this address only: nothing goes out, and Windows asks nothing.</summary>
    public const string ThisComputer = "127.0.0.1";

    /// <summary>
    /// The game looks for a window of its own kind when it starts and, when there is one, gives way to it (FUN_1000021c0). In a copy that plays together it does not: xor eax, eax; ret.
    /// </summary>
    public static ExePatch AnotherGame { get; } = new("T1", 0x15c0, "a second game beside this one (FUN_1000021c0)", [0x53, 0x48, 0x8d], [0x31, 0xc0, 0xc3]);

    /// <summary>What is wrong with a name, null — nothing.</summary>
    public static string? NameProblem(string name) => GameText.Problem(name, NameMax, lines: false);

    /// <summary>«192.168.1.5», «192.168.1.5:28000», «friend.example.org»; null — it is no address.</summary>
    public static (string Host, int Port)? Parse(string text)
    {
        text = text.Trim();
        int port = DefaultPort, colon = text.LastIndexOf(':');
        if (colon >= 0)
        {
            if (!int.TryParse(text.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out port) || port is < 1 or > 65535)
                return null;
            text = text[..colon];
        }
        bool good = text.Length is > 0 and <= 100 && text.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-') && text[0] is not ('.' or '-') && text[^1] is not ('.' or '-');
        // «300.1.2.3» is a mistake of a hand, not a name
        if (good && text.All(c => char.IsAsciiDigit(c) || c == '.'))
            good = text.Count(c => c == '.') == 3 && IPAddress.TryParse(text, out _);
        return good ? (text, port) : null;
    }

    /// <summary>
    /// What both must have the same: the levels and everything else the project changes in the game's packages, as one number. What is each one's own — the character, the words — is
    /// not in it.
    /// </summary>
    public static uint Content(IEnumerable<BuiltLevel> levels, string abilities = "")
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var l in levels.OrderBy(l => l.Target.ToString(), StringComparer.OrdinalIgnoreCase))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(l.Target.ToString().ToLowerInvariant() + "\n"));
            hash.AppendData(SHA256.HashData(l.Data));
        }
        hash.AppendData(Encoding.UTF8.GetBytes(abilities));
        return BitConverter.ToUInt32(hash.GetHashAndReset(), 0);
    }

    public static byte[] Write(TogetherOptions o, uint content)
    {
        if (NameProblem(o.Name) is { } bad)
            throw new ArgumentException($"Имя: {bad}");
        if (o.Port is < 1 or > 65535 || o.Most is < 2 or > MostPlayers)
            throw new ArgumentException("Порт — от 1 до 65535, игроков — от 2 до 4");
        if ((!o.Host || o.Address.Length > 0) && Parse(o.Address) == null)
            throw new ArgumentException($"«{o.Address}» — не адрес");
        var t = new StringBuilder("eck-net 1\n");
        t.Append(CultureInfo.InvariantCulture, $"name {o.Name}\ncontent {content:x8}\n");
        t.Append(o.Host ? $"host {(o.Address.Length > 0 ? o.Address : "-")} {o.Port} {o.Most}\n" : $"join {o.Address} {o.Port}\n");
        // on one computer nothing is late; a network needs a little more in hand
        t.Append(o.Address == ThisComputer ? "shots 2 50\n" : "shots 3 90\n");
        return Encoded(t);
    }

    /// <summary>
    /// The same file where nobody plays together yet: the first menu of the game has «СЕТЕВАЯ ИГРА», and a game is opened or joined there (0.9.78). <paramref name="content"/> — what is played, when no list of mods says so (the
    /// kit's test copy). <paramref name="only"/> — for two games on one computer: this address and no other. <paramref name="byMod"/> — a player's copy: it is there while the mod
    /// <see cref="Mods.KitMods.Network"/> is switched on.
    /// </summary>
    public static byte[] Offer(uint content = 0, int port = DefaultPort, int most = MostPlayers, string? only = null, bool byMod = false)
    {
        var t = new StringBuilder("eck-net 1\n");
        t.Append(CultureInfo.InvariantCulture, $"content {content:x8}\nmenu {port} {most}\n");
        t.Append(only == ThisComputer ? "shots 2 50\n" : "shots 3 90\n");
        if (only != null)
            t.Append("only ").Append(only).Append('\n');
        if (byMod)
            t.Append("mod 1\n");
        return Encoded(t);
    }

    /// <summary>With the words the game says while it is played together.</summary>
    private static byte[] Encoded(StringBuilder t)
    {
        t.Append("say came % теперь с вами\nsay gone % вышел из игры\nsay lost Связь с хозяином потеряна. Играйте дальше: игра его ищет\nsay content У хозяина другой уровень или мод\n")
            .Append("say version У хозяина другая версия комплекта\nsay fell Вы без чувств. Друг поднимет вас, если немного постоит рядом\nsay away % идёт на другой уровень — вы вместе с ним\n")
            .Append("say alone Вы без чувств. Скоро придёте в себя\nsay down % без чувств. Постойте рядом, чтобы поднять\nsay helps % помогает вам встать\nsay lies без чувств: постойте рядом\n")
            .Append("say rises встанет через % с\nsay chasm Вы сорвались в пропасть. Хозяин игры отдал за вас часть здоровья\nsay price % срывается в пропасть: это стоит вам здоровья\nsay wait Ждём друзей: %\nen say wait Waiting for your friends: %\n")
            .Append("en say alone You are out cold. You will come round soon\nen say down % is out cold. Stand next to them to raise them\nen say helps % is helping you up\n")
            .Append("en say lies out cold: stand next to them\nen say rises up in % s\nen say chasm You fell into the depths. The host gave some health to bring you back\n")
            .Append("en say price % fell into the depths: it costs you some health\n")
            .Append("say nobody В игре по сети в чужое тело не вселиться: его ведёт хозяин\nen say nobody In a game together you cannot take over a body: the host leads it\n")
            .Append("say silent не отвечает % с\nen say silent not responding for % s\nsay quiet % не отвечает. Подождите немного: связь может вернуться\nen say quiet % is not responding. Wait a little: the connection may come back\n")
            .Append("say carried Големы вынесли вас за границу запретной части\nen say carried The golems have carried you out of the forbidden part\n")
            .Append("say given % кладёт вещь вам в сумку\nsay taken % берёт у вас вещь\nen say given % puts something into your bag\nen say taken % takes something from you\n")
            .Append("say first % берёт эту вещь раньше вас\nen say first % got to this thing first\n")
            .Append("say salve % лечит вас мазью\nen say salve % treats your wounds with salve\nsay elixir % даёт вам выпить эликсир\nen say elixir % gives you an elixir to drink\n")
            .Append("en say came % has joined you\nen say gone % has left the game\nen say lost The host is gone. Play on: the game keeps looking for them\nen say content The host has a different level or mod\n")
            .Append("en say version The host has a different version of the kit\nen say fell You are out cold. A friend can raise you by standing next to you for a moment\nen say away % is going to another level, and so are you\n");
        return GameText.Encode(t.ToString()) ?? throw new InvalidOperationException("eck_net.txt: знаков нет в шрифте игры");
    }

    /// <summary>
    /// The files of the kit's own for a copy, with this one among them. <paramref name="menu"/> — the game begins at its first menu, and «СЕТЕВАЯ ИГРА» and «МОДЫ» are there as in a player's copy (0.9.78): the project that is
    /// tried out, by its number and its name, null — the game as it is.
    /// </summary>
    public static IReadOnlyDictionary<string, byte[]>? With(IReadOnlyDictionary<string, byte[]>? files, TogetherOptions? options, uint content, bool menu = false, (string Id, string Name)? project = null)
    {
        if (options == null && !menu)
            return files;
        var all = new Dictionary<string, byte[]>(files ?? new Dictionary<string, byte[]>()) { [FileName] = options != null ? Write(options, content) : Offer(content) };
        if (options == null)
            all[Mods.ModShelf.TestFile] = Mods.ModShelf.OfProject(project?.Id, project?.Name, content);
        return all;
    }

    /// <summary>The addresses of this computer, those of a home network and of a private one between friends (Radmin VPN, Hamachi, ZeroTier) first.</summary>
    public static List<TogetherAddress> Addresses()
    {
        var list = new List<TogetherAddress>();
        try
        {
            foreach (var card in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (card.OperationalStatus != OperationalStatus.Up || card.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    continue;
                foreach (var a in card.GetIPProperties().UnicastAddresses)
                    if (a.Address.AddressFamily == AddressFamily.InterNetwork && a.Address.GetAddressBytes() is var b && !(b[0] == 169 && b[1] == 254))
                        list.Add(new TogetherAddress(a.Address.ToString(), card.Name, b[0] is 10 or 25 or 26 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] is >= 16 and < 32));
            }
        }
        catch (NetworkInformationException)
        {
            // no cards to be asked: the window says that there is no address
        }
        return list.OrderByDescending(a => a.Near).ToList();
    }
}
