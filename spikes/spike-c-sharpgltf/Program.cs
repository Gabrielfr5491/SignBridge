using System.Numerics;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;
using SharpGLTF.Schema2;

var outDir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "out");
Directory.CreateDirectory(outDir);
var outPath = Path.GetFullPath(Path.Combine(outDir, "rotating-bone.glb"));

var scene = new SceneBuilder("SpikeCRiggingScene");

var rootBone = new NodeBuilder("RootBone")
    .WithLocalTranslation(Vector3.Zero);

var rotatingBone = rootBone.CreateNode("RotatingBone")
    .WithLocalTranslation(new Vector3(0f, 0.5f, 0f));

rotatingBone.UseRotation("BoneRotation")
    .WithPoint(0.0f, Quaternion.Identity)
    .WithPoint(0.5f, Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f)))
    .WithPoint(1.0f, Quaternion.Identity);

var material = new MaterialBuilder("BoneMaterial")
    .WithMetallicRoughnessShader()
    .WithBaseColor(new Vector4(0.22f, 0.74f, 0.97f, 1.0f));

var mesh = new MeshBuilder<VertexPositionNormal, VertexEmpty, VertexJoints4>("ArmSegmentMesh");
var prim = mesh.UsePrimitive(material);

static VertexBuilder<VertexPositionNormal, VertexEmpty, VertexJoints4> V(
    float x, float y, float z,
    float nx, float ny, float nz,
    params (int JointIndex, float Weight)[] weights)
{
    var geom = new VertexPositionNormal(
        new Vector3(x, y, z),
        Vector3.Normalize(new Vector3(nx, ny, nz)));
    return new VertexBuilder<VertexPositionNormal, VertexEmpty, VertexJoints4>(geom)
        .WithSkinning(weights);
}

void AddQuad(
    VertexBuilder<VertexPositionNormal, VertexEmpty, VertexJoints4> a,
    VertexBuilder<VertexPositionNormal, VertexEmpty, VertexJoints4> b,
    VertexBuilder<VertexPositionNormal, VertexEmpty, VertexJoints4> c,
    VertexBuilder<VertexPositionNormal, VertexEmpty, VertexJoints4> d)
{
    prim.AddTriangle(a, b, c);
    prim.AddTriangle(a, c, d);
}

void AddBoxSegment(float y0, float y1, float halfW, (int, float)[] w0, (int, float)[] w1)
{
    // Front (+Z)
    AddQuad(
        V(-halfW, y0, halfW, 0, 0, 1, w0),
        V(halfW, y0, halfW, 0, 0, 1, w0),
        V(halfW, y1, halfW, 0, 0, 1, w1),
        V(-halfW, y1, halfW, 0, 0, 1, w1));
    // Back (-Z)
    AddQuad(
        V(halfW, y0, -halfW, 0, 0, -1, w0),
        V(-halfW, y0, -halfW, 0, 0, -1, w0),
        V(-halfW, y1, -halfW, 0, 0, -1, w1),
        V(halfW, y1, -halfW, 0, 0, -1, w1));
    // Right (+X)
    AddQuad(
        V(halfW, y0, halfW, 1, 0, 0, w0),
        V(halfW, y0, -halfW, 1, 0, 0, w0),
        V(halfW, y1, -halfW, 1, 0, 0, w1),
        V(halfW, y1, halfW, 1, 0, 0, w1));
    // Left (-X)
    AddQuad(
        V(-halfW, y0, -halfW, -1, 0, 0, w0),
        V(-halfW, y0, halfW, -1, 0, 0, w0),
        V(-halfW, y1, halfW, -1, 0, 0, w1),
        V(-halfW, y1, -halfW, -1, 0, 0, w1));
}

const float w = 0.08f;
var rootOnly = new (int, float)[] { (0, 1.0f) };
var elbowBlend = new (int, float)[] { (0, 0.5f), (1, 0.5f) };
var childOnly = new (int, float)[] { (1, 1.0f) };

// Bottom cap
AddQuad(
    V(-w, 0f, -w, 0, -1, 0, rootOnly),
    V(w, 0f, -w, 0, -1, 0, rootOnly),
    V(w, 0f, w, 0, -1, 0, rootOnly),
    V(-w, 0f, w, 0, -1, 0, rootOnly));

// Lower segment (RootBone -> RotatingBone joint)
AddBoxSegment(0.0f, 0.5f, w, rootOnly, elbowBlend);

// Upper segment (RotatingBone)
AddBoxSegment(0.5f, 1.1f, w * 0.85f, elbowBlend, childOnly);

// Top cap
AddQuad(
    V(-w * 0.85f, 1.1f, w * 0.85f, 0, 1, 0, childOnly),
    V(w * 0.85f, 1.1f, w * 0.85f, 0, 1, 0, childOnly),
    V(w * 0.85f, 1.1f, -w * 0.85f, 0, 1, 0, childOnly),
    V(-w * 0.85f, 1.1f, -w * 0.85f, 0, 1, 0, childOnly));

scene.AddSkinnedMesh(mesh, Matrix4x4.Identity, rootBone, rotatingBone);

var model = scene.ToGltf2();
model.SaveGLB(outPath);

var loaded = ModelRoot.Load(outPath);
Console.WriteLine($"Generated: {outPath}");
Console.WriteLine($"Bytes: {new FileInfo(outPath).Length}");
Console.WriteLine($"Nodes: {loaded.LogicalNodes.Count} [{string.Join(", ", loaded.LogicalNodes.Select(n => n.Name))}]");
Console.WriteLine($"Skins: {loaded.LogicalSkins.Count}");
Console.WriteLine($"Animations: {loaded.LogicalAnimations.Count}");
foreach (var anim in loaded.LogicalAnimations)
{
    Console.WriteLine($"  Animation '{anim.Name}': duration={anim.Duration:F2}s, channels={anim.Channels.Count}");
}
