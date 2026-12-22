"""Makes the models of the Rainmeter dashboard: src/dashboard. Run it only after changing the drawing; the result is kept in the
repository, so that building Sensor Plus does not need Python. Needs cairocffi, numpy, opencv and the Inter fonts (package
fonts-inter). In the models "{Word}" is replaced, and ";<part>" ... ";</part>" stays or goes, by Dashboard.cs."""
import cairocffi as cairo, numpy as np, cv2, math, os, shutil
os.chdir(os.path.dirname(os.path.abspath(__file__)))
OUT='../../src/dashboard'; IMG=f'{OUT}/@Resources/Images'
shutil.rmtree(OUT,ignore_errors=True)
for d in (IMG,f'{OUT}/@Resources/Fonts',f'{OUT}/@Resources/Scripts'): os.makedirs(d)
ICE,PALE,AMB,RED=(33,150,243),(150,225,255),(255,170,60),(255,70,60)
mix=lambda a,b,t:tuple(x+(y-x)*t for x,y in zip(a,b))
def heat(t):
    if t<60: return mix(ICE,PALE,max(0,t-30)/60)
    return mix(PALE,AMB,(t-60)/18) if t<78 else mix(AMB,RED,min(1,(t-78)/14))
rad=math.radians
class L:
    """a premultiplied BGRA picture"""
    def __init__(s,w,h): s.w,s.h=w,h; s.p=np.zeros((h,w,4),np.float32)
    def draw(s,f,glow=0):
        sf=cairo.ImageSurface(cairo.FORMAT_ARGB32,s.w,s.h); c=cairo.Context(sf); f(c); sf.flush()
        a=np.frombuffer(bytes(sf.get_data()),np.uint8).reshape(s.h,sf.get_stride()//4,4)[:,:s.w].astype(np.float32)/255
        for l in ([cv2.GaussianBlur(a,(0,0),glow/2)] if glow else [])+[a]: s.p=l+s.p*(1-l[:,:,3:])
        return s
    def save(s,n):
        a=s.p[:,:,3:]; q=np.where(a>0,s.p[:,:,:3]/np.maximum(a,1e-6),1 if s.p[:,:,:3].max()==0 else 0)
        cv2.imwrite(f'{IMG}/{n}.png',np.round(np.clip(np.concatenate([q,a],2),0,1)*255).astype(np.uint8))
def col(c,k,a=1): c.set_source_rgba(k[0]/255,k[1]/255,k[2]/255,a)
R=243; C=310; W,H=620,451          # planet pictures: centre at 310,310
LA,LB,RA,RB=157,267,383,273
at=lambda s,p:RA+(RB-RA)*p if s else LA+(LB-LA)*p
def arc(r,a,b,w,k,al=1,cap=False):
    def f(c):
        col(c,k,al); c.set_line_width(w); c.set_line_cap(cairo.LINE_CAP_ROUND if cap else cairo.LINE_CAP_BUTT)
        c.arc(C,C,r,rad(min(a,b)),rad(max(a,b))); c.stroke()
    return f
WHITE=(255,255,255); DIM=(120,180,230)
base=L(W,H)
def dark(c):
    g=cairo.RadialGradient(C,C,R*.2,C,C,R)
    for o,a in((0,.80),(.72,.62),(1,.55)): g.add_color_stop_rgba(o,1/255,5/255,12/255,a)
    c.set_source(g); c.arc(C,C,R,0,2*math.pi); c.fill()
base.draw(dark)
for s in(0,1):
    for i in range(44): base.draw(arc(R+18,at(s,(i+.12)/44),at(s,(i+.88)/44),15,DIM,.13))
    base.draw(arc(R+34,at(s,0),at(s,1),4,DIM,.14))
def div(c): col(c,(140,200,240),.25); c.set_line_width(1); c.move_to(C+.5,214-29); c.line_to(C+.5,372-29); c.stroke()
base.draw(div)
for dx in(-104,104):
    def b(c,dx=dx): col(c,DIM,.16); c.rectangle(C+dx-65,409-29,130,5); c.fill()
    base.draw(b)
base.save('base')
def halo(c):
    g=cairo.RadialGradient(C,C,R*.2,C,C,R)
    for o,a in((0,0),(.72,0),(.9,.05),(1,.42)): g.add_color_stop_rgba(o,1,1,1,a)
    c.set_source(g); c.arc(C,C,R,0,2*math.pi); c.fill()
L(W,H).draw(halo).save('halo')
L(W,H).draw(arc(R,0,360,2.2,WHITE,.85),22).save('rim')
for s,n in((0,'left'),(1,'right')):
    l=L(W,H)
    def f(c):
        for i in range(44): arc(R+18,at(s,(i+.12)/44),at(s,(i+.88)/44),15,heat(20+i/44*80),.95)(c)
    l.draw(f,7).save('temp-'+n)
    L(W,H).draw(arc(R+34,at(s,0),at(s,1),4,WHITE),12).save('load-'+n)
def bar(c): col(c,mix(ICE,PALE,.4)); c.rectangle(10,10,130,5); c.fill()
L(150,25).draw(bar,9).save('membar')
def disc(c): col(c,WHITE); c.arc(32,32,17,0,7); c.fill()
def hole(c): col(c,(3,10,20),.85); c.arc(32,32,17,0,7); c.fill()
l=L(64,64).draw(disc,14)
yy,xx=np.mgrid[:64,:64]; l.p*=np.clip(np.hypot(xx-31.5,yy-31.5)-17+.5,0,1)[:,:,None]; l.save('disk-glow')
def ring(c): col(c,DIM,.18); c.set_line_width(4); c.arc(32,32,17,0,7); c.stroke()
L(64,64).draw(hole).draw(ring).save('disk')
def rotor(name,n,k):
    L(72,72).draw(lambda c:(col(c,k,.9),c.set_line_width(2),c.arc(36,36,28,0,7),c.stroke()),10).save(name+'-ring')
    r=28
    def f(c):
        c.translate(36,36)
        for i in range(n):
            c.rotate(2*math.pi/n); col(c,k,.62); c.move_to(5,-2)
            def q(x1,y1,x,y):
                x0,y0=c.get_current_point(); c.curve_to(x0+2/3*(x1-x0),y0+2/3*(y1-y0),x+2/3*(x1-x),y+2/3*(y1-y),x,y)
            q(r*.55,-r*.5,r*.88,-r*.12); q(r*.5,-r*.05,5,4); c.fill()
        col(c,(223,244,255)); c.arc(0,0,4.5,0,7); c.fill()
    L(72,72).draw(f).save(name+'-blades')
rotor('radiator',7,mix(ICE,PALE,.5)); rotor('pump',5,ICE)
def hg(w,h,k,a0,a1,n):
    def f(c):
        g=cairo.LinearGradient(0,0,w,0); g.add_color_stop_rgba(0,*[v/255 for v in k],a0); g.add_color_stop_rgba(1,*[v/255 for v in k],a1); c.set_source(g); c.paint()
    L(w,h).draw(f).save(n)
hg(220,32,ICE,.05,.85,'net-in'); hg(220,21,PALE,.05,.85,'net-out')
def strip(c):
    g=cairo.LinearGradient(0,0,140,0); g.add_color_stop_rgba(0,2/255,6/255,12/255,0); g.add_color_stop_rgba(1,2/255,6/255,12/255,.55); c.set_source(g); c.paint()
L(440,480).draw(strip).save('strip')
for w in('Light','Regular','Medium','SemiBold','Bold','ExtraBold'): shutil.copy(f'/usr/share/fonts/opentype/inter/Inter-{w}.otf',f'{OUT}/@Resources/Fonts/')
shutil.copy('../../licenses/OFL-1.1-Inter.txt',f'{OUT}/@Resources/Fonts/Inter-license.txt')
for f in('planet.lua','rotor.lua'): shutil.copy(f,f'{OUT}/@Resources/Scripts/')

# ---------- skins ----------
def ini(folder,lines):
    names=[l for l in lines if l.startswith('[') and l.endswith(']')]; assert len(set(names))==len(names),[n for n in names if names.count(n)>1]
    os.makedirs(f'{OUT}/{folder}',exist_ok=True)
    open(f'{OUT}/{folder}/{folder}.ini','w',encoding='utf-8').write('\n'.join(lines).strip()+'\n')
def head(info,w,h,upd,extra=()):
    return ['[Rainmeter]',f'Update={upd}','AccurateText=1',f'SkinWidth={w}',f'SkinHeight={h}',*extra,'','[Metadata]','Name=Sensor Plus',f'Information={info}','Author=DeathWalkeR','License=MIT','Version=1.0','']
ASC=.96875
def text(name,x,base,weight,px,color,al='Left',t='',sp=0,extra=()):
    y=round(base-ASC*px)
    r=[f'[{name}]','Meter=String',f'X={x}',f'Y={y}','FontFace=Inter',f'FontWeight={weight}',f'FontSize={px*.75:g}',f'FontColor={color}',f'StringAlign={al}','AntiAlias=1',f'Text={t}']
    if sp: r+=['InlineSetting=CharacterSpacing | 0 | '+f'{sp*.75:g}']
    return r+list(extra)+['']
def image(name,f,x,y,extra=()): return [f'[{name}]','Meter=Image',f'ImageName=#@#Images\\{f}.png',f'X={x}',f'Y={y}',*extra,'']
DYN=('DynamicVariables=1',); GREY='190,215,235,217'; TXT='255,255,255'; PC='150,225,255,230'
part=lambda n,lines:[f';<{n}>',*lines,f';</{n}>']
W=lambda *n:{k:'{'+k+'}' for k in n}
cfg=dict(PLANET=W('CpuTempSensor','GpuTempSensor','CpuLoadSensor','GpuLoadSensor','CpuPowerSensor','GpuPowerSensor','VramUsedSensor','VramTotalSensor','CpuName','GpuName','Fan1Sensor','Fan2Sensor','Fan1Name','Fan2Name','Free','Closed','Alarm'),
    DISKS=[('{Disk%d}'%i,'{Disk%dTemp}'%i) for i in range(1,7)])
def plug(n,s,div): return [f'[{n}]','Measure=Plugin','Plugin=SensorPlus',f'Sensor={s}',f'UpdateDivider={div}','']
# Planet: window starts at x=657 of the monitor, planet centre at 480,339
X0=657; CX=480; PX,PY=CX-C,339-C
s=head('CPU, graphics card, memory and disks around the planet',960,480,100,('OnRefreshAction=[!UpdateMeter *][!Redraw]',))
s+=['[Variables]','; Sensors of Sensor Plus used by this skin']+[f'{k}={v}' for k,v in cfg['PLANET'].items()]
s+=['; Disk letters and their temperature']
for i,(l,t) in enumerate(cfg['DISKS'],1): s+=part(f'disk{i}',[f'Disk{i}={l}',f'Disk{i}Temp={t}'])
s+=['; Written by the script']
s+=[f'{k}={v}' for k,v in dict(hot='33,150,243',rim='130,200,248',cpuC='33,150,243',gpuC='33,150,243',cpuN='88,176,246',gpuN='88,176,246',cpuT='--',gpuT='--',cpuTA=.002,gpuTA=-.002,cpuLA=.002,gpuLA=-.002,cpuLine='',gpuLine='',ramW=28,vramW=28,ramT='',vramT='',title='',glow=255).items()]
for i in range(1,7): s+=[f'd{i}C=33,150,243',f'd{i}R=33,150,243',f'd{i}A=.002',f'd{i}T=',f'd{i}F=']
s+=['']
for n,k in(('CpuTemp','CpuTempSensor'),('GpuTemp','GpuTempSensor'),('CpuLoad','CpuLoadSensor'),('GpuLoad','GpuLoadSensor'),('CpuPower','CpuPowerSensor'),('GpuPower','GpuPowerSensor'),('VramUsed','VramUsedSensor'),('VramTotal','VramTotalSensor')): s+=plug(n,f'#{k}#',10)
for n,k,p in(('CpuAlarm','CpuTempSensor',None),('GpuAlarm','GpuTempSensor',None),('Fan1Alarm','Fan1Sensor','fan1'),('Fan2Alarm','Fan2Sensor','fan2')):
    l=plug(n,f'#{k}#',10)[:-1]+['Value=Alarm','']; s+=part(p,l) if p else l
s+=['[RamUsed]','Measure=PhysicalMemory','UpdateDivider=10','','[RamTotal]','Measure=PhysicalMemory','Total=1','UpdateDivider=600','']
for i in range(1,7):
    d=[f'[DiskFree{i}]','Measure=FreeDiskSpace',f'Drive=#Disk{i}#','IgnoreRemovable=0','UpdateDivider=100','',f'[DiskTotal{i}]','Measure=FreeDiskSpace',f'Drive=#Disk{i}#','Total=1','IgnoreRemovable=0','UpdateDivider=600','']
    s+=part(f'disk{i}',d+plug(f'DiskTemp{i}',f'#Disk{i}Temp#',20))
s+=['[Script]','Measure=Script','ScriptFile=#@#Scripts\\planet.lua','']
live=('MeterStyle=Live',)
s+=['[Live]','DynamicVariables=1','UpdateDivider=-1','']
s+=image('Base','base',PX,PY,('UpdateDivider=-1',))
s+=image('Halo','halo',PX,PY,live+('ImageTint=#hot#,#glow#',))+image('Rim','rim',PX,PY,live+('ImageTint=#rim#,#glow#',))
def rl(n,x,y,wh,a,rot,r0,r1,c='255,255,255',ex=()): return [f'[{n}]','Meter=Roundline','MeterStyle=Live',f'X={x}',f'Y={y}',f'W={wh}',f'H={wh}',f'StartAngle={rad(a):.5f}',f'RotationAngle={rot}',f'LineStart={r0}',f'LineLength={r1}','Solid=1',f'LineColor={c}','AntiAlias=1',*ex,'']
for n,side,a,k in(('Cpu','left',LA,'cpu'),('Gpu','right',RA,'gpu')):
    m=rl(n+'LoadMask',PX,PY,620,a,f'#{k}LA#',R+27,R+46)+image(n+'LoadArc','load-'+side,0,0,live+(f'ImageTint=#{k}C#',f'Container={n}LoadMask'))
    m+=rl(n+'TempMask',PX,PY,620,a,f'#{k}TA#',R+3,R+33)+image(n+'TempArc','temp-'+side,0,0,('UpdateDivider=-1',f'Container={n}TempMask'))
    s+=part('gpu',m) if k=='gpu' else m
s+=text('Host',CX+3,188,800,20,'#rim#','Center','#title#',6,live)
for n,k,x in(('Cpu','cpu',CX-104),('Gpu','gpu',CX+104)):
    m=text(n+'Title',x+1,238,700,15,f'#{k}N#','Center',n.upper(),3,live)
    m+=text(n+'Big',x+7,308,300,74,TXT,'Center',f'#{k}T#°',-2,live+(f'InlineSetting2=Shadow | 0 | 0 | 7 | #{k}C#,200',))
    m+=text(n+'Name',x,334,500,12.5,GREY,'Center',f'#{n}Name#',1,live)
    m+=text(n+'Line',x,360,600,17,TXT,'Center',f'#{k}Line#',0,live)
    s+=part('gpu',m) if k=='gpu' else m
for n,k,x in(('Ram','ram',CX-104),('Vram','vram',CX+104)):
    m=image(n+'Bar','membar',x-75,399,live+(f'W=#{k}W#','H=25','ScaleMargins=14,0,14,0'))
    m+=text(n+'Title',x-65,400,500,12.5,GREY,'Left',n.upper(),0,('UpdateDivider=-1',))+text(n+'Text',x+65,400,600,13.5,TXT,'Right',f'#{k}T#',0,live)
    s+=part('gpu',m) if k=='vram' else m
for i in range(6):
    sd,row=i//3,i%3; x=((849,796,774),(1425,1478,1500))[sd][row]-X0; y=(92,205,330)[row]; k=f'd{i+1}'
    m=image(f'Disk{i+1}Glow','disk-glow',x-32,y-32,live+(f'ImageTint=#{k}C#',))+image(f'Disk{i+1}Back','disk',x-32,y-32,('UpdateDivider=-1',))
    m+=rl(f'Disk{i+1}Ring',x-32,y-32,64,-90,f'#{k}A#',15,19,f'#{k}R#')
    m+=text(f'Disk{i+1}Letter',x,y+5,700,14,TXT,'Center','{Letter%d}'%(i+1),0,('UpdateDivider=-1',))
    lx,al=(x+29,'Left') if sd else (x-29,'Right')
    m+=text(f'Disk{i+1}Temperature',lx,y-1,600,16,TXT,al,f'#{k}T#',0,live)+text(f'Disk{i+1}Free',lx,y+17,400,12,GREY,al,f'#{k}F#',0,live)
    s+=part(f'disk{i+1}',m)
ini('Planet',s)
ini('Backdrop',head('Dark veil under the column on the right',440,480,-1)+image('Strip','strip',0,0))
# right column: windows start at x=1650, texts at 10
s=head('Fans: the blades turn in proportion to the real speed',260,215,50)+['[Variables]','Fan1Sensor={Fan1Sensor}','Fan2Sensor={Fan2Sensor}','']
for n in('Fan1','Fan2'): s+=part(n.lower(),plug(n+'Rpm',f'#{n}Sensor#',20)+[f'[{n}Turn]','Measure=Script','ScriptFile=#@#Scripts\\rotor.lua',f'Speed={n}Rpm',f'Blades={7 if n=="Fan1" else 5}','MinValue=0','MaxValue=1',''])
s+=text('Title',10,44,600,13,PC,'Left','{Cooling}',2.5,('UpdateDivider=-1',))
for n,f,lab,y in(('Fan1','radiator','{Fan1Name}',98),('Fan2','pump','{Fan2Name}',176)):
    m=image(n+'Ring',f+'-ring',4,y-36,('UpdateDivider=-1',))
    m+=[f'[{n}Blades]','Meter=Rotator',f'ImageName=#@#Images\\{f}-blades.png',f'MeasureName={n}Turn','X=4',f'Y={y-36}','W=72','H=72','OffsetX=36','OffsetY=36','AntiAlias=1','']
    m+=text(n+'Label',84,y-8,400,13,GREY,'Left',lab,0,('UpdateDivider=-1',))
    m+=text(n+'Value',84,y+19,300,28,TXT,'Left','%1',0,(f'MeasureName={n}Rpm','NumOfDecimals=0','UpdateDivider=20'))
    m+=[f'[{n}Unit]','Meter=String','X=6R',f'Y={round(y+19-ASC*12)}','FontFace=Inter','FontWeight=500','FontSize=9','FontColor=150,225,255,204','AntiAlias=1','Text=RPM','UpdateDivider=20','']
    s+=part(n.lower(),m)
ini('Cooling',s)
s=head('Network traffic of the last minutes',260,140,1000)
OY=222 # window top
s+=['[NetIn]','Measure=NetIn','Interface=Best','','[NetOut]','Measure=NetOut','Interface=Best','']
s+=text('Title',10,250-OY,600,13,PC,'Left','{Network}',2.5)
for n,h,y,fl in(('In',32,300-OY-32,0),('Out',21,300-OY,1)):
    s+=[f'[{n}Graph]','Meter=Histogram',f'MeasureName=Net{n}','X=10',f'Y={y}','W=220',f'H={h}','AutoScale=1','PrimaryColor=255,255,255',f'Flip={fl}','AntiAlias=0','']+image(f'{n}Colour','net-'+n.lower(),0,0,(f'Container={n}Graph',))
s+=['[Axis]','Meter=Image','X=10',f'Y={300-OY-1}','W=220','H=1','SolidColor=90,185,250,110','']
s+=text('InText',10,350-OY,600,14,TXT,'Left','↓ %1B/s',0,('MeasureName=NetIn','AutoScale=1','NumOfDecimals=1'))+text('OutText',230,350-OY,600,14,TXT,'Right','↑ %1B/s',0,('MeasureName=NetOut','AutoScale=1','NumOfDecimals=1'))
ini('Network',s)
OY=370; B=440-OY
s=head('Music and volume: click on the bar or wheel to change it, click on the word to mute',260,110,33)
s+=['[Audio]','Measure=Plugin','Plugin=AudioLevel','Port=Output','FFTSize=2048','FFTOverlap=1024','FFTAttack=0','FFTDecay=180','FreqMin=60','FreqMax=16000','Sensitivity=32','Bands=45','']
for i in range(44): s+=[f'[Band{i+1}]','Measure=Plugin','Plugin=AudioLevel','Parent=Audio','Type=Band',f'BandIdx={i+1}','']
s+=['[Volume]','Measure=Plugin','Plugin=Win7AudioPlugin','UpdateDivider=5','MinValue=0','MaxValue=100','','[VolumeNumber]','Measure=Calc','Formula=Volume','UpdateDivider=5','IfCondition=VolumeNumber < 0','IfTrueAction=[!SetOption VolumeText Text "{Muted}"]','IfFalseAction=[!SetOption VolumeText Text "%1%"]','']
for i in range(44):
    k=mix(ICE,PALE,i/44); s+=[f'[Bar{i+1}]','Meter=Bar',f'MeasureName=Band{i+1}',f'X={10+i*5}',f'Y={B-46}','W=3','H=46','BarOrientation=Vertical','BarColor='+','.join(str(round(v)) for v in k)+',191','']
    s+=[f'[Foot{i+1}]','Meter=Image',f'X={10+i*5}',f'Y={B-2}','W=3','H=2','SolidColor='+','.join(str(round(v)) for v in k)+',150','UpdateDivider=-1','']
act=('MouseScrollUpAction=[!CommandMeasure Volume "ChangeVolume 2"]','MouseScrollDownAction=[!CommandMeasure Volume "ChangeVolume -2"]')
vy=462-OY
s+=text('VolumeLabel',10,vy+4,500,12.5,GREY,'Left','{Volume}',0,('UpdateDivider=-1','LeftMouseUpAction=[!CommandMeasure Volume "ToggleMute"]','SolidColor=0,0,0,1')+act)
s+=['[VolumeTrack]','Meter=Image','X=76',f'Y={vy-2}','W=110','H=4','SolidColor=120,180,230,41','UpdateDivider=-1','','[VolumeBar]','Meter=Bar','MeasureName=Volume','X=76',f'Y={vy-2}','W=110','H=4','BarOrientation=Horizontal','BarColor=80,180,248','UpdateDivider=5','']
s+=['[VolumeArea]','Meter=Image','X=76',f'Y={vy-10}','W=110','H=20','SolidColor=0,0,0,1','UpdateDivider=-1','LeftMouseUpAction=[!CommandMeasure Volume "SetVolume $MouseX:%$"]',*act,'']
s+=text('VolumeText',230,vy+5,600,13.5,TXT,'Right','%1%',0,('MeasureName=VolumeNumber','NumOfDecimals=0','UpdateDivider=5'))
ini('Music',s)
