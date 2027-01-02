using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GlassNest.Core;

namespace GlassNest;

// The existing manager remains the sole owner of the layout and launch targets.
// Native renderer receives display art plus opaque keys, never launch commands.
internal sealed class NativePanelSession : IDisposable
{
    readonly Process process;
    readonly NativePanelAssets assets;
    volatile bool ready;
    public bool Ready=>ready;
    internal string AssetDirectory=>assets.DirectoryPath;
    volatile bool disposed;
    public Entry? ResolveLaunch(string? key)=>assets.Resolve(key);
    public NativePanelSession(Folder folder,bool fixture,Action<JsonElement> onEvent,Action onExit)
    {
        string exe=Path.Combine(AppContext.BaseDirectory,"glassnest-compositor.exe");
        if(!File.Exists(exe))throw new FileNotFoundException("Native compositor missing",exe);
        assets=new NativePanelAssets(Path.Combine(Path.GetTempPath(),"GlassNest-Native"));
        string root=assets.DirectoryPath;
        Process? pending=null;
        try{
        List<object> items=new();
        for(int i=0;i<folder.Items.Count;i++){
            var entry=folder.Items[i];string? filename=null;int w=0,h=0;
            var bitmap=(folder.IconStyle=="Circle"?WindowsShell.GetCircleArt(entry):WindowsShell.GetIcon(entry)) as BitmapSource;
            if(bitmap!=null){var plain=new FormatConvertedBitmap(bitmap,PixelFormats.Pbgra32,null,0);w=plain.PixelWidth;h=plain.PixelHeight;
                if(w>0&&h>0&&w<=512&&h<=512){int stride=w*4;byte[] data=new byte[stride*h];plain.CopyPixels(data,stride,0);filename=$"icon-{i:D3}.bgra";File.WriteAllBytes(assets.CreatePath(filename),data);}
            }
            items.Add(new{name=entry.Name,key=assets.Register(entry),artwork=filename,artWidth=w,artHeight=h});
        }
        string config=assets.CreatePath("panel.json");
        File.WriteAllText(config,JsonSerializer.Serialize(new{id=folder.Id.ToString("N"),managerPid=Environment.ProcessId,name=folder.Name,columns=folder.Columns,rows=folder.Rows,iconSize=folder.IconSize,opacity=folder.Opacity,theme=folder.Theme,iconStyle=folder.IconStyle,motionStyle=folder.MotionStyle,motionSpeed=folder.MotionSpeed,scrollPace=folder.ScrollPace,hoverEffect=folder.HoverEffect,autoCollapse=folder.AutoCollapse,left=folder.Left,top=folder.Top,items}));
        var start=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=root};
        start.ArgumentList.Add(fixture?"--panel-fixture":"--panel");start.ArgumentList.Add(config);
        process=pending=new Process{StartInfo=start,EnableRaisingEvents=true};
        process.OutputDataReceived+=(_,e)=>{
            if(disposed||e.Data==null||e.Data.Length>8192)return;
            try{using var d=JsonDocument.Parse(e.Data);var record=d.RootElement.Clone();if(record.TryGetProperty("kind",out var kind)&&kind.GetString()=="ready")ready=true;onEvent(record);}catch(JsonException){}
        };
        process.ErrorDataReceived+=(_,_)=>{};
        process.Exited+=(_,_)=>{if(!disposed)onExit();};
        if(!process.Start())throw new InvalidOperationException("Native panel could not start.");
        process.BeginOutputReadLine();process.BeginErrorReadLine();
        }catch{
            disposed=true;
            if(pending!=null){try{if(!pending.HasExited){pending.Kill();pending.WaitForExit(1500);}}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}pending.Dispose();}
            assets.Dispose();throw;
        }
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;
        try{if(!process.HasExited){process.Kill();process.WaitForExit(1500);}}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        process.Dispose();
        assets.Dispose();
    }
}
