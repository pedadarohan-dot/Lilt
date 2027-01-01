using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using GlassNest.Core;
using Microsoft.Win32;
namespace GlassNest;

internal sealed class FolderEditor : Window
{
    readonly TextBox name=new(){MinWidth=180},search=new(){Margin=new Thickness(0,5,0,8)};
    readonly ListBox available=new(){SelectionMode=SelectionMode.Extended},chosen=new(){SelectionMode=SelectionMode.Extended};
    readonly TextBlock status=SettingsUi.T("Reading installed apps…",12,SettingsUi.Muted),count=SettingsUi.T("",12,SettingsUi.Muted);
    readonly TextBlock heading=SettingsUi.T("",23,SettingsUi.Text,true),subtitle=SettingsUi.T("",13,SettingsUi.Muted),generalCount=SettingsUi.T("",13,SettingsUi.Muted),opacityValue=SettingsUi.T("",12,SettingsUi.Muted);
    readonly ContentControl content=new();
    readonly Dictionary<string,UIElement> views=new();
    readonly Dictionary<string,Button> navigation=new();
    readonly Folder draft;
    readonly SettingsUi.Choice cols,rows,icon,theme,shape,motionStyle,motionSpeed,scrollPace,hover,collapse;
    readonly Slider opacity;
    List<Entry> catalog=new();
    bool catalogStarted,closed,diagnostic;
    public Folder? Result{get;private set;}
    public FolderEditor(Folder? original,string initialPage="General",bool diagnostic=false)
    {
        this.diagnostic=diagnostic;
        draft=new Folder{Id=original?.Id??Guid.NewGuid(),Name=original?.Name??"My apps",Items=original?.Items.ToList()??new(),
            Left=original?.Left??40,Top=original?.Top??60,Columns=original?.Columns??3,Rows=original?.Rows??3,IconSize=original?.IconSize??40,Opacity=original?.Opacity??.85,Theme=original?.Theme??"Graphite",IconStyle=original?.IconStyle??"Circle",
            MotionStyle=original?.MotionStyle??"Springy",MotionSpeed=original?.MotionSpeed??"Normal",ScrollPace=original?.ScrollPace??"Normal",HoverEffect=original?.HoverEffect??true,AutoCollapse=original?.AutoCollapse??true};
        draft.Normalize();SettingsUi.Window(this,original==null?"Create a folder":"Folder settings",940,640);MinWidth=760;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        name.Text=draft.Name;SettingsUi.Input(name);AutomationProperties.SetName(name,"Folder name");
        cols=new(new[]{"2","3","4","5"},draft.Columns.ToString());rows=new(new[]{"1","2","3","4"},draft.Rows.ToString());
        icon=new(new[]{"28","32","40","48","56","64"},draft.IconSize.ToString());theme=new(new[]{"Graphite","Pearl","Ocean"},draft.Theme);
        shape=new(new[]{"Circle","Original"},draft.IconStyle);
        motionStyle=new(new[]{"Springy","Calm"},draft.MotionStyle);motionSpeed=new(new[]{"Relaxed","Normal","Snappy","Off"},draft.MotionSpeed);scrollPace=new(new[]{"Gentle","Normal","Fast"},draft.ScrollPace);
        hover=new(new[]{"On","Off"},draft.HoverEffect?"On":"Off");collapse=new(new[]{"On","Off"},draft.AutoCollapse?"On":"Off");
        foreach(var (c,label) in new[]{(cols,"Columns"),(rows,"Rows"),(icon,"Icon size"),(theme,"Glass theme"),(shape,"Icon shape"),(motionStyle,"Animation style"),(motionSpeed,"Animation speed"),(scrollPace,"Scroll pace"),(hover,"Hover effect"),(collapse,"Auto collapse")}) {
            AutomationProperties.SetName(c.Control,label);
            foreach(var child in c.Control.Children.OfType<RadioButton>())AutomationProperties.SetName(child,label+" "+child.Content);
        }
        opacity=new Slider{Minimum=.35,Maximum=1,Value=draft.Opacity,Width=150,TickFrequency=.05,SmallChange=.05,LargeChange=.1,VerticalAlignment=VerticalAlignment.Center};
        AutomationProperties.SetName(opacity,"Glass strength");opacity.ValueChanged+=(_,_)=>opacityValue.Text=$"{opacity.Value:P0}";opacityValue.Text=$"{opacity.Value:P0}";
        var nav=SettingsUi.SidebarPanel("Lilt",original==null?"New folder":"Folder settings");
        foreach(var (key,glyph) in new[]{("General","\uE713"),("Apps & files","\uE8B7"),("Appearance","\uE790"),("Motion","\uE7F8")}){
            var k=key;var b=SettingsUi.Nav(glyph,key,()=>Open(k));navigation[key]=b;nav.Children.Add(b);
        }
        var right=new DockPanel{Margin=new Thickness(25,22,22,18)};
        var header=new StackPanel{Margin=new Thickness(0,0,0,12)};header.Children.Add(heading);subtitle.Margin=new Thickness(0,6,0,0);header.Children.Add(subtitle);DockPanel.SetDock(header,Dock.Top);right.Children.Add(header);
        var footer=new DockPanel{Margin=new Thickness(0,12,0,0)};count.VerticalAlignment=VerticalAlignment.Center;DockPanel.SetDock(count,Dock.Left);footer.Children.Add(count);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        actions.Children.Add(SettingsUi.Button("Cancel",()=>{DialogResult=false;}));
        actions.Children.Add(SettingsUi.Button(original==null?"Create folder":"Save changes",Save,true));footer.Children.Add(actions);DockPanel.SetDock(footer,Dock.Bottom);right.Children.Add(footer);
        right.Children.Add(content);Content=SettingsUi.Shell(this,nav,right);
        Closed+=(_,_)=>{closed=true;WindowsShell.ClearIconCaches();};
        search.TextChanged+=(_,_)=>Filter();available.MouseDoubleClick+=(_,_)=>AddSelected();
        UpdateCount();Open(navigation.ContainsKey(initialPage)?initialPage:"General");
    }
    void Open(string page)
    {
        foreach(var n in navigation)SettingsUi.Select(n.Value,n.Key==page);
        heading.Text=page;
        subtitle.Text=page switch{
            "General"=>"The folder name and shortcut collection.",
            "Apps & files"=>"Choose installed apps, files, folders and their order.",
            "Appearance"=>"Shape, material and compact desktop layout.",
            _=>"Tune how this folder moves and responds to you."};
        if(!views.TryGetValue(page,out var view)){
            view=page switch{"General"=>SettingsUi.Scroll(BuildGeneral()),"Apps & files"=>BuildApps(),"Appearance"=>SettingsUi.Scroll(BuildAppearance()),_=>SettingsUi.Scroll(BuildMotion())};
            views[page]=view;
        }
        content.Content=null;content.Content=view;
        if(page=="Apps & files"&&!catalogStarted&&!diagnostic)LoadCatalog();
    }
    StackPanel BuildGeneral()
    {
        var stack=new StackPanel();
        SettingsUi.Section(stack,"Identity");
        stack.Children.Add(SettingsUi.Row("Folder name","Shown on the desktop.",name));
        SettingsUi.Section(stack,"Contents");
        var b=SettingsUi.Button("Manage apps",()=>Open("Apps & files"),true);
        var c=new DockPanel();DockPanel.SetDock(b,Dock.Right);c.Children.Add(b);c.Children.Add(generalCount);stack.Children.Add(SettingsUi.Card(c));
        stack.Children.Add(SettingsUi.Card(SettingsUi.T("Adding or removing a reference here does not move or delete the original app or file.",13,SettingsUi.Muted)));
        return stack;
    }
    StackPanel BuildAppearance()
    {
        var stack=new StackPanel();SettingsUi.Section(stack,"Compact layout");
        stack.Children.Add(SettingsUi.Row("Columns","Apps across the folder.",cols.Control));
        stack.Children.Add(SettingsUi.Row("Rows","Apps visible before expanding.",rows.Control));
        stack.Children.Add(SettingsUi.Row("Icon size","Logical pixels, with Windows DPI scaling.",icon.Control));
        SettingsUi.Section(stack,"Glass and icons");
        stack.Children.Add(SettingsUi.Row("Glass theme","Graphite, Pearl or Ocean.",theme.Control));
        var slider=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};slider.Children.Add(opacity);opacityValue.Margin=new Thickness(8,0,0,0);slider.Children.Add(opacityValue);
        stack.Children.Add(SettingsUi.Row("Glass strength","Adjust the tint without losing the glass material.",slider));
        stack.Children.Add(SettingsUi.Row("Icon shape","Fit artwork in a circle, or keep its original shape.",shape.Control));
        stack.Children.Add(SettingsUi.Row("Restore appearance defaults","Change the draft only. Save to apply.",SettingsUi.Button("Reset",ResetAppearance)));
        return stack;
    }
    StackPanel BuildMotion()
    {
        var stack=new StackPanel();SettingsUi.Section(stack,"Motion");
        stack.Children.Add(SettingsUi.Row("Animation style","Springy movement or a critically damped calm feel.",motionStyle.Control));
        stack.Children.Add(SettingsUi.Row("Animation speed","Turn motion off completely, or choose a pace.",motionSpeed.Control));
        stack.Children.Add(SettingsUi.Row("Hover effect","Magnify and brighten the app under the pointer.",hover.Control));
        SettingsUi.Section(stack,"Behavior");
        stack.Children.Add(SettingsUi.Row("Scroll pace","Change the distance moved by each wheel detent.",scrollPace.Control));
        stack.Children.Add(SettingsUi.Row("Collapse on outside click","Automatically close an expanded folder when leaving it.",collapse.Control));
        stack.Children.Add(SettingsUi.Card(SettingsUi.T("Windows' reduced-motion preference takes priority. Your hand pointer and click targets remain available even with motion disabled.",12,SettingsUi.Muted)));
        stack.Children.Add(SettingsUi.Row("Restore motion defaults","Change the draft only. Save to apply.",SettingsUi.Button("Reset",ResetMotion)));
        return stack;
    }
    UIElement BuildApps()
    {
        var split=new Grid();split.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});split.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(12)});split.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        var left=new DockPanel{Margin=new Thickness(0,0,0,0)};var lt=new StackPanel();lt.Children.Add(SettingsUi.T("Installed apps",13,SettingsUi.Text,true));
        SettingsUi.Input(search);AutomationProperties.SetName(search,"Search installed apps");search.ToolTip="Search installed apps";lt.Children.Add(SettingsUi.T("Search installed apps",11,SettingsUi.Muted));lt.Children.Add(search);lt.Children.Add(status);DockPanel.SetDock(lt,Dock.Top);left.Children.Add(lt);
        var add=new WrapPanel{Margin=new Thickness(0,8,0,0)};add.Children.Add(SettingsUi.Button("Add selected",AddSelected,true));add.Children.Add(SettingsUi.Button("Files",BrowseFiles));add.Children.Add(SettingsUi.Button("Folders",BrowseFolders));DockPanel.SetDock(add,Dock.Bottom);left.Children.Add(add);
        StyleList(available);left.Children.Add(available);var a=SettingsUi.Card(left,new Thickness(12));a.Margin=new Thickness(0);Grid.SetColumn(a,0);split.Children.Add(a);
        var right=new DockPanel();var rt=SettingsUi.T("In this folder",13,SettingsUi.Text,true);rt.Margin=new Thickness(0,0,0,12);DockPanel.SetDock(rt,Dock.Top);right.Children.Add(rt);
        var controls=new WrapPanel{Margin=new Thickness(0,8,0,0)};
        controls.Children.Add(SettingsUi.Button("Remove",()=>{foreach(Entry e in chosen.SelectedItems.Cast<Entry>().ToArray())draft.Items.Remove(e);RefreshChosen();},danger:true));
        controls.Children.Add(SettingsUi.Button("Move up",()=>Reorder(-1)));controls.Children.Add(SettingsUi.Button("Move down",()=>Reorder(1)));
        DockPanel.SetDock(controls,Dock.Bottom);right.Children.Add(controls);StyleList(chosen);right.Children.Add(chosen);
        var b=SettingsUi.Card(right,new Thickness(12));b.Margin=new Thickness(0);Grid.SetColumn(b,2);split.Children.Add(b);RefreshChosen();
        return split;
    }
    async void LoadCatalog()
    {
        catalogStarted=true;
        try{
            var tcs=new TaskCompletionSource<List<Entry>>();var thread=new Thread(()=>{try{tcs.SetResult(WindowsShell.Catalog());}catch(Exception ex){tcs.SetException(ex);}}){IsBackground=true};thread.SetApartmentState(ApartmentState.STA);thread.Start();var items=await tcs.Task;
            if(closed)return;catalog=items;Filter();
        }catch(Exception ex){if(!closed)status.Text="App discovery unavailable. Browse files or folders. "+ex.Message;}
    }
    static void StyleList(ListBox l)
    {
        var template=new DataTemplate(typeof(Entry));
        var row=new FrameworkElementFactory(typeof(StackPanel));row.SetValue(StackPanel.OrientationProperty,Orientation.Horizontal);row.SetValue(FrameworkElement.MarginProperty,new Thickness(4));
        var img=new FrameworkElementFactory(typeof(Image));img.SetValue(FrameworkElement.WidthProperty,26d);img.SetValue(FrameworkElement.HeightProperty,26d);img.SetValue(FrameworkElement.MarginProperty,new Thickness(0,0,8,0));
        img.SetBinding(Image.SourceProperty,new System.Windows.Data.Binding(){Converter=new ShellIconConverter()});row.AppendChild(img);
        var label=new FrameworkElementFactory(typeof(TextBlock));label.SetValue(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis);label.SetValue(TextBlock.VerticalAlignmentProperty,VerticalAlignment.Center);
        label.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding("Name"));label.SetBinding(FrameworkElement.ToolTipProperty,new System.Windows.Data.Binding("Target"));row.AppendChild(label);
        template.VisualTree=row;l.ItemTemplate=template;VirtualizingPanel.SetIsVirtualizing(l,true);VirtualizingPanel.SetVirtualizationMode(l,VirtualizationMode.Recycling);
        l.Background=SettingsUi.B("#4D132434");l.Foreground=SettingsUi.B(SettingsUi.Text);l.BorderBrush=SettingsUi.B(SettingsUi.Line);l.BorderThickness=new Thickness(1);
        ScrollViewer.SetHorizontalScrollBarVisibility(l,ScrollBarVisibility.Disabled);CalmScroll.Attach(l);
    }
    void Filter(){var q=search.Text.Trim();available.ItemsSource=catalog.Where(x=>x.Name.Contains(q,StringComparison.OrdinalIgnoreCase)).ToList();status.Text=$"{available.Items.Count} apps and shortcuts";}
    void AddSelected(){foreach(Entry e in available.SelectedItems.Cast<Entry>().ToArray())draft.Add(e);RefreshChosen();}
    void BrowseFiles(){var d=new OpenFileDialog{Title="Choose files or app shortcuts",Multiselect=true,CheckFileExists=true,DereferenceLinks=false,AddToRecent=false};if(d.ShowDialog(this)==true){foreach(var f in d.FileNames)draft.Add(Entry.FromPath(f));RefreshChosen();}}
    void BrowseFolders(){var d=new OpenFolderDialog{Title="Choose folders",Multiselect=true,DereferenceLinks=false,AddToRecent=false};if(d.ShowDialog(this)==true){foreach(var f in d.FolderNames)draft.Add(new Entry(Path.GetFileName(f.TrimEnd('\\','/')),f));RefreshChosen();}}
    void UpdateCount(){count.Text=$"{draft.Items.Count} references";generalCount.Text=$"{draft.Items.Count} apps and files";}
    void RefreshChosen(){chosen.ItemsSource=null;chosen.ItemsSource=draft.Items.ToList();UpdateCount();}
    void Reorder(int delta){if(chosen.SelectedItem is Entry e){int i=draft.Items.IndexOf(e),t=Math.Clamp(i+delta,0,draft.Items.Count-1);draft.Move(i,t);RefreshChosen();chosen.SelectedIndex=t;}}
    Folder ApplyDraft()
    {
        if(string.IsNullOrWhiteSpace(name.Text))throw new InvalidOperationException("Give your folder a name.");
        draft.Name=name.Text;draft.Columns=int.Parse(cols.Value);draft.Rows=int.Parse(rows.Value);draft.IconSize=int.Parse(icon.Value);
        draft.Theme=theme.Value;draft.IconStyle=shape.Value;draft.Opacity=opacity.Value;
        draft.MotionStyle=motionStyle.Value;draft.MotionSpeed=motionSpeed.Value;draft.ScrollPace=scrollPace.Value;draft.HoverEffect=hover.Value=="On";draft.AutoCollapse=collapse.Value=="On";draft.Normalize();return draft;
    }
    void Save(){try{Result=ApplyDraft();DialogResult=true;}catch(InvalidOperationException ex){Open("General");MessageBox.Show(this,ex.Message,"Folder name");}}
    void ResetAppearance(){cols.SelectValue("3");rows.SelectValue("3");icon.SelectValue("40");theme.SelectValue("Graphite");shape.SelectValue("Circle");opacity.Value=.85;}
    void ResetMotion(){motionStyle.SelectValue("Springy");motionSpeed.SelectValue("Normal");scrollPace.SelectValue("Normal");hover.SelectValue("On");collapse.SelectValue("On");}
    internal Folder DiagnosticReset(){ResetAppearance();ResetMotion();return ApplyDraft();}
    internal void DiagnosticPage(string key)=>Open(key);
    internal void DiagnosticCustomize()
    {
        Open("Appearance");cols.SelectValue("5");rows.SelectValue("4");icon.SelectValue("56");theme.SelectValue("Ocean");shape.SelectValue("Original");opacity.Value=.65;
        Open("Motion");motionStyle.SelectValue("Calm");motionSpeed.SelectValue("Relaxed");scrollPace.SelectValue("Fast");hover.SelectValue("Off");collapse.SelectValue("Off");
    }
    internal Folder DiagnosticSave(){Open("General");name.Text="Customized fixture";return ApplyDraft();}
    internal void DiagnosticApps(Entry one,Entry two)
    {
        Open("Apps & files");catalog=new(){one,two};Filter();available.SelectedItems.Add(one);available.SelectedItems.Add(two);AddSelected();chosen.SelectedIndex=draft.Items.Count-1;Reorder(-1);
    }
}
internal sealed class ShellIconConverter : System.Windows.Data.IValueConverter
{
    public object? Convert(object value,Type targetType,object parameter,System.Globalization.CultureInfo culture)=>value is Entry e?WindowsShell.GetIcon(e):null;
    public object ConvertBack(object value,Type targetType,object parameter,System.Globalization.CultureInfo culture)=>System.Windows.Data.Binding.DoNothing;
}
