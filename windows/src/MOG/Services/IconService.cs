using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MOG.Models;
using MOG.Native;

namespace MOG.Services;

[ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItemImageFactory
{
    [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr hbitmap);
}

/// <summary>Windows Shell (IShellItemImageFactory) üzerinden gerçek uygulama/dosya ikonları ve küçük resimleri.</summary>
public static class IconService
{
    private static readonly SemaphoreSlim Gate = new(3);
    private static readonly Dictionary<string, ImageSource?> Cache = new();
    private static readonly object L = new();
    private static readonly Guid IidFactory = new("BCC18B79-BA16-442F-80C4-8A59C30C463B");

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid, out IShellItemImageFactory ppv);

    public static void Request(string key, int size, bool thumbnail, Action<ImageSource?> done)
    {
        if (string.IsNullOrEmpty(key)) return;
        var ck = $"{key}|{size}|{thumbnail}";
        var disp = Application.Current.Dispatcher;
        lock (L)
        {
            if (Cache.TryGetValue(ck, out var hit)) { disp.BeginInvoke(new Action(() => done(hit))); return; }
        }
        Task.Run(async () =>
        {
            await Gate.WaitAsync();
            ImageSource? img = null;
            try { img = Load(key, size, thumbnail); } catch { }
            finally { Gate.Release(); }
            lock (L)
            {
                if (Cache.Count > 700) { foreach (var k in Cache.Keys.Take(300).ToList()) Cache.Remove(k); }
                Cache[ck] = img;
            }
            disp.BeginInvoke(new Action(() => done(img)));
        });
    }

    public static ImageSource? Load(string key, int size, bool thumbnail)
    {
        try
        {
            var iid = IidFactory;
            SHCreateItemFromParsingName(key, IntPtr.Zero, ref iid, out var f);
            int flags = thumbnail ? 0x1 /*BIGGERSIZEOK*/ : 0x4 /*ICONONLY*/ | 0x1;
            if (f.GetImage(new SIZE(size, size), flags, out var hbm) != 0 || hbm == IntPtr.Zero) return null;
            try
            {
                var bs = Imaging.CreateBitmapSourceFromHBitmap(hbm, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                bs.Freeze();
                return bs;
            }
            finally { W.DeleteObject(hbm); Marshal.ReleaseComObject(f); }
        }
        catch { return null; }
    }

    public static ImageSource? FromHIcon(IntPtr hIcon)
    {
        try
        {
            var bs = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bs.Freeze();
            return bs;
        }
        catch { return null; }
    }
}

/// <summary>Oyun kapakları: yerel Steam önbelleği → disk önbelleği → Steam CDN → exe ikonu.</summary>
public static class CoverService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static readonly SemaphoreSlim Gate = new(2);

    public static void Request(MogItem item, Action<ImageSource?> done)
    {
        var disp = Application.Current.Dispatcher;
        Task.Run(async () =>
        {
            await Gate.WaitAsync();
            ImageSource? img = null;
            try
            {
                string? file = null;
                if (!string.IsNullOrEmpty(item.CoverPath) && File.Exists(item.CoverPath)) file = item.CoverPath;
                else if (!string.IsNullOrEmpty(item.CoverUrl))
                {
                    Directory.CreateDirectory(AppPaths.Covers);
                    var name = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(item.CoverUrl))) + ".jpg";
                    var cached = Path.Combine(AppPaths.Covers, name);
                    if (!File.Exists(cached))
                    {
                        foreach (var url in item.CoverUrl.Split('|'))
                        {
                            try
                            {
                                var bytes = await Http.GetByteArrayAsync(url);
                                if (bytes.Length > 2000) { await File.WriteAllBytesAsync(cached, bytes); break; }
                            }
                            catch { }
                        }
                    }
                    if (File.Exists(cached)) file = cached;
                }
                if (file != null) img = LoadFile(file);
                img ??= IconService.Load(item.IconKey ?? item.Path, 256, false);
            }
            catch { }
            finally { Gate.Release(); }
            disp.BeginInvoke(new Action(() => done(img)));
        });
    }

    private static ImageSource? LoadFile(string file)
    {
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.UriSource = new Uri(file);
            bi.DecodePixelWidth = 320;
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch { return null; }
    }
}

/// <summary>Uygulama/dosya/protokol başlatma ve Explorer yardımcıları.</summary>
public static class ShellLauncher
{
    public static bool Start(string file, string? args = null, string? verb = null, string? workDir = null)
    {
        try
        {
            var psi = new ProcessStartInfo(file) { UseShellExecute = true };
            if (!string.IsNullOrEmpty(args)) psi.Arguments = args;
            if (!string.IsNullOrEmpty(verb)) psi.Verb = verb;
            if (!string.IsNullOrEmpty(workDir) && Directory.Exists(workDir)) psi.WorkingDirectory = workDir;
            Process.Start(psi);
            return true;
        }
        catch (Exception ex) { AppPaths.Log_($"start '{file}': {ex.Message}"); return false; }
    }

    public static void OpenUri(string uri) => Start(uri);

    public static bool Launch(MogItem it, bool runAs = false)
    {
        var target = !string.IsNullOrEmpty(it.Launch) ? it.Launch : it.Path;
        if (string.IsNullOrEmpty(target)) return false;
        if (target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            return Start("explorer.exe", target);
        return Start(target, it.Arguments, runAs ? "runas" : null, it.WorkingDir ?? (File.Exists(target) ? Path.GetDirectoryName(target) : null));
    }

    public static void ShowInExplorer(string path)
    {
        if (File.Exists(path)) Start("explorer.exe", $"/select,\"{path}\"");
        else if (Directory.Exists(path)) Start("explorer.exe", $"\"{path}\"");
        else { var d = Path.GetDirectoryName(path); if (d != null && Directory.Exists(d)) Start("explorer.exe", $"\"{d}\""); }
    }

    public static void Properties(string path)
    {
        var sei = new SHELLEXECUTEINFO { cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(), fMask = 0xC, lpVerb = "properties", lpFile = path, nShow = 1 };
        W_ShellExecuteEx(ref sei);
    }
    private static void W_ShellExecuteEx(ref SHELLEXECUTEINFO s) => W.ShellExecuteEx(ref s);
}
