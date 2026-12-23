"""Run in Blender to rebuild the pedals placed by Pedals.csv. The origin is the hinge: VRFeet.cs turns them about it.
The ball of the foot rests at (0, -.072, -.034) on a hung pedal and (0, .070, -.034) on a floor pedal."""
from pathlib import Path
source=(Path(__file__).resolve().parent/'model_spy.py').read_text()
exec(source.split('# Walnut fascia')[0])
LEAN=math.radians(38)
def pedal(name,y,w,h,wide):
    # the plate's face passes through the contact point
    c=(0,y-.0095*sin(LEAN),-.034+.0095*cos(LEAN))
    def draw():
        box(0,0,0,w,h,.009,steel,.005);box(0,0,-.006,w*.88,h*.9,.005,rubber,.004)
        n=max(3,round(h/.019))
        for i in range(n):mark(0,h*.76*(i/(n-1)-.5),-.0092,w*.68,.0024,steel)
    tilted(c,LEAN,draw)
    rod((0,0,0),(0,c[1],c[2]+.006),.0055,steel,8)
    rod((-wide/2,0,0),(wide/2,0,0),.0075,ink,12)
    for s in (-1,1):rod((s*wide/2,0,0),(s*(wide/2+.003),0,0),.0095,steel,12)
    save(name)
pedal('PedalHung',-.072,.048,.050,.030)
pedal('PedalHungGas',-.072,.036,.086,.026)
pedal('PedalFloor',.070,.052,.078,.040)

# An extension block for a pedal the driver cannot reach. VRFeet.cs bolts it on the plate and scales its depth, .05 here.
box(0,0,-.022,.046,.056,.044,'FF00FF',.005);box(0,0,-.0465,.044,.054,.007,rubber,.005)
for y in (-.017,0,.017):mark(0,y,-.0502,.032,.0024,steel)
for x in (-1,1):box(x*.0235,0,-.022,.0025,.018,.046,steel,.002)
save('PedalBlock')
