using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Animation;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using GlassNest.Core;
namespace GlassNest;

internal sealed class FolderWindow : Window
{
    const string DragFormat="GlassNest/FolderEntry";
    readonly Controller controller;
    readonly Folder folder;
    readonly Border glass=new();
    readonly Canvas frame=new(){ClipToBounds=true};
    readonly ScaleTransform glassScale=new(1,1);
    readonly RectangleGeometry contentClip=new();
    double panelW,panelH;
    (double W,double H) compact,full;
    readonly Grid layout=new();
    readonly DockPanel header=new();
    readonly TextBlock heading=Ui.Text("",14,"#F3F7FC",true),hint=Ui.Text("",10,"#A6B9C9");
    readonly ScrollViewer scroll=new(){HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden,ClipToBounds=true};
    readonly UniformGrid icons=new(){HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Top};
    Animated? width,height;
    bool expanded,rendering,backgroundPressed,backgroundMoved,closing;
    Point pressScreen,pressOrigin;
    Border? selected;
    readonly DispatcherTimer outside=new(){Interval=TimeSpan.FromMilliseconds(45)};
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out NativePoint point);
    [StructLayout(LayoutKind.Sequential)] struct NativePoint {public int X,Y;}
    IntPtr NoActivate(IntPtr hwnd,int msg,IntPtr w,IntPtr l,ref bool handled){if(msg==0x21){handled=true;return new IntPtr(3);}return IntPtr.Zero;}

    public FolderWindow(Controller controller,Folder folder)
    {
        this.controller=controller;this.folder=folder;
        Title=folder.Name+" • Lilt";WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;AllowsTransparency=true;Background=Brushes.Transparent;
        ShowInTaskbar=false;Topmost=false;WindowStartupLocation=WindowStartupLocation.Manual;ShowActivated=false;
        FontFamily=new FontFamily("Segoe UI Variable Text");
        // Transparent outer padding keeps the rounded glass and shadow unclipped.
        // A fixed, cached background layer and a separately clipped content layer.
        // Never resize the HWND or remeasure the icon grid on animation frames.
        // Canvas measures its children independently of the native host. A Grid
        // constrained by the compact host creates a layout clip on the full-size
        // child *before* its render transform; it amputates the rounded bottom.
        Canvas.SetLeft(glass,9);Canvas.SetTop(glass,9);glass.CornerRadius=new CornerRadius(34);
        glass.HorizontalAlignment=HorizontalAlignment.Left;glass.VerticalAlignment=VerticalAlignment.Top;
        glass.BorderThickness=new Thickness(1);glass.RenderTransform=glassScale;
        glass.CacheMode=new BitmapCache{EnableClearType=false,RenderAtScale=1};
        glass.Effect=new DropShadowEffect{ShadowDepth=3,BlurRadius=14,Opacity=.26,Color=Colors.Black};
        Canvas.SetLeft(layout,22);Canvas.SetTop(layout,22);layout.HorizontalAlignment=HorizontalAlignment.Left;layout.VerticalAlignment=VerticalAlignment.Top;layout.Clip=contentClip;
        frame.Children.Add(glass);frame.Children.Add(layout);Content=frame;
        layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(40)});layout.RowDefinitions.Add(new RowDefinition());
        heading.TextTrimming=TextTrimming.CharacterEllipsis;heading.TextWrapping=TextWrapping.NoWrap;
        heading.VerticalAlignment=VerticalAlignment.Center;
        var cap=new StackPanel{Margin=new Thickness(0,0,0,8)};cap.Children.Add(heading);cap.Children.Add(hint);header.Children.Add(cap);layout.Children.Add(header);
        scroll.Content=icons;CalmScroll.Attach(scroll,folder);Grid.SetRow(scroll,1);layout.Children.Add(scroll);
        frame.AllowDrop=true;frame.DragOver+=OnDragOver;frame.Drop+=OnDrop;
        frame.MouseLeftButtonDown+=BackgroundDown;frame.MouseMove+=BackgroundMove;frame.MouseLeftButtonUp+=BackgroundUp;frame.LostMouseCapture+=(_,_)=>backgroundPressed=false;
        frame.PreviewMouseWheel+=(_,e)=>{if(!expanded)e.Handled=true;};
        frame.ContextMenu=FolderMenu();Deactivated+=(_,_)=>{if(folder.AutoCollapse&&expanded&&!IsMouseOver)Toggle(false);};
        KeyDown+=(_,e)=>{if(e.Key==Key.Escape&&expanded){Toggle(false);e.Handled=true;}};
        SourceInitialized+=(_,_)=>{if(PresentationSource.FromVisual(this) is HwndSource source)source.AddHook(NoActivate);};
        outside.Tick+=(_,_)=>{if(!expanded||!folder.AutoCollapse){outside.Stop();return;}if(backgroundPressed)return;if((GetAsyncKeyState(1)<0||GetAsyncKeyState(2)<0)&&GetCursorPos(out var raw)){
            var at=PointFromScreen(new Point(raw.X,raw.Y));if(at.X<0||at.Y<0||at.X>=ActualWidth||at.Y>=ActualHeight)Toggle(false);
        }};
        Closed+=(_,_)=>{closing=true;outside.Stop();StopRendering();};
        Left=folder.Left;Top=folder.Top;Refresh();
    }
    public void Refresh()
    {
        if(closing)return;folder.Normalize();Title=folder.Name+" • Lilt";heading.Text=folder.Name;
        bool pearl=folder.Theme=="Pearl";string[] colors=folder.Theme switch{
            "Pearl"=>new[]{"#F2F5FA","#D5E1E8","#B4C2CC"},
            "Ocean"=>new[]{"#2B5869","#143B4C","#102B39"},
            _=>new[]{"#283A4C","#131E2B","#0B111B"}};
        Color Alpha(string s,double a){var c=(Color)ColorConverter.ConvertFromString(s);c.A=(byte)(255*Math.Clamp(a,0,1));return c;}
        var fill=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(.78,1)};
        fill.GradientStops.Add(new GradientStop(Alpha(colors[0],folder.Opacity*.92),0));
        fill.GradientStops.Add(new GradientStop(Alpha(colors[1],folder.Opacity),.45));
        fill.GradientStops.Add(new GradientStop(Alpha(colors[2],folder.Opacity),1));glass.Background=fill;
        glass.BorderBrush=new LinearGradientBrush((Color)ColorConverter.ConvertFromString(pearl?"#DFFFFFFF":"#9DE0EEF5"),(Color)ColorConverter.ConvertFromString("#225A7E8A"),new Point(0,0),new Point(1,1));
        heading.Foreground=Ui.B(pearl?"#102534":"#F3F7FC");hint.Foreground=Ui.B(pearl?"#344E60":"#B5C9D5");
        StopRendering();
        var wa=SystemParameters.WorkArea;
        compact=FolderMotionGeometry.Size(folder.Columns,folder.Rows,folder.IconSize,folder.Items.Count,false,wa.Width,wa.Height);
        full=FolderMotionGeometry.Size(folder.Columns,folder.Rows,folder.IconSize,folder.Items.Count,true,wa.Width,Math.Max(compact.H+32,wa.Bottom-folder.Top));
        // Layout is constant in both states: the first nine tiles do not move.
        panelW=full.W;panelH=full.H;glass.Width=panelW-18;glass.Height=panelH-18;
        layout.Width=panelW-44;layout.Height=panelH-44;
        RenderItems();UpdateHint();
        var target=expanded?full:compact;
        width=new Animated(target.W);height=new Animated(target.H);ResizeHost(target);Paint(target.W,target.H);
    }
    double DisplayIconSize=>folder.IconSize;
    void UpdateHint()=>hint.Text=expanded?$"{folder.Items.Count} items  ·  click background to collapse":folder.Items.Count>folder.VisibleCount?$"{folder.Items.Count} apps & files  ·  click to expand":$"{folder.Items.Count} items";
    void RenderItems()
    {
        selected=null;icons.Children.Clear();icons.Columns=folder.Columns;
        scroll.VerticalScrollBarVisibility=ScrollBarVisibility.Hidden;
        for(int i=0;i<folder.Items.Count;i++)icons.Children.Add(Tile(folder.Items[i],i));
        if(folder.Items.Count==0){var b=Ui.Text("Right-click to add apps",12,folder.Theme=="Pearl"?"#344E60":"#B5C9D5");b.Margin=new Thickness(5);icons.Children.Add(b);}
        UpdateTileAccess(false);
        if(!expanded)scroll.ScrollToTop();
    }
    void UpdateTileAccess(bool animate)
    {
        for(int i=0;i<icons.Children.Count;i++)if(icons.Children[i] is Border tile){
            bool extra=i>=folder.VisibleCount;bool visible=expanded||!extra;
            tile.Focusable=visible;tile.IsHitTestVisible=visible;
            if(!extra)continue;
            if(animate&&folder.AnimationsEnabled&&SystemParameters.ClientAreaAnimation){
                double previous=tile.Opacity,target=visible?1:0;
                tile.BeginAnimation(OpacityProperty,null);tile.Opacity=target;
                tile.BeginAnimation(OpacityProperty,new DoubleAnimation(previous,target,TimeSpan.FromMilliseconds((visible?Motion.ContentInMs:Motion.ContentOutMs)/folder.SpeedFactor)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
            }else{tile.BeginAnimation(OpacityProperty,null);tile.Opacity=visible?1:0;}
        }
    }
    // Called only at transition boundaries; the OS window stays stable mid-flight.
    void ResizeHost((double W,double H) size){Width=size.W;Height=size.H;}
    void Paint(double w,double h)
    {
        glassScale.ScaleX=Math.Max(.01,(w-18)/(panelW-18));glassScale.ScaleY=Math.Max(.01,(h-18)/(panelH-18));
        contentClip.Rect=new Rect(0,0,Math.Max(0,w-44),Math.Max(0,h-44));
    }
    Border Tile(Entry entry,int index)
    {
        var pearl=folder.Theme=="Pearl";
        var tile=new Border{CornerRadius=new CornerRadius(13),Background=Brushes.Transparent,Margin=new Thickness(2),Padding=new Thickness(2),Height=DisplayIconSize+22,Focusable=true,Cursor=Cursors.Hand,ToolTip=entry.Name,
            RenderTransformOrigin=new Point(.5,.5),RenderTransform=new ScaleTransform(1,1)};
        AutomationProperties.SetName(tile,entry.Name);
        var stack=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Stretch};
        bool circle=folder.IconStyle=="Circle";
        var image=circle?WindowsShell.GetCircleArt(entry):WindowsShell.GetIcon(entry);
        double glyphSize=circle?Math.Max(1,DisplayIconSize-1.6):DisplayIconSize;
        FrameworkElement glyph=image!=null
            ?new Image{Source=image,Height=glyphSize,Width=glyphSize,Stretch=circle?Stretch.UniformToFill:Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false}
            :new TextBlock{Text=entry.Name.Length>0?entry.Name[..1].ToUpperInvariant():"?",FontSize=glyphSize*.47,Foreground=pearl?Ui.B("#16313D"):Brushes.White,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        if(circle){
            // The visible artwork is alpha-trimmed, cover-fit without distortion,
            // and clipped flush to the circular rim. Original keeps the source
            // artwork unmasked for icons whose corners matter.
            if (glyph is Image) {
                double radius=glyphSize/2;
                var clip=new RectangleGeometry(new Rect(0,0,glyphSize,glyphSize),radius,radius);
                clip.Freeze();glyph.Clip=clip;RenderOptions.SetBitmapScalingMode(glyph,BitmapScalingMode.HighQuality);
            }
            var disk=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,1)};
            disk.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(pearl?"#EFFFFFFF":"#75B9D5E4"),0));
            disk.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(pearl?"#ACD7E5EB":"#316E8F9F"),.52));
            disk.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(pearl?"#9FAFC7D2":"#19546C83"),1));
            var glassIcon=new Border{Width=DisplayIconSize,Height=DisplayIconSize,CornerRadius=new CornerRadius(DisplayIconSize/2),BorderThickness=new Thickness(.8),BorderBrush=new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#D8FFFFFF"),(Color)ColorConverter.ConvertFromString("#256B8FA4"),new Point(0,0),new Point(1,1)),Background=disk,HorizontalAlignment=HorizontalAlignment.Center,Child=glyph,IsHitTestVisible=false};
            stack.Children.Add(glassIcon);
        }else stack.Children.Add(glyph);
        var label=Ui.Text(entry.Name,10,pearl?"#0C2737":"#F3F7FC");label.TextAlignment=TextAlignment.Center;label.TextTrimming=TextTrimming.CharacterEllipsis;label.TextWrapping=TextWrapping.NoWrap;label.Margin=new Thickness(0,3,0,0);stack.Children.Add(label);tile.Child=stack;
        var normal=Brushes.Transparent;var hover=Ui.B(pearl?"#27758DA0":"#2478B5CB");var picked=Ui.B(pearl?"#4C49788A":"#456CC9E0");
        var transform=(ScaleTransform)tile.RenderTransform;
        void Scale(double v,Spring s){Ui.Animate(transform,ScaleTransform.ScaleXProperty,v,folder.AdjustSpring(s),folder.AnimationsEnabled);Ui.Animate(transform,ScaleTransform.ScaleYProperty,v,folder.AdjustSpring(s),folder.AnimationsEnabled);}
        tile.MouseEnter+=(_,_)=>{if(!folder.HoverEffect)return;if(selected!=tile)tile.Background=hover;Scale(1.06,Motion.Follow);};
        tile.MouseLeave+=(_,_)=>{if(selected!=tile)tile.Background=normal;Scale(1,Motion.Follow);};
        Point start=new();bool pressed=false,drag=false;
        tile.MouseLeftButtonDown+=(_,e)=>{
            e.Handled=true; // never route app clicks to the folder's expansion action
            if(selected!=null&&selected!=tile)selected.Background=Brushes.Transparent;selected=tile;tile.Background=picked;tile.Focus();
            if(e.ClickCount==2){pressed=false;tile.ReleaseMouseCapture();Launch(entry,tile);return;}
            start=e.GetPosition(tile);pressed=true;drag=false;tile.CaptureMouse();Scale(.91,Motion.Feedback);
        };
        tile.MouseMove+=(_,e)=>{
            if(!pressed||drag||e.LeftButton!=MouseButtonState.Pressed)return;
            var now=e.GetPosition(tile);
            if(Math.Abs(now.X-start.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(now.Y-start.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            pressed=false;drag=true;tile.ReleaseMouseCapture();Scale(1,Motion.Follow);
            var d=new DataObject();d.SetData(DragFormat,folder.Id.ToString()+"\n"+entry.Key);DragDrop.DoDragDrop(tile,d,DragDropEffects.Move);e.Handled=true;
        };
        tile.MouseLeftButtonUp+=(_,e)=>{e.Handled=true;pressed=false;tile.ReleaseMouseCapture();if(!drag)Scale(tile.IsMouseOver&&folder.HoverEffect?1.06:1,Motion.Follow);};
        tile.LostMouseCapture+=(_,_)=>pressed=false;
        tile.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){Launch(entry,tile);e.Handled=true;}};
        tile.AllowDrop=true;tile.DragOver+=OnDragOver;tile.Drop+=(_,e)=>{if(HandleDrop(e,index))e.Handled=true;};
        tile.MouseRightButtonUp+=(_,e)=>{
            e.Handled=true;
            if(selected!=null&&selected!=tile)selected.Background=Brushes.Transparent;
            selected=tile;tile.Background=picked;
            try{ShellShortcutMenu.Show(entry,()=>{folder.Items.Remove(entry);Refresh();controller.Save();});}catch(Exception ex){MessageBox.Show(this,"Could not open the Windows shortcut menu. "+ex.Message,"Lilt",MessageBoxButton.OK,MessageBoxImage.Warning);}
        };
        tile.ContextMenuOpening+=(_,e)=>e.Handled=true;
        return tile;
    }
    void Launch(Entry entry,Border tile)
    {
        try{
            WindowsShell.Launch(entry);
            var transform=(ScaleTransform)tile.RenderTransform;transform.BeginAnimation(ScaleTransform.ScaleXProperty,null);transform.BeginAnimation(ScaleTransform.ScaleYProperty,null);transform.ScaleX=.90;transform.ScaleY=.90;Ui.Animate(transform,ScaleTransform.ScaleXProperty,1.0,folder.AdjustSpring(Motion.Bounce),folder.AnimationsEnabled);Ui.Animate(transform,ScaleTransform.ScaleYProperty,1.0,folder.AdjustSpring(Motion.Bounce),folder.AnimationsEnabled);
            if(expanded)Toggle(false);WindowsShell.Lower(this);
        }catch(Exception ex){MessageBox.Show(this,"Couldn't open "+entry.Name+". "+ex.Message,"Lilt",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
    void BackgroundDown(object sender,MouseButtonEventArgs e)
    {
        if(e.Handled||e.ChangedButton!=MouseButton.Left)return;
        backgroundPressed=true;backgroundMoved=false;pressScreen=PointToScreen(e.GetPosition(this));pressOrigin=new Point(Left,Top);frame.CaptureMouse();e.Handled=true;
    }
    void BackgroundMove(object sender,MouseEventArgs e)
    {
        if(!backgroundPressed||e.LeftButton!=MouseButtonState.Pressed)return;
        var pos=PointToScreen(e.GetPosition(this));var dpi=VisualTreeHelper.GetDpi(this);var dx=(pos.X-pressScreen.X)/dpi.DpiScaleX;var dy=(pos.Y-pressScreen.Y)/dpi.DpiScaleY;
        if(!backgroundMoved&&Math.Abs(dx)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(dy)<SystemParameters.MinimumVerticalDragDistance)return;
        backgroundMoved=true;Left=pressOrigin.X+dx;Top=pressOrigin.Y+dy;
    }
    void BackgroundUp(object sender,MouseButtonEventArgs e)
    {
        if(!backgroundPressed)return;bool moved=backgroundMoved;backgroundPressed=false;frame.ReleaseMouseCapture();e.Handled=true;
        if(moved){ClampPosition();folder.Left=Left;folder.Top=Top;Refresh();controller.Save();}
        else if(e.ClickCount==1)Toggle(!expanded);
    }
    void Toggle(bool open)
    {
        if(expanded==open||closing)return;
        expanded=open;if(open&&folder.AutoCollapse)outside.Start();else outside.Stop();UpdateHint();UpdateTileAccess(true);var target=open?full:compact;double now=Animated.Now;
        width??=new Animated(compact.W);height??=new Animated(compact.H);
        var s=folder.AdjustSpring(open?Motion.Panel:Motion.Retreat);bool reduced=!folder.AnimationsEnabled||!SystemParameters.ClientAreaAnimation;
        width.Go(now,target.W,s,reduced);height.Go(now,target.H,s,reduced);
        if(!open)scroll.ScrollToTop();
        if(reduced){StopRendering();ResizeHost(target);Paint(target.W,target.H);return;}
        if(!rendering){
            var wa=SystemParameters.WorkArea;
            // Enough room for the slight spring overshoot, without moving the panel on each frame.
            ResizeHost((Math.Min(wa.Width,full.W+4),Math.Min(wa.Height,full.H+Math.Max(4,(full.H-compact.H)*.04))));
            rendering=true;CompositionTarget.Rendering+=OnFrame;
        }
        WindowsShell.Lower(this);
    }
    void OnFrame(object? sender,EventArgs e)
    {
        if(closing||width==null||height==null){StopRendering();return;}
        double now=Animated.Now;Paint(width.At(now).X,height.At(now).X);
        if(width.Settled(now)&&height.Settled(now)){Paint(width.Target,height.Target);ResizeHost((width.Target,height.Target));StopRendering();}
    }
    // Native diagnostic uses the same WPF renderer, clip and actual icon assets.
    // No desktop capture, mouse injection, or user layout is involved.
    internal System.Windows.Media.Imaging.RenderTargetBitmap RenderDiagnostic(bool open,double scale=1)
    {
        expanded=open;Refresh();var target=open?full:compact;
        var size=new Size(target.W,target.H);frame.Measure(size);frame.Arrange(new Rect(new Point(),size));frame.UpdateLayout();Paint(target.W,target.H);
        var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(size.Width*scale),(int)Math.Ceiling(size.Height*scale),96*scale,96*scale,PixelFormats.Pbgra32);
        bitmap.Render(frame);return bitmap;
    }
    void StopRendering(){if(rendering){CompositionTarget.Rendering-=OnFrame;rendering=false;}}
    void ClampPosition()
    {
        var r=SystemParameters.WorkArea;Left=Math.Clamp(double.IsFinite(Left)?Left:folder.Left,r.Left,Math.Max(r.Left,r.Right-compact.W));Top=Math.Clamp(double.IsFinite(Top)?Top:folder.Top,r.Top,Math.Max(r.Top,r.Bottom-compact.H));
    }
    void OnDragOver(object sender,DragEventArgs e){e.Effects=e.Data.GetDataPresent(DragFormat)?DragDropEffects.Move:e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;}
    void OnDrop(object sender,DragEventArgs e){if(HandleDrop(e,folder.Items.Count))e.Handled=true;}
    bool HandleDrop(DragEventArgs e,int index)
    {
        if(e.Data.GetDataPresent(DragFormat)&&e.Data.GetData(DragFormat) is string key){
            var p=key.Split('\n',2);if(p.Length==2&&Guid.TryParse(p[0],out var id)){controller.Transfer(id,p[1],folder,index);e.Effects=DragDropEffects.Move;return true;}
        }
        if(e.Data.GetDataPresent(DataFormats.FileDrop)&&e.Data.GetData(DataFormats.FileDrop) is string[] paths){
            foreach(var p in paths)if(File.Exists(p)||Directory.Exists(p))folder.Add(Directory.Exists(p)?new Entry(Path.GetFileName(p.TrimEnd('\\','/')),p):Entry.FromPath(p));
            Refresh();controller.Save();e.Effects=DragDropEffects.Copy;return true;
        }
        return false;
    }
    ContextMenu FolderMenu(){var m=new ContextMenu();AddMenu(m,"Edit folder & add items",()=>controller.Edit(folder));AddMenu(m,"Create another folder",()=>controller.Edit(null));AddMenu(m,"Manage folders",controller.ShowManager);AddMenu(m,"Remove this folder",()=>controller.Delete(folder));AddMenu(m,"Hide folder",()=>Hide());return m;}
    static void AddMenu(ContextMenu menu,string name,Action action){var mi=new MenuItem{Header=name};mi.Click+=(_,_)=>action();menu.Items.Add(mi);}
}
