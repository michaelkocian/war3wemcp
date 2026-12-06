using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace War3weMcp.Tray;

public enum StatusLevel
{
    /// <summary>The editor is ready to be driven.</summary>
    Ready,
    /// <summary>A tool is running.</summary>
    Working,
    /// <summary>The editor runs but cannot be driven right now (starting, minimized, busy, no map).</summary>
    Attention,
    /// <summary>The editor is not running.</summary>
    Offline,
}

/// <summary>Tray icons drawn at startup: a colored disc with a "W", one per status level.</summary>
internal sealed class StatusIcons : IDisposable
{
    private readonly Dictionary<StatusLevel, Icon> icons;

    public StatusIcons()
    {
        icons = new Dictionary<StatusLevel, Icon>
        {
            [StatusLevel.Ready] = Draw(Color.FromArgb(46, 160, 67)),
            [StatusLevel.Working] = Draw(Color.FromArgb(31, 111, 235)),
            [StatusLevel.Attention] = Draw(Color.FromArgb(210, 153, 34)),
            [StatusLevel.Offline] = Draw(Color.FromArgb(207, 34, 46)),
        };
    }

    public Icon this[StatusLevel level] => icons[level];

    private static Icon Draw(Color color)
    {
        var size = Math.Max(SystemInformation.SmallIconSize.Width, 16) * 2;
        using var bitmap = new Bitmap(size, size);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            graphics.Clear(Color.Transparent);
            var disc = new Rectangle(1, 1, size - 2, size - 2);
            using (var fill = new SolidBrush(color))
            {
                graphics.FillEllipse(fill, disc);
            }
            using (var outline = new Pen(ControlPaint.Dark(color), Math.Max(1, size / 16f)))
            {
                graphics.DrawEllipse(outline, disc);
            }
            using var font = new Font("Segoe UI", size * 0.42f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            graphics.DrawString("W", font, Brushes.White, disc, format);
        }
        var iconHandle = bitmap.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(iconHandle).Clone();     // a clone owns its own handle
        }
        finally
        {
            DestroyIcon(iconHandle);
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr iconHandle);

    public void Dispose()
    {
        foreach (var icon in icons.Values)
        {
            icon.Dispose();
        }
    }
}
