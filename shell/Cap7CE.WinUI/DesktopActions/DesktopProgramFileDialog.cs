using System.Runtime.InteropServices;
namespace Cap7CE.WinUI.DesktopActions;

// StorageFile cannot represent .lnk. Ask the desktop Shell for the actual link, including its launch options.
internal static class DesktopProgramFileDialog
{
    private const uint NoChangeDir=0x8,ForceFileSystem=0x40,FileMustExist=0x1000,NoDereferenceLinks=0x100000;
    private const uint FileSystemPath=0x80058000;
    private const int Cancelled=unchecked((int)0x800704C7);
    private static readonly Guid FileOpenDialog=new("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7");

    public static bool IsSupported(string path)=>Path.IsPathFullyQualified(path)
        && Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".lnk";

    public static string? Pick(nint owner)
    {
        var dialog=(IFileDialog)Activator.CreateInstance(Type.GetTypeFromCLSID(FileOpenDialog,true)!)!;
        try {
            dialog.GetOptions(out var options);
            dialog.SetOptions(options|NoChangeDir|ForceFileSystem|FileMustExist|NoDereferenceLinks);
            var filter=new Filter{Name="EXE, LNK",Pattern="*.exe;*.lnk"};
            dialog.SetFileTypes(1,ref filter);
            var result=dialog.Show(owner);
            if(result==Cancelled)return null;
            Marshal.ThrowExceptionForHR(result);
            dialog.GetResult(out var item);
            try {item.GetDisplayName(FileSystemPath,out var path);return path;}
            finally {DesktopShellApartment.Release(item);}
        }finally{DesktopShellApartment.Release(dialog);}
    }

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct Filter {public string Name,Pattern;}

    // Keep the native IModalWindow / IFileDialog vtable order through GetResult.
    [ComImport,Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileDialog
    {
        [PreserveSig] int Show(nint owner);
        void SetFileTypes(uint count,[In] ref Filter filter);
        void SetFileTypeIndex();void GetFileTypeIndex();void Advise();void Unadvise();
        void SetOptions(uint options);void GetOptions(out uint options);
        void SetDefaultFolder();void SetFolder();void GetFolder();void GetCurrentSelection();
        void SetFileName();void GetFileName();void SetTitle();void SetOkButtonLabel();void SetFileNameLabel();
        void GetResult([MarshalAs(UnmanagedType.Interface)] out IShellItem item);
    }
    [ComImport,Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler();void GetParent();
        void GetDisplayName(uint kind,[MarshalAs(UnmanagedType.LPWStr)] out string path);
    }
}
