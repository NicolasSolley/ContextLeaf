using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography;
using System.Text;

namespace Notes;

internal static class Distribution
{
    internal static string InstallDir => Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "Programs", "ContextLeaf");
    internal static bool IsSetup(string exe) => Path.GetFileNameWithoutExtension(exe)
        .StartsWith("ContextLeafSetup", StringComparison.OrdinalIgnoreCase);

    internal static string Install(string source, string directory, string programs, string? desktop)
    {
        Directory.CreateDirectory(directory);
        string destination=Path.Combine(directory,"ContextLeaf.exe");
        string marker=Path.Combine(directory,".contextleaf-install");
        if(File.Exists(destination) && !File.Exists(marker))
            throw new IOException("Another app already uses the ContextLeaf folder. Its files have been left in place.");
        string staged=Path.Combine(directory,Guid.NewGuid().ToString("N")+".tmp");
        static byte[] Hash(string path) { using var s=File.OpenRead(path); return SHA256.HashData(s); }
        try
        {
            var hash=Hash(source);
            if(!File.Exists(destination) || !Hash(destination).AsSpan().SequenceEqual(hash))
            {
                File.Copy(source,staged);
                if(!Hash(staged).AsSpan().SequenceEqual(hash))
                    throw new IOException("The copy didn't match the installer. Please try again.");
                File.WriteAllText(marker,"ContextLeaf desktop app");
                try { File.Move(staged,destination,true); }
                catch(IOException ex) { throw new IOException("Please close ContextLeaf, then try again.",ex); }
            }
        }
        finally { if(File.Exists(staged)) File.Delete(staged); }
        if(!String.IsNullOrEmpty(programs)) CreateShortcut(programs,destination);
        if(!String.IsNullOrEmpty(desktop)) CreateShortcut(desktop,destination);
        return destination;
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    // Unicode Windows shell links preserve paths across Windows languages.
    [ComImport,Guid("000214F9-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLink
    {
        void GetPath([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder path,int count,IntPtr data,uint flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder text,int count);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder path,int count);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string path);
        void GetArguments([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder args,int count);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out ushort key);
        void SetHotkey(ushort key);
        void GetShowCmd(out int cmd);
        void SetShowCmd(int cmd);
        void GetIconLocation([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder file,int count,out int icon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path,int icon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path,uint reserved);
        void Resolve(IntPtr handle,uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }

    private static void CreateShortcut(string folder,string exe)
    {
        Directory.CreateDirectory(folder);
        foreach(string name in new[]{"ContextLeaf.lnk","ContextLeaf Desktop.lnk"})
        {
            string file=Path.Combine(folder,name);
            var link=(IShellLink)new ShellLink();
            try
            {
                var persist=(IPersistFile)link;
                if(File.Exists(file))
                {
                    var path=new StringBuilder(32768);
                    try { persist.Load(file,0); link.GetPath(path,path.Capacity,IntPtr.Zero,0); }
                    catch(COMException) { continue; }
                    if(!path.ToString().Equals(exe,StringComparison.OrdinalIgnoreCase)) continue;
                }
                link.SetPath(exe);
                link.SetWorkingDirectory(Path.GetDirectoryName(exe)!);
                link.SetArguments("");
                link.SetIconLocation(exe,0);
                link.SetDescription("ContextLeaf");
                persist.Save(file,true);
                return;
            }
            finally { Marshal.FinalReleaseComObject(link); }
        }
        throw new IOException("Two existing shortcuts already use the ContextLeaf names. Both have been left in place.");
    }
}
