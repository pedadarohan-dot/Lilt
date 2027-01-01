using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using GlassNest.Core;
namespace GlassNest;
internal static class Ui
{
    public static Brush B(string color)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
    public static TextBlock Text(string value,double size=14,string color="#E7EFFA",bool bold=false)=>new(){Text=value,FontSize=size,Foreground=B(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,TextWrapping=TextWrapping.Wrap};
    public static Button Button(string name,Action action,bool primary=false)
    {
        var b=new Button{Content=name,Padding=new Thickness(13,8,13,8),Margin=new Thickness(3),Foreground=B(primary?"#092027":"#E7EFFA"),Background=B(primary?"#9DE6F2":"#283340"),BorderBrush=B("#48606C"),BorderThickness=new Thickness(1),Cursor=System.Windows.Input.Cursors.Hand};b.Click+=(_,_)=>action();return b;
    }
    public static void Animate(DependencyObject obj,DependencyProperty property,double dest,Spring spring,bool enabled=true)
    {
        var current=(double)obj.GetValue(property);var animation=new DoubleAnimation(current,dest,TimeSpan.FromSeconds(enabled&&SystemParameters.ClientAreaAnimation?spring.Settle(.005):0)){EasingFunction=new SpringEase(spring),FillBehavior=FillBehavior.Stop};
        if(obj is Animatable a){a.BeginAnimation(property,null);obj.SetValue(property,dest);a.BeginAnimation(property,animation);}
    }
}
internal sealed class SpringEase(Spring spring):EasingFunctionBase
{
    protected override double EaseInCore(double t)=>t>=1?1:spring.Sample(0,0,1,t*spring.Settle(.005)).X;
    protected override Freezable CreateInstanceCore()=>new SpringEase(spring);
}
