#![deny(unreachable_patterns)]
use serde::{Deserialize, Serialize};
use smooth_compose::{Align, Backdrop, Bitmap, Gfx, Glass, GlassStyle, Layer, Shape, TextStyle};
use smooth_compose::glass::{fade,drive};
use smooth_motion::{Animated,Motion,Spring,Speed,Style};
use smooth_shapes::{rect, Rect, color::{Color, Palette, rgb}};
use std::{io, path::{Path,Component}, rc::Rc, time::{Instant,Duration}};
use windows::{core::*, UI::Composition::{Desktop::DesktopWindowTarget,ContainerVisual,CompositionPropertySet}};
use windows_numerics::Vector3;

#[derive(Debug,Clone,Deserialize,Serialize)]
#[serde(rename_all="camelCase")]
pub struct Item { pub name:String, pub key:String, pub artwork:Option<String>, pub art_width:u32, pub art_height:u32 }
#[derive(Debug,Clone,Deserialize,Serialize)]
#[serde(rename_all="camelCase")]
pub struct Config { pub id:String, pub name:String, pub columns:usize, pub rows:usize, pub icon_size:f32, pub opacity:f32, pub theme:String, pub icon_style:String, pub items:Vec<Item>,
    #[serde(default="default_motion_style")] pub motion_style:String,
    #[serde(default="default_motion_speed")] pub motion_speed:String,
    #[serde(default="default_motion_speed")] pub scroll_pace:String,
    #[serde(default="default_enabled")] pub hover_effect:bool,
    #[serde(default="default_enabled")] pub auto_collapse:bool,
}
fn default_motion_style()->String{"Springy".into()}
fn default_motion_speed()->String{"Normal".into()}
fn default_enabled()->bool{true}

const PAD:f32=34.;
impl Config {
    pub fn validate(&self)->io::Result<()> {
        if !(2..=5).contains(&self.columns)||!(1..=4).contains(&self.rows)||!(28.0..=64.).contains(&self.icon_size)||
            !(0.35..=1.).contains(&self.opacity)||self.items.len()>256||self.name.trim().is_empty()||
            !matches!(self.theme.as_str(),"Graphite"|"Pearl"|"Ocean")||!matches!(self.icon_style.as_str(),"Circle"|"Original")||
            !matches!(self.motion_style.as_str(),"Springy"|"Calm")||!matches!(self.motion_speed.as_str(),"Relaxed"|"Normal"|"Snappy"|"Off")||
            !matches!(self.scroll_pace.as_str(),"Gentle"|"Normal"|"Fast") {
            return Err(io::Error::new(io::ErrorKind::InvalidData,"invalid panel configuration"))
        }
        let mut seen=std::collections::HashSet::new();
        for i in &self.items {
            if i.key.is_empty()||i.name.is_empty()||!seen.insert(&i.key)||
                (i.artwork.is_some()&&(!(1..=512).contains(&i.art_width)||!(1..=512).contains(&i.art_height))) {
                return Err(io::Error::new(io::ErrorKind::InvalidData,"invalid or duplicate panel item"))
            }
            if let Some(a)=&i.artwork {
                let mut parts=Path::new(a).components();
                if !matches!(parts.next(),Some(Component::Normal(_)))||parts.next().is_some(){
                    return Err(io::Error::new(io::ErrorKind::InvalidData,"artwork must be a local basename"))
                }
            }
        }
        Ok(())
    }
    fn motion_preferences(&self)->Motion {
        Motion{style:if self.motion_style=="Calm"{Style::Calm}else{Style::Springy},speed:match self.motion_speed.as_str(){"Relaxed"=>Speed::Relaxed,"Snappy"=>Speed::Snappy,_=>Speed::Normal},reduced:self.motion_speed=="Off"}
    }
    fn wheel_rows(&self)->f32{match self.scroll_pace.as_str(){"Gentle"=>0.35,"Fast"=>1.,_=>0.6}}
    pub fn visible(&self)->usize{self.columns*self.rows}
    pub fn step(&self)->f32{self.icon_size+26.}
    pub fn size(&self,expanded:bool)->(f32,f32){
        let rows=if expanded{self.rows.max(self.items.len().div_ceil(self.columns))}else{self.rows};
        self.size_rows(rows)
    }
    fn size_rows(&self,rows:usize)->(f32,f32){(44.+self.columns as f32*self.step(),68.+rows as f32*self.step())}
    fn total_rows(&self)->usize{self.rows.max(self.items.len().div_ceil(self.columns))}
    pub fn tile(&self,i:usize)->Rect{
        rect(PAD+22.+(i%self.columns) as f32*self.step(),PAD+46.+(i/self.columns) as f32*self.step(),self.step(),self.step())
    }
    pub fn hit(&self,x:f32,y:f32,open:bool)->Hit{
        self.hit_view(x,y,if open{self.total_rows()}else{self.rows},0)
    }
    fn hit_view(&self,x:f32,y:f32,rows:usize,offset_rows:usize)->Hit{
        let (w,h)=self.size_rows(rows);
        if !rect(PAD,PAD,w,h).contains(x,y){return Hit::Outside;}
        let offset=offset_rows*self.columns;
        let visible=(rows*self.columns).min(self.items.len().saturating_sub(offset));
        (0..visible).find(|i| {
            let t=self.tile(*i); let d=self.icon_size;
            // The glass really is clickable between icons. Only the artwork and
            // its label are launch targets, not a whole rectangular grid cell.
            let art=rect(t.x+(t.w-d)/2.,t.y,d,d);
            let label=rect(t.x+3.,t.y+d+3.,t.w-6.,18.);
            let over_art=if self.icon_style=="Circle"{rounded_contains(art,d/2.,x,y)}else{art.contains(x,y)};
            over_art||label.contains(x,y)
        }).map(|i|Hit::Tile(i+offset)).unwrap_or(Hit::Background)
    }
}
#[derive(Debug,PartialEq)]
pub enum Hit{Outside,Background,Tile(usize)}
#[derive(Debug,PartialEq)]
pub enum Action{None,Toggle,Select(usize),Launch(usize)}
pub fn action(hit:Hit,double:bool)->Action{
    match hit {Hit::Outside=>Action::None,Hit::Background=>if double{Action::None}else{Action::Toggle},
    Hit::Tile(i)=>if double{Action::Launch(i)}else{Action::Select(i)}}
}
fn load_art(base:&Path,i:&Item)->io::Result<Option<Rc<Bitmap>>> {
    let Some(name)=&i.artwork else {return Ok(None)};
    let p=base.join(name);
    if std::fs::symlink_metadata(&p)?.file_type().is_symlink(){return Err(io::Error::new(io::ErrorKind::InvalidData,"artwork symlink"))}
    let data=std::fs::read(p)?;
    if data.len()!=(i.art_width*i.art_height*4) as usize{return Err(io::Error::new(io::ErrorKind::InvalidData,"bad BGRA byte length"))}
    Ok(Some(Bitmap::new(i.art_width,i.art_height,data)))
}
fn text(size:f32,weight:u16,align:Align,color:Color)->TextStyle{TextStyle{size,weight,align,color,wrap:false}}
/// Liquid glass deliberately keeps the real backdrop visible at every slider level.
/// Graphite, Pearl and Ocean retain their own hue and text treatment.
fn liquid_palette(theme:&str,opacity:f32)->Palette{
    let t=((opacity-0.35)/0.65).clamp(0.,1.);
    let accent=rgb(if theme=="Ocean"{0x4abbce}else{0x66aee8});
    let mut p=Palette::new(theme!="Pearl",accent,0.35);
    let (top,bottom)=match theme{
        "Pearl"=>(rgb(0xf1f7ff),rgb(0xd8e8fb)),
        "Ocean"=>(rgb(0x2c86a2),rgb(0x0e344b)),
        _=>(rgb(0x53647a),rgb(0x142335)),
    };
    p.tint=(top.alpha(0.12+0.13*t),bottom.alpha(0.22+0.18*t));
    p.rim=(Color::WHITE.alpha(0.86),Color::WHITE.alpha(0.30));
    p.raised=Color::WHITE.alpha(0.39);p.card=Color::WHITE.alpha(0.12);
    p.dim=if p.dark{Color::WHITE.alpha(0.91)}else{Color::BLACK.alpha(0.82)};
    p
}
/// A wallpaper-backed glass mode like Smooth's low-power backdrop. It reads
/// only the active wallpaper file, never captures windows or the desktop.
struct WallpaperSurface{ layer:Layer, bitmap:Rc<Bitmap>, screen:(f32,f32), overlay:(f32,f32) }
impl WallpaperSurface{
    fn new(gfx:&Rc<Gfx>,hwnd:HWND,overlay:(f32,f32))->Result<Self>{
        let mut buf=[0u16;32768];
        unsafe{SystemParametersInfoW(SPI_GETDESKWALLPAPER,buf.len() as u32,Some(buf.as_mut_ptr().cast()),SYSTEM_PARAMETERS_INFO_UPDATE_FLAGS(0))?;}
        let len=buf.iter().position(|x|*x==0).unwrap_or(buf.len());
        let path=std::path::PathBuf::from(String::from_utf16_lossy(&buf[..len]));
        if !path.is_file(){return Err(Error::from(windows::Win32::Foundation::E_FAIL))}
        let w=unsafe{GetSystemMetrics(SM_CXSCREEN)}.max(1) as u32;let h=unsafe{GetSystemMetrics(SM_CYSCREEN)}.max(1) as u32;
        let small=(w.div_ceil(4),h.div_ceil(4));
        let err=|e: image::ImageError| Error::new(windows::Win32::Foundation::E_FAIL,e.to_string());
        let decoded=image::ImageReader::open(path).map_err(Error::from)?.with_guessed_format().map_err(Error::from)?.decode().map_err(err)?;
        let blurred=decoded.resize_to_fill(small.0,small.1,image::imageops::FilterType::Triangle).blur(4.5).to_rgba8();
        let mut bgra=blurred.into_raw();for px in bgra.chunks_exact_mut(4){px.swap(0,2);px[3]=255;}
        let bitmap=Bitmap::new(small.0,small.1,bgra);
        let surface=Self{layer:gfx.layer()?,bitmap,screen:(w as f32,h as f32),overlay};surface.paint(hwnd)?;Ok(surface)
    }
    fn paint(&self,hwnd:HWND)->Result<()> {
        let mut pt=POINT::default();if !unsafe{ClientToScreen(hwnd,&mut pt)}.as_bool(){return Err(Error::from_thread())}
        // Paint/crop the already blurred wallpaper at its screen position. The
        // full expanded overlay is painted once; the original Smooth rounded
        // clip unveils it during the spring animation without repainting.
        self.layer.paint(self.overlay.0,self.overlay.1,1.,|p|p.image(&self.bitmap,rect(-pt.x as f32,-pt.y as f32,self.screen.0,self.screen.1),0.,1.))?;
        self.layer.stretch()
    }
}
struct TileVisual {
    visual: ContainerVisual,
    props: CompositionPropertySet,
    amount: Animated,
}
impl TileVisual {
    fn hover(&mut self, active: bool, motion: Motion, now: Instant) -> Result<()> {
        let target = if active {1.} else {0.};
        if self.amount.target() == target {return Ok(())}
        drive(&self.visual.Compositor()?, &self.props, h!("amount"), &mut self.amount, target, motion.follow(), now)
    }
}
pub struct PanelScene {
    pub config:Config, pub glass:Glass, pub open:bool, pub motion:Motion,
    palette:Palette, tiles:Vec<TileVisual>, header:Layer, hovered:Option<usize>, selected:Option<usize>, dpi_scale:f32, max_rows:usize, capacity_rows:usize, viewport:ContainerVisual, scroll_props:CompositionPropertySet, scroll_anim:Animated,
    pub _target:Option<DesktopWindowTarget>, wallpaper:Option<WallpaperSurface>,
}
impl PanelScene{
    pub fn build(gfx:Rc<Gfx>,config:Config,base:&Path,live:bool,motion:Motion,dpi_scale:f32,max_rows:usize)->Result<Self>{
        config.validate().map_err(Error::from)?;
        let max_rows=max_rows.clamp(config.rows,config.total_rows());let (w,h)=config.size_rows(max_rows);let glass=Glass::new(&gfx,((w+PAD*2.)*dpi_scale,(h+PAD*2.)*dpi_scale))?;
        let palette=liquid_palette(&config.theme,config.opacity);
        let style=GlassStyle::new(&gfx,if live{Backdrop::Live}else{Backdrop::Solid},dpi_scale,(0.65,1.),(0.,1.))?;
        glass.style(&style,&palette)?;glass.liquid_rim(dpi_scale)?;glass.set_anchor(0.,0.)?;
        let c=&gfx.compositor;let viewport=c.CreateContainerVisual()?;
        viewport.SetOffset(Vector3{X:(PAD+22.)*dpi_scale,Y:(PAD+46.)*dpi_scale,Z:0.})?;
        viewport.SetSize(Vector2{X:config.columns as f32*config.step()*dpi_scale,Y:config.rows as f32*config.step()*dpi_scale})?;
        viewport.SetClip(&c.CreateInsetClip()?)?;
        let scrolling=c.CreateContainerVisual()?;scrolling.SetSize(Vector2{X:config.columns as f32*config.step()*dpi_scale,Y:config.total_rows() as f32*config.step()*dpi_scale})?;
        let scroll_props=c.CreatePropertySet()?;scroll_props.InsertScalar(h!("position"),0.)?;
        let expr=c.CreateExpressionAnimationWithExpression(h!("Vector3(0,-s.position,0)"))?;expr.SetReferenceParameter(h!("s"),&scroll_props)?;scrolling.StartAnimation(h!("Offset"),&expr)?;
        viewport.Children()?.InsertAtTop(&scrolling)?;glass.content.Children()?.InsertAtTop(&viewport)?;
        let header=gfx.layer()?;glass.content.Children()?.InsertAtTop(&header.visual)?;
        let mut tiles=Vec::new();
        for (n,i) in config.items.iter().enumerate(){
            let r=config.tile(n);let art=load_art(base,i).map_err(Error::from)?;let layer=gfx.layer()?;
            let d=config.icon_size;let circle=config.icon_style=="Circle";
            layer.paint(r.w,r.h,dpi_scale,|p|{
                let b=rect((r.w-d)/2.,0.,d,d);
                if circle {
                    p.fill_gradient(b,d/2.,&[(0.,palette.raised),(1.,palette.card)],false);
                    if let Some(a)=&art{p.image(a,b.inset(0.8,0.8),(d-1.6)/2.,1.)}else{
                        p.text(&i.name.chars().next().unwrap_or('?').to_string(),b,text(d*0.42,600,Align::Center,palette.text));
                    }
                    p.stroke(b,d/2.,1.0,Color::WHITE.alpha(0.82));
                }else if let Some(a)=&art{p.image_fit(a,b,1.)}else{
                    p.text(&i.name.chars().next().unwrap_or('?').to_string(),b,text(d*0.42,600,Align::Center,palette.text));
                }
                if palette.dark{p.text(&i.name,rect(0.,d+4.,r.w,18.),text(10.,500,Align::Center,Color::BLACK.alpha(0.86)));}
                p.text(&i.name,rect(0.,d+3.,r.w,18.),text(10.,500,Align::Center,palette.text));
            })?;
            // Prepaint the highlight once. Scale and opacity are GPU
            // composition expressions driven by the original Smooth spring.
            // Anchor at the top of the tile so the first row never clips.
            let visual=c.CreateContainerVisual()?;
            visual.SetSize(Vector2{X:r.w*dpi_scale,Y:r.h*dpi_scale})?;
            visual.SetOffset(Vector3{X:(r.x-PAD-22.)*dpi_scale,Y:(r.y-PAD-46.)*dpi_scale,Z:0.})?;
            visual.SetCenterPoint(Vector3{X:r.w/2.*dpi_scale,Y:0.,Z:0.})?;
            visual.Children()?.InsertAtTop(&layer.visual)?;
            let glow=gfx.layer()?;
            glow.paint(r.w,r.h,dpi_scale,|p|{
                let b=rect((r.w-d)/2.,0.,d,d);
                let radius=if circle{d/2.}else{5.};
                p.fill_gradient(b,radius,&[(0.,Color::WHITE.alpha(0.14)),(1.,Color::WHITE.alpha(0.02))],false);
                p.fill_gradient(rect(0.,d+2.,r.w,20.),5.,&[(0.,Color::WHITE.alpha(0.20)),(1.,Color::WHITE.alpha(0.08))],false);
                if circle {p.stroke(b.inset(0.65,0.65),radius-0.65,1.3,Color::WHITE.alpha(0.88));}
            })?;
            visual.Children()?.InsertAtTop(&glow.visual)?;
            let props=c.CreatePropertySet()?;props.InsertScalar(h!("amount"),0.)?;props.InsertScalar(h!("selected"),0.)?;
            let magnify=c.CreateExpressionAnimationWithExpression(h!("Vector3(1+0.06*h.amount,1+0.06*h.amount,1)"))?;
            magnify.SetReferenceParameter(h!("h"),&props)?;
            visual.StartAnimation(h!("Scale"),&magnify)?;
            let shine=c.CreateExpressionAnimationWithExpression(h!("Clamp(Max(h.amount,h.selected),0,1)"))?;
            shine.SetReferenceParameter(h!("h"),&props)?;
            glow.visual.StartAnimation(h!("Opacity"),&shine)?;
            visual.SetOpacity(if n<config.visible(){1.}else{0.})?;
            scrolling.Children()?.InsertAtTop(&visual)?;
            tiles.push(TileVisual{visual,props,amount:Animated::new(0.)});
        }
        let mut scene=Self{config,glass,open:false,motion,palette,tiles,header,hovered:None,selected:None,dpi_scale,max_rows,capacity_rows:max_rows,viewport,scroll_props,scroll_anim:Animated::new(0.),_target:None,wallpaper:None};
        scene.update_header()?;scene.glass.move_to(scene.shape(false),None)?;scene.glass.show()?;Ok(scene)
    }
    pub fn size(&self)->(f32,f32){let(w,h)=self.config.size_rows(self.capacity_rows);((w+PAD*2.)*self.dpi_scale,(h+PAD*2.)*self.dpi_scale)}
    fn fit_rows(&mut self,rows:usize)->Result<()> {
        let rows=rows.clamp(self.config.rows,self.capacity_rows);
        if self.max_rows==rows{return Ok(());}
        self.max_rows=rows;
        if self.open {
            self.set_hover(None)?;
            self.viewport.SetSize(Vector2{X:self.config.columns as f32*self.config.step()*self.dpi_scale,Y:rows as f32*self.config.step()*self.dpi_scale})?;
            let max=(self.config.total_rows()-rows) as f32*self.config.step()*self.dpi_scale;
            let current=self.scroll_anim.target().clamp(0.,max);
            drive(&self.viewport.Compositor()?,&self.scroll_props,h!("position"),&mut self.scroll_anim,current,None,Instant::now())?;
            self.glass.move_to(self.shape(true),self.motion.panel())?;
        }
        Ok(())
    }
    fn shape(&self,open:bool)->Shape{let(w,h)=self.config.size_rows(if open{self.max_rows}else{self.config.rows});Shape{rect:rect(PAD*self.dpi_scale,PAD*self.dpi_scale,w*self.dpi_scale,h*self.dpi_scale),radius:34.*self.dpi_scale}}
    fn update_header(&mut self)->Result<()>{
        let(w,_)=self.config.size(false);let name=&self.config.name;let p=self.palette;
        // The title is the only folder chrome. No count, instruction or
        // scrolling subtitle; the folder itself is the affordance.
        self.header.paint(w-44.,24.,self.dpi_scale,|draw|{
            if p.dark{draw.text(name,rect(0.,1.,w-44.,22.),text(14.,600,Align::Left,Color::BLACK.alpha(0.88)));}
            draw.text(name,rect(0.,0.,w-44.,22.),text(14.,600,Align::Left,p.text));
        })?;
        self.header.visual.SetOffset(Vector3{X:(PAD+22.)*self.dpi_scale,Y:(PAD+14.)*self.dpi_scale,Z:0.})
    }
    pub fn toggle(&mut self)->Result<()> {
        self.set_hover(None)?;self.select(None)?;
        self.open=!self.open;
        let c=self.viewport.Compositor()?;
        drive(&c,&self.scroll_props,h!("position"),&mut self.scroll_anim,0.,None,Instant::now())?;
        let rows=if self.open{self.max_rows}else{self.config.rows};
        self.viewport.SetSize(Vector2{X:self.config.columns as f32*self.config.step()*self.dpi_scale,Y:rows as f32*self.config.step()*self.dpi_scale})?;
        self.glass.move_to(self.shape(self.open),if self.open{self.motion.panel()}else{self.motion.retreat()})?;
        for tile in self.tiles.iter().skip(self.config.visible()){
            fade(&tile.visual,None,if self.open{1.}else{0.},if self.open{self.motion.content_in()}else{self.motion.content_out()},Duration::ZERO)?;
        }
        Ok(())
    }
    /// One compositor scalar, retargeted with Smooth's velocity-preserving spring.
    /// A standard wheel detent moves only 0.6 rows, not a full jump. No bounce.
    fn scroll_by(&mut self,rows:f32)->Result<()> {
        if !self.open{return Ok(())}
        let step=self.config.step()*self.dpi_scale;
        let max=(self.config.total_rows()-self.max_rows) as f32*step;
        let next=(self.scroll_anim.target()+rows*step).clamp(0.,max);
        if (next-self.scroll_anim.target()).abs()<0.01{return Ok(())}
        let on=if self.motion.reduced{None}else{Some(Spring::new(14.*match self.motion.speed{Speed::Relaxed=>0.72,Speed::Snappy=>1.4,_=>1.},1.))};
        drive(&self.viewport.Compositor()?,&self.scroll_props,h!("position"),&mut self.scroll_anim,next,on,Instant::now())?;
        Ok(())
    }
    fn set_hover(&mut self, next:Option<usize>)->Result<()> {
        if self.hovered==next{return Ok(())}
        let now=Instant::now();
        if let Some(old)=self.hovered {if let Some(t)=self.tiles.get_mut(old){t.hover(false,self.motion,now)?;}}
        if let Some(i)=next {if let Some(t)=self.tiles.get_mut(i){t.hover(true,self.motion,now)?;}}
        self.hovered=next;
        Ok(())
    }
    fn hover_at(&mut self,x:f32,y:f32)->Result<bool> {
        let next=match self.visible_hit(x,y){Hit::Tile(i)=>Some(i),_=>None};
        self.set_hover(if self.config.hover_effect{next}else{None})?;
        Ok(next.is_some())
    }
    fn visible_hit(&self,x:f32,y:f32)->Hit {
        let sh=self.glass.shape(Instant::now());
        // Don't activate icons that are outside the actual animated glass.
        if !rounded_contains(sh.rect,sh.radius,x,y){return Hit::Outside}
        let (x,y)=(x/self.dpi_scale,y/self.dpi_scale);
        let rows=if self.open{self.max_rows}else{self.config.rows};
        if !rect(PAD+22.,PAD+46.,self.config.columns as f32*self.config.step(),rows as f32*self.config.step()).contains(x,y){return Hit::Background}
        let position=(self.scroll_anim.value(Instant::now())/self.dpi_scale).max(0.);
        self.config.hit_view(x,y+position,self.config.total_rows(),0)
    }
    fn select(&mut self,next:Option<usize>)->Result<()> {
        if self.selected==next{return Ok(())}
        if let Some(i)=self.selected{if let Some(t)=self.tiles.get(i){t.props.InsertScalar(h!("selected"),0.)?;}}
        if let Some(i)=next{if let Some(t)=self.tiles.get(i){t.props.InsertScalar(h!("selected"),1.)?;}}
        self.selected=next;Ok(())
    }
    // Unlike click hit-testing, the entire grid cell is a drop target.
    // Clamp the last partially-filled row to the last item.
    fn drop_index(&self,x:f32,y:f32)->Option<usize>{
        if self.config.items.is_empty()||self.visible_hit(x,y)==Hit::Outside{return None}
        let step=self.config.step();
        let px=x/self.dpi_scale-(PAD+22.);
        let py=y/self.dpi_scale-(PAD+46.);
        let rows=if self.open{self.max_rows}else{self.config.rows};
        if px<0.||py<0.||px>=self.config.columns as f32*step||py>=rows as f32*step{return None}
        let row=((py+self.scroll_anim.value(Instant::now())/self.dpi_scale).max(0.)/step).floor() as usize;
        let index=row*self.config.columns+(px/step).floor() as usize;
        Some(index.min(self.config.items.len()-1))
    }
    fn tile_offset(&self,i:usize,dx:f32,dy:f32)->Result<()> {
        if let Some(tile)=self.tiles.get(i){
            let r=self.config.tile(i);
            tile.visual.SetOffset(Vector3{X:(r.x-PAD-22.)*self.dpi_scale+dx,Y:(r.y-PAD-46.)*self.dpi_scale+dy,Z:0.})?;
        }Ok(())
    }
    fn reorder(&mut self,from:usize,to:usize)->Result<()> {
        if from==to||from>=self.tiles.len()||to>=self.tiles.len(){return Ok(())}
        self.set_hover(None)?;self.select(None)?;
        let item=self.config.items.remove(from);self.config.items.insert(to,item);
        let tile=self.tiles.remove(from);self.tiles.insert(to,tile);
        for (n,t) in self.tiles.iter().enumerate(){
            let r=self.config.tile(n);
            t.visual.SetOffset(Vector3{X:(r.x-PAD-22.)*self.dpi_scale,Y:(r.y-PAD-46.)*self.dpi_scale,Z:0.})?;
            t.visual.StopAnimation(h!("Opacity"))?;
            t.visual.SetOpacity(if self.open||n<self.config.visible(){1.}else{0.})?;
        }
        self.select(Some(to))
    }
    pub fn on_hit(&mut self,x:f32,y:f32,double:bool)->Result<Action>{
        let a=action(self.visible_hit(x,y),double);
        match a{Action::Toggle=>self.toggle()?,Action::Select(i)=>{self.select(Some(i))?;if self.config.hover_effect{self.set_hover(Some(i))?}},_=>{}}
        Ok(a)
    }
}
pub fn self_test(gfx:Rc<Gfx>)->Result<()>{
    let d=std::env::temp_dir().join(format!("glassnest-panel-test-{}",std::process::id()));
    std::fs::create_dir(&d).map_err(Error::from)?;
    let result=(||{
        for theme in ["Graphite","Pearl","Ocean"] {for strength in [0.35,0.85,1.] {let p=liquid_palette(theme,strength);assert!(p.tint.0.a<=0.25 && p.tint.1.a<=0.41);assert!(p.rim.0.a>=0.8);}}
        let b:Vec<u8>=(0..16*16).flat_map(|_|[240,180,100,255]).collect();
        std::fs::write(d.join("icon.bgra"),b).map_err(Error::from)?;
        let cfg=Config{id:"fixture".into(),name:"Fixture apps".into(),columns:3,rows:3,icon_size:40.,opacity:0.85,theme:"Graphite".into(),icon_style:"Circle".into(),motion_style:default_motion_style(),motion_speed:default_motion_speed(),scroll_pace:default_motion_speed(),hover_effect:true,auto_collapse:true,items:(0..11).map(|n|Item{name:format!("App {n}"),key:format!("fixture-{n}"),artwork:Some("icon.bgra".into()),art_width:16,art_height:16}).collect()};
        let mut panel=PanelScene::build(gfx.clone(),cfg.clone(),&d,false,Motion::default(),1.,6)?;
        let a=panel.config.tile(0);
        let mut prefs=cfg.clone();prefs.motion_style="Calm".into();prefs.motion_speed="Relaxed".into();prefs.scroll_pace="Fast".into();
        assert_eq!(prefs.motion_preferences().style,Style::Calm);assert_eq!(prefs.motion_preferences().speed,Speed::Relaxed);assert_eq!(prefs.wheel_rows(),1.);
        prefs.motion_speed="Off".into();assert!(prefs.motion_preferences().reduced);
        panel.config.hover_effect=false;assert!(panel.hover_at(a.cx(),a.y+20.)?);assert_eq!(panel.hovered,None);panel.config.hover_effect=true;
        println!("PASS: motion style/speed, reduced motion, scroll pace and hover preferences");
        assert!(panel.hover_at(a.cx(),a.y+20.)?);assert_eq!(panel.hovered,Some(0));
        assert_eq!(panel.tiles[0].amount.target(),1.);
        let second=panel.config.tile(1);assert!(panel.hover_at(second.cx(),second.y+20.)?);
        assert_eq!(panel.tiles[0].amount.target(),0.);assert_eq!(panel.tiles[1].amount.target(),1.);
        assert!(!panel.hover_at(PAD+50.,PAD+20.)?);assert_eq!(panel.hovered,None);assert_eq!(panel.tiles[1].amount.target(),0.);
        println!("PASS: hover uses real icon hit targets; previous tile settles and background clears");
        let work=RECT{left:0,top:0,right:1366,bottom:728};
        let sh=panel.shape(false);let (px,py)=clamp_origin(9999,9999,work,sh);
        assert!(px as f32+sh.rect.right()<=work.right as f32&&py as f32+sh.rect.bottom()<=work.bottom as f32);
        assert_eq!(clamp_origin(180,120,work,sh),(180,120));
        assert_eq!(clamp_origin(-50,-50,work,sh),(0,0));
        println!("PASS: free desktop placement stays within visible work area");
        assert_eq!(restore_origin(1200,530,work,sh,1.),(1200,530),"appearance edits must not move a reachable saved title");
        assert_eq!(restore_origin(180,120,work,sh,1.),(180,120));
        assert_eq!(restore_origin(3000,3000,work,sh,1.),clamp_origin(3000,3000,work,sh),"entirely offscreen title recovery");
        assert_eq!(rows_at_top(&panel.config,1.,work,work.top),panel.config.total_rows().min(6));
        assert_eq!(rows_at_top(&panel.config,1.,work,550),panel.config.rows,"near bottom keeps compact rows and scrolls");
        let stable=panel.shape(false);panel.fit_rows(panel.config.rows)?;
        assert_eq!(panel.shape(false),stable,"viewport fitting must not move compact origin");
        panel.fit_rows(panel.capacity_rows)?;
        println!("PASS: stable saved origin through appearance edits; adaptive expansion preserves anchor");
        assert_eq!(panel.config.hit(a.x+1.,a.y+1.,false),Hit::Background,"spacing must expand, not select");
        assert_eq!(panel.config.hit(a.cx(),a.y+panel.config.icon_size+1.,false),Hit::Background,"gap below icon must expand");
        assert_eq!(panel.visible_hit(PAD+1.,PAD+1.),Hit::Outside,"rounded corner must not activate");
        assert_eq!(panel.on_hit(a.cx(),a.cy(),false)?,Action::Select(0));assert!(!panel.open);
        assert_eq!(panel.selected,Some(0));panel.hover_at(PAD+50.,PAD+20.)?;assert_eq!(panel.selected,Some(0),"selection persists on mouse leave");
        let initial=panel.config.items[0].key.clone();let target=panel.config.tile(2);
        assert_eq!(panel.drop_index(target.x+1.,target.y+1.),Some(2),"whole grid cell accepts drop");
        let origin=panel.shape(false).rect;panel.reorder(0,2)?;
        assert_eq!(panel.config.items[2].key,initial);assert_eq!(panel.selected,Some(2));assert!(!panel.open);
        let restored=panel.shape(false).rect;assert_eq!((origin.x,origin.y,origin.w,origin.h),(restored.x,restored.y,restored.w,restored.h));
        panel.reorder(2,0)?;assert_eq!(panel.config.items[0].key,initial);
        println!("PASS: persistent selection, whole-cell drag reorder, unchanged folder bounds");
        assert_eq!(panel.on_hit(a.cx(),a.cy(),true)?,Action::Launch(0));assert!(!panel.open);
        let extra=panel.config.tile(9);assert_ne!(panel.config.hit(extra.cx(),extra.cy(),false),Hit::Tile(9));
        assert_eq!(panel.on_hit(PAD+50.,PAD+20.,false)?,Action::Toggle);assert!(panel.open);
        assert_eq!(panel.config.hit(extra.cx(),extra.cy(),true),Hit::Tile(9));
        assert_eq!(panel.visible_hit(extra.cx(),extra.cy()),Hit::Outside,"unrevealed row cannot launch during expansion");
        let old=panel.glass.shape(Instant::now());panel.toggle()?;let new=panel.glass.shape(Instant::now());
        assert!((old.rect.h-new.rect.h).abs()<1.0);
        for scale in [1.25,1.5,2.] {let mut scaled=PanelScene::build(gfx.clone(),cfg.clone(),&d,false,Motion::default(),scale,6)?;
            let tile=scaled.config.tile(0);assert_eq!(scaled.on_hit(tile.cx()*scale,tile.cy()*scale,false)?,Action::Select(0));
            assert_eq!(scaled.on_hit(tile.cx()*scale,tile.cy()*scale,true)?,Action::Launch(0));
            assert_eq!(scaled.on_hit((PAD+50.)*scale,(PAD+20.)*scale,false)?,Action::Toggle);
            assert_eq!(scaled.glass.target().rect.h,scaled.config.size(true).1*scale);
        }
        let mut big=cfg.clone();big.columns=2;big.rows=2;big.theme="Pearl".into();big.items=(0..20).map(|i|Item{name:format!("App {i}"),key:format!("big-{i}"),artwork:Some("icon.bgra".into()),art_width:16,art_height:16}).collect();
        let mut large=PanelScene::build(gfx.clone(),big,&d,false,Motion{reduced:true,..Motion::default()},1.,5)?;
        let t=large.config.tile(0);assert_eq!(large.visible_hit(t.cx(),t.cy()),Hit::Tile(0));
        large.toggle()?;assert_eq!(large.max_rows,5);assert!(large.size().1<600.);large.scroll_by(100.)?;assert!((large.scroll_anim.target()-5.*large.config.step()).abs()<0.01);
        assert_eq!(large.visible_hit(t.cx(),t.cy()),Hit::Tile(10));let last=large.config.tile(9);assert_eq!(large.visible_hit(last.cx(),last.cy()),Hit::Tile(19));
        large.toggle()?;assert_eq!(large.scroll_anim.target(),0.);assert_eq!(large.visible_hit(t.cx(),t.cy()),Hit::Tile(0));
        let mut spring=Animated::new(0.);let now=Instant::now();spring.go(now,39.6,Some(Spring::new(14.,1.)));let mid=now+Duration::from_millis(150);let before=spring.value(mid);assert!(before>0.&&before<39.6);spring.go(mid,0.,Some(Spring::new(14.,1.)));assert!((spring.value(mid)-before).abs()<0.01);
        println!("PASS: calm scroll spring continuous, retargeting keeps position");
        println!("PASS: large 20-item folder scrolls to last item and collapses to original four");
        println!("PASS: 100/125/150/200% scale geometry and click targets");
        println!("PASS: real Smooth panel with configured 11 BGRA icons; single/double-click separation, compact overflow hidden, expansion and reversal");
        Ok(())
    })();
    let _=std::fs::remove_file(d.join("icon.bgra"));let _=std::fs::remove_dir(&d);
    result
}


// Native panel host. The manager owns launching and persistence; only typed
// events referencing the current configured keys cross this boundary.
use serde_json::json;
use std::io::Write;
use windows::Win32::{Foundation::{HWND,WPARAM,LPARAM,LRESULT,POINT,RECT,HINSTANCE}, Graphics::Gdi::{ScreenToClient,ClientToScreen}, System::{LibraryLoader::GetModuleHandleW,WinRT::Composition::ICompositorDesktopInterop}, UI::{WindowsAndMessaging::*,Input::KeyboardAndMouse::{SetCapture,ReleaseCapture,GetAsyncKeyState,VK_LBUTTON,VK_RBUTTON,TrackMouseEvent,TRACKMOUSEEVENT,TME_LEAVE}}};
use windows::core::PCWSTR;
use windows_numerics::Vector2;
use std::cell::RefCell;
struct NativeHost {
    panel:PanelScene, desktop:bool, manager_pid:u32, press:Option<(Hit,POINT,RECT)>, moved:bool, suppress_up:bool, tracking_leave:bool
}
thread_local!{static HOST:RefCell<Option<NativeHost>>=const{RefCell::new(None)};}
fn emit(value:serde_json::Value){println!("{}",value);let _=std::io::stdout().flush();}
fn xy(lp:LPARAM)->(f32,f32){((lp.0 as i16) as f32,((lp.0>>16) as i16) as f32)}
fn rounded_contains(r:Rect,radius:f32,x:f32,y:f32)->bool{
    if !r.contains(x,y){return false;} let radius=radius.min(r.w/2.).min(r.h/2.);
    let dx=(x-(r.x+radius).max(x.min(r.right()-radius))).abs();
    let dy=(y-(r.y+radius).max(y.min(r.bottom()-radius))).abs();
    dx*dx+dy*dy<=radius*radius
}
const OUTSIDE_TIMER:usize=71;
const DESKTOP_TIMER:usize=72;
const DESKTOP_POLL_MS:u32=900;
const PANEL_CLASS:PCWSTR=w!("GlassNestNativeFolderPanel");

// Anchor above Explorer's desktop icon host, not at the top or below its
// wallpaper. Keep this an ordinary top-level window owned by our own process:
// no cross-process parenting, Explorer injection or keyboard hooks.
fn icon_host(shell:HWND)->HWND {
    if shell.is_invalid(){return shell;}
    if unsafe{FindWindowExW(Some(shell),None,w!("SHELLDLL_DefView"),PCWSTR::null())}.is_ok(){return shell;}
    // Some Explorer versions move DefView into a WorkerW. Only accept a
    // visible WorkerW from the shell process, never an arbitrary third party.
    let mut shell_pid=0;
    unsafe{GetWindowThreadProcessId(shell,Some(&mut shell_pid));}
    if shell_pid==0{return shell;}
    let mut after=None;
    for _ in 0..128 {
        let Ok(candidate)= (unsafe{FindWindowExW(None,after,w!("WorkerW"),PCWSTR::null())}) else {break;};
        let mut pid=0;
        unsafe{GetWindowThreadProcessId(candidate,Some(&mut pid));}
        if pid==shell_pid&&unsafe{IsWindowVisible(candidate)}.as_bool()
            &&unsafe{FindWindowExW(Some(candidate),None,w!("SHELLDLL_DefView"),PCWSTR::null())}.is_ok(){return candidate;}
        after=Some(candidate);
    }
    shell
}
fn is_folder_panel(hwnd:HWND)->bool {
    let mut class=[0u16;64];
    let len=unsafe{GetClassNameW(hwnd,&mut class)};
    len>0&&String::from_utf16_lossy(&class[..len as usize])=="GlassNestNativeFolderPanel"
}
fn desktop_insertion(hwnd:HWND)->Option<HWND> {
    let shell=unsafe{GetShellWindow()};
    if shell.is_invalid(){return Some(HWND_BOTTOM);}
    let desktop=icon_host(shell);
    let previous=unsafe{GetWindow(desktop,GW_HWNDPREV)}.ok();
    // Multiple folders share one band. Ignore hidden and minimized windows.
    // If already in that band, don't perturb z-order or swap panel siblings.
    let mut scan=previous;
    for _ in 0..1024 {
        let Some(window)=scan else {break;};
        if window==hwnd {
            let ex=unsafe{GetWindowLongPtrW(hwnd,GWL_EXSTYLE)};
            if ex&WS_EX_TOPMOST.0 as isize==0{return None;}
            break;
        }
        if unsafe{IsWindowVisible(window)}.as_bool()&&!unsafe{IsIconic(window)}.as_bool()&&!is_folder_panel(window){break;}
        scan=unsafe{GetWindow(window,GW_HWNDPREV)}.ok();
    }
    // Do not insert behind a topmost neighbour (which can inherit its
    // topmost band). HWND_TOP is safe for an already normal window only
    // when the desktop heads that band; otherwise demote a topmost window.
    let topmost=unsafe{GetWindowLongPtrW(hwnd,GWL_EXSTYLE)}&WS_EX_TOPMOST.0 as isize!=0;
    Some(previous.filter(|window|*window!=hwnd&&unsafe{GetWindowLongPtrW(*window,GWL_EXSTYLE)}&WS_EX_TOPMOST.0 as isize==0).unwrap_or(if topmost{HWND_NOTOPMOST}else{HWND_TOP}))
}
fn keep_on_desktop(hwnd:HWND) {
    if !unsafe{IsWindowVisible(hwnd)}.as_bool()||unsafe{IsIconic(hwnd)}.as_bool(){return;}
    if let Some(after)=desktop_insertion(hwnd){
        let _=unsafe{SetWindowPos(hwnd,Some(after),0,0,0,0,SWP_NOMOVE|SWP_NOSIZE|SWP_NOACTIVATE|SWP_NOOWNERZORDER)};
    }
}

const WM_ICON_MOUSELEAVE:u32=0x02a3;
// The saved coordinates are the native window origin. Keep the actual rounded
// glass within the work area, while allowing the invisible compositor margin.
// Match the manager's existing primary work-area persistence policy.
fn clamp_origin(x:i32,y:i32,work:RECT,shape:Shape)->(i32,i32) {
    let max_x=(work.right as f32-shape.rect.right()).floor() as i32;
    let max_y=(work.bottom as f32-shape.rect.bottom()).floor() as i32;
    (x.clamp(work.left,max_x.max(work.left)),y.clamp(work.top,max_y.max(work.top)))
}
fn desktop_work_area()->RECT {
    let mut work=RECT::default();
    if unsafe{SystemParametersInfoW(SPI_GETWORKAREA,0,Some((&mut work as *mut RECT).cast()),SYSTEM_PARAMETERS_INFO_UPDATE_FLAGS(0))}.is_ok(){work}
    else {RECT{left:0,top:0,right:unsafe{GetSystemMetrics(SM_CXSCREEN)},bottom:unsafe{GetSystemMetrics(SM_CYSCREEN)}}}
}
fn work_origin(x:i32,y:i32,shape:Shape)->(i32,i32) {clamp_origin(x,y,desktop_work_area(),shape)}
// The saved origin is authoritative, even if an appearance edit changes the
// folder size. Recover from a disconnected/resized screen only if the title
// area is completely inaccessible; this recovery is not persisted as a move.
fn restore_origin(x:i32,y:i32,work:RECT,shape:Shape,dpi:f32)->(i32,i32) {
    let title_left=x as f32+shape.rect.x;
    let title_right=x as f32+shape.rect.right();
    let title_top=y as f32+shape.rect.y;
    let title_bottom=title_top+38.*dpi;
    if title_left>=work.right as f32||title_right<=work.left as f32||title_top>=work.bottom as f32||title_bottom<=work.top as f32 {
        clamp_origin(x,y,work,shape)
    } else {(x,y)}
}
// The panel always grows from its fixed top-left origin. Near the bottom,
// expose only the rows that fit and scroll the remainder instead of moving
// the desktop folder. The backing surface has the maximum screen capacity.
fn rows_at_top(c:&Config,dpi:f32,work:RECT,top:i32)->usize {
    let available=((work.bottom-top) as f32/dpi-PAD-68.).max(0.);
    ((available/c.step()) as usize).clamp(c.rows,c.total_rows().min(6))
}
fn fit_rows_at_window(hwnd:HWND,h:&mut NativeHost) {
    let mut r=RECT::default();
    if unsafe{GetWindowRect(hwnd,&mut r)}.is_ok() {
        let rows=rows_at_top(&h.panel.config,h.panel.dpi_scale,desktop_work_area(),r.top);
        let _=h.panel.fit_rows(rows);
    }
}
fn cursor_for_icon(icon:bool) {
    if let Ok(cursor)=unsafe{LoadCursorW(None,if icon{IDC_HAND}else{IDC_ARROW})} {
        unsafe{SetCursor(Some(cursor));}
    }
}
fn dismiss(hwnd:HWND,h:&mut NativeHost){
    if h.panel.open {let _=h.panel.toggle();}
    let _=unsafe{KillTimer(Some(hwnd),OUTSIDE_TIMER)};
}
fn handle_action(hwnd:HWND,h:&mut NativeHost,x:f32,y:f32,double:bool){
    if h.desktop&&!h.panel.open&&!double&&h.panel.visible_hit(x,y)==Hit::Background{fit_rows_at_window(hwnd,h);}
    if let Ok(a)=h.panel.on_hit(x,y,double){
        if a==Action::Toggle {
            if h.panel.open&&h.panel.config.auto_collapse {unsafe{SetTimer(Some(hwnd),OUTSIDE_TIMER,33,None)};}else{let _=unsafe{KillTimer(Some(hwnd),OUTSIDE_TIMER)};}
        }
        if let Action::Launch(i)=a {
            if let Some(item)=h.panel.config.items.get(i){emit(json!({"kind":"launch","key":item.key}));}
        }
    }
}
unsafe extern "system" fn host_proc(hwnd:HWND,msg:u32,wp:WPARAM,lp:LPARAM)->LRESULT{
    let (x,y)=xy(lp);
    match msg {
        WM_NCHITTEST=>{
            let hit=HOST.with(|s|{let Ok(state)=s.try_borrow()else{return None};let Some(h)=state.as_ref()else{return None};
                if !h.desktop{return None}
                let mut at=POINT{x:x as i32,y:y as i32};if !unsafe{ScreenToClient(hwnd,&mut at)}.as_bool(){return None}
                let sh=h.panel.glass.shape(Instant::now());
                Some(if rounded_contains(sh.rect,sh.radius,at.x as f32,at.y as f32){HTCLIENT}else{HTTRANSPARENT as u32})
            });
            hit.map(|v|LRESULT(v as i32 as isize)).unwrap_or_else(||unsafe{DefWindowProcW(hwnd,msg,wp,lp)})
        },
        // A desktop folder may be clicked or dragged without taking focus
        // away from another application. Never make it a topmost window.
        WM_MOUSEACTIVATE=>{
            let desktop=HOST.with(|s|s.try_borrow().ok().and_then(|v|v.as_ref().map(|h|h.desktop)).unwrap_or(false));
            if desktop{LRESULT(MA_NOACTIVATE as isize)}else{unsafe{DefWindowProcW(hwnd,msg,wp,lp)}}
        },
        WM_SETCURSOR if (lp.0&0xffff)==HTCLIENT as isize=>{
            let hand=HOST.with(|s|if let Ok(state)=s.try_borrow(){if let Some(h)=state.as_ref(){
                let mut pt=POINT::default();
                if unsafe{GetCursorPos(&mut pt)}.is_ok()&&unsafe{ScreenToClient(hwnd,&mut pt)}.as_bool(){
                    return matches!(h.panel.visible_hit(pt.x as f32,pt.y as f32),Hit::Tile(_))
                }
            }false}else{false});
            cursor_for_icon(hand);LRESULT(1)
        },
        WM_ICON_MOUSELEAVE=>{
            HOST.with(|s|if let Ok(mut state)=s.try_borrow_mut(){if let Some(h)=state.as_mut(){h.tracking_leave=false;let _=h.panel.set_hover(None);}});
            LRESULT(0)
        },
        WM_ACTIVATE=>{
            if (wp.0&0xffff)==WA_INACTIVE as usize{HOST.with(|s|if let Ok(mut state)=s.try_borrow_mut(){if let Some(h)=state.as_mut(){if h.panel.config.auto_collapse{dismiss(hwnd,h)}}});}
            unsafe{DefWindowProcW(hwnd,msg,wp,lp)}
        },
        WM_TIMER if wp.0==DESKTOP_TIMER=>{
            // Cheap repair for Explorer z-order changes, e.g. returning to
            // the desktop. Never raises the folder over another app.
            keep_on_desktop(hwnd);LRESULT(0)
        },
        WM_TIMER if wp.0==OUTSIDE_TIMER=>{
            // Only while open: observe a button's current state and pointer
            // position to dismiss on a non-activating desktop/taskbar click.
            // No input hook, no recording, and the actual outside click passes through.
            HOST.with(|s|if let Ok(mut state)=s.try_borrow_mut(){if let Some(h)=state.as_mut(){
                if !h.panel.open||!h.panel.config.auto_collapse{let _=unsafe{KillTimer(Some(hwnd),OUTSIDE_TIMER)};return}
                if h.press.is_some(){return}
                let down=unsafe{GetAsyncKeyState(VK_LBUTTON.0 as i32)<0||GetAsyncKeyState(VK_RBUTTON.0 as i32)<0};
                if down{let mut pt=POINT::default();if unsafe{GetCursorPos(&mut pt)}.is_ok()&&unsafe{ScreenToClient(hwnd,&mut pt)}.as_bool(){
                    let sh=h.panel.glass.shape(Instant::now());if !rounded_contains(sh.rect,sh.radius,pt.x as f32,pt.y as f32){dismiss(hwnd,h);}
                }}
            }});LRESULT(0)
        },
        WM_LBUTTONDOWN=>{
            HOST.with(|s|if let Some(h)=s.borrow_mut().as_mut(){
                let hit=h.panel.visible_hit(x,y);if hit==Hit::Outside{if h.panel.open&&h.panel.config.auto_collapse{dismiss(hwnd,h);}return}let mut pt=POINT::default();let mut wr=RECT::default();
                if unsafe{GetCursorPos(&mut pt)}.is_ok()&&unsafe{GetWindowRect(hwnd,&mut wr)}.is_ok(){h.press=Some((hit,pt,wr));h.moved=false;unsafe{SetCapture(hwnd)};}
            });LRESULT(0)
        },
        WM_MOUSEMOVE=>{
            HOST.with(|s|if let Some(h)=s.borrow_mut().as_mut(){
            if !h.tracking_leave {
                let mut track=TRACKMOUSEEVENT{cbSize:std::mem::size_of::<TRACKMOUSEEVENT>() as u32,dwFlags:TME_LEAVE,hwndTrack:hwnd,dwHoverTime:0};
                h.tracking_leave=unsafe{TrackMouseEvent(&mut track)}.is_ok();
            }
            if let Ok(hand)=h.panel.hover_at(x,y){cursor_for_icon(hand);}
            if let Some((hit,pt,wr))=h.press.as_ref(){
                let mut now=POINT::default();if unsafe{GetCursorPos(&mut now)}.is_ok(){let(dx,dy)=(now.x-pt.x,now.y-pt.y);
                    if dx.abs()>=unsafe{GetSystemMetrics(SM_CXDRAG)}.max(1)||dy.abs()>=unsafe{GetSystemMetrics(SM_CYDRAG)}.max(1) {h.moved=true;let _=h.panel.set_hover(None);}
                    if h.moved {if let Hit::Tile(i)=*hit{let _=h.panel.tile_offset(i,dx as f32,dy as f32);}}
                    if h.moved&&*hit==Hit::Background{
                        let (left,top)=work_origin(wr.left+dx,wr.top+dy,h.panel.shape(false));
                        let _=unsafe{SetWindowPos(hwnd,None,left,top,0,0,SWP_NOSIZE|SWP_NOZORDER|SWP_NOACTIVATE)};
                    }
                }
            }});LRESULT(0)
        },
        WM_LBUTTONDBLCLK=>{
            HOST.with(|s|if let Some(h)=s.borrow_mut().as_mut(){h.suppress_up=true;h.press=None;if let Hit::Tile(i)=h.panel.visible_hit(x,y){if h.panel.selected==Some(i){handle_action(hwnd,h,x,y,true)}else{let _=h.panel.select(Some(i));}}});
            LRESULT(0)
        },
        WM_LBUTTONUP=>{
            HOST.with(|s|if let Some(h)=s.borrow_mut().as_mut(){
                if h.suppress_up{h.suppress_up=false;h.press=None;return}
                let source=h.press.take();let moved=h.moved;h.moved=false;
                if moved {
                    if let Some((hit,_,_))=source {match hit{
                        Hit::Background=>{
                            if h.desktop{fit_rows_at_window(hwnd,h);}
                            if let Some(w)=&h.panel.wallpaper{let _=w.paint(hwnd);}
                            let mut r=RECT::default();
                            if unsafe{GetWindowRect(hwnd,&mut r)}.is_ok(){
                                emit(json!({"kind":"move","left":r.left as f64/h.panel.dpi_scale as f64,"top":r.top as f64/h.panel.dpi_scale as f64}));
                            }
                        },
                        Hit::Tile(from)=>{
                            let _=h.panel.tile_offset(from,0.,0.);
                            if let Some(to)=h.panel.drop_index(x,y){if from!=to{
                                let key=h.panel.config.items[from].key.clone();
                                if h.panel.reorder(from,to).is_ok(){emit(json!({"kind":"reorder","key":key,"to":to}));}
                            }}
                        },
                        _=>{}
                    }}
                } else if let Some((hit,_,_))=source {if hit==h.panel.visible_hit(x,y){handle_action(hwnd,h,x,y,false);}}
            });
            let _=unsafe{ReleaseCapture()};
            LRESULT(0)
        },
        WM_CANCELMODE|WM_CAPTURECHANGED=>{
            HOST.with(|s|if let Ok(mut state)=s.try_borrow_mut(){if let Some(h)=state.as_mut(){
                if h.moved {
                    if let Some((hit,_,origin))=h.press.take(){match hit{
                        Hit::Background=>{let _=unsafe{SetWindowPos(hwnd,None,origin.left,origin.top,0,0,SWP_NOSIZE|SWP_NOZORDER|SWP_NOACTIVATE)};},
                        Hit::Tile(i)=>{let _=h.panel.tile_offset(i,0.,0.);},
                        _=>{}
                    }}
                }
                h.press=None;h.moved=false;h.suppress_up=false;let _=h.panel.set_hover(None);
            }});
            if msg==WM_CANCELMODE{let _=unsafe{ReleaseCapture()};}
            LRESULT(0)
        },
        WM_EXITSIZEMOVE=>{HOST.with(|s|{if let Some(h)=s.borrow().as_ref(){if let Some(w)=&h.panel.wallpaper{let _=w.paint(hwnd);}}});LRESULT(0)},
        WM_MOUSEWHEEL=>{let delta=((wp.0>>16) as i16) as isize;HOST.with(|s|if let Some(h)=s.borrow_mut().as_mut(){let rows=h.panel.config.wheel_rows();let _=h.panel.scroll_by(-(delta as f32/120.).clamp(-2.,2.)*rows);});LRESULT(0)},
        WM_KEYDOWN=>{if wp.0==0x1b{HOST.with(|s|if let Some(h)=s.borrow_mut().as_mut(){dismiss(hwnd,h)});LRESULT(0)}else if wp.0==0x21||wp.0==0x22{HOST.with(|s|if let Some(h)=s.borrow_mut().as_mut(){let count=(h.panel.max_rows.saturating_sub(1)).max(1) as f32;let _=h.panel.scroll_by(if wp.0==0x21{-count}else{count});});LRESULT(0)}else{unsafe{DefWindowProcW(hwnd,msg,wp,lp)}}},
        WM_RBUTTONUP=>{
            HOST.with(|s|if let Some(h)=s.borrow_mut().as_mut(){
                if h.press.is_some(){return}
                match h.panel.visible_hit(x,y){
                    Hit::Tile(i)=>{
                        let _=h.panel.select(Some(i));
                        // The right-click is real user input in this process. Hand
                        // foreground permission to our exact manager for the popup.
                        // Never grant ASFW_ANY or change the panel's desktop anchor.
                        if h.manager_pid!=0{
                            if unsafe{AllowSetForegroundWindow(h.manager_pid)}.is_err(){
                                let _=unsafe{SetForegroundWindow(hwnd)};
                                let _=unsafe{AllowSetForegroundWindow(h.manager_pid)};
                            }
                        }
                        if let Some(item)=h.panel.config.items.get(i){emit(json!({"kind":"context","key":item.key}));}
                    },
                    Hit::Background=>{let _=h.panel.select(None);emit(json!({"kind":"edit"}));},
                    Hit::Outside=>{}
                }
            });LRESULT(0)
        },
        WM_ERASEBKGND=>LRESULT(1),
        WM_DESTROY=>{let _=unsafe{KillTimer(Some(hwnd),OUTSIDE_TIMER)};let _=unsafe{KillTimer(Some(hwnd),DESKTOP_TIMER)};unsafe{PostQuitMessage(0)};LRESULT(0)},
        _=>unsafe{DefWindowProcW(hwnd,msg,wp,lp)}
    }
}
#[derive(Deserialize)]
#[serde(rename_all="camelCase")]
struct LaunchConfig{#[serde(flatten)] panel:Config,#[serde(default)] manager_pid:u32,#[serde(default="default_left")] left:f64,#[serde(default="default_top")] top:f64}
fn default_left()->f64{60.} fn default_top()->f64{80.}
pub fn run_config(gfx:Rc<Gfx>,path:&Path,desktop:bool)->Result<()>{
    let bytes=std::fs::read(path).map_err(Error::from)?;
    let cfg:LaunchConfig=serde_json::from_slice(&bytes).map_err(|e|Error::new(windows::Win32::Foundation::E_INVALIDARG,e.to_string()))?;
    let base=path.parent().ok_or_else(||Error::new(windows::Win32::Foundation::E_INVALIDARG,"No artwork directory"))?;
    let dpi_scale=(unsafe{windows::Win32::UI::HiDpi::GetDpiForSystem()} as f32/96.).clamp(1.,4.);
    let mut motion=cfg.panel.motion_preferences(); let mut animations=windows::core::BOOL(1);
    if unsafe{SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION,0,Some((&mut animations as *mut windows::core::BOOL).cast()),SYSTEM_PARAMETERS_INFO_UPDATE_FLAGS(0))}.is_ok(){motion.reduced=motion.reduced||!animations.as_bool();}
    let work=desktop_work_area();
    let capacity=rows_at_top(&cfg.panel,dpi_scale,work,work.top+(PAD*dpi_scale).ceil() as i32);
    let mut panel=PanelScene::build(gfx.clone(),cfg.panel,base,true,motion,dpi_scale,capacity)?;
    let(w,h)=panel.size();
    // Do not let an oversized test window cover the entire desktop. Large
    // folders retain the WPF renderer until native scrolling is implemented.
    let maxw=unsafe{GetSystemMetrics(SM_CXSCREEN)};let maxh=unsafe{GetSystemMetrics(SM_CYSCREEN)};
    if w as i32>=maxw||h as i32>=maxh{return Err(Error::new(windows::Win32::Foundation::E_INVALIDARG,"Panel exceeds native work area"))}
    let module=unsafe{GetModuleHandleW(None)?};let instance=HINSTANCE(module.0);
    let class=PANEL_CLASS;
    let wc=WNDCLASSW{hInstance:instance,lpszClassName:class,lpfnWndProc:Some(host_proc),style:CS_DBLCLKS,hCursor:unsafe{LoadCursorW(None,IDC_ARROW)?},..Default::default()};
    unsafe{if RegisterClassW(&wc)==0{return Err(Error::from_thread());}}
    let title:Vec<u16>=format!("{} · Lilt native",panel.config.name).encode_utf16().chain(Some(0)).collect();
    let requested=((cfg.left*dpi_scale as f64).round() as i32,(cfg.top*dpi_scale as f64).round() as i32);
    let (left,top)=if desktop{restore_origin(requested.0,requested.1,work,panel.shape(false),dpi_scale)}else{requested};
    if desktop{panel.fit_rows(rows_at_top(&panel.config,dpi_scale,work,top))?;}
    let hwnd=unsafe{CreateWindowExW(
        if desktop{WS_EX_NOREDIRECTIONBITMAP|WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE}else{WS_EX_NOREDIRECTIONBITMAP},class,PCWSTR(title.as_ptr()),
        if desktop{WS_POPUP}else{WS_OVERLAPPEDWINDOW},left,top,w.ceil() as i32+if desktop{0}else{(18.*dpi_scale).ceil() as i32},h.ceil() as i32+if desktop{0}else{(40.*dpi_scale).ceil() as i32},None,None,Some(instance),None)?};
    // Win32 requires this opt-in for CreateHostBackdropBrush to sample the
    // live scene rather than returning a black surface.
    let enabled=windows::core::BOOL(1);
    let backdrop_enabled=unsafe{windows::Win32::Graphics::Dwm::DwmSetWindowAttribute(hwnd,windows::Win32::Graphics::Dwm::DWMWA_USE_HOSTBACKDROPBRUSH,(&enabled as *const windows::core::BOOL).cast(),std::mem::size_of_val(&enabled) as u32)}.is_ok();
    if !backdrop_enabled{eprintln!("Host backdrop unavailable; compositor/system fallback may be opaque");}
    // Wallpaper sampling is deterministic even when HostBackdropBrush renders
    // black on a particular GPU/Windows composition configuration.
    if let Ok(wall)=WallpaperSurface::new(&gfx,hwnd,panel.size()){
        let style=GlassStyle::new(&gfx,Backdrop::Wallpaper(wall.layer.brush().cast()?),dpi_scale,(0.52,1.),(0.,1.))?;
        panel.glass.style(&style,&panel.palette)?;panel.glass.liquid_rim(dpi_scale)?;
        panel.wallpaper=Some(wall);
    }
    let c=&gfx.compositor;let target=unsafe{c.cast::<ICompositorDesktopInterop>()?.CreateDesktopWindowTarget(hwnd,false)?};
    let root=c.CreateContainerVisual()?;root.SetRelativeSizeAdjustment(Vector2{X:1.,Y:1.})?;target.SetRoot(&root)?;
    root.Children()?.InsertAtTop(&panel.glass.root)?;panel._target=Some(target);
    HOST.with(|s|*s.borrow_mut()=Some(NativeHost{panel,desktop,manager_pid:cfg.manager_pid,press:None,moved:false,suppress_up:false,tracking_leave:false}));
    unsafe{let _=ShowWindow(hwnd,if desktop{SW_SHOWNOACTIVATE}else{SW_SHOW});}
    if desktop{keep_on_desktop(hwnd);unsafe{SetTimer(Some(hwnd),DESKTOP_TIMER,DESKTOP_POLL_MS,None);}}
    emit(json!({"kind":"ready"}));
    unsafe{let mut msg=MSG::default();loop{let state=GetMessageW(&mut msg,None,0,0).0;if state<=0{break}let _=TranslateMessage(&msg);DispatchMessageW(&msg);}}
    HOST.with(|s|s.borrow_mut().take());Ok(())
}
