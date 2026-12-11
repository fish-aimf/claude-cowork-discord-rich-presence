using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Claude Cowork Discord Rich Presence")]
[assembly: AssemblyProduct("Claude Cowork Discord Rich Presence")]
[assembly: AssemblyDescription("Meme Discord Rich Presence with an ever-increasing token counter")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace ClaudeCoworkRpc
{
    static class App
    {
        public const string Name = "Claude Cowork Discord Rich Presence";
        public const string ClientId = "1580893613796368416";
        public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    }

    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--export-icon")
            {
                IconArt.SaveIco(args[1]);
                return 0;
            }

            bool first;
            using (var mutex = new Mutex(true, @"Local\ClaudeCoworkRPC.SingleInstance", out first))
            {
                if (!first)
                {
                    MessageBox.Show("It's already running. Look for the green bar-chart icon in the system tray.",
                        App.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 1;
                }
                try { SetProcessDPIAware(); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApp());
                GC.KeepAlive(mutex);
            }
            return 0;
        }
    }

    sealed class Settings
    {
        public double Tokens = 0;
        public double RatePerMinute = 10000;
        public int IntervalSeconds = 15;
        public bool Paused = false;
        public int ActivityType = 5;
        public string Details = "Claude Cowork";
        public string State = "{tokens} tokens consumed";
        public string RaisedState = "{tokens} tokens, weekly limit raised to {limit}";
        public string LargeImage = "logo";
        public string LargeText = "{bar} {pct} of weekly limit";
        public string SmallImage = "tokens";
        public string SmallText = "{thinking}";
        public int TimerMode = 1;
        public double WeeklyPct = 41;
        public double PctPerMinute = 1;
        public double PctStart = 41;
        public double WeeklyLimit = 20000000;
        public double LimitMultiplier = 2;
        public bool Compact = false;
        public int MemberList = 2;
        public string Button1Label = "Upgrade to Pro|Introducing Fable 6|New: Claude Duet|Claude Science is here|" +
            "Get Claude Code|Meet Claude Data|Try the free tier|Unlock Ultra Pro Max|You won't believe Fable 6";
        public string Button1Url = "https://claude.com/pricing";
        public string Button2Label = "";
        public string Button2Url = "";

        public bool IsNew { get; private set; }

        public static readonly string Dir = ResolveDir();
        public static readonly string FilePath = Path.Combine(Dir, "settings.ini");
        const BindingFlags FieldFlags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase;

        static string ResolveDir()
        {
            string custom = Environment.GetEnvironmentVariable("CLAUDE_COWORK_RPC_HOME");
            if (!string.IsNullOrEmpty(custom)) return custom;
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string dir = Path.Combine(appData, "ClaudeCoworkRPC");
            try
            {
                string legacy = Path.Combine(appData, "TokenMeterRPC", "settings.ini");
                string target = Path.Combine(dir, "settings.ini");
                if (!File.Exists(target) && File.Exists(legacy))
                {
                    Directory.CreateDirectory(dir);
                    File.Copy(legacy, target);
                }
            }
            catch { }
            return dir;
        }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) s.IsNew = true;
                else
                    foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        int eq = line.IndexOf('=');
                        if (eq <= 0 || line[0] == ';' || line[0] == '#') continue;
                        var f = typeof(Settings).GetField(line.Substring(0, eq).Trim(), FieldFlags);
                        if (f != null) s.Assign(f, line.Substring(eq + 1).Trim());
                    }
            }
            catch { }
            s.Sanitize();
            return s;
        }

        void Assign(FieldInfo f, string v)
        {
            if (f.FieldType == typeof(string)) { f.SetValue(this, v); return; }
            if (f.FieldType == typeof(bool))
            {
                bool b;
                if (bool.TryParse(v, out b)) f.SetValue(this, b);
                return;
            }
            double d;
            if (!double.TryParse(v, NumberStyles.Float, App.Inv, out d) || double.IsNaN(d) || double.IsInfinity(d)) return;
            if (f.FieldType == typeof(int)) f.SetValue(this, (int)Clamp(d, int.MinValue, int.MaxValue));
            else f.SetValue(this, d);
        }

        void Sanitize()
        {
            IntervalSeconds = Math.Max(5, Math.Min(3600, IntervalSeconds));
            if (ActivityType != 0 && ActivityType != 2 && ActivityType != 3 && ActivityType != 5) ActivityType = 5;
            if (TimerMode != 1 && TimerMode != 3) TimerMode = 1;
            if (MemberList < 0 || MemberList > 2) MemberList = 0;
            Tokens = Clamp(Tokens, 0, Meter.Max);
            RatePerMinute = Clamp(RatePerMinute, 0, Meter.Max);
            WeeklyPct = Clamp(WeeklyPct, 0, 100);
            PctPerMinute = Clamp(PctPerMinute, 0, 600);
            PctStart = Clamp(PctStart, 0, 99);
            WeeklyLimit = Clamp(WeeklyLimit, 1, Meter.Max);
            LimitMultiplier = Clamp(LimitMultiplier, 1, 1000);
        }

        static double Clamp(double v, double lo, double hi) { return v < lo ? lo : v > hi ? hi : v; }

        public void Save()
        {
            var sb = new StringBuilder(1024);
            sb.Append("; ").Append(App.Name).Append(" settings. Edit only while the app is closed.\r\n");
            sb.Append("; Placeholders: {tokens} {rate} {pct} {bar} {used} {limit} {thinking}. Separate button labels with | to rotate them.\r\n");
            foreach (var f in typeof(Settings).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                object v = f.GetValue(this);
                string text = v is double ? ((double)v).ToString("R", App.Inv)
                            : v is bool ? ((bool)v ? "true" : "false")
                            : Convert.ToString(v, App.Inv);
                sb.Append(f.Name).Append('=').Append((text ?? "").Replace('\r', ' ').Replace('\n', ' ')).Append("\r\n");
            }

            Directory.CreateDirectory(Dir);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
            try
            {
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
                else File.Move(tmp, FilePath);
            }
            catch
            {
                File.Copy(tmp, FilePath, true);
                File.Delete(tmp);
            }
        }
    }

    sealed class Meter
    {
        public const double Max = 9e15;
        readonly object gate = new object();
        double baseValue, rate;
        long baseTs;
        bool paused;

        public Meter(double value, double ratePerMinute, bool paused)
        {
            baseValue = value;
            rate = ratePerMinute;
            this.paused = paused;
            baseTs = Stopwatch.GetTimestamp();
        }

        public double Current { get { lock (gate) return Now(); } }
        public double Rate { get { lock (gate) return rate; } }
        public bool Paused { get { lock (gate) return paused; } }

        double Now()
        {
            if (paused || rate <= 0) return baseValue;
            double minutes = (Stopwatch.GetTimestamp() - baseTs) / (double)Stopwatch.Frequency / 60.0;
            return Math.Min(Max, baseValue + rate * minutes);
        }

        void Reanchor()
        {
            baseValue = Now();
            baseTs = Stopwatch.GetTimestamp();
        }

        public void SetRate(double r) { lock (gate) { Reanchor(); rate = r; } }
        public void SetPaused(bool p) { lock (gate) { Reanchor(); paused = p; } }
        public void Set(double v) { lock (gate) { baseValue = v; baseTs = Stopwatch.GetTimestamp(); } }
    }

    sealed class AppState
    {
        public volatile Settings Cfg;
        public readonly Meter Tokens;
        public readonly Meter Pct;
        readonly object gate = new object();

        public AppState()
        {
            Cfg = Settings.Load();
            Tokens = new Meter(Cfg.Tokens, Cfg.RatePerMinute, Cfg.Paused);
            Pct = new Meter(Cfg.WeeklyPct, Cfg.PctPerMinute, Cfg.Paused);
        }

        public double WeeklyPct(out int raises)
        {
            raises = 0;
            double p;
            lock (gate)
            {
                var cfg = Cfg;
                p = Pct.Current;
                if (p >= 100)
                {
                    double span = 100 - cfg.PctStart;
                    double over = p - 100;
                    raises = 1 + (int)Math.Min(1000, Math.Floor(over / span));
                    p = cfg.PctStart + over % span;
                    Pct.Set(p);
                    cfg.WeeklyLimit = Math.Min(Meter.Max, cfg.WeeklyLimit * Math.Pow(cfg.LimitMultiplier, raises));
                }
            }
            if (raises > 0) Persist();
            return p;
        }

        public void SetWeeklyPct(double p)
        {
            p = Math.Max(0, Math.Min(99, p));
            lock (gate)
            {
                Pct.Set(p);
                Cfg.PctStart = p;
            }
        }

        public void SetPaused(bool paused)
        {
            Tokens.SetPaused(paused);
            Pct.SetPaused(paused);
        }

        public void ResetToDefaults()
        {
            lock (gate)
            {
                var d = new Settings();
                d.Tokens = Tokens.Current;
                Tokens.SetPaused(false);
                Tokens.SetRate(d.RatePerMinute);
                Pct.SetPaused(false);
                Pct.Set(d.WeeklyPct);
                Pct.SetRate(d.PctPerMinute);
                Cfg = d;
            }
            Persist();
        }

        public void Persist()
        {
            lock (gate)
            {
                try
                {
                    var cfg = Cfg;
                    cfg.Tokens = Tokens.Current;
                    cfg.RatePerMinute = Tokens.Rate;
                    cfg.Paused = Tokens.Paused;
                    cfg.WeeklyPct = Math.Min(100, Pct.Current);
                    cfg.PctPerMinute = Pct.Rate;
                    cfg.Save();
                }
                catch { }
            }
        }
    }

    static class Fmt
    {
        static readonly string[] Suffix = { "K", "M", "B", "T", "Qa" };

        public static string Num(double v, bool compact)
        {
            v = v > 0 ? Math.Floor(v) : 0;
            if (!compact || v < 10000) return v.ToString("N0", App.Inv);
            int i = -1;
            while (v >= 999.5 && i < Suffix.Length - 1) { v /= 1000; i++; }
            return v.ToString(v < 10 ? "0.00" : v < 100 ? "0.0" : "0", App.Inv) + Suffix[i];
        }

        public static string Dec(double v)
        {
            return v.ToString("0.###", App.Inv);
        }

        public static bool TryParseAmount(string s, out double v)
        {
            v = 0;
            if (s == null) return false;
            s = s.Trim().Replace(",", "").Replace("_", "").Replace(" ", "").Replace("%", "").Replace("$", "").ToLowerInvariant();
            double mul = 1;
            if (s.EndsWith("k")) mul = 1e3;
            else if (s.EndsWith("m")) mul = 1e6;
            else if (s.EndsWith("b")) mul = 1e9;
            else if (s.EndsWith("t")) mul = 1e12;
            if (mul != 1) s = s.Substring(0, s.Length - 1);
            double d;
            if (!double.TryParse(s, NumberStyles.Float, App.Inv, out d)) return false;
            v = d * mul;
            return !double.IsNaN(v) && !double.IsInfinity(v) && v >= 0 && v <= Meter.Max;
        }
    }

    static class Json
    {
        static readonly Regex MessageRx = new Regex("\"message\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Compiled);

        public static string Esc(string s)
        {
            var sb = new StringBuilder(s.Length + 8);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        public static void Prop(StringBuilder sb, string key, string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            if (sb[sb.Length - 1] != '{') sb.Append(',');
            sb.Append('"').Append(key).Append("\":\"").Append(Esc(value)).Append('"');
        }

        public static string Message(string body)
        {
            var m = MessageRx.Match(body ?? "");
            return m.Success ? Regex.Unescape(m.Groups[1].Value) : null;
        }
    }

    sealed class DiscordIpc
    {
        const int OpHandshake = 0, OpFrame = 1, OpClose = 2, OpPing = 3, OpPong = 4;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool WaitNamedPipe(string name, uint timeoutMs);

        readonly object writeLock = new object();
        readonly int pid = Process.GetCurrentProcess().Id;
        NamedPipeClientStream pipe;
        volatile bool connected;
        long nonce;

        public volatile string LastError;
        public volatile string ActivityError;
        public event Action Disconnected;

        public bool Connected { get { return connected; } }

        struct Frame
        {
            public int Op;
            public string Body;
            public Frame(int op, string body) { Op = op; Body = body; }
        }

        public bool Connect(string clientId)
        {
            Close();
            bool anyPipe = false;
            for (int i = 0; i < 10; i++)
            {
                string name = "discord-ipc-" + i;
                if (!WaitNamedPipe(@"\\.\pipe\" + name, 1) && Marshal.GetLastWin32Error() == 2) continue;
                anyPipe = true;

                var p = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
                try { p.Connect(1000); }
                catch { p.Dispose(); continue; }

                lock (writeLock) pipe = p;
                try
                {
                    Write(OpHandshake, "{\"v\":1,\"client_id\":\"" + Json.Esc(clientId) + "\"}");
                    var ready = ReadFrameAsync(p);
                    if (!ready.Wait(5000)) throw new IOException("Discord did not answer.");
                    Frame f = ready.Result;
                    if (f.Op != OpFrame || f.Body.IndexOf("\"READY\"", StringComparison.Ordinal) < 0)
                    {
                        LastError = Json.Message(f.Body) ?? "Discord refused the connection.";
                        Close();
                        return false;
                    }
                    LastError = null;
                    ActivityError = null;
                    connected = true;
                    ReadLoop(p);
                    return true;
                }
                catch (Exception ex)
                {
                    var inner = ex is AggregateException && ex.InnerException != null ? ex.InnerException : ex;
                    LastError = inner.Message;
                    Close();
                }
            }
            if (!anyPipe) LastError = "Discord desktop app not running";
            return false;
        }

        public bool SetActivity(string activityJson)
        {
            var sb = new StringBuilder(640);
            sb.Append("{\"cmd\":\"SET_ACTIVITY\",\"args\":{\"pid\":").Append(pid);
            if (activityJson != null) sb.Append(",\"activity\":").Append(activityJson);
            sb.Append("},\"nonce\":\"").Append(Interlocked.Increment(ref nonce)).Append("\"}");
            try
            {
                Write(OpFrame, sb.ToString());
                return true;
            }
            catch
            {
                Close();
                return false;
            }
        }

        void Write(int op, string json)
        {
            byte[] body = Encoding.UTF8.GetBytes(json);
            byte[] frame = new byte[8 + body.Length];
            Buffer.BlockCopy(BitConverter.GetBytes(op), 0, frame, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(body.Length), 0, frame, 4, 4);
            Buffer.BlockCopy(body, 0, frame, 8, body.Length);
            lock (writeLock)
            {
                if (pipe == null) throw new IOException("Not connected.");
                pipe.Write(frame, 0, frame.Length);
                pipe.Flush();
            }
        }

        async void ReadLoop(NamedPipeClientStream p)
        {
            try
            {
                while (true)
                {
                    Frame f = await ReadFrameAsync(p).ConfigureAwait(false);
                    if (f.Op == OpPing) { Write(OpPong, f.Body); continue; }
                    if (f.Op == OpClose) { LastError = Json.Message(f.Body) ?? "Discord closed the connection."; break; }
                    if (f.Op == OpFrame && f.Body.IndexOf("\"SET_ACTIVITY\"", StringComparison.Ordinal) >= 0)
                        ActivityError = f.Body.IndexOf("\"evt\":\"ERROR\"", StringComparison.Ordinal) >= 0
                            ? (Json.Message(f.Body) ?? "Discord rejected the status.") : null;
                }
            }
            catch { }

            bool current;
            lock (writeLock) current = pipe == p;
            if (!current) return;
            Close();
            var h = Disconnected;
            if (h != null) h();
        }

        static async Task<Frame> ReadFrameAsync(Stream s)
        {
            byte[] head = await ReadExactAsync(s, 8).ConfigureAwait(false);
            int op = BitConverter.ToInt32(head, 0);
            int len = BitConverter.ToInt32(head, 4);
            if (len < 0 || len > (1 << 20)) throw new IOException("Bad frame from Discord.");
            byte[] body = len == 0 ? new byte[0] : await ReadExactAsync(s, len).ConfigureAwait(false);
            return new Frame(op, Encoding.UTF8.GetString(body));
        }

        static async Task<byte[]> ReadExactAsync(Stream s, int n)
        {
            byte[] buf = new byte[n];
            int off = 0;
            while (off < n)
            {
                int r = await s.ReadAsync(buf, off, n - off).ConfigureAwait(false);
                if (r <= 0) throw new EndOfStreamException();
                off += r;
            }
            return buf;
        }

        public void Close()
        {
            NamedPipeClientStream p;
            lock (writeLock)
            {
                p = pipe;
                pipe = null;
                connected = false;
            }
            if (p != null) { try { p.Dispose(); } catch { } }
        }
    }

    sealed class RpcService : IDisposable
    {
        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        static readonly string[] ThinkingWords = (
            "Accomplishing|Actioning|Actualizing|Architecting|Baking|Beaming|Beboppin'|Befuddling|Billowing|Blanching|" +
            "Bloviating|Boogieing|Boondoggling|Booping|Bootstrapping|Brewing|Bunning|Burrowing|Calculating|Canoodling|" +
            "Caramelizing|Cascading|Catapulting|Cerebrating|Channeling|Channelling|Choreographing|Churning|Clauding|Coalescing|" +
            "Cogitating|Combobulating|Composing|Computing|Concocting|Considering|Contemplating|Cooking|Crafting|Creating|" +
            "Crunching|Crystallizing|Cultivating|Deciphering|Deliberating|Determining|Dilly-dallying|Discombobulating|Doing|Doodling|" +
            "Drizzling|Ebbing|Effecting|Elucidating|Embellishing|Enchanting|Envisioning|Evaporating|Fermenting|Fiddle-faddling|" +
            "Finagling|Flamb~ing|Flibbertigibbeting|Flowing|Flummoxing|Fluttering|Forging|Forming|Frolicking|Frosting|" +
            "Gallivanting|Galloping|Garnishing|Generating|Gesticulating|Germinating|Gitifying|Grooving|Gusting|Harmonizing|" +
            "Hashing|Hatching|Herding|Honking|Hullaballooing|Hyperspacing|Ideating|Imagining|Improvising|Incubating|" +
            "Inferring|Infusing|Ionizing|Jitterbugging|Julienning|Kneading|Leavening|Levitating|Lollygagging|Manifesting|" +
            "Marinating|Meandering|Metamorphosing|Misting|Moonwalking|Moseying|Mulling|Mustering|Musing|Nebulizing|" +
            "Nesting|Newspapering|Noodling|Nucleating|Orbiting|Orchestrating|Osmosing|Perambulating|Percolating|Perusing|" +
            "Philosophising|Photosynthesizing|Pollinating|Pondering|Pontificating|Pouncing|Precipitating|Prestidigitating|Processing|Proofing|" +
            "Propagating|Puttering|Puzzling|Quantumizing|Razzle-dazzling|Razzmatazzing|Recombobulating|Reticulating|Roosting|Ruminating|" +
            "Saut~ing|Scampering|Schlepping|Scurrying|Seasoning|Shenaniganing|Shimmying|Simmering|Skedaddling|Sketching|" +
            "Slithering|Smooshing|Sock-hopping|Spelunking|Spinning|Sprouting|Stewing|Sublimating|Swirling|Swooping|" +
            "Symbioting|Synthesizing|Tempering|Thinking|Thundering|Tinkering|Tomfoolering|Topsy-turvying|Transfiguring|Transmuting|" +
            "Twisting|Undulating|Unfurling|Unravelling|Vibing|Waddling|Wandering|Warping|Whatchamacalliting|Whirlpooling|" +
            "Whirring|Whisking|Wibbling|Working|Wrangling|Zesting|Zigzagging")
            .Replace('~', (char)0xE9)
            .Split('|');

        readonly AppState app;
        readonly DiscordIpc ipc = new DiscordIpc();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly Thread thread;
        readonly long startUnix = UnixNow();
        readonly Random rng = new Random();
        volatile bool stopping, reconnect;
        volatile string status = "Connecting...";
        int lastWord = -1, rotation = -1;
        string fTokens, fRate, fPct, fUsed, fLimit, fBar, fThinking;

        public RpcService(AppState app)
        {
            this.app = app;
            ipc.Disconnected += delegate { wake.Set(); };
            thread = new Thread(Run) { IsBackground = true, Name = "Discord RPC", Priority = ThreadPriority.BelowNormal };
        }

        public string Status
        {
            get
            {
                string err = ipc.ActivityError;
                return ipc.Connected && err != null ? "Connected, but Discord says: " + err : status;
            }
        }

        public void Start() { thread.Start(); }
        public void Poke() { wake.Set(); }
        public void Reconnect() { reconnect = true; wake.Set(); }

        static long UnixNow() { return (long)(DateTime.UtcNow - Epoch).TotalSeconds; }

        void Run()
        {
            string lastSent = null;
            long lastSave = Stopwatch.GetTimestamp();

            while (!stopping)
            {
                var cfg = app.Cfg;
                if (reconnect) { reconnect = false; ipc.Close(); }

                if (!ipc.Connected)
                {
                    lastSent = null;
                    status = ipc.Connect(App.ClientId) ? "Connected" : (ipc.LastError ?? "Discord not found") + " (retrying)";
                }

                if (ipc.Connected)
                {
                    string activity = BuildActivity(cfg);
                    if (activity != lastSent)
                    {
                        if (ipc.SetActivity(activity)) lastSent = activity;
                        else status = "Disconnected (retrying)";
                    }
                }

                long now = Stopwatch.GetTimestamp();
                if (now - lastSave > Stopwatch.Frequency * 60)
                {
                    app.Persist();
                    lastSave = now;
                }

                int wait = ipc.Connected ? cfg.IntervalSeconds : Math.Min(cfg.IntervalSeconds, 10);
                wake.WaitOne(Math.Max(5, wait) * 1000);
            }

            if (ipc.Connected) ipc.SetActivity(null);
            ipc.Close();
        }

        string BuildActivity(Settings cfg)
        {
            int raises;
            double pct = app.WeeklyPct(out raises);
            rotation++;

            fTokens = Fmt.Num(app.Tokens.Current, cfg.Compact);
            fRate = Fmt.Num(app.Tokens.Rate, cfg.Compact);
            fPct = ((int)pct).ToString(App.Inv) + "%";
            fUsed = Fmt.Num(pct / 100.0 * cfg.WeeklyLimit, cfg.Compact);
            fLimit = Fmt.Num(cfg.WeeklyLimit, cfg.Compact);
            fBar = TextBar(pct);
            fThinking = NextThinkingWord();

            var sb = new StringBuilder(640);
            sb.Append("{\"type\":").Append(cfg.ActivityType);
            Json.Prop(sb, "details", Fill(cfg.Details));
            Json.Prop(sb, "state", Fill(raises > 0 && !string.IsNullOrWhiteSpace(cfg.RaisedState) ? cfg.RaisedState : cfg.State));
            if (cfg.MemberList != 0) sb.Append(",\"status_display_type\":").Append(cfg.MemberList);

            long start = startUnix, end = 0;
            double pctRate = app.Pct.Rate;
            if (cfg.TimerMode == 3 && pctRate > 0 && !app.Pct.Paused)
            {
                start = UnixNow() - (long)Math.Round(pct * 60.0 / pctRate);
                end = start + Math.Max(1L, (long)Math.Round(6000.0 / pctRate));
            }
            sb.Append(",\"timestamps\":{\"start\":").Append(start);
            if (end > 0) sb.Append(",\"end\":").Append(end);
            sb.Append('}');

            string large = (cfg.LargeImage ?? "").Trim(), small = (cfg.SmallImage ?? "").Trim();
            if (large.Length > 0 || small.Length > 0)
            {
                sb.Append(",\"assets\":{");
                if (large.Length > 0)
                {
                    Json.Prop(sb, "large_image", large);
                    Json.Prop(sb, "large_text", Fill(cfg.LargeText));
                }
                if (small.Length > 0)
                {
                    Json.Prop(sb, "small_image", small);
                    Json.Prop(sb, "small_text", Fill(cfg.SmallText));
                }
                sb.Append('}');
            }

            int buttons = 0;
            AppendButton(sb, cfg.Button1Label, cfg.Button1Url, ref buttons);
            AppendButton(sb, cfg.Button2Label, cfg.Button2Url, ref buttons);
            if (buttons > 0) sb.Append(']');

            sb.Append(",\"instance\":false}");
            return sb.ToString();
        }

        static string TextBar(double pct)
        {
            int filled = (int)Math.Round(Math.Max(0, Math.Min(100, pct)) / 10.0);
            return new string((char)0x25B0, filled) + new string((char)0x25B1, 10 - filled);
        }

        string NextThinkingWord()
        {
            int i;
            do { i = rng.Next(ThinkingWords.Length); } while (i == lastWord);
            lastWord = i;
            return ThinkingWords[i] + "...";
        }

        void AppendButton(StringBuilder sb, string label, string url, ref int count)
        {
            if (label != null && label.IndexOf('|') >= 0)
            {
                var options = label.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
                label = options.Length == 0 ? null : options[rotation % options.Length];
            }
            label = Fill(label);
            url = (url ?? "").Trim();
            if (label == null || !IsWebUrl(url) || url.Length > 512) return;
            if (label.Length > 32) label = label.Substring(0, 32);
            sb.Append(count == 0 ? ",\"buttons\":[" : ",");
            sb.Append("{\"label\":\"").Append(Json.Esc(label)).Append("\",\"url\":\"").Append(Json.Esc(url)).Append("\"}");
            count++;
        }

        public static bool IsWebUrl(string url)
        {
            Uri u;
            return Uri.TryCreate(url, UriKind.Absolute, out u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp);
        }

        string Fill(string template)
        {
            if (string.IsNullOrWhiteSpace(template)) return null;
            string s = template.Trim();
            if (s.IndexOf('{') >= 0)
                s = s.Replace("{tokens}", fTokens).Replace("{rate}", fRate).Replace("{pct}", fPct)
                     .Replace("{bar}", fBar).Replace("{used}", fUsed).Replace("{limit}", fLimit)
                     .Replace("{thinking}", fThinking);
            if (s.Length > 128) s = s.Substring(0, 127) + (char)0x2026;
            if (s.Length < 2) s = s.PadRight(2, (char)0x2800);
            return s;
        }

        public void Dispose()
        {
            stopping = true;
            wake.Set();
            if (thread.IsAlive) thread.Join(3000);
        }
    }

    sealed class TrayApp : ApplicationContext
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunValue = "ClaudeCoworkRPC";
        const string LegacyRunValue = "TokenMeterRPC";
        const string Placeholders = "Placeholders: {tokens} {rate} {pct} {bar} {used} {limit} {thinking}";

        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);

        readonly AppState app;
        readonly RpcService rpc;
        readonly NotifyIcon tray;
        readonly ContextMenuStrip menu;
        readonly Icon icon;
        readonly List<Action> refreshers = new List<Action>();
        ToolStripMenuItem miStatus, miTokens, miWeekly;
        string lastTip;
        bool exiting;

        public TrayApp()
        {
            app = new AppState();
            rpc = new RpcService(app);
            icon = IconArt.CreateIcon(SystemInformation.SmallIconSize.Width);
            menu = new ContextMenuStrip();
            BuildMenu();

            tray = new NotifyIcon { Icon = icon, Text = App.Name, ContextMenuStrip = menu, Visible = true };
            tray.MouseMove += delegate { UpdateTooltip(); };
            tray.MouseClick += (s, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                var show = typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic);
                if (show != null) show.Invoke(tray, null);
            };

            rpc.Start();
            RefreshStartupEntry();
            SystemEvents.SessionEnding += OnSessionEnding;

            if (app.Cfg.IsNew)
            {
                app.Persist();
                tray.ShowBalloonTip(5000, App.Name, "Running in the tray (green bar-chart icon). Right-click it for settings.", ToolTipIcon.Info);
            }

            var trim = new System.Windows.Forms.Timer { Interval = 4000 };
            trim.Tick += delegate { trim.Stop(); trim.Dispose(); Trim(); };
            trim.Start();
        }

        void BuildMenu()
        {
            var root = menu.Items;
            var title = Item(root, App.Name, null);
            title.Enabled = false;
            title.Font = new Font(menu.Font, FontStyle.Bold);
            miStatus = Info(root);
            miTokens = Info(root);
            miWeekly = Info(root);
            Sep(root);

            var tokens = Sub(root, "Tokens");
            Item(tokens, "Set current tokens...", delegate
            {
                AskNumber("Current tokens", "Set the token total.\nAccepts 1234567, 1,234,567, 50k, 1.5M, 2B.",
                    Fmt.Num(app.Tokens.Current, false), v => { app.Tokens.Set(v); return true; });
            });
            Item(tokens, "Set tokens per minute...", delegate
            {
                AskNumber("Tokens per minute", "How many tokens are added every minute (e.g. 10000, 10k, 1.5M).\n0 freezes the counter.",
                    Fmt.Num(app.Tokens.Rate, false), v => { app.Tokens.SetRate(v); return true; });
            });
            Item(tokens, "Reset tokens to 0", delegate
            {
                if (Confirm("Reset the token counter to 0?")) { app.Tokens.Set(0); Changed(); }
            });

            var weekly = Sub(root, "Weekly limit");
            Item(weekly, "Set current %...", delegate
            {
                AskNumber("Weekly limit %", "Current % of the weekly limit (0-99).\nAfter every limit raise the % drops back to this number.",
                    ((int)Math.Min(99, app.Pct.Current)).ToString(App.Inv), v =>
                    {
                        if (v >= 100) return false;
                        app.SetWeeklyPct(v);
                        return true;
                    });
            });
            Item(weekly, "Set % per minute...", delegate
            {
                AskNumber("Weekly % per minute", "How many % points the weekly limit climbs per minute (e.g. 1, 0.5, 4).\n4 %/min = +1% every 15 s update.",
                    Fmt.Dec(app.Pct.Rate), v =>
                    {
                        if (v > 600) return false;
                        app.Pct.SetRate(v);
                        return true;
                    });
            });
            Sep(weekly);
            Item(weekly, "Set limit size...", delegate
            {
                AskNumber("Weekly limit size", "The weekly limit in tokens (e.g. 20M). It grows every time the % reaches 100%.",
                    Fmt.Num(app.Cfg.WeeklyLimit, false), v =>
                    {
                        if (v < 1) return false;
                        app.Cfg.WeeklyLimit = v;
                        return true;
                    });
            });
            Item(weekly, "Set growth at 100%...", delegate
            {
                AskNumber("Limit growth", "How much bigger the limit gets each time 100% is reached (2 = doubles).",
                    Fmt.Dec(app.Cfg.LimitMultiplier), v =>
                    {
                        if (v < 1 || v > 1000) return false;
                        app.Cfg.LimitMultiplier = v;
                        return true;
                    });
            });
            Item(weekly, "Message when the limit grows...", delegate
            {
                AskText("Limit raised message", "Replaces line 2 for one update when 100% is reached. Leave empty to skip.",
                    app.Cfg.RaisedState, v => app.Cfg.RaisedState = v);
            });

            Check(root, "Pause counters", () => app.Tokens.Paused, v => app.SetPaused(v));
            Sep(root);

            var look = Sub(root, "Appearance");
            Item(look, "Line 1...", delegate { AskText("Line 1", "First line under the app name.", app.Cfg.Details, v => app.Cfg.Details = v); });
            Item(look, "Line 2...", delegate { AskText("Line 2", "Second line.", app.Cfg.State, v => app.Cfg.State = v); });
            Item(look, "Line 3 / large logo hover...", delegate
            {
                AskText("Line 3 / large logo hover", "Shown as line 3 with Competing or Listening, and when hovering the large logo.",
                    app.Cfg.LargeText, v => app.Cfg.LargeText = v);
            });
            Item(look, "Small icon hover...", delegate
            {
                AskText("Small icon hover", "Shown when hovering the small icon. {thinking} = a random word every update.",
                    app.Cfg.SmallText, v => app.Cfg.SmallText = v);
            });
            Sep(look);
            Item(look, "Large image...", delegate
            {
                AskText("Large image", "Art asset name from the Discord Developer Portal, or an https:// image link. Empty = no image.",
                    app.Cfg.LargeImage, v => app.Cfg.LargeImage = v);
            });
            Item(look, "Small image...", delegate
            {
                AskText("Small image", "Art asset name from the Discord Developer Portal, or an https:// image link. Empty = no image.",
                    app.Cfg.SmallImage, v => app.Cfg.SmallImage = v);
            });
            Sep(look);
            var verb = Sub(look, "Activity type");
            Choice(verb, "Competing in (3 lines)", () => app.Cfg.ActivityType, v => app.Cfg.ActivityType = v, 5);
            Choice(verb, "Playing", () => app.Cfg.ActivityType, v => app.Cfg.ActivityType = v, 0);
            Choice(verb, "Watching", () => app.Cfg.ActivityType, v => app.Cfg.ActivityType = v, 3);
            Choice(verb, "Listening to", () => app.Cfg.ActivityType, v => app.Cfg.ActivityType = v, 2);
            var timer = Sub(look, "Timer");
            Choice(timer, "Time elapsed", () => app.Cfg.TimerMode, v => app.Cfg.TimerMode = v, 1);
            Choice(timer, "Weekly limit % bar", () => app.Cfg.TimerMode, v => app.Cfg.TimerMode = v, 3);
            var member = Sub(look, "Member list shows");
            Choice(member, "Line 1", () => app.Cfg.MemberList, v => app.Cfg.MemberList = v, 2);
            Choice(member, "Line 2", () => app.Cfg.MemberList, v => app.Cfg.MemberList = v, 1);
            Choice(member, "App name", () => app.Cfg.MemberList, v => app.Cfg.MemberList = v, 0);
            Check(look, "Short numbers (12.3M)", () => app.Cfg.Compact, v => app.Cfg.Compact = v);

            var buttons = Sub(root, "Buttons");
            Item(buttons, "Button 1 text...", delegate { AskButtonText("Button 1 text", app.Cfg.Button1Label, v => app.Cfg.Button1Label = v); });
            Item(buttons, "Button 1 link...", delegate { AskUrl("Button 1 link", app.Cfg.Button1Url, v => app.Cfg.Button1Url = v); });
            Sep(buttons);
            Item(buttons, "Button 2 text...", delegate { AskButtonText("Button 2 text", app.Cfg.Button2Label, v => app.Cfg.Button2Label = v); });
            Item(buttons, "Button 2 link...", delegate { AskUrl("Button 2 link", app.Cfg.Button2Url, v => app.Cfg.Button2Url = v); });
            Sep(buttons);
            Info(buttons).Text = "Discord hides your own buttons; others see them";

            var every = Sub(root, "Update every");
            foreach (int sec in new[] { 5, 15, 30, 60, 300 })
                Choice(every, IntervalLabel(sec) + (sec == 15 ? " (recommended)" : ""), () => app.Cfg.IntervalSeconds, v => app.Cfg.IntervalSeconds = v, sec);
            Item(every, "Custom...", delegate
            {
                AskNumber("Update interval", "Seconds between Discord updates (5-3600). Discord limits faster updates.",
                    app.Cfg.IntervalSeconds.ToString(App.Inv), v =>
                    {
                        if (v < 5 || v > 3600) return false;
                        app.Cfg.IntervalSeconds = (int)Math.Round(v);
                        return true;
                    });
            });
            Sep(root);

            Check(root, "Start with Windows", IsStartupEnabled, SetStartup);
            Item(root, "Reconnect to Discord", delegate { rpc.Reconnect(); });
            Item(root, "Open settings folder", delegate
            {
                Directory.CreateDirectory(Settings.Dir);
                Process.Start("explorer.exe", "\"" + Settings.Dir + "\"");
            });
            Item(root, "Reset to defaults...", delegate
            {
                if (!Confirm("Reset every setting to its default?\n\nYour token count is kept.")) return;
                app.ResetToDefaults();
                rpc.Poke();
            });
            Sep(root);
            Item(root, "Exit", delegate { Shutdown(); });

            menu.Opening += delegate { RefreshMenu(); };
            menu.Closed += delegate { Trim(); };
        }

        static ToolStripMenuItem Item(ToolStripItemCollection parent, string text, Action click)
        {
            var it = new ToolStripMenuItem(text);
            if (click != null) it.Click += delegate { click(); };
            parent.Add(it);
            return it;
        }

        static ToolStripMenuItem Info(ToolStripItemCollection parent)
        {
            var it = Item(parent, "", null);
            it.Enabled = false;
            return it;
        }

        static ToolStripItemCollection Sub(ToolStripItemCollection parent, string text)
        {
            return Item(parent, text, null).DropDownItems;
        }

        static void Sep(ToolStripItemCollection parent)
        {
            parent.Add(new ToolStripSeparator());
        }

        void Check(ToolStripItemCollection parent, string text, Func<bool> get, Action<bool> set)
        {
            var it = Item(parent, text, delegate { set(!get()); Changed(); });
            refreshers.Add(delegate { it.Checked = get(); });
        }

        void Choice(ToolStripItemCollection parent, string text, Func<int> get, Action<int> set, int value)
        {
            var it = Item(parent, text, delegate { set(value); Changed(); });
            refreshers.Add(delegate { it.Checked = get() == value; });
        }

        void RefreshMenu()
        {
            miStatus.Text = "Discord: " + rpc.Status;
            miTokens.Text = Fmt.Num(app.Tokens.Current, false) + " tokens   (+" + Fmt.Num(app.Tokens.Rate, false) + " per minute)";
            miWeekly.Text = (int)Math.Min(100, app.Pct.Current) + "% of weekly limit   (+" + Fmt.Dec(app.Pct.Rate) + "% per minute)" +
                (app.Tokens.Paused ? "   - paused" : "");
            foreach (var r in refreshers) r();
        }

        void UpdateTooltip()
        {
            string tip = App.Name + "\n" + Fmt.Num(app.Tokens.Current, true) + " tokens - " + rpc.Status;
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            if (tip == lastTip) return;
            lastTip = tip;
            tray.Text = tip;
        }

        static string IntervalLabel(int sec)
        {
            return sec < 60 ? sec + " seconds" : sec == 60 ? "1 minute" : (sec / 60) + " minutes";
        }

        void Changed()
        {
            app.Persist();
            rpc.Poke();
        }

        static bool Confirm(string message)
        {
            return MessageBox.Show(message, App.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        }

        void AskNumber(string title, string message, string initial, Func<double, bool> apply)
        {
            string value = initial;
            while (true)
            {
                value = Prompt.Show(title, message, value, icon);
                if (value == null) return;
                double d;
                if (Fmt.TryParseAmount(value, out d) && apply(d)) { Changed(); return; }
                MessageBox.Show("That number doesn't work for this setting.", title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void AskText(string title, string message, string initial, Action<string> apply)
        {
            string v = Prompt.Show(title, message + "\n" + Placeholders, initial, icon);
            if (v == null) return;
            apply(v.Trim());
            Changed();
        }

        void AskButtonText(string title, string initial, Action<string> apply)
        {
            AskText(title, "Up to 32 characters. Separate several labels with | and they rotate every update. Empty = no button.",
                initial, apply);
        }

        void AskUrl(string title, string initial, Action<string> apply)
        {
            string v = initial;
            while (true)
            {
                v = Prompt.Show(title, "Link the button opens (https://...). Empty = no button.", v, icon);
                if (v == null) return;
                v = v.Trim();
                if (v.Length == 0 || RpcService.IsWebUrl(v)) break;
                MessageBox.Show("Please enter a full link starting with https://", title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            apply(v);
            Changed();
        }

        static bool IsStartupEnabled()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey, false))
                    return k != null && k.GetValue(RunValue) != null;
            }
            catch { return false; }
        }

        static void SetStartup(bool on)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on) k.SetValue(RunValue, "\"" + Application.ExecutablePath + "\"");
                    else k.DeleteValue(RunValue, false);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not change the startup setting:\n" + ex.Message, App.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        static void RefreshStartupEntry()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k == null) return;
                    bool legacy = k.GetValue(LegacyRunValue) != null;
                    if (legacy) k.DeleteValue(LegacyRunValue, false);
                    if (legacy || k.GetValue(RunValue) != null)
                        k.SetValue(RunValue, "\"" + Application.ExecutablePath + "\"");
                }
            }
            catch { }
        }

        static void Trim()
        {
            try { SetProcessWorkingSetSize(GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1)); } catch { }
        }

        void OnSessionEnding(object sender, SessionEndingEventArgs e)
        {
            app.Persist();
        }

        void Shutdown()
        {
            if (exiting) return;
            exiting = true;
            SystemEvents.SessionEnding -= OnSessionEnding;
            tray.Visible = false;
            rpc.Dispose();
            app.Persist();
            tray.Dispose();
            menu.Dispose();
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !exiting)
            {
                exiting = true;
                rpc.Dispose();
                app.Persist();
                tray.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    static class Prompt
    {
        public static string Show(string title, string message, string initial, Icon icon)
        {
            using (var f = new Form())
            {
                f.Text = title;
                f.Icon = icon;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MinimizeBox = false;
                f.MaximizeBox = false;
                f.StartPosition = FormStartPosition.CenterScreen;
                f.TopMost = true;
                f.Font = SystemFonts.MessageBoxFont;
                f.AutoScaleMode = AutoScaleMode.None;

                float k;
                using (var g = f.CreateGraphics()) k = g.DpiX / 96f;
                Func<int, int> S = v => (int)Math.Round(v * k);

                int pad = S(14), width = S(420);
                var size = TextRenderer.MeasureText(message, f.Font, new Size(width, int.MaxValue), TextFormatFlags.WordBreak);
                var label = new Label { Text = message, AutoSize = false, Location = new Point(pad, pad), Size = new Size(width, size.Height + S(4)) };
                var box = new TextBox { Text = initial ?? "", Location = new Point(pad, label.Bottom + S(8)), Width = width };
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Size = new Size(S(88), S(30)) };
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Size = ok.Size };
                int y = box.Bottom + S(14);
                cancel.Location = new Point(pad + width - cancel.Width, y);
                ok.Location = new Point(cancel.Left - S(8) - ok.Width, y);

                f.Controls.AddRange(new Control[] { label, box, ok, cancel });
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                f.ClientSize = new Size(width + 2 * pad, cancel.Bottom + pad);
                f.Shown += delegate { f.Activate(); box.Focus(); box.SelectAll(); };
                return f.ShowDialog() == DialogResult.OK ? box.Text : null;
            }
        }
    }

    static class IconArt
    {
        public static Bitmap Draw(int s)
        {
            var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using (var path = RoundRect(new RectangleF(0, 0, s, s), Math.Max(2.5f, s * 0.22f)))
                using (var bg = new LinearGradientBrush(new Rectangle(0, 0, s, s), Color.FromArgb(36, 48, 68), Color.FromArgb(12, 18, 32), 90f))
                    g.FillPath(bg, path);

                g.SmoothingMode = SmoothingMode.None;
                g.PixelOffsetMode = PixelOffsetMode.None;
                int pad = Math.Max(3, (int)Math.Round(s * 0.19));
                int gap = Math.Max(1, (int)Math.Round(s * 0.07));
                int inner = s - 2 * pad;
                int w = Math.Max(1, (inner - 2 * gap) / 3);
                int x0 = (s - (3 * w + 2 * gap)) / 2;
                float[] heights = { 0.40f, 0.68f, 1f };
                Color[] colors = { Color.FromArgb(110, 231, 183), Color.FromArgb(52, 211, 153), Color.FromArgb(16, 185, 129) };
                for (int i = 0; i < 3; i++)
                {
                    int h = Math.Max(2, (int)Math.Round(inner * heights[i]));
                    using (var b = new SolidBrush(colors[i]))
                        g.FillRectangle(b, x0 + i * (w + gap), s - pad - h, w, h);
                }
            }
            return bmp;
        }

        static GraphicsPath RoundRect(RectangleF rc, float r)
        {
            float d = r * 2;
            var p = new GraphicsPath();
            p.AddArc(rc.X, rc.Y, d, d, 180, 90);
            p.AddArc(rc.Right - d, rc.Y, d, d, 270, 90);
            p.AddArc(rc.Right - d, rc.Bottom - d, d, d, 0, 90);
            p.AddArc(rc.X, rc.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static Icon CreateIcon(int size)
        {
            using (var b = Draw(Math.Max(16, size)))
                return Icon.FromHandle(b.GetHicon());
        }

        public static void SaveIco(string path)
        {
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 256 };
            var images = new List<byte[]>();
            foreach (int s in sizes)
                using (var b = Draw(s))
                using (var ms = new MemoryStream())
                {
                    if (s >= 256) b.Save(ms, ImageFormat.Png);
                    else WriteDib(b, ms);
                    images.Add(ms.ToArray());
                }

            using (var fs = File.Create(path))
            using (var w = new BinaryWriter(fs))
            {
                w.Write((short)0);
                w.Write((short)1);
                w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    byte dim = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
                    w.Write(dim); w.Write(dim); w.Write((byte)0); w.Write((byte)0);
                    w.Write((short)1); w.Write((short)32);
                    w.Write(images[i].Length); w.Write(offset);
                    offset += images[i].Length;
                }
                foreach (var img in images) w.Write(img);
            }
        }

        static void WriteDib(Bitmap b, Stream o)
        {
            int s = b.Width;
            int maskStride = ((s + 31) / 32) * 4;
            var w = new BinaryWriter(o);
            w.Write(40); w.Write(s); w.Write(s * 2); w.Write((short)1); w.Write((short)32);
            w.Write(0); w.Write(s * s * 4 + maskStride * s); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
            var data = b.LockBits(new Rectangle(0, 0, s, s), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[s * 4];
                for (int y = s - 1; y >= 0; y--)
                {
                    Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                    w.Write(row);
                }
            }
            finally { b.UnlockBits(data); }
            w.Write(new byte[maskStride * s]);
            w.Flush();
        }
    }
}
