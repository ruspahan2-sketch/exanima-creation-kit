using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Export;
using Eck.Core.Formats.Rfi;
using Eck.Core.IO;
using Eck.Editor.App;
using Eck.Editor.Render;
using Eck.Editor.Scene;

namespace Eck.Editor.View;

/// <summary>
/// Small pictures of the game's resources for the resource browser. Textures come from a small stored mip level
/// (decoded on a worker thread); models are drawn by a renderer of their own inside the main 3D view's OpenGL
/// context, between that view's frames (<see cref="SceneViewport.RunOnGl"/>), with small textures. Pictures are kept
/// in memory (the last several hundred) and on disk (userdata/cache/thumbs/&lt;game build&gt;-v&lt;n&gt;/), so the
/// browser shows them at once the next time. Requests go in the order asked; a row scrolled away takes its request
/// back, so the queue holds what is on screen.
/// </summary>
public sealed class Thumbnails
{
    public const int Size = 128;
    /// <summary>Bump when the pictures change (lights, camera, decoding): old files on disk are not used then.</summary>
    private const int Version = 5; // 5: pale things are lit less, textures four times finer (0.9.54); 4: dark things are lit more (0.9.51); 3: garments in their dyes (0.9.50); 2: the game look (sRGB target, tone curve, relief) of 2026-12-21
    private const int MemoryLimit = 900;
    private const int Parallel = 3;
    private static readonly TimeSpan ModelTimeout = TimeSpan.FromSeconds(30);

    private sealed class Job(AssetInfo asset, string key)
    {
        public AssetInfo Asset { get; } = asset;
        public string Key { get; } = key;
        public List<Action<AssetInfo, Bitmap?>> Waiters { get; } = new();
    }

    private readonly SceneViewport _host;
    private readonly Dictionary<string, Bitmap> _memory = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<string> _memoryOrder = new();
    private readonly HashSet<string> _failed = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Job> _jobs = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Job> _queue = new();
    /// <summary>The textures of what is drawn small: one picture covers a whole body, so it has to be finer than the tile.</summary>
    private const int TextureSize = 4 * Size;
    private ModelLibrary _library = new() { MaxTextureSize = TextureSize };
    private GameData? _game;
    private string? _diskDir;
    private int _running, _generation;
    // only touched on the GL thread (the work given to the host view and its release event)
    private Renderer? _renderer;

    public Thumbnails(SceneViewport host)
    {
        _host = host;
        _host.GlReleasing += current =>
        {
            if (current)
                _renderer?.Dispose();
            _renderer = null;
        };
    }

    /// <summary>Pictures made so far in this session (for the self-test and the status line).</summary>
    public int Made { get; private set; }
    public int FromDisk { get; private set; }
    public int Queued => _queue.Count + _running;
    public string? DiskDirectory => _diskDir;

    /// <summary>
    /// Which item of the game a model file belongs to (an id of objdb.rdb by the file's name): a garment's file has no colours
    /// of its own, its picture takes the item's. Null — not known yet.
    /// </summary>
    public Func<string, uint?>? ItemOf { get; set; }

    /// <summary>What the main view's GPU takes as is (compressed texture formats).</summary>
    public GpuCaps Caps
    {
        get => _caps;
        set
        {
            _caps = value;
            _library.Caps = value;
        }
    }

    private GpuCaps _caps = new(true, true);

    public void SetGame(GameData? game)
    {
        _generation++;
        _game = game;
        _library = new ModelLibrary { MaxTextureSize = TextureSize, Caps = _caps, Post = a => Dispatcher.UIThread.Post(a) };
        _library.SetGame(game);
        _memory.Clear();
        _memoryOrder.Clear();
        _failed.Clear();
        foreach (var job in _jobs.Values)
            foreach (var w in job.Waiters)
                w(job.Asset, null);
        _jobs.Clear();
        _queue.Clear();
        _running = 0;
        foreach (var w in _scenes.Values.SelectMany(j => j.Waiters))
            w(null);
        _scenes.Clear();
        _sceneQueue.Clear();
        _scenesRunning = 0;
        _diskDir = null;
        if (game != null)
        {
            var build = game.Install.SteamBuildId ?? game.Install.Version.Label;
            _diskDir = Path.Combine(AppPaths.DataDir, "cache", "thumbs", SafeFiles.SafeFileName(build) + "-v" + Version);
        }
    }

    /// <summary>Models (not levels) and textures get pictures; the rest show their kind's sign.</summary>
    public static bool Supports(AssetInfo a) => a.Kind == AssetKind.Texture || (a.Kind == AssetKind.Model && !a.IsLevel);

    /// <summary>An own model that changed is another picture (<see cref="GameData.OwnStamp"/>).</summary>
    private string KeyOf(AssetInfo asset) => _game?.OwnStamp(asset.Path) is > 0 and var stamp ? $"{asset.Path}|{stamp}" : asset.Path.ToString();

    /// <summary>The picture if it is in memory already.</summary>
    public Bitmap? TryGet(AssetInfo asset)
    {
        var key = KeyOf(asset);
        if (!_memory.TryGetValue(key, out var b))
            return null;
        _memoryOrder.Remove(key);
        _memoryOrder.AddLast(key);
        return b;
    }

    /// <summary>
    /// Asks for a picture: <paramref name="done"/> gets it on the UI thread (null — there is none). A picture in
    /// memory comes at once.
    /// </summary>
    public void Request(AssetInfo asset, Action<AssetInfo, Bitmap?> done)
    {
        if (!Supports(asset) || _game == null)
        {
            done(asset, null);
            return;
        }
        if (TryGet(asset) is { } ready)
        {
            done(asset, ready);
            return;
        }
        var key = KeyOf(asset);
        if (_failed.Contains(key))
        {
            done(asset, null);
            return;
        }
        if (_jobs.TryGetValue(key, out var job))
        {
            job.Waiters.Add(done);
            return;
        }
        job = new Job(asset, key);
        job.Waiters.Add(done);
        _jobs[key] = job;
        _queue.Add(job);
        Pump();
    }

    // ---------------------------------------------------------------- things that are no file by themselves

    private sealed class SceneJob(string key, Func<ModelLibrary, Task<StageScene?>> make, bool keep)
    {
        public string Key { get; } = key;
        public Func<ModelLibrary, Task<StageScene?>> Make { get; } = make;
        public bool Keep { get; } = keep;
        public List<Action<Bitmap?>> Waiters { get; } = new();
    }

    private const int ScenesAtOnce = 2;
    private readonly Dictionary<string, SceneJob> _scenes = new(StringComparer.Ordinal);
    private readonly List<SceneJob> _sceneQueue = new();
    private int _scenesRunning;

    /// <summary>
    /// A picture of a thing that is no file by itself: a weapon put together of pieces, a garment in its dyes, a dressed body
    /// (<see cref="StageScene"/>). <paramref name="key"/> is another one when the thing changes; <paramref name="keep"/> — the
    /// picture stays on the disk for the next time (things of the game itself). <paramref name="done"/> gets it on the UI
    /// thread, null — there is none; a picture in memory comes at once.
    /// </summary>
    public void RequestScene(string key, Func<ModelLibrary, Task<StageScene?>> make, Action<Bitmap?> done, bool keep = false)
    {
        key = "scene|" + key;
        if (_memory.TryGetValue(key, out var ready) || _failed.Contains(key) || _game == null)
        {
            done(ready);
            return;
        }
        if (!_scenes.TryGetValue(key, out var job))
        {
            _scenes[key] = job = new SceneJob(key, make, keep);
            _sceneQueue.Add(job);
        }
        job.Waiters.Add(done);
        PumpScenes();
    }

    /// <summary>The tile that asked is gone from the screen: its picture is not made (unless others wait for it).</summary>
    public void CancelScene(string key, Action<Bitmap?> done)
    {
        if (!_scenes.TryGetValue("scene|" + key, out var job))
            return;
        job.Waiters.Remove(done);
        if (job.Waiters.Count == 0 && _sceneQueue.Remove(job))
            _scenes.Remove(job.Key);
    }

    private void PumpScenes()
    {
        while (_scenesRunning < ScenesAtOnce && _sceneQueue.Count > 0)
        {
            var job = _sceneQueue[0];
            _sceneQueue.RemoveAt(0);
            _scenesRunning++;
            RunScene(job);
        }
    }

    private async void RunScene(SceneJob job)
    {
        int generation = _generation;
        var file = job.Keep && _diskDir is { } dir ? FileOf(dir, job.Key) : null;
        Bitmap? bitmap = null;
        try
        {
            if (file != null && File.Exists(file))
                bitmap = await Task.Run(() => Stored(file));
            if (bitmap == null && generation == _generation)
            {
                var library = _library;
                var scene = await job.Make(library);
                if (scene != null && generation == _generation && _host.Failure == null)
                {
                    var drawn = new TaskCompletionSource<Picture?>(TaskCreationOptions.RunContinuationsAsynchronously);
                    _host.RunOnGl(device =>
                    {
                        try { drawn.TrySetResult(Draw(device, scene)); }
                        catch (Exception ex)
                        {
                            Log.Debug("thumbs", $"{job.Key}: {ex.Message}");
                            drawn.TrySetResult(null);
                        }
                    });
                    if (await Task.WhenAny(drawn.Task, Task.Delay(ModelTimeout)) == drawn.Task && drawn.Task.Result is { } picture)
                    {
                        bitmap = picture.ToBitmap();
                        if (file != null)
                            _ = Task.Run(() => Save(file, picture));
                    }
                }
                // bodies share their files: some stay, the rest of a long list goes
                if (generation == _generation)
                    library.Trim(40);
            }
        }
        catch (Exception ex)
        {
            Log.Debug("thumbs", $"{job.Key}: {ex.Message}");
        }
        if (generation != _generation)
            return;
        _scenesRunning--;
        _scenes.Remove(job.Key);
        if (bitmap != null)
        {
            Made++;
            Remember(job.Key, bitmap);
        }
        else if (_host.Failure == null)
        {
            _failed.Add(job.Key);
        }
        foreach (var w in job.Waiters)
        {
            try { w(bitmap); }
            catch (Exception ex) { Log.Error("thumbs", "Ошибка показа миниатюры", ex); }
        }
        PumpScenes();
    }

    private static Bitmap? Stored(string file)
    {
        try
        {
            using var s = File.OpenRead(file);
            return new Bitmap(s);
        }
        catch (Exception ex)
        {
            Log.Debug("thumbs", $"{file}: {ex.Message}");
            return null;
        }
    }

    private void Remember(string key, Bitmap bitmap)
    {
        _memory[key] = bitmap;
        _memoryOrder.Remove(key);
        _memoryOrder.AddLast(key);
        while (_memoryOrder.Count > MemoryLimit && _memoryOrder.First is { } oldest)
        {
            _memoryOrder.RemoveFirst();
            _memory.Remove(oldest.Value);
        }
    }

    private static string FileOf(string dir, string key)
    {
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key.ToLowerInvariant())));
        return Path.Combine(dir, hash[..2], hash + ".png");
    }

    /// <summary>The row that asked scrolled away: its request is dropped (unless others wait for the same picture).</summary>
    public void Cancel(AssetInfo asset, Action<AssetInfo, Bitmap?> done)
    {
        if (!_jobs.TryGetValue(KeyOf(asset), out var job))
            return;
        job.Waiters.Remove(done);
        if (job.Waiters.Count == 0 && _queue.Remove(job))
            _jobs.Remove(job.Key);
    }

    private void Pump()
    {
        // in the order asked: the rows on screen ask top to bottom, rows scrolled away take their requests back
        while (_running < Parallel && _queue.Count > 0)
        {
            var job = _queue[0];
            _queue.RemoveAt(0);
            _running++;
            Run(job);
        }
    }

    private async void Run(Job job)
    {
        int generation = _generation;
        var game = _game;
        var file = DiskFile(job.Asset);
        Bitmap? bitmap = null;
        bool failed = false;
        try
        {
            var (fromDisk, needsModel, error) = await Task.Run(() => LoadOrDecode(game, job.Asset, file));
            if (generation != _generation)
                return;
            if (fromDisk != null)
            {
                bitmap = fromDisk;
            }
            else if (needsModel)
            {
                bitmap = await DrawModel(job.Asset, file, generation);
                failed = bitmap == null && _host.Failure == null;
            }
            else
            {
                failed = error;
            }
        }
        catch (Exception ex)
        {
            Log.Debug("thumbs", $"{job.Asset.Path}: {ex.Message}");
            failed = true;
        }
        finally
        {
            if (generation == _generation)
            {
                _running--;
                Finish(job, bitmap, failed);
                Pump();
            }
        }
    }

    /// <summary>
    /// Worker thread: the picture from the disk cache, or a texture decoded now; for a model that has to be drawn —
    /// needsModel. error — the texture could not be read.
    /// </summary>
    private (Bitmap? Bitmap, bool NeedsModel, bool Error) LoadOrDecode(GameData? game, AssetInfo asset, string? file)
    {
        if (file != null && File.Exists(file))
        {
            try
            {
                using var s = File.OpenRead(file);
                var b = new Bitmap(s);
                Dispatcher.UIThread.Post(() => FromDisk++);
                return (b, false, false);
            }
            catch (Exception ex)
            {
                Log.Debug("thumbs", $"{file}: {ex.Message}");
            }
        }
        if (game == null)
            return (null, false, true);
        if (asset.Kind == AssetKind.Model)
            return (null, true, false);
        try
        {
            // not through GameData.ReadTexture: its cache is for the scene, thousands of thumbnails would push it out
            var tex = RfiTexture.Parse(game.Read(asset.Path));
            var picture = TexturePictures.Decode(tex, Size);
            Save(file, picture);
            return (picture.ToBitmap(), false, false);
        }
        catch (Exception ex) when (ex is EckFormatException or NotSupportedException or IOException or ArgumentException)
        {
            Log.Debug("thumbs", $"{asset.Path}: {ex.Message}");
            return (null, false, true);
        }
    }

    private Task<Bitmap?> DrawModel(AssetInfo asset, string? file, int generation)
    {
        var result = new TaskCompletionSource<Bitmap?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_host.Failure != null)
        {
            result.SetResult(null);
            return result.Task;
        }
        var library = _library;
        var game = _game!;
        async void Make()
        {
            StageScene? scene = null;
            try
            {
                scene = await StageScene.File(library, game, asset.Path, ItemOf);
            }
            catch (Exception ex)
            {
                Log.Debug("thumbs", $"{asset.Path}: {ex.Message}");
            }
            if (scene == null || generation != _generation || _host.Failure != null)
            {
                library.Trim(0);
                result.TrySetResult(null);
                return;
            }
            _host.RunOnGl(device =>
            {
                Picture? shot = null;
                try
                {
                    shot = Draw(device, scene);
                }
                catch (Exception ex)
                {
                    Log.Debug("thumbs", $"{asset.Path}: {ex.Message}");
                }
                Dispatcher.UIThread.Post(() => library.Trim(0));
                if (shot == null)
                {
                    result.TrySetResult(null);
                    return;
                }
                Task.Run(() =>
                {
                    try
                    {
                        Save(file, shot);
                        result.TrySetResult(shot.ToBitmap());
                    }
                    catch (Exception ex)
                    {
                        Log.Debug("thumbs", $"{asset.Path}: {ex.Message}");
                        result.TrySetResult(null);
                    }
                });
            });
        }
        Make();
        // the main view may stay hidden for long (the window minimised): the slot is given back meanwhile
        return Task.WhenAny(result.Task, Task.Delay(ModelTimeout))
            .ContinueWith(t => t.Result == result.Task ? result.Task.Result : null, TaskScheduler.Default);
    }

    /// <summary>GL thread: one thing in a small studio, read back as a picture.</summary>
    private Picture Draw(GlDevice device, StageScene scene)
    {
        _renderer ??= new Renderer(device);
        try
        {
            var (world, camera) = Studio(scene);
            // what is new on the card goes up in portions, garments are painted then: the picture is taken when all is there
            for (int i = 0; i < 60; i++)
            {
                _renderer.Render(world, camera, -1, Size, Size, samples: 4);
                if (_renderer.PendingUploads == 0 && i > 0)
                    break;
            }
            var (w, h, rgba) = _renderer.Capture();
            if (LightFor(rgba) is var more && more != 1)
            {
                world.Exposure *= more;
                world.Background /= more;
                _renderer.Render(world, camera, -1, Size, Size, samples: 4);
                (w, h, rgba) = _renderer.Capture();
            }
            return new Picture(w, h, rgba);
        }
        finally
        {
            // nothing stays on the GPU: the next picture is another model
            _renderer.ForgetModels(Array.Empty<CpuModel>());
        }
    }

    /// <summary>How light a thing is on the whole at least, and how light the lighter quarter of it at most (0…255).</summary>
    private const float DarkMean = 46, PaleQuarter = 142;

    /// <summary>
    /// How much more light a thing in the studio needs, by its picture; 1 — it is seen well. A dark one (an Ancient, a Wraith, black iron) would be a hole:
    /// it is lit more; a pale one (an ogre's skin, bone, linen) would lose its drawing in the white: it is lit less.
    /// </summary>
    public static float LightFor(byte[] rgba)
    {
        // the backdrop is one colour, a corner has it
        int back = Math.Max(rgba[0], Math.Max(rgba[1], rgba[2]));
        var light = new int[256];
        long sum = 0;
        int n = 0;
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            int v = Math.Max(rgba[i], Math.Max(rgba[i + 1], rgba[i + 2]));
            if (Math.Abs(v - back) < 3)
                continue;
            light[v]++;
            sum += v;
            n++;
        }
        if (n < 40)
            return 1;
        float mean = sum / (float)n;
        if (mean < DarkMean)
            return Math.Clamp(MathF.Pow(DarkMean / mean, 2f), 1.3f, 9f);
        int above = 0, pale = 255;
        while (pale > 0 && (above += light[pale]) < n / 4)
            pale--;
        return pale > PaleQuarter + 6 ? Math.Clamp(MathF.Pow(PaleQuarter / pale, 2.4f), 0.25f, 0.95f) : 1;
    }

    /// <summary>Puts a thing on the stage of a view (the preview on the right, the small window of the library): the light of <see cref="Studio"/>, then as much of it as it needs.</summary>
    public static Camera Stage(RenderWorld world, SceneViewport view, StageScene scene, Func<bool> still)
    {
        var (studio, camera) = Studio(scene);
        world.Clear();
        world.Items.AddRange(studio.Items);
        world.Lights.AddRange(studio.Lights);
        world.Ambient = studio.Ambient;
        world.IndirectBase = studio.IndirectBase;
        world.Background = studio.Background;
        world.Exposure = studio.Exposure;
        world.Bloom = studio.Bloom;
        // its textures come one after another: looked at a few times, the first pictures may be without them
        int looks = 0;
        void Look() => view.CaptureNextFrame(shot =>
        {
            if (!still() || shot is not { } s)
                return;
            float more = LightFor(s.Rgba);
            if (more != 1)
            {
                world.Exposure = Math.Clamp(world.Exposure * more, 0.2f, 9f);
                world.Background = studio.Background / world.Exposure;
                view.Redraw();
            }
            if (++looks < 4)
                Avalonia.Threading.DispatcherTimer.RunOnce(() =>
                {
                    if (still())
                        Look();
                }, TimeSpan.FromMilliseconds(looks == 1 ? 120 : 500));
        });
        Avalonia.Threading.Dispatcher.UIThread.Post(Look, Avalonia.Threading.DispatcherPriority.Background);
        return camera;
    }

    /// <summary>
    /// The model alone in front of a neutral backdrop, seen from the front-left and a little above, lit by a key
    /// light, a weaker fill and a light from behind. The lights grow with the distance: the renderer's light falls
    /// off with distance in game units, a two-metre cupboard and a ring must look alike.
    /// </summary>
    public static (RenderWorld World, Camera Camera) Studio(StageScene scene, float yaw = -0.55f, float pitch = -0.42f)
    {
        var world = new RenderWorld
        {
            Ambient = new Vector3(1f, 0.98f, 0.95f),
            IndirectBase = new Vector3(0.3f),
            Exposure = 1.0f,
            Background = new Vector3(0.0065f, 0.006f, 0.0058f),
            Bloom = false,
        };
        world.Items.AddRange(scene.Copy(Matrix4x4.Identity, "objects"));
        var centre = scene.Centre;
        float radius = Math.Max(1f, scene.Size.Length() * 0.5f);
        var camera = new Camera { FovDegrees = 30f, Yaw = yaw, Pitch = pitch, Near = Math.Max(0.5f, radius * 0.05f), Far = radius * 20f + 1000f };
        camera.Distance = radius / MathF.Sin(camera.FovDegrees * MathF.PI / 360f) * 1.02f;
        camera.LookAtPivot(centre);
        var right = camera.Right;
        var up = camera.Up;
        var back = -camera.Forward; // towards the camera
        void Light(Vector3 dir, float strength, Vector3 colour)
        {
            float dist = radius * 3f;
            // the game's falloff at a quarter of the range (0.8⁴) and its 2/π: back to the strength asked for
            const float compensate = 3.0f;
            world.Lights.Add(new RenderLight
            {
                Position = centre + Vector3.Normalize(dir) * dist,
                Color = colour,
                Intensity = strength * compensate,
                Range = dist * 4f,
                CastShadows = false,
            });
        }
        Light(-right * 0.9f + up * 1.1f + back * 1.0f, 2.2f, new Vector3(1f, 0.95f, 0.88f));
        Light(right * 1.2f + up * 0.2f + back * 0.8f, 0.9f, new Vector3(0.85f, 0.9f, 1f));
        Light(up * 0.8f - back * 1.2f, 1.2f, new Vector3(1f, 1f, 1f));
        return (world, camera);
    }

    private void Finish(Job job, Bitmap? bitmap, bool failed)
    {
        _jobs.Remove(job.Key);
        if (bitmap != null)
        {
            Made++;
            Remember(job.Key, bitmap);
        }
        else if (failed)
        {
            _failed.Add(job.Key);
        }
        foreach (var w in job.Waiters)
        {
            try { w(job.Asset, bitmap); }
            catch (Exception ex) { Log.Error("thumbs", "Ошибка показа миниатюры", ex); }
        }
    }

    private string? DiskFile(AssetInfo asset)
    {
        if (_diskDir == null || GameData.IsOwn(asset.Path.Package))
            return null;
        return FileOf(_diskDir, asset.Path.ToString());
    }

    private static void Save(string? file, Picture picture)
    {
        if (file == null)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            SafeFiles.WriteAllBytes(file, TextureExport.EncodePng(picture.Rgba, picture.Width, picture.Height));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Debug("thumbs", $"Миниатюра не сохранена: {ex.Message}");
        }
    }
}
