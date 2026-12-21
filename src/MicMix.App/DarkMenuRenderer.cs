using System.Windows.Forms;
using DrawingColor = System.Drawing.Color;

namespace MicMix;

/// <summary>Tray menu in the colours of the application (same values as App.xaml).</summary>
internal sealed class DarkMenuRenderer() : ToolStripProfessionalRenderer(new DarkColors())
{
    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        using var pen = new System.Drawing.Pen(DrawingColor.FromArgb(91, 224, 180), 2);
        var r = e.ImageRectangle;
        int x = r.Left + r.Width / 2, y = r.Top + r.Height / 2;
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        e.Graphics.DrawLines(pen, new System.Drawing.Point[] { new(x - 5, y), new(x - 1, y + 4), new(x + 5, y - 4) });
    }
    private sealed class DarkColors : ProfessionalColorTable
    {
        private static readonly DrawingColor Raised = DrawingColor.FromArgb(24, 25, 26), Hover = DrawingColor.FromArgb(36, 39, 40), Line = DrawingColor.FromArgb(67, 67, 69);
        public override DrawingColor ToolStripDropDownBackground => Raised;
        public override DrawingColor ImageMarginGradientBegin => Raised;
        public override DrawingColor ImageMarginGradientMiddle => Raised;
        public override DrawingColor ImageMarginGradientEnd => Raised;
        public override DrawingColor MenuBorder => Line;
        public override DrawingColor MenuItemBorder => Hover;
        public override DrawingColor MenuItemSelected => Hover;
        public override DrawingColor SeparatorDark => Line;
        public override DrawingColor SeparatorLight => Raised;
    }
}
