using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace Dutchman.Export.Sw
{
    /// <summary>Draws the button's picture. SolidWorks wants it as files, one for each size it can show.</summary>
    internal static class Icons
    {
        private static readonly int[] Sizes = { 20, 32, 40, 64, 96, 128 };

        public static string[] Write()
        {
            string folder = Path.Combine(Path.GetTempPath(), "DutchmanExport");
            Directory.CreateDirectory(folder);
            List<string> files = new List<string>();
            foreach (int size in Sizes)
            {
                string file = Path.Combine(folder, "export-" + size + ".png");
                using (Bitmap picture = Draw(size)) picture.Save(file, ImageFormat.Png);
                files.Add(file);
            }
            return files.ToArray();
        }

        /// <summary>A white arrow on a blue square.</summary>
        private static Bitmap Draw(int size)
        {
            Bitmap picture = new Bitmap(size, size);
            float s = size;
            using (Graphics g = Graphics.FromImage(picture))
            using (Brush blue = new SolidBrush(Color.FromArgb(0x2B, 0x6C, 0xB0)))
            using (Pen white = new Pen(Color.White, Math.Max(1.5f, s / 10)))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                g.FillRectangle(blue, s * 0.12f, s * 0.12f, s * 0.76f, s * 0.76f);
                g.DrawLine(white, s * 0.28f, s * 0.5f, s * 0.68f, s * 0.5f);
                g.DrawLine(white, s * 0.5f, s * 0.3f, s * 0.7f, s * 0.5f);
                g.DrawLine(white, s * 0.5f, s * 0.7f, s * 0.7f, s * 0.5f);
            }
            return picture;
        }
    }
}
