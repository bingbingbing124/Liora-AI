using System;
using Godot;

namespace DesktopPet.Character;

internal sealed class LioraMaterials
{
    readonly LioraStyle style;
    readonly Shader normal = GD.Load<Shader>("res://shaders/liora.gdshader");
    public Shader Masked { get; }

    public LioraMaterials(LioraStyle style)
    {
        if (style.Ink is not ("original" or "purple" or "off") || style.DetailBias is < 0 or > 1)
            throw new ArgumentException("Check liora.ink (original/purple/off) and detailBias (0–1) in app_settings.json");
        this.style = style;
        Masked = new Shader { Code = "#define MASKED\n" + normal.Code };
    }

    public ShaderMaterial? Apply(MeshInstance3D node, int index, BaseMaterial3D source)
    {
        if (source.ResourceName == "Ink")
        {
            if (style.Ink == "off") node.Visible = false;
            if (style.Ink == "purple")
            {
                var ink = (BaseMaterial3D)source.Duplicate();
                ink.VertexColorUseAsAlbedo = false;
                ink.AlbedoColor = new Color("51465f");
                node.SetSurfaceOverrideMaterial(index, ink);
            }
            return null;
        }

        float bias = source.ResourceName switch
        {
            "Silver" or "Lilac" or "Iolite" or "WingFiligree" or "Embroidery" or "Cascades" or
            "Damask" or "Brocade" or "Court" or "Return" or "Streamer" or "Satin" or "Petal" or "Petals" => style.DetailBias,
            _ => 0
        };
        if (bias == 0 && !style.ColorGrade) return null;
        var material = new ShaderMaterial { Shader = normal };
        material.SetShaderParameter("base_color", source.AlbedoTexture);
        material.SetShaderParameter("use_vertex_color", source.VertexColorUseAsAlbedo);
        material.SetShaderParameter("detail_bias", bias);
        material.SetShaderParameter("color_grade", style.ColorGrade);
        node.SetSurfaceOverrideMaterial(index, material);
        return material;
    }
}
