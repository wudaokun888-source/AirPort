using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

// 把 Windows 用的同一套 IconArt 绘制结果导出成安卓需要的 PNG：
//   leg-<dpi>.png   传统图标（白底圆角方 + 纸飞机），48/72/96/144/192
//   fg-<dpi>.png    自适应图标前层（透明底，图形缩到 66% 安全区内），108/162/216/324/432
static class GenAndroidIcon
{
    static void Save(string path, int size, bool full)
    {
        using (Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.CompositingQuality = CompositingQuality.HighQuality;
                if (full)
                {
                    IconArt.Draw(g, new RectangleF(0, 0, size, size));
                }
                else
                {
                    // 自适应图标：108dp 画布里图形只占中间 66%，四周留出被裁切的空间
                    float gw = size * 0.66f;
                    float off = (size - gw) / 2f;
                    IconArt.DrawGlyph(g, new RectangleF(off, off, gw, gw));
                }
            }
            bmp.Save(path, ImageFormat.Png);
        }
    }

    static int Run(string[] args)
    {
        string dir = args.Length > 0 ? args[0] : "android-icons";
        Directory.CreateDirectory(dir);

        int[][] leg = new int[][] {
            new int[] { 48, 1 }, new int[] { 72, 2 }, new int[] { 96, 3 },
            new int[] { 144, 4 }, new int[] { 192, 5 }
        };
        string[] dens = new string[] { "mdpi", "hdpi", "xhdpi", "xxhdpi", "xxxhdpi" };
        for (int i = 0; i < leg.Length; i++)
        {
            Save(Path.Combine(dir, "leg-" + dens[i] + ".png"), leg[i][0], true);
            Save(Path.Combine(dir, "fg-" + dens[i] + ".png"), leg[i][0] * 108 / 48, false);
        }
        // 自适应用的纯白底色 + 预览大图
        Save(Path.Combine(dir, "leg-preview-512.png"), 512, true);
        Save(Path.Combine(dir, "fg-preview-432.png"), 432, false);
        Console.WriteLine("图标已输出到 " + Path.GetFullPath(dir));
        return 0;
    }

    [STAThread]
    static void Main(string[] args) { Environment.ExitCode = Run(args); }
}
