using System.Collections.Concurrent;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfi;
using Eck.Core.IO;
using Eck.Core.Projects;

namespace Eck.Editor.Ui;

/// <summary>
/// The project's own pictures in place of game textures (spec §5.2, §12.1): the resource preview replaces and puts
/// back; the 3D view draws the replaced textures as the game will get them (<see cref="TextureEdits"/>).
/// </summary>
public partial class MainWindow
{
    /// <summary>Replaced textures of the open project by path («Textures.rpk/bldgr02d»); swapped whole, read on workers.</summary>
    private volatile Dictionary<string, TextureEdit> _textureEdits = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The replaced textures as the game gets them (encoded once per picture, see <see cref="TextureEdits.Build"/>).</summary>
    private readonly ConcurrentDictionary<string, Lazy<RfiTexture?>> _ownTextures = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The project whose own models are shown.</summary>
    private EckProject? _ownOf;

    private void InitTextures()
    {
        _library.TextureOverride = OwnTexture;
        _preview.ProjectOf = () => _project;
        _preview.EnsureProject = EnsureProject;
        _preview.TextureChanged += _ => LoadTextureEdits();
    }

    /// <summary>The project's version of a game texture, null — the game's own.</summary>
    private RfiTexture? OwnTexture(AssetPath path)
    {
        var key = path.ToString();
        if (!_textureEdits.TryGetValue(key, out var edit) || _project is not { } project || _game is not { } game)
            return null;
        return _ownTextures.GetOrAdd(key, _ => new Lazy<RfiTexture?>(() =>
        {
            try
            {
                return RfiTexture.Parse(TextureEdits.Build(game, project, edit));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or EckFormatException)
            {
                Log.Warn("textures", $"Своя картинка для {path} не взята: {ex.Message}");
                return null;
            }
        })).Value;
    }

    /// <summary>
    /// Reads the open project's replaced textures again (a project was opened, a texture replaced or put back): the
    /// textures that changed are redrawn in the 3D view.
    /// </summary>
    private void LoadTextureEdits()
    {
        // every place that takes up a project comes here: its own models are read too (0.9.48)
        if (!ReferenceEquals(_ownOf, _project))
        {
            _ownOf = _project;
            LoadOwnModels();
            // and its own items (0.9.49)
            FollowOwnItems();
        }
        var old = _textureEdits;
        var now = new Dictionary<string, TextureEdit>(StringComparer.OrdinalIgnoreCase);
        if (_project is { } project)
        {
            try
            {
                foreach (var e in TextureEdits.Load(project).Textures)
                    now[e.Path.ToString()] = e;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
            {
                Log.Warn("textures", $"{TextureEdits.File} не читается: {ex.Message}");
            }
        }
        _textureEdits = now;
        _ownTextures.Clear();
        foreach (var key in old.Keys.Union(now.Keys, StringComparer.OrdinalIgnoreCase))
        {
            if (!AssetPath.TryParse(key, out var path))
                continue;
            // encoding a large picture takes a moment: not on the window's thread
            Task.Run(() => _library.Reload(path)).ContinueWith(t =>
            {
                if (t.Status == TaskStatus.RanToCompletion && t.Result is { } texture)
                    _view.RunOnGl(_ => _view.Renderer?.ForgetTexture(texture));
            });
        }
        if (now.Count > 0 || old.Count > 0)
            Log.Info("textures", $"Своих текстур в проекте: {now.Count}");
    }

    /// <summary>The project's replaced textures shown now (the self-test reads them).</summary>
    public int OwnTextureCount => _textureEdits.Count;
}
