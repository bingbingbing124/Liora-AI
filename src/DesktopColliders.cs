using System;
using System.Collections.Generic;
using Godot;
using DesktopPet.World;

namespace DesktopPet;

// Mirror analytical contacts in camera space for physics queries. Mouse input
// stays with the Layer 1 character/hull, never these transparent surfaces.
public sealed class DesktopColliders
{
    readonly StaticBody3D body = new() { CollisionLayer = 2, CollisionMask = 0, InputRayPickable = false };
    readonly List<CollisionShape3D> pool = [];
    public DesktopColliders(Node parent) => parent.AddChild(body);
    public void CenterOn(System.Numerics.Vector2 center) => body.Position = new(-center.X, center.Y, 0);
    public void Rebuild(DesktopTopology world)
    {
        int used = 0;
        foreach (var e in world.Ledges) Put(new(e.Span.Start + e.Span.Length / 2, -e.Y - .5f, 0), new(e.Span.Length, 1, 2));
        foreach (var e in world.Walls) Put(new(e.X + (e.Right ? -.5f : .5f), -e.Span.Start - e.Span.Length / 2, 0), new(1, e.Span.Length, 2));
        for (int i = used; i < pool.Count; i++) pool[i].Disabled = true;
        void Put(Vector3 position, Vector3 size)
        {
            if (used == pool.Count)
            {
                var shape = new CollisionShape3D { Shape = new BoxShape3D() };
                pool.Add(shape);
                body.AddChild(shape);
            }
            var item = pool[used++];
            item.Disabled = false;
            item.Position = position;
            ((BoxShape3D)item.Shape).Size = size;
        }
    }
}
