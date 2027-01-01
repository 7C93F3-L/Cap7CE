using System.Runtime.InteropServices;
using System.Text;
using Cap7CE.Core.Catalog;
using Microsoft.Win32.SafeHandles;

namespace Cap7CE.CLI;

// Only probes the requested NTFS directory and its ancestors. Never enumerate or follow a reparse point.
internal static class SearchDirectory
{
    public static string Normalize(string value)
    {
        var path = value.Replace('/', '\\');
        if (path.Length is < 3 or > 32760 || !char.IsAsciiLetter(path[0]) || path[1..3] != ":\\")
            throw new ArgumentException("Expected a local drive path.");
        if (path.Length > 3 && path.EndsWith('\\')) path = path[..^1];
        if (path.Length > 3 && !ValidRelative(path[3..])) throw new ArgumentException("Invalid directory.");
        return char.ToUpperInvariant(path[0]) + path[1..];
    }

    public static bool ValidRelative(string path) =>
        !path.Any(char.IsControl) && path.IndexOfAny([':', '/', '?', '*', '<', '>', '|', '"']) < 0 &&
        path.Split('\\').All(part => part.Length > 0 && !part.EndsWith('.') && !part.EndsWith(' '));

    public static CatalogResolvedDirectory Capture(string path, CancellationToken token)
    {
        var root = path[..3];
        var system = new StringBuilder(32);
        if (GetDriveTypeW(root) is not (2 or 3) ||
            !GetVolumeInformationW(root, IntPtr.Zero, 0, out var serial, out _, out _, system, 32) ||
            system.ToString() != "NTFS") throw new CatalogScopeException();
        var rootId = Probe(root, path == root);
        var id = rootId;
        for (var start = 3; start < path.Length;)
        {
            token.ThrowIfCancellationRequested();
            var end = path.IndexOf('\\', start);
            id = Probe(end < 0 ? path : path[..end], end < 0);
            if (id.Serial != rootId.Serial) throw new CatalogScopeException();
            if (end < 0) break;
            start = end + 1;
        }
        // Same volume identity as ReaderNtfsVolume, without opening the volume device.
        var first = ((ulong)serial << 32) | (rootId.Serial & uint.MaxValue);
        if (first == 0) first = 1;
        return new(new($"{first:X16}{rootId.Low:X16}", $"{id.Low:X16}"), path[3..]);
    }

    private static FileId Probe(string path, bool target)
    {
        const uint readAttributes = 0x80, listDirectory = 1, openReparsePoint = 0x00200000, backupSemantics = 0x02000000;
        using var handle = CreateFileW(@"\\?\" + path, target ? readAttributes | listDirectory : readAttributes,
            7, IntPtr.Zero, 3, openReparsePoint | backupSemantics, IntPtr.Zero);
        if (handle.IsInvalid || !GetTag(handle, 9, out var tag, 8) || (tag.Attributes & 0x00441410) != 0x10 ||
            !GetId(handle, 18, out var id, 24) || id.High != 0 || id.Low == 0)
            throw new CatalogScopeException();
        return id;
    }

    [StructLayout(LayoutKind.Sequential)] private struct FileId { public ulong Serial, Low, High; }
    [StructLayout(LayoutKind.Sequential)] private struct AttributeTag { public uint Attributes, Tag; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetDriveTypeW(string root);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetVolumeInformationW(string root, IntPtr name, uint size, out uint serial,
        out uint maximum, out uint flags, StringBuilder system, uint length);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx")]
    private static extern bool GetTag(SafeFileHandle handle, int kind, out AttributeTag info, uint size);
    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx")]
    private static extern bool GetId(SafeFileHandle handle, int kind, out FileId info, uint size);
}
