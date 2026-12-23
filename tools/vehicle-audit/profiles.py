"""Use the same measured cockpit coordinates and artwork as the plugin."""
import base64
import csv
import struct
from pathlib import Path

game=Path(__file__).resolve().parents[2]/'src/OnirismVR/Game'
with (game/'Cockpits.csv').open() as src:
    profiles={row[0]:row[1:] for row in list(csv.reader(src))[1:]}
with (game/'Instruments.csv').open() as src:
    instruments=list(csv.reader(src))

with (game/'Fittings.csv').open() as src:
    fittings={row[0]:row[1:] for row in csv.reader(src)}

with (game/'Trims.csv').open() as src:
    trims=[row for row in csv.reader(src) if len(row)>3]

with (game/'Pedals.csv').open() as src:
    pedals=[row for row in csv.reader(src) if len(row)>6]

def assets():
    models={key:model(key) for key in ['EctoWheel','EctoCabin','PilotGrip','StickSocket','MantaSocket','JetSocket','Binnacle','SledPanel','ReactorPanel','ReaperPanel','SpyPanel']+sorted({row[1] for row in trims}|{row[2] for row in pedals if row[2]})}
    models['drill']='data:image/png;base64,'+base64.b64encode((game/'Dials'/'drill.png').read_bytes()).decode()
    models['trim']='data:image/jpeg;base64,'+base64.b64encode((game/'EctoTrim.jpg').read_bytes()).decode()
    models['tiles']=(game/'Surfaces.txt').read_text().splitlines()
    models['digits']='data:image/png;base64,'+base64.b64encode((game/'Dials'/'digits.png').read_bytes()).decode()
    for key in ('Color','Normal','Metal','TrimNormal','TrimMetal'):
        models[key]='data:image/png;base64,'+base64.b64encode((game/('Surface'+key+'.png')).read_bytes()).decode()
    return models

def model(name):
    with (game/(name+'.bin')).open('rb') as f:
        count,groups=struct.unpack('<II',f.read(8))
        uv=None
        if name=='EctoWheel':
            v=base64.b64encode(f.read(count*12)).decode()
        else:
            rows=list(struct.iter_unpack('<12s8s',f.read(count*20)))
            v,uv=[base64.b64encode(b''.join(column)).decode() for column in zip(*rows)]
        uv=base64.b64encode((game/(name+'.uv')).read_bytes()).decode()
        parts=[]
        for _ in range(groups):
            color=f.read(3).hex()
            size=struct.unpack('<I',f.read(4))[0]
            indices=struct.unpack('<%sH'%size,f.read(size*2))
            parts.append([base64.b64encode(struct.pack('<%sI'%size,*indices)).decode(),color])
        return dict(name=name,v=v,uv=uv,groups=parts)

def configure(v):
    name=v['id']
    default=v['mode'] if v['mode'] in ('Flight','Mech') else 'Stick'
    eye,mode,*part=profiles.get(name,[65,default])
    v.update(mode=mode,eye=int(eye))
    if part:v['control']=[part[0],*map(float,part[1:])]
    v.pop('custom',None)
    if name in fittings:
        style,x,y,z,tint,yaw=fittings[name]
        v['kit']=dict(style=style,pos=list(map(float,[x,y,z])),color=tint)
    v['trims']=[dict(name=mesh,color=tint,turns=kind=='wheel') for id,mesh,tint,kind in trims if id==name]
    v['pedals']=[dict(role=role,name=mesh,pos=list(map(float,[x,y,z])),color=tint) for id,role,mesh,x,y,z,tint in pedals if id==name]
    v.pop('panel',None)
    v['dials']=[]
    for row in instruments:
        if name!=row[0]:continue
        face=game/'Dials'/(row[10]+'-'+row[14]+'.png')
        v['dials'].append(dict(digital=row[16:17]==['digital'],outline=[[int(v) for v in pt.split(':')] for pt in row[19].split()] if len(row)>19 else [],fields=row[20].split() if len(row)>20 else [],roll=float(row[17]) if len(row)>17 else 0,ink='#'+row[11],style=row[10],name=row[1],count=int(row[2]),width=float(row[3]),center=list(map(float,row[4:7])),
            normal=list(map(float,row[7:10])),bias=float(row[15]),kind=row[14],fill='#'+row[12],
            url='data:image/png;base64,'+base64.b64encode(face.read_bytes()).decode()))
    return v
