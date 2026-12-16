using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class ImageCopy
{
    static byte[] Fetch(string url)
    {
        var request = WebRequest.CreateHttp(url);
        request.AllowAutoRedirect = false;
        request.Proxy = null;
        request.Timeout = request.ReadWriteTimeout = 15000;
        using (var response = (HttpWebResponse)request.GetResponse())
        {
            if (response.StatusCode != HttpStatusCode.OK ||
                response.ContentLength <= 0 || response.ContentLength > 64 * 1024 * 1024)
                throw new InvalidDataException();
            using (var stream = response.GetResponseStream())
            using (var reader = new BinaryReader(stream))
            {
                var bytes = reader.ReadBytes((int)response.ContentLength);
                if (bytes.Length != response.ContentLength) throw new EndOfStreamException();
                return bytes;
            }
        }
    }

    // Supply both formats so editors can preserve transparency and older apps
    // can paste a standard Windows bitmap. Keep streams alive until OLE flushes.
    internal static bool Publish(byte[] raw, Func<bool> stillCurrent, Action<DataObject> write)
    {
        using (var source = new MemoryStream(raw))
        using (var image = Image.FromStream(source, false, true))
        using (var bitmap = new Bitmap(image))
        using (var png = new MemoryStream())
        {
            bitmap.Save(png, ImageFormat.Png);
            png.Position = 0;
            var data = new DataObject();
            data.SetImage(bitmap);
            data.SetData("PNG", false, png);
            if (!stillCurrent()) return false;
            write(data);
            return true;
        }
    }

    internal static async Task<bool> Copy(string url, Func<bool> stillCurrent)
    {
        byte[] raw = await Task.Run(() => Fetch(url));
        // Resume on the WinForms STA before accessing the system clipboard.
        return Publish(raw, stillCurrent, data => Clipboard.SetDataObject(data, true, 5, 60));
    }
}
