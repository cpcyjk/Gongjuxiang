using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.IO;
using System.Collections.Generic;
class MakeIcon
{
    static void Main(string[] args)
    {
        int[] sizes={16,20,24,32,40,48,64,96,128,256};
        var pngs=new List<byte[]>();
        foreach(int size in sizes)
        using(var bmp=new Bitmap(size,size,PixelFormat.Format32bppArgb))
        using(var g=Graphics.FromImage(bmp))
        using(var stream=new MemoryStream())
        {
            g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform(size/100f,size/100f);
            using(var box=Marks.Round(2,2,96,96,16))using(var fill=new SolidBrush(Color.FromArgb(31,31,31)))g.FillPath(fill,box);
            g.TranslateTransform(5,12);g.ScaleTransform(.9f,.9f);
            Marks.Draw(g,"filesafe",Color.White,Color.FromArgb(31,31,31));
            bmp.Save(stream,ImageFormat.Png);pngs.Add(stream.ToArray());
        }
        using(var w=new BinaryWriter(File.Create(args[0])))
        {
            w.Write((ushort)0);w.Write((ushort)1);w.Write((ushort)sizes.Length);
            int offset=6+16*sizes.Length;
            for(int i=0;i<sizes.Length;i++)
            {
                w.Write((byte)sizes[i]);w.Write((byte)sizes[i]);w.Write((byte)0);w.Write((byte)0);
                w.Write((ushort)1);w.Write((ushort)32);w.Write(pngs[i].Length);w.Write(offset);offset+=pngs[i].Length;
            }
            foreach(var b in pngs)w.Write(b);
        }
    }
}

