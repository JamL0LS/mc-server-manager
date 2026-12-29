using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;

namespace ServerManager.App;

/// <summary>The app's movement: short, eased, and a new one always takes over from where the old one is.</summary>
static class Motion
{
    public static readonly Easing Out = new SplineEasing(.23, 1, .32, 1), InOut = new SplineEasing(.77, 0, .175, 1);
    static readonly ConditionalWeakTable<object, Dictionary<string, int>> Running = [];

    /// <summary>True when Windows' animations are turned off. The app then jumps to the end state.</summary>
    public static bool Off { get; } = OperatingSystem.IsWindows() && SystemParametersInfo(0x1042, 0, out var on, 0) && on == 0;

    /// <summary>Set for keyboard input, which should feel instant.</summary>
    public static bool Instant { get; set; }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    static extern bool SystemParametersInfo(uint action, uint param, out int value, uint flags);

    /// <summary>Calls step with 0 to 1 (eased) on every frame. Starting the same name again on the same owner replaces it.</summary>
    public static void Run(Visual host, object owner, string name, double ms, double delay, Easing ease, Action<double> step, Action? done = null)
    {
        var ids = Running.GetOrCreateValue(owner);
        var id = ids[name] = ids.GetValueOrDefault(name) + 1;
        var top = TopLevel.GetTopLevel(host);
        if (Off || Instant || top == null) { step(1); done?.Invoke(); return; }
        TimeSpan? start = null;
        void Frame(TimeSpan now)
        {
            if (ids[name] != id) return;
            start ??= now;
            var t = ((now - start.Value).TotalMilliseconds - delay) / ms;
            if (t >= 0) step(t >= 1 ? 1 : ease.Ease(t));
            if (t < 1) top.RequestAnimationFrame(Frame); else done?.Invoke();
        }
        top.RequestAnimationFrame(Frame);
    }

    public static void To(Visual host, AvaloniaObject o, StyledProperty<double> p, double to, double ms, double delay = 0, Easing? ease = null, Action? done = null)
    {
        var from = o.GetValue(p);
        Run(host, o, p.Name, ms, delay, ease ?? Out, t => o.SetValue(p, from + (to - from) * t), done);
    }

    public static void To(Visual host, SolidColorBrush b, Color to, double ms)
    {
        var f = b.Color;
        byte Mix(byte a, byte c, double t) => (byte)Math.Round(a + (c - a) * t);
        Run(host, b, "color", ms, 0, Out, t => b.Color = Color.FromArgb(Mix(f.A, to.A, t), Mix(f.R, to.R, t), Mix(f.G, to.G, t), Mix(f.B, to.B, t)));
    }
}
