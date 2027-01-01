using GlassNest.Core;
int checks=0;
void Check(bool valid,string msg){if(!valid)throw new Exception(msg);checks++;}
var f=new Folder { Name="  AI Agents  ", Columns=3,Rows=3};
Check(f.VisibleCount==9,"compact grid capacity");
Check(f.Add(new Entry("Cursor",@"C:\Apps\Cursor.exe")),"add");
Check(!f.Add(new Entry("Same",@"c:\apps\cursor.exe")),"dedup");
Check(!f.Add(new Entry("Invalid","cmd.exe /c whatever")),"no relative command");
Check(f.Add(new Entry("Calculator","Microsoft.WindowsCalculator_8wekyb3d8bbwe!App",true)),"store app");
Check(!f.Add(new Entry("bad","something /x",true)),"invalid store id");
f.Move(0,1);Check(f.Items[0].Name=="Calculator","reorder");
for(int i=0;i<10;i++)f.Add(new Entry("Item "+i,@"C:\Apps\item"+i+".lnk"));
Check(f.Items.Count==12 && f.Items.Take(f.VisibleCount).Count()==9,"compact vs expanded entries");
f.Columns=99;f.Rows=-1;f.IconSize=900;f.Opacity=-1;f.Theme="invalid";f.Normalize();
Check(f.Columns==5 && f.Rows==1 && f.IconSize==64 && f.Opacity==.35 && f.Theme=="Graphite","sanitize settings");
Check(f.Name=="AI Agents","name trim");
Check(f.IconStyle=="Circle","circle default");f.IconStyle="invalid";f.Normalize();Check(f.IconStyle=="Circle","invalid style normalized");f.IconStyle="Original";
Check(f.MotionStyle=="Springy"&&f.MotionSpeed=="Normal"&&f.ScrollPace=="Normal"&&f.HoverEffect&&f.AutoCollapse,"backward-compatible motion defaults");
f.MotionStyle="invalid";f.MotionSpeed="invalid";f.ScrollPace="invalid";f.Normalize();
Check(f.MotionStyle=="Springy"&&f.MotionSpeed=="Normal"&&f.ScrollPace=="Normal","invalid motion preferences normalized");
f.MotionStyle="Calm";f.MotionSpeed="Relaxed";f.ScrollPace="Fast";f.HoverEffect=false;f.AutoCollapse=false;
Check(f.AdjustSpring(Motion.Panel).Zeta==1&&Math.Abs(f.AdjustSpring(Motion.Panel).Omega-10.8)<.00001,"custom spring preset");
Check(f.ScrollFactor>1,"custom wheel distance");var l=new Layout{Folders=new(){f,new Folder{Id=f.Id,Name="Engineering"}}};
l.Normalize();Check(l.Folders[0].Id!=l.Folders[1].Id,"unique folder IDs");
string dir=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString());string path=Path.Combine(dir,"layout.json");
try{
  var store=new LayoutStore(path);
  Check(store.Load().Folders.Count==0,"initial store");
  store.Save(l);var restored=store.Load();
  Check(restored.Folders.Count==2&&restored.Folders[0].Items.Count==12,"round trip");
  Check(restored.Folders[0].Items[0].IsStoreApp,"preserve target type");
  Check(restored.Folders[0].IconStyle=="Original","icon style persists");
  var custom=restored.Folders[0];
  Check(custom.MotionStyle=="Calm"&&custom.MotionSpeed=="Relaxed"&&custom.ScrollPace=="Fast"&&!custom.HoverEffect&&!custom.AutoCollapse,"all motion preferences persisted");
  custom.MotionSpeed="Off";Check(!custom.AnimationsEnabled,"motion off honored");

  restored.Folders[0].Items.RemoveAt(0);store.Save(restored);
  Check(store.Load().Folders[0].Items.Count==11,"remove reference");
  File.WriteAllText(path,"invalid");
  try{store.Load();throw new Exception("not rejected");}catch(InvalidDataException){Check(File.ReadAllText(path)=="invalid","corruption not overwritten");}
}finally{Directory.Delete(dir,true);}
var spring=Motion.Panel;
Check(spring.Sample(0,0,1,0)==(0d,0d),"spring start");
Check(Math.Abs(spring.Sample(0,0,1,1).X-1)<.001,"panel settles");
Check(Motion.Retreat.Sample(0,0,1,.25).X<1,"retreat no overshoot");
var animation=new Animated(0);animation.Go(0,1,Motion.Panel);
var at=animation.At(.13);animation.Go(.13,0,Motion.Retreat);
Check(Math.Abs(at.X-animation.At(.13).X)<1e-9 && Math.Abs(at.V-animation.At(.13).V)<1e-9,"interrupt keeps position and velocity");
animation.Go(.15,1,Motion.Panel,true);Check(animation.At(.15).X==1,"reduced motion");
var compact=FolderMotionGeometry.Size(3,3,40,11,false,1920,1080);
var full=FolderMotionGeometry.Size(3,3,40,11,true,1920,1080);
Check(compact==(242d,282d),"exact nine-tile compact geometry");
Check(full.W==compact.W&&full.H==compact.H+66,"expansion adds one row without reflow");
Check(FolderMotionGeometry.Size(3,3,40,2,true,1920,1080)==compact,"small groups do not shrink");
Check(FolderMotionGeometry.Size(3,3,40,100,true,1920,680).H==648,"large folders fit work area");
byte[] padded=new byte[8*8*4];
for(int y=2;y<=6;y++)for(int x=3;x<=5;x++)padded[(y*8+x)*4+3]=255;
padded[3]=5;
Check(IconArtBounds.Find(padded,8,8)==(3,2,3,5),"transparent icon padding removed, ignore antialias fringe");
Check(IconArtBounds.Find(new byte[4*4*4],4,4)==(0,0,4,4),"transparent fallback remains valid");
Check(IconArtBounds.Find(Enumerable.Repeat((byte)255,4*4*4).ToArray(),4,4)==(0,0,4,4),"opaque artwork preserved");
string parent=Path.Combine(Path.GetTempPath(),"glassnest-assets-test-"+Guid.NewGuid().ToString("N"));
try{
    Directory.CreateDirectory(parent);
    var untouched=Path.Combine(parent,"untouched.txt");File.WriteAllText(untouched,"keep");
    var first=new NativePanelAssets(parent);var second=new NativePanelAssets(parent);
    var selected=new Entry("Private test",@"C:\Private\test.lnk");
    string key=first.Register(selected);
    Check(key.Length==32 && !key.Contains("Private") && first.Resolve(key)==selected,"opaque launch token");
    Check(first.Resolve(selected.Key)==null && second.Resolve(key)==null,"raw target and wrong session rejected");
    File.WriteAllText(first.CreatePath("panel.json"),"test");
    File.WriteAllBytes(first.CreatePath("icon-000.bgra"),new byte[4]);
    try{first.CreatePath("../untouched.txt");throw new Exception("unsafe path accepted");}catch(ArgumentException){Check(true,"asset traversal rejected");}
    var firstPath=first.DirectoryPath;var secondPath=second.DirectoryPath;
    first.Dispose();first.Dispose();
    Check(!Directory.Exists(firstPath)&&Directory.Exists(secondPath)&&File.ReadAllText(untouched)=="keep","per-session cache cleanup");
    Check(first.Resolve(key)==null,"disposed launch token rejected");
    File.WriteAllText(Path.Combine(secondPath,"unexpected.txt"),"preserve");
    second.Dispose();
    Check(File.ReadAllText(Path.Combine(secondPath,"unexpected.txt"))=="preserve","never delete untracked files");
}finally{Directory.Delete(parent,true);}
Console.WriteLine($"Passed {checks} core checks");
