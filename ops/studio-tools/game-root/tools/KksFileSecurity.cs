using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

public static class KksFileSecurity {
    [DllImport("advapi32.dll")]
    static extern uint GetSecurityInfo(SafeFileHandle h, int kind, uint mask,
        IntPtr owner, IntPtr group, IntPtr dacl, IntPtr sacl, out IntPtr descriptor);
    [DllImport("advapi32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool ConvertSecurityDescriptorToStringSecurityDescriptorW(
        IntPtr sd, uint revision, uint mask, out IntPtr text, IntPtr length);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr ptr);
    [StructLayout(LayoutKind.Sequential)]
    struct FileInfo {
        public uint attributes, createdLow, createdHigh, accessedLow, accessedHigh,
            writtenLow, writtenHigh, volume, sizeHigh, sizeLow, links, indexHigh, indexLow;
    }
    [DllImport("kernel32.dll", SetLastError=true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInfo info);

    public static uint Links(SafeFileHandle file) {
        FileInfo info;
        if (!GetFileInformationByHandle(file, out info)) throw new Win32Exception();
        return info.links;
    }
    public static string Descriptor(SafeFileHandle file, uint mask) {
        IntPtr sd, text;
        uint error = GetSecurityInfo(file, 1, mask, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out sd);
        if (error != 0) throw new Win32Exception((int)error);
        try {
            if (!ConvertSecurityDescriptorToStringSecurityDescriptorW(sd, 1, mask, out text, IntPtr.Zero))
                throw new Win32Exception();
            try { return Marshal.PtrToStringUni(text); } finally { LocalFree(text); }
        } finally { LocalFree(sd); }
    }
}
