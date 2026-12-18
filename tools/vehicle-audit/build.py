"""Build local-only vehicle inspection pages from a Steam installation."""
from profiles import configure,assets
import base64, gzip, io, json, re, struct, sys, shutil, gc
from pathlib import Path
import numpy as np
import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler

here = Path(__file__).resolve().parent
game = Path(sys.argv[1]).resolve() if len(sys.argv)>1 else here.parents[2]
site = here/'site'
site.mkdir(exist_ok=True)
catalog = json.loads((here/'vehicles.json').read_text())
config = game/'BepInEx/config/com.onirismvr.vr.cfg'
def setting(key, default):
    m = re.search('^'+key+r'\s*=\s*([\d.]+)',config.read_text(),re.M) if config.exists() else None
    return float(m[1]) if m else default

def xyz(v): return np.array([v.x,v.y,v.z])
def matrix(t,root):
    q=t.m_LocalRotation
    x,y,z,w=q.x,q.y,q.z,q.w
    a=np.eye(4)
    if not root:
        a[:3,:3]=[[1-2*y*y-2*z*z,2*x*y-2*z*w,2*x*z+2*y*w],
                   [2*x*y+2*z*w,1-2*x*x-2*z*z,2*y*z-2*x*w],
                   [2*x*z-2*y*w,2*y*z+2*x*w,1-2*x*x-2*y*y]]
        a[:3,3]=xyz(t.m_LocalPosition)
    a[:3,:3]*=xyz(t.m_LocalScale)
    return a

def blob(data,dtype='<f4'):
    return base64.b64encode(np.asarray(data,dtype=dtype).tobytes()).decode()
def extract(name,file,oid,script):
    a=UnityPy.load(str(game/'Onirism_Data'/file)).file
    go=a.objects[oid].read()
    if not go.m_Name.startswith(name): raise ValueError('Asset id changed: '+go.m_Name)
    raw=next(c.component.deref().get_raw_data() for c in go.m_Component if c.component.type.name=='MonoBehaviour' and struct.unpack_from('<q',c.component.deref().get_raw_data(),20)[0]==script)
    seat=struct.unpack_from('<q',raw,40)[0]
    materials={}; parts=[]; warnings=[]; seats=[]
    def material(ref):
        if not ref or not ref.path_id:return None
        key=f'{ref.file_id}-{ref.path_id}'
        if key in materials:return key
        mat=ref.read()
        prop=mat.m_SavedProperties
        col=dict(prop.m_Colors)
        color=col.get('_BaseColor') or col.get('_Color')
        rgb=[color.r,color.g,color.b] if color else [.53,.62,.7]
        item=materials[key]=dict(name=mat.m_Name,color=rgb)
        tex=dict(prop.m_TexEnvs)
        for k in ('_BaseMap','_MainTex','_BaseColorMap','_Albedo'):
            if k not in tex or not tex[k].m_Texture.path_id:continue
            try:
                t=tex[k]; img=t.m_Texture.read().image.convert('RGB')
                img.thumbnail((768,768))
                buf=io.BytesIO();img.save(buf,'JPEG',quality=89)
                item.update(url='data:image/jpeg;base64,'+base64.b64encode(buf.getvalue()).decode(),uv=[t.m_Scale.x,t.m_Scale.y,t.m_Offset.x,t.m_Offset.y])
                break
            except Exception as e:warnings.append(str(e)[:90])
        return key
    def walk(t,mat,root=False):
        obj=t.m_GameObject.read()
        mat=mat@matrix(t,root)
        if t.m_GameObject.path_id==seat:seats.append(mat)
        if not root and not obj.m_IsActive:return
        comps={c.component.type.name:c.component for c in obj.m_Component if c.component.path_id}
        rend=comps.get('MeshRenderer') or comps.get('SkinnedMeshRenderer')
        if rend:
            try:
                r=rend.read()
                mf=comps.get('MeshFilter')
                mesh=mf.read().m_Mesh if mf else getattr(r,'m_Mesh',None)
                if mesh and mesh.path_id and r.m_Enabled:
                    m=mesh.read(); h=MeshHandler(m);h.process()
                    mats=[material(p) for p in r.m_Materials]
                    groups=[(blob(tris,'<u4'),mats[min(i,len(mats)-1)] if mats else None) for i,tris in enumerate(h.get_triangles()) if len(tris)]
                    if groups:
                        parts.append(dict(name=obj.m_Name,m=mat.tolist(),v=blob(np.array(h.m_Vertices)[:,:3]),uv=blob(np.array(h.m_UV0)[:,:2]) if h.m_UV0 else None,groups=groups))
            except Exception as e:warnings.append(obj.m_Name+': '+str(e)[:100])
        for c in t.m_Children:walk(c.read(),mat)
    walk(go.m_Component[0].component.read(),np.eye(4),True)
    if not parts or not seats:raise ValueError(f'{len(parts)} parts, {len(seats)} seats, {warnings[:2]}')
    mode='Mech' if 'mech' in name.lower() else 'Flight' if script==577 else 'Stick'
    data=dict(parts=parts,materials=materials,seat=seats[0].tolist(),warnings=warnings)
    packed=gzip.compress(json.dumps(data,separators=(',',':')).encode(),compresslevel=3)
    (site/(name+'.js')).write_text('receive("'+base64.b64encode(packed).decode()+'")')
    print(name,mode,len(parts),len(materials),len(warnings),warnings[:1],flush=True)
    return configure(dict(id=name,mode=mode,parts=len(parts),warnings=len(warnings)))

def publish():
    for f in ('index.html','viewer.js','gallery.html'):shutil.copy(here/f,site/f)
    shutil.copy(here/'node_modules/three/build/three.cjs',site/'three.js')
    shutil.copy(here/'node_modules/three/LICENSE',site/'three-license.txt')
    (site/'catalog.js').write_text('const spec='+json.dumps(dict(assets=assets(),vehicles=items,limit=setting('SteeringMaxAngle',120)))+';')
items=[]
for name in sorted(catalog,key=lambda k:(k not in ('Moon_Rover','Mobile_Drill','Jeep_car','Kart'),k)):
    if sys.argv[2:] and name not in sys.argv[2:]:continue
    try: items.append(extract(name,*catalog[name]))
    except Exception as e: print('FAILED',name,e,flush=True)
    gc.collect()
if not items:raise SystemExit('No models extracted')
publish()
