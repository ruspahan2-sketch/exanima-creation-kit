using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Editor.App;
using Eck.Editor.Render;
using Eck.Editor.Scene;
using Eck.Editor.Sound;
using Eck.Editor.View;

namespace Eck.Editor.Ui;

/// <summary>
/// The scene sounds as in the game (user's points 43 and 44): torches and braziers burn; while the «Физика» mode works, what falls or is struck clangs and knocks
/// by its material, speed and weight (<see cref="GameSounds"/>, <see cref="StrikeSounds"/>). Work on the scene is silent: nothing is heard of a thing put, moved,
/// given to somebody. Everything comes from its place, the listener stands where the camera looks (<see cref="SoundDevice"/>). Silent while the editor is not in
/// front or the game runs. «Вид → Звуки сцены» turns them off.
/// </summary>
public sealed partial class MainWindow
{
    private const int MostFires = 6;
    private int _soundTurn = Environment.TickCount & 0xFF;
    private SoundDevice? _sound;
    private DateTime _soundAgain;
    private bool _soundTold;
    private DispatcherTimer? _soundTimer;
    /// <summary>How much of the loudness there is now: the sound comes and goes softly.</summary>
    private float _soundLevel;
    private readonly Dictionary<RenderLight, (List<SoundDevice.Voice> Voices, List<float> Gains, float Level)> _fires = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> _soundsAsked = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<object, (double Until, float Speed)> _struck = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, IReadOnlyList<string>> _strikes = new(ReferenceEqualityComparer.Instance);

    /// <summary>How many single sounds there have been: blows of the «Физика» mode, those of the self-test itself (the self-test).</summary>
    public int SoundsPlayed { get; private set; }
    /// <summary>The last blow heard in the «Физика» mode: the sound, how loud, how high (the self-test).</summary>
    public (AssetPath Sound, float Gain, float Pitch)? LastBlow { get; private set; }
    /// <summary>The sound of the scene; null — it has not begun or there is none (the self-test listens to it in memory).</summary>
    public SoundDevice? SceneSound => _sound;
    /// <summary>How many fires are heard now.</summary>
    public int FiresHeard => _fires.Count;

    // ---------------------------------------------------------------- the device

    private void StartSounds()
    {
        if (_soundTimer != null)
            return;
        _soundTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Background, (_, _) => SoundTick());
        _soundTimer.Start();
        Closed += (_, _) =>
        {
            _soundTimer?.Stop();
            _sound?.Dispose();
            _sound = null;
        };
    }

    private SoundDevice? Device()
    {
        if (_sound != null || !_settings.EditorSounds || _game is not { } game || DateTime.UtcNow < _soundAgain)
            return _sound;
        // not at every tick: without a device there may be none for hours
        _soundAgain = DateTime.UtcNow.AddSeconds(5);
        _sound = SoundDevice.Open(game.Install.Directory, Path.Combine(AppPaths.DataDir, "cache", "OpenAL64.dll"), quiet: Program.SelfTestDir != null, out var problem);
        if (_sound == null)
        {
            if (!_soundTold)
                Log.Warn("sound", $"Звуки сцены играть нечем: {problem}. Одиночные звуки — через Windows.");
            _soundTold = true;
            return null;
        }
        _fires.Clear();
        _soundLevel = 0;
        Log.Info("sound", "Звуки сцены: OpenAL из папки игры");
        return _sound;
    }

    /// <summary>Somebody listens: the editor is in front, and no game started from it is running.</summary>
    private bool SoundWanted() => _settings.EditorSounds && _level != null && (Program.SelfTestDir != null ||
        _gameProcess is not { HasExited: false } && Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime app && app.Windows.Any(w => w.IsActive));

    /// <summary>
    /// The view draws flames and water with every picture of the screen while the editor is in front. Behind another program four pictures a second are enough, and while a game started from here runs one is:
    /// on the island the editor in the background took two thirds of the card from the game (SEEN, 0.9.75).
    /// </summary>
    private int ViewRests()
    {
        if (Program.SelfTestDir != null || Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime app || app.Windows.Any(w => w.IsActive))
            return 0;
        return _gameProcess is { HasExited: false } ? 1000 : 250;
    }

    private void SoundTick()
    {
        bool wanted = SoundWanted();
        if (!wanted && _soundLevel <= 0 || Device() is not { } device)
            return;
        if (!device.Connected)
        {
            // the headphones were pulled out, another device was chosen: again with what there is now
            device.Dispose();
            _sound = null;
            _soundAgain = default;
            return;
        }
        _soundLevel = Math.Clamp(_soundLevel + (wanted ? 0.12f : -0.25f), 0, 1);
        device.Volume = _soundLevel * Math.Clamp(_settings.EditorVolume, 0, 100) / 100f;
        if (_soundLevel <= 0)
        {
            device.StopAll();
            _fires.Clear();
            return;
        }
        Burn(device, wanted);
    }

    // ---------------------------------------------------------------- where the listener is

    /// <summary>
    /// A place of the level as the listener has it: right, up, behind. He stands where the camera looks, a little back towards it — with a far camera the scene
    /// is not silent, near a torch the torch is near.
    /// </summary>
    private Vector3 Heard(Vector3 at)
    {
        var c = _view.Camera;
        var pivot = c.Pivot;
        var ear = pivot + Vector3.Normalize(c.Position - pivot is var back && back.LengthSquared() > 1 ? back : Vector3.UnitY) * Math.Min(c.Distance * 0.3f, 500);
        var right = c.Right;
        var ahead = Vector3.Cross(Vector3.UnitY, right);
        // the way the camera looks along the floor (whichever hand the level's axes are)
        if (Vector3.Dot(ahead, new Vector3(c.Forward.X, 0, c.Forward.Z)) < 0)
            ahead = -ahead;
        var d = at - ear;
        return new Vector3(Vector3.Dot(d, right), d.Y, -Vector3.Dot(d, ahead));
    }

    // ---------------------------------------------------------------- fires

    private void Burn(SoundDevice device, bool wanted)
    {
        var near = !wanted ? [] : _world.Lights.Where(l => l is { Flame: true, FlameAt: not null } && (l.Tag is not RenderItem i || i.Visible && _world.LayerVisible(i.Layer)))
            .Select(l => (Light: l, At: Heard(l.FlameAt!.Value))).Where(x => x.At.Length() < SoundDevice.Far).OrderBy(x => x.At.LengthSquared()).Take(MostFires).ToList();
        foreach (var (light, at) in near)
        {
            if (!_fires.TryGetValue(light, out var fire))
            {
                var sounds = GameSounds.Fire(light.FlameSize);
                if (sounds.Any(s => !Ready(device, s.Entry)))
                    continue;
                var voices = new List<SoundDevice.Voice>();
                foreach (var s in sounds)
                    // each from a place of its own in the sound: two torches do not crackle together
                    voices.Add(device.Play(s.Entry, at, 0, 0.94f + 0.12f * Random.Shared.NextSingle(), loop: true, from: Random.Shared.NextSingle() * device.Seconds(s.Entry)));
                fire = (voices, sounds.Select(s => s.Gain).ToList(), 0);
            }
            float level = Math.Min(1, fire.Level + 0.1f);
            for (int k = 0; k < fire.Voices.Count; k++)
                device.Move(fire.Voices[k], at, fire.Gains[k] * level);
            _fires[light] = (fire.Voices, fire.Gains, level);
        }
        foreach (var (light, fire) in _fires.Where(f => near.All(n => !ReferenceEquals(n.Light, f.Key))).ToList())
        {
            float level = fire.Level - 0.15f;
            if (level > 0 && light.FlameAt is { } at)
            {
                for (int k = 0; k < fire.Voices.Count; k++)
                    device.Move(fire.Voices[k], Heard(at), fire.Gains[k] * level);
                _fires[light] = (fire.Voices, fire.Gains, level);
                continue;
            }
            fire.Voices.ForEach(device.Stop);
            _fires.Remove(light);
        }
    }

    /// <summary>A long sound is read beside the window's own work; false — it is not there yet.</summary>
    private bool Ready(SoundDevice device, string entry)
    {
        if (device.Has(entry))
            return true;
        if (_game is not { } game || !_soundsAsked.Add(entry))
            return false;
        _ = Task.Run(() => game.Read(new AssetPath(GameSounds.Package, entry))).ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            if (t.IsCompletedSuccessfully && ReferenceEquals(_sound, device) && device.Take(entry, t.Result))
                _soundsAsked.Remove(entry);
            else if (t.Exception?.GetBaseException() is { } bad)
                Log.Warn("sound", $"Звук {entry} не прочитан: {bad.Message}");
            else if (!ReferenceEquals(_sound, device))
                _soundsAsked.Remove(entry);
        }));
        return false;
    }

    // ---------------------------------------------------------------- one sound

    /// <summary>One of the game's sounds from its place; null — a sound without one.</summary>
    private void PlaySound(GameData game, AssetPath sound, Vector3? at, float gain, float pitch)
    {
        SoundsPlayed++;
        try
        {
            if (Device() is { } device)
            {
                if (!device.Has(sound.Entry) && !device.Take(sound.Entry, game.Read(sound)))
                    return;
                // the ones recorded softly (metal) are not lost beside the loud (wood)
                float even = Math.Clamp(0.8f / Math.Max(device.Peak(sound.Entry), 0.05f), 1, 2.2f);
                if (_soundLevel < 0.6f)
                {
                    _soundLevel = 0.6f;
                    device.Volume = _soundLevel * Math.Clamp(_settings.EditorVolume, 0, 100) / 100f;
                }
                device.Play(sound.Entry, at is { } from ? Heard(from) : default, gain * even, pitch);
            }
            else if (Program.SelfTestDir == null)
                WavePlayer.Play(WavePlayer.Quieter(game.Read(sound), Math.Clamp(gain, 0, 1) * _settings.EditorVolume / 100f));
        }
        catch (Exception ex) when (ex is IOException or Eck.Core.IO.EckFormatException or InvalidDataException or KeyNotFoundException)
        {
            Log.Warn("sound", $"Звук {sound} не прочитан: {ex.Message}");
        }
    }

    // ---------------------------------------------------------------- blows

    /// <summary>What has struck in the «Физика» mode since the last frame.</summary>
    private void SoundOfBlows(LivePhysics live)
    {
        var blows = live.TakeBlows();
        if (blows.Count == 0 || !_settings.EditorSounds || _game is not { } game)
            return;
        double now = Environment.TickCount64 * 0.001;
        foreach (var b in blows.OrderByDescending(b => b.Speed).Take(6))
        {
            if (b.Speed < GameSounds.Softest || _struck.TryGetValue(b.Thing.Record, out var last) && now < last.Until && b.Speed < last.Speed * 2)
                continue;
            if (!_strikes.TryGetValue(b.Thing.Record, out var sets))
                _strikes[b.Thing.Record] = sets = b.Thing.Stands ? ["bdycol"] : StrikeOf(game, b.Thing.Record);
            if (StrikeSounds.Pick(game, sets, _soundTurn++) is not { } sound)
                continue;
            var (gain, pitch) = GameSounds.Blow(b.Speed, b.Thing.Mass);
            _struck[b.Thing.Record] = (now + GameSounds.Rest(b.Speed) + 0.1 * Random.Shared.NextDouble(), b.Speed);
            LastBlow = (sound, gain, pitch);
            PlaySound(game, sound, b.At, gain, pitch);
        }
    }

    /// <summary>What an edit has made another thing of strikes with another sound. The edits themselves are silent (user's point 44).</summary>
    private void ForgetStrikes(IReadOnlyList<LevelChange> changes)
    {
        foreach (var c in changes.Where(c => c.Kind is LevelChangeKind.Template or LevelChangeKind.Removed or LevelChangeKind.Parts))
            _strikes.Remove(c.Record);
    }

    private IReadOnlyList<string> StrikeOf(GameData game, object record) =>
        _globals is not { } globals ? [] : StrikeSounds.Strike(game, globals, _doc?.LevelTemplates, record, ModelFile(game, record, record is RfcObjectInstance i ? _wrappers.GetValueOrDefault(i) : null));

    private static RfcFile? ModelFile(GameData game, object record, LevelObject? thing)
    {
        AssetPath? path = record is RfcPlacement p ? new AssetPath("Objlib.rpk", p.Name.Text) : thing is { HasModel: true } ? game.ItemModelPath(thing.Model!) : null;
        if (path is { } library && game.FindEntry(library) == null)
            path = library with { Package = GameData.OwnModels };
        return path is { } at ? FileOf(game, at) : null;
    }

    private static RfcFile? FileOf(GameData game, AssetPath at)
    {
        if (game.FindEntry(at) == null)
            return null;
        try
        {
            return game.ReadModel(at);
        }
        catch (Exception ex) when (ex is IOException or Eck.Core.IO.EckFormatException or KeyNotFoundException)
        {
            return null;
        }
    }

    // ---------------------------------------------------------------- the menu

    /// <summary>«Вид → Звуки сцены».</summary>
    public void SetSounds(bool on)
    {
        _settings.EditorSounds = on;
        SaveSettings();
        if (on)
            return;
        _sound?.StopAll();
        _fires.Clear();
        _soundLevel = 0;
    }

    /// <summary>One of the game's sounds from a place of the scene (the self-test: left is left).</summary>
    public void SoundFrom(AssetPath sound, Vector3 at)
    {
        if (_game is { } game)
            PlaySound(game, sound, at, 1, 1);
    }

    private MenuItem[] SoundMenuItems()
    {
        var on = Ui.Check("Звуки сцены: факелы, удары в «Физике»", _settings.EditorSounds, SetSounds);
        var levels = new List<MenuItem>();
        foreach (int percent in new[] { 100, 70, 40, 20 })
        {
            int p = percent;
            levels.Add(Ui.Check($"{p} %", _settings.EditorVolume == p, _ =>
            {
                _settings.EditorVolume = p;
                SaveSettings();
                foreach (var (item, k) in levels.Select((m, i) => (m, i)))
                    item.IsChecked = k == levels.FindIndex(l => Equals(l.Tag, p));
            }));
            levels[^1].Tag = p;
        }
        return [on, Ui.Menu("Громкость звуков сцены", levels.ToArray())];
    }
}
