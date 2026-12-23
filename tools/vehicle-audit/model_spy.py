"""Run in Blender to rebuild the Spycar dash and trim. Coordinates use the driver's seat as origin."""
import math
from pathlib import Path
from mathutils import Matrix,Vector
# Shared drawing helpers: the part of the cabin script before its first model.
source=(Path(__file__).resolve().parent/'model_cabin.py').read_text()
exec(source.split('# Two-tone bench')[0])
wood='553122';gold='F6CE76';amber='E8AA3A';teal='53ADA0';green='73A978'
FACE=.312        # the game's flat dash panel, facing the driver
TILT=math.radians(18)

def tilted(center,angle,draw):
    """Draw around the origin, then lean the top away from the driver and move into place."""
    first=len(verts);draw()
    m=Matrix.Translation(center)@Matrix.Rotation(angle,4,'X')
    for i in range(first,len(verts)):verts[i]=tuple(m@Vector(verts[i]))
def ringlet(x,y,z,r,w,col,n=28):
    """Flat ring facing the driver."""
    for i in range(n):
        a,b=[2*pi*(i+k)/n for k in (0,1)]
        p=lambda t,q:(x+q*sin(t),y+q*cos(t),z)
        face([p(a,r-w),p(a,r),p(b,r),p(b,r-w)],col)
def barrel(x,y,z0,z1,r0,r1,col,n=28):
    rod((x,y,z0),(x,y,z1),r0,col,n,r1)

# Walnut fascia under the game's timber lip, with a chrome bead.
box(-.226,.554,.3085,1.034,.121,.007,wood)
for y in (.4945,.6135):box(-.226,y,.3035,1.034,.0035,.004,steel)

# Two hooded gauge pods either side of the wheel's upper spoke.
def pod():
    barrel(0,0,-.002,.034,.0535,.0535,ink)
    barrel(0,0,-.006,-.002,.0535,.0555,steel)
    ringlet(0,0,-.0065,.0555,.006,bright)
    barrel(0,0,-.0062,-.0058,.0485,.0485,ink)
for x in (-.0525,.1275,-.497):tilted((x,.5545,.281),TILT,pod)
# Small warning lamps and a starter key at the outer end.
for x,c in ((.215,red),(.237,amber),(.259,green)):
    button(x,.588,.306,.0085,steel);button(x,.588,.2985,.006,c)
button(.237,.545,.306,.017,steel);button(.237,.545,.2975,.012,ink)
box(.237,.545,.279,.004,.021,.014,bright,.001)
rod((.237,.531,.279),(.237,.516,.281),.007,gold,10)

# Gadget console: a canted housing with a screen recess and four guarded switches.
def console():
    box(0,0,.018,.252,.112,.036,ink,.012)
    box(0,.0,-.0015,.256,.116,.004,steel,.013)
    box(0,.0,-.0045,.246,.106,.004,ink,.011)
tilted((-.305,.556,.280),TILT,console)
box(-.305,.487,.283,.246,.022,.05,wood,.004)
box(-.305,.487,.2565,.238,.017,.004,steel,.004)
for i,c in enumerate((red,amber,bright,teal)):
    x=-.395+.06*i
    button(x,.487,.2555,.0095,ink)
    rod((x,.487,.2435),(x,.498,.224),.0026,steel,8)
    rod((x,.4975,.2245),(x,.5025,.2155),.0046,c,10)
    for s in (-1,1):box(x+.0165*s,.489,.246,.003,.021,.02,steel,.002)

# Passenger side: glove box, lock, grab rail and a fresh-air vent.
box(-.648,.545,.3035,.176,.083,.006,steel,.01)
box(-.648,.545,.3005,.169,.076,.006,wood,.009)
button(-.648,.569,.298,.0095,steel);button(-.648,.569,.286,.005,ink)
rod((-.708,.524,.297),(-.708,.524,.276),.005,steel);rod((-.588,.524,.297),(-.588,.524,.276),.005,steel)
rod((-.716,.524,.276),(-.580,.524,.276),.0062,bright,10)
box(-.648,.6015,.303,.13,.012,.008,ink,.003)
for i in range(3):mark(-.648,.5985+.003*i,.2985,.122,.001,steel)

# Horn cap over the game's flat hub. It is round, so the wheel can turn beneath it.
def horn():
    barrel(0,0,-.022,-.0125,.036,.0415,ink)
    ringlet(0,0,-.0222,.036,.004,bright)
    barrel(0,0,-.026,-.0215,.021,.024,steel)
    barrel(0,0,-.0275,-.0255,.0175,.0175,red)
tilted((.0376,.5672,.2091),math.radians(35),horn)

# Transmission tunnel: shift plate, boot, lever with the famous red button, and handbrake.
box(-.226,.293,.185,.086,.012,.15,steel,.004)
box(-.226,.3005,.185,.078,.006,.14,ink,.004)
rod((-.226,.302,.19),(-.226,.336,.186),.031,rubber,14,.011)
rod((-.226,.33,.187),(-.226,.415,.172),.0052,steel,10)
rod((-.226,.41,.173),(-.226,.443,.167),.015,wood,14,.0185)
rod((-.226,.443,.167),(-.226,.451,.1655),.0185,bright,14,.0135)
rod((-.226,.451,.1655),(-.226,.4555,.1647),.0105,red,14,.0095)
# Handbrake, hinged on the tunnel between the seats and well behind the shifter.
tilted((-.262,.2385,-.095),-math.atan2(.03,.2),lambda:box(0,0,0,.030,.012,.085,steel,.004))
rod((-.276,.250,-.108),(-.248,.250,-.108),.0125,ink,14)
for s in (-1,1):box(-.262+.0125*s,.249,-.108,.003,.024,.028,steel,.002)
rod((-.262,.250,-.108),(-.262,.2875,-.012),.0058,steel,10)
rod((-.262,.283,-.0235),(-.262,.3105,.047),.0112,ink,12,.0102)
rod((-.262,.3105,.047),(-.262,.3125,.052),.0055,bright,10)

# Headlight (amber) and jump (green) buttons on the tunnel behind the shift plate.
def pushers():
    box(0,0,0,.052,.012,.108,steel,.004);box(0,.0075,0,.045,.005,.101,ink,.004)
    for z,c in ((.0275,amber),(-.0275,green)):
        rod((0,.008,z),(0,.0135,z),.0195,steel,20,.018)
        rod((0,.0135,z),(0,.0215,z),.0145,c,20,.0135)
tilted((-.205,.258,.0425),-math.atan2(.022,.15),pushers)

# Door cards: stitched pad, chrome waist rail, pull, handle and window winder.
for x,s in ((.2925,-1),(-.7455,1)):
    box(x,.452,.05,.006,.25,.50,ink)
    box(x+s*.004,.505,.05,.008,.115,.47,wine,.012)
    for k in range(9):box(x+s*.0085,.505,-.15+.05*k,.0015,.104,.0025,ink)
    for y in (.44,.571):box(x+s*.005,y,.05,.008,.006,.49,steel,.002)
    box(x+s*.022,.408,.03,.044,.026,.25,wine,.009)
    box(x+s*.022,.4225,.03,.038,.004,.236,ink)
    rod((x+s*.004,.474,.205),(x+s*.02,.474,.205),.0105,steel,12)
    rod((x+s*.02,.474,.212),(x+s*.02,.47,.142),.0048,bright,8)
    rod((x+s*.004,.366,.225),(x+s*.016,.366,.225),.0125,steel,12)
    rod((x+s*.016,.366,.225),(x+s*.02,.393,.182),.0042,steel,8)
    rod((x+s*.018,.393,.182),(x+s*.036,.393,.182),.0075,ink,10)

# Pedal hinges below the fascia. The pedals are in model_pedals.py.
rod((-.095,.272,.558),(.138,.272,.558),.005,steel)
for x in (-.072,.028,.118):rod((x,.272,.558),(x,.30,.574),.005,steel)

# Mirror and sun visors below the windshield header.
rod((-.226,.93,.196),(-.226,.892,.188),.0045,steel)
box(-.226,.878,.186,.152,.044,.014,ink,.012)
box(-.226,.878,.178,.143,.036,.003,steel,.01)
save('SpyPanel')
