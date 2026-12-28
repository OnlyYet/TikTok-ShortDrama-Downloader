using System.Runtime.InteropServices;

namespace ShortDramaCN.Services;

public static class RecycleBinService
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT operation);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd; public uint wFunc; public string pFrom; public string? pTo; public ushort fFlags; public IntPtr fAnyOperationsAborted; public IntPtr hNameMappings; public string? lpszProgressTitle;
    }
    public static bool MoveDirectory(string path)
    {
        if (!Directory.Exists(path)) return false;
        var op = new SHFILEOPSTRUCT { wFunc = 3, pFrom = path + "\0", fFlags = 0x0040 | 0x0010 | 0x0004 | 0x0400 };
        return SHFileOperation(ref op) == 0 && !Directory.Exists(path);
    }
}
