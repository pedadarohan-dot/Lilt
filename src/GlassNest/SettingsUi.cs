using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Interop;
namespace GlassNest;

// Original WPF controls inspired by Smooth's compact sidebar/row hierarchy.
// No Smooth GPL shell code is incorporated; the native compositor is separate.
internal static class SettingsUi
{
    internal const string Canvas="#172536", Sidebar="#320C1825", Surface="#20FFFFFF", Lift="#40536A82",
        Line="#3AFFFFFF", Text="#F4F7FA", Muted="#D0DCE5", Dim="#BCCBD6", Accent="#B6E0F3", Ink="#14212C";
    static readonly Dictionary<string,Brush> brushes=new();
    public static Brush B(string s){if(brushes.TryGetValue(s,out var b))return b;var c=new SolidColorBrush((Color)ColorConverter.ConvertFromString(s));c.Freeze();brushes[s]=c;return c;}
    public static TextBlock T(string text,double size=13,string color=Text,bool semibold=false)=>new(){Text=text,Foreground=B(color),FontSize=size,FontWeight=semibold?FontWeights.SemiBold:FontWeights.Normal,TextWrapping=TextWrapping.Wrap,LineHeight=size*1.45};
    // The settings retain native WPF controls and use DWM's transient acrylic
    // backdrop (Windows 11). A translucent graphite tint and luminous rim match
    // the native folder palette without a second GPU renderer or screen capture.
    static Brush GlassFill(bool live)=>new LinearGradientBrush(
        (Color)ColorConverter.ConvertFromString(live?"#5853647A":"#FF35465B"),
        (Color)ColorConverter.ConvertFromString(live?"#80142335":"#FF142335"),new Point(0,0),new Point(.78,1));
    static Brush Rim()=>new LinearGradientBrush(
        (Color)ColorConverter.ConvertFromString("#DDFFFFFF"),
        (Color)ColorConverter.ConvertFromString("#4DFFFFFF"),new Point(0,0),new Point(1,1));
    public static void Window(Window w,string title,double width=860,double height=620)
    {
        w.Title=title;try{w.Icon=System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Lilt;component/Assets/Lilt.ico"));}catch{}w.Width=width;w.Height=height;w.MinWidth=690;w.MinHeight=500;
        w.Background=Brushes.Transparent;w.Foreground=B(Text);w.FontFamily=new FontFamily("Segoe UI Variable Text");w.FontSize=13;
        w.UseLayoutRounding=true;w.SnapsToDevicePixels=true;
        WindowChrome.SetWindowChrome(w,new WindowChrome{CaptionHeight=44,ResizeBorderThickness=new Thickness(7),
            GlassFrameThickness=new Thickness(-1),CornerRadius=new CornerRadius(24),UseAeroCaptionButtons=false});
        w.Resources.MergedDictionaries.Add(ControlResources());
        w.SourceInitialized+=(_,_)=>{
            bool live=false;
            try{
                var handle=new WindowInteropHelper(w).Handle;
                int dark=1;_ = DwmSetWindowAttribute(handle,20,ref dark,4);
                int rounded=2;_ = DwmSetWindowAttribute(handle,33,ref rounded,4);
                if(!SystemParameters.HighContrast&&OperatingSystem.IsWindowsVersionAtLeast(10,0,22621)){
                    int backdrop=3; // DWMSBT_TRANSIENTWINDOW (desktop acrylic)
                    live=DwmSetWindowAttribute(handle,38,ref backdrop,4)==0;
                    if(live && HwndSource.FromHwnd(handle)?.CompositionTarget is HwndTarget target)
                        target.BackgroundColor=Colors.Transparent;
                }
            }catch(System.DllNotFoundException){}catch(System.EntryPointNotFoundException){}
            if(w.Content is Border pane){pane.Background=GlassFill(live);if(SystemParameters.HighContrast){pane.Background=B("#101820");pane.BorderBrush=B("#FFFFFFFF");}}
            if(!live)w.Background=B(Canvas);
        };
    }
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    static Button CaptionButton(Window owner,string glyph,string label,Action action)
    {
        var b=Button(label,action);b.Content=StrokeIcon(glyph,12);b.Width=38;b.Height=29;b.MinHeight=29;b.Margin=new Thickness(3,0,0,0);
        b.Padding=new Thickness(0);
        b.Background=Brushes.Transparent;b.BorderBrush=Brushes.Transparent;
        AutomationProperties.SetName(b,label);b.ToolTip=label;WindowChrome.SetIsHitTestVisibleInChrome(b,true);return b;
    }
    public static Border Card(UIElement child,Thickness? pad=null,string color=Surface)=>new(){Background=B(color),BorderBrush=B("#36FFFFFF"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(16),Padding=pad??new Thickness(15,9,15,9),Child=child,Margin=new Thickness(0,0,0,7)};
    public static void Section(Panel host,string title,string? subtitle=null)
    {
        var t=T(title,13,Muted,true);t.Margin=new Thickness(2,13,2,6);host.Children.Add(t);
        if(!string.IsNullOrWhiteSpace(subtitle)){var d=T(subtitle,12,Dim);d.Margin=new Thickness(2,0,2,8);host.Children.Add(d);}
    }
    public static FrameworkElement Row(string title,string? subtitle,UIElement control)
    {
        var g=new Grid();g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});g.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var labels=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,15,0)};labels.Children.Add(T(title,13,Text,true));
        if(!string.IsNullOrWhiteSpace(subtitle)){var d=T(subtitle,12,Muted);d.Margin=new Thickness(0,3,0,0);labels.Children.Add(d);}
        Grid.SetColumn(labels,0);g.Children.Add(labels);Grid.SetColumn(control,1);g.Children.Add(control);return Card(g);
    }
    static ControlTemplate RoundTemplate(Type type,bool check)
    {
        var template=new ControlTemplate(type);
        var border=new FrameworkElementFactory(typeof(Border),"Chrome");border.SetValue(Border.CornerRadiusProperty,new CornerRadius(12));
        border.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Background"){RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent});
        border.SetBinding(Border.BorderBrushProperty,new System.Windows.Data.Binding("BorderBrush"){RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent});
        border.SetBinding(Border.BorderThicknessProperty,new System.Windows.Data.Binding("BorderThickness"){RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent});
        var cp=new FrameworkElementFactory(typeof(ContentPresenter));cp.SetBinding(ContentPresenter.ContentProperty,new System.Windows.Data.Binding("Content"){RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent});
        cp.SetBinding(FrameworkElement.MarginProperty,new System.Windows.Data.Binding("Padding"){RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent});
        cp.SetBinding(FrameworkElement.HorizontalAlignmentProperty,new System.Windows.Data.Binding("HorizontalContentAlignment"){RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent});
        cp.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);border.AppendChild(cp);template.VisualTree=border;
        var hover=new Trigger{Property=UIElement.IsMouseOverProperty,Value=true};hover.Setters.Add(new Setter(Border.BorderBrushProperty,B("#9FD8E8F4"),"Chrome"));template.Triggers.Add(hover);
        var pressed=new Trigger{Property=System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty,Value=true};pressed.Setters.Add(new Setter(Border.OpacityProperty,.75,"Chrome"));template.Triggers.Add(pressed);
        var focus=new Trigger{Property=UIElement.IsKeyboardFocusedProperty,Value=true};focus.Setters.Add(new Setter(Border.BorderBrushProperty,B(Accent),"Chrome"));template.Triggers.Add(focus);
        if(check){var selected=new Trigger{Property=System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,Value=true};selected.Setters.Add(new Setter(Border.BackgroundProperty,B("#605B8194"),"Chrome"));selected.Setters.Add(new Setter(Border.BorderBrushProperty,B(Accent),"Chrome"));template.Triggers.Add(selected);}
        var disabled=new Trigger{Property=UIElement.IsEnabledProperty,Value=false};disabled.Setters.Add(new Setter(Border.OpacityProperty,.45,"Chrome"));template.Triggers.Add(disabled);
        return template;
    }
    static readonly ControlTemplate button=RoundTemplate(typeof(Button),false),radio=RoundTemplate(typeof(RadioButton),true);
    public static Button Button(string title,Action action,bool primary=false,bool danger=false)
    {
        var b=new Button{Content=title,Template=button,MinHeight=34,Padding=new Thickness(12,7,12,7),Margin=new Thickness(0,0,8,0),
            HorizontalContentAlignment=HorizontalAlignment.Center,Foreground=B(primary?Ink:danger?"#E6A8A5":Text),Background=B(primary?Accent:Lift),BorderBrush=B(primary?Accent:Line),BorderThickness=new Thickness(1),Cursor=Cursors.Hand,FontWeight=primary?FontWeights.SemiBold:FontWeights.Normal};
        b.Click+=(_,_)=>action();return b;
    }
    static System.Windows.Shapes.Path StrokeIcon(string data,double size=16)=>new(){
        Data=Geometry.Parse(data),Stroke=B(Muted),StrokeThickness=1.4,StrokeLineJoin=PenLineJoin.Round,
        StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,Stretch=Stretch.Uniform,
        Width=size,Height=size,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
    public static Button Nav(string glyph,string label,Action action)
    {
        var content=new StackPanel{Orientation=Orientation.Horizontal};
        string drawing=label switch{
            "Folders"=>"M1,4 L7,4 L9,6 L15,6 L15,14 L1,14 Z M1,6 L1,2 L6,2 L8,4",
            "Apps & files"=>"M1,1 H6 V6 H1 Z M10,1 H15 V6 H10 Z M1,10 H6 V15 H1 Z M10,10 H15 V15 H10 Z",
            "Appearance"=>"M8,1 C12,1 15,4 15,8 C15,12 12,15 8,15 C4,15 1,12 1,8 C1,4 4,1 8,1 Z M8,1 V15 M8,8 H15",
            "Motion"=>"M1,12 C4,12 4,4 8,4 C12,4 12,12 15,12 M12,9 L15,12 L12,15",
            "About"=>"M8,1 A7,7 0 1 1 7.99,1 M8,7 V12 M8,4 V4.2",
            _=>"M1,3 H15 M1,8 H15 M1,13 H15 M5,1 V5 M11,6 V10 M7,11 V15"};
        var icon=new Border{Width=26,Child=StrokeIcon(drawing),Margin=new Thickness(0,0,3,0)};
        content.Children.Add(icon);content.Children.Add(T(label,13,Text,true));var b=Button(label,action);b.Content=content;b.HorizontalContentAlignment=HorizontalAlignment.Left;b.Padding=new Thickness(12,9,8,9);b.Margin=new Thickness(0,0,0,4);
        b.Background=Brushes.Transparent;b.BorderBrush=Brushes.Transparent;AutomationProperties.SetName(b,label);return b;
    }
    public static void Select(Button b,bool selected){b.Background=selected?B("#587A9AAD"):Brushes.Transparent;b.BorderBrush=selected?B("#66C4E3F2"):Brushes.Transparent;}
    static ResourceDictionary ControlResources()
    {
        const string xaml="""
        <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
          xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <Style x:Key="TrackRepeat" TargetType="{x:Type RepeatButton}">
            <Setter Property="Focusable" Value="False"/>
            <Setter Property="Template"><Setter.Value>
              <ControlTemplate TargetType="{x:Type RepeatButton}"><Border Background="Transparent"/></ControlTemplate>
            </Setter.Value></Setter>
          </Style>
          <Style TargetType="{x:Type ScrollBar}">
            <Setter Property="Width" Value="10"/><Setter Property="Background" Value="Transparent"/>
            <Setter Property="Template"><Setter.Value>
              <ControlTemplate TargetType="{x:Type ScrollBar}">
                <Grid Background="Transparent" Margin="2,0">
                  <Track x:Name="PART_Track" Orientation="{TemplateBinding Orientation}" IsDirectionReversed="True">
                    <Track.DecreaseRepeatButton><RepeatButton Style="{StaticResource TrackRepeat}" Command="{x:Static ScrollBar.PageUpCommand}"/></Track.DecreaseRepeatButton>
                    <Track.Thumb><Thumb MinHeight="28">
                      <Thumb.Template><ControlTemplate TargetType="{x:Type Thumb}">
                        <Border x:Name="Pill" CornerRadius="4" Background="#515A63"/>
                        <ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Pill" Property="Background" Value="#8394A2"/></Trigger></ControlTemplate.Triggers>
                      </ControlTemplate></Thumb.Template>
                    </Thumb></Track.Thumb>
                    <Track.IncreaseRepeatButton><RepeatButton Style="{StaticResource TrackRepeat}" Command="{x:Static ScrollBar.PageDownCommand}"/></Track.IncreaseRepeatButton>
                  </Track>
                </Grid>
              </ControlTemplate>
            </Setter.Value></Setter>
          </Style>
          <Style TargetType="{x:Type TextBox}">
            <Setter Property="Template"><Setter.Value>
              <ControlTemplate TargetType="{x:Type TextBox}">
                <Border x:Name="Field" CornerRadius="9" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}">
                  <ScrollViewer x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}"/>
                </Border>
                <ControlTemplate.Triggers><Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Field" Property="BorderBrush" Value="#9DCEE9"/></Trigger></ControlTemplate.Triggers>
              </ControlTemplate>
            </Setter.Value></Setter>
          </Style>
          <Style TargetType="{x:Type Slider}">
            <Setter Property="Template"><Setter.Value>
              <ControlTemplate TargetType="{x:Type Slider}">
                <Grid MinHeight="24">
                  <Border Height="4" VerticalAlignment="Center" CornerRadius="2" Background="#4A535C"/>
                  <Track x:Name="PART_Track">
                    <Track.DecreaseRepeatButton><RepeatButton Command="{x:Static Slider.DecreaseLarge}" Style="{StaticResource TrackRepeat}"/></Track.DecreaseRepeatButton>
                    <Track.Thumb><Thumb Width="17" Height="17">
                      <Thumb.Template><ControlTemplate TargetType="{x:Type Thumb}"><Border CornerRadius="9" Background="#9DCEE9" BorderBrush="#CAEBFA" BorderThickness="1"/></ControlTemplate></Thumb.Template>
                    </Thumb></Track.Thumb>
                    <Track.IncreaseRepeatButton><RepeatButton Command="{x:Static Slider.IncreaseLarge}" Style="{StaticResource TrackRepeat}"/></Track.IncreaseRepeatButton>
                  </Track>
                </Grid>
              </ControlTemplate>
            </Setter.Value></Setter>
          </Style>
        </ResourceDictionary>
        """;
        return (ResourceDictionary)System.Windows.Markup.XamlReader.Parse(xaml);
    }
    public static void Input(TextBox b){b.Background=B("#42101D2B");b.Foreground=B(Text);b.BorderBrush=B("#4BFFFFFF");b.Padding=new Thickness(10,8,10,8);b.CaretBrush=B(Text);b.FontSize=13;b.MinHeight=34;}
    public static ScrollViewer Scroll(UIElement content)
    {
        var sv=new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Padding=new Thickness(0,0,5,0)};CalmScroll.Attach(sv);return sv;
    }
    public static StackPanel SidebarPanel(string app,string subtitle)
    {
        var nav=new StackPanel{Margin=new Thickness(17,20,16,10)};
        var brand=new System.Windows.Shapes.Path{Data=Geometry.Parse("M1,3 H11 M3,8 H13 M5,13 H15"),Stroke=B("#D6F0FF"),StrokeThickness=2.8,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,Stretch=Stretch.Uniform,Width=19,Height=19,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        var mark=new Border{Width=36,Height=36,HorizontalAlignment=HorizontalAlignment.Left,CornerRadius=new CornerRadius(18),Background=B("#5D6C9AB3"),BorderBrush=Rim(),BorderThickness=new Thickness(1),Child=brand};
        nav.Children.Add(mark);var label=T(app,18,Text,true);label.Margin=new Thickness(0,9,0,1);nav.Children.Add(label);var sub=T(subtitle,12,Muted);sub.Margin=new Thickness(0,0,0,19);nav.Children.Add(sub);return nav;
    }
    public static Border Shell(Window owner,UIElement nav,UIElement right)
    {
        var grid=new Grid{Background=Brushes.Transparent};grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(205)});grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        var side=new Border{Background=B(Sidebar),BorderBrush=B("#25FFFFFF"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(20),Margin=new Thickness(10,0,0,10),Child=nav};
        Grid.SetColumn(side,0);grid.Children.Add(side);Grid.SetColumn(right,1);grid.Children.Add(right);
        var content=new DockPanel();
        var titlebar=new DockPanel{Height=44,LastChildFill=true,Margin=new Thickness(17,0,14,0)};
        var tools=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        tools.Children.Add(CaptionButton(owner,"M1,7 H11","Minimize",()=>SystemCommands.MinimizeWindow(owner)));
        var size=CaptionButton(owner,"M1,1 H11 V11 H1 Z","Maximize",()=>{if(owner.WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(owner);else SystemCommands.MaximizeWindow(owner);});
        tools.Children.Add(size);
        owner.StateChanged+=(_,_)=>{bool max=owner.WindowState==WindowState.Maximized;size.Content=StrokeIcon(max?"M1,3 H9 V11 H1 Z M4,3 V1 H11 V8 H9":"M1,1 H11 V11 H1 Z",12);AutomationProperties.SetName(size,max?"Restore":"Maximize");size.ToolTip=max?"Restore":"Maximize";};
        tools.Children.Add(CaptionButton(owner,"M1,1 L11,11 M11,1 L1,11","Close",()=>SystemCommands.CloseWindow(owner)));
        DockPanel.SetDock(tools,Dock.Right);titlebar.Children.Add(tools);
        var name=T(owner.Title,12,Muted,true);name.VerticalAlignment=VerticalAlignment.Center;titlebar.Children.Add(name);
        DockPanel.SetDock(titlebar,Dock.Top);content.Children.Add(titlebar);content.Children.Add(grid);
        var pane=new Border{CornerRadius=new CornerRadius(24),Background=GlassFill(false),BorderBrush=Rim(),BorderThickness=new Thickness(1),Child=content};
        owner.StateChanged+=(_,_)=>pane.CornerRadius=owner.WindowState==WindowState.Maximized?new CornerRadius(0):new CornerRadius(24);
        return pane;
    }
    public sealed class Choice
    {
        readonly List<RadioButton> values=new();
        public string Value=>values.Find(x=>x.IsChecked==true)?.Tag?.ToString()??"";
        public event Action? Changed;
        public WrapPanel Control{get;}=new(){VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Right,MaxWidth=325};
        public Choice(string[] items,string selected)
        {
            string group=Guid.NewGuid().ToString("N");foreach(string item in items){
                var b=new RadioButton{Content=item,Tag=item,GroupName=group,Template=radio,Padding=new Thickness(9,6,9,6),Margin=new Thickness(3,3,0,3),MinHeight=30,HorizontalContentAlignment=HorizontalAlignment.Center,Foreground=B(Text),Background=B(Lift),BorderThickness=new Thickness(1),BorderBrush=B(Line),Cursor=Cursors.Hand,IsChecked=item==selected};
                b.Checked+=(_,_)=>Changed?.Invoke();values.Add(b);Control.Children.Add(b);
            }
            if(values.Find(x=>x.IsChecked==true)==null&&values.Count>0)values[0].IsChecked=true;
        }
        internal void SelectValue(string value){var b=values.Find(x=>x.Tag?.ToString()==value)??throw new ArgumentException(value);b.IsChecked=true;}
    }
}
