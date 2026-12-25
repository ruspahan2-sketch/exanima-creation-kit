using System.Diagnostics;
using System.Numerics;
using Eck.Core.Playtest;

namespace Eck.Core.Tests;

/// <summary>The runtime module (<see cref="RuntimeModule"/>, <see cref="RuntimeLog"/>, ТЗ §14).</summary>
public class RuntimeModuleTests
{
    [Fact]
    public void The_log_is_read_line_by_line_as_the_module_writes_it()
    {
        using var t = new TempDir();
        var copy = t.Sub("copy");
        Assert.Equal("Модуль игры не отозвался (журнала eck_runtime.log нет).", RuntimeLog.Read(copy).Summary());
        Directory.CreateDirectory(Path.Combine(copy, "Userdata"));
        var path = RuntimeLog.PathOf(copy);
        var tail = new RuntimeLogTail(path);
        // as the module writes it (CRLF), the file held open by the game
        using (var game = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read | FileShare.Delete))
        {
            void Write(string s)
            {
                var b = System.Text.Encoding.ASCII.GetBytes(s);
                game.Write(b);
                game.Flush();
            }
            Write("889119.593 eck-runtime 2\r\n889119.593 on sites=4\r\n889119.796 player none\r\n");
            Assert.Equal(3, tail.ReadNew(out bool changed).Count);
            Assert.False(changed);
            Assert.Equal(2, tail.State.Version);
            Assert.True(tail.State.On);
            Assert.Equal(4, tail.State.SitesChecked);
            Assert.Null(tail.State.Position);
            Assert.Equal("Модуль игры включился (код игры сверен в 4 местах), персонажа в игре он не застал.", tail.State.Summary());
            // half a line: it waits for its end
            Write("889123.640 pos 8100.00 27.50 3920.00\r\n889123.843 pos 8101.01 17.");
            tail.ReadNew(out changed);
            Assert.True(changed);
            Assert.Equal(new Vector3(8100f, 27.5f, 3920f), tail.State.Position);
            Write("17 3919.79\r\n");
            tail.ReadNew(out changed);
            Assert.True(changed);
            Assert.Equal(new Vector3(8101.01f, 17.17f, 3919.79f), tail.State.Position);
            Assert.Equal(889123.843, tail.State.PositionTime, 3);
            Assert.True(tail.State.HasPlayer);
            // the same place again (the 5 s line): no change
            Write("889128.843 pos 8101.01 17.17 3919.79\r\n");
            tail.ReadNew(out changed);
            Assert.False(changed);
            Write("889130.000 player none\r\n");
            tail.ReadNew(out changed);
            Assert.True(changed);
            Assert.False(tail.State.HasPlayer);
            Assert.Equal("Модуль игры: код сверен в 4 местах, позиция персонажа прочитана 3 раза, последняя — (8101, 17, 3920) см.",
                tail.State.Summary());
        }
        // a new start of the game writes a new (shorter) log: read from its start
        File.WriteAllText(path, "5.000 eck-runtime 2\r\n5.000 off site=Pos rva=90C7A reason=bytes-differ\r\n5.000 off other-build\r\n");
        tail.ReadNew();
        Assert.False(tail.State.On);
        Assert.Equal(["Pos"], tail.State.OffSites);
        Assert.Equal("Модуль игры выключился сам: код игры не совпал с версией 0.9.5.2g (места: Pos) — в игре он ничего не делал.", tail.State.Summary());
        // the whole file at once gives the same
        Assert.False(RuntimeLog.Read(copy).On);
        RuntimeLog.Clear(copy);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Only_the_kits_64_bit_module_is_taken()
    {
        var kit = RuntimeModule.KitFile();
        Assert.NotNull(kit);
        Assert.Null(RuntimeModule.Check(kit!));
        using var t = new TempDir();
        var text = Path.Combine(t.Path, "eck_runtime.dll");
        File.WriteAllText(text, "not a module");
        Assert.Equal("не библиотека Windows", RuntimeModule.Check(text));
        // a 64-bit DLL of Windows without the module's export
        var other = Path.Combine(Environment.SystemDirectory, "winmm.dll");
        Assert.Contains("не модуль комплекта", RuntimeModule.Check(other));
        // an exe is not a DLL
        Assert.Equal("не DLL", RuntimeModule.Check(Path.Combine(Environment.SystemDirectory, "ping.exe")));
        Assert.Throws<InvalidDataException>(() => RuntimeModule.PutInto(t.Sub("copy"), text));
    }

    /// <summary>
    /// The whole way of the module outside the game: the kit's copy beside an exe with the kit's marker (a copy of
    /// Windows' ping.exe), the started program loads it, the module finds other code at its four places and turns off,
    /// telling why. The real game is checked by <c>eck playtest … --run --runtime --for 40</c> (TEST_RESULTS.md).
    /// </summary>
    [Fact]
    public void In_another_program_the_module_loads_and_turns_itself_off()
    {
        using var t = new TempDir();
        var copy = t.Sub("copy");
        Directory.CreateDirectory(copy);
        File.WriteAllText(Path.Combine(copy, PlaytestBuilder.MarkerFile), "test\n");
        var exe = Path.Combine(copy, "ping.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), exe);
        var dll = RuntimeModule.PutInto(copy);
        Assert.True(File.Exists(dll));
        using var p = Process.Start(new ProcessStartInfo(exe, "-n 8 127.0.0.1")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, WorkingDirectory = copy,
        })!;
        try
        {
            Assert.Null(RuntimeModule.Load(p, dll));
            Assert.True(RuntimeModule.Loaded(p));
            RuntimeLogState state = new();
            for (int i = 0; i < 40 && state.On == null; i++)
            {
                Thread.Sleep(100);
                state = RuntimeLog.Read(copy);
            }
            Assert.Equal(RuntimeModule.Version, state.Version);
            Assert.False(state.On);
            Assert.Equal(4, state.OffSites.Count);
            Assert.Null(state.Position);
        }
        finally
        {
            // only the program this test started
            if (!p.HasExited)
                p.Kill();
            p.WaitForExit(5000);
        }
    }
}
