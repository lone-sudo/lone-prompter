// Lone Prompter - private teleprompter and visual board for Windows 10 (2004+) and 11.
// C# 5 only, so the compiler that ships with Windows can build it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

static class Native
{
    public const uint WDA_EXCLUDEFROMCAPTURE = 0x11;
    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    public const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll")] public static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int index, int value);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("winmm.dll")] public static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] public static extern uint timeEndPeriod(uint ms);
}

class Row
{
    public Kind Kind;
    public string Text;
    public int Y, Height, Part;
}

class Prompter : Form
{
    const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

    readonly string root = AppDomain.CurrentDomain.BaseDirectory;
    readonly Timer frame = new Timer();
    readonly Timer watcher = new Timer();
    readonly Stopwatch clock = new Stopwatch();
    readonly NotifyIcon tray = new NotifyIcon();
    readonly List<Row> rows = new List<Row>();
    List<Part> parts = new List<Part>();
    readonly List<string> visuals = new List<string>();
    readonly List<Keys> hotkeys = new List<Keys>();

    Font font, small, codeFont, titleFont;
    Image picture, inline;
    float fontSize = 30f, offset, total, speedPerWord;
    int wpm = 120, lineHeight = 48, visual, part;
    bool playing, locked, boardMode, stepMode, hiddenFromCapture, timing;
    double countdown, elapsed, last;
    DateTime scriptStamp;
    string notice = "", scriptName = "", inlineName = "";

    string ScriptsPath { get { return Path.Combine(root, "scripts"); } }
    string ScriptPath { get { return Path.Combine(ScriptsPath, scriptName); } }
    string VisualsPath { get { return Path.Combine(root, "visuals"); } }
    string SettingsPath { get { return Path.Combine(root, "settings.txt"); } }

    public Prompter()
    {
        Text = "Lone Prompter";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.FromArgb(16, 16, 20);
        Opacity = 0.88;
        MinimumSize = new Size(320, 160);

        // Default place: top centre of the main screen, right under a laptop webcam.
        Rectangle area = Screen.PrimaryScreen.WorkingArea;
        Bounds = new Rectangle(area.Left + (area.Width - 620) / 2, area.Top, 620, 270);
        LoadSettings();

        small = new Font("Segoe UI", 9f);
        PrepareFiles();
        LoadVisuals();
        if (scriptName.Length == 0 || !File.Exists(ScriptPath)) scriptName = Scripts()[0];
        BuildTray();

        frame.Interval = 10;
        frame.Tick += delegate { Step(); };
        watcher.Interval = 1000;
        watcher.Tick += delegate
        {
            if (File.Exists(ScriptPath) && File.GetLastWriteTimeUtc(ScriptPath) != scriptStamp) LoadScript();
        };
        watcher.Start();
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams p = base.CreateParams;
            p.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
            return p;
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Protect();
        RegisterKeys();
        OpenScript(scriptName);
    }

    void Protect()
    {
        hiddenFromCapture = Native.SetWindowDisplayAffinity(Handle, Native.WDA_EXCLUDEFROMCAPTURE);
        Invalidate();
    }

    // ---------- files ----------

    void PrepareFiles()
    {
        Directory.CreateDirectory(VisualsPath);
        Directory.CreateDirectory(ScriptsPath);
        if (Directory.GetFiles(ScriptsPath, "*.txt").Length > 0) return;

        // First run: keep the script you already had, then add the samples.
        string old = Path.Combine(root, "script.txt");
        if (File.Exists(old)) File.Copy(old, Path.Combine(ScriptsPath, "01-my-script.txt"));
        string samples = Path.Combine(root, "samples");
        if (Directory.Exists(samples))
            foreach (string file in Directory.GetFiles(samples, "*.txt"))
                File.Copy(file, Path.Combine(ScriptsPath, Path.GetFileName(file)), true);
        if (Directory.GetFiles(ScriptsPath, "*.txt").Length == 0)
            File.WriteAllText(Path.Combine(ScriptsPath, "01-my-script.txt"), "Type your script here and save.");
    }

    List<string> Scripts()
    {
        PrepareFiles();
        List<string> names = new List<string>();
        foreach (string file in Directory.GetFiles(ScriptsPath, "*.txt")) names.Add(Path.GetFileName(file));
        names.Sort(StringComparer.OrdinalIgnoreCase);
        return names;
    }

    void OpenScript(string name)
    {
        Stop();
        scriptName = name;
        boardMode = false;
        part = 0;
        offset = 0;
        elapsed = 0;
        LoadScript();
        // Scripts that contain code start in step mode.
        stepMode = parts.Exists(delegate(Part p) { return p.Blocks.Exists(delegate(Block b) { return b.Kind == Kind.Code; }); });
        LayoutRows();
    }

    void NextScript()
    {
        List<string> names = Scripts();
        OpenScript(names[(names.IndexOf(scriptName) + 1) % names.Count]);
    }

    void LoadScript()
    {
        try
        {
            DateTime stamp = File.GetLastWriteTimeUtc(ScriptPath);
            string text = File.ReadAllText(ScriptPath, Encoding.UTF8);
            scriptStamp = stamp;
            parts = Script.Parse(text);
            part = Math.Min(part, parts.Count - 1);
            LayoutRows();
        }
        catch (IOException) { } // the editor is still saving; the watcher retries
    }

    // ---------- layout ----------

    void LayoutRows()
    {
        if (font != null) { font.Dispose(); codeFont.Dispose(); titleFont.Dispose(); }
        font = new Font("Segoe UI Semibold", fontSize);
        codeFont = new Font("Consolas", fontSize * 0.7f);
        titleFont = new Font("Segoe UI Semibold", fontSize * 0.55f);
        lineHeight = (int)(Measure("Ag", font).Height * 1.15);
        int codeHeight = (int)(Measure("Ag", codeFont).Height * 1.1);
        int titleHeight = (int)(Measure("Ag", titleFont).Height * 1.3);
        int width = Math.Max(100, ClientSize.Width - 40);
        int columns = Math.Max(16, width / Math.Max(1, Measure("0000000000", codeFont).Width / 10));

        rows.Clear();
        int y = 0, words = 0, spoken = 0;
        for (int p = 0; p < parts.Count; p++)
        {
            if (stepMode && p != part) continue;
            foreach (Block b in parts[p].Blocks)
            {
                if (b.Kind == Kind.Image) y = Add(Kind.Image, b.Text, y, 0, p);
                else if (b.Kind == Kind.Title) y = Add(Kind.Title, b.Text, y, titleHeight, p);
                else if (b.Kind == Kind.Code)
                {
                    string rest = b.Text;
                    string indent = new string(' ', Math.Min(columns / 2, rest.Length - rest.TrimStart().Length + 4));
                    while (rest.Length > columns)
                    {
                        y = Add(Kind.Code, rest.Substring(0, columns), y, codeHeight, p);
                        rest = indent + rest.Substring(columns);
                    }
                    y = Add(Kind.Code, rest, y, codeHeight, p);
                }
                else
                {
                    string line = "";
                    foreach (string word in b.Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (b.Kind == Kind.Text) words++;
                        string attempt = line.Length == 0 ? word : line + " " + word;
                        if (line.Length > 0 && Measure(attempt, font).Width > width)
                        {
                            y = Add(b.Kind, line, y, lineHeight, p);
                            if (b.Kind == Kind.Text) spoken += lineHeight;
                            line = word;
                        }
                        else line = attempt;
                    }
                    y = Add(b.Kind, line, y, lineHeight, p);
                    if (b.Kind == Kind.Text && line.Length > 0) spoken += lineHeight;
                }
            }
        }
        total = y;
        // Pixels to scroll for each spoken word. Code-only views use six words to a line.
        speedPerWord = words > 0 ? (float)spoken / words : lineHeight / 6f;
        offset = Math.Min(offset, MaxOffset);
        Invalidate();
    }

    static Size Measure(string text, Font f) { return TextRenderer.MeasureText(text, f, Size.Empty, Flags); }

    int Add(Kind kind, string text, int y, int height, int p)
    {
        Row r = new Row();
        r.Kind = kind; r.Text = text; r.Y = y; r.Height = height; r.Part = p;
        rows.Add(r);
        return y + height;
    }

    float MaxOffset { get { return Math.Max(0, total - lineHeight); } }

    void ScrollLines(int count) { offset = Math.Max(0, Math.Min(MaxOffset, offset + count * lineHeight)); Invalidate(); }

    // The part now at the reading line.
    int CurrentPart()
    {
        if (stepMode) return part;
        int found = 0;
        foreach (Row r in rows)
        {
            if (r.Y > offset + 1) break;
            found = r.Part;
        }
        return found;
    }

    void GoToPart(int index)
    {
        part = Math.Max(0, Math.Min(parts.Count - 1, index));
        if (stepMode) { Stop(); offset = 0; LayoutRows(); return; }
        Row first = rows.Find(delegate(Row r) { return r.Part == part; });
        if (first != null) offset = Math.Min(first.Y, MaxOffset);
        Invalidate();
    }

    void ToggleStepMode()
    {
        Stop();
        part = CurrentPart();
        boardMode = false;
        stepMode = !stepMode;
        offset = 0;
        LayoutRows();
        if (!stepMode) GoToPart(part);
    }

    // The image belonging to what is on screen now, or "" for none.
    string ActiveImage()
    {
        string name = "";
        int owner = -1;
        foreach (Row r in rows)
        {
            if (!stepMode && r.Y > offset + lineHeight) break;
            if (r.Part != owner) { owner = r.Part; name = ""; }
            if (r.Kind == Kind.Image) name = r.Text;
        }
        return name;
    }

    Image InlineImage(string name)
    {
        if (name == inlineName) return inline;
        if (inline != null) { inline.Dispose(); inline = null; }
        inlineName = name;
        try
        {
            using (Image source = Image.FromFile(Path.Combine(VisualsPath, Path.GetFileName(name)))) inline = new Bitmap(source);
        }
        catch (Exception) { } // missing or broken file: the status bar says so
        return inline;
    }

    void ToggleBoard()
    {
        Stop();
        string wanted = boardMode ? "" : ActiveImage();
        boardMode = !boardMode;
        if (!boardMode) return;
        LoadVisuals();
        int at = visuals.FindIndex(delegate(string f) { return string.Equals(Path.GetFileName(f), wanted, StringComparison.OrdinalIgnoreCase); });
        if (at >= 0) ShowVisual(at);
    }

    void LoadVisuals()
    {
        visuals.Clear();
        foreach (string file in Directory.GetFiles(VisualsPath))
        {
            string ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".gif") visuals.Add(file);
        }
        visuals.Sort(StringComparer.OrdinalIgnoreCase);
        ShowVisual(visual);
    }

    void ShowVisual(int index)
    {
        if (picture != null) { picture.Dispose(); picture = null; }
        notice = "";
        if (visuals.Count == 0) { visual = 0; Invalidate(); return; }
        visual = (index % visuals.Count + visuals.Count) % visuals.Count;
        try
        {
            // Copy the image so the file is not locked while you edit it.
            using (Image source = Image.FromFile(visuals[visual])) picture = new Bitmap(source);
        }
        catch (Exception) { notice = "Cannot open " + Path.GetFileName(visuals[visual]); }
        Invalidate();
    }

    // ---------- playback ----------

    void Step()
    {
        double now = clock.Elapsed.TotalSeconds;
        double dt = now - last;
        last = now;
        if (countdown > 0) countdown -= dt;
        else
        {
            elapsed += dt;
            offset += (float)(speedPerWord * wpm / 60.0 * dt);
            if (offset >= MaxOffset) { offset = MaxOffset; Stop(); }
        }
        Invalidate();
    }

    void Play()
    {
        if (playing) { Stop(); return; }
        boardMode = false;
        playing = true;
        countdown = 3;
        clock.Restart();
        last = 0;
        if (!timing) { Native.timeBeginPeriod(1); timing = true; }
        frame.Start();
    }

    void Stop()
    {
        playing = false;
        countdown = 0;
        frame.Stop();
        if (timing) { Native.timeEndPeriod(1); timing = false; }
        Invalidate();
    }

    void Restart() { Stop(); offset = 0; elapsed = 0; part = 0; if (stepMode) LayoutRows(); Invalidate(); }

    void ToggleLock()
    {
        locked = !locked;
        int style = Native.GetWindowLong(Handle, Native.GWL_EXSTYLE);
        style = locked ? style | Native.WS_EX_TRANSPARENT : style & ~Native.WS_EX_TRANSPARENT;
        Native.SetWindowLong(Handle, Native.GWL_EXSTYLE, style);
        Invalidate();
    }

    void ChangeFont(int delta)
    {
        float before = lineHeight;
        fontSize = Math.Max(16f, Math.Min(72f, fontSize + delta));
        LayoutRows();
        offset = Math.Min(MaxOffset, offset * lineHeight / before); // stay on roughly the same line
    }

    // ---------- hotkeys and tray ----------

    void RegisterKeys()
    {
        hotkeys.Clear();
        hotkeys.AddRange(new[] { Keys.Enter, Keys.F, Keys.S, Keys.B, Keys.R, Keys.V, Keys.N, Keys.P,
            Keys.D, Keys.M, Keys.O, Keys.T, Keys.H, Keys.E, Keys.Oemplus, Keys.OemMinus, Keys.Q });
        List<string> taken = new List<string>();
        for (int i = 0; i < hotkeys.Count; i++)
        {
            uint mods = Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT;
            if (!Native.RegisterHotKey(Handle, i, mods, (uint)hotkeys[i])) taken.Add(hotkeys[i].ToString());
        }
        if (taken.Count > 0)
            tray.ShowBalloonTip(5000, "Some shortcuts are taken by another app",
                "Ctrl+Alt+ " + string.Join(", ", taken.ToArray()), ToolTipIcon.Warning);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312) { OnHotkey(hotkeys[m.WParam.ToInt32()]); return; }
        base.WndProc(ref m);
        // Borderless window: drag anywhere to move, drag an edge to resize.
        if (m.Msg == 0x84 && !locked)
        {
            long lp = m.LParam.ToInt64();
            Point p = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
            bool left = p.X < 10, right = p.X > ClientSize.Width - 10;
            bool top = p.Y < 10, bottom = p.Y > ClientSize.Height - 10;
            int hit = top && left ? 13 : top && right ? 14 : bottom && left ? 16 : bottom && right ? 17
                : left ? 10 : right ? 11 : top ? 12 : bottom ? 15 : 2;
            m.Result = (IntPtr)hit;
        }
    }

    protected override void OnResizeEnd(EventArgs e)
    {
        base.OnResizeEnd(e);
        LayoutRows();
    }

    void OnHotkey(Keys key)
    {
        switch (key)
        {
            case Keys.Enter: Play(); break;
            case Keys.F: wpm = Math.Min(260, wpm + 10); break;
            case Keys.S: wpm = Math.Max(60, wpm - 10); break;
            case Keys.B: ScrollLines(-3); break;
            case Keys.D: ScrollLines(3); break;
            case Keys.R: Restart(); break;
            case Keys.V: ToggleBoard(); break;
            case Keys.N: if (boardMode) ShowVisual(visual + 1); else GoToPart(CurrentPart() + 1); break;
            case Keys.P: if (boardMode) ShowVisual(visual - 1); else GoToPart(CurrentPart() - 1); break;
            case Keys.M: ToggleStepMode(); break;
            case Keys.O: NextScript(); break;
            case Keys.T: ToggleLock(); break;
            case Keys.H: Stop(); Visible = !Visible; if (Visible) Protect(); break;
            case Keys.E: Process.Start("notepad.exe", "\"" + ScriptPath + "\""); break;
            case Keys.Oemplus: ChangeFont(2); break;
            case Keys.OemMinus: ChangeFont(-2); break;
            case Keys.Q: Close(); break;
        }
        Invalidate();
    }

    void BuildTray()
    {
        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Items.Add("Play / pause", null, delegate { Play(); });
        ToolStripMenuItem pick = new ToolStripMenuItem("Scripts");
        pick.DropDownItems.Add("(loading)");
        menu.Opening += delegate
        {
            pick.DropDownItems.Clear();
            foreach (string name in Scripts())
            {
                string chosen = name;
                ToolStripMenuItem item = new ToolStripMenuItem(name, null, delegate { OpenScript(chosen); });
                item.Checked = name == scriptName;
                pick.DropDownItems.Add(item);
            }
        };
        menu.Items.Add(pick);
        menu.Items.Add("Edit script", null, delegate { OnHotkey(Keys.E); });
        menu.Items.Add("Open scripts folder", null, delegate { Process.Start("explorer.exe", "\"" + ScriptsPath + "\""); });
        menu.Items.Add("Next step / visual", null, delegate { OnHotkey(Keys.N); });
        menu.Items.Add("Previous step / visual", null, delegate { OnHotkey(Keys.P); });
        menu.Items.Add("Step mode on / off", null, delegate { ToggleStepMode(); });
        menu.Items.Add("Open visuals folder", null, delegate { Process.Start("explorer.exe", "\"" + VisualsPath + "\""); });
        menu.Items.Add("Lock / unlock (click-through)", null, delegate { ToggleLock(); });
        menu.Items.Add("Show / hide", null, delegate { OnHotkey(Keys.H); });
        menu.Items.Add("Quit", null, delegate { Close(); });
        tray.Icon = SystemIcons.Application;
        tray.Text = "Lone Prompter";
        tray.ContextMenuStrip = menu;
        tray.Visible = true;
    }

    // ---------- drawing ----------

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        int w = ClientSize.Width, h = ClientSize.Height;
        const int bar = 22;
        g.SetClip(new Rectangle(0, 0, w, h - bar));

        if (boardMode)
        {
            if (picture != null)
            {
                float scale = Math.Min((w - 16f) / picture.Width, (h - bar - 16f) / picture.Height);
                float pw = picture.Width * scale, ph = picture.Height * scale;
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.DrawImage(picture, (w - pw) / 2, (h - bar - ph) / 2, pw, ph);
            }
            else Center(g, notice.Length > 0 ? notice : "Put PNG or JPG files in the visuals folder", small, Color.Gainsboro, w, h - bar);
        }
        else if (font != null)
        {
            const int readY = 14; // reading line sits high, close to the camera
            string wanted = ActiveImage();
            Image image = wanted.Length > 0 ? InlineImage(wanted) : null;
            int textBottom = h - bar;
            if (image != null)
            {
                textBottom = Math.Min(h - bar, Math.Max(readY + 2 * lineHeight, (h - bar) * 45 / 100));
                float room = h - bar - textBottom - 8;
                if (room > 20)
                {
                    float scale = Math.Min((w - 16f) / image.Width, room / image.Height);
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    g.DrawImage(image, (w - image.Width * scale) / 2, textBottom + 4, image.Width * scale, image.Height * scale);
                }
                g.SetClip(new Rectangle(0, 0, w, textBottom));
            }
            using (SolidBrush mark = new SolidBrush(Color.FromArgb(0, 200, 150)))
                g.FillRectangle(mark, 4, readY + 4, 6, lineHeight - 8);
            foreach (Row r in rows)
            {
                int y = readY + r.Y - (int)offset;
                if (y > textBottom) break;
                if (r.Height == 0 || y + r.Height < 0) continue;
                bool passed = y < readY - r.Height / 2;
                Font f = r.Kind == Kind.Code ? codeFont : r.Kind == Kind.Title ? titleFont : font;
                Color colour = passed ? Color.DimGray : r.Kind == Kind.Code ? Color.PaleGreen
                    : r.Kind == Kind.Cue ? Color.Gold : r.Kind == Kind.Title ? Color.DeepSkyBlue : Color.White;
                int x = r.Kind == Kind.Code ? 20 : (w - TextRenderer.MeasureText(g, r.Text, f, Size.Empty, Flags).Width) / 2;
                TextRenderer.DrawText(g, r.Text, f, new Point(x, y), colour, Flags | TextFormatFlags.PreserveGraphicsClipping);
            }
            if (countdown > 0)
            {
                g.SetClip(new Rectangle(0, 0, w, h - bar));
                using (Font big = new Font("Segoe UI", 54f, FontStyle.Bold))
                    Center(g, Math.Ceiling(countdown).ToString(CultureInfo.InvariantCulture) + "  breathe", big, Color.Gold, w, h - bar);
            }
        }

        g.ResetClip();
        string state = boardMode
            ? "BOARD " + (visuals.Count == 0 ? 0 : visual + 1) + "/" + visuals.Count
            : (playing ? "PLAYING" : "PAUSED") + "  " + wpm + " wpm  " + TimeSpan.FromSeconds(elapsed).ToString(@"mm\:ss")
              + "  " + (stepMode ? "STEP " : "part ") + (CurrentPart() + 1) + "/" + parts.Count + "  " + scriptName;
        state += locked ? "  LOCKED" : "  Ctrl+Alt+T locks";
        if (!boardMode && ActiveImage().Length > 0 && inline == null) state = "Missing image: visuals\\" + ActiveImage();
        if (!hiddenFromCapture) state = "WARNING: this window WILL show in recordings";
        TextRenderer.DrawText(g, state, small, new Point(8, h - bar + 2), hiddenFromCapture ? Color.Gray : Color.OrangeRed, Flags);
    }

    static void Center(Graphics g, string text, Font f, Color c, int w, int h)
    {
        TextRenderer.DrawText(g, text, f, new Rectangle(0, 0, w, h), c,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
    }

    // ---------- settings ----------

    void LoadSettings()
    {
        try
        {
            string[] v = File.ReadAllText(SettingsPath).Split(',');
            Rectangle saved = new Rectangle(int.Parse(v[0]), int.Parse(v[1]), int.Parse(v[2]), int.Parse(v[3]));
            foreach (Screen s in Screen.AllScreens)
                if (s.WorkingArea.IntersectsWith(saved)) { Bounds = saved; break; }
            fontSize = float.Parse(v[4], CultureInfo.InvariantCulture);
            wpm = int.Parse(v[5]);
            if (v.Length > 6) scriptName = v[6];
        }
        catch (Exception) { } // first run or a damaged file: keep the defaults
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        Stop();
        for (int i = 0; i < hotkeys.Count; i++) Native.UnregisterHotKey(Handle, i);
        tray.Visible = false;
        try
        {
            File.WriteAllText(SettingsPath, string.Join(",", new[] { Left.ToString(), Top.ToString(),
                Width.ToString(), Height.ToString(), fontSize.ToString(CultureInfo.InvariantCulture), wpm.ToString(), scriptName.Replace(",", "") }));
        }
        catch (IOException) { }
        base.OnFormClosing(e);
    }

    [STAThread]
    static void Main()
    {
        bool first;
        using (new System.Threading.Mutex(true, "LonePrompter", out first))
        {
            if (!first) return;
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.Run(new Prompter());
        }
    }
}
