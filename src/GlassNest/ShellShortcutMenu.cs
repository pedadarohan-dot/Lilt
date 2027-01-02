using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using GlassNest.Core;

namespace GlassNest;

// Use the Windows Shell's classic context menu for the original shortcut,
// file, folder or AppsFolder item. Never manufacture commands from item text.
// The only Lilt-specific command removes a reference, not the original file.
internal static class ShellShortcutMenu
{
    const uint First=1, Last=0x6fff, Remove=0x7000, Open=0x7001;
    static bool showing;
    [ComImport,Guid("000214E6-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellFolder
    {
        [PreserveSig] int ParseDisplayName(IntPtr hwnd,IntPtr bind,[MarshalAs(UnmanagedType.LPWStr)] string name,ref uint eaten,out IntPtr pidl,ref uint attributes);
        [PreserveSig] int EnumObjects(IntPtr hwnd,uint flags,out IntPtr enumerator);
        [PreserveSig] int BindToObject(IntPtr pidl,IntPtr bind,ref Guid iid,out IntPtr result);
        [PreserveSig] int BindToStorage(IntPtr pidl,IntPtr bind,ref Guid iid,out IntPtr result);
        [PreserveSig] int CompareIDs(IntPtr lparam,IntPtr first,IntPtr second);
        [PreserveSig] int CreateViewObject(IntPtr hwnd,ref Guid iid,out IntPtr result);
        [PreserveSig] int GetAttributesOf(uint count,IntPtr items,ref uint attributes);
        [PreserveSig] int GetUIObjectOf(IntPtr hwnd,uint count,[MarshalAs(UnmanagedType.LPArray,SizeParamIndex=1)] IntPtr[] items,ref Guid iid,IntPtr reserved,[MarshalAs(UnmanagedType.Interface)] out IContextMenu menu);
    }
    [ComImport,Guid("000214E4-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(IntPtr menu,uint index,uint first,uint last,uint flags);
        [PreserveSig] int InvokeCommand(ref InvokeInfo info);
        [PreserveSig] int GetCommandString(UIntPtr id,uint type,IntPtr reserved,IntPtr name,uint length);
    }
    [ComImport,Guid("000214F4-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu2
    {
        [PreserveSig] int QueryContextMenu(IntPtr menu,uint index,uint first,uint last,uint flags);
        [PreserveSig] int InvokeCommand(ref InvokeInfo info);
        [PreserveSig] int GetCommandString(UIntPtr id,uint type,IntPtr reserved,IntPtr name,uint length);
        [PreserveSig] int HandleMenuMsg(uint msg,IntPtr w,IntPtr l);
    }
    [ComImport,Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu3
    {
        [PreserveSig] int QueryContextMenu(IntPtr menu,uint index,uint first,uint last,uint flags);
        [PreserveSig] int InvokeCommand(ref InvokeInfo info);
        [PreserveSig] int GetCommandString(UIntPtr id,uint type,IntPtr reserved,IntPtr name,uint length);
        [PreserveSig] int HandleMenuMsg(uint msg,IntPtr w,IntPtr l);
        [PreserveSig] int HandleMenuMsg2(uint msg,IntPtr w,IntPtr l,out IntPtr result);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct InvokeInfo
    {
        public uint Size,Mask;
        public IntPtr Owner,Verb,Parameters,Directory;
        public int Show;
        public uint HotKey;
        public IntPtr Icon;
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
    static extern int SHParseDisplayName(string path,IntPtr context,out IntPtr pidl,uint flags,out uint attributes);
    [DllImport("shell32.dll")]
    static extern int SHBindToParent(IntPtr pidl,ref Guid iid,[MarshalAs(UnmanagedType.Interface)] out IShellFolder parent,out IntPtr child);
    [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool AppendMenu(IntPtr menu,uint flags,UIntPtr id,string? text);
    [DllImport("user32.dll")] static extern uint TrackPopupMenuEx(IntPtr menu,uint flags,int x,int y,IntPtr owner,IntPtr parameters);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool EndMenu();
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd,uint msg,IntPtr w,IntPtr l);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd,int cmd);
    [DllImport("user32.dll")] static extern int GetMenuItemCount(IntPtr menu);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetMenuString(IntPtr menu,uint item,StringBuilder text,int max,uint flags);
    [StructLayout(LayoutKind.Sequential)] struct POINT{public int X,Y;}
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT pt);
    static HwndSource? owner; // Keep the owner alive while Shell dialogs are open.
    static HwndSource Owner()
    {
        if(owner!=null)return owner;
        owner=new HwndSource(new HwndSourceParameters("Lilt shortcut menu"){WindowStyle=unchecked((int)0x80000000),ExtendedWindowStyle=0x80,Width=1,Height=1,PositionX=-32000,PositionY=-32000});
        return owner;
    }
    static IContextMenu? Bind(Entry entry)
    {
        if(!entry.Valid)return null;
        IShellFolder? parent=null;IntPtr pidl=IntPtr.Zero;
        try{
            string path=entry.IsStoreApp?@"shell:AppsFolder\"+entry.Target:entry.Target;
            int hr=SHParseDisplayName(path,IntPtr.Zero,out pidl,0,out _);
            if(hr<0||pidl==IntPtr.Zero)return null;
            var iid=typeof(IShellFolder).GUID;
            hr=SHBindToParent(pidl,ref iid,out parent,out var child);
            if(hr<0||parent==null||child==IntPtr.Zero)return null;
            iid=typeof(IContextMenu).GUID;
            hr=parent.GetUIObjectOf(Owner().Handle,1,new[]{child},ref iid,IntPtr.Zero,out var context);
            return hr>=0?context:null;
        }finally{
            if(parent!=null&&Marshal.IsComObject(parent))Marshal.ReleaseComObject(parent);
            if(pidl!=IntPtr.Zero)Marshal.FreeCoTaskMem(pidl);
        }
    }
    // Never call InvokeCommand unless a real menu selection returns a shell ID.
    public static void Show(Entry entry,Action remove)
    {
        if(showing||!entry.Valid||!GetCursorPos(out var at))return;
        showing=true;
        IntPtr menu=IntPtr.Zero;
        IContextMenu? shell=null;
        HwndSource? source=null;
        HwndSourceHook? hook=null;
        try{
            source=Owner();IntPtr hwnd=source.Handle;
            // Native context menus only dismiss correctly on outside click when
            // the owner is foreground. Show/activate our own temporary toolwindow
            // on the actual right-click; never open a non-foreground popup.
            ShowWindow(hwnd,5);
            SetForegroundWindow(hwnd);
            if(GetForegroundWindow()!=hwnd)return;
            menu=CreatePopupMenu();if(menu==IntPtr.Zero)throw new InvalidOperationException("Could not create the Windows shortcut menu.");
            shell=Bind(entry);
            int result=shell?.QueryContextMenu(menu,0,First,Last,0)??-1;
            uint count=result<0?0:(uint)(result&0xffff);
            if(count==0){if(shell!=null){Marshal.ReleaseComObject(shell);shell=null;}AppendMenu(menu,0,(UIntPtr)Open,"Open");}
            AppendMenu(menu,0x800,UIntPtr.Zero,null);
            AppendMenu(menu,0,(UIntPtr)Remove,"Remove from Lilt folder");
            var cm3=shell as IContextMenu3;var cm2=shell as IContextMenu2;
            hook=(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled)=>{
                // Windows normally ends the menu on deactivation; explicitly
                // cancel on activation loss as a second safeguard.
                if(msg==0x1C&&w==IntPtr.Zero){EndMenu();return IntPtr.Zero;}
                if(msg is 0x117 or 0x2B or 0x2C or 0x120){
                    if(cm3!=null&&cm3.HandleMenuMsg2((uint)msg,w,l,out var response)>=0){handled=true;return response;}
                    if(cm2!=null&&cm2.HandleMenuMsg((uint)msg,w,l)>=0){handled=true;return IntPtr.Zero;}
                }return IntPtr.Zero;
            };
            source.AddHook(hook);
            // Binding shell extensions may take time. A later user click can
            // change foreground; do not steal it back or create a stuck menu.
            if(GetForegroundWindow()!=hwnd)return;
            uint chosen=TrackPopupMenuEx(menu,0x100|2,at.X,at.Y,hwnd,IntPtr.Zero);
            PostMessage(hwnd,0,IntPtr.Zero,IntPtr.Zero);ShowWindow(hwnd,0);
            if(chosen==Remove){remove();return;}
            if(chosen==Open){WindowsShell.Launch(entry);return;}
            if(shell!=null&&chosen>=First&&chosen-First<count){
                var info=new InvokeInfo{Size=(uint)Marshal.SizeOf<InvokeInfo>(),Owner=hwnd,Verb=(IntPtr)(chosen-First),Show=1};
                Marshal.ThrowExceptionForHR(shell.InvokeCommand(ref info));
            }
        }finally{
            if(source!=null&&hook!=null)source.RemoveHook(hook);
            if(source!=null)ShowWindow(source.Handle,0);
            if(menu!=IntPtr.Zero)DestroyMenu(menu);
            if(shell!=null&&Marshal.IsComObject(shell))Marshal.ReleaseComObject(shell);
            showing=false;
        }
    }
    // Read-only verification: actual Shell-generated verbs on a disposable item.
    internal static string[] Inspect(Entry entry)
    {
        var shell=Bind(entry)??throw new InvalidOperationException("Shell did not supply an item menu.");
        IntPtr menu=CreatePopupMenu();
        try{
            Marshal.ThrowExceptionForHR(shell.QueryContextMenu(menu,0,First,Last,0));
            var labels=new List<string>();
            for(uint i=0;i<GetMenuItemCount(menu);i++){var label=new StringBuilder(512);if(GetMenuString(menu,i,label,label.Capacity,0x400)>0)labels.Add(label.ToString());}
            return labels.ToArray();
        }finally{DestroyMenu(menu);Marshal.ReleaseComObject(shell);}
    }
}
