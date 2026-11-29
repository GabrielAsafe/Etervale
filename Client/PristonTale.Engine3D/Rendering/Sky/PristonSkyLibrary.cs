using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using PristonTale.Engine3D.Diagnostics;
using PristonTale.Engine3D.Formats;
using PristonTale.Engine3D.IO;
using PristonTale.Assets;

namespace PristonTale.Engine3D.Rendering;

public sealed class PristonSkyLibrary : IDisposable
{
    // A profile whose opaque layers stop below this elevation (radians) leaves the zenith open: the rain dome is a
    // cylinder whose rim stands about 22 degrees up.
    public const float OpenTopElevation = 0.8f;

    private readonly PristonTextureLoader _textures;
    private readonly List<PristonGpuMesh> _meshes = [];
    private readonly List<RenderBatch[]> _profiles = [];
    private readonly List<bool> _animated = [];

    private PristonSkyLibrary(GraphicsDevice device, IClientLog log)
    {
        _textures = new PristonTextureLoader(device, log, displayReferred: true, skyBootstrap: true);
        _textures.Initialize();
    }

    public int ProfileCount => _profiles.Count;
    public long MeshBytes { get; private set; }
    public long TextureBytes { get; private set; }

    public static PristonSkyLibrary LoadBootstrap(GraphicsDevice device, string assetRoot, IClientLog log = null)
    {
        log ??= ConsoleClientLog.Instance;
        var started = Stopwatch.GetTimestamp();
        var library = new PristonSkyLibrary(device, log);
        try
        {
            library.Load(device, assetRoot);
            log.Info($"[Sky] {library.ProfileCount} profiles ready in {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms; "
                + $"meshes {library.MeshBytes} B; textures {library.TextureBytes} B.");
            // Start only CPU work once the classic sky bootstrap has finished. The render thread uploads on demand.
            if (OperatingSystem.IsAndroid())
            {
                Atmosphere.PristonCloudNoise.PrepareDefault();
            }

            return library;
        }
        catch
        {
            library.Dispose();
            throw;
        }
    }

    private void Load(GraphicsDevice device, string root)
    {
        long modelTicks = 0, groupTicks = 0, materialTicks = 0, meshTicks = 0;
        var manifest = PristonSkyManifest.Read(AssetFiles.Combine(root, "Effect/Sky/test32.txt"));
        var reader = new PristonSmdReader();
        var builder = new PristonGpuMeshBuilder(device);
        var materials = new PristonMaterialRuntimeFactory(_textures);
        var models = new Dictionary<string, PristonModel>(StringComparer.Ordinal);
        var cache = new Dictionary<(string Path, Color Color), PreparedLayer>();
        var materialCache = new Dictionary<(string Path, int Index, bool Corrected), PristonMaterialRuntime>();
        var caps = new Dictionary<PreparedLayer, RenderBatch[]>();
        var textures = new HashSet<Texture2D>();
        foreach (var profile in manifest)
        {
            var batches = new List<RenderBatch>();
            var top = float.NegativeInfinity;
            PreparedLayer outer = null;
            var afterOuter = 0;
            foreach (var layer in profile)
            {
                // The distributed manifest names the bitmap instead of this compiled model.
                // Restrict the correction to that exact entry; never guess missing model names.
                var relative = layer.ModelPath;
                if (relative.Equals("Effect/Sky/losttemple/day/dayspace02.smd", StringComparison.OrdinalIgnoreCase))
                {
                    relative = "Effect/Sky/losttemple/day/space.smd";
                }

                var path = AssetFiles.Resolve(AssetFiles.Combine(root, relative));
                var key = (path, layer.Color);
                if (!cache.TryGetValue(key, out var prepared))
                {
                    if (!models.TryGetValue(path, out var model))
                    {
                        var modelStart = Stopwatch.GetTimestamp();
                        model = reader.ReadModel(path);
                        modelTicks += Stopwatch.GetTimestamp() - modelStart;
                        models.Add(path, model);
                    }
                    var groupsStart = Stopwatch.GetTimestamp();
                    var groups = PristonModelGeometry.BuildGroups(model, Matrix.Identity, layer.Color);
                    groupTicks += Stopwatch.GetTimestamp() - groupsStart;
                    var modelBatches = new List<RenderBatch>();
                    var opaque = new List<(PristonMaterialRuntime Material, List<PristonCornerVertex> Vertices)>();
                    // The authored material is independent of layer tint (which is in the vertices).
                    // Work in small batches so CPU texture preparation never retains the whole sky library.
                    var directory = Path.GetDirectoryName(path);
                    foreach (var batchGroups in groups.Chunk(2))
                    {
                        var pending = new List<Task>(batchGroups.Length);
                        if (OperatingSystem.IsAndroid())
                        {
                            var prepareStart = Stopwatch.GetTimestamp();
                            foreach (var (index, _) in batchGroups)
                            {
                                if ((uint)index >= (uint)model.Materials.Count)
                                {
                                    throw new InvalidDataException($"Invalid sky material {index} in {path}.");
                                }

                                var (authored, corrected) = SkyMaterial(model.Materials[index], relative);
                                if (!materialCache.ContainsKey((path, index, corrected)))
                                {
                                    pending.Add(_textures.PrepareTexturesAsync(directory, [authored]));
                                }
                            }
                            Task.WhenAll(pending).GetAwaiter().GetResult();
                            materialTicks += Stopwatch.GetTimestamp() - prepareStart;
                        }

                        foreach (var (materialIndex, vertices) in batchGroups)
                        {
                            if ((uint)materialIndex >= (uint)model.Materials.Count)
                            {
                                throw new InvalidDataException($"Invalid sky material {materialIndex} in {path}.");
                            }

                            var (authored, corrected) = SkyMaterial(model.Materials[materialIndex], relative);
                            var materialStart = Stopwatch.GetTimestamp();
                            var materialKey = (path, materialIndex, corrected);
                            if (!materialCache.TryGetValue(materialKey, out var material))
                            {
                                material = materials.Create(directory, authored, softAlpha: true);
                                materialCache.Add(materialKey, material);
                            }
                            materialTicks += Stopwatch.GetTimestamp() - materialStart;
                            var meshStart = Stopwatch.GetTimestamp();
                            modelBatches.Add(new RenderBatch([], [], Upload(builder, vertices), material));
                            meshTicks += Stopwatch.GetTimestamp() - meshStart;
                            if (PristonBlendType.Covers(material.BlendType))
                            {
                                opaque.Add((material, vertices));
                            }

                            foreach (var texture in material.Textures)
                            {
                                textures.Add(texture);
                            }

                            foreach (var stage in material.Layers)
                            {
                                textures.Add(stage.Texture);
                            }
                        }
                    }

                    prepared = new PreparedLayer(modelBatches.ToArray(), opaque);
                    cache.Add(key, prepared);
                }

                batches.AddRange(prepared.Batches);
                top = MathF.Max(top, prepared.Top);
                if (prepared.Opaque.Count > 0 && (outer is null || prepared.Reach > outer.Reach))
                {
                    outer = prepared;
                    afterOuter = batches.Count;
                }
            }

            // A profile that leaves the zenith open (the rain dome's cylinder) is closed with its outermost layer
            // mirrored up over its rim, drawn right after that layer.
            if (outer is not null && top < OpenTopElevation)
            {
                if (!caps.TryGetValue(outer, out var cap))
                {
                    var capStart = Stopwatch.GetTimestamp();
                    cap = outer.Opaque.Select(group => new RenderBatch([], [], Upload(builder, CapAbove(group.Vertices)), group.Material)).ToArray();
                    meshTicks += Stopwatch.GetTimestamp() - capStart;
                    caps.Add(outer, cap);
                }

                batches.InsertRange(afterOuter, cap);
            }

            _profiles.Add(batches.ToArray());
            _animated.Add(batches.Exists(static batch => IsAnimated(batch.Material)));
        }

        foreach (var texture in textures)
        {
            TextureBytes += PristonTextureLoader.EstimateBytes(texture);
        }

        if (OperatingSystem.IsAndroid())
        {
            var ms = 1000d / Stopwatch.Frequency;
            MobileDiagnosticTrace.WritePerformance(FormattableString.Invariant(
                $"Sky bootstrap split ms | models={modelTicks * ms:F1} groups={groupTicks * ms:F1} materials={materialTicks * ms:F1} meshes={meshTicks * ms:F1}"));
        }
    }

    internal static (PristonMaterial Material, bool Corrected) SkyMaterial(PristonMaterial source, string relative)
    {
        var authored = source with { SelfIllum = 0f, TwoSided = true };
        var corrected = relative.Equals("Effect/Sky/losttemple/day/space.smd", StringComparison.OrdinalIgnoreCase)
            && authored.TextureName.Equals("space.bmp", StringComparison.OrdinalIgnoreCase);
        return (corrected ? authored with { TextureName = "dayspace02.BMP" } : authored, corrected);
    }

    internal ReadOnlySpan<RenderBatch> GetBatches(int profile)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(profile);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(profile, _profiles.Count);
        return _profiles[profile];
    }

    private PristonGpuMesh Upload(PristonGpuMeshBuilder builder, List<PristonCornerVertex> vertices)
    {
        var mesh = builder.Upload(builder.PrepareStaticMesh(CollectionsMarshal.AsSpan(vertices)));
        _meshes.Add(mesh);
        MeshBytes += mesh.VertexBuffer.VertexDeclaration.VertexStride * (long)mesh.VertexCount;
        MeshBytes += mesh.IndexCount * (long)(mesh.IndexBuffer.IndexElementSize == IndexElementSize.SixteenBits ? 2 : 4);
        return mesh;
    }

    // An open layer mirrored up over its rim onto the dome to the zenith: each vertex keeps its direction, distance and
    // texture coordinates, and its elevation below the rim becomes as far above it, stretched so the layer's lowest ring
    // meets at the zenith. The rim's vertices stay where they are, so the cap continues the layer without a seam.
    internal static List<PristonCornerVertex> CapAbove(List<PristonCornerVertex> vertices)
    {
        var rim = HighestElevation(vertices);
        var lowest = float.PositiveInfinity;
        foreach (var vertex in vertices)
        {
            lowest = MathF.Min(lowest, Elevation(vertex.Position));
        }

        var stretch = (MathHelper.PiOver2 - rim) / MathF.Max(rim - lowest, 1e-3f);
        var cap = new List<PristonCornerVertex>(vertices.Count);
        foreach (var vertex in vertices)
        {
            var position = vertex.Position;
            var radial = Radial(position);
            var across = radial > 1e-4f ? new Vector2(position.X, position.Z) / radial : Vector2.UnitX;
            var lifted = MathF.Min(MathHelper.PiOver2, rim + (rim - Elevation(position)) * stretch);
            var distance = position.Length();
            var horizontal = MathF.Cos(lifted) * distance;
            cap.Add(vertex with { Position = new Vector3(across.X * horizontal, MathF.Sin(lifted) * distance, across.Y * horizontal) });
        }

        return cap;
    }

    // The elevation (radians) of a layer's highest vertex seen from the dome's centre.
    internal static float HighestElevation(List<PristonCornerVertex> vertices)
    {
        var highest = float.NegativeInfinity;
        foreach (var vertex in vertices)
        {
            highest = MathF.Max(highest, Elevation(vertex.Position));
        }

        return highest;
    }

    private static float Elevation(Vector3 position) => MathF.Atan2(position.Y, Radial(position));

    // The distance from the dome's vertical axis.
    private static float Radial(Vector3 position) => MathF.Sqrt(position.X * position.X + position.Z * position.Z);

    // One manifest layer once uploaded: its batches, and its opaque groups with how high they reach and how far out they
    // stand (the outermost open layer of a profile is the one its cap mirrors).
    private sealed class PreparedLayer
    {
        public PreparedLayer(RenderBatch[] batches, List<(PristonMaterialRuntime Material, List<PristonCornerVertex> Vertices)> opaque)
        {
            Batches = batches;
            Opaque = opaque;
            foreach (var (_, vertices) in opaque)
            {
                Top = MathF.Max(Top, HighestElevation(vertices));
                foreach (var vertex in vertices)
                {
                    Reach = MathF.Max(Reach, Radial(vertex.Position));
                }
            }
        }

        public RenderBatch[] Batches { get; }
        public List<(PristonMaterialRuntime Material, List<PristonCornerVertex> Vertices)> Opaque { get; }
        public float Top { get; } = float.NegativeInfinity;
        public float Reach { get; }
    }

    // Scrolling, multi-frame or water layers change the composed sky over time even within one profile.
    internal bool IsAnimated(int profile)
    {
        return profile >= 0 && profile < _animated.Count && _animated[profile];
    }

    private static bool IsAnimated(PristonMaterialRuntime material)
    {
        if (material.TextureFormState != 0 || material.Textures.Length > 1 || material.Water)
        {
            return true;
        }

        foreach (var layer in material.Layers)
        {
            if (layer.FormState != 0)
            {
                return true;
            }
        }

        return false;
    }

    public void Dispose()
    {
        foreach (var mesh in _meshes)
        {
            mesh.Dispose();
        }

        _meshes.Clear();
        _profiles.Clear();
        _animated.Clear();
        _textures.Dispose();
    }
}
