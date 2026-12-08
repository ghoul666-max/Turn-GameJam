using Turn.Core;
using Turn.View;
using System;
using System.Linq;
class Program
{
 static int checks;
 static void Check(bool ok,string text){ checks++; if(!ok)throw new Exception(text); }
 static void Main(){
  var bounds=new BoundsRect(Vec2.Zero,new Vec2(120,72));
  float[][] art={new[]{762f/1688,665f/1160,1005f/714},new[]{1316f/1777,1674f/502}};
  var c=new MapBorderConfig();
  Check(c.Version==3 && c.HeightScale==.72f,"smaller v3 preset");
  var migrated=MapBorderConfig.Snapshot(new MapBorderConfig{Version=2,HeightScale=1,Enabled=false});
  Check(!migrated.Enabled && migrated.HeightScale==.72f && migrated.OccludedOpacity==1,"old tuning migrates without enabling disabled borders");
  for(int w=0;w<2;w++)foreach(float padding in new[]{3f,8f,12f}){
   var plane=w==0?PlaneId.Volcano:PlaneId.Ocean;
   var p=MapBorderLayout.Build(bounds,plane,padding,c,art[w]);
   Check(p.Count>0,"world accepts correct asset set");
   Check(p.All(x=>x.Width>0 && x.Width<=c.MaximumPieceWidth+.001f && float.IsFinite(x.Foot.X)),"finite bounded scale");
   Check(p.Count(x=>x.Corner)==60,"four exclusive five-piece clusters for all three layers");
   Check(p.Where(x=>!x.Corner && (x.Side==MapBorderSide.Left||x.Side==MapBorderSide.Right)).All(x=>x.Art<art[w].Length-1),"wide bases excluded from sides");
   Check(p.Where(x=>!x.Corner).All(x=>x.Side==MapBorderSide.Top||x.Side==MapBorderSide.Bottom ? Math.Abs(x.Foot.X)<=bounds.Max.X-c.CornerReserve+.001f : Math.Abs(x.Foot.Y)<=bounds.Max.Y-c.CornerReserve+.001f),"straight rows stop before corner reserve");
   Check(p.All(x=>!bounds.Contains(x.Foot,-.001f)),"all decorative feet stay outside shared play boundary");
   Check(p.SequenceEqual(MapBorderLayout.Build(bounds,plane,padding,c,art[w])),"deterministic visual seed");
   foreach(var layer in Enumerable.Range(0,3))foreach(MapBorderSide side in Enum.GetValues<MapBorderSide>()){
    var row=p.Where(x=>!x.Corner&&x.Layer==layer&&x.Side==side).ToArray();
    Check(row.Length>=3&&row.Length<=c.MaxPiecesPerSide,"bounded side row");
    bool horizontal=side==MapBorderSide.Top||side==MapBorderSide.Bottom;
    float min=horizontal?bounds.Min.X+c.CornerReserve:bounds.Min.Y+c.CornerReserve;
    float max=horizontal?bounds.Max.X-c.CornerReserve:bounds.Max.Y-c.CornerReserve;
    float end=min;
    foreach(var x in row.OrderBy(x=>(horizontal?x.Foot.X:x.Foot.Y)-x.Coverage*.5f)){
     float center=horizontal?x.Foot.X:x.Foot.Y;
     if(center+x.Coverage*.5f<end)continue;
     if(center-x.Coverage*.5f>end+.001f)break;
     end=Math.Max(end,center+x.Coverage*.5f);
    }
    Check(end>=max-.001f,"continuous straight span ends at dedicated corner zone");
   }
   var other=MapBorderLayout.Build(bounds,plane,1,c,art[w]);
   Check(p[0].Width==other[0].Width,"padding does not magnify art");
  }
  Check(MapBorderLayout.Build(bounds,PlaneId.Volcano,0,c,art[0]).Count==0,"zero padding disabled");
  Check(MapBorderLayout.Build(bounds,PlaneId.Office,8,c,art[0]).Count==0,"unsupported plane safe");
  foreach(var plane in new[]{PlaneId.Volcano,PlaneId.Ocean})foreach(float padding in new[]{1f,3f,8f}){
   var strips=MapBorderLayout.BuildStrips(bounds,plane,padding,c);
   Check(strips.Count(x=>x.Art==2)==4,"exactly four dedicated L corners");
   Check(strips.All(x=>float.IsFinite(x.Width)&&x.Width>0&&x.Height>0),"finite strip dimensions");
   Check(strips.All(x=>x.CropX>0&&x.CropX<=1&&x.CropY>0&&x.CropY<=1),"last piece crops valid original UV");
   Check(strips.Where(x=>x.Art!=2).All(x=>x.Center.X+x.Width/2<=bounds.Min.X || x.Center.X-x.Width/2>=bounds.Max.X || x.Center.Y+x.Height/2<=bounds.Min.Y || x.Center.Y-x.Height/2>=bounds.Max.Y),"straight art stays outside play bounds");
   Check(strips.Count(x=>x.Art==3)>0 == (plane==PlaneId.Ocean),"alternate horizontal variant only for trunks");
   Check(strips.Where(x=>x.Art==1).Select(x=>x.Width/(x.Height/x.CropY)).All(x=>Math.Abs(x-(plane==PlaneId.Volcano?654f:658f)/2048)<.0001f),"vertical art keeps original aspect after clipping");
   Check(strips.SequenceEqual(MapBorderLayout.BuildStrips(bounds,plane,padding,c)),"strip layout deterministic");
  }
  Check(MapBorderLayout.BuildStrips(bounds,PlaneId.Volcano,0,c).Count==0,"no camera exterior no strip");
  Check(MapBorderLayout.BuildStrips(bounds,PlaneId.Office,8,c).Count==0,"unsupported strip world safe");
  Check(MapBorderLayout.BuildStrips(bounds,PlaneId.Volcano,8,new MapBorderConfig{Enabled=false}).Count==0,"disabled border stays disabled");
  Check(MapBorderLayout.BuildStrips(bounds,PlaneId.Volcano,8,new MapBorderConfig{UseStripArt=false}).Count==0,"legacy mode skips strips");
  Check(MapBorderLayout.BuildStrips(new BoundsRect(Vec2.Zero,new Vec2(2,2)),PlaneId.Volcano,8,c).Count>=4,"small map keeps corners");
  Check(MapBorderLayout.BuildStrips(bounds,PlaneId.Volcano,float.NaN,c).Count==0,"invalid padding safe");
  Check(MapBorderLayout.BuildStrips(bounds,PlaneId.Volcano,1e-8f,c).Count<512,"minimum depth keeps tiny exterior bounded");
  foreach(var plane in new[]{PlaneId.Volcano,PlaneId.Ocean})foreach(float padding in new[]{3f,8f,16f,30f}){
   var full=MapBorderLayout.BuildStrips(bounds,plane,padding,c);
   float pixelScale=full.First(x=>x.Art==2).Width/2048;
   Check(pixelScale*(plane==PlaneId.Volcano?570:569)>=padding-.001f,"horizontal band covers full camera padding");
   Check(pixelScale*(plane==PlaneId.Volcano?654:658)>=padding-.001f,"vertical band covers full camera padding");
   Check(full.Where(x=>x.Art!=2).All(x=>Math.Abs((x.Art==1?x.Width/(plane==PlaneId.Volcano?654:658):x.Height/(plane==PlaneId.Volcano?570:569))-pixelScale)<.0001f),"all horizontal vertical and corner art shares uniform pixel scale");
  }
  var small=MapBorderLayout.BuildStrips(new BoundsRect(Vec2.Zero,new Vec2(2,2)),PlaneId.Volcano,16,c);
  Check(small.First(x=>x.Art==2).Width/2048*570>=16-.001f,"small maps retain camera coverage instead of shrinking corners");
  Console.WriteLine($"Map-border legacy + strip checks passed ({checks} assertions).");
 }
}
