using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        string test = args.Length == 2 && args[0] == "--smoke-test" ? args[1] : null;
        using (var instance = new Mutex(false, @"Local\LonelyMoonDesktopPet"))
        {
            bool owns;
            try { owns = test != null || instance.WaitOne(0); }
            catch (AbandonedMutexException) { owns = true; }
            if (!owns) return;
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                using (var pet = new PetWindow(test)) Application.Run(pet);
            }
            catch (Exception error)
            {
                if (test != null)
                {
                    File.WriteAllText(test, error.ToString());
                    Environment.ExitCode = 1;
                }
                else MessageBox.Show("孤月没能启动。\n\n" + error.Message, "孤月桌宠",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { if (test == null) instance.ReleaseMutex(); }
        }
    }
}

internal sealed class PetWindow : Form
{
    private sealed class Animation
    {
        public readonly Bitmap[] Frames;
        public readonly int[] Sequence;
        public readonly int FrameMs;
        public readonly bool Loop;

        public Animation(string key, int count, int milliseconds, bool loop, params int[] sequence)
        {
            Frames = new Bitmap[count];
            for (int i = 0; i < count; i++)
            {
                using (var input = Assembly.GetExecutingAssembly().GetManifestResourceStream(key + i + ".png"))
                using (var png = new Bitmap(input))
                    Frames[i] = new Bitmap(png);
            }
            Sequence = sequence;
            FrameMs = milliseconds;
            Loop = loop;
        }

        public int FrameAt(double age)
        {
            int index = (int)(age / FrameMs);
            return Sequence[Loop ? index % Sequence.Length : Math.Min(index, Sequence.Length - 1)];
        }
    }

    private readonly Dictionary<string, Animation> clips = new Dictionary<string, Animation>();
    private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    private readonly Random random = new Random();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly ContextMenuStrip menu = new ContextMenuStrip();
    private readonly NotifyIcon tray = new NotifyIcon();
    private readonly ToolStripMenuItem roamItem, topItem, showItem;
    private readonly string testPath;
    private LayeredSurface surface;
    private Animation paintedClip;
    private int paintedFrame, paintedDirection;
    private bool placed, dragging, dragMoved, menuOpen, roaming = true;
    private Point dragOrigin, dragWindow;
    private string state = "idle";
    private double age, previousTick, nextRoam = 7500, duration, x;
    private int facing = 1, scale = 100, testStage;

    public PetWindow(string testPath)
    {
        this.testPath = testPath;
        Text = "孤月桌宠";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        Size = SpriteSize();
        Rectangle work = Screen.PrimaryScreen.WorkingArea;
        Location = new Point(work.Right - Width - 38, work.Bottom - Height - 16);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

        clips.Add("idle", new Animation("idle", 6, 390, true, 0, 0, 1, 1, 2, 3, 4, 5, 0));
        clips.Add("walk", new Animation("walk", 4, 135, true, 0, 1, 2, 3));
        clips.Add("run", new Animation("run", 4, 104, true, 0, 1, 2, 3));
        clips.Add("sit", new Animation("sit", 4, 440, false, 0, 1, 2, 3));
        clips.Add("sleep", new Animation("sleep", 4, 650, true, 0, 1, 2, 3, 3, 2, 1));
        foreach (string special in new[] { "code", "tea", "cat", "heart", "music" })
            clips.Add(special, new Animation(special, 1, 1000, false, 0));

        menu.Items.Add(new ToolStripLabel("  孤月  ·  月下像素桌宠") {
            ForeColor = Color.FromArgb(106, 80, 128),
            Font = new Font(menu.Font, FontStyle.Bold)
        });
        menu.Items.Add(new ToolStripSeparator());
        Add(menu.Items, "待机 / 唤醒", delegate { Change("idle", 0); nextRoam = clock.Elapsed.TotalMilliseconds + 9000; });
        Add(menu.Items, "走一走", delegate { StartMove(false); });
        Add(menu.Items, "跑一跑", delegate { StartMove(true); });
        Add(menu.Items, "坐下休息", delegate { Change("sit", 0); });
        Add(menu.Items, "趴下睡觉", delegate { Change("sleep", 0); });
        var actions = Add(menu.Items, "陪伴动作", null);
        Add(actions.DropDownItems, "写代码", delegate { Change("code", 8500); });
        Add(actions.DropDownItems, "喝热茶", delegate { Change("tea", 5500); });
        Add(actions.DropDownItems, "抱小猫", delegate { Change("cat", 7500); });
        Add(actions.DropDownItems, "听音乐", delegate { Change("music", 8500); });
        Add(actions.DropDownItems, "送一颗心", delegate { Change("heart", 3500); });
        menu.Items.Add(new ToolStripSeparator());
        roamItem = Add(menu.Items, "自动走动", delegate {
            roaming = !roaming;
            if (!roaming && IsMoving) Change("idle", 0);
            nextRoam = clock.Elapsed.TotalMilliseconds + 7000;
        });
        topItem = Add(menu.Items, "总在最前", delegate { TopMost = !TopMost; });
        var sizes = Add(menu.Items, "大小", null);
        foreach (int value in new[] { 75, 100, 125, 150, 200 })
        {
            int captured = value;
            var item = Add(sizes.DropDownItems, captured + "%", delegate { ChangeScale(captured); });
            item.Tag = captured;
        }
        showItem = Add(menu.Items, "暂时隐藏", delegate { ToggleVisibility(); });
        menu.Items.Add(new ToolStripSeparator());
        Add(menu.Items, "退出孤月", delegate { Close(); });
        menu.Opening += delegate {
            menuOpen = true;
            roamItem.Checked = roaming;
            topItem.Checked = TopMost;
            showItem.Text = Visible ? "暂时隐藏" : "显示孤月";
            foreach (ToolStripMenuItem item in sizes.DropDownItems)
                item.Checked = (int)item.Tag == scale;
        };
        menu.Closed += delegate {
            menuOpen = false;
            nextRoam = Math.Max(nextRoam, clock.Elapsed.TotalMilliseconds + 5000);
        };

        tray.Icon = Icon;
        tray.Text = "孤月桌宠 · 双击显示或隐藏";
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += delegate { ToggleVisibility(); };

        timer.Interval = 30;
        timer.Tick += delegate { Tick(); };
    }

    private static ToolStripMenuItem Add(ToolStripItemCollection items, string text, Action callback)
    {
        var item = new ToolStripMenuItem(text);
        if (callback != null) item.Click += delegate { callback(); };
        items.Add(item);
        return item;
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            // Per-pixel alpha, no taskbar entry, and clicks do not interrupt typing.
            cp.ExStyle |= 0x00080000 | 0x00000080 | 0x08000000;
            return cp;
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        placed = true;
        if (testPath == null) tray.Visible = true;
        previousTick = clock.Elapsed.TotalMilliseconds;
        nextRoam += previousTick;
        PaintSprite(true);
        timer.Start();
    }

    private bool IsMoving { get { return state == "walk" || state == "run"; } }

    private void Change(string animation, double milliseconds)
    {
        state = animation;
        duration = milliseconds;
        age = 0;
        PaintSprite(false);
    }

    private void StartMove(bool run)
    {
        if (!Visible) Show();
        Rectangle bounds = Screen.FromRectangle(Bounds).WorkingArea;
        int available = Math.Max(0, bounds.Width - Width);
        if (available == 0) return;
        x = Left;
        facing = x - bounds.Left < 60 ? 1
            : bounds.Right - (x + Width) < 60 ? -1
            : random.Next(2) == 0 ? -1 : 1;
        Change(run ? "run" : "walk", run ? 1550 : random.Next(1900, 3000));
    }

    private void Tick()
    {
        double now = clock.Elapsed.TotalMilliseconds;
        double dt = Math.Max(0, Math.Min(75, now - previousTick));
        previousTick = now;
        if (testPath != null) RunSmokeStep(now);
        if (!Visible || menuOpen) return;
        if (dragging)
        {
            FollowDrag();
            if ((Native.GetAsyncKeyState(1) & 0x8000) == 0) FinishDrag();
            return;
        }

        age += dt;
        bool moved = false;
        if (IsMoving)
        {
            Rectangle area = Screen.FromRectangle(Bounds).WorkingArea;
            double speed = (state == "run" ? 184 : 72) * scale / 100.0;
            x += facing * speed * dt / 1000.0;
            int right = Math.Max(area.Left, area.Right - Width);
            if (x <= area.Left || x >= right)
            {
                x = Math.Max(area.Left, Math.Min(x, right));
                facing = x <= area.Left ? 1 : -1;
            }
            Point next = Clamp(new Point((int)Math.Round(x), Top), area);
            moved = next != Location;
            if (moved) Location = next;
        }
        if (duration > 0 && age >= duration)
        {
            nextRoam = now + random.Next(6500, 14500);
            Change("idle", 0);
        }
        else if (state == "idle" && roaming && now >= nextRoam)
        {
            StartMove(random.Next(5) == 0);
            nextRoam = now + 7000;
        }
        PaintSprite(moved);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        dragging = true;
        dragMoved = false;
        dragOrigin = Cursor.Position;
        dragWindow = Location;
        if (IsMoving) Change("idle", 0);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragging) FollowDrag();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left && dragging) FinishDrag();
        if (e.Button == MouseButtons.Right) menu.Show(Cursor.Position);
    }

    private void FollowDrag()
    {
        Point p = Cursor.Position;
        int dx = p.X - dragOrigin.X;
        int dy = p.Y - dragOrigin.Y;
        if (!dragMoved && Math.Abs(dx) + Math.Abs(dy) < 5) return;
        dragMoved = true;
        Point next = Clamp(new Point(dragWindow.X + dx, dragWindow.Y + dy),
            Screen.FromPoint(p).WorkingArea);
        if (next != Location)
        {
            Location = next;
            PaintSprite(true);
        }
    }

    private void FinishDrag()
    {
        dragging = false;
        Capture = false;
        nextRoam = clock.Elapsed.TotalMilliseconds + 7500;
        if (dragMoved) return;
        if (state == "sleep" || state == "sit") Change("idle", 0);
        else Change("heart", 2000);
    }

    private Point Clamp(Point location, Rectangle area)
    {
        return new Point(
            Math.Max(area.Left, Math.Min(location.X, area.Right - Width)),
            Math.Max(area.Top, Math.Min(location.Y, area.Bottom - Height)));
    }

    private Size SpriteSize()
    {
        return new Size(150 * scale / 100, 140 * scale / 100);
    }

    private void ChangeScale(int value)
    {
        Point anchor = new Point(Left + Width / 2, Bottom);
        scale = value;
        Size = SpriteSize();
        Location = Clamp(new Point(anchor.X - Width / 2, anchor.Y - Height),
            Screen.FromPoint(anchor).WorkingArea);
        x = Left;
        if (surface != null) { surface.Dispose(); surface = null; }
        PaintSprite(true);
    }

    private void ToggleVisibility()
    {
        if (Visible) Hide();
        else
        {
            Show();
            Location = Clamp(Location, Screen.FromRectangle(Bounds).WorkingArea);
            nextRoam = clock.Elapsed.TotalMilliseconds + 7500;
            PaintSprite(true);
        }
    }

    private void PaintSprite(bool reposition)
    {
        if (!placed || !Visible) return;
        Animation clip = clips[state];
        int frame = clip.FrameAt(age);
        int direction = IsMoving ? facing : 1;
        bool redraw = surface == null || clip != paintedClip || frame != paintedFrame
            || direction != paintedDirection;
        if (!reposition && !redraw) return;
        if (surface == null) surface = new LayeredSurface(Width, Height);
        if (redraw)
        {
            surface.Draw(clip.Frames[frame], direction < 0);
            paintedClip = clip;
            paintedFrame = frame;
            paintedDirection = direction;
        }
        surface.Show(Handle, Left, Top);
    }

    private void RunSmokeStep(double now)
    {
        if (testStage == 0 && now > 160)
        {
            foreach (Animation clip in clips.Values)
                foreach (Bitmap frame in clip.Frames)
                    if (frame.Width != 150 || frame.Height != 140 || frame.GetPixel(0, 0).A != 0)
                        throw new InvalidDataException("Invalid frame dimensions or alpha.");
            if (surface == null || paintedClip != clips["idle"])
                throw new InvalidOperationException("Window did not render the idle sprite.");
            testStage++;
            Point origin = Location;
            StartMove(true);
            dragOrigin = origin;
        }
        else if (testStage == 1 && now > 540)
        {
            if (paintedClip != clips["run"] || Location == dragOrigin)
                throw new InvalidOperationException("Running did not advance or move the pet.");
            testStage++;
            menu.Show(new Point(Left, Top));
        }
        else if (testStage == 2 && now > 780)
        {
            if (!menu.Visible || !menuOpen || !topItem.Checked)
                throw new InvalidOperationException("Pet menu failed to open.");
            menu.Close();
            ((ToolStripMenuItem)menu.Items[6]).PerformClick();
            if (paintedClip != clips["sleep"])
                throw new InvalidOperationException("Pet menu failed to switch to sleep.");
            ChangeScale(150);
            if (Width != 225 || Height != 210)
                throw new InvalidOperationException("Scale failed.");
            ToggleVisibility();
            if (Visible) throw new InvalidOperationException("Pet did not hide.");
            ToggleVisibility();
            if (!Visible) throw new InvalidOperationException("Pet did not come back.");
            testStage++;
        }
        else if (testStage == 3 && now > 1200)
        {
            File.WriteAllText(testPath, "PASS: transparent frames, layered window, running, menu, sleep, resizing, hide/show.");
            Close();
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        timer.Stop();
        tray.Visible = false;
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            tray.Dispose();
            menu.Dispose();
            if (surface != null) surface.Dispose();
            foreach (Animation clip in clips.Values)
                foreach (Bitmap frame in clip.Frames) frame.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class LayeredSurface : IDisposable
{
    private readonly int width, height;
    private IntPtr dc, dib, old;
    private Bitmap bitmap;

    public LayeredSurface(int width, int height)
    {
        this.width = width;
        this.height = height;
        var info = new Native.BitmapInfo {
            Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32
        };
        try
        {
            dc = Native.CreateCompatibleDC(IntPtr.Zero);
            if (dc == IntPtr.Zero) throw new Win32Exception();
            IntPtr pixels;
            dib = Native.CreateDIBSection(dc, ref info, 0, out pixels, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero) throw new Win32Exception();
            old = Native.SelectObject(dc, dib);
            if (old == IntPtr.Zero || old == new IntPtr(-1)) throw new Win32Exception();
            bitmap = new Bitmap(width, height, width * 4, PixelFormat.Format32bppPArgb, pixels);
        }
        catch { Dispose(); throw; }
    }

    public void Draw(Bitmap sprite, bool mirrored)
    {
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            if (mirrored) { g.TranslateTransform(width, 0); g.ScaleTransform(-1, 1); }
            g.DrawImage(sprite, new Rectangle(0, 0, width, height), 0, 0,
                sprite.Width, sprite.Height, GraphicsUnit.Pixel);
        }
    }

    public void Show(IntPtr win, int x, int y)
    {
        var dest = new Native.Vec(x, y);
        var size = new Native.Vec(width, height);
        var src = new Native.Vec(0, 0);
        var mix = new Native.Blend { ConstantAlpha = 255, AlphaFormat = 1 };
        if (!Native.UpdateLayeredWindow(win, IntPtr.Zero, ref dest, ref size, dc,
            ref src, 0, ref mix, 2)) throw new Win32Exception();
    }

    public void Dispose()
    {
        if (bitmap != null) { bitmap.Dispose(); bitmap = null; }
        if (old != IntPtr.Zero && old != new IntPtr(-1)) Native.SelectObject(dc, old);
        if (dib != IntPtr.Zero) { Native.DeleteObject(dib); dib = IntPtr.Zero; }
        if (dc != IntPtr.Zero) { Native.DeleteDC(dc); dc = IntPtr.Zero; }
        old = IntPtr.Zero;
    }
}

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Vec
    {
        public int X, Y;
        public Vec(int x, int y) { X = x; Y = y; }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BitmapInfo
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint ColorsUsed, ColorsImportant;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct Blend { public byte Operation, Flags, ConstantAlpha, AlphaFormat; }

    [DllImport("gdi32.dll", SetLastError = true)]
    internal static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll", SetLastError = true)]
    internal static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint usage,
        out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll", SetLastError = true)]
    internal static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] internal static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] internal static extern bool DeleteDC(IntPtr dc);
    [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool UpdateLayeredWindow(IntPtr win, IntPtr destDc, ref Vec dest,
        ref Vec size, IntPtr srcDc, ref Vec src, uint key, ref Blend mix, uint flags);
}
