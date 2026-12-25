using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rfi;
using Eck.Core.Formats.Rft;
using Eck.Core.Formats.Rpk;
using Eck.Core.IO;
using Eck.Core.Models;

namespace Eck.Core.Export;

public enum ExtractMode
{
    /// <summary>Bytes exactly as stored, with a matching extension.</summary>
    Raw,
    /// <summary>Usable formats: textures → PNG, models → GLB (+ textures inside), sounds → WAV, the rest raw.</summary>
    Convert,
}

public sealed record ExtractResult(int Files, int Failed, long Bytes, IReadOnlyList<string> Errors);

/// <summary>Extracts game resources into a folder of the user's choice (never into the game folder).</summary>
public sealed class Extractor
{
    private readonly GameData _game;

    public Extractor(GameData game) => _game = game;

    /// <summary>Extracts one resource; returns the files written.</summary>
    public IReadOnlyList<string> ExtractOne(AssetPath path, string outDir, ExtractMode mode)
    {
        SafeFiles.EnsureWritable(outDir);
        var kind = _game.DetectKind(path);
        var stem = SafeFiles.SafeFileName(Path.GetFileNameWithoutExtension(path.Name).Length > 0 ? path.Name : "_");
        var written = new List<string>();
        if (mode == ExtractMode.Convert && AnimationExport.RaceOf(_game, path) is { } race && HumanoidMotions.Load(_game) is { } motions)
        {
            // the motions — on a man, all of the file; a race's body — with its own (0.9.50)
            var file = Path.Combine(outDir, StripExt(Path.GetFileNameWithoutExtension(stem)) + ".glb");
            AnimationExport.Save(_game, race, file, path == HumanoidMotions.Path ? AnimationExport.All(motions) : null);
            written.Add(file);
            return written;
        }
        if (mode == ExtractMode.Convert)
        {
            switch (kind)
            {
                case AssetKind.Texture:
                {
                    var tex = _game.ReadTexture(path);
                    var file = Path.Combine(outDir, StripExt(stem) + ".png");
                    SafeFiles.WriteAllBytes(file, TextureExport.ToPng(tex));
                    written.Add(file);
                    return written;
                }
                case AssetKind.Model:
                {
                    var rfc = _game.ReadModel(path);
                    var model = ModelBuilder.Build(rfc);
                    if (!model.IsEmpty)
                    {
                        var file = Path.Combine(outDir, StripExt(stem) + ".glb");
                        var src = new GameTextureSource(_game, rfc, path);
                        ModelExport.SaveGltf(model, file, src.Get);
                        written.Add(file);
                        return written;
                    }
                    break; // levels without inline meshes: raw
                }
            }
        }
        var container = _game.Container(path);
        var entry = container.Find(path.Name) ?? throw new FileNotFoundException($"Нет ресурса {path}");
        var ext = Path.HasExtension(path.Name) ? "" : AssetKinds.RawExtension(kind);
        var rawFile = Path.Combine(outDir, stem + ext);
        SafeFiles.Write(rawFile, s => container.CopyTo(entry, s));
        written.Add(rawFile);
        return written;
    }

    /// <summary>Extracts all entries of a package (or nested package) with progress and cancellation.</summary>
    public ExtractResult ExtractPackage(string package, string? nestedEntry, string outDir, ExtractMode mode,
        IProgress<(int Done, int Total, string Current)>? progress = null, CancellationToken cancel = default)
    {
        RpkArchive archive = nestedEntry == null ? _game.Package(package) : _game.Nested(package, nestedEntry);
        int done = 0, failed = 0;
        long bytes = 0;
        var errors = new List<string>();
        var entries = archive.Entries;
        Log.Info("extract", $"Извлечение {archive.DisplayName}: {entries.Count} записей → {outDir} ({mode})");
        foreach (var e in entries)
        {
            cancel.ThrowIfCancellationRequested();
            var path = nestedEntry == null ? new AssetPath(package, e.Name) : new AssetPath(package, nestedEntry, e.Name);
            progress?.Report((done, entries.Count, e.Name));
            try
            {
                foreach (var f in ExtractOne(path, outDir, mode))
                    bytes += new FileInfo(f).Length;
            }
            catch (Exception ex) when (ex is EckFormatException or IOException or NotSupportedException or InvalidDataException)
            {
                failed++;
                if (errors.Count < 50)
                    errors.Add($"{e.Name}: {ex.Message}");
                Log.Warn("extract", $"{path}: {ex.Message}");
            }
            done++;
        }
        progress?.Report((done, entries.Count, ""));
        Log.Info("extract", $"Готово: {done - failed} файлов, ошибок {failed}, {bytes / 1048576.0:F1} МБ");
        return new ExtractResult(done - failed, failed, bytes, errors);
    }

    private static string StripExt(string name)
    {
        var ext = Path.GetExtension(name);
        return ext is ".rfi" or ".rfc" or ".dds" ? Path.GetFileNameWithoutExtension(name) : name;
    }
}

/// <summary>
/// The check of damaged resources (ТЗ §12.1; CLI "validate", «Проверить ресурсы игры» of the editor, real-data tests):
/// every entry of every package lies inside its package and reads; models, textures, sounds (WAV) and terrain (.rft)
/// are read through; the material libraries are counted.
/// </summary>
public static class GameValidator
{
    public sealed record Report(int Models, int ModelFailures, int Meshes, int RoundTripMismatches,
        int Textures, int TextureFailures, int TexturesGuessed, int Materials, int MaterialFailures, IReadOnlyList<string> Problems)
    {
        public int Packages { get; init; }
        /// <summary>Packages that do not open (their table points past the end of the file, they cannot be read).</summary>
        public int PackageFailures { get; init; }
        public int Entries { get; init; }
        public int EntryFailures { get; init; }
        public int Sounds { get; init; }
        public int SoundFailures { get; init; }
        public int Terrains { get; init; }
        public int TerrainFailures { get; init; }
        /// <summary>Megabytes read through (models, textures, sounds, terrain; of the other entries only their start is read).</summary>
        public double Megabytes { get; init; }

        public int Failures => PackageFailures + EntryFailures + ModelFailures + TextureFailures + SoundFailures + TerrainFailures + MaterialFailures + RoundTripMismatches;

        /// <summary>One line in Russian: what was read and how many are damaged.</summary>
        public string Summary =>
            $"пакетов {Packages}" + (PackageFailures > 0 ? $" (не открываются: {PackageFailures})" : "") + $", записей {Entries:N0}: моделей {Models:N0}, текстур {Textures:N0}, звуков {Sounds:N0}, земли {Terrains}, " +
            $"материалов библиотек {Materials}; прочитано {Megabytes:N0} МБ — " +
            (Failures == 0 ? "повреждённых нет" : $"повреждённых: {Failures}");
    }

    public static Report Run(GameData game, bool roundTrip, IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        int models = 0, modelFail = 0, meshes = 0, mismatch = 0, textures = 0, texFail = 0, guessed = 0;
        int packages = 0, packageFail = 0, entries = 0, entryFail = 0, sounds = 0, soundFail = 0, terrains = 0, terrainFail = 0;
        long bytes = 0;
        var problems = new List<string>();
        foreach (var pkgName in game.PackageNames)
        {
            packages++;
            progress?.Report(pkgName);
            Formats.Rpk.RpkArchive pkg;
            try
            {
                pkg = game.Package(pkgName);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                packageFail++;
                Note($"{pkgName}: пакет не открывается — {ex.Message}");
                continue;
            }
            foreach (var e in pkg.Entries)
            {
                cancel.ThrowIfCancellationRequested();
                entries++;
                if (e.DataOffset < 0 || e.DataOffset + e.Size > pkg.Length)
                {
                    entryFail++;
                    Note($"{pkgName}/{e.Name}: запись за пределами пакета (смещение {e.DataOffset}, размер {e.Size}, пакет {pkg.Length})");
                    continue;
                }
                byte[] head;
                try
                {
                    head = pkg.ReadHead(e, 4);
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                {
                    entryFail++;
                    Note($"{pkgName}/{e.Name}: не читается — {ex.Message}");
                    continue;
                }
                if (head.Length >= 4 && head.AsSpan(0, 4).SequenceEqual("RIFF"u8))
                {
                    sounds++;
                    bytes += e.Size;
                    try
                    {
                        if (WavCheck.Problem(pkg.Read(e)) is { } why)
                        {
                            soundFail++;
                            Note($"{pkgName}/{e.Name}: {why}");
                        }
                    }
                    catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                    {
                        soundFail++;
                        Note($"{pkgName}/{e.Name}: не читается — {ex.Message}");
                    }
                    continue;
                }
                if (head.Length >= 4 && System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(head) == RftFile.Magic)
                {
                    terrains++;
                    bytes += e.Size;
                    try
                    {
                        RftFile.Read(pkg.Read(e));
                    }
                    catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                    {
                        terrainFail++;
                        Note($"{pkgName}/{e.Name}: {ex.Message}");
                    }
                    continue;
                }
                if (RfcReader.LooksLikeRfc(head))
                {
                    models++;
                    bytes += e.Size;
                    try
                    {
                        var data = pkg.Read(e);
                        var rfc = RfcReader.Parse(data);
                        meshes += rfc.Nodes.Count(n => n.Mesh != null);
                        if (roundTrip && !RfcWriter.Write(rfc).AsSpan().SequenceEqual(data))
                        {
                            mismatch++;
                            Note($"{pkgName}/{e.Name}: запись не совпала с оригиналом");
                        }
                    }
                    // a damaged file may break the reader anywhere: whatever it throws is the file's problem here
                    catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                    {
                        modelFail++;
                        Note($"{pkgName}/{e.Name}: {ex.Message}");
                    }
                }
                else if (RfiHeader.LooksLikeRfi(head))
                {
                    textures++;
                    bytes += e.Size;
                    try
                    {
                        var tex = RfiTexture.Parse(pkg.Read(e));
                        if (tex.FormatGuessed)
                            guessed++;
                    }
                    catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                    {
                        texFail++;
                        Note($"{pkgName}/{e.Name}: {ex.Message}");
                    }
                }
            }
        }
        int materials = game.LibraryMaterials.Count, matFail = 0;
        return new Report(models, modelFail, meshes, mismatch, textures, texFail, guessed, materials, matFail, problems)
        {
            Packages = packages,
            PackageFailures = packageFail,
            Entries = entries,
            EntryFailures = entryFail,
            Sounds = sounds,
            SoundFailures = soundFail,
            Terrains = terrains,
            TerrainFailures = terrainFail,
            Megabytes = bytes / 1048576.0,
        };

        void Note(string s)
        {
            if (problems.Count < 100)
                problems.Add(s);
        }
    }
}
