using System.Text.Json;
using System.Text.RegularExpressions;

namespace GlassNest.Core;

public sealed record Entry(string Name, string Target, bool IsStoreApp = false)
{
    public string Key => (IsStoreApp ? "store:" : "file:") + Target.Trim();
    public bool Valid => !string.IsNullOrWhiteSpace(Name) && !string.IsNullOrWhiteSpace(Target)
        && (IsStoreApp ? Regex.IsMatch(Target, @"^[a-zA-Z0-9._!{}-]+$") : IsAbsolutePath(Target));
    private static bool IsAbsolutePath(string p) => (p.Length >= 3 && char.IsAsciiLetter(p[0]) && p[1] == ':' && (p[2] == '\\' || p[2] == '/')) || p.StartsWith(@"\\");
    public static Entry FromPath(string path) => new(System.IO.Path.GetFileNameWithoutExtension(path.TrimEnd('\\','/')), path);
}
public sealed class Folder
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "New folder";
    public List<Entry> Items { get; set; } = new();
    public double Left { get; set; } = 40;
    public double Top { get; set; } = 60;
    public int Columns { get; set; } = 3;
    public int Rows { get; set; } = 3;
    public int IconSize { get; set; } = 40;
    public double Opacity { get; set; } = .85;
    public string Theme { get; set; } = "Graphite";
    public string IconStyle { get; set; } = "Circle";
    public string MotionStyle { get; set; } = "Springy";
    public string MotionSpeed { get; set; } = "Normal";
    public string ScrollPace { get; set; } = "Normal";
    public bool HoverEffect { get; set; } = true;
    public bool AutoCollapse { get; set; } = true;
    [System.Text.Json.Serialization.JsonIgnore] public bool AnimationsEnabled=>MotionSpeed!="Off";
    [System.Text.Json.Serialization.JsonIgnore] public double SpeedFactor=>MotionSpeed=="Relaxed"?.72:MotionSpeed=="Snappy"?1.4:1;
    [System.Text.Json.Serialization.JsonIgnore] public double ScrollFactor=>ScrollPace=="Gentle"?.583333333:ScrollPace=="Fast"?1.666666667:1;
    public Spring AdjustSpring(Spring s)=>new(s.Omega*SpeedFactor,MotionStyle=="Calm"?1:s.Zeta);

    public int VisibleCount => Math.Clamp(Columns, 2, 5) * Math.Clamp(Rows, 1, 4);
    public bool Add(Entry item)
    {
        if (!item.Valid || Items.Any(x => string.Equals(x.Key,item.Key,StringComparison.OrdinalIgnoreCase))) return false;
        Items.Add(item); return true;
    }
    public void Move(int from, int to)
    {
        if (from < 0 || from >= Items.Count || to < 0 || to >= Items.Count || from == to) return;
        Entry e=Items[from]; Items.RemoveAt(from); Items.Insert(to,e);
    }
    public void Normalize()
    {
        Name=string.IsNullOrWhiteSpace(Name) ? "New folder" : Name.Trim()[..Math.Min(Name.Trim().Length,80)];
        Columns=Math.Clamp(Columns,2,5); Rows=Math.Clamp(Rows,1,4); IconSize=Math.Clamp(IconSize,28,64);
        Opacity=double.IsFinite(Opacity)?Math.Clamp(Opacity,.35,1):.85;
        if (!double.IsFinite(Left)) Left=40;
        if (!double.IsFinite(Top)) Top=60;
        if (Theme is not ("Graphite" or "Pearl" or "Ocean")) Theme="Graphite";
        if (IconStyle is not ("Circle" or "Original")) IconStyle="Circle";
        if (MotionStyle is not ("Springy" or "Calm")) MotionStyle="Springy";
        if (MotionSpeed is not ("Relaxed" or "Normal" or "Snappy" or "Off")) MotionSpeed="Normal";
        if (ScrollPace is not ("Gentle" or "Normal" or "Fast")) ScrollPace="Normal";

        var old=Items ?? new(); Items=new(); foreach(var e in old) if(e!=null) Add(e);
    }
}
public sealed class Layout
{
    public List<Folder> Folders {get;set;} = new();
    public void Normalize()
    {
        Folders ??= new();
        var seen = new HashSet<Guid>();
        Folders=Folders.Where(f=>f!=null).ToList();
        foreach(var f in Folders){ if(f.Id==Guid.Empty||!seen.Add(f.Id)){f.Id=Guid.NewGuid();seen.Add(f.Id);} f.Normalize(); }
    }
}
public sealed class LayoutStore(string path)
{
    static readonly JsonSerializerOptions Options=new(){WriteIndented=true};
    public Layout Load()
    {
        if(!File.Exists(path)) return new();
        try { var l=JsonSerializer.Deserialize<Layout>(File.ReadAllText(path),Options) ?? new(); l.Normalize(); return l; }
        catch (JsonException) { throw new InvalidDataException("Layout data is invalid. The existing file has been preserved."); }
    }
    public void Save(Layout layout)
    {
        layout.Normalize(); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string current=path+".tmp."+Guid.NewGuid().ToString("N");
        try { File.WriteAllText(current,JsonSerializer.Serialize(layout,Options)); File.Move(current,path,true); }
        finally{if(File.Exists(current))File.Delete(current);}
    }
}

// Input is tightly packed BGRA32. Detect the actual art, not the transparent
// canvas around shell/ICO artwork. Ignore barely visible antialias fringes.
public static class IconArtBounds
{
    public static (int X,int Y,int W,int H) Find(ReadOnlySpan<byte> bgra,int width,int height,byte alphaThreshold=24)
    {
        if(width<=0||height<=0||(long)width*height*4>bgra.Length)throw new ArgumentException("Invalid bitmap size");
        int left=width,top=height,right=-1,bottom=-1;
        for(int y=0;y<height;y++)for(int x=0;x<width;x++)if(bgra[(y*width+x)*4+3]>=alphaThreshold){left=Math.Min(left,x);top=Math.Min(top,y);right=Math.Max(right,x);bottom=Math.Max(bottom,y);}
        return right<left?(0,0,width,height):(left,top,right-left+1,bottom-top+1);
    }
}
