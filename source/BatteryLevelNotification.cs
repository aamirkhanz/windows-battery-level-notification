// Battery Level Notification - small Windows tray app.
// Compiles with the C# compiler built into Windows (see build.bat). Needs .NET Framework 4+.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Media;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Battery Level Notification")]
[assembly: AssemblyProduct("Battery Level Notification")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace BatteryLevelNotification
{
    // ---------------------------------------------------------------- settings
    class Settings
    {
        public bool LowEnabled = true;
        public int LowLevel = 20;
        public bool HighEnabled = true;
        public int HighLevel = 80;
        public int RepeatMinutes = 5;           // 0 = alert once
        public bool FullScreen = true;          // false = small popup in the corner
        public bool SoundEnabled = true;
        public string LowSound = "tone:alarm";  // "tone:x" or a full .wav path
        public string HighSound = "tone:chime";
        public int Volume = 70;                 // 0-100

        public static string FilePath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "BatteryLevelNotification", "settings.ini");
            }
        }

        static int Clamp(string v, int min, int max, int fallback)
        {
            int n;
            if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return fallback;
            return Math.Max(min, Math.Min(max, n));
        }

        public static Settings Load(string path)
        {
            Settings s = new Settings();
            try
            {
                if (!File.Exists(path)) return s;
                foreach (string line in File.ReadAllLines(path))
                {
                    int i = line.IndexOf('=');
                    if (i < 1) continue;
                    string k = line.Substring(0, i).Trim(), v = line.Substring(i + 1).Trim();
                    switch (k)
                    {
                        case "LowEnabled": s.LowEnabled = v == "1"; break;
                        case "LowLevel": s.LowLevel = Clamp(v, 1, 99, s.LowLevel); break;
                        case "HighEnabled": s.HighEnabled = v == "1"; break;
                        case "HighLevel": s.HighLevel = Clamp(v, 2, 100, s.HighLevel); break;
                        case "RepeatMinutes": s.RepeatMinutes = Clamp(v, 0, 120, s.RepeatMinutes); break;
                        case "FullScreen": s.FullScreen = v == "1"; break;
                        case "SoundEnabled": s.SoundEnabled = v == "1"; break;
                        case "LowSound": if (v != "") s.LowSound = v; break;
                        case "HighSound": if (v != "") s.HighSound = v; break;
                        case "Volume": s.Volume = Clamp(v, 0, 100, s.Volume); break;
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return s;
        }

        static string B(bool b) { return b ? "1" : "0"; }
        static string N(int n) { return n.ToString(CultureInfo.InvariantCulture); }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllLines(path, new string[] {
                "LowEnabled=" + B(LowEnabled), "LowLevel=" + N(LowLevel),
                "HighEnabled=" + B(HighEnabled), "HighLevel=" + N(HighLevel),
                "RepeatMinutes=" + N(RepeatMinutes), "FullScreen=" + B(FullScreen), "SoundEnabled=" + B(SoundEnabled),
                "LowSound=" + LowSound, "HighSound=" + HighSound, "Volume=" + N(Volume) });
        }
    }

    static class Startup
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name = "BatteryLevelNotification";

        public static bool Enabled
        {
            get
            {
                try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Key)) return k != null && k.GetValue(Name) != null; }
                catch (Exception) { return false; }
            }
        }

        public static void Set(bool on)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Key))
            {
                if (on) k.SetValue(Name, "\"" + Application.ExecutablePath + "\" --tray");
                else k.DeleteValue(Name, false);
            }
        }
    }

    // ----------------------------------------------------------------- battery
    struct Battery
    {
        public bool Present, PluggedIn;
        public int Percent;

        [StructLayout(LayoutKind.Sequential)]
        struct PowerStatusNative
        {
            public byte AcLine, Flag, Percent, SystemFlag;
            public int LifeTime, FullLifeTime;
        }
        [DllImport("kernel32.dll")]
        static extern bool GetSystemPowerStatus(out PowerStatusNative s);

        // "--demo=15,battery" or "--demo=85,plugged" fakes a reading, for testing.
        public static string Demo;

        public static Battery Read()
        {
            Battery b = new Battery();
            if (Demo != null)
            {
                string[] p = Demo.Split(',');
                b.Present = int.TryParse(p[0], out b.Percent);
                b.PluggedIn = p.Length > 1 && p[1] == "plugged";
                return b;
            }
            PowerStatusNative s;
            if (!GetSystemPowerStatus(out s)) return b;
            // Flag 128 = no battery, 255 = unknown. Percent 255 = unknown.
            b.Present = s.Flag != 255 && (s.Flag & 128) == 0 && s.Percent <= 100;
            b.Percent = b.Present ? s.Percent : 0;
            b.PluggedIn = s.AcLine == 1;
            return b;
        }

        public string Describe()
        {
            if (!Present) return "No battery detected";
            return Percent + "% - " + (PluggedIn ? "plugged in" : "on battery");
        }
    }

    enum Alert { None, Low, High }

    // Decides when to alert. No UI in here, so it is easy to test.
    class AlertLogic
    {
        Alert active = Alert.None;
        DateTime last;

        public void Reset() { active = Alert.None; }

        public Alert Check(Battery b, Settings s, DateTime now)
        {
            Alert state = Alert.None;
            if (b.Present)
            {
                if (s.LowEnabled && !b.PluggedIn && b.Percent <= s.LowLevel) state = Alert.Low;
                else if (s.HighEnabled && b.PluggedIn && b.Percent >= s.HighLevel) state = Alert.High;
            }
            bool isNew = state != active;
            active = state;
            if (state == Alert.None) return Alert.None;
            if (isNew || (s.RepeatMinutes > 0 && now - last >= TimeSpan.FromMinutes(s.RepeatMinutes)))
            {
                last = now;
                return state;
            }
            return Alert.None;
        }
    }

    // ------------------------------------------------------------------- sound
    static class Sound
    {
        public static readonly string[] Tones = { "alarm", "chime", "bell", "beep" };
        const int Rate = 44100;
        const long MaxFile = 50L * 1024 * 1024;
        static SoundPlayer player;

        // The slider follows hearing more closely when squared; 100 = the file's own level.
        public static double Gain(int volume) { double v = volume / 100.0; return v * v; }

        public static void Stop()
        {
            if (player == null) return;
            try { player.Stop(); } catch (Exception) { }
            player.Dispose();
            player = null;
        }

        // Returns null if fine, or a message if the chosen file could not be used.
        public static string Play(string id, int volume)
        {
            Stop();
            string problem = null;
            byte[] wav;
            try { wav = Load(id, Gain(volume)); }
            catch (Exception e)
            {
                problem = e.Message;
                wav = Load("tone:chime", Gain(volume));
            }
            if (volume <= 0) return problem;
            try
            {
                player = new SoundPlayer(new MemoryStream(wav));
                player.Play();
            }
            catch (Exception e) { problem = e.Message; }
            return problem;
        }

        public static byte[] Load(string id, double gain)
        {
            if (id.StartsWith("tone:")) return Scale(Tone(id.Substring(5)), gain);
            FileInfo f = new FileInfo(id);
            if (!f.Exists) throw new InvalidDataException("Sound file not found: " + id);
            if (f.Length > MaxFile) throw new InvalidDataException("That sound file is too large (50 MB maximum).");
            return Scale(File.ReadAllBytes(id), gain);
        }

        // Returns a copy of a PCM .wav with every sample multiplied by gain.
        public static byte[] Scale(byte[] src, double gain)
        {
            byte[] w = (byte[])src.Clone();
            if (w.Length < 44 || Tag(w, 0) != "RIFF" || Tag(w, 8) != "WAVE")
                throw new InvalidDataException("This is not a .wav file.");
            int format = 0, bits = 0;
            long pos = 12;
            while (pos + 8 <= w.Length)
            {
                string tag = Tag(w, (int)pos);
                long size = BitConverter.ToUInt32(w, (int)pos + 4);
                int start = (int)pos + 8;
                if (tag == "fmt " && start + 16 <= w.Length)
                {
                    format = BitConverter.ToUInt16(w, start);
                    bits = BitConverter.ToUInt16(w, start + 14);
                    if (format == 0xFFFE && size >= 26 && start + 26 <= w.Length)
                        format = BitConverter.ToUInt16(w, start + 24);
                }
                else if (tag == "data")
                {
                    if (format != 1 || (bits != 8 && bits != 16 && bits != 24 && bits != 32))
                        throw new InvalidDataException("This .wav uses a format that is not supported. Use a standard PCM .wav.");
                    int end = (int)Math.Min((long)w.Length, start + size), step = bits / 8;
                    for (int i = start; i + step <= end; i += step)
                    {
                        if (bits == 8) w[i] = (byte)(128 + (int)((w[i] - 128) * gain));
                        else if (bits == 16)
                        {
                            short v = (short)(BitConverter.ToInt16(w, i) * gain);
                            w[i] = (byte)v; w[i + 1] = (byte)(v >> 8);
                        }
                        else if (bits == 24)
                        {
                            int v = (int)(((w[i] << 8 | w[i + 1] << 16 | w[i + 2] << 24) >> 8) * gain);
                            w[i] = (byte)v; w[i + 1] = (byte)(v >> 8); w[i + 2] = (byte)(v >> 16);
                        }
                        else
                        {
                            int v = (int)(BitConverter.ToInt32(w, i) * gain);
                            w[i] = (byte)v; w[i + 1] = (byte)(v >> 8); w[i + 2] = (byte)(v >> 16); w[i + 3] = (byte)(v >> 24);
                        }
                    }
                    return w;
                }
                pos += 8 + size + (size & 1);
            }
            throw new InvalidDataException("This .wav file has no sound data.");
        }

        static string Tag(byte[] b, int at) { return System.Text.Encoding.ASCII.GetString(b, at, 4); }

        static byte[] Tone(string name)
        {
            // Each note: start (s), length (s), frequency (Hz), decay speed
            double[][] notes;
            switch (name)
            {
                case "alarm":
                    notes = new double[9][];
                    for (int i = 0; i < 9; i++)
                        notes[i] = new double[] { (i / 3) * 0.75 + (i % 3) * 0.18, 0.13, 988, 1 };
                    break;
                case "bell":
                    notes = new double[][] { new double[] { 0, 1.8, 880, 3 }, new double[] { 0, 1.8, 2217, 5 }, new double[] { 0, 1.8, 1320, 4 } };
                    break;
                case "beep":
                    notes = new double[][] { new double[] { 0, 0.18, 1000, 0 }, new double[] { 0.3, 0.18, 1000, 0 } };
                    break;
                default: // chime
                    notes = new double[][] { new double[] { 0, 0.9, 659, 4 }, new double[] { 0.18, 0.9, 784, 4 }, new double[] { 0.36, 1.1, 1047, 4 } };
                    break;
            }
            double length = 0;
            foreach (double[] n in notes) length = Math.Max(length, n[0] + n[1]);
            int count = (int)((length + 0.05) * Rate);
            double[] mix = new double[count];
            foreach (double[] n in notes)
            {
                int first = (int)(n[0] * Rate), len = (int)(n[1] * Rate);
                for (int i = 0; i < len && first + i < count; i++)
                {
                    double t = (double)i / Rate;
                    double edge = Math.Min(1, Math.Min(t, n[1] - t) / 0.006); // no clicks
                    double wave = Math.Sin(2 * Math.PI * n[2] * t) + 0.25 * Math.Sin(4 * Math.PI * n[2] * t);
                    mix[first + i] += wave * edge * Math.Exp(-n[3] * t);
                }
            }
            double peak = 0;
            foreach (double d in mix) peak = Math.Max(peak, Math.Abs(d));
            MemoryStream ms = new MemoryStream();
            BinaryWriter bw = new BinaryWriter(ms);
            bw.Write(new char[] { 'R', 'I', 'F', 'F' }); bw.Write(36 + count * 2);
            bw.Write(new char[] { 'W', 'A', 'V', 'E', 'f', 'm', 't', ' ' }); bw.Write(16);
            bw.Write((short)1); bw.Write((short)1); bw.Write(Rate); bw.Write(Rate * 2);
            bw.Write((short)2); bw.Write((short)16);
            bw.Write(new char[] { 'd', 'a', 't', 'a' }); bw.Write(count * 2);
            foreach (double d in mix) bw.Write((short)(d / peak * 31000));
            bw.Flush();
            return ms.ToArray();
        }
    }

    // ---------------------------------------------------------------------- UI
    static class Ui
    {
        public static readonly Color Red = Color.FromArgb(200, 45, 45);
        public static readonly Color Green = Color.FromArgb(24, 128, 72);
        public static readonly Color Amber = Color.FromArgb(180, 95, 6);
        public static float Scale = 1f;
        public static int S(int px) { return (int)Math.Round(px * Scale); }

        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

        public static void Init()
        {
            try { SetProcessDPIAware(); } catch (Exception) { }
            using (Bitmap b = new Bitmap(1, 1))
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) Scale = g.DpiX / 96f;
        }

        public static Color LevelColor(Battery b, Settings s)
        {
            if (!b.Present) return Color.DimGray;
            if (b.PluggedIn) return Green;
            if (b.Percent <= s.LowLevel) return Red;
            return b.Percent <= s.LowLevel + 15 ? Amber : Green;
        }

        // Tray icon: the percentage as a number on a coloured tile.
        public static Icon TrayIcon(Battery b, Settings s)
        {
            int n = Math.Max(16, SystemInformation.SmallIconSize.Width);
            string text = b.Present ? b.Percent.ToString() : "?";
            using (Bitmap bmp = new Bitmap(n, n))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                using (Brush back = new SolidBrush(LevelColor(b, s)))
                using (Font f = new Font("Segoe UI", n * (text.Length > 2 ? 0.52f : 0.72f), FontStyle.Bold, GraphicsUnit.Pixel))
                using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
                {
                    g.FillRectangle(back, 0, 0, n, n);
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    sf.Alignment = sf.LineAlignment = StringAlignment.Center;
                    sf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
                    g.DrawString(text, f, Brushes.White, new RectangleF(0, 0, n, n), sf);
                }
                IntPtr h = bmp.GetHicon();
                try { using (Icon tmp = Icon.FromHandle(h)) return (Icon)tmp.Clone(); }
                finally { try { DestroyIcon(h); } catch (Exception) { } }
            }
        }
    }

    // Our own popup rather than a Windows toast, so Windows does not add its own
    // sound on top and "Do not disturb" cannot hide the alert.
    class Popup : Form
    {
        static Popup current;
        readonly System.Windows.Forms.Timer life = new System.Windows.Forms.Timer();

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ExStyle |= 0x08000000 | 0x00000080 | 0x00000008; // no-activate, tool window, topmost
                return p;
            }
        }

        public static void CloseCurrent() { if (current != null) current.Close(); }

        public static void Display(string title, string message, Color accent)
        {
            CloseCurrent();
            current = new Popup(title, message, accent);
            current.Show();
        }

        Popup(string title, string message, Color accent)
        {
            Text = title;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.White;
            Size = new Size(Ui.S(360), Ui.S(128));
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - Width - Ui.S(16), wa.Bottom - Height - Ui.S(16));

            Panel bar = new Panel();
            bar.BackColor = accent;
            bar.SetBounds(0, 0, Ui.S(8), Height);
            Label t = new Label();
            t.Text = title;
            t.Font = new Font("Segoe UI", 12f, FontStyle.Bold);
            t.ForeColor = accent;
            t.SetBounds(Ui.S(22), Ui.S(12), Ui.S(325), Ui.S(28));
            Label m = new Label();
            m.Text = message;
            m.Font = new Font("Segoe UI", 9.5f);
            m.ForeColor = Color.FromArgb(50, 50, 50);
            m.SetBounds(Ui.S(23), Ui.S(42), Ui.S(322), Ui.S(42));
            Button ok = new Button();
            ok.Text = "Dismiss";
            ok.Font = new Font("Segoe UI", 9f);
            ok.SetBounds(Ui.S(258), Ui.S(88), Ui.S(88), Ui.S(29));
            ok.Click += delegate { Close(); };
            Controls.AddRange(new Control[] { bar, t, m, ok });
            Paint += delegate(object o, PaintEventArgs e) { e.Graphics.DrawRectangle(Pens.Silver, 0, 0, Width - 1, Height - 1); };

            life.Interval = 20000;
            life.Tick += delegate { Close(); };
            life.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            life.Dispose();
            Sound.Stop();
            if (current == this) current = null;
            base.OnFormClosed(e);
        }
    }

    // Covers the whole screen until dismissed (button, click or Esc), or until the
    // charger is plugged in / unplugged as asked.
    class FullScreenAlert : Form
    {
        static FullScreenAlert current;
        readonly Color accent;
        readonly string title, message;
        readonly Alert kind;

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ExStyle |= 0x00000080 | 0x00000008; // tool window, topmost
                return p;
            }
        }

        public static void CloseCurrent() { if (current != null) current.Close(); }

        public static void CloseIfSolved(Battery b)
        {
            if (current == null || !b.Present) return;
            if ((current.kind == Alert.Low && b.PluggedIn) || (current.kind == Alert.High && !b.PluggedIn)) current.Close();
        }

        public static void Display(string title, string message, Color accent, Alert kind)
        {
            CloseCurrent();
            current = new FullScreenAlert(title, message, accent, kind);
            current.Show();
            current.Activate();
        }

        FullScreenAlert(string title, string message, Color accent, Alert kind)
        {
            this.title = title; this.message = message; this.accent = accent; this.kind = kind;
            Text = title;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.FromArgb(246, 246, 246);
            StartPosition = FormStartPosition.Manual;
            Bounds = Screen.FromPoint(Cursor.Position).Bounds;
            KeyPreview = true;
            KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); };
            Click += delegate { Close(); };

            // A label, not a Button, so Space or Enter typed by accident does not dismiss it.
            Label ok = new Label();
            ok.Text = "Dismiss";
            ok.TextAlign = ContentAlignment.MiddleCenter;
            ok.Font = new Font("Segoe UI", 13f, FontStyle.Bold);
            ok.ForeColor = Color.White;
            ok.BackColor = accent;
            ok.Cursor = Cursors.Hand;
            ok.Size = new Size(Ui.S(180), Ui.S(50));
            ok.Location = new Point((Width - ok.Width) / 2, (int)(Height * 0.85f));
            ok.Click += delegate { Close(); };
            Controls.Add(ok);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float w = ClientSize.Width, h = ClientSize.Height;
            float k = Math.Min(w * 0.6f / 440f, h * 0.48f / 230f); // picture is drawn on a 440 x 230 grid
            GraphicsState st = g.Save();
            g.TranslateTransform((w - 440 * k) / 2, h * 0.09f);
            g.ScaleTransform(k, k);
            DrawPicture(g);
            g.Restore(st);

            using (Font big = new Font("Segoe UI", h * 0.065f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font small = new Font("Segoe UI", h * 0.032f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Brush c = new SolidBrush(accent))
            using (Brush dark = new SolidBrush(Color.FromArgb(40, 40, 40)))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                g.DrawString(title, big, c, new RectangleF(0, h * 0.63f, w, h * 0.11f), sf);
                g.DrawString(message, small, dark, new RectangleF(0, h * 0.75f, w, h * 0.07f), sf);
            }
        }

        void DrawPicture(Graphics g)
        {
            Color ink = Color.FromArgb(20, 20, 20);
            using (Pen frame = new Pen(ink, 11))
            using (Pen cord = new Pen(ink, 5))
            using (Brush fill = new SolidBrush(ink))
            using (Brush bolt = new SolidBrush(accent))
            using (GraphicsPath screen = Round(20, 10, 270, 175, 14))
            using (GraphicsPath deck = Round(2, 198, 306, 20, 7))
            using (GraphicsPath plug = Round(366, 62, 44, 40, 9))
            {
                g.DrawPath(frame, screen);
                g.FillPath(fill, deck);
                g.FillPolygon(bolt, new PointF[] { new PointF(168, 42), new PointF(118, 106), new PointF(150, 106),
                    new PointF(138, 156), new PointF(192, 88), new PointF(159, 88) });
                // cord: out of the laptop, one loop, up to the plug
                g.DrawLine(cord, 306, 208, 358, 208);
                g.DrawEllipse(cord, 340, 174, 34, 34);
                g.DrawBezier(cord, 356, 208, 382, 208, 388, 190, 388, 165);
                g.DrawLine(cord, 388, 166, 388, 110);
                // plug
                g.FillRectangle(fill, 374, 38, 8, 26);
                g.FillRectangle(fill, 394, 38, 8, 26);
                g.FillPath(fill, plug);
                g.FillPolygon(fill, new PointF[] { new PointF(372, 100), new PointF(404, 100), new PointF(394, 116), new PointF(382, 116) });
            }
        }

        static GraphicsPath Round(float x, float y, float w, float h, float r)
        {
            GraphicsPath p = new GraphicsPath();
            float d = r * 2;
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            Sound.Stop();
            if (current == this) current = null;
            base.OnFormClosed(e);
        }
    }

    class SoundItem
    {
        public string Id, Name;
        public SoundItem(string id, string name) { Id = id; Name = name; }
        public override string ToString() { return Name; }
    }

    class SettingsForm : Form
    {
        const string Browse = "browse";
        readonly TrayApp app;
        readonly Label status = new Label();
        readonly CheckBox lowOn = new CheckBox(), highOn = new CheckBox(), fullOn = new CheckBox(), soundOn = new CheckBox(), startup = new CheckBox();
        readonly NumericUpDown lowAt = new NumericUpDown(), highAt = new NumericUpDown(), repeat = new NumericUpDown();
        readonly ComboBox lowSound = new ComboBox(), highSound = new ComboBox();
        readonly Button lowPlay = new Button(), highPlay = new Button();
        readonly TrackBar volume = new TrackBar();
        readonly Label volumeText = new Label();

        public SettingsForm(TrayApp owner, bool firstRun)
        {
            app = owner;
            Settings s = app.Settings;
            Text = "Battery Level Notification";
            Font = new Font("Segoe UI", 9.5f);
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.White;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(Ui.S(470), Ui.S(532));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            status.Font = new Font("Segoe UI", 15f, FontStyle.Bold);
            Put(this, status, 20, 14, 430, 36);

            GroupBox alerts = Group("Alerts", 58, 172);
            Put(alerts, Check(lowOn, "Low battery alert at or below", s.LowEnabled), 16, 27, 270, 26);
            Put(alerts, Number(lowAt, 1, 99, s.LowLevel), 300, 26, 64, 26);
            Put(alerts, Text_("%"), 369, 29, 40, 24);
            Put(alerts, Check(highOn, "Charged alert at or above", s.HighEnabled), 16, 62, 270, 26);
            Put(alerts, Number(highAt, 2, 100, s.HighLevel), 300, 61, 64, 26);
            Put(alerts, Text_("%"), 369, 64, 40, 24);
            Put(alerts, Text_("Repeat every (0 = alert once)"), 16, 99, 270, 24);
            Put(alerts, Number(repeat, 0, 120, s.RepeatMinutes), 300, 96, 64, 26);
            Put(alerts, Text_("min"), 369, 99, 40, 24);

            Put(alerts, Check(fullOn, "Show alerts full screen", s.FullScreen), 16, 132, 380, 26);

            GroupBox snd = Group("Notification sound", 240, 188);
            Put(snd, Check(soundOn, "Play a sound with each alert", s.SoundEnabled), 16, 27, 380, 26);
            Put(snd, Text_("Low battery"), 16, 65, 95, 24);
            Put(snd, lowSound, 115, 61, 220, 26);
            Put(snd, lowPlay, 345, 60, 70, 28);
            Put(snd, Text_("Charged"), 16, 101, 95, 24);
            Put(snd, highSound, 115, 97, 220, 26);
            Put(snd, highPlay, 345, 96, 70, 28);
            Put(snd, Text_("Volume"), 16, 141, 95, 24);
            volume.AutoSize = false;
            volume.Minimum = 0; volume.Maximum = 100; volume.TickFrequency = 10;
            volume.SmallChange = 1; volume.LargeChange = 10;
            volume.Value = s.Volume;
            Put(snd, volume, 107, 135, 236, 42);
            Put(snd, volumeText, 350, 141, 65, 24);

            FillSounds(lowSound, s.LowSound);
            FillSounds(highSound, s.HighSound);
            lowPlay.Text = highPlay.Text = "Play";
            lowPlay.Click += delegate { Preview(lowSound); };
            highPlay.Click += delegate { Preview(highSound); };
            volume.ValueChanged += delegate { ShowVolume(); };
            volume.MouseUp += delegate { Preview(lowSound); }; // hear the new level straight away
            soundOn.CheckedChanged += delegate { EnableSound(); };
            ShowVolume();
            EnableSound();

            Put(this, Check(startup, "Start automatically with Windows", firstRun || Startup.Enabled), 22, 440, 420, 26);

            Button test = new Button(), save = new Button(), cancel = new Button();
            test.Text = "Test alert"; save.Text = "Save"; cancel.Text = "Cancel";
            Put(this, test, 20, 484, 100, 32);
            Put(this, save, 256, 484, 92, 32);
            Put(this, cancel, 358, 484, 92, 32);
            test.Click += delegate { app.ShowAlert(Alert.Low, Collect(), true); };
            save.Click += delegate { SaveAndClose(); };
            cancel.Click += delegate { Close(); };
            AcceptButton = save;
            CancelButton = cancel;
            UpdateStatus();
        }

        static void Put(Control parent, Control c, int x, int y, int w, int h)
        {
            c.SetBounds(Ui.S(x), Ui.S(y), Ui.S(w), Ui.S(h));
            parent.Controls.Add(c);
        }
        GroupBox Group(string title, int y, int h)
        {
            GroupBox g = new GroupBox();
            g.Text = title;
            Put(this, g, 20, y, 430, h);
            return g;
        }
        static Control Check(CheckBox c, string text, bool on) { c.Text = text; c.Checked = on; return c; }
        static Control Number(NumericUpDown n, int min, int max, int v) { n.Minimum = min; n.Maximum = max; n.Value = v; return n; }
        static Label Text_(string t) { Label l = new Label(); l.Text = t; return l; }

        public void UpdateStatus()
        {
            Battery b = Battery.Read();
            status.Text = b.Describe();
            status.ForeColor = Ui.LevelColor(b, app.Settings);
        }

        void ShowVolume() { volumeText.Text = volume.Value == 0 ? "Muted" : volume.Value + "%"; }

        void EnableSound()
        {
            foreach (Control c in new Control[] { lowSound, highSound, lowPlay, highPlay, volume, volumeText })
                c.Enabled = soundOn.Checked;
        }

        void FillSounds(ComboBox box, string selected)
        {
            box.DropDownStyle = ComboBoxStyle.DropDownList;
            box.MaxDropDownItems = 14;
            foreach (string t in Sound.Tones)
                box.Items.Add(new SoundItem("tone:" + t, char.ToUpper(t[0]) + t.Substring(1)));
            try
            {
                string media = Path.Combine(Environment.GetEnvironmentVariable("WINDIR") ?? "", "Media");
                if (Directory.Exists(media))
                {
                    string[] files = Directory.GetFiles(media, "*.wav");
                    Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                    foreach (string f in files) box.Items.Add(new SoundItem(f, Path.GetFileNameWithoutExtension(f)));
                }
            }
            catch (Exception) { }
            box.Items.Add(new SoundItem(Browse, "Choose my own .wav file..."));
            Select(box, selected);
            box.Tag = selected;
            box.SelectionChangeCommitted += delegate
            {
                SoundItem it = (SoundItem)box.SelectedItem;
                if (it.Id == Browse) PickFile(box);
                else { box.Tag = it.Id; Preview(box); }
            };
        }

        static void Select(ComboBox box, string id)
        {
            for (int i = 0; i < box.Items.Count; i++)
                if (string.Equals(((SoundItem)box.Items[i]).Id, id, StringComparison.OrdinalIgnoreCase)) { box.SelectedIndex = i; return; }
            int at = box.Items.Count - 1; // just above "Choose my own"
            box.Items.Insert(at, new SoundItem(id, Path.GetFileNameWithoutExtension(id)));
            box.SelectedIndex = at;
        }

        void PickFile(ComboBox box)
        {
            string pick = (string)box.Tag;
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = "Choose a notification sound";
                d.Filter = "Wave sound (*.wav)|*.wav";
                if (d.ShowDialog(this) == DialogResult.OK)
                {
                    try { Sound.Load(d.FileName, 1); pick = d.FileName; }
                    catch (Exception e) { MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                }
            }
            bool changed = pick != (string)box.Tag;
            box.Tag = pick;
            Select(box, pick);
            if (changed) Preview(box);
        }

        void Preview(ComboBox box)
        {
            string problem = Sound.Play((string)box.Tag, volume.Value);
            if (problem != null) MessageBox.Show(this, problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        Settings Collect()
        {
            Settings s = new Settings();
            s.LowEnabled = lowOn.Checked; s.LowLevel = (int)lowAt.Value;
            s.HighEnabled = highOn.Checked; s.HighLevel = (int)highAt.Value;
            s.RepeatMinutes = (int)repeat.Value;
            s.FullScreen = fullOn.Checked;
            s.SoundEnabled = soundOn.Checked;
            s.LowSound = (string)lowSound.Tag; s.HighSound = (string)highSound.Tag;
            s.Volume = volume.Value;
            return s;
        }

        void SaveAndClose()
        {
            try
            {
                Settings s = Collect();
                s.Save(Settings.FilePath);
                app.Apply(s);
                Startup.Set(startup.Checked);
                Close();
            }
            catch (Exception e)
            {
                MessageBox.Show(this, "Could not save everything: " + e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e) { Sound.Stop(); base.OnFormClosed(e); }
    }

    class TrayApp : ApplicationContext
    {
        public Settings Settings;
        readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly AlertLogic logic = new AlertLogic();
        readonly ToolStripMenuItem statusItem = new ToolStripMenuItem(), pauseItem = new ToolStripMenuItem("Pause alerts for 1 hour");
        readonly Control ui = new Control();
        DateTime pausedUntil = DateTime.MinValue;
        SettingsForm form;
        string lastIcon;

        public TrayApp(bool showSettings, EventWaitHandle wake)
        {
            bool firstRun = !File.Exists(Settings.FilePath);
            Settings = Settings.Load(Settings.FilePath);
            if (ui.Handle == IntPtr.Zero) throw new InvalidOperationException();

            ContextMenuStrip menu = new ContextMenuStrip();
            statusItem.Enabled = false;
            menu.Items.Add(statusItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Settings...", null, delegate { OpenSettings(false); });
            menu.Items.Add("Test alert", null, delegate { ShowAlert(Alert.Low, Settings, true); });
            pauseItem.Click += delegate
            {
                pausedUntil = pauseItem.Checked ? DateTime.MinValue : DateTime.UtcNow.AddHours(1);
                logic.Reset();
                Poll();
            };
            menu.Items.Add(pauseItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, delegate { ExitThread(); });
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { OpenSettings(false); };

            timer.Interval = 10000;
            timer.Tick += delegate { Poll(); };
            timer.Start();
            Poll();
            tray.Visible = true;

            if (wake != null)
            {
                Thread t = new Thread(delegate()
                {
                    while (true)
                    {
                        wake.WaitOne();
                        try { ui.BeginInvoke((MethodInvoker)delegate { OpenSettings(false); }); } catch (Exception) { return; }
                    }
                });
                t.IsBackground = true;
                t.Start();
            }
            if (showSettings || firstRun) OpenSettings(firstRun);
        }

        public void Apply(Settings s) { Settings = s; logic.Reset(); lastIcon = null; Poll(); }

        void Poll()
        {
            Battery b = Battery.Read();
            bool paused = DateTime.UtcNow < pausedUntil;
            pauseItem.Checked = paused;
            statusItem.Text = b.Describe();
            tray.Text = "Battery: " + b.Describe() + (paused ? " (alerts paused)" : "");
            string key = b.Describe();
            if (key != lastIcon)
            {
                Icon old = tray.Icon;
                tray.Icon = Ui.TrayIcon(b, Settings);
                if (old != null) old.Dispose();
                lastIcon = key;
            }
            if (form != null) form.UpdateStatus();
            FullScreenAlert.CloseIfSolved(b);
            if (paused) return;
            Alert a = logic.Check(b, Settings, DateTime.UtcNow);
            if (a != Alert.None) ShowAlert(a, Settings, false);
        }

        public void ShowAlert(Alert a, Settings s, bool test)
        {
            Battery b = Battery.Read();
            Popup.CloseCurrent();
            FullScreenAlert.CloseCurrent();
            string now = b.Present ? "Battery is at " + b.Percent + "%. " : "";
            bool low = a == Alert.Low;
            string title = (test ? "Test: " : "") + (low ? "Battery low" : "Battery charged");
            string message = now + (low ? "Plug in your charger." : "You can unplug the charger.");
            Color accent = low ? Ui.Red : Ui.Green;
            if (s.FullScreen) FullScreenAlert.Display(title, message, accent, test ? Alert.None : a);
            else Popup.Display(title, message, accent);
            if (s.SoundEnabled) Sound.Play(a == Alert.Low ? s.LowSound : s.HighSound, s.Volume);
        }

        void OpenSettings(bool firstRun)
        {
            if (form == null)
            {
                form = new SettingsForm(this, firstRun);
                form.FormClosed += delegate { form = null; };
                form.Show();
            }
            form.Activate();
        }

        protected override void ExitThreadCore()
        {
            timer.Stop();
            tray.Visible = false;
            tray.Dispose();
            base.ExitThreadCore();
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool quiet = false;
            foreach (string a in args)
            {
                if (a == "--tray") quiet = true;
                if (a.StartsWith("--demo=")) Battery.Demo = a.Substring(7);
            }
            bool first;
            using (EventWaitHandle wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\BatteryLevelNotification", out first))
            {
                if (!first) { wake.Set(); return; } // already running: open its settings instead
                Ui.Init();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                try { if (Startup.Enabled) Startup.Set(true); } catch (Exception) { } // keep path right if the exe moved
                Application.Run(new TrayApp(!quiet, wake));
            }
        }
    }
}
