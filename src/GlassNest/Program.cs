using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Text.Json;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GlassNest.Core;
using Forms=System.Windows.Forms;
namespace GlassNest;

internal sealed class Program
{
    [STAThread] public static void Main(string[] args)
    {
        if(args.Length==2&&args[0]=="--shortcut-menu-self-test"){
            try{
                var path=Path.GetFullPath(args[1]);if(!Directory.Exists(path))throw new IOException("Fixture directory required.");
                var item=Path.Combine(path,"Menu fixture.txt");if(!File.Exists(item))throw new IOException("Fixture file required.");
                var labels=ShellShortcutMenu.Inspect(Entry.FromPath(item));
                File.WriteAllLines(Path.Combine(path,"menu-labels.txt"),labels);
                if(labels.Length<2)throw new Exception("Shell returned insufficient commands.");
                var link=Path.Combine(path,"Menu fixture.lnk");
                if(File.Exists(link)){
                    var links=ShellShortcutMenu.Inspect(Entry.FromPath(link));
                    File.WriteAllLines(Path.Combine(path,"link-menu-labels.txt"),links);
                    if(!links.Any(x=>x.Replace("&","").Contains("Properties",StringComparison.OrdinalIgnoreCase)))throw new Exception("The shortcut has no Properties command.");
                }
                var store=ShellShortcutMenu.Inspect(new Entry("Calculator","Microsoft.WindowsCalculator_8wekyb3d8bbwe!App",true));
                File.WriteAllLines(Path.Combine(path,"store-menu-labels.txt"),store);
                if(store.Length<1)throw new Exception("Packaged app menu was empty.");
                File.WriteAllText(Path.Combine(path,"PASS.txt"),"Windows generated actual file, app shortcut and packaged app menus.");
            }catch(Exception ex){File.WriteAllText(Path.Combine(args[1],"FAIL.txt"),ex.ToString());Environment.ExitCode=1;}
            return;
        }
        if(args.Length==2&&args[0]=="--settings-self-test"){
            try{SettingsDiagnostic.Run(args[1]);Environment.ExitCode=0;}
            catch(Exception ex){try{File.WriteAllText(Path.Combine(args[1],"FAIL.txt"),ex.ToString());}catch{}Environment.ExitCode=1;}
            return;
        }
        if(args.Length==2&&args[0]=="--render-self-test"){
            try{NativeVisualTest.Run(args[1]);Environment.ExitCode=0;}
            catch(Exception ex){Console.Error.WriteLine(ex);Environment.ExitCode=1;}
            return;
        }
        bool memoryTest=args.Length==2&&args[0]=="--memory-self-test";
        bool fixture=memoryTest||args.Length==2&&(args[0]=="--native-test"||args[0]=="--native-test-large");
        bool native=fixture||!args.Contains("--wpf-fallback");
        string? isolatedLayout=fixture?BuildFixture(args[1],memoryTest||args[0]=="--native-test-large"):null;
        using var mutex=new Mutex(true,fixture?"Local\\GlassNest-Native-Test":"Local\\GlassNest-Desktop",out bool first);
        if(!first){MessageBox.Show("Lilt is already running. Open it from the notification area.","Lilt");return;}
        // Native folders keep their own GPU compositor. Software-render the
        // lightweight WPF management controls to avoid a second D3D allocation.
        if(native) RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        try{var controller=new Controller(app,isolatedLayout,native,fixture);controller.Start();
            if(memoryTest)controller.BeginMemorySelfTest(Path.GetDirectoryName(isolatedLayout!)!);
            app.Run();controller.Dispose();
        }
        catch(Exception ex){if(memoryTest){File.WriteAllText(Path.Combine(args[1],"FAIL.txt"),ex.ToString());Environment.ExitCode=1;}else MessageBox.Show(ex.Message,"Lilt could not start",MessageBoxButton.OK,MessageBoxImage.Error);}
    }
    static string BuildFixture(string directory,bool large)
    {
        directory=Path.GetFullPath(directory);if(Directory.Exists(directory)||File.Exists(directory))throw new IOException("Fixture directory must be fresh.");Directory.CreateDirectory(directory);
        var f=new Folder{Name=large?"Large Lilt test":"Native Lilt test",Left=120,Top=40};if(large){f.Columns=2;f.Rows=2;f.Theme="Pearl";f.Opacity=1;}f.Add(new Entry("Calculator","Microsoft.WindowsCalculator_8wekyb3d8bbwe!App",true));
        for(int i=1;i<=(large?19:10);i++){var p=Path.Combine(directory,$"Sample {i}.txt");File.WriteAllText(p,"Synthetic native renderer test");f.Add(Entry.FromPath(p));}
        var path=Path.Combine(directory,"layout.json");new LayoutStore(path).Save(new Layout{Folders=new(){f}});return path;
    }
}
internal sealed class Controller : IDisposable
{
    readonly Application app;
    readonly LayoutStore store;
    public Layout Layout {get;}
    readonly Dictionary<Guid,FolderWindow> windows=new();
    readonly Dictionary<Guid,NativePanelSession> nativeWindows=new();
    readonly bool nativeEnabled,fixture;
    Manager? manager;
    Forms.NotifyIcon? tray;
    bool closing;
    public Controller(Application app,string? layoutPath=null,bool nativeEnabled=false,bool fixture=false){this.app=app;this.nativeEnabled=nativeEnabled;this.fixture=fixture;store=new(layoutPath??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GlassNest","layout.json"));Layout=store.Load();}
    public void Start()
    {
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add("Manage folders",null,(_,_)=>app.Dispatcher.Invoke(ShowManager));
        menu.Items.Add("New folder",null,(_,_)=>app.Dispatcher.Invoke(()=>Edit(null)));
        menu.Items.Add("Show all folders",null,(_,_)=>app.Dispatcher.Invoke(ShowFolders));
        menu.Items.Add("Hide all folders",null,(_,_)=>app.Dispatcher.Invoke(HideFolders));
        menu.Items.Add("Exit Lilt",null,(_,_)=>app.Dispatcher.Invoke(Exit));
        tray=new Forms.NotifyIcon{Icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)??System.Drawing.SystemIcons.Application,Visible=true,Text="Lilt • Desktop folders",ContextMenuStrip=menu};
        tray.DoubleClick+=(_,_)=>app.Dispatcher.Invoke(ShowManager);
        foreach(var f in Layout.Folders)CreateWindow(f);
        ShowManager();
    }
    void CreateWindow(Folder f){if(nativeEnabled&&TryNative(f))return;CreateWpf(f);}
    void CreateWpf(Folder f){var w=new FolderWindow(this,f);windows[f.Id]=w;w.Show();WindowsShell.Lower(w);}
    bool TryNative(Folder f)
    {
        // The native renderer owns bounded scrolling for oversized folders.
        // Never switch materials solely because the user added more shortcuts.
        if(f.Items.Count>256)return false;
        try{
            NativePanelSession? session=null;
            session=new NativePanelSession(f,fixture,eventData=>app.Dispatcher.BeginInvoke(()=>{if(session!=null&&nativeWindows.TryGetValue(f.Id,out var current)&&ReferenceEquals(current,session))HandleNative(f,eventData);}),()=>app.Dispatcher.BeginInvoke(()=>{if(session!=null&&nativeWindows.TryGetValue(f.Id,out var current)&&ReferenceEquals(current,session)){nativeWindows.Remove(f.Id);session.Dispose();if(!closing){CreateWpf(f);manager?.Refresh();}}}));
            nativeWindows[f.Id]=session;
            // The helper owns the rendered pixels; free transient shell bitmaps.
            WindowsShell.ClearIconCaches();
            var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(8)};timer.Tick+=(_,_)=>{timer.Stop();if(nativeWindows.TryGetValue(f.Id,out var cur)&&ReferenceEquals(cur,session)&&!cur.Ready){nativeWindows.Remove(f.Id);cur.Dispose();if(!closing){CreateWpf(f);manager?.Refresh();}}};timer.Start();return true;
        }catch{return false;}
    }
    void HandleNative(Folder f,JsonElement e)
    {
        try{
            if(!e.TryGetProperty("kind",out var kind))return;
            switch(kind.GetString()){
                case "launch":var key=e.GetProperty("key").GetString();var item=nativeWindows.TryGetValue(f.Id,out var active)?active.ResolveLaunch(key):null;if(item!=null&&f.Items.Contains(item))WindowsShell.Launch(item);break;
                case "context":
                    var menuKey=e.GetProperty("key").GetString();
                    var menuItem=nativeWindows.TryGetValue(f.Id,out var menuSession)?menuSession.ResolveLaunch(menuKey):null;
                    if(menuItem!=null&&f.Items.Contains(menuItem))ShellShortcutMenu.Show(menuItem,()=>{if(f.Items.Remove(menuItem)){Save();RefreshWindow(f);}});
                    break;
                case "reorder":
                    var dragKey=e.GetProperty("key").GetString();
                    var dragItem=nativeWindows.TryGetValue(f.Id,out var dragSession)?dragSession.ResolveLaunch(dragKey):null;
                    int from=dragItem==null?-1:f.Items.IndexOf(dragItem),to=e.GetProperty("to").GetInt32();
                    if(from>=0&&to>=0&&to<f.Items.Count){f.Move(from,to);Save();}
                    break;
                case "move":double l=e.GetProperty("left").GetDouble(),t=e.GetProperty("top").GetDouble();if(double.IsFinite(l)&&double.IsFinite(t)&&Math.Abs(l)<1000000&&Math.Abs(t)<1000000){f.Left=l;f.Top=t;Save();}break;
                case "ready":manager?.Refresh();break;
                case "edit":ShowManager();Edit(f);break;
            }
        }catch(Exception ex){MessageBox.Show("Native folder action could not complete. "+ex.Message,"Lilt");}
    }
    void RefreshWindow(Folder f){if(nativeWindows.Remove(f.Id,out var n)){n.Dispose();CreateWindow(f);}else if(windows.Remove(f.Id,out var w)){w.Close();CreateWindow(f);}else CreateWindow(f);}
    public void ShowFolders(){if(manager?.IsVisible==true)manager.Close();foreach(var f in Layout.Folders.Where(f=>windows.ContainsKey(f.Id)).ToArray()){if(nativeEnabled){var w=windows[f.Id];windows.Remove(f.Id);w.Close();CreateWindow(f);}else{var w=windows[f.Id];w.Show();w.WindowState=WindowState.Normal;WindowsShell.Reveal(w);}}foreach(var f in Layout.Folders.Where(f=>!windows.ContainsKey(f.Id)).ToArray()){if(nativeWindows.TryGetValue(f.Id,out var n)&&n.Ready)continue;if(nativeWindows.Remove(f.Id,out n))n.Dispose();CreateWindow(f);}}
    // App-owned synthetic regression: no external input, no real user layout.
    internal void BeginMemorySelfTest(string root)
    {
        if(!fixture)throw new InvalidOperationException("Diagnostic requires a fixture.");
        var started=DateTime.UtcNow;int phase=0;string[] before=Array.Empty<string>();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(150)};
        timer.Tick+=(_,_)=>{
            try{
                if(DateTime.UtcNow-started>TimeSpan.FromSeconds(18))throw new TimeoutException("Native diagnostic did not become ready.");
                if(nativeWindows.Count!=Layout.Folders.Count||nativeWindows.Values.Any(n=>!n.Ready))return;
                if(phase==0){
                    before=nativeWindows.Values.Select(n=>n.AssetDirectory).ToArray();
                    if(!before.All(Directory.Exists))throw new Exception("First fixture assets missing.");
                    ShowFolders();if(manager!=null)throw new Exception("Manager stayed open.");
                    if(!before.SequenceEqual(nativeWindows.Values.Select(n=>n.AssetDirectory)))throw new Exception("Show unnecessarily restarted a ready desktop folder.");
                    HideFolders();if(before.Any(Directory.Exists))throw new Exception("Hide did not release assets.");
                    ShowFolders();phase=1;return;
                }
                if(before.Any(Directory.Exists))throw new Exception("Old fixture assets remain.");
                var after=nativeWindows.Values.Select(n=>n.AssetDirectory).ToArray();
                if(!after.All(Directory.Exists)||before.Intersect(after).Any())throw new Exception("Recreated fixture assets invalid.");
                timer.Stop();Exit();
                if(after.Any(Directory.Exists))throw new Exception("Fixture assets remain after exit.");
                File.WriteAllText(Path.Combine(root,"PASS.txt"),"Manager closes without a helper restart; hide/show recreates; both asset generations cleaned on disposal.");
            }catch(Exception ex){timer.Stop();File.WriteAllText(Path.Combine(root,"FAIL.txt"),ex.ToString());Environment.ExitCode=1;Exit();}
        };
        timer.Start();
    }
    public void HideFolders(){foreach(var w in windows.Values)w.Hide();foreach(var n in nativeWindows.Values)n.Dispose();nativeWindows.Clear();manager?.Refresh();}
    public string RendererStatus(Folder f)=>nativeWindows.TryGetValue(f.Id,out var n)?(n.Ready?"Native compositor":"Native starting"):windows.TryGetValue(f.Id,out var w)&&w.IsVisible?(nativeEnabled?"WPF fallback":"WPF preview"):"Hidden";
    public void ShowManager(){if(manager==null){manager=new Manager(this);manager.Closed+=(_,_)=>{manager=null;WindowsShell.ClearIconCaches();app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>GC.Collect(2,GCCollectionMode.Optimized,false,false)));};manager.Show();}else{manager.Show();manager.WindowState=WindowState.Normal;manager.Activate();} manager.Refresh();}
    public void Save(){if(closing)return;try{store.Save(Layout);manager?.Refresh();}catch(Exception ex){MessageBox.Show("Your change is in memory, but could not be saved. "+ex.Message,"Lilt");}}
    public void Edit(Folder? folder,string initialPage="General")
    {
        var editor=new FolderEditor(folder,initialPage);if(manager?.IsVisible==true)editor.Owner=manager;
        if(editor.ShowDialog()!=true){WindowsShell.ClearIconCaches();return;}
        var newFolder=editor.Result!;
        if(folder==null){newFolder.Left=36+Layout.Folders.Count%4*34;newFolder.Top=50+Layout.Folders.Count%4*30;Layout.Folders.Add(newFolder);CreateWindow(newFolder);}
        else{
            folder.Name=newFolder.Name;folder.Items=newFolder.Items;folder.Columns=newFolder.Columns;folder.Rows=newFolder.Rows;folder.IconSize=newFolder.IconSize;folder.Opacity=newFolder.Opacity;folder.Theme=newFolder.Theme;folder.IconStyle=newFolder.IconStyle;folder.MotionStyle=newFolder.MotionStyle;folder.MotionSpeed=newFolder.MotionSpeed;folder.ScrollPace=newFolder.ScrollPace;folder.HoverEffect=newFolder.HoverEffect;folder.AutoCollapse=newFolder.AutoCollapse;
            RefreshWindow(folder);
        }
        Save();WindowsShell.ClearIconCaches();
    }
    public void Delete(Folder f)
    {
        if(MessageBox.Show($"Remove the folder \"{f.Name}\" from Lilt? This removes only the saved references; none of your apps or files will be deleted.","Remove folder",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        if(windows.Remove(f.Id,out var w))w.Close();if(nativeWindows.Remove(f.Id,out var n))n.Dispose();
        Layout.Folders.Remove(f);Save();
    }
    public void Transfer(Guid source, string key, Folder dest, int index)
    {
        var src=Layout.Folders.FirstOrDefault(f=>f.Id==source);
        if(src==null)return;
        var item=src.Items.FirstOrDefault(e=>e.Key==key);
        if(item==null)return;
        if(src==dest){int from=src.Items.IndexOf(item);src.Move(from,Math.Clamp(index,0,src.Items.Count-1));}
        else{
            if(!dest.Add(item))return;
            int last=dest.Items.Count-1;dest.Move(last,Math.Clamp(index,0,last));src.Items.Remove(item);
        }
        RefreshWindow(src);if(src!=dest)RefreshWindow(dest);Save();
    }
    public void Exit(){Save();closing=true;foreach(var w in windows.Values)w.Close();foreach(var n in nativeWindows.Values)n.Dispose();nativeWindows.Clear();manager?.Close();app.Shutdown();}
    public void Dispose(){foreach(var n in nativeWindows.Values)n.Dispose();nativeWindows.Clear();if(tray!=null){tray.Visible=false;tray.Dispose();}}
}
internal sealed class Manager : Window
{
    readonly Controller controller;
    readonly StackPanel body=new();
    readonly TextBox search=new();
    readonly TextBlock heading=SettingsUi.T("Folders",23,SettingsUi.Text,true),subtitle=SettingsUi.T("",13,SettingsUi.Muted);
    readonly Dictionary<string,Button> navigation=new();
    string page="Folders";
    bool settingSearch;
    static readonly (string Key,string Glyph,string Hint)[] Pages={
        ("Folders","\uE8B7","create edit remove apps files desktop folders organize shortcuts"),
        ("Appearance","\uE790","theme pearl graphite ocean glass opacity layout columns rows icon size circle original"),
        ("General","\uE713","show hide desktop folders exit tray motion memory performance controls"),
        ("About","\uE946","version credits license privacy native renderer Smooth")};
    public Manager(Controller c)
    {
        controller=c;SettingsUi.Window(this,"Lilt settings");WindowStartupLocation=WindowStartupLocation.CenterScreen;
        var nav=SettingsUi.SidebarPanel("Lilt","Desktop folders");
        var label=SettingsUi.T("Find a setting",12,SettingsUi.Muted,true);label.Margin=new Thickness(0,0,0,5);nav.Children.Add(label);
        SettingsUi.Input(search);search.Margin=new Thickness(0,0,0,14);search.ToolTip="Search settings and folder names";System.Windows.Automation.AutomationProperties.SetName(search,"Find a setting");nav.Children.Add(search);
        foreach(var p in Pages){var key=p.Key;var n=SettingsUi.Nav(p.Glyph,key,()=>Open(key));navigation[key]=n;nav.Children.Add(n);}
        var right=new DockPanel{Margin=new Thickness(26,22,24,20)};
        var header=new StackPanel{Margin=new Thickness(0,0,0,11)};header.Children.Add(heading);subtitle.Margin=new Thickness(0,6,0,2);header.Children.Add(subtitle);DockPanel.SetDock(header,Dock.Top);right.Children.Add(header);
        right.Children.Add(SettingsUi.Scroll(body));Content=SettingsUi.Shell(this,nav,right);
        search.TextChanged+=(_,_)=>{if(!settingSearch)Refresh();};Refresh();
    }
    void Open(string next)
    {
        settingSearch=true;search.Clear();settingSearch=false;page=next;Refresh();
    }
    public void Refresh()
    {
        body.Children.Clear();
        string q=search.Text.Trim();
        foreach(var n in navigation)SettingsUi.Select(n.Value,q.Length==0&&n.Key==page);
        if(q.Length>0){Search(q);return;}
        heading.Text=page;
        switch(page){
            case "Folders":Folders();break;
            case "Appearance":Appearance();break;
            case "General":General();break;
            case "About":About();break;
        }
    }
    void Folders()
    {
        subtitle.Text="Your apps, shortcuts and files, grouped on the desktop.";
        var top=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,4,0,10)};
        top.Children.Add(SettingsUi.Button("+ Create folder",()=>controller.Edit(null),true));
        top.Children.Add(SettingsUi.Button("Show desktop folders",controller.ShowFolders));body.Children.Add(top);
        SettingsUi.Section(body,"Your folders");
        if(controller.Layout.Folders.Count==0){body.Children.Add(SettingsUi.Card(SettingsUi.T("No folders yet. Create one from the apps you use every day.",13,SettingsUi.Muted)));return;}
        foreach(var f in controller.Layout.Folders)FolderRow(f,false);
    }
    void FolderRow(Folder f,bool appearance)
    {
        var g=new Grid();g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});g.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var label=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)};
        label.Children.Add(SettingsUi.T(f.Name,15,SettingsUi.Text,true));
        var detail=appearance?$"{f.Theme}  •  {f.Columns} × {f.Rows}  •  {f.IconStyle}":$"{f.Items.Count} apps and files  •  {controller.RendererStatus(f)}";
        label.Children.Add(SettingsUi.T(detail,12,SettingsUi.Muted));g.Children.Add(label);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        actions.Children.Add(SettingsUi.Button(appearance?"Customize":"Edit",()=>controller.Edit(f,appearance?"Appearance":"General")));
        if(!appearance)actions.Children.Add(SettingsUi.Button("Remove",()=>controller.Delete(f),danger:true));
        Grid.SetColumn(actions,1);g.Children.Add(actions);body.Children.Add(SettingsUi.Card(g));
    }
    void Appearance()
    {
        subtitle.Text="Choose the glass, icon shape, compact grid and motion for each folder.";
        SettingsUi.Section(body,"Folder appearance");
        if(controller.Layout.Folders.Count==0){body.Children.Add(SettingsUi.Row("Create a folder","Appearance is configured individually.",SettingsUi.Button("Create",()=>controller.Edit(null),true)));return;}
        foreach(var f in controller.Layout.Folders)FolderRow(f,true);
        SettingsUi.Section(body,"Motion");
        body.Children.Add(SettingsUi.Card(SettingsUi.T("Each folder has its own spring style, speed, hover, scroll and outside-click behavior. Windows' animation preference is respected.",13,SettingsUi.Muted)));
    }
    void General()
    {
        subtitle.Text="Desktop visibility and everyday controls.";
        SettingsUi.Section(body,"Desktop");
        body.Children.Add(SettingsUi.Row("Show desktop folders","Reveal every folder and close this settings window.",SettingsUi.Button("Show",controller.ShowFolders,true)));
        body.Children.Add(SettingsUi.Row("Hide desktop folders","Temporarily hide the panels without removing your shortcuts.",SettingsUi.Button("Hide",controller.HideFolders)));
        SettingsUi.Section(body,"Interaction");
        body.Children.Add(SettingsUi.Card(SettingsUi.T("Click a folder's empty glass to expand. Double-click an app to launch it. Drag the folder name to position it. Click outside an expanded folder to collapse.",13,SettingsUi.Muted)));
        SettingsUi.Section(body,"Performance");
        body.Children.Add(SettingsUi.Card(SettingsUi.T("The folders use the native compositor. Settings use a lightweight software renderer, and icon caches are released when no longer needed.",13,SettingsUi.Muted)));
        SettingsUi.Section(body,"App");
        body.Children.Add(SettingsUi.Row("Exit Lilt","Closes the folders and saves their positions.",SettingsUi.Button("Exit",controller.Exit,danger:true)));
    }
    void About()
    {
        subtitle.Text="Lilt for Windows";
        SettingsUi.Section(body,"Lilt");
        body.Children.Add(SettingsUi.Card(SettingsUi.T("A native desktop folder organizer. Your folders contain references to existing apps and files; Lilt never moves the originals.",13,SettingsUi.Text)));
        SettingsUi.Section(body,"Renderer and credits");
        body.Children.Add(SettingsUi.Card(SettingsUi.T("Built with .NET and a Rust Windows compositor, using Smooth’s permissively licensed compose, motion and shapes crates. Third-party notices are included with the release.",13,SettingsUi.Muted)));
        SettingsUi.Section(body,"Privacy");
        body.Children.Add(SettingsUi.Card(SettingsUi.T("Folder layout and icon artwork are local. No accounts, cloud service or screen recording are required.",13,SettingsUi.Muted)));
    }
    void Search(string q)
    {
        heading.Text="Search settings";subtitle.Text=$"Results for “{q}”";bool match=false;
        foreach(var item in Pages.Where(x=>x.Key.Contains(q,StringComparison.OrdinalIgnoreCase)||x.Hint.Contains(q,StringComparison.OrdinalIgnoreCase))){
            string key=item.Key;body.Children.Add(SettingsUi.Row(key,item.Hint.Split(' ')[0]+" settings",SettingsUi.Button("Open",()=>Open(key))));match=true;
        }
        foreach(var f in controller.Layout.Folders.Where(x=>x.Name.Contains(q,StringComparison.OrdinalIgnoreCase))){FolderRow(f,false);match=true;}
        if(!match)body.Children.Add(SettingsUi.Card(SettingsUi.T("No matching settings or folders.",13,SettingsUi.Muted)));
    }
    internal void DiagnosticNavigate(string key)=>Open(key);
    internal void DiagnosticSearch(string value)=>search.Text=value;
    internal int DiagnosticRows=>body.Children.Count;
}

// Offscreen render regression, using real WPF controls and synthetic local inputs.
// Run before replacing an existing desktop preview; failure never touches user layout.
internal static class NativeVisualTest
{
    internal static void Run(string output)
    {
        output=Path.GetFullPath(output);
        if(Directory.Exists(output)||File.Exists(output))throw new IOException("Diagnostic output must be a fresh directory.");
        Directory.CreateDirectory(output);
        try{
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            using var controller=new Controller(app,Path.Combine(output,"test-layout.json"));
            var folder=new Folder{Name="Lilt test",Columns=3,Rows=3,IconStyle="Circle"};
            folder.Add(new Entry("Calculator","Microsoft.WindowsCalculator_8wekyb3d8bbwe!App",true));
            for(int i=1;i<=10;i++){var path=Path.Combine(output,$"Sample {i}.txt");File.WriteAllText(path,"Synthetic Lilt render fixture");folder.Add(Entry.FromPath(path));}
            var w=new FolderWindow(controller,folder);
            var reports=new List<string>();
            foreach(double scale in new[]{1d,1.25d})foreach(bool expanded in new[]{false,true}){
                var image=w.RenderDiagnostic(expanded,scale); if(w.Left!=folder.Left||w.Top!=folder.Top)throw new InvalidOperationException("Folder anchor moved during resize");
                var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
                string tag=(expanded?"expanded":"compact")+(scale==1?"-100":"-125");
                using(var file=File.Create(Path.Combine(output,tag+".png")))encoder.Save(file);
                int iw=image.PixelWidth,ih=image.PixelHeight,stride=iw*4;var pixels=new byte[stride*ih];image.CopyPixels(pixels,stride,0);
                byte A(double x,double y)=>pixels[(Math.Clamp((int)(y*scale),0,ih-1)*iw+Math.Clamp((int)(x*scale),0,iw-1))*4+3];
                double wd=iw/scale,hd=ih/scale;
                byte bottom=A(wd/2,hd-17),left=A(18,hd-40),outside=A(2,hd-3);
                reports.Add($"{tag}: {iw}x{ih}; bottom alpha {bottom}; inner-left alpha {left}; outside alpha {outside}");
                if(bottom<100||left<100||outside>80)throw new InvalidOperationException($"Background clipping or corner overflow: {reports[^1]}");
            }
            File.WriteAllLines(Path.Combine(output,"PASS.txt"),reports);w.Close();app.Shutdown();
        }catch(Exception ex){File.WriteAllText(Path.Combine(output,"FAIL.txt"),ex.ToString());throw;}
    }
}

// Own-code UI regression: only synthetic fixtures, no desktop capture or input.
internal static class SettingsDiagnostic
{
    static void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);}
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(IntPtr hwnd,int attribute,out int value,int size);
    static void VerifyGlass(Window window,string output)
    {
        window.ShowActivated=false;window.ShowInTaskbar=false;window.Show();
        try{
            var hwnd=new System.Windows.Interop.WindowInteropHelper(window).Handle;
            var chrome=System.Windows.Shell.WindowChrome.GetWindowChrome(window);
            Check(hwnd!=IntPtr.Zero&&chrome!=null&&chrome.CaptionHeight==44,"live glass chrome");
            Check(window.Content is Border b&&b.CornerRadius.TopLeft==24&&b.BorderThickness.Left==1,"rounded framed settings");
            int cornerResult=DwmGetWindowAttribute(hwnd,33,out int corner,4);
            int backdropResult=DwmGetWindowAttribute(hwnd,38,out int backdrop,4);
            if(OperatingSystem.IsWindowsVersionAtLeast(10,0,22621)&&!SystemParameters.HighContrast)
                Check(cornerResult==0&&corner==2&&backdropResult==0&&backdrop==3,"DWM acrylic and rounded attributes");
            File.AppendAllText(output,$"{window.Title}: HWND valid; corner={corner} result={cornerResult}; backdrop={backdrop} result={backdropResult}"+Environment.NewLine);
        }finally{window.Hide();}
    }
    static void Capture(Window window,string output,int width,int height)
    {
        var root=(FrameworkElement)window.Content;
        root.Measure(new Size(width,height));root.Arrange(new Rect(0,0,width,height));root.UpdateLayout();
        var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);bitmap.Render(root);
        var enc=new System.Windows.Media.Imaging.PngBitmapEncoder();enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var f=File.Create(output);enc.Save(f);
    }
    public static void Run(string path)
    {
        path=Path.GetFullPath(path);if(Directory.Exists(path)||File.Exists(path))throw new IOException("New diagnostic directory required.");
        Directory.CreateDirectory(path);RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};var fixture=new Folder{Name="Design tools",Columns=2,Rows=2};
        var one=Entry.FromPath(Path.Combine(path,"one.txt"));var two=Entry.FromPath(Path.Combine(path,"two.txt"));var three=Entry.FromPath(Path.Combine(path,"three.txt"));
        File.WriteAllText(one.Target,"Fixture one");File.WriteAllText(two.Target,"Fixture two");File.WriteAllText(three.Target,"Fixture three");
        fixture.Add(one);var store=new LayoutStore(Path.Combine(path,"layout.json"));store.Save(new Layout{Folders=new(){fixture}});
        using var controller=new Controller(app,Path.Combine(path,"layout.json"),true,true);
        var manager=new Manager(controller);
        foreach(string page in new[]{"Folders","Appearance","General","About"}){manager.DiagnosticNavigate(page);Check(manager.DiagnosticRows>0,page+" rendered");Capture(manager,Path.Combine(path,"manager-"+page.ToLower()+".png"),860,585);}
        VerifyGlass(manager,Path.Combine(path,"glass-window.txt"));manager.DiagnosticSearch("motion");Check(manager.DiagnosticRows>0,"search results");manager.DiagnosticSearch("unmatched-x90");Check(manager.DiagnosticRows==1,"empty search");manager.Close();
        var editor=new FolderEditor(fixture,"General",true);
        foreach(string page in new[]{"General","Apps & files","Appearance","Motion"}){editor.DiagnosticPage(page);Capture(editor,Path.Combine(path,"editor-"+page.Replace(" & ","-").ToLower()+".png"),940,605);}
        VerifyGlass(editor,Path.Combine(path,"glass-window.txt"));editor.DiagnosticApps(two,three);editor.DiagnosticCustomize();var changed=editor.DiagnosticSave();
        Check(changed.Name=="Customized fixture"&&changed.Columns==5&&changed.Rows==4&&changed.IconSize==56&&changed.Theme=="Ocean"&&changed.IconStyle=="Original"&&Math.Abs(changed.Opacity-.65)<.001,"appearance controls");
        Check(changed.MotionStyle=="Calm"&&changed.MotionSpeed=="Relaxed"&&changed.ScrollPace=="Fast"&&!changed.HoverEffect&&!changed.AutoCollapse,"motion controls");
        Check(changed.Items.Count==3&&changed.Items[1]==three&&changed.Items[2]==two,"picker add and reorder");
        Check(fixture.Name=="Design tools"&&fixture.Items.Count==1,"draft isolated until save");
        store.Save(new Layout{Folders=new(){changed}});var saved=store.Load().Folders.Single();Check(saved.MotionStyle=="Calm"&&saved.MotionSpeed=="Relaxed"&&saved.ScrollPace=="Fast"&&!saved.HoverEffect&&!saved.AutoCollapse&&saved.Columns==5,"all customizations persist");
        var reset=editor.DiagnosticReset();Check(reset.Columns==3&&reset.Rows==3&&reset.IconSize==40&&reset.Theme=="Graphite"&&reset.IconStyle=="Circle"&&Math.Abs(reset.Opacity-.85)<.001&&reset.MotionStyle=="Springy"&&reset.MotionSpeed=="Normal"&&reset.ScrollPace=="Normal"&&reset.HoverEffect&&reset.AutoCollapse,"reset controls");
        Check(reset.Items.Count==3,"reset leaves shortcuts unchanged");editor.Close();app.Shutdown();
        File.WriteAllText(Path.Combine(path,"PASS.txt"),"Live glass window chrome, all four manager pages, search, four editor pages, picker add/reorder, all appearance and motion controls, independent draft, persistence, and reset passed.");
    }
}
