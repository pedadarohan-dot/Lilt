using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GlassNest.Core;

namespace GlassNest;

internal static class WindowsShell
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct SHFILEINFO { public IntPtr hIcon; public int iIcon; public uint dwAttributes; [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)]public string szDisplayName;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)]public string szTypeName; }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr SHGetFileInfo(string path,uint attrs,ref SHFILEINFO info,uint size,uint flags);
    [DllImport("shell32.dll",EntryPoint="SHGetFileInfoW")] private static extern IntPtr SHGetFileInfoPidl(IntPtr pidl,uint attrs,ref SHFILEINFO info,uint size,uint flags);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] private static extern int SHParseDisplayName(string name,IntPtr bc,out IntPtr pidl,uint flags,out uint attrs);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    [StructLayout(LayoutKind.Sequential)] private struct SizeNative { public int cx,cy; }
    [ComImport,Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory { [PreserveSig] int GetImage(SizeNative size,int flags,out IntPtr bitmap); }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] private static extern int SHCreateItemFromParsingName(string path,IntPtr context,ref Guid iid,[MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    private static ImageSource? HighResIcon(Entry entry)
    {
        IntPtr bitmap=IntPtr.Zero;IShellItemImageFactory? factory=null;
        try{
            var iid=typeof(IShellItemImageFactory).GUID;
            var path=entry.IsStoreApp?@"shell:AppsFolder\"+entry.Target:entry.Target;
            if(SHCreateItemFromParsingName(path,IntPtr.Zero,ref iid,out factory)!=0||factory==null)return null;
            if(factory.GetImage(new SizeNative{cx=96,cy=96},5,out bitmap)!=0||bitmap==IntPtr.Zero)return null;
            var img=Imaging.CreateBitmapSourceFromHBitmap(bitmap,IntPtr.Zero,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());img.Freeze();return img;
        }catch{return null;}
        finally{if(bitmap!=IntPtr.Zero)DeleteObject(bitmap);if(factory!=null&&Marshal.IsComObject(factory))Marshal.ReleaseComObject(factory);}
    }
    private static readonly Dictionary<string,ImageSource?> Cache=new(StringComparer.OrdinalIgnoreCase);
    public static ImageSource? GetIcon(Entry e)
    {
        if(Cache.TryGetValue(e.Key,out var cached))return cached;
        var high=HighResIcon(e);if(high!=null){if(Cache.Count>=64)Cache.Clear();Cache[e.Key]=high;return high;}
        var info=new SHFILEINFO();IntPtr pidl=IntPtr.Zero;
        try{
            if(e.IsStoreApp){
                if(SHParseDisplayName(@"shell:AppsFolder\"+e.Target,IntPtr.Zero,out pidl,0,out _)==0)
                    SHGetFileInfoPidl(pidl,0,ref info,(uint)Marshal.SizeOf<SHFILEINFO>(),0x100|0x8);
            }else SHGetFileInfo(e.Target,0,ref info,(uint)Marshal.SizeOf<SHFILEINFO>(),0x100);
            if(info.hIcon==IntPtr.Zero)return null;
            var img=Imaging.CreateBitmapSourceFromHIcon(info.hIcon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());img.Freeze();
            if(Cache.Count>=64)Cache.Clear();Cache[e.Key]=img;return img;
        }catch{return null;}
        finally{if(info.hIcon!=IntPtr.Zero)DestroyIcon(info.hIcon);if(pidl!=IntPtr.Zero)Marshal.FreeCoTaskMem(pidl);}
    }
    private static readonly Dictionary<string,ImageSource?> CircleArtCache=new(StringComparer.OrdinalIgnoreCase);
    public static void ClearIconCaches(){Cache.Clear();CircleArtCache.Clear();}

    // Preserve original shell artwork for Original mode. Circle mode fits the
    // visible alpha bounds, not a mostly transparent 96px canvas.
    public static ImageSource? GetCircleArt(Entry e)
    {
        if(CircleArtCache.TryGetValue(e.Key,out var cached))return cached;
        var art=GetIcon(e);
        try{
            if(art is BitmapSource src&&src.PixelWidth>0&&src.PixelHeight>0&&src.PixelWidth<=512&&src.PixelHeight<=512){
                var plain=new FormatConvertedBitmap(src,PixelFormats.Bgra32,null,0);
                int w=plain.PixelWidth,h=plain.PixelHeight,stride=checked(w*4);
                var data=new byte[checked(stride*h)];plain.CopyPixels(data,stride,0);
                var (x,y,bw,bh)=IconArtBounds.Find(data,w,h);
                if(bw!=w||bh!=h){var cropped=new CroppedBitmap(src,new Int32Rect(x,y,bw,bh));cropped.Freeze();art=cropped;}
            }
        }catch{/* An unusual shell bitmap should still render using its original art. */}
        if(CircleArtCache.Count>=48)CircleArtCache.Clear();CircleArtCache[e.Key]=art;return art;
    }
    private static IEnumerable<string> ShortcutFiles(string root,bool recursive)
    {
        if(string.IsNullOrWhiteSpace(root)||!Directory.Exists(root))yield break;
        var opt=new EnumerationOptions{RecurseSubdirectories=recursive,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint};
        foreach(string p in Directory.EnumerateFiles(root,"*",opt))
            if(new[]{".lnk",".url",".appref-ms"}.Contains(Path.GetExtension(p),StringComparer.OrdinalIgnoreCase))yield return p;
    }
    public static List<Entry> Catalog()
    {
        var result=new List<Entry>(); var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(Entry e){if(e.Valid&&seen.Add(e.Key))result.Add(e);}
        foreach(var (dir,recursive) in new[]{
            (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),false),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),false),
            (Environment.GetFolderPath(Environment.SpecialFolder.Programs),true),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),true)})
            try{foreach(var p in ShortcutFiles(dir,recursive))Add(Entry.FromPath(p));}catch{}
        // Windows' installed-application namespace, including packaged Store apps.
        object? shell=null,folder=null,items=null;
        try{
            var tp=Type.GetTypeFromProgID("Shell.Application"); if(tp!=null){
                shell=Activator.CreateInstance(tp);folder=((dynamic)shell!).NameSpace("shell:AppsFolder");items=((dynamic)folder!).Items();
                foreach(var item in (System.Collections.IEnumerable)items!){
                    try{dynamic app=item;string name=app.Name;string id=app.Path;
                        if(id.StartsWith(@"shell:AppsFolder\",StringComparison.OrdinalIgnoreCase))id=id.Substring(17);
                        Add(new Entry(name,id,true));
                    }catch{}finally{if(Marshal.IsComObject(item))Marshal.ReleaseComObject(item);}
                }
            }
        }catch{}finally{foreach(var o in new[]{items,folder,shell})if(o!=null&&Marshal.IsComObject(o))Marshal.ReleaseComObject(o);}
        return result.OrderBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
    }
    public static void Launch(Entry e)
    {
        if(!e.Valid)throw new InvalidOperationException("Invalid shortcut target.");
        if(e.IsStoreApp){
            var info=new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe")){UseShellExecute=false};
            info.ArgumentList.Add(@"shell:AppsFolder\"+e.Target);Process.Start(info);return;
        }
        if(!File.Exists(e.Target)&&!Directory.Exists(e.Target))throw new FileNotFoundException("The original item could not be found.",e.Target);
        Process.Start(new ProcessStartInfo(e.Target){UseShellExecute=true});
    }
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int cx,int cy,uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd,uint command);
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd,int index);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string className,string? title);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    static IntPtr DesktopHost()
    {
        var shell=GetShellWindow();if(shell==IntPtr.Zero)return shell;
        if(FindWindowEx(shell,IntPtr.Zero,"SHELLDLL_DefView",null)!=IntPtr.Zero)return shell;
        GetWindowThreadProcessId(shell,out uint shellPid);IntPtr worker=IntPtr.Zero;
        while((worker=FindWindowEx(IntPtr.Zero,worker,"WorkerW",null))!=IntPtr.Zero)
        {
            GetWindowThreadProcessId(worker,out uint pid);
            if(pid==shellPid&&IsWindowVisible(worker)&&FindWindowEx(worker,IntPtr.Zero,"SHELLDLL_DefView",null)!=IntPtr.Zero)return worker;
        }
        return shell;
    }
    public static void Lower(Window w)
    {
        var h=new WindowInteropHelper(w).Handle;if(h==IntPtr.Zero)return;
        var desktop=DesktopHost();var previous=desktop==IntPtr.Zero?IntPtr.Zero:GetWindow(desktop,3);
        if(previous==h)return;
        var after=desktop==IntPtr.Zero?new IntPtr(1):
            previous==IntPtr.Zero||(GetWindowLongPtr(previous,-20).ToInt64()&8)!=0?new IntPtr(-2):previous;
        SetWindowPos(h,after,0,0,0,0,0x0001|0x0002|0x0010);
    }
    public static void Reveal(Window w)=>Lower(w);
}
