using System;
using System.Collections.Generic;
using System.Linq;

namespace DesktopPet.Character;

internal static class SourceRoles
{
    internal static Dictionary<string,int> Map(string[] names)
    {
        static string Key(string name) => new string(name.Split(':','|')[^1].Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray()).Replace("mixamorig","");
        string[] keys = names.Select(Key).ToArray();
        Dictionary<string,int> mapping = new();
        void Bind(string role, params string[] aliases)
        {
            foreach (var alias in aliases)
            {
                int index = Array.IndexOf(keys,alias);
                if (index < 0 || mapping.ContainsValue(index)) continue;
                mapping[role] = index;
                return;
            }
        }
        Bind("hips","hips","pelvis","hip"); Bind("spine","spine","spine01","spine1","abdomen");
        Bind("chest","chest","upperchest","spine03","spine2","spine02","spine1","thorax");
        Bind("neck","neck","neck01","neck1"); Bind("head","head","head01");
        foreach (string side in new[]{"L","R"})
        {
            string full = side=="L" ? "left" : "right", shortName = side.ToLowerInvariant();
            void Limb(string role, params string[] aliases) => Bind(role, aliases.SelectMany(a=>new[]{full+a, a+shortName,shortName+a,a+full}).ToArray());
            Limb("hand"+side+"0","upperarm","arm"); Limb("hand"+side+"1","forearm","lowerarm"); Limb("hand"+side+"2","hand","wrist");
            Limb("foot"+side+"0","upleg","upperleg","thigh"); Limb("foot"+side+"1","leg","lowerleg","shin","calf"); Limb("foot"+side+"2","foot","ankle");
        }
        return mapping;
    }
}
