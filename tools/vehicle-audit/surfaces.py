"""Bake original surface maps and UVs for the cockpit fittings. Run after Blender exports."""
import csv,struct
from pathlib import Path
import numpy as np
from PIL import Image
root=Path(__file__).resolve().parents[2]/'src/OnirismVR/Game'
colors=set()
for file in sorted(root.glob('*.bin')):
    buf=bytearray(file.read_bytes())
    count,groups=struct.unpack_from('<II',buf)
    # Blender's wheel export is position-only. Keep its input separate from UV data.
    stride=12 if file.stem=='EctoWheel' else 20
    xyz=np.ndarray((count,3),'<f4',buf,8,(stride,4)).copy()
    uv=np.zeros((count,2),'<f4')
    offset=8+stride*count
    for _ in range(groups):
        key=buf[offset:offset+3].hex()
        size=struct.unpack_from('<I',buf,offset+3)[0]
        idx=np.frombuffer(buf,'<u2',size,offset+7)
        offset+=7+size*2
        if key=='ffffff':
            uv[idx]=np.ndarray((count,2),'<f4',buf,20,(20,4))[idx]
            continue
        if key!='ff00ff':colors.add(key)
        # The flat-shaded exports split at face boundaries. Project each island
        # onto its dominant plane and leave a gutter between atlas swatches.
        parent={int(i):int(i) for i in idx}
        def find(i):
            while parent[i]!=i:
                parent[i]=parent[parent[i]]
                i=parent[i]
            return i
        for a,b,c in idx.reshape(-1,3):
            parent[find(b)]=find(a);parent[find(c)]=find(a)
        islands={}
        for i in parent:islands.setdefault(find(i),[]).append(i)
        for indices in islands.values():
            points=xyz[indices]
            if file.stem=='EctoWheel' and len(indices)>10:
                xy=points[:,:2]
            else:
                _,_,basis=np.linalg.svd(points-points.mean(0),full_matrices=False)
                xy=points@basis[:2].T
            span=np.ptp(xy,axis=0)
            uv[indices]=(.5+.85*(xy-xy.mean(0))/np.maximum(span,.008)).clip(.06,.94)
    assert offset==len(buf)
    file.with_suffix('.uv').write_bytes(uv.tobytes())
colors.update(r[5].lower() for r in csv.reader((root/'Fittings.csv').open()))
colors.update(r[2].lower() for r in csv.reader((root/'Trims.csv').open()) if len(r)>3)
colors=sorted(colors)
assert len(colors)<=32
(root/'Surfaces.txt').write_text('\n'.join(colors)+'\n')
rng=np.random.default_rng(172)
n=128
y,x=np.mgrid[:n,:n]
maps=[np.zeros((4*n,8*n,c),dtype=np.uint8) for c in (3,3,4)]
for i,key in enumerate(colors):
    rgb=np.array(list(bytes.fromhex(key)),float)
    metal=key in ('afb7bd','a8adb0','b68137','f6ce76','ac9179','827064')
    rubber=key in ('201f25','39363c','28232b')
    grain=rng.normal(size=(n,n))
    cloud=np.array(Image.fromarray(rng.normal(size=(12,12)).astype('f')).resize((n,n),Image.Resampling.BICUBIC))
    if metal:
        height=grain*.045+rng.normal(size=(n,1))*.075+cloud*.06
        value=.87+height+cloud*.05
        gloss=.68+height*.65
    elif rubber:
        grip=np.maximum(0,np.cos((x+y)*.61)*np.cos((x-y)*.61))
        height=grain*.055+grip*.34
        value=1+grain*.07+cloud*.07+grip*.35
        gloss=.23+grip*.11+cloud*.03
    elif key=='553122':
        height=.09*np.sin(y*.8+4*np.sin(x*.05)+cloud)+grain*.04
        value=1+height*1.4+cloud*.09
        gloss=.43+height
    else:
        wear=np.maximum(0,cloud+grain*.32-1.45)
        height=grain*.035+cloud*.035-wear*.17
        value=.95+cloud*.047+grain*.021-wear*.12
        gloss=.48+cloud*.04-wear*.21
    dy,dx=np.gradient(height)
    normal=np.stack([-dx,dy,np.ones_like(dx)],axis=2)
    normal/=np.linalg.norm(normal,axis=2,keepdims=True)
    m=np.full_like(gloss,.81 if metal else .025)
    # R/A = Unity metal/smoothness, G/B = Three roughness/metal.
    for target,data in zip(maps,[value[:,:,None]*rgb,127.5*(normal+1),255*np.stack([m,1-gloss,m,gloss],2)]):
        row,col=divmod(i,8)
        target[row*n:row*n+n,col*n:col*n+n]=data.clip(0,255).astype(np.uint8)
for name,data in zip(('Color','Normal','Metal'),maps):
    Image.fromarray(data).save(root/('Surface'+name+'.png'))

# Independent detail maps for the four quadrants of the cabin upholstery/trim atlas.
y,x=np.mgrid[:512,:512]
grain=rng.normal(size=x.shape)
floor=(x>=256)&(y<256)
hardware=y>=256
relief=np.where(floor,.32*np.cos(x*.59),np.where(hardware,.02,.07)*grain)
dy,dx=np.gradient(relief)
normal=np.stack([-dx,dy,np.ones_like(dx)],axis=2)
normal/=np.linalg.norm(normal,axis=2,keepdims=True)
gloss=np.where(floor,.17,np.where(hardware,.54,.34))+grain*.025
metal=np.where(hardware,.46,0.)
for key,data in [('TrimNormal',127.5*(normal+1)),('TrimMetal',255*np.stack([metal,1-gloss,metal,gloss],2))]:
    Image.fromarray(data.clip(0,255).astype(np.uint8)).save(root/('Surface'+key+'.png'))
