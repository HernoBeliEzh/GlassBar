using System.Diagnostics;
using GlassBar.Shell;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]

if (args.Length != 3 || !int.TryParse(args[0], out var pid))
    return;
try
{
    using var parent = Process.GetProcessById(pid);
    using var ready = EventWaitHandle.OpenExisting(args[2]);
    using var restored = new EventWaitHandle(
        false,
        EventResetMode.ManualReset,
        args[2] + ".restored"
    );
    using var exited = new ManualResetEvent(false);
    parent.Exited += (_, _) => exited.Set();
    parent.EnableRaisingEvents = true;
    ready.Set();
    if (WaitHandle.WaitAny([restored, exited]) == 0)
        return;
}
catch (ArgumentException) { }
ShellNative.Restore(args[1]);
