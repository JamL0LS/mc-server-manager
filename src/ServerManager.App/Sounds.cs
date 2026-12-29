using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using ServerManager.Core;

namespace ServerManager.App;

/// <summary>Every sound is made here from noise and simple waves; nothing is copied from the game. Each page sounds like its own block.</summary>
static class Sounds
{
    /// <summary>How a block sounds when touched: filter pitch and width, length, grains, body pitch, and the three notes of its page.</summary>
    record Block(double Freq, double Q, double Len, int Grains, double Body, double[] Notes, char Wave);

    static readonly Block[] Blocks =
    [
        new(2600, 1.1, .05, 3, 0, [659, 784, 988], 's'), new(700, 2.5, .06, 1, 92, [196, 233, 294], 's'), new(950, .9, .06, 2, 120, [220, 262, 330], 't'),
        new(1300, 1.6, .04, 1, 330, [523, 659, 784], 't'), new(1500, .7, .07, 2, 0, [392, 494, 587], 't'), new(1900, 3, .04, 1, 210, [370, 554, 740], 's'),
        new(1700, 2, .05, 2, 160, [330, 415, 494], 't'), new(2300, 4, .02, 1, 540, [440, 587, 740], 'q'), new(600, 2, .05, 1, 0, [349, 440, 523], 's'), new(3600, .6, .07, 2, 240, [294, 370, 440], 't'),
    ];

    public static readonly string[] Levels = ["Off", "Quiet", "Normal", "Loud"];
    static readonly double[] Gain = [0, .6, 1.3, 2.2];

    /// <summary>Hooks up sounds for every button, switch, list and text box in the app.</summary>
    public static void Attach()
    {
        Button.ClickEvent.AddClassHandler<Button>((b, _) =>
        {
            if (b.Classes.Contains("ownsound")) return;
            var text = b.Content as string ?? "";
            Play(b is ToggleButton t ? t.IsChecked == true ? "on" : "off"
                : text.StartsWith("Copy") ? "copy"
                : text.StartsWith("Delete") || text.StartsWith("Remove") || text.StartsWith("Reset the") || text is "Kick" or "Ban" ? "smash"
                : b.Classes.Contains("accent") ? "done" : "tap");
        });
        ComboBox.IsDropDownOpenProperty.Changed.AddClassHandler<ComboBox>((_, e) => Play(e.NewValue is true ? "open" : "close"));
        InputElement.TextInputEvent.AddClassHandler<TextBox>((_, _) => Play("type"), handledEventsToo: true);
    }

    static int _playing;

    public static void Play(string kind, int page = -1)
    {
        var gain = Gain[Math.Clamp(AppSettings.Current.Volume, 0, 3)];
        if (gain == 0 || !OperatingSystem.IsWindows()) return;
        if (page < 0) page = Array.IndexOf(Biome.All, Biome.Current);
        if (Interlocked.Increment(ref _playing) > 8) { Interlocked.Decrement(ref _playing); return; } // plenty is already sounding
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { WaveOut(Render(kind, page, gain)); }
            finally { Interlocked.Decrement(ref _playing); }
        });
    }

    public const int Rate = 44100;

    /// <summary>Makes one sound as 16-bit mono samples.</summary>
    public static short[] Render(string kind, int page, double gain)
    {
        var m = Blocks[page];
        var n = m.Notes;
        var rnd = Random.Shared;
        double R(double a, double b) => a + rnd.NextDouble() * (b - a);
        var vary = R(.97, 1.03);
        var buf = new double[(int)(Rate * 1.3)];
        var used = 0;

        // Volume jumps up in 4 ms and fades away, like a struck block.
        static double Env(double t, double vol, double len) => t < .004 ? .0001 * Math.Pow(vol / .0001, t / .004) : vol * Math.Pow(.0001 / vol, (t - .004) / (len - .004));
        void Tone(double f, double at, double len, double vol, char wave = 's', double to = 0)
        {
            if (wave == 'q') vol *= .4;
            f *= vary; to = to == 0 ? f : to * vary;
            int start = (int)(at * Rate), count = (int)(len * Rate);
            double phase = 0;
            for (int i = 0; i < count && start + i < buf.Length; i++)
            {
                var t = i / (double)Rate;
                phase += f * Math.Pow(to / f, Math.Min(1, t / (len * .7))) / Rate;
                var p = phase - Math.Floor(phase);
                var v = wave switch { 't' => 1 - 4 * Math.Abs(p - .5), 'q' => p < .5 ? 1 : -1, _ => Math.Sin(p * 2 * Math.PI) };
                buf[start + i] += v * Env(t, vol, len);
            }
            used = Math.Max(used, start + count);
        }
        void Noise(double f, double q, double at, double len, double vol, double to = 0)
        {
            f *= vary; if (to == 0) to = f;
            int start = (int)(at * Rate), count = (int)(len * Rate);
            double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            for (int i = 0; i < count && start + i < buf.Length; i++)
            {
                var t = i / (double)Rate;
                var w = 2 * Math.PI * f * Math.Pow(to / f, t / len) / Rate;
                var alpha = Math.Sin(w) / (2 * q);
                var x = rnd.NextDouble() * 2 - 1;
                var y = (alpha * x - alpha * x2 + 2 * Math.Cos(w) * y1 - (1 - alpha) * y2) / (1 + alpha); // band-pass filter
                (x2, x1, y2, y1) = (x1, x, y1, y);
                buf[start + i] += y * Env(t, vol, len);
            }
            used = Math.Max(used, start + count);
        }
        void Step(double at, double vol)
        {
            for (int i = 0; i < m.Grains; i++) Noise(m.Freq * R(.8, 1.25), m.Q, at + i * R(.012, .022), m.Len, vol * 1.5 / Math.Sqrt(m.Grains));
            if (m.Body > 0) Tone(m.Body * 1.35, at, .07, vol * .8, m.Wave == 'q' ? 't' : m.Wave, m.Body);
            if (page == Biome.Connect) Tone(R(320, 420), at, .07, vol, 's', R(800, 1000));
            if (page == Biome.Console) Tone(70, at, .16, vol * .9, 's', 48);
        }
        void Bell(double f, double at, double vol, double len = .5)
        {
            Tone(f, at, len, vol, m.Wave);
            Tone(f * 2, at, len * .5, vol * .25);
            if (page == Biome.Mods) Tone(f * 1.012, at, len, vol * .7);
        }

        switch (kind)
        {
            case "tab":
                for (int i = 0; i < 6; i++) Step(i * .05 + R(0, .012), .16 - i * .018);
                Bell(n[0], .05, .07, .7); Bell(n[2], .17, .07, .7);
                switch (page)
                {
                    case Biome.Today: Noise(700, .5, 0, .7, .05, 1500); break;
                    case Biome.Console: Tone(58, 0, .7, .22, 's', 40); break;
                    case Biome.Lag: for (int i = 0; i < 7; i++) Noise(R(1500, 4200), 5, R(.1, .75), .015, R(.08, .2)); break;
                    case Biome.Players: Tone(1047, .22, .3, .025); Tone(1319, .29, .3, .025); Tone(1568, .36, .3, .025); break;
                    case Biome.World: Tone(2100, .3, .06, .03, 's', 2900); Tone(2500, .4, .07, .03, 's', 2000); break;
                    case Biome.Mods: Tone(300, 0, .55, .05, 's', 900); break;
                    case Biome.Plugins: Tone(900, .1, .25, .05, 't', 1400); break;
                    case Biome.Events: Tone(1500, .2, .02, .1, 'q'); Tone(1100, .27, .02, .1, 'q'); break;
                    case Biome.Connect: Noise(400, .8, 0, .5, .12, 1300); break;
                    case Biome.Settings: Noise(4200, .6, 0, .4, .05, 2200); break;
                }
                break;
            case "pick": Step(0, .13); Bell(n[0], .015, .09, .22); break;
            case "on": Noise(2600, 3, 0, .018, .3); Bell(n[0], 0, .09, .12); Bell(n[2], .07, .11, .25); break;
            case "off": Noise(1900, 3, 0, .018, .3); Bell(n[2], 0, .09, .12); Bell(n[0], .07, .1, .22); break;
            case "open": Noise(500, 1.4, 0, .13, .22, 1500); Tone(170, 0, .1, .14, 't', 260); Step(.06, .08); break;
            case "close": Noise(1300, 1.4, 0, .1, .16, 450); Tone(230, .03, .09, .16, 't', 130); break;
            case "done": Step(0, .14); for (int i = 0; i < 4; i++) Bell(i < 3 ? n[i] : n[0] * 2, .03 + i * .055, .09, .32); break;
            case "copy": Noise(3000, 4, 0, .015, .3); Noise(3600, 4, .06, .015, .3); Bell(n[2], .06, .08, .25); break;
            case "send": Noise(2400, 2, 0, .02, 1.1); Tone(n[1], .01, .09, .3, 'q', n[1] * 1.5); break;
            case "type": Noise(R(2200, 3200), 2.5, 0, .016, .7); break;
            case "place": Step(0, .28); Tone(130, 0, .1, .22, 't', 80); break;
            case "smash": for (int i = 0; i < 5; i++) Noise(R(500, 1500), .8, i * .028, .07, .28 - i * .04); Tone(150, 0, .2, .25, 't', 55); break;
            case "start": for (int i = 0; i < 3; i++) Bell(n[i], i * .1, .11, .6); Tone(60, 0, .7, .2, 't', 130); break;
            case "stop": for (int i = 0; i < 3; i++) Bell(n[2 - i], i * .1, .1, .5); Tone(130, 0, .7, .2, 't', 45); break;
            default: Step(0, .2); break;
        }
        // Tanh keeps loud moments from crackling.
        return buf.Take(Math.Min(used, buf.Length)).Select(v => (short)(Math.Tanh(v * gain) * 32000)).ToArray();
    }

    // ---- Windows' own wave player, so no audio package is needed

    [StructLayout(LayoutKind.Sequential)]
    struct WaveFormat { public short Tag, Channels; public int Rate, BytesPerSecond; public short BlockAlign, Bits, Extra; }

    [StructLayout(LayoutKind.Sequential)]
    struct WaveHeader { public IntPtr Data; public int Length, Recorded; public IntPtr User; public int Flags, Loops; public IntPtr Next, Reserved; }

    [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr handle, int device, in WaveFormat format, IntPtr callback, IntPtr instance, int flags);
    [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr handle, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr handle, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr handle);
    [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr handle, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr handle);

    static void WaveOut(short[] samples)
    {
        var format = new WaveFormat { Tag = 1, Channels = 1, Rate = Rate, BytesPerSecond = Rate * 2, BlockAlign = 2, Bits = 16 };
        if (waveOutOpen(out var h, -1, format, 0, 0, 0) != 0) return; // no speakers: stay quiet
        var size = Marshal.SizeOf<WaveHeader>();
        var data = Marshal.AllocHGlobal(samples.Length * 2);
        var header = Marshal.AllocHGlobal(size);
        Marshal.Copy(samples, 0, data, samples.Length);
        Marshal.StructureToPtr(new WaveHeader { Data = data, Length = samples.Length * 2 }, header, false);
        if (waveOutPrepareHeader(h, header, size) == 0 && waveOutWrite(h, header, size) == 0)
            Thread.Sleep(samples.Length * 1000 / Rate + 150);
        waveOutReset(h); // hands the memory back before it's freed
        waveOutUnprepareHeader(h, header, size);
        waveOutClose(h);
        Marshal.FreeHGlobal(header);
        Marshal.FreeHGlobal(data);
    }
}
