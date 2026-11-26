using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Guarantees that cancelling a Git command stops everything it started (hooks, shells, helpers).
/// On Windows the process joins a Job Object, which terminates every member regardless of parent links
/// (MSYS shells break plain tree walking). Elsewhere it falls back to killing the process tree.
/// The job does not kill on close: processes Git deliberately leaves running (e.g. background gc) are untouched.
/// </summary>
internal sealed class ProcessTreeGuard : IDisposable
{
    private readonly Process _process;
    private readonly SafeFileHandle? _job;

    private ProcessTreeGuard(Process process, SafeFileHandle? job)
    {
        _process = process;
        _job = job;
    }

    public static ProcessTreeGuard Attach(Process process)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new ProcessTreeGuard(process, null);
        }

        var job = CreateJobObject(IntPtr.Zero, null);
        if (job.IsInvalid || !AssignProcessToJobObject(job, process.Handle))
        {
            job.Dispose();
            return new ProcessTreeGuard(process, null);
        }

        return new ProcessTreeGuard(process, job);
    }

    public void Terminate()
    {
        try
        {
            if (_job is { IsInvalid: false, IsClosed: false })
            {
                TerminateJobObject(_job, 1);
            }

            _process.Kill(entireProcessTree: true);
        }
        catch (Exception)
        {
            // Already exited, or not killable; callers still await actual exit.
        }
    }

    public void Dispose() => _job?.Dispose();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObject(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateJobObject(SafeFileHandle job, uint exitCode);
}
