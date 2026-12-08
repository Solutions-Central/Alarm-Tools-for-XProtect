using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace XpAlarmTools.Plugin
{
    /// <summary>Small line icons, drawn in code so no image files have to ship.</summary>
    internal static class ToolIcons
    {
        /// <summary>Arrow into a tray: "add to export list".</summary>
        public const string ExportPath = "M12 4v11 M7 10l5 5 5-5 M5 19h14";

        public static readonly ImageSource Shield = Draw("M12 3l7 3v5c0 4.5-3 8-7 10-4-2-7-5.5-7-10V6z");

        private static ImageSource Draw(string path)
        {
            const int size = 48;
            var pen = new Pen(Brushes.White, 2.0) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            pen.Freeze();
            var visual = new DrawingVisual();
            using (DrawingContext context = visual.RenderOpen())
            {
                context.PushTransform(new ScaleTransform(size / 24.0, size / 24.0));
                context.DrawGeometry(null, pen, Geometry.Parse(path));
                context.Pop();
            }

            var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }

        /// <summary>The same drawing as a Windows Forms image, for the places XProtect still asks for one.</summary>
        public static System.Drawing.Image ToImage(ImageSource source)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create((BitmapSource)source));
            var stream = new System.IO.MemoryStream();
            encoder.Save(stream);
            stream.Position = 0;
            return System.Drawing.Image.FromStream(stream);
        }
    }
}
