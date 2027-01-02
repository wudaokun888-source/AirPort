using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

// 生成 exe 用的 app.ico：尺寸全部走 IconArt 那一套绘制，和窗口/托盘/侧栏完全一致
// 用法：csc MakeIcon.cs IconArt.cs -> MakeIcon.exe app.ico
class MakeIcon
{
    static void Main(string[] args)
    {
        string outPath = args.Length > 0 ? args[0] : "app.ico";
        int[] sizes = new int[] { 256, 128, 64, 48, 32, 16 };
        Bitmap[] imgs = new Bitmap[sizes.Length];
        for (int i = 0; i < sizes.Length; i++)
        {
            int S = sizes[i];
            imgs[i] = new Bitmap(S, S, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(imgs[i]))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);
                IconArt.Draw(g, new RectangleF(0, 0, S, S));
            }
        }

        using (FileStream fs = new FileStream(outPath, FileMode.Create))
        {
            BinaryWriter bw = new BinaryWriter(fs);
            bw.Write((short)0); bw.Write((short)1); bw.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            byte[][] datas = new byte[sizes.Length][];
            for (int i = 0; i < sizes.Length; i++)
            {
                MemoryStream ms = new MemoryStream();
                imgs[i].Save(ms, ImageFormat.Png);
                datas[i] = ms.ToArray();
            }
            for (int i = 0; i < sizes.Length; i++)
            {
                int s = sizes[i] >= 256 ? 0 : sizes[i];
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
        foreach (Bitmap b in imgs) b.Dispose();
        Console.WriteLine("ok " + new FileInfo(outPath).Length);
    }
}
