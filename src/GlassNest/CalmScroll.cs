using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using GlassNest.Core;

namespace GlassNest;

/// <summary>Pixel wheel scrolling with an interruptible critically damped Smooth spring.</summary>
internal sealed class CalmScroll
{
    readonly FrameworkElement host;
    ScrollViewer? viewer;
    Animated? motion;
    bool active;
    readonly Folder? folder;
    Spring Glide=>folder?.AdjustSpring(new(14,1))??new(14,1);
    CalmScroll(FrameworkElement host,Folder? folder)
    {
        this.host=host;this.folder=folder;
        host.PreviewMouseWheel+=Wheel;
        host.Unloaded+=(_,_)=>Stop();
        host.PreviewMouseDown+=(_,e)=>{if(e.OriginalSource is DependencyObject d&&Ancestor<ScrollBar>(d)!=null)Stop();};
        host.PreviewKeyDown+=(_,_)=>Stop();
    }
    public static void Attach(FrameworkElement host,Folder? folder=null)
    {
        if(host is ListBox list){ScrollViewer.SetCanContentScroll(list,true);VirtualizingPanel.SetScrollUnit(list,ScrollUnit.Pixel);}
        _=new CalmScroll(host,folder);
    }
    static T? Ancestor<T>(DependencyObject? d) where T:DependencyObject
    { while(d!=null){if(d is T t)return t;d=d is Visual or System.Windows.Media.Media3D.Visual3D?VisualTreeHelper.GetParent(d):LogicalTreeHelper.GetParent(d);}return null; }
    static ScrollViewer? Find(DependencyObject d)
    {
        if(d is ScrollViewer s)return s;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(d);i++){var hit=Find(VisualTreeHelper.GetChild(d,i));if(hit!=null)return hit;}
        return null;
    }
    void Wheel(object sender,MouseWheelEventArgs e)
    {
        if(e.Handled||Keyboard.Modifiers.HasFlag(ModifierKeys.Control))return;
        viewer??=Find(host);
        if(viewer==null||viewer.ScrollableHeight<=0)return;
        // Normal wheel detent is 36 DIPs instead of a 3-row jump. Trackpad
        // deltas stay proportional; a fast fling is capped at two detents.
        var delta=-Math.Clamp(e.Delta/120d,-2d,2d)*36d*(folder?.ScrollFactor??1);
        var start=active&&motion!=null?motion.Target:viewer.VerticalOffset;
        var target=Math.Clamp(start+delta,0,viewer.ScrollableHeight);
        if(Math.Abs(target-start)<0.01){e.Handled=true;return;}
        e.Handled=true;
        if(!SystemParameters.ClientAreaAnimation||folder?.AnimationsEnabled==false){Stop();viewer.ScrollToVerticalOffset(target);return;}
        if(!active){motion=new Animated(viewer.VerticalOffset);active=true;CompositionTarget.Rendering+=Tick;}
        motion!.Go(Animated.Now,target,Glide);
    }
    void Tick(object? sender,EventArgs e)
    {
        if(!active||viewer==null||motion==null||!host.IsLoaded){Stop();return;}
        var now=Animated.Now;
        var pos=Math.Clamp(motion.At(now).X,0,viewer.ScrollableHeight);
        viewer.ScrollToVerticalOffset(pos);
        if(motion.Settled(now)||Math.Abs(pos-motion.Target)<0.15){viewer.ScrollToVerticalOffset(Math.Clamp(motion.Target,0,viewer.ScrollableHeight));Stop();}
    }
    void Stop(){if(active)CompositionTarget.Rendering-=Tick;active=false;motion=null;}
}
