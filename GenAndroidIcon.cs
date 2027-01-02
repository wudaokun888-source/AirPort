using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

// 把 Windows 用的同一套 IconArt 绘制结果导出成安卓需要的 PNG：
//   leg-<dpi>.png   传统图标（满幅深空墨蓝 squircle + 白色节点脉冲），48/72/96/144/192
//   fg-<dpi>.png    自适应图标前景（同款满幅绘制，启动器怎么缩放裁切都不会露出白底），
//                   108/162/216/324/432
static class GenAndroidIcon
{
    // 传统图标与自适应前景用同一套满幅绘制：前景不再是「透明底 + 66% 单色图形」，
    // 因为 108dp 画布被各家长按不同规则缩裁时，透明区一旦大于可视区就会露出背景色（旧版是白底）。
    static void Save(string path, int size, bool full)
    {
        using (Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.CompositingQuality = CompositingQuality.HighQuality;
                IconArt.Draw(g, new RectangleF(0, 0, size, size));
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
        // 自适应预览大图
        Save(Path.Combine(dir, "leg-preview-512.png"), 512, true);
        Save(Path.Combine(dir, "fg-preview-432.png"), 432, false);
        Console.WriteLine("图标已输出到 " + Path.GetFullPath(dir));
        return 0;
    }

    [STAThread]
    static void Main(string[] args) { Environment.ExitCode = Run(args); }
}
