using System.Drawing;
using System.Windows.Forms;

namespace CoolerScreen;

/// <summary>Ícone da bandeja, com menu escuro como o resto do app.</summary>
sealed class Tray : IDisposable
{
    readonly NotifyIcon _icon;

    public Tray(Action open, Action exit)
    {
        var menu = new ContextMenuStrip
        {
            Renderer = new ToolStripProfessionalRenderer(new DarkColors()), ForeColor = Color.FromArgb(233, 237, 242), ShowImageMargin = false,
        };
        menu.Items.Add("Abrir", null, (_, _) => open());
        menu.Items.Add("Sair", null, (_, _) => exit());
        _icon = new NotifyIcon { Icon = MakeIcon(), Text = "CoolerScreen", ContextMenuStrip = menu, Visible = true };
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) open(); };
    }

    static Icon MakeIcon()
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        using (var pen = new Pen(Color.FromArgb(25, 200, 255), 5))
        using (var dot = new SolidBrush(Color.White))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.DrawEllipse(pen, 4, 4, 23, 23);
            g.FillEllipse(dot, 12, 12, 8, 8);
        }
        return Icon.FromHandle(bitmap.GetHicon()); // vive tanto quanto o app
    }

    public void Dispose() => _icon.Dispose();

    sealed class DarkColors : ProfessionalColorTable
    {
        static readonly Color Back = Color.FromArgb(26, 32, 41), Hover = Color.FromArgb(35, 43, 55), Line = Color.FromArgb(42, 51, 64);
        public override Color ToolStripDropDownBackground => Back;
        public override Color MenuBorder => Line;
        public override Color MenuItemBorder => Hover;
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
    }
}
