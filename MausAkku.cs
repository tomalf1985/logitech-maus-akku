// Zeigt den Akkustand einer Logitech-Maus links auf der Taskleiste.
// Fragt die Maus direkt über das Logitech-Protokoll HID++ 2.0 ab (nur lesend).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

class BatteryInfo
{
    public string Name;
    public int Percent;
    public bool Charging;
    public bool Full;
}

static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct InterfaceData { public int Size; public Guid Class; public int Flags; public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential)]
    public struct Attributes { public int Size; public ushort Vid, Pid, Version; }
    [StructLayout(LayoutKind.Sequential)]
    public struct Caps
    {
        public ushort Usage, UsagePage, InputLength, OutputLength, FeatureLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 27)] public ushort[] Rest;
    }

    [DllImport("hid.dll")] public static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll")] public static extern bool HidD_GetAttributes(SafeFileHandle h, ref Attributes a);
    [DllImport("hid.dll")] public static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
    [DllImport("hid.dll")] public static extern bool HidD_FreePreparsedData(IntPtr p);
    [DllImport("hid.dll")] public static extern int HidP_GetCaps(IntPtr p, out Caps c);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr w, int flags);
    [DllImport("setupapi.dll")]
    public static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref InterfaceData data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
    public static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref InterfaceData d, IntPtr detail, int size, out int needed, IntPtr info);
    [DllImport("setupapi.dll")] public static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    public static extern SafeFileHandle CreateFile(string n, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr t);
    [StructLayout(LayoutKind.Sequential)] public struct Pt { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string n);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Pt p);
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string c, string n);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
    [DllImport("user32.dll")] public static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref Pt pos, ref Pt size, IntPtr src, ref Pt srcPos, int key, ref int blend, int flags);
    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr o);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();

    public static List<string> HidPaths()
    {
        var result = new List<string>();
        Guid g;
        HidD_GetHidGuid(out g);
        IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12); // vorhanden + Interface
        if (set == new IntPtr(-1)) return result;
        try
        {
            var d = new InterfaceData();
            d.Size = Marshal.SizeOf(typeof(InterfaceData));
            for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d); i++)
            {
                int needed;
                SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out needed, IntPtr.Zero);
                if (needed <= 0) continue;
                IntPtr buf = Marshal.AllocHGlobal(needed);
                try
                {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (SetupDiGetDeviceInterfaceDetail(set, ref d, buf, needed, out needed, IntPtr.Zero))
                        result.Add(Marshal.PtrToStringUni(IntPtr.Add(buf, 4)));
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return result;
    }
}

// Eine offene Verbindung zu einem Empfänger bzw. einer per Kabel verbundenen Maus.
class HidppChannel : IDisposable
{
    const int ReportLength = 20;
    const byte SoftwareId = 0x0B; // unterscheidet unsere Antworten von denen für G HUB
    readonly FileStream stream;
    byte[] buffer;
    Task<int> pending;

    HidppChannel(SafeFileHandle h) { stream = new FileStream(h, FileAccess.ReadWrite, ReportLength, true); }

    public static HidppChannel Open(string path)
    {
        if (path.IndexOf("vid_046d", StringComparison.OrdinalIgnoreCase) < 0) return null;
        var h = Native.CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
        if (h.IsInvalid) return null;
        IntPtr p;
        if (Native.HidD_GetPreparsedData(h, out p))
        {
            Native.Caps c;
            Native.HidP_GetCaps(p, out c);
            Native.HidD_FreePreparsedData(p);
            if ((c.UsagePage & 0xFF00) == 0xFF00 && c.InputLength == ReportLength && c.OutputLength == ReportLength)
                return new HidppChannel(h);
        }
        h.Dispose();
        return null;
    }

    // Liefert die Nutzdaten der Antwort oder null (keine Antwort / Fehler).
    public byte[] Request(byte device, byte feature, byte function, params byte[] args)
    {
        var msg = new byte[ReportLength];
        msg[0] = 0x11;
        msg[1] = device;
        msg[2] = feature;
        msg[3] = (byte)(function << 4 | SoftwareId);
        Array.Copy(args, 0, msg, 4, args.Length);
        if (!stream.WriteAsync(msg, 0, msg.Length).Wait(1000)) return null;

        int start = Environment.TickCount;
        while (true)
        {
            int left = 700 - (Environment.TickCount - start);
            if (left <= 0) return null;
            if (pending == null)
            {
                buffer = new byte[ReportLength];
                pending = stream.ReadAsync(buffer, 0, ReportLength);
            }
            if (!pending.Wait(left)) return null; // Lesevorgang bleibt für die nächste Anfrage offen
            byte[] r = buffer;
            pending = null;
            if (r[1] != device) continue;
            if (r[2] == 0xFF && r[3] == feature && r[4] == msg[3]) return null;
            if (r[2] != feature || r[3] != msg[3]) continue;
            var data = new byte[16];
            Array.Copy(r, 4, data, 0, 16);
            return data;
        }
    }

    // Index einer HID++-Funktion; 0 = nicht vorhanden oder Gerät antwortet nicht.
    public byte FeatureIndex(byte device, ushort id)
    {
        var r = Request(device, 0, 0, (byte)(id >> 8), (byte)id);
        return r == null ? (byte)0 : r[0];
    }

    public void Dispose()
    {
        if (pending != null) pending.ContinueWith(t => { var ignored = t.Exception; });
        stream.Dispose();
    }
}

static class MouseBattery
{
    public static BatteryInfo Read()
    {
        foreach (string path in Native.HidPaths())
        {
            try
            {
                using (var ch = HidppChannel.Open(path))
                {
                    if (ch == null) continue;
                    foreach (byte dev in new byte[] { 1, 2, 3, 4, 5, 6, 0xFF })
                    {
                        var info = ReadDevice(ch, dev);
                        if (info != null) return info;
                    }
                }
            }
            catch (Exception e)
            {
                // Gerät wurde z. B. gerade abgezogen: mit dem nächsten weitermachen.
                if (!(e is IOException || e is AggregateException || e is UnauthorizedAccessException)) throw;
            }
        }
        return null;
    }

    static BatteryInfo ReadDevice(HidppChannel ch, byte dev)
    {
        byte nameIdx = ch.FeatureIndex(dev, 0x0005);
        if (nameIdx == 0) return null;
        var type = ch.Request(dev, nameIdx, 2);
        if (type == null || type[0] != 3) return null; // 3 = Maus

        var info = new BatteryInfo();
        byte idx = ch.FeatureIndex(dev, 0x1004); // neuere Mäuse
        byte[] r;
        if (idx != 0)
        {
            r = ch.Request(dev, idx, 1);
            if (r == null) return null;
            info.Charging = r[2] == 1 || r[2] == 2;
            info.Full = r[2] == 3;
        }
        else
        {
            idx = ch.FeatureIndex(dev, 0x1000); // ältere Mäuse
            if (idx == 0) return null;
            r = ch.Request(dev, idx, 0);
            if (r == null) return null;
            info.Charging = r[2] == 1 || r[2] == 2 || r[2] == 4;
            info.Full = r[2] == 3;
        }
        info.Percent = Math.Min((int)r[0], 100);
        info.Name = ReadName(ch, dev, nameIdx);
        return info;
    }

    static string ReadName(HidppChannel ch, byte dev, byte idx)
    {
        var len = ch.Request(dev, idx, 0);
        if (len == null) return "Logitech-Maus";
        var sb = new StringBuilder();
        while (sb.Length < len[0])
        {
            var part = ch.Request(dev, idx, 1, (byte)sb.Length);
            if (part == null) break;
            string s = Encoding.ASCII.GetString(part).TrimEnd('\0');
            if (s.Length == 0) break;
            sb.Append(s);
        }
        if (sb.Length == 0) return "Logitech-Maus";
        return sb.ToString(0, Math.Min(sb.Length, len[0]));
    }
}

// Aussehen und Maße passen zur Anzeige des A50-Headsets (a50-tray.ps1), die links daneben liegt.
static class Painter
{
    public const int Left = 104;  // 14 Rand + 90 Breite der A50-Anzeige, bei 100 % Skalierung
    public const int Width = 92;
    public static readonly string[] ColorNames = { "Schwarz", "Rot", "Gelb", "Blau", "Pink" };
    public static readonly Color[] Colors = {
        Color.FromArgb(26, 26, 26), Color.FromArgb(220, 0, 0), Color.FromArgb(240, 180, 0),
        Color.FromArgb(0, 90, 220), Color.FromArgb(240, 30, 150)
    };
    static readonly string OwnFile = Path.Combine(Application.StartupPath, "maus-farbe.txt");
    static readonly string HeadsetFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"A50astro\a50-farbe.txt");
    static int chosen = ReadColor(OwnFile); // -1 = hier noch nichts gewählt

    static int ReadColor(string file)
    {
        try { return Array.IndexOf(ColorNames, File.ReadAllText(file).Trim()); }
        catch (IOException) { return -1; }
        catch (UnauthorizedAccessException) { return -1; }
    }

    // Eigene Auswahl, sonst die Farbe der A50-Anzeige; -1 = passend zur Taskleiste.
    public static int ColorIndex() { return chosen >= 0 ? chosen : ReadColor(HeadsetFile); }

    public static void Choose(int index)
    {
        chosen = index;
        try { File.WriteAllText(OwnFile, ColorNames[index]); }
        catch (IOException) { } // Farbe gilt dann bis zum Neustart
        catch (UnauthorizedAccessException) { }
    }

    public static Color ChosenColor(bool lightTaskbar)
    {
        int i = ColorIndex();
        return i >= 0 ? Colors[i] : lightTaskbar ? Color.FromArgb(26, 26, 26) : Color.White;
    }

    static Color Rainbow(double hue, int alpha)
    {
        Func<double, int> part = shift =>
        {
            double h = ((hue + shift) % 1 + 1) % 1 * 6;
            return (int)(70 + 185 * Math.Max(0, Math.Min(1, Math.Abs(h - 3) - 1))); // aufgehellt, damit Blau lesbar bleibt
        };
        return Color.FromArgb(alpha, part(0), part(2 / 3.0), part(1 / 3.0));
    }

    // Blitz: Regenbogen läuft in 8 s durch, die Helligkeit pulsiert alle 4 s.
    static Brush BoltBrush(int height, float u)
    {
        double t = (Environment.TickCount & int.MaxValue) / 1000.0;
        int alpha = (int)(255 * (0.7 + 0.3 * Math.Sin(t * 2 * Math.PI / 4)));
        var area = new RectangleF(0, height / 2f - 8 * u, 1, 16 * u);
        return new LinearGradientBrush(area, Rainbow(t / 8, alpha), Rainbow(t / 8 + 0.3, alpha), 90f)
            { WrapMode = WrapMode.TileFlipXY };
    }

    const int DimAlpha = 130; // Deckkraft ohne Laden, 255 = volle Helligkeit

    // Maus-Symbol und Prozentzahl: beim Laden hell mit Regenbogen-Blitz, sonst abgedunkelt, bis 20 % hell und rot.
    public static Bitmap Draw(BatteryInfo info, int height, bool lightTaskbar, Color color)
    {
        float u = height / 48f; // 48 Pixel = Taskleiste bei 100 % Skalierung
        if (info != null && info.Percent <= 20 && !info.Charging)
            color = lightTaskbar ? Color.FromArgb(196, 0, 0) : Color.FromArgb(255, 110, 110);
        else if (info == null || !info.Charging)
            color = Color.FromArgb(DimAlpha, color);
        int width = (int)(Width * u);
        var bmp = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        using (var icon = new Font("Segoe Fluent Icons", 18 * u, GraphicsUnit.Pixel))
        using (var font = new Font("Segoe UI Semibold", 15 * u, GraphicsUnit.Pixel))
        using (var brush = new SolidBrush(color))
        using (var format = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center })
        {
            g.Clear(Color.FromArgb(1, 128, 128, 128)); // fast unsichtbar, aber dadurch überall anklickbar
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            g.DrawString("\uE962", icon, brush, new RectangleF(0, 0, 26 * u, height), format);
            g.DrawString(info == null ? "– %" : info.Percent + " %", font, brush,
                new RectangleF(26 * u, 0, width - 26 * u, height), format);
            if (info != null && info.Charging)
            {
                float x = 74 * u, y = height / 2f - 8 * u;
                var shape = new[] {
                    new PointF(x + 7 * u, y), new PointF(x, y + 9 * u), new PointF(x + 4.5f * u, y + 9 * u),
                    new PointF(x + 3 * u, y + 16 * u), new PointF(x + 11 * u, y + 6 * u), new PointF(x + 6 * u, y + 6 * u)
                };
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var rainbow = BoltBrush(height, u)) g.FillPolygon(rainbow, shape);
            }
        }
        return bmp;
    }
}

// Das sichtbare Feld, ein Kindfenster der Taskleiste. Ein eigenes Fenster über der Taskleiste genügt nicht:
// Bei offenen Schnelleinstellungen (Ton, WLAN) hebt Windows die Taskleiste über alle normalen Fenster.
class Strip : Control
{
    readonly IntPtr taskbar;

    public Strip(IntPtr taskbar)
    {
        this.taskbar = taskbar;
        Cursor = Cursors.Hand;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.Style = 0x54000000;             // Child, Visible, ClipSiblings
            p.ExStyle = 0x80000 | 0x08000000; // Layered (als Kind nur mit MausAkku.manifest), NoActivate
            p.Parent = taskbar;
            return p;
        }
    }
}

// Hinweistext. Der ToolTip von Windows Forms erscheint über einem Kindfenster der Taskleiste nicht.
class Tip : NativeWindow
{
    [StructLayout(LayoutKind.Sequential)]
    struct Info
    {
        public int Size, Flags;
        public IntPtr Window, Id;
        public Native.Rect Area;
        public IntPtr Instance, Text;
    }

    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref Info info);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    readonly IntPtr target;

    public Tip(IntPtr target)
    {
        this.target = target;
        CreateHandle(new CreateParams { ClassName = "tooltips_class32", Style = unchecked((int)0x80000001), ExStyle = 0x8 }); // Popup + AlwaysTip, TopMost
        Send(0x432, 0, ""); // TTM_ADDTOOL
    }

    void Send(int msg, int w, string text)
    {
        IntPtr chars = Marshal.StringToHGlobalUni(text);
        // IdIsHwnd, Track, Absolute
        var info = new Info { Size = Marshal.SizeOf(typeof(Info)), Flags = 0x1 | 0x20 | 0x80, Window = target, Id = target, Text = chars };
        SendMessage(Handle, msg, new IntPtr(w), ref info);
        Marshal.FreeHGlobal(chars);
    }

    public void Show(string text, int x, int y)
    {
        Send(0x439, 0, text); // TTM_UPDATETIPTEXT
        SendMessage(Handle, 0x412, IntPtr.Zero, new IntPtr(y << 16 | x & 0xFFFF)); // TTM_TRACKPOSITION
        Send(0x411, 1, text); // TTM_TRACKACTIVATE
    }

    public void Hide() { Send(0x411, 0, ""); }
}

// Unsichtbares Hauptfenster: hält das Feld auf der Taskleiste, liest den Akku und zeigt das Menü.
class TaskbarWindow : Form
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "MausAkku";
    readonly System.Windows.Forms.Timer readTimer = new System.Windows.Forms.Timer();
    readonly System.Windows.Forms.Timer placeTimer = new System.Windows.Forms.Timer();
    readonly System.Windows.Forms.Timer boltTimer = new System.Windows.Forms.Timer();
    readonly ToolStripMenuItem autostart = new ToolStripMenuItem("Mit Windows starten");
    readonly ContextMenuStrip menu = new ContextMenuStrip();
    Tip tip;
    Strip strip;
    string tipText = "Maus-Akku wird gelesen …";
    BatteryInfo last;
    DateTime lastTime;
    Native.Rect bar;
    Color color;
    bool light, busy;

    public TaskbarWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        Text = "Maus-Akku";

        for (int i = 0; i < Painter.Colors.Length; i++)
        {
            int index = i;
            var swatch = new Bitmap(16, 16);
            using (var g = Graphics.FromImage(swatch))
            using (var brush = new SolidBrush(Painter.Colors[i])) g.FillRectangle(brush, 1, 1, 14, 14);
            menu.Items.Add(Painter.ColorNames[i], swatch, (s, e) => { Painter.Choose(index); Place(); });
        }
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Jetzt aktualisieren", null, (s, e) => ReadBattery());
        autostart.Click += (s, e) => ToggleAutostart();
        menu.Items.Add(autostart);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Beenden", null, (s, e) => Application.Exit());
        menu.Opening += (s, e) =>
        {
            autostart.Checked = AutostartValue() == Command();
            for (int i = 0; i < Painter.Colors.Length; i++)
                ((ToolStripMenuItem)menu.Items[i]).Checked = i == Painter.ColorIndex();
        };

        readTimer.Interval = 60000;
        readTimer.Tick += (s, e) => ReadBattery();
        boltTimer.Interval = 50;
        boltTimer.Tick += (s, e) => Render();
        placeTimer.Interval = 200;
        placeTimer.Tick += (s, e) => Place();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x80; // ToolWindow: nicht in Alt+Tab
            return p;
        }
    }

    // Das Hauptfenster selbst bleibt immer unsichtbar.
    protected override void SetVisibleCore(bool value)
    {
        base.SetVisibleCore(false);
        if (readTimer.Enabled) return;
        var h = Handle;
        readTimer.Start();
        placeTimer.Start();
        Place();
        ReadBattery();
    }

    // Hält das Feld in der Taskleiste. Bei Vollbild verschwindet es mit ihr.
    void Place()
    {
        IntPtr taskbar = Native.FindWindow("Shell_TrayWnd", null);
        Native.Rect r;
        if (taskbar == IntPtr.Zero || !Native.GetWindowRect(taskbar, out r)) return;
        if (strip == null || !Native.IsWindow(strip.Handle)) // Start oder Neustart des Explorers
        {
            if (!CreateStrip(taskbar)) return;
            bar = new Native.Rect(); // neu zeichnen
        }
        Update(r);
        KeepInFront(taskbar);
        boltTimer.Enabled = last != null && last.Charging && TaskbarUncovered(taskbar); // nur animieren, wenn man es sieht
    }

    bool CreateStrip(IntPtr taskbar)
    {
        var next = new Strip(taskbar);
        try { next.CreateControl(); var h = next.Handle; }
        catch (System.ComponentModel.Win32Exception) // geht nicht, solange die Schnelleinstellungen offen sind: später noch einmal
        {
            next.Dispose();
            return false;
        }
        next.MouseUp += (s, e) =>
        {
            Native.SetForegroundWindow(Handle); // sonst schließt das Menü nicht beim Klick daneben
            menu.Show(new Point(bar.Left + Painter.Left * (bar.Bottom - bar.Top) / 48, bar.Top), ToolStripDropDownDirection.AboveRight);
        };
        if (tip != null) tip.DestroyHandle();
        tip = new Tip(next.Handle);
        next.MouseHover += (s, e) => tip.Show(tipText, bar.Left + Painter.Left * (bar.Bottom - bar.Top) / 48, bar.Top - (bar.Bottom - bar.Top) / 2);
        next.MouseLeave += (s, e) => tip.Hide();
        next.MouseDown += (s, e) => tip.Hide();
        strip = next;
        return true;
    }

    // Der Inhalt der Taskleiste ist ein Geschwisterfenster und darf nicht vor dem Feld liegen.
    void KeepInFront(IntPtr taskbar)
    {
        IntPtr content = Native.FindWindowEx(taskbar, IntPtr.Zero, "Windows.UI.Composition.DesktopWindowContentBridge", null);
        if (content == IntPtr.Zero) return;
        for (IntPtr h = Native.GetWindow(strip.Handle, 3); h != IntPtr.Zero; h = Native.GetWindow(h, 3)) // 3 = davor
            if (h == content)
            {
                Native.SetWindowPos(strip.Handle, IntPtr.Zero, 0, 0, 0, 0, 0x1 | 0x2 | 0x10); // nach vorn, ohne Fokus
                return;
            }
    }

    void Update(Native.Rect r)
    {
        bool nowLight = Convert.ToInt32(Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "SystemUsesLightTheme", 0) ?? 0) == 1;
        Color nowColor = Painter.ChosenColor(nowLight);
        if (r.Equals(bar) && nowLight == light && nowColor == color) return;
        color = nowColor;
        bar = r;
        light = nowLight;
        Render();
    }

    // Prüft einen Punkt der Taskleiste direkt neben dem Feld.
    bool TaskbarUncovered(IntPtr taskbar)
    {
        var p = new Native.Pt { X = bar.Left + (Painter.Left + Painter.Width + 8) * (bar.Bottom - bar.Top) / 48, Y = (bar.Top + bar.Bottom) / 2 };
        return Native.GetAncestor(Native.WindowFromPoint(p), 2) == taskbar;
    }

    void Render()
    {
        int height = bar.Bottom - bar.Top;
        if (height <= 0 || strip == null || !Native.IsWindow(strip.Handle)) return;
        using (var bmp = Painter.Draw(last, height, light, color))
        {
            IntPtr screen = Native.GetDC(IntPtr.Zero);
            IntPtr dc = Native.CreateCompatibleDC(screen);
            IntPtr hbmp = bmp.GetHbitmap(Color.FromArgb(0));
            IntPtr old = Native.SelectObject(dc, hbmp);
            try
            {
                var pos = new Native.Pt { X = Painter.Left * height / 48, Y = 0 }; // innerhalb der Taskleiste
                var size = new Native.Pt { X = bmp.Width, Y = bmp.Height };
                var src = new Native.Pt();
                int blend = 0x01FF0000; // volle Deckkraft, Alpha pro Pixel
                Native.UpdateLayeredWindow(strip.Handle, screen, ref pos, ref size, dc, ref src, 0, ref blend, 2);
            }
            finally
            {
                Native.SelectObject(dc, old);
                Native.DeleteObject(hbmp);
                Native.DeleteDC(dc);
                Native.ReleaseDC(IntPtr.Zero, screen);
            }
        }
    }

    async void ReadBattery()
    {
        if (busy) return;
        busy = true;
        string text;
        try
        {
            BatteryInfo info = await Task.Run(() => MouseBattery.Read());
            if (info != null)
            {
                last = info;
                lastTime = DateTime.Now;
                text = info.Name + ": " + info.Percent + " %" + (info.Charging ? " (lädt)" : info.Full ? " (voll)" : "");
            }
            else if (last != null) // Maus schläft oder ist aus: letzten Wert behalten
                text = last.Name + ": " + last.Percent + " % (Stand " + lastTime.ToString("dd.MM. HH:mm") + ")";
            else
                text = "Keine Logitech-Maus erreichbar";
        }
        catch (Exception e) { text = "Fehler: " + e.Message; }
        busy = false;
        if (IsDisposed) return;
        readTimer.Interval = last == null ? 5000 : 60000; // bis zum ersten Wert schneller nachfragen
        tipText = text;
        Render();
    }

    static string Command() { return "\"" + Application.ExecutablePath + "\""; }

    static string AutostartValue()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
            return k == null ? null : k.GetValue(RunName) as string;
    }

    static void ToggleAutostart()
    {
        using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            if (AutostartValue() == Command()) k.DeleteValue(RunName, false);
            else k.SetValue(RunName, Command());
        }
    }
}

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--test") // Wert einmal ausgeben, ohne Anzeige
        {
            var i = MouseBattery.Read();
            Console.WriteLine(i == null ? "Keine Maus erreichbar"
                : i.Name + ": " + i.Percent + " %, laedt=" + i.Charging + ", voll=" + i.Full);
            return;
        }
        bool first;
        using (var mutex = new Mutex(true, "MausAkkuAnzeige", out first))
        {
            if (!first) return;
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.Run(new TaskbarWindow());
        }
    }
}
