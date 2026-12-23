"""Run in Blender to rebuild the extra cockpit parts listed in Trims.csv.
Kits use the driver's seat as origin. Hub caps use the wheel's hub, with -z facing the driver."""
import csv,math
from pathlib import Path
# The helpers of the Spycar script (which borrows the cabin's), up to its first part.
source=(Path(__file__).resolve().parent/'model_spy.py').read_text()
exec(source.split('# Walnut fascia')[0])
paint=accent;deg=math.radians
table=dest/'Instruments.csv'
rows=[r for r in csv.reader(table.open()) if r]
pending=[]

def quad(points,toward,col):
    """A flat patch that is visible from the point `toward`."""
    a,b,c=[Vector(p) for p in points[:3]]
    if (b-a).cross(c-a).dot(Vector(toward)-a)<0:points=points[::-1]
    face([tuple(p) for p in points],col)
def bolt(x,y,z,r=.0035,col=steel):rod((x,y,z),(x,y,z-.003),r,col,6)
def plate(w,h,d,col,trim=steel,bolts=True):
    """Framed panel around the origin, with its face at z=-d/2."""
    box(0,0,0,w,h,d,trim,.006);box(0,0,-d/2-.001,w-.008,h-.008,.003,col,.005)
    if bolts:
        for sx in (-1,1):
            for sy in (-1,1):bolt(sx*(w/2-.010),sy*(h/2-.010),-d/2-.0025)
def pivot(a,b):
    """Bracket from a pedal's hinge to the bodywork. The pedals themselves are in model_pedals.py."""
    rod(a,b,.0065,steel,8)
def lever(a,b,knob,r=.0055,size=.0145,boot=True):
    """Lever from a surface point to its knob, with a rubber boot at the foot."""
    a=Vector(a);b=Vector(b);n=(b-a).normalized()
    if boot:rod(tuple(a-n*.004),tuple(a+n*.03),size*1.75,rubber,14,size*.7)
    rod(tuple(a),tuple(b),r,steel,10)
    rod(tuple(b-n*size),tuple(b+n*size*.35),size*.75,knob,14,size)
    rod(tuple(b+n*size*.35),tuple(b+n*size*1.1),size,knob,14,size*.55)
def toggle(x,y,z,col=bright,up=1):
    button(x,y,z+.008,.0075,steel);rod((x,y,z-.005),(x,y+.007*up,z-.021),.0024,steel,8,.0036)
    rod((x,y+.0065*up,z-.020),(x,y+.0085*up,z-.0245),.0038,col,8)
def lamp(x,y,z,col,r=.0065):
    button(x,y,z+.009,r*1.4,steel);rod((x,y,z-.004),(x,y,z-.009),r,col,12,r*.7)
def dial(vehicle,kind,mesh,at,angle,width,local=(0,0,0),bias=.0015,like=None):
    """Mount a live instrument on this kit: same tilt as the panel it sits on."""
    p=Matrix.Translation(at)@Matrix.Rotation(angle,4,'X')@Vector(local)
    pending.append((vehicle,kind,mesh,width,p,(0,-sin(angle),cos(angle)),bias,like))
def finish(name):
    count=len(verts);save(name)
    for item in [i for i in pending if i[2]==name]:
        pending.remove(item);vehicle,kind,_,width,p,n,bias,like=item
        row=next((r for r in rows if r[0]==vehicle and r[14]==kind),None)
        if not row:
            at=max(i for i,r in enumerate(rows) if r[0]==vehicle)+1
            row=list(next(r for r in rows if r[0]==like and r[14]==kind)) if like else list(next(r for r in rows if r[0]==vehicle))
            row[0]=vehicle;row[14]=kind
            if not like:row[13]='KM/H'
            rows.insert(at,row)
        row[1:10]=[name,str(count),f'{width:g}']+[f'{v:.5f}' for v in (*p,*n)];row[15]=f'{bias:g}'
        if len(row)>17:row[17]='0'

# ---------------------------------------------------------------- hub caps
def cap(r,front,back,base,ring,center,bolts=0):
    barrel(0,0,front,back,r*.9,r,base);ringlet(0,0,front-.0003,r*.9,r*.09,ring)
    barrel(0,0,front-.004,front,r*.56,r*.62,steel);barrel(0,0,front-.0065,front-.0038,r*.44,r*.5,center)
    for i in range(bolts):
        a=2*pi*(i+.5)/bolts;bolt(r*.74*sin(a),r*.74*cos(a),front,.0034)
def star(r,z,col,n=5,inner=.45):
    p=[((r if i%2==0 else r*inner)*sin(pi*i/n),(r if i%2==0 else r*inner)*cos(pi*i/n),z) for i in range(2*n)]
    for i in range(2*n):face([(0,0,z),p[i],p[(i+1)%(2*n)]],col)
cap(.047,-.0245,-.004,ink,paint,paint,8);finish('HubRoller')
cap(.054,-.0225,-.003,ink,paint,ink,6);star(.021,-.0296,paint,4,.3);finish('HubSwamp')
cap(.036,-.0185,-.004,ink,bright,paint);star(.0135,-.0256,bright);finish('HubStar')
first=len(verts);cap(.034,-.0225,-.012,ink,steel,paint);star(.0125,-.0296,bright)
for i in range(first,len(verts)):x,y,z=verts[i];verts[i]=(x,y+.024,z)
finish('HubKart')
barrel(0,0,-.046,-.018,.046,.0535,paint,20);ringlet(0,0,-.0463,.046,.005,gold,20)
barrel(0,0,-.052,-.045,.026,.032,gold,20);barrel(0,0,-.0555,-.0515,.014,.02,paint,16)
for i in range(8):a=2*pi*i/8;rod((.0365*sin(a),.0365*cos(a),-.045),(.0365*sin(a),.0365*cos(a),-.049),.0036,gold,6)
finish('HubBrass')
barrel(0,0,-.0245,-.004,.050,.055,ink);ringlet(0,0,-.0248,.050,.004,paint)   # the crew's mask, redrawn
barrel(0,0,-.027,-.0243,.041,.043,bright,32)
def blot(x,y,w,h,turn=0):
    p=[(w*sin(2*pi*i/14),h*cos(2*pi*i/14)) for i in range(14)]
    face([(x+u*cos(turn)+v*sin(turn),y+v*cos(turn)-u*sin(turn),-.0273) for u,v in p],'28232B')
blot(-.0165,.009,.0075,.0105,.5);blot(.0165,.009,.0075,.0105,-.5);blot(0,-.019,.006,.0095)
finish('HubCorpo')

# ---------------------------------------------------------------- tanks
def tank(front,right,left,edge,cx,lining_top=.47):
    """Painted lining, tillers, ready rack and radio. `right`/`left` are (z,x) points on the side walls."""
    eye=(cx,.62,.03)
    for side,s in ((right,-1),(left,1)):
        for (z0,x0),(z1,x1) in zip(side,side[1:]):
            a,b=x0+s*.008,x1+s*.008
            quad([(a,.17,z0),(a,lining_top,z0),(b,lining_top,z1),(b,.17,z1)],eye,paint)
            for y in (.185,lining_top-.015):quad([(a+s*.001,y-.007,z0),(a+s*.001,y+.007,z0),(b+s*.001,y+.007,z1),(b+s*.001,y-.007,z1)],eye,steel)
    for s in (-1,1):
        x0,x1=cx+s*.085,cx+s*edge
        quad([(x0,.14,front-.006),(x0,lining_top,front-.006),(x1,lining_top,front-.006),(x1,.14,front-.006)],eye,paint)
        lever((cx+s*.115,.165,front-.004),(cx+s*.115,.285,front-.085),red if s<0 else ink)
    quad([(cx-.085,.14,front-.006),(cx-.085,.345,front-.006),(cx+.085,.345,front-.006),(cx+.085,.14,front-.006)],eye,paint)
    box(cx,.25,front-.012,.14,.075,.02,ink,.006)
    for i,c in enumerate((green,amber,red)):lamp(cx-.045+.045*i,.268,front-.021,c)
    for i in range(3):toggle(cx-.045+.045*i,.235,front-.021)
    # radio on the right wall
    xr=right[2][1]-.034
    box(xr,.33,.03,.052,.12,.15,ink,.006)
    for z in (-.02,.03,.08):rod((xr-.026,.355,z),(xr-.036,.355,z),.0105,steel,12);rod((xr-.036,.355,z),(xr-.041,.355,z),.0075,bright,10)
    for i in range(5):quad([(xr-.0268,.292+.008*i,-.035),(xr-.0268,.295+.008*i,-.035),(xr-.0268,.295+.008*i,.095),(xr-.0268,.292+.008*i,.095)],eye,steel)
    # three rounds clipped to the left wall
    xl=left[2][1]
    for z in (-.055,.0,.055):
        x=xl+.034;rod((x,.215,z),(x,.345,z),.0195,gold,16);rod((x,.345,z),(x,.40,z),.018,paint if paint!=accent else red,16,.004)
        rod((x,.208,z),(x,.217,z),.0215,steel,16)
    for y in (.245,.325):box(xl+.029,y,0,.062,.010,.165,steel,.003)
    box(xl+.031,.2,0,.066,.012,.17,steel,.003)
side=[(-.15,.250),(-.05,.261),(.05,.272),(.12,.280),(.18,.287),(.281,.284)]
mirror=[(z,-x+.003) for z,x in side]
tank(.289,side,mirror,.277,0)
LEAN=deg(42)
def pod():box(0,0,.012,.142,.082,.03,ink,.008);box(0,0,-.0045,.138,.078,.003,steel,.007);box(0,0,-.0065,.130,.070,.002,ink,.006)
for x in (-.158,.158):
    tilted((x,.395,.247),LEAN,pod);box(x,.385,.277,.06,.05,.026,steel,.004)
for v in ('Tank','Tank_Raygun'):
    dial(v,'panel','TankKit',(-.158,.395,.247),LEAN,.122,(0,0,-.0078),.0009)
    dial(v,'speed','TankKit',(.158,.395,.247),LEAN,.074,(0,0,-.0078),.0012,'Jeep_car')
finish('TankKit')
tank(.284,[(-.15,.270),(-.05,.281),(.05,.293),(.12,.301),(.17,.298),(.235,.243)],[(-.15,-.252),(-.05,-.264),(.05,-.275),(.12,-.283),(.17,-.280),(.235,-.225)],.19,.009,.43)
for s in (-1,1):   # candles on brackets either side of the hatch step
    x=.009+s*.15
    box(x,.335,.255,.07,.008,.052,steel,.002);rod((x,.339,.25),(x,.345,.25),.024,gold,16,.021)
    rod((x,.343,.25),(x,.392,.25),.0135,bright,14,.0125);rod((x,.392,.25),(x,.399,.25),.0012,ink,6)
    rod((x,.397,.25),(x,.406,.25),.002,amber,10,.0058);rod((x,.406,.25),(x,.424,.25),.0058,gold,10,.0006)
finish('HalloweenKit')

# ---------------------------------------------------------------- Jeep
DASH=math.atan2(.37,.93);C=(.205,.4195,.2935)
def fascia():
    plate(.70,.142,.006,paint,ink)
    for x in (.017,.164):barrel(x,.004,-.0125,-.002,.066,.068,ink);ringlet(x,.004,-.0127,.066,.0045,steel)
    for i,c in enumerate((red,amber,green)):lamp(-.082,.036-.034*i,-.006,c)
    box(.285,.006,-.006,.105,.092,.006,steel,.008);box(.285,.006,-.0095,.099,.086,.003,paint,.007)   # glove box
    button(.285,.034,-.008,.0085,steel)
    for x in (-.305,-.255):button(x,.0,-.004,.0125,ink);rod((x,.0,-.017),(x,.0,-.029),.009,bright,12,.0105)
tilted(C,DASH,fascia)
dial('Jeep_car','health','JeepKit',C,DASH,.123,(.017,.004,-.0128),.0009);dial('Jeep_car','speed','JeepKit',C,DASH,.123,(.164,.004,-.0128),.0009)
def under():
    box(0,0,0,.30,.040,.006,ink,.004);
    for i in range(5):toggle(-.11+.055*i,0,-.003,red if i==4 else bright)
tilted((.25,.325,.2815),-math.atan2(.39,.92),under)
rod((.42,.375,.262),(.42,.352,.225),.006,ink);rod((.53,.375,.262),(.53,.352,.225),.006,ink);rod((.41,.352,.225),(.54,.352,.225),.0095,rubber,12)  # grab bar
rod((-.105,.172,.298),(.093,.172,.298),.005,steel,8)
box(.16,.037,.155,.075,.008,.09,ink,.004)
lever((.16,.042,.165),(.156,.300,.105),ink);lever((.137,.042,.135),(.133,.185,.085),red,.0045,.011)
# handbrake: hinge plate on the floor between the seats
box(.183,.045,-.005,.022,.022,.07,steel,.004);rod((.171,.052,-.015),(.195,.052,-.015),.012,ink,12)
rod((.183,.052,-.015),(.183,.155,.052),.0055,steel,10);rod((.183,.145,.0455),(.183,.205,.0845),.0105,rubber,12,.0095);rod((.183,.205,.0845),(.183,.210,.0878),.0055,bright,10)
finish('JeepKit')

# ---------------------------------------------------------------- karts, bumper car, drill, roller
for x in (-.115,.105):pivot((x,.082,.268),(x,.070,.272))
def shroud():
    box(0,0,0,.15,.05,.006,ink,.005)
    for i,c in enumerate((red,bright,bright)):toggle(-.045+.045*i,0,-.003,c)
tilted((-.006,.185,.174),0,shroud)
finish('KartKit')

rail=[(-.245,.394,.305),(-.18,.394,.291),(-.11,.394,.294),(-.04,.394,.318),(.03,.394,.337),(.10,.394,.347),(.31,.394,.347),(.38,.394,.338),(.45,.394,.316),(.52,.394,.294),(.585,.394,.294)]
for a,b in zip(rail,rail[1:]):rod(a,b,.0125,rubber,12);rod((a[0],a[1]-.017,a[2]),(b[0],b[1]-.017,b[2]),.005,steel,8)
for p in rail[1:-1]:
    rod((p[0]-.004,p[1],p[2]),(p[0]+.004,p[1],p[2]),.0128,rubber,12)
def coins():
    plate(.105,.085,.05,paint);box(0,.014,-.028,.034,.034,.005,steel,.004);mark(0,.014,-.0308,.004,.022,ink)
    box(0,-.024,-.028,.045,.018,.005,ink,.003);lamp(.036,.014,-.027,amber,.005);star(.009,-.0278,bright)
tilted((.255,.338,.372),deg(6),coins)
finish('BumperKit')

for x in (-.10,-.01,.085):pivot((x,.075,.495),(x,.062,.665))
rod((-.12,.075,.497),(.105,.075,.497),.005,steel,8)
finish('DrillKit')

box(.285,.045,.43,.085,.15,.12,paint,.006);box(.285,.124,.43,.09,.008,.125,ink,.003)
for x,z,c in ((.265,.415,red),(.305,.415,amber)):lever((x,.127,z+.012),(x,.27,z-.045),c)
finish('RollerKit')

# ---------------------------------------------------------------- aircraft
rod((-.14,.043,.555),(.14,.043,.555),.006,gold,10);finish('BuzzardKit')
box(.305,.284,.215,.112,.026,.085,ink,.005)   # throttle quadrant on the centre pedestal
for x,c in ((.270,ink),(.305,'397CC9'),(.340,red)):   # throttle, propeller, mixture
    box(x,.2978,.215,.006,.002,.07,steel);lever((x,.296,.225),(x,.372,.200),c,.0042,.0115,False)
quad([(-.225,.36,-.10),(-.225,.60,-.10),(-.225,.60,.27),(-.225,.36,.27)],(0,.7,0),paint)
for y in (.36,.60):rod((-.226,y,-.10),(-.226,y,.27),.0045,steel,8)
for i in range(6):rod((-.2245,.375,-.07+.055*i),(-.2245,.585,-.07+.055*i),.0014,ink,5)
box(-.208,.44,.06,.034,.022,.20,tan,.008);rod((-.224,.53,.19),(-.212,.53,.19),.011,steel,12);rod((-.212,.53,.196),(-.212,.518,.135),.0045,bright,8)
finish('CessnaKit')
A,B,Cc,D=[Vector(p) for p in ((-.29,.689,.316),(-.118,.885,.351),(-.017,.906,.386),(-.017,.761,.627))]
flip=lambda p:Vector((-.034-p.x,p.y,p.z))
for f in (lambda p:p,flip):   # crisp panes just inside the game's painted lattice
    for tri in ((B,D,A),(D,B,Cc)):
        a,b,c=[f(p) for p in tri];n=(b-a).cross(c-a).normalized();n=n if n.z<0 else -n
        quad([a+n*.005,b+n*.005,c+n*.005],(-.017,.96,.04),'242934')
    for p,q in ((A,B),(B,Cc),(Cc,D),(B,D)):rod(tuple(f(p)),tuple(f(q)),.0065,steel,8)
finish('PrototypeKit')

# Rudder bar through the Manta's centre pedestal, ahead of the seat cushion.
rod((-.150,.11,.534),(.114,.11,.534),.0075,steel,12)
for x in (-.046,.010):rod((x-.006,.11,.534),(x+.006,.11,.534),.0125,ink,12)
finish('MantaKit')

# ---------------------------------------------------------------- mechs
for s in (-1,1):
    x=s*.236
    quad([(x,.24,-.03),(x,.47,-.03),(x,.47,.19),(x,.24,.19)],(0,.5,.0),paint)
    for y in (.24,.47):rod((x,y,-.03),(x,y,.19),.005,steel,8)
    for z in (-.03,.19):rod((x,.24,z),(x,.47,z),.005,steel,8)
    for i in range(5):box(x-s*.003,.29+.017*i,.02,.004,.007,.07,ink,.002)
    for i,c in enumerate((green,amber,red)):rod((x,.43,.09+.032*i),(x-s*.009,.43,.09+.032*i),.0085,steel,12);rod((x-s*.009,.43,.09+.032*i),(x-s*.014,.43,.09+.032*i),.0065,c,12,.004)
    rod((x-s*.008,.355,.085),(x-s*.008,.355,.18),.0065,gold,10);rod((x-s*.008,.33,.085),(x-s*.008,.33,.18),.0065,steel,10)
finish('CrabKit')

def hub():cap(.058,-.0465,-.018,ink,paint,ink,8);star(.022,-.0538,paint,3,.35)
tilted((-.004,.45+.034*cos(deg(45)),.2+.034*sin(deg(45))),deg(45),hub)
for s in (-1,1):pivot((s*.105,.003,.383),(s*.105,.004,.430))
finish('ReaperKit')

# ---------------------------------------------------------------- water, snow and two wheels
box(.119,.30,.345,.010,.085,.075,steel,.004);box(.1255,.30,.345,.004,.075,.065,ink,.003)
rod((.124,.29,.35),(.142,.29,.35),.014,steel,14);rod((.140,.29,.35),(.172,.440,.285),.0055,steel,10);rod((.170,.430,.289),(.178,.470,.272),.0115,red,14,.0125)
finish('ArcticKit')

BOAT=deg(32);at=(-.013,.465,.352)
def bracket():
    box(0,0,.010,.245,.105,.034,ink,.010);box(0,0,-.0085,.237,.097,.003,paint,.009)
    for x in (-.064,.064):barrel(x,.004,-.017,-.008,.041,.043,ink);ringlet(x,.004,-.0172,.041,.0035,steel)
    for i,c in enumerate((red,amber,green)):lamp(0,.03-.027*i,-.010,c,.005)
tilted(at,BOAT,bracket)
for s in (-1,1):rod((at[0]+s*.10,.455,.36),(at[0]+s*.10,.38,.43),.008,steel,8)
for k,x in (('health',-.064),('speed',.064)):dial('Hovercraft_Boat',k,'BoatPanel',at,BOAT,.076,(x,.004,-.0174),.0009)
finish('BoatPanel')

JET=deg(56);at=(-.003,.418,.343)
def binnacle():
    box(0,0,.018,.196,.106,.050,ink,.016);box(0,0,-.0085,.188,.098,.003,paint,.014);box(0,0,-.0105,.180,.090,.002,ink,.012)
tilted(at,JET,binnacle)
for k,x in (('health',-.045),('speed',.045)):dial('Jetski_Red',k,'JetPanel',at,JET,.080,(x,0,-.0118),.0009)
def tankcap():   # fuel cap and kill switch on the tank behind it
    barrel(0,0,-.016,.012,.027,.029,ink);ringlet(0,0,-.0162,.027,.004,steel);box(0,0,-.018,.040,.009,.006,steel,.003)
    rod((.062,0,.012),(.062,0,-.010),.011,ink,12);rod((.062,0,-.010),(.062,0,-.018),.0085,red,12,.0075)
tilted((-.003,.336,.236),deg(63),tankcap)
finish('JetPanel')

def console():
    box(0,.010,0,.074,.166,.012,steel,.012);box(0,.010,-.0065,.064,.156,.003,ink,.010)
    barrel(0,-.026,-.020,-.006,.0235,.025,steel);ringlet(0,-.026,-.0202,.0235,.004,bright);box(0,-.026,-.0222,.034,.0075,.005,bright,.002)
    button(0,.022,-.006,.0125,steel);rod((0,.022,-.020),(0,.022,-.027),.0075,ink,12);box(0,.022,-.033,.003,.016,.014,gold,.001)
    for x,c in ((-.018,green),(0,amber),(.018,red)):lamp(x,.060,-.008,c,.005)
tilted((0,.3885,.2235),deg(90)-math.atan(.75),console)
finish('MotoConsole')

SNOW=deg(35);at=(.008,.572,.425)
def gauges():
    box(0,0,.014,.200,.096,.034,ink,.014);box(0,0,-.0045,.192,.088,.003,paint,.012);box(0,0,-.0065,.184,.080,.002,ink,.010)
tilted(at,SNOW,gauges);box(.008,.522,.452,.075,.070,.045,ink,.006)
for k,x in (('health',-.045),('speed',.045)):dial('Snowmobile',k,'SnowPod',at,SNOW,.078,(x,0,-.0078),.0009)
finish('SnowPod')

with table.open('w',newline='') as out:csv.writer(out,lineterminator='\n').writerows(rows)
assert not pending
