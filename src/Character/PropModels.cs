using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DesktopPet.Core;
using Godot;

namespace DesktopPet.Character;

// One cached assembly per prop, dimensions in reference pixels. No resources
// are loaded or meshes allocated by the skeleton modifier.
internal sealed class PropModel
{
    public readonly Node3D Root = new() { Visible = false };
    readonly Dictionary<string, Node3D> parts = new();
    public Node3D this[string name] => parts[name];
    ShaderMaterial? snack;
    public void Bite(int mask) => snack?.SetShaderParameter("bites", mask);

    Node3D Part(string name, Node3D? parent = null)
    {
        var node = new Node3D { Name = name };
        (parent ?? Root).AddChild(node);
        parts.Add(name, node);
        return node;
    }

    static MeshInstance3D Shape(Node3D parent, Mesh mesh, Vector3 p, string color)
    {
        var node = new MeshInstance3D
        {
            Mesh = mesh,
            Position = p,
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(color),
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
            }
        };
        parent.AddChild(node);
        return node;
    }
    internal static Node3D Box(Node3D parent, Vector3 p, Vector3 size, string color) =>
        Shape(parent, new BoxMesh { Size = size }, p, color);
    internal static Node3D Disc(Node3D parent, Vector3 p, float radius, float height, string color, bool face = false)
    {
        var node = Shape(parent, new CylinderMesh
        {
            TopRadius = radius,
            BottomRadius = radius,
            Height = height,
            RadialSegments = 16
        }, p, color);
        if (face) node.Rotation = new(Mathf.Pi / 2, 0, 0);
        return node;
    }
    internal static Node3D Bead(Node3D parent, Vector3 p, float r, string color) =>
        Shape(parent, new SphereMesh { Radius = r, Height = r * 2, RadialSegments = 10, Rings = 5 }, p, color);

    Node3D Food(Node3D parent, string file, Vector3 p, Vector3 scale, string? color = null, bool cut = false)
    {
        string path = "res://assets/props/" + file + ".glb";
        if (!ResourceLoader.Exists(path)) throw new InvalidDataException();
        var scene = GD.Load<PackedScene>(path) ?? throw new InvalidDataException();
        var source = scene.Instantiate<Node3D>();
        try
        {
            var mesh = (source as MeshInstance3D ?? source.FindChildren("*", "MeshInstance3D", true, false)
                .OfType<MeshInstance3D>().Single()).Mesh ?? throw new InvalidDataException();
            var node = Shape(parent, mesh, p, color ?? "ffffff");
            node.Scale = scale;
            if (color == null)
            {
                var texture = (mesh.SurfaceGetMaterial(0) as StandardMaterial3D)?.AlbedoTexture ?? throw new InvalidDataException();
                if (cut)
                {
                    snack = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/snack.gdshader") ?? throw new InvalidDataException() };
                    snack.SetShaderParameter("palette", texture);
                    snack.SetShaderParameter("melon", file == "watermelon");
                    node.MaterialOverride = snack;
                }
                else ((StandardMaterial3D)node.MaterialOverride).AlbedoTexture = texture;
            }
            return node;
        }
        finally { source.Free(); }
    }

    public PropModel(HandProp prop)
    {
        Root.Name = prop.Id;
        try { Assemble(prop); }
        catch { Root.Free(); throw; }
    }
    void Assemble(HandProp prop)
    {
        const string ink = "302440", gold = "f9b541", ivory = "fff3d7", mint = "53e5cf";
        var r = Root;
        string Model(int i = 0) => prop.Models![i];
        switch (prop.Id)
        {
            case "melon":
                // The selected wedge spans 45 degrees about Y. Rotate the cut upwards and flatten the rind.
                var slice = Food(r, Model(), new(-23.805f, -13.6f, -1.85f), Vector3.One, cut: true);
                slice.Basis = new Basis(new(0, 38.27f, -55.43f), new(100, 0, 0), new(0, -92.39f, -22.96f));
                break;
            case "tea":
                Food(r, Model(), new(0, -11, 0), new(98, 73, 98), "ffe1ac");
                Disc(r, new(0, 10, 0), 10, 2, "cf85ab");
                Disc(r, new(0, 11, 0), 9, 1, ivory);
                Disc(Part("level"), new(0, -7, 0), 8.6f, 14, "c38456");
                Disc(r, new(0, 0, 8.6f), 4.4f, 1, "fbe3b6", true);
                Box(r, new(0, 0, 9.2f), new(4, 4, .6f), "9c4b66").Rotation = new(0, 0, .7854f);
                var pearls = Part("pearls");
                for (int i = -2; i <= 2; i++)
                    Bead(pearls, new(i * 2.8f, -7 + i % 2, 7.6f - i * i * .48f), 1.45f, ink);
                Disc(r, new(0, 17, -6), 1.15f, 17, "ce476f").Rotation = new(-.7854f, 0, 0);
                break;
            case "rice":
                Food(r, Model(), new(0, -7, 0), new(55, 54, 52), "556eb5");
                Disc(r, new(0, 5, 0), 15, 2, ivory);
                Disc(r, new(0, -7, 0), 9, 1, "f0b852");
                var mound = Part("mound");
                Bead(mound, new(0, 5, 0), 11, ivory).Scale = new(1, .55f, 1);
                for (int i = -2; i <= 2; i++) Bead(mound, new(i * 4, 9 - i * i * .65f, 4), 2, i % 2 == 0 ? "ff9e35" : "91ba50");
                var sticks = Part("sticks");
                for (int i = -1; i <= 1; i += 2)
                {
                    var hinge = Part(i > 0 ? "upper" : "lower", sticks);
                    hinge.Position = new(-16, 11, 2);
                    var stick = Food(hinge, Model(1), new(1, -1, i * 2), new(85, 85, 81), "a45638");
                    stick.Basis = Basis.LookingAt(new Vector3(15, -10, -2 - i * 1.5f), Vector3.Up).Scaled(Vector3.One * 82);
                }
                Bead(Part("grain", sticks), Vector3.Zero, 3.4f, ivory);
                break;
            case "gpu":
                Box(r, new(-3, 0, 0), new(34, 18, 4), "165e58");
                Box(r, new(17, -3, 0), new(6, 12, 4), "165e58");
                Box(Part("corner"), new(17, 6, 0), new(6, 6, 4), "49a480");
                Box(r, new(-2, -9, 0), new(23, 3, 2), gold);
                Box(r, new(-20, 1, 0), new(2, 22, 5), "93a9bb");
                for (int i = 0; i < 2; i++)
                {
                    var fan = Part("fan" + i);
                    fan.Position = new(-10 + i * 17, 0, 2);
                    Disc(fan, Vector3.Zero, 7.7f, 2, ink, true);
                    for (int k = 0; k < 4; k++) Box(fan, new(0, 0, 1.3f), new(2, 13, 1), "7e9bb5").Rotation = new(0, 0, k * .7854f);
                    Disc(fan, new(0, 0, 2), 2.6f, 1, mint, true);
                }
                for (int i = 0; i < 4; i++) Box(Part("spark" + i), Vector3.Zero, new(2, 3, 2), i % 2 == 0 ? gold : mint);
                break;
            case "phone":
                Box(r, Vector3.Zero, new(16, 28, 3), ink);
                Box(r, new(0, 0, 1.6f), new(14, 26, 1), "b687eb");
                Box(r, new(0, 0, -1.6f), new(14, 25, 1), mint);
                Disc(r, new(-4, 9, 2), 2.4f, 1.5f, ink, true);
                Disc(r, new(0, 9, 2), 1.3f, 1.5f, ivory, true);
                Box(r, new(0, -1, 2), new(5, 5, 1), ivory).Rotation = new(0, 0, .7854f);
                break;
            case "book":
                Box(r, Vector3.Zero, new(4, 28, 5), gold);
                for (int s = -1; s <= 1; s += 2)
                {
                    var cover = Part(s > 0 ? "left" : "right");
                    Box(cover, new(s * 11, 0, 0), new(22, 28, 2), "633784");
                    Box(cover, new(s * 11, 0, -2), new(20, 26, 2), ivory);
                    Box(cover, new(s * 11, 2, 1), new(7, 7, 1), gold).Rotation = new(0, 0, .7854f);
                    foreach (var y in new[] { -11, 11 }) Box(cover, new(s * 11, y, 1), new(20, 1, 1), gold);
                }
                var page = Part("page");
                page.Position = new(0, 0, -3.65f);
                Box(page, new(-8.6f, 0, 0), new(17.2f, 25, .65f), "fff8ec");
                break;
            case "cone":
                Food(r, Model(), new(0, -17, 0), Vector3.One * 79);
                Food(Part("scoop"), Model(1), new(0, 6, 0), Vector3.One * 78);
                break;
            case "biscuit":
                Food(r, Model(), new(0, 0, -3), Vector3.One * 133, cut: true).Rotation = new(Mathf.Pi / 2, 0, 0);
                break;
            case "donut":
                Food(r, Model(), new(0, 0, -4), Vector3.One * 105).Rotation = new(Mathf.Pi / 2, 0, 0);
                break;
            case "console":
                Box(r, Vector3.Zero, new(43, 18, 5), ink);
                Box(r, new(-17, 0, 0), new(9, 19, 6), "40cbd9");
                Box(r, new(17, 0, 0), new(9, 19, 6), "ff766a");
                for (int i = -2; i <= 2; i++) Box(r, new(i * 3, 2, 2.7f), new(1, 5, 1), "796594");
                break;
            case "mirror":
                Box(r, new(0, -13, 0), new(4, 12, 3), gold);
                Disc(r, Vector3.Zero, 12, 3, gold, true);
                Disc(r, new(0, 0, -2), 10, 1, "96effc", true);
                Disc(r, new(0, 0, 2), 10, 1, "cb689c", true);
                Box(r, new(0, 0, 3), new(7, 7, 1), ivory).Rotation = new(0, 0, .7854f);
                break;
            case "coins":
                for (int i = 0; i < 3; i++)
                {
                    var coin = Part("coin" + i);
                    Disc(coin, Vector3.Zero, 6, 2.8f, "d67e20");
                    Disc(coin, new(0, 1, 0), 5.7f, 2, "ffdb51");
                }
                break;
            case "gem":
            case "spell":
                var gem = Part("crystal");
                for (int i = -1; i <= 1; i += 2)
                    Shape(gem, new CylinderMesh { TopRadius = i > 0 ? 3 : 8, BottomRadius = i > 0 ? 8 : 0, Height = 8, RadialSegments = 5 },
                        new(0, i * 4, 0), i > 0 ? mint : "278cc9");
                for (int i = 0; i < 6; i++) Box(Part("star" + i), Vector3.Zero, new(2, 4, 2), i % 2 == 0 ? ivory : "5dfafa");
                break;
            default: throw new InvalidDataException();
        }
    }
}
