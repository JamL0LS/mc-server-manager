namespace ServerManager.Core;

public static class Versions
{
    /// <summary>NeoForge version -> Minecraft version. 21.1.77 -> 1.21.1, 21.0.5 -> 1.21, 26.1.0.5-beta -> 26.1, 26.1.2.3 -> 26.1.2.</summary>
    public static string NeoForgeToMc(string neo)
    {
        var p = neo.Split('-')[0].Split('.');
        if (p.Length >= 4) return p[2] == "0" ? $"{p[0]}.{p[1]}" : $"{p[0]}.{p[1]}.{p[2]}";
        if (p.Length == 3) return p[1] == "0" ? $"1.{p[0]}" : $"1.{p[0]}.{p[1]}";
        return "";
    }

    /// <summary>Fallback Java version when Mojang's metadata can't be reached.</summary>
    public static int GuessJava(string mc)
    {
        var p = mc.Split('.', '-', ' ');
        if (p[0] == "1" && p.Length > 1 && int.TryParse(p[1], out var minor))
        {
            int.TryParse(p.Length > 2 ? p[2] : "0", out var patch);
            if (minor > 20 || (minor == 20 && patch >= 5)) return 21;
            if (minor >= 17) return 17;
            return 8;
        }
        if (int.TryParse(p[0], out var year) && year >= 26) return 25;
        return 21;
    }

    /// <summary>Sorts version strings newest first by their numeric parts.</summary>
    public static int CompareDesc(string a, string b) => Compare(b, a);

    public static int Compare(string a, string b)
    {
        var pa = Parts(a); var pb = Parts(b);
        for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            int x = i < pa.Length ? pa[i] : 0, y = i < pb.Length ? pb[i] : 0;
            if (x != y) return x.CompareTo(y);
        }
        // "1.0" (release) sorts above "1.0-beta"
        return (b.Contains('-')).CompareTo(a.Contains('-'));
    }

    static int[] Parts(string v) =>
        v.Split('-')[0].Split('.').Select(s => int.TryParse(s, out var n) ? n : 0).ToArray();
}
