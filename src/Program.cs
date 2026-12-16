using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Windows.Forms;

internal static class Program
{
    static byte[] Resource(string name)
    {
        using (var stream = typeof(Program).Assembly.GetManifestResourceStream(name))
        using (var buffer = new MemoryStream())
        {
            if (stream == null) throw new FileNotFoundException(name);
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }
    }

    static Assembly Resolve(object sender, ResolveEventArgs e)
    {
        string name = new AssemblyName(e.Name).Name;
        if (name != "Microsoft.Web.WebView2.Core" && name != "Microsoft.Web.WebView2.WinForms")
            return null;
        return Assembly.Load(Resource(name + ".dll"));
    }

    static string Digest(byte[] bytes)
    {
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
    }

    // WebView2 requires a native loader on disk. Use a content-specific cache
    // so two versions can run together without overwriting a loaded DLL.
    static string Extract(string name)
    {
        byte[] data = Resource(name);
        string hash = Digest(data);
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                  "PicoGallery", "Runtime", hash);
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, name);
        if (!File.Exists(path) || Digest(File.ReadAllBytes(path)) != hash)
        {
            string temp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(temp, data);
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            catch (IOException)
            {
                if (!File.Exists(path) || Digest(File.ReadAllBytes(path)) != hash) throw;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        return path;
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
            AppDomain.CurrentDomain.SetData("APP_CONFIG_FILE", Extract("PicoGallery.exe.config"));
            string loader = Extract("WebView2Loader.dll");
            Start(args, Path.GetDirectoryName(loader));
            return 0;
        }
        catch (Exception ex)
        {
            if (args.Length == 0) MessageBox.Show(ex.Message, "PicoGallery");
            else Console.Error.WriteLine(ex);
            return 1;
        }
    }

    // Register AssemblyResolve before the JIT sees any WebView2 types.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Start(string[] args, string folder)
    {
        Microsoft.Web.WebView2.Core.CoreWebView2Environment.SetLoaderDllFolderPath(folder);
        Gallery.StartGallery(args);
    }
}
