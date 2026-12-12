using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using GlassBar.Shell;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace GlassBar;

internal sealed record AppEntry(string Id, string Name, string? Executable)
{
    internal void Launch()
    {
        if (Id == Preferences.Explorer)
            Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
        else if (Path.IsPathFullyQualified(Id))
            Process.Start(new ProcessStartInfo(Id) { UseShellExecute = true });
        else
        {
            var start = new ProcessStartInfo("explorer.exe");
            start.ArgumentList.Add(@"shell:AppsFolder\" + Id);
            Process.Start(start);
        }
    }
}

internal sealed record OpenWindow(nint Handle, string Title, AppEntry App, nint Monitor);

internal sealed class Applications
{
    internal static AppEntry Explorer =>
        new(
            Preferences.Explorer,
            L.T("Проводник"),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                "explorer.exe"
            )
        );
    internal IReadOnlyList<AppEntry> Installed { get; private set; } = [Explorer];
    private Dictionary<string, AppEntry> byPath = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, AppEntry> byId = new(StringComparer.OrdinalIgnoreCase);

    internal static Task<T> ShellThread<T>(Func<T> action)
    {
        var result = new TaskCompletionSource<T>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var thread = new Thread(() =>
        {
            try
            {
                result.SetResult(action());
            }
            catch (Exception e)
            {
                result.SetException(e);
            }
        });
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task;
    }

    internal async Task LoadAsync()
    {
        var installed = await ShellThread(() =>
        {
            var result = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
            dynamic folder = shell.NameSpace("shell:AppsFolder");
            dynamic items = folder.Items();
            try
            {
                foreach (dynamic item in items)
                {
                    try
                    {
                        string id = item.Path;
                        string name = item.Name;
                        string? target =
                            item.ExtendedProperty("System.Link.TargetParsingPath") as string;
                        if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(name))
                            result[id] = new(id, name, target);
                    }
                    catch (COMException) { }
                    finally
                    {
                        Marshal.ReleaseComObject(item);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(items);
                Marshal.ReleaseComObject(folder);
                Marshal.ReleaseComObject(shell);
            }
            result[Explorer.Id] = Explorer;
            return result
                .Values.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
        });
        Installed = installed;
        byId = installed.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        byPath = installed
            .Where(x => !string.IsNullOrEmpty(x.Executable))
            .GroupBy(x => x.Executable!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        byPath[Explorer.Executable!] = Explorer;
    }

    internal void Localize()
    {
        var item = Explorer;
        Installed = Installed.Select(a => a.Id == item.Id ? item : a).ToArray();
        byId[item.Id] = item;
        byPath[item.Executable!] = item;
    }

    internal AppEntry? Find(string id) =>
        byId.GetValueOrDefault(id)
        ?? (
            id == Explorer.Id ? Explorer
            : Path.IsPathFullyQualified(id) && File.Exists(id)
                ? new(id, Path.GetFileNameWithoutExtension(id), id)
            : null
        );

    internal IReadOnlyList<OpenWindow> Windows()
    {
        var result = new List<OpenWindow>();
        var processes = new Dictionary<int, AppEntry?>();
        ShellNative.EnumWindows(
            (hwnd, _) =>
            {
                if (!ShellNative.IsWindowVisible(hwnd))
                    return true;
                long style = Desktop.GetWindowLongPtrW(hwnd, -20);
                if (
                    (style & 0x80) != 0
                    || ((style & 0x40000) == 0 && Desktop.GetWindow(hwnd, 4) != 0)
                )
                    return true;
                var windowClass = ShellNative.Class(hwnd);
                if (
                    windowClass
                    is "Progman"
                        or "WorkerW"
                        or "Shell_TrayWnd"
                        or "Shell_SecondaryTrayWnd"
                        or "Windows.UI.Core.CoreWindow"
                )
                    return true;
                Desktop.DwmGetWindowAttribute(hwnd, 14, out var cloaked, 4);
                if (cloaked != 0)
                    return true;
                var title = new StringBuilder(512);
                if (Desktop.GetWindowText(hwnd, title, title.Capacity) == 0)
                    return true;
                Desktop.GetWindowThreadProcessId(hwnd, out int pid);
                if (windowClass == "ApplicationFrameWindow")
                {
                    Desktop.EnumChildWindows(
                        hwnd,
                        (child, data) =>
                        {
                            if (ShellNative.Class(child) != "Windows.UI.Core.CoreWindow")
                                return true;
                            Desktop.GetWindowThreadProcessId(child, out pid);
                            return false;
                        },
                        0
                    );
                }
                if (pid == Environment.ProcessId)
                    return true;
                if (!processes.TryGetValue(pid, out var app))
                {
                    processes[pid] = app = FromProcess(pid);
                }
                if (app != null)
                    result.Add(
                        new(hwnd, title.ToString(), app, ShellNative.MonitorFromWindow(hwnd, 2))
                    );
                return true;
            },
            0
        );
        return result;
    }

    internal AppEntry? FromProcess(int pid)
    {
        var handle = Desktop.OpenProcess(0x1000, false, pid);
        if (handle == 0)
            return null;
        try
        {
            var path = new StringBuilder(2048);
            int length = path.Capacity;
            if (!Desktop.QueryFullProcessImageName(handle, 0, path, ref length))
                return null;
            var id = new StringBuilder(512);
            uint size = (uint)id.Capacity;
            if (
                Desktop.GetApplicationUserModelId(handle, ref size, id) == 0
                && byId.TryGetValue(id.ToString(), out var packaged)
            )
                return packaged;
            string file = path.ToString();
            if (file.Equals(Explorer.Executable, StringComparison.OrdinalIgnoreCase))
                return Explorer;
            return byPath.GetValueOrDefault(file)
                ?? new(file, Path.GetFileNameWithoutExtension(file), file);
        }
        finally
        {
            Desktop.CloseHandle(handle);
        }
    }

    internal static void Activate(OpenWindow window)
    {
        if (Desktop.IsIconic(window.Handle))
            ShellNative.ShowWindow(window.Handle, 9);
        Desktop.SetForegroundWindow(window.Handle);
    }
}

internal static class Icons
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Size
    {
        internal int X,
            Y;
    }

    [
        ComImport,
        Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"),
        InterfaceType(ComInterfaceType.InterfaceIsIUnknown)
    ]
    private interface IImageFactory
    {
        [PreserveSig]
        int GetImage(Size size, uint flags, out nint bitmap);
    }

    [DllImport("shell32", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(
        string path,
        nint bind,
        ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IImageFactory factory
    );

    private static readonly Dictionary<string, Task<BitmapImage?>> Cache = new(
        StringComparer.OrdinalIgnoreCase
    );

    internal static Task<BitmapImage?> Load(AppEntry app)
    {
        if (Cache.TryGetValue(app.Id, out var existing))
            return existing;
        return Cache[app.Id] = LoadAsync(app);
    }

    private static async Task<BitmapImage?> LoadAsync(AppEntry app)
    {
        try
        {
            var bytes = await Task.Run(() =>
            {
                var id = typeof(IImageFactory).GUID;
                var path = Path.IsPathFullyQualified(app.Id)
                    ? app.Id
                    : @"shell:AppsFolder\" + app.Id;
                if (SHCreateItemFromParsingName(path, 0, ref id, out var factory) != 0)
                {
                    if (
                        app.Executable == null
                        || SHCreateItemFromParsingName(app.Executable, 0, ref id, out factory) != 0
                    )
                        return FileIcon(app);
                }
                try
                {
                    if (factory.GetImage(new Size { X = 48, Y = 48 }, 4, out var bitmap) != 0)
                        return FileIcon(app);
                    try
                    {
                        using var image = Image.FromHbitmap(bitmap);
                        using var alpha = new Bitmap(
                            image.Width,
                            image.Height,
                            PixelFormat.Format32bppArgb
                        );
                        var region = new Rectangle(0, 0, image.Width, image.Height);
                        var src = image.LockBits(
                            region,
                            ImageLockMode.ReadOnly,
                            PixelFormat.Format32bppRgb
                        );
                        var dst = alpha.LockBits(
                            region,
                            ImageLockMode.WriteOnly,
                            PixelFormat.Format32bppArgb
                        );
                        int rowBytes = checked(image.Width * 4);
                        var pixels = new byte[checked(rowBytes * image.Height)];
                        for (int y = 0; y < image.Height; y++)
                            Marshal.Copy(
                                src.Scan0 + y * src.Stride,
                                pixels,
                                y * rowBytes,
                                rowBytes
                            );
                        if (
                            !Enumerable.Range(0, pixels.Length / 4).Any(i => pixels[i * 4 + 3] != 0)
                        )
                            for (int i = 3; i < pixels.Length; i += 4)
                                pixels[i] = 255;
                        for (int y = 0; y < image.Height; y++)
                            Marshal.Copy(
                                pixels,
                                y * rowBytes,
                                dst.Scan0 + y * dst.Stride,
                                rowBytes
                            );
                        image.UnlockBits(src);
                        alpha.UnlockBits(dst);
                        using var stream = new MemoryStream();
                        alpha.Save(stream, ImageFormat.Png);
                        return stream.ToArray();
                    }
                    finally
                    {
                        Desktop.DeleteObject(bitmap);
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(factory);
                }
            });
            if (bytes == null)
                return null;
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync();
                writer.DetachStream();
            }
            stream.Seek(0);
            var icon = new BitmapImage();
            await icon.SetSourceAsync(stream);
            return icon;
        }
        catch (Exception e)
        {
            Program.Log(e);
            return null;
        }
    }

    private static byte[]? FileIcon(AppEntry app)
    {
        if (!File.Exists(app.Executable))
            return null;
        using var icon = Icon.ExtractAssociatedIcon(app.Executable);
        if (icon == null)
            return null;
        using var bitmap = icon.ToBitmap();
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }
}
