namespace ServerManager.Core;

public record MotdPart(string Text, string Color, bool Bold, bool Italic, bool Underline, bool Strike);

/// <summary>Minecraft § formatting codes, for the MOTD preview.</summary>
public static class Motd
{
    public static readonly (char Code, string Name, string Hex)[] Colors =
    [
        ('0', "Black", "#000000"), ('1', "Dark blue", "#0000AA"), ('2', "Dark green", "#00AA00"), ('3', "Dark aqua", "#00AAAA"),
        ('4', "Dark red", "#AA0000"), ('5', "Purple", "#AA00AA"), ('6', "Gold", "#FFAA00"), ('7', "Gray", "#AAAAAA"),
        ('8', "Dark gray", "#555555"), ('9', "Blue", "#5555FF"), ('a', "Green", "#55FF55"), ('b', "Aqua", "#55FFFF"),
        ('c', "Red", "#FF5555"), ('d', "Pink", "#FF55FF"), ('e', "Yellow", "#FFFF55"), ('f', "White", "#FFFFFF"),
    ];

    public static List<MotdPart> Parse(string motd)
    {
        var parts = new List<MotdPart>();
        string color = "#AAAAAA"; // the server list shows plain MOTD text in gray
        bool b = false, i = false, u = false, s = false;
        var sb = new System.Text.StringBuilder();
        void Flush() { if (sb.Length > 0) { parts.Add(new(sb.ToString(), color, b, i, u, s)); sb.Clear(); } }
        for (int k = 0; k < motd.Length; k++)
        {
            if (motd[k] == '§' && k + 1 < motd.Length)
            {
                var c = char.ToLowerInvariant(motd[++k]);
                Flush();
                if (Colors.FirstOrDefault(x => x.Code == c) is { Hex: not null } col) { color = col.Hex; b = i = u = s = false; }
                else if (c == 'l') b = true;
                else if (c == 'o') i = true;
                else if (c == 'n') u = true;
                else if (c == 'm') s = true;
                else if (c == 'r') { color = "#AAAAAA"; b = i = u = s = false; }
                continue; // §k (obfuscated) and unknown codes are just hidden
            }
            sb.Append(motd[k]);
        }
        Flush();
        return parts;
    }
}
