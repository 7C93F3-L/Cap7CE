namespace Cap7CE.WinUI.DesktopActions;
// Windows owns the app registrations and shortcut launch parameters. Never scan installation directories.
internal static class DesktopApplicationCatalog
{
    public static Task<DesktopProgram[]> ReadAsync(CancellationToken token)=>DesktopShellApartment.RunAsync(()=>{
        object? shell=null,folder=null,items=null;
        try {
            shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application",true)!);
            folder=((dynamic)shell!).NameSpace("shell:AppsFolder");items=((dynamic)folder!).Items();
            var result=new List<DesktopProgram>();var count=(int)((dynamic)items).Count;
            for(var i=0;i<count;i++){
                token.ThrowIfCancellationRequested();object? item=null;
                try {
                    item=((dynamic)items).Item(i);string name=((dynamic)item!).Name,id=((dynamic)item).Path;
                    var executable=ReadExecutable(item!);
                    if(string.IsNullOrWhiteSpace(name)||string.IsNullOrWhiteSpace(id))continue;
                    if(Path.IsPathFullyQualified(id)&&!Path.GetExtension(id).Equals(".exe",StringComparison.OrdinalIgnoreCase))continue;
                    result.Add(new(name,DesktopProgram.AppsPrefix+id){AppId=id,ExecutablePath=executable});
                }catch(System.Runtime.InteropServices.COMException){}finally{DesktopShellApartment.Release(item);}
            }
            return result.DistinctBy(p=>p.Path,StringComparer.OrdinalIgnoreCase).OrderBy(p=>p.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
        }finally{DesktopShellApartment.Release(items);DesktopShellApartment.Release(folder);DesktopShellApartment.Release(shell);}
    },token);
    public static Task<DesktopProgram> FromFileAsync(string path)=>DesktopShellApartment.RunAsync(()=>{
        if(!Path.GetExtension(path).Equals(".lnk",StringComparison.OrdinalIgnoreCase))return new DesktopProgram(Path.GetFileNameWithoutExtension(path),path);
        object? shell=null,folder=null,item=null;
        try {
            shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application",true)!);
            folder=((dynamic)shell!).NameSpace(Path.GetDirectoryName(path));
            if(folder is null)throw new DirectoryNotFoundException();
            item=((dynamic)folder).ParseName(Path.GetFileName(path));
            if(item is null)throw new FileNotFoundException();
            string appId=Convert.ToString(((dynamic)item).ExtendedProperty("System.AppUserModel.ID"))??"";
            return new DesktopProgram(Path.GetFileNameWithoutExtension(path),path){ExecutablePath=ReadExecutable(item),AppId=string.IsNullOrWhiteSpace(appId)?null:appId};
        }finally{DesktopShellApartment.Release(item);DesktopShellApartment.Release(folder);DesktopShellApartment.Release(shell);}
    });
    // GetLink can deny access to shared Start menu links. Only the read-only target is needed for matching.
    private static string? ReadExecutable(object item)
    {
        string path=Convert.ToString(((dynamic)item).ExtendedProperty("System.Link.TargetParsingPath"))??"";
        return Path.IsPathFullyQualified(path)&&Path.GetExtension(path).Equals(".exe",StringComparison.OrdinalIgnoreCase)?path:null;
    }
}
