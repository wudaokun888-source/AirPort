using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

class MakeIcon
{
    static void Main(string[] args)
    {
        int S = 256;
        Bitmap bmp = new Bitmap(S, S, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            // 蓝色渐变圆角方块（iOS 图标感）
            RectangleF r = new RectangleF(6, 6, S - 12, S - 12);
            using (GraphicsPath p = Round(r, 58))
            {
                using (LinearGradientBrush br = new LinearGradientBrush(
                    new RectangleF(0, 0, S, S), Color.FromArgb(90, 170, 255), Color.FromArgb(0, 105, 235), 60f))
                    g.FillPath(br, p);
            }

            // 白色纸飞机 / 闪电，表示“切换最快的节点”
            PointF[] bolt = new PointF[] {
                new PointF(146, 52), new PointF(86, 140), new PointF(122, 140),
                new PointF(106, 204), new PointF(172, 112), new PointF(134, 112)
            };
            using (SolidBrush wb = new SolidBrush(Color.White))
                g.FillPolygon(wb, bolt);
        }

        // 存为 ICO（含 256 与 32 两种尺寸，避免小图标模糊）
        using (FileStream fs = new FileStream(args[0], FileMode.Create))
        {
            Bitmap[] sizes = new Bitmap[] { new Bitmap(bmp, 256, 256), new Bitmap(bmp, 64, 64), new Bitmap(bmp, 32, 32), new Bitmap(bmp, 16, 16) };
            BinaryWriter bw = new BinaryWriter(fs);
            bw.Write((short)0); bw.Write((short)1); bw.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            byte[][] datas = new byte[sizes.Length][];
            for (int i = 0; i < sizes.Length; i++)
            {
                MemoryStream ms = new MemoryStream();
                sizes[i].Save(ms, ImageFormat.Png);
                datas[i] = ms.ToArray();
            }
            for (int i = 0; i < sizes.Length; i++)
            {
                int s = sizes[i].Width >= 256 ? 0 : sizes[i].Width;
                bw.Write((byte)s); bw.Write((byte)s);
                bw.Write((byte)0); bw.Write((byte)0);
                bw.Write((short)1); bw.Write((short)32);
                bw.Write(datas[i].Length);
                bw.Write(offset);
                offset += datas[i].Length;
            }
            foreach (byte[] d in datas) bw.Write(d);
            bw.Flush();
        }
        Console.WriteLine("ok " + new FileInfo(args[0]).Length);
    }

    static GraphicsPath Round(RectangleF r, float rad)
    {
        GraphicsPath p = new GraphicsPath();
        float d = rad * 2f;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
