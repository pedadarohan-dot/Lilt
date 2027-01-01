//! Private native renderer verification prototype. No shell modifications, no existing layout read.
//! Uses unmodified Smooth composition, motion, and shapes crates at the pinned source revision.
use smooth_compose::{Align, Backdrop, Gfx, Glass, GlassStyle, Shape, TextStyle};
use smooth_motion::Motion;
use smooth_shapes::{rect, color::{rgb, Color, Palette}};
use std::{cell::RefCell, rc::Rc, time::Instant};
use windows::{core::*, Win32::{Foundation::*, System::{Com::*, LibraryLoader::*, WinRT::{*, Composition::ICompositorDesktopInterop}}, UI::WindowsAndMessaging::*}};
use windows_numerics::Vector2;

mod panel;
const W:f32=310.0;
const H:f32=412.0;
const COMPACT:f32=268.0;
const FULL:f32=334.0;
struct Scene { glass:Glass, motion:Motion, open:bool, _gfx:Rc<Gfx>, _target:windows::UI::Composition::Desktop::DesktopWindowTarget }
thread_local!{static SCENE:RefCell<Option<Scene>>=const{RefCell::new(None)};}
fn shape(open:bool)->Shape {Shape{rect:rect(34.,34.,242.,if open{FULL}else{COMPACT}),radius:34.}}
fn text(size:f32,weight:u16,align:Align,color:Color)->TextStyle{TextStyle{size,weight,align,color,wrap:false}}
fn prepare(gfx:&Rc<Gfx>, live:bool)->Result<(Glass,Palette)> {
    let palette=Palette::new(true,rgb(0x66aee8),0.77);
    let glass=Glass::new(gfx,(W,H))?;
    let style=GlassStyle::new(gfx,if live{Backdrop::Live}else{Backdrop::Solid},1.,(0.6,1.),(0.,1.))?;
    glass.style(&style,&palette)?;glass.set_anchor(0.,0.)?;glass.move_to(shape(false),None)?;
    let layer=gfx.layer()?;
    layer.paint(W,H,1.,|p|{
        p.text("GlassNest · compositor test",rect(56.,48.,202.,21.),text(14.,600,Align::Left,palette.text));
        p.text("Click heading to expand / collapse",rect(56.,69.,202.,18.),text(10.,400,Align::Left,palette.dim));
        for i in 0..11 {
            let x=56.+(i%3) as f32*66.;let y=95.+(i/3) as f32*66.;
            let tile=rect(x+12.,y,40.,40.);
            p.fill_gradient(tile,20.,&[(0.,rgb(0x89bed9)),(1.,rgb(0x23516e))],false);
            p.stroke(tile,20.,0.8,Color::WHITE.alpha(0.35));
            p.text(&(i+1).to_string(),tile,text(17.,600,Align::Center,palette.text));
            p.text(&format!("Fixture {}",i+1),rect(x,y+43.,64.,15.),text(10.,400,Align::Center,palette.text));
        }
    })?;
    glass.content.Children()?.InsertAtTop(&layer.visual)?;
    glass.show()?;Ok((glass,palette))
}
unsafe extern "system" fn wndproc(hwnd:HWND,msg:u32,wp:WPARAM,lp:LPARAM)->LRESULT{
    match msg {
        WM_LBUTTONUP=>{
            let y=((lp.0>>16)&0xffff) as i16 as f32;
            if y>=34.&&y<90. {SCENE.with(|cell|{if let Some(s)=cell.borrow_mut().as_mut(){s.open=!s.open;let _=s.glass.move_to(shape(s.open),if s.open{s.motion.panel()}else{s.motion.retreat()});}});}
            LRESULT(0)
        },
        WM_ERASEBKGND=>LRESULT(1),
        WM_DESTROY=>{unsafe{PostQuitMessage(0)};LRESULT(0)},
        _=>unsafe{DefWindowProcW(hwnd,msg,wp,lp)}
    }
}
fn main()->Result<()> {
    // Follow the system display DPI rather than stretching a 96-DPI bitmap.
    let _=unsafe{windows::Win32::UI::HiDpi::SetProcessDpiAwarenessContext(windows::Win32::UI::HiDpi::DPI_AWARENESS_CONTEXT_SYSTEM_AWARE)};
    unsafe{CoInitializeEx(None,COINIT_APARTMENTTHREADED).ok()?;}
    let _queue=unsafe{CreateDispatcherQueueController(DispatcherQueueOptions{dwSize:std::mem::size_of::<DispatcherQueueOptions>() as u32,threadType:DQTYPE_THREAD_CURRENT,apartmentType:DQTAT_COM_STA})?};
    let gfx=Gfx::new()?;
    let args:Vec<String>=std::env::args().collect(); if args.len()==3 && (args[1]=="--panel"||args[1]=="--panel-fixture"){return panel::run_config(gfx,std::path::Path::new(&args[2]),args[1]=="--panel");}
    if std::env::args().any(|a|a=="--panel-self-test"){return panel::self_test(gfx);}
    if std::env::args().any(|a|a=="--self-test") {
        let (glass,_)=prepare(&gfx,false)?;let motion=Motion::default();
        glass.move_to(shape(true),motion.panel())?;
        let current=glass.shape(Instant::now());glass.move_to(shape(false),motion.retreat())?;
        let reversed=glass.shape(Instant::now());
        assert!((current.rect.h-reversed.rect.h).abs()<1.0,"spring jumped on reversal");
        glass.move_to(shape(false),None)?;assert_eq!(glass.target(),shape(false));
        let pixels=gfx.offscreen(64,64,1.,|p|p.fill(rect(4.,4.,56.,56.),20.,rgb(0x7ec3e7)))?;
        assert_eq!(pixels.len(),64*64*4);assert!(pixels[32*64*4+32*4+3]>200);assert!(pixels[3]<10);
        println!("PASS: original Smooth Glass property set, spring reversal, rounded Direct2D paint, compositor API");return Ok(());
    }
    let module=unsafe{GetModuleHandleW(None)?};let instance=HINSTANCE(module.0);
    let class=w!("GlassNestCompositorFixture");
    let wc=WNDCLASSW{hInstance:instance,lpszClassName:class,lpfnWndProc:Some(wndproc),style:CS_DBLCLKS,..Default::default()};
    unsafe{if RegisterClassW(&wc)==0{return Err(Error::from_thread());}}
    let hwnd=unsafe{CreateWindowExW(WS_EX_NOREDIRECTIONBITMAP,class,w!("GlassNest · native compositor fixture"),WS_OVERLAPPEDWINDOW,120,100,W as i32+18,H as i32+40,None,None,Some(instance),None)?};
    let c=&gfx.compositor;let target=unsafe{c.cast::<ICompositorDesktopInterop>()?.CreateDesktopWindowTarget(hwnd,false)?};
    let root=c.CreateContainerVisual()?;root.SetRelativeSizeAdjustment(Vector2{X:1.,Y:1.})?;target.SetRoot(&root)?;
    let (glass,_)=prepare(&gfx,true)?;root.Children()?.InsertAtTop(&glass.root)?;
    SCENE.with(|cell|*cell.borrow_mut()=Some(Scene{glass,motion:Motion::default(),open:false,_gfx:gfx,_target:target}));
    unsafe{let _=ShowWindow(hwnd,SW_SHOW);let mut msg=MSG::default();while GetMessageW(&mut msg,None,0,0).as_bool(){let _=TranslateMessage(&msg);DispatchMessageW(&msg);}}
    SCENE.with(|cell|cell.borrow_mut().take());Ok(())
}
