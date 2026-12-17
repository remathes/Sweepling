using System.Drawing.Drawing2D;
using System.Drawing.Text;
namespace Sweepling;

/// <summary>Sweepling's look: the night sky and purple hat from the icon, with gold for magic.</summary>
static class Theme
{
    public static readonly Color Night = Hex("#2a1a6e"), Teal = Hex("#1f6f8b"), Purple = Hex("#6a45ea"), PurpleDark = Hex("#5634d6"),
        Lavender = Hex("#f1edff"), LavenderHi = Hex("#e4dcff"), PageBg = Hex("#f7f5fd"), Line = Hex("#e3ddf5"),
        Ink = Hex("#241a4d"), Muted = Hex("#6b6580"), Gold = Hex("#f2b632"), Good = Hex("#1e8a5a");

    static Color Hex(string h) => ColorTranslator.FromHtml(h);

    public static Font Ui(float pt = 9.5f, FontStyle s = FontStyle.Regular) => new("Segoe UI", pt, s);
    public static Font Semibold(float pt = 9.5f) => new("Segoe UI Semibold", pt);

    /// <summary>The main action on a page: solid purple.</summary>
    public static Button Primary(string text)
    {
        var b = Base(text);
        b.BackColor = Purple; b.ForeColor = Color.White;
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = PurpleDark; b.FlatAppearance.MouseDownBackColor = Night;
        b.EnabledChanged += (_, _) => b.BackColor = b.Enabled ? Purple : Hex("#bdb2e6");
        return b;
    }

    /// <summary>Everything else: white with a purple outline.</summary>
    public static Button Secondary(string text)
    {
        var b = Base(text);
        b.BackColor = Color.White; b.ForeColor = PurpleDark;
        b.FlatAppearance.BorderColor = Hex("#c9bdf5"); b.FlatAppearance.BorderSize = 1;
        b.FlatAppearance.MouseOverBackColor = Lavender; b.FlatAppearance.MouseDownBackColor = LavenderHi;
        return b;
    }

    static Button Base(string text) => new()
    {
        Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, Font = Semibold(),
        Padding = new(10, 4, 10, 4), Margin = new(0, 4, 8, 4), UseVisualStyleBackColor = false
    };

    public static Label Status(string text) => new()
    {
        AutoSize = true, Anchor = AnchorStyles.Left, Margin = new(8, 12, 3, 3), Text = text, ForeColor = Ink, Font = Semibold()
    };

    /// <summary>The little animated bar shown while Sweepling is working.</summary>
    public static ProgressBar Working() => new() { Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 25, Width = 110, Height = 10, Margin = new(8, 16, 3, 3), Visible = false };

    public static FlowLayoutPanel Bar(params Control[] items)
    {
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new(0, 8, 0, 0), BackColor = PageBg, WrapContents = true };
        bar.Controls.AddRange(items);
        return bar;
    }

    /// <summary>A page: intro text on top, the list, then the button bar. The list gets a thin border.</summary>
    public static Panel Page(string intro, Control list, Control bar)
    {
        var p = new Panel { Dock = DockStyle.Fill, BackColor = PageBg, Padding = new(16, 10, 16, 12) };
        var frame = new Panel { Dock = DockStyle.Fill, BackColor = Line, Padding = new(1) };
        frame.Controls.Add(list);
        p.Controls.Add(frame); p.Controls.Add(bar);
        p.Controls.Add(Sweepling.Ui.Intro(intro));
        return p;
    }
}

/// <summary>The night-sky header: icon, name, tagline, and the page menu with a gold underline on the current page.</summary>
sealed class Banner : Control
{
    readonly string[] pages;
    readonly Icon icon = Sweepling.Ui.AppIcon(new Size(64, 64));
    readonly List<Rectangle> hits = [];
    int selected, hover = -1;

    public event Action<int>? PageChanged;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Selected { get => selected; set { if (selected == value) return; selected = value; Invalidate(); PageChanged?.Invoke(value); } }

    public Banner(params string[] pages)
    {
        this.pages = pages;
        Dock = DockStyle.Top;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Default;
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Height = LogicalToDeviceUnits(118); }
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); Height = LogicalToDeviceUnits(118); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        using (var sky = new LinearGradientBrush(ClientRectangle, Theme.Night, Theme.Teal, LinearGradientMode.Horizontal)) g.FillRectangle(sky, ClientRectangle);

        // A sprinkle of stars, placed the same way every time.
        var rnd = new Random(7);
        for (int i = 0; i < 40; i++)
        {
            float x = rnd.Next(Width), y = rnd.Next(Height), r = LogicalToDeviceUnits(rnd.Next(1, 4)) / 2f;
            using var b = new SolidBrush(Color.FromArgb(rnd.Next(60, 170), 255, 243, 176));
            g.FillEllipse(b, x, y, r * 2, r * 2);
        }
        // Two twinkles near the name.
        Sparkle(g, LogicalToDeviceUnits(300), LogicalToDeviceUnits(22), LogicalToDeviceUnits(7));
        Sparkle(g, Width - LogicalToDeviceUnits(60), LogicalToDeviceUnits(30), LogicalToDeviceUnits(9));

        int pad = LogicalToDeviceUnits(18), ico = LogicalToDeviceUnits(56);
        g.DrawIcon(icon, new Rectangle(pad, LogicalToDeviceUnits(12), ico, ico));
        int tx = pad + ico + LogicalToDeviceUnits(12);
            TextRenderer.DrawText(g, "Sweepling", ScaledFont("Segoe UI Semibold", 18), new Point(tx, LogicalToDeviceUnits(10)), Color.White);
        TextRenderer.DrawText(g, "A little magic to keep your PC clean and fast", ScaledFont("Segoe UI", 10), new Point(tx + 2, LogicalToDeviceUnits(46)), Color.FromArgb(215, 255, 255, 255));

        // Page menu along the bottom.
        hits.Clear();
        int x0 = pad, yText = Height - LogicalToDeviceUnits(36);
        for (int i = 0; i < pages.Length; i++)
        {
            var f = ScaledFont(i == selected ? "Segoe UI Semibold" : "Segoe UI", 11);
            var sz = TextRenderer.MeasureText(g, pages[i], f);
            var r = new Rectangle(x0, yText, sz.Width, Height - yText);
            hits.Add(r);
            var a = i == selected ? 255 : i == hover ? 235 : 175;
            TextRenderer.DrawText(g, pages[i], f, new Point(x0, yText), Color.FromArgb(a, 255, 255, 255));
            if (i == selected)
                using (var gold = new SolidBrush(Theme.Gold)) g.FillRectangle(gold, x0, Height - LogicalToDeviceUnits(5), sz.Width, LogicalToDeviceUnits(4));
            x0 += sz.Width + LogicalToDeviceUnits(28);
        }
    }

    readonly Dictionary<(string, int, int), Font> fonts = [];
    Font ScaledFont(string family, float pt)
    {
        // Point sizes: Windows scales them for the display, like the rest of the window. Keep one per size.
        var key = (family, (int)(pt * 10), DeviceDpi);
        if (!fonts.TryGetValue(key, out var f)) fonts[key] = f = new Font(family, pt);
        return f;
    }

    static void Sparkle(Graphics g, float x, float y, float r)
    {
        using var b = new SolidBrush(Color.FromArgb(230, 255, 230, 140));
        PointF[] star = [new(x, y - r), new(x + r / 4, y - r / 4), new(x + r, y), new(x + r / 4, y + r / 4),
                         new(x, y + r), new(x - r / 4, y + r / 4), new(x - r, y), new(x - r / 4, y - r / 4)];
        g.FillPolygon(b, star);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var h = hits.FindIndex(r => r.Contains(e.Location));
        Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
        if (h != hover) { hover = h; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        var h = hits.FindIndex(r => r.Contains(e.Location));
        if (h >= 0) Selected = h;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { icon.Dispose(); foreach (var f in fonts.Values) f.Dispose(); }
        base.Dispose(disposing);
    }
}
