using System.Buffers.Binary;
using Eck.Core.Assets;
using Eck.Core.Projects;

namespace Eck.Editor.App;

/// <summary>Own sounds in place of the game's (0.9.42): the resource preview, the project, the test copy's list.</summary>
public sealed partial class SelfTest
{
    private async Task SoundChecks()
    {
        var preview = _window.Preview;
        var game = _window.Game;
        if (game == null)
            return;
        var project = EckProject.Create(Path.Combine(_dir, $"sound_project_{DateTime.Now:HHmmss}"), "Самопроверка звуков", game.Install);
        _window.UseProject(project);
        // a stereo sound of a sound editor: 24 bits, 22.05 kHz (no rate of the game's), a rising tone, 0.6 s
        const int rate = 22050, frames = rate * 6 / 10;
        var data = new byte[frames * 6];
        for (int k = 0; k < frames; k++)
        {
            int v = (int)(0.4 * 8388607 * Math.Sin(2 * Math.PI * (300 + 400.0 * k / frames) * k / rate));
            for (int c = 0; c < 2; c++)
            {
                data[k * 6 + c * 3] = (byte)v;
                data[k * 6 + c * 3 + 1] = (byte)(v >> 8);
                data[k * 6 + c * 3 + 2] = (byte)(v >> 16);
            }
        }
        var wav = new byte[44 + data.Length];
        "RIFF"u8.CopyTo(wav);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4), 36 + data.Length);
        "WAVEfmt "u8.CopyTo(wav.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22), 2);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24), rate);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28), rate * 6);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32), 6);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34), 24);
        "data"u8.CopyTo(wav.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40), data.Length);
        data.CopyTo(wav, 44);
        var file = Path.Combine(_dir, "own_beep.wav");
        File.WriteAllBytes(file, wav);

        // the game's «beep» (mono, 44.1 kHz) takes it
        var asset = await Preview("Sound.rpk", "Звуки", "beep", a => a.Name == "beep");
        bool offered = preview.ReplaceSoundButton.IsVisible && preview.ReplaceSoundButton.IsEnabled && !preview.RestoreSoundButton.IsVisible;
        var error = preview.ReplaceSound(file);
        await Until(() => preview.Ready && preview.OwnSound != null, 30);
        var edits = SoundEdits.Load(project);
        var built = SoundEdits.BuildSounds(game, project);
        var made = built.Count == 1 ? WavAudio.Read(built[0].Data) : null;
        Check("«Заменить своим звуком…»: WAV 24 бит стерео 22 кГц в проекте; «Слушать» и игра получают моно 44,1 кГц PCM 16 бит, как «beep» игры; " +
              "он в списке для тестовой копии и мода",
            asset != null && offered && error == null && edits.Sounds.Count == 1 && File.Exists(project.ScenePath(edits.Sounds[0].File)) &&
            preview.OwnSound?.Contains("стерео, 22,1 кГц, PCM 24 бит → моно, 44,1 кГц, PCM 16 бит; 0,6 с") == true &&
            preview.Sound is { Channels: 1, SampleRate: 44100 } && preview.RestoreSoundButton.IsVisible &&
            made is { Channels: 1, Rate: 44100 } && Math.Abs(made.Seconds - 0.6) < 0.01 && built[0].Target.Equals(asset.Path),
            $"{asset?.Path}: кнопка {(offered ? "есть" : "нет")}, ошибка {error ?? "нет"}; {preview.OwnSound}; «Слушать»: {preview.Sound?.Describe()}; " +
            $"для копии: {(built.Count == 1 ? built[0].Title : $"{built.Count} звуков")}; " + string.Join(" | ", preview.InfoLines.Take(3)));

        // put back: the file into backups, the game's sound plays again
        bool restored = preview.RestoreSound();
        await Until(() => preview.Ready && preview.OwnSound == null, 30);
        Check("«Вернуть звук игры»: свой звук ушёл в backups, «Слушать» — снова звук игры",
            restored && SoundEdits.Load(project).Sounds.Count == 0 && Directory.GetFiles(project.BackupDirectory, "beep.*").Length == 1 &&
            !File.Exists(project.ScenePath(SoundEdits.File)) && preview.Sound is { Channels: 1, SampleRate: 44100 } && !preview.RestoreSoundButton.IsVisible &&
            SoundEdits.BuildSounds(game, project).Count == 0,
            $"возвращён {restored}; правок {SoundEdits.Load(project).Sounds.Count}; в backups {Directory.GetFiles(project.BackupDirectory, "beep.*").Length}; " +
            $"«Слушать»: {preview.Sound?.Describe()}");
        _window.UseProject(null);
    }
}
