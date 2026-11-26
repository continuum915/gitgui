using System.Runtime.InteropServices;
using GitGui.Application.Abstractions;
using GitGui.Domain.Identity;

namespace GitGui.Infrastructure.Platform;

/// <summary>
/// Lists the logins Git Credential Manager keeps in Windows Credential Manager (targets <c>git:https://…</c>) by
/// target and user name. The credential's secret is never read, copied or decoded: only the two name fields of each
/// entry are touched. Elsewhere, or when the store cannot be read: nothing.
/// </summary>
public sealed class StoredLoginReader : IStoredLoginReader
{
    private const string GitTargets = "git:*";

    public IReadOnlyList<StoredLogin> Read()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        try
        {
            return ReadWindows();
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or ExternalException)
        {
            return [];
        }
    }

    private static List<StoredLogin> ReadWindows()
    {
        // No matching entries is a failure (ERROR_NOT_FOUND) to CredEnumerate; either way there is nothing to list.
        if (!NativeMethods.CredEnumerate(GitTargets, 0, out var count, out var list))
        {
            return [];
        }

        try
        {
            var logins = new List<StoredLogin>(count);
            for (var i = 0; i < count; i++)
            {
                var entry = Marshal.PtrToStructure<NativeMethods.CredentialNames>(Marshal.ReadIntPtr(list, i * IntPtr.Size));
                var target = Marshal.PtrToStringUni(entry.TargetName);
                var user = Marshal.PtrToStringUni(entry.UserName);
                if (target is not null && user is not null)
                {
                    logins.Add(new StoredLogin(target, user));
                }
            }

            return logins;
        }
        finally
        {
            NativeMethods.CredFree(list);
        }
    }

    private static class NativeMethods
    {
        [DllImport("advapi32.dll", EntryPoint = "CredEnumerateW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CredEnumerate(string filter, int flags, out int count, out IntPtr credentials);

        [DllImport("advapi32.dll")]
        public static extern void CredFree(IntPtr buffer);

        /// <summary>
        /// The layout of Windows' CREDENTIALW. Only <see cref="TargetName"/> and <see cref="UserName"/> are read; the
        /// blob pointer is kept as an opaque field for the layout and never dereferenced.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct CredentialNames
        {
            public uint Flags;
            public uint Type;
            public IntPtr TargetName;
            public IntPtr Comment;
            public uint LastWrittenLow;
            public uint LastWrittenHigh;
            public uint BlobSize;
            public IntPtr Blob;
            public uint Persist;
            public uint AttributeCount;
            public IntPtr Attributes;
            public IntPtr TargetAlias;
            public IntPtr UserName;
        }
    }
}
