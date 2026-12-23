"""Bake cockpit trim and dial faces. Only the fill, needle and live values change at runtime."""
import digital
import csv, math, subprocess, sys, tempfile
from pathlib import Path

game=Path(__file__).resolve().parents[2]/'src/OnirismVR/Game'
out=game/'Dials'
out.mkdir(exist_ok=True)
def circle(x,y,r,fill):
    return f'<circle cx="{x}" cy="{y}" r="{r}" fill="{fill}"/>'
def path(d,c):
    return f'<path d="{d}" fill="{c}"/>'
def rect(x,y,w,h,r,c):
    return f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="{r}" fill="{c}"/>'
def text(x,y,size,s,col):
    return f'<text x="{x}" y="{y}" text-anchor="middle" font-family="DejaVu Sans" font-weight="bold" font-size="{size}" fill="{col}">{s}</text>'
def make(style,trim,fill,tag,kind,bias,display=None):
    a='#'+trim; b='#'+fill
    ink='#171a1d'
    round_dial=kind!='panel'
    h=640 if round_dial else 224
    art=f'<svg xmlns="http://www.w3.org/2000/svg" width="640" height="{h}"><defs><linearGradient id="rim" x2="0" y2="1"><stop stop-color="#fff9df"/><stop offset=".24" stop-color="{a}"/><stop offset=".62" stop-color="{b}"/><stop offset="1" stop-color="{a}"/></linearGradient></defs>'
    if kind=='cadillac':
        # Long glass lens with concentric chrome lips and two calibrated scales.
        art=art.replace('height="640"','height="164"')
        art+='''<defs>
        <linearGradient id="nickel" x2="0" y2="1"><stop stop-color="#635c56"/><stop offset=".09" stop-color="#fff9de"/><stop offset=".34" stop-color="#a7a69e"/><stop offset=".58" stop-color="#514c4a"/><stop offset=".82" stop-color="#edeada"/><stop offset="1" stop-color="#77716c"/></linearGradient>
        <linearGradient id="lens" x2="0" y2="1"><stop stop-color="#0a1013"/><stop offset=".33" stop-color="#36403e"/><stop offset=".36" stop-color="#23302e"/><stop offset=".8" stop-color="#131a1a"/><stop offset="1" stop-color="#373a35"/></linearGradient></defs>'''
        for inset,color in [(0,'url(#nickel)'),(6,'#0c1012'),(9,'url(#nickel)'),(12,'url(#lens)')]:
            art+=rect(inset,inset,640-2*inset,164-2*inset,36-inset,color)
        ivory='#fef3cf'
        for i in range(41):
            x=43+554*i/40
            art+=rect(x-(2 if i%4==0 else 1),52,4 if i%4==0 else 2,23 if i%4==0 else 14 if i%2==0 else 9,0,ivory)
            if i%4==0:art+=text(x,45,24,i*5,ivory)
        art+=rect(25,74,590,2,0,ivory)
        for mph in range(0,121,5):
            x=43+554*mph*1.609344/200
            art+=rect(x-1,77,2,11 if mph%20==0 else 5,0,'#9bd4ca')
            if mph%20==0:art+=text(x,105,17,mph,'#9bd4ca')
        art+=text(192,137,19,'KM/H',ivory)+text(448,137,16,'MPH','#9bd4ca')
        art+=rect(269,111,102,40,5,'url(#nickel)')+rect(273,115,94,32,2,'#090b0b')
        for x in (45,481):
            for y in (120,127,134):art+=rect(x,y,114,2,1,'url(#nickel)')
        return art+'</svg>'
    if kind=='fascia':
        art=art.replace('height="640"','height="272"')
        art+=path('M0 80L92 31 218 12 320 4 422 12 548 31 640 80V272H0Z','#25272a')
        for x in [4,119,253,378,515,636]:
            art+=rect(x,57,2,209,0,'#121416')
            for y in [91,262]:art+=circle(x+1,y,3,'#96938b')+rect(x-1,y-1,4,2,0,ink)
        for x in [61,180,315,454]:
            art+=rect(x-51,212,102,25,4,'#101215')
            for i in range(5):
                k=x-40+20*i
                art+=circle(k,224,7,'#595c5a')+circle(k,224,5,'#292a2c')+rect(k-2,216,4,9,2,'#f4dfc3')
        for y,label in [(109,'COM'),(153,'NAV')]:
            art+=rect(525,y,101,36,3,'#111417')+text(550,y+22,11,label,'#ded9be')+circle(604,y+17,11,'#858585')+circle(604,y+17,8,'#332e28')
        art+=text(318,55,13,'C E S S N A','#ded9be')
    elif round_dial:
        # Different scales, case profiles, numerals and pointers for each family.
        light=style in ('brass','snow','polar','nautical','dive','prop','field','duck')
        dial={'shell':'#401c16','armor':'#142d25','aqua':'#003c48','azure':'#102847','reactor':'#290f16','wing':'#40101e','arcade':'#351435','sport':'#161d28','swamp':'#302314','moto':'#291d18','reaper':'#11273b'}.get(style,'#171c20')
        fg='#42291d' if light else '#fff7df'
        if light:dial={'brass':'#efd8a7','prop':'#e1bf89','polar':'#c5ebed','field':'#d3cdac','dive':'#d0f5ee'}.get(style,'#fff0cd')
        for r,c in [(319,ink),(308,'url(#rim)'),(282,ink),(273,a),(263,dial)]:art+=circle(320,320,r,c)
        if style in ('shell','armor','hazard','aviation','test','field','swamp'):
            for angle in range(45,360,90):
                art+=f'<g transform="rotate({angle} 320 320)">'+circle(320,24,11,ink)+rect(312,22,16,4,1,a)+'</g>'
        if kind=='heading' or style=='brass':
            for i in range(32):
                art+=f'<g transform="rotate({i*11.25} 320 320)">'+rect(317,66,6,29 if i%4 else 46,1,fg)+'</g>'
            for i,label in enumerate('NESW'):
                if i==2:continue
                rad=math.radians(i*90)
                art+=text(320+175*math.sin(rad),336-175*math.cos(rad),52,label,'#e74532' if i==0 else fg)
                art+=f'<g transform="rotate({90*i} 320 320)">'+path('M320 176L350 320H320Z',b)+path('M320 176L290 320H320Z',a)+'</g>'
            art+=text(320,542,29,'HULL' if style=='brass' else 'HDG',fg)
        else:
            segments={'hazard':20,'shell':16,'armor':24,'sport':32,'wing':20,'azure':20,'arcade':12,'swamp':28,'reactor':16,'test':24,'polar':20}.get(style,40)
            for i in range(segments+1):
                angle=-110+220*i/segments
                col='#ff502a' if (i>segments*.83 if kind=='speed' else i<segments*.2) else (b if light else a)
                major=i%(segments//4)==0
                w=14 if major else 310/segments
                length=49 if major else (34 if segments<30 else 22)
                art+=f'<g transform="rotate({angle} 320 320)">'+rect(320-w/2,78,w,length,2,col)+'</g>'
            for i in range(5):
                rad=math.radians(-110+55*i)
                art+=text(320+168*math.sin(rad),329-168*math.cos(rad),31,i*(40 if kind=='speed' else 25),fg)
            art+=text(320,249,44,tag,fg)
            if style in ('shell','armor','reactor','wing','azure'):
                art+=path('M239 276H289L320 295 351 276H401L320 318Z',a)
            if style in ('sport','snow','polar','dive','swamp','nautical'):
                for dy in [0,18]:art+=path(f'M255 {269+dy}q15 -12 31 0t31 0t31 0t31 0v9q-15 12 -31 0t-31 0t-31 0t-31 0Z',b)
        art+=circle(320,320,22,'url(#rim)')+circle(320,320,12,ink)
    else:
        if style in ('lunar','pulse'):
            art+=rect(0,0,640,224,11,'#192431')+rect(5,5,630,214,7,'#31485a')
            art+=rect(16,14,608,196,5,'#10212a')
            for x in range(90,556,19):art+=rect(x,23,13,9,1,'#8be7e8')
            for x in (38,578):
                for y in (42,67,92,117):art+=rect(x,y,24,13,2,'#dd9044' if y==42 else '#95c4cf')
            art+=circle(50,171,19,'#c8e4f3')+circle(59,163,17,'#10212a') if style=='lunar' else path('M28 180L48 140H69L50 168H68L33 202L42 180Z',a)
        elif style=='race':
            art+=path('M0 0H640L580 224H60Z','#261b29')
            for x in range(80,556,24):art+=rect(x,16,19,16,4,'#f79ddc' if x<410 else '#ffc665')
            for x in (20,577):
                for j in range(5):
                    for i in range(3):
                        if (i+j)%2==0:art+=rect(x+i*14,44+j*14,14,14,0,a)
            art+=path('M52 151H286L260 205H76Z',b)
        elif style=='retro':
            art+=rect(0,0,640,224,38,'url(#rim)')+rect(13,13,614,198,29,'#30171a')
            for x in (48,592):
                art+=circle(x,91,32,'url(#rim)')+circle(x,91,25,ink)+rect(x-3,68,6,17,2,a)
            for y in (27,142,201):art+=rect(81,y,478,4,2,a)
        elif style=='duck':
            art+=rect(0,0,640,224,104,'#e89119')+rect(11,11,618,202,96,'#4e2b09')
            for x in (56,584):
                art+=circle(x,86,23,a)+circle(x+4,82,6,ink)+circle(x+15,99,10,'#ff701a')
            for x in range(104,542,48):art+=path(f'M{x} 27q12 -13 24 0t24 0v6q-12 13 -24 0t-24 0Z',a)
        elif style=='pumpkin':
            art+=rect(0,0,640,224,68,'#94381c')+rect(11,8,618,204,61,'#321c26')
            for x in (47,591):
                art+=path(f'M{x-28} 118l30 -70 26 70Z','#ffb126')
            for x in range(80,543,52):art+=path(f'M{x} 16h43l-21 23Z',a)
        elif style=='steel':
            art+=rect(0,0,640,224,8,'#606963')+rect(7,7,626,210,7,'#252e27')
            for x in (39,601):
                for y in (39,185):art+=circle(x,y,16,'#808a7e')+rect(x-10,y-3,20,6,1,ink)
            for x in range(90,550,47):art+=rect(x,18,3,21,0,a)
        else:
            art+=path('M27 0H613L640 27V197L613 224H27L0 197V27Z',a)+rect(8,8,624,208,23,ink)
            for x in (22,566):
                for y in range(50,170,34):art+=path(f'M{x} {y+20}l48 -20v20l-48 20Z',a)
        art+=text(189,185,34,tag,a)
    return art+'</svg>'

seen=set()
for row in csv.reader((game/'Instruments.csv').open()):
    key=row[10]+'-'+row[14]
    if key in seen or sys.argv[1:] and row[10] not in sys.argv[1:]:continue   # name styles to bake only those
    seen.add(key)
    with tempfile.TemporaryDirectory() as tmp:
        svg=Path(tmp)/'face.svg'
        svg.write_text(digital.face(row) if row[16:17]==["digital"] else make(*row[10:17]))
        subprocess.run(['inkscape',str(svg),'-o',str(out/(key+'.png'))],check=True)

if sys.argv[1:]:sys.exit()

# Full UV replacement for the drill's recessed, rounded 20-vertex display.
art='<svg xmlns="http://www.w3.org/2000/svg" width="1024" height="220">'+rect(0,0,1024,220,0,'#25211b')
art+=rect(6,6,1012,208,34,'#d39621')+rect(14,14,996,192,30,'#352f26')
for x in (146,881):
    art+=circle(x,87,79,'#161513')
for x in (284,647):
    for y in range(28,182,32):art+=path(f'M{x} {y}h63l-22 20h-63Z','#ecad28')
art+=text(496,89,49,'BORER','#ffce54')+text(496,128,21,'DRIVE   •   SYSTEMS','#efe5cb')
for x in (38,986):
    for y in (39,181):art+=circle(x,y,11,'#afa88e')+rect(x-8,y-2,16,4,0,'#141414')
with tempfile.TemporaryDirectory() as tmp:
    svg=Path(tmp)/'face.svg';svg.write_text(art+'</svg>')
    subprocess.run(['inkscape',str(svg),'-o',str(out/'drill.png')],check=True)

with tempfile.TemporaryDirectory() as tmp:
    svg=Path(tmp)/'digits.svg'
    svg.write_text(digital.digits())
    subprocess.run(['inkscape',str(svg),'-o',str(out/'digits.png')],check=True)
