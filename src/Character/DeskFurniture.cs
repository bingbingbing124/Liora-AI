using System;
using System.Collections.Generic;
using Godot;
using DesktopPet.Core;
using static DesktopPet.Character.PropModel;
using static DesktopPet.Character.MotionDynamics;
using static DesktopPet.Core.DeskSession;

namespace DesktopPet.Character;

// Local coordinates in reference pixels. The origin is on the ledge, below the chair.
internal sealed class DeskFurniture
{
    const string Plum = "493753", Rose = "ce657f", Cream = "fff0ce", Wood = "dd905b", Gold = "ffc265", Mint = "8af2da";
    public static readonly Vector3 Coaster = new(46, Top + 12, 63);
    public readonly Node3D Root = new() { Name = "WritingDesk", Visible = false };
    readonly Node3D chair = new(), table = new(), computer = new(), paper = new(), pen = new(), mouse = new();
    readonly Node3D screen, cursor, key, drawing = new(), text = new();
    readonly List<Node3D> lines = [];
    public readonly List<(Node3D Node, Vector3 Center, Vector3 Size)> Bounds = [];
    public Vector3 Mouse => mouse.Position;
    public Vector3 Nib => pen.Position;
    public float Display { get; private set; }
    public Vector3 PageEdge(float side) => paper.Transform * new Vector3(side * 24, 3, -3);
    public int Count => !Root.Visible ? 0 : (chair.Visible ? 1 : 0) + (table.Visible ? 1 : 0) +
        (computer.Visible ? 3 : 0) + (paper.Visible ? 1 : 0) + (pen.Visible ? 1 : 0);

    public DeskFurniture(Node parent)
    {
        parent.AddChild(Root);
        foreach (var n in new[] { chair, table, computer, paper, pen }) Root.AddChild(n);
        computer.AddChild(mouse);
        paper.AddChild(drawing);
        paper.AddChild(text);
        void Block(Node3D n, Vector3 center, Vector3 size, string color)
        {
            Box(n, center, size, color);
            Bounds.Add((n, center, size));
        }
        // Backless swivel stool, scalloped cushion and brass ferrules leave the tail free.
        Block(chair, new(0, Seat - 7, 16), new(67, 14, 57), Plum);
        Box(chair, new(0, Seat - 4, 16), new(68, 8, 58), Rose);
        Box(chair, new(0, Seat - 10, 16), new(68, 2, 58), Gold);
        foreach (int x in new[] { -1, 1 })
        {
            foreach (int z in new[] { -1, 1 })
            {
                Block(chair, new(x * 26, 34, 16 + z * 21), new(7, 68, 7), Plum);
                Box(chair, new(x * 26, 5, 16 + z * 21), new(8, 5, 8), Gold);
                Block(table, new(x * 61, 56, 91 + z * 34), new(8, 112, 8), Plum);
                Box(table, new(x * 61, 6, 91 + z * 34), new(9, 7, 9), Wood);
            }
            Block(table, new(x * 61, 19, 91), new(6, 6, 67), Wood);
        }
        Block(table, new(0, Top - 6, 91), new(144, 12, 88), Wood);
        Box(table, new(0, Top - 2, 91), new(145, 4, 89), "ffdda1");
        Box(table, new(0, Top - 10, 91), new(143, 4, 87), "925261");

        Block(computer, new(-19, Top + 2, 117), new(43, 4, 21), Plum);
        Block(computer, new(-19, Top + 11, 117), new(9, 20, 6), Rose);
        screen = new Node3D { Position = new(-19, Top + 40, 117), Rotation = new(0, -.22f, 0) };
        computer.AddChild(screen);
        Block(screen, default, new(81, 52, 7), Plum);
        Box(screen, new(0, 1, -3.7f), new(74, 43, 1), "245067");
        for (int i = 0; i < 6; i++)
            Box(screen, new(15 - i % 3 * 5, 16 - 5 * i, -4.5f), new(29 - i % 3 * 5, 2, .8f), i % 2 == 0 ? Mint : Cream);
        cursor = Box(screen, new(0, 0, -5), new(4, 3, 1), Gold);
        // Enamel badge on the back of the monitor.
        Box(screen, new(0, 0, 3.7f), new(75, 46, 1), "946186");
        Disc(screen, new(0, 0, 4.5f), 10, 1, Plum, true);
        Box(screen, new(0, 0, 5.4f), new(9, 9, 1), Gold).Rotation = new(0, 0, .785f);
        Box(screen, new(0, 0, 6), new(4, 4, 1), Cream).Rotation = new(0, 0, .785f);
        for (int i = 0; i < 3; i++) Bead(screen, new(29 - i * 5, -18, 4.8f), 1.5f, i == 0 ? Mint : Cream);
        Block(computer, new(0, Top + 2, 75), new(63, 4, 22), Plum);
        for (int row = 0; row < 3; row++)
            for (int col = -5; col <= 5; col++)
                Box(computer, new(col * 5.4f, Top + 4, 69 + row * 6), new(4.7f, 2, 5), col == -5 ? Rose : Cream);
        key = Box(computer, new(0, Top + 5, 76), new(5, 1, 5), Gold);
        Block(mouse, default, new(13, 7, 18), Rose);
        Box(mouse, new(0, 3, 0), new(12, 2, 15), Cream);
        Box(mouse, new(0, 4, 4), new(2, 2, 4), Plum);
        Disc(computer, Coaster - Vector3.Up * 11.5f, 12, 1, Rose);
        Bounds.Add((computer, Coaster - Vector3.Up * 11.5f, new(24, 1, 24)));

        Block(paper, default, new(54, 3, 42), Plum);
        Box(paper, new(0, 1.9f, 0), new(51, 1, 39), Cream);
        for (int i = 0; i < 5; i++)
            lines.Add(Box(text, new(2, 2.6f, 13 - i * 6), new(33 - i % 2 * 9, .4f, 1.4f), Plum));
        Disc(drawing, new(0, 2.6f, 0), 13, .6f, Gold);
        foreach (int s in new[] { -1, 1 })
        {
            Disc(drawing, new(6 * s, 3, 1), 1.8f, .7f, Plum);
            Box(drawing, new(9 * s, 3, 10), new(8, 1, 8), Gold).Rotation = new(0, .78f, 0);
            Disc(drawing, new(8 * s, 3, -3), 2, .7f, Rose);
        }
        Box(drawing, new(0, 3, -4), new(5, 1, 2), Plum);
        Block(pen, new(0, 14, 0), new(3, 28, 3), Rose);
        Box(pen, new(0, 2, 0), new(3, 4, 3), Plum);
        Box(pen, new(0, 25, 0), new(4, 4, 4), Gold);
    }

    public void Update(DeskSession d, Transform3D frame)
    {
        Root.Visible = true;
        Root.GlobalTransform = frame;
        float t = d.Time;
        bool office = d.Theme == DeskTheme.Office;
        float Part(float start, float end) => d.Beat switch
        {
            DeskBeat.Unpack => Smooth((t - start) / .54f),
            DeskBeat.Pack => 1 - Smooth((t - end) / .6f),
            _ => 1
        };
        static void Pop(Node3D node, float amount)
        {
            node.Visible = amount > .002f;
            if (node.Visible) node.Scale = Vector3.One * amount;
        }
        Pop(chair, Part(.08f, 1.58f));
        chair.Position = Vector3.Forward * (57 * (1 - Part(1.3f, .55f)));
        Pop(table, Part(.65f, 1));
        Pop(computer, office ? Part(1.34f, .38f) : 0);
        // Scale about the desktop, not through the floor.
        computer.Position = Vector3.Up * (Top * (1 - computer.Scale.Y));
        float m = d.Beat == DeskBeat.Mouse ? d.Accent : 0;
        mouse.Position = new(-46 + 4 * m * MathF.Sin(t * 4), Top + 4, 73 + 5 * m * MathF.Sin(t * 3));
        cursor.Position = new(-12 + 13 * m * MathF.Sin(t * 4), -6 + 10 * m * MathF.Cos(t * 3), -5);
        key.Visible = d.Beat == DeskBeat.Type;
        key.Position = new(MathF.Round(4 * MathF.Sin(t * 6)) * 5.4f, Top + 5, 75);
        if (office) { paper.Visible = pen.Visible = false; return; }
        bool paint = d.Theme == DeskTheme.Paint;
        float p = d.Beat is DeskBeat.Draw or DeskBeat.Write ? d.Phase : d.Beat == DeskBeat.Pack ? 1 : 0;
        Display = paint ? DailyMotion.Pulse(p, .62f, .76f, .92f, 1) : 0;
        Pop(paper, Part(1.34f, .38f));
        paper.Position = new(-4 * Display, Top + 2 + 31 * Display, 77 - 3 * Display);
        paper.Rotation = new(1.52f * Display, .88f * Display, 0);
        text.Visible = !paint;
        for (int i = 0; i < lines.Count; i++) lines[i].Visible = p >= .1f + i * .12f;
        Pop(drawing, paint ? Smooth(p / .58f) : 0);
        float stroke = Math.Clamp((p - .06f) / .6f, 0, .999f);
        pen.Position = new(15 - 30 * (stroke * 5 % 1), Top + 5, 90 - MathF.Floor(stroke * 5) * 6 + 2 * MathF.Sin(t * 13));
        pen.Rotation = new(-.37f, 0, .5f);
        Pop(pen, DailyMotion.Pulse(p, 0, .055f, .59f, .65f));
    }
}
