"""Run in Blender to rebuild the embedded Ecto steering assembly."""
from pathlib import Path
import bpy,math,struct,os
from math import pi,sin,cos
from mathutils import Vector
verts=[]; faces=[]; colors=[]
def face(points,col):
 faces.append(tuple(points)); colors.append(col)
def lathe(profile,color,n=36,x=0,y=0):
 base=len(verts)
 for r,z in profile:
  for i in range(n):
   a=i*2*pi/n; verts.append((x+r*cos(a),y+r*sin(a),z))
 for j in range(len(profile)-1):
  for i in range(n):
   a=base+j*n+i;b=base+j*n+(i+1)%n
   face([a,b,b+n,a+n],color)
def tube(r,z,radius,col):
 lathe([(r+radius*cos(a*pi/3),z+radius*sin(a*pi/3)) for a in range(7)],col,32 if r>.12 else 20)
def disc(r,z0,z1,col,x=0,y=0):
 b=min(.002,r*.15)
 if r<.01:
  lathe([(r,z0),(r,z1)],col,6,x,y)
  first=len(verts)-12
  face(list(range(first+5,first-1,-1)),col)
  return
 lathe([(.00001,z0),(r-b,z0),(r,z0+b),(r,z1-b),(r-b,z1),(.00001,z1)],col,12,x,y)
black='28232B';ivory='F4E3B9';steel='A8ADB0';red='BE2830'
tube(.151,0,.014,black)
tube(.151,-.011,.0045,ivory)
tube(.139,0,.003,steel)
tube(.102,-.019,.0038,steel)
for ang in (0,pi,pi*1.5):
 c=cos(ang);s=sin(ang)
 def spoke(start,end,w0,w1,front,back,col):
  i=len(verts)
  for z in (front,back):
   for x,y in ((start,-w0),(end,-w1),(end,w1),(start,w0)):
    verts.append((x*c-y*s,x*s+y*c,z))
  for ids in ((3,2,1,0),(4,5,6,7),(0,1,5,4),(1,2,6,5),(2,3,7,6),(3,0,4,7)):face([i+j for j in ids],col)
 spoke(.022,.148,.024,.012,-.009,.01,steel)
 spoke(.044,.14,.012,.006,-.011,-.008,ivory)
 for q in (.063,.082,.102):
  disc(.004,-.016,-.01,black,q*c,q*s)
 disc(.005,-.021,-.008,steel,.102*c,.102*s)
disc(.051,-.021,.041,black);disc(.044,-.027,-.02,steel)
disc(.038,-.03,-.026,ivory);disc(.033,-.035,-.029,red)
tube(.021,-.035,.002,ivory)
disc(.009,-.038,-.035,steel)
disc(.032,.041,.206,black);disc(.047,.053,.084,steel)
disc(.056,.081,.19,black);disc(.071,.197,.245,steel)
mesh=bpy.data.meshes.new('Ecto touring wheel')
mesh.from_pydata(verts,[],faces);mesh.update()
obj=bpy.data.objects.new('Ecto • ivory horn ring and column',mesh)
scene=bpy.data.scenes.new('Onirism Ecto');scene.collection.objects.link(obj)
palette=list(dict.fromkeys(colors))
for col in palette:
 mat=bpy.data.materials.new(col);mat.use_nodes=True
 bsdf=next(n for n in mat.node_tree.nodes if n.type=='BSDF_PRINCIPLED')
 bsdf.inputs['Base Color'].default_value=tuple((i/255)**2.2 for i in bytes.fromhex(col))+(1,)
 bsdf.inputs['Metallic'].default_value=.75 if col==steel else .08
 mesh.materials.append(mat)
for poly,col in zip(mesh.polygons,colors):poly.material_index=palette.index(col)
mesh.calc_loop_triangles()
dest=Path(__file__).resolve().parents[2]/'src/OnirismVR/Game/EctoWheel.bin'
with open(dest,'wb') as f:
 f.write(struct.pack('<II',len(mesh.vertices),len(palette)))
 for v in mesh.vertices:f.write(struct.pack('<3f',*v.co))
 for k,col in enumerate(palette):
  ids=[i for t in mesh.loop_triangles if t.material_index==k for i in t.vertices]
  f.write(bytes.fromhex(col)+struct.pack('<I',len(ids))+struct.pack('<%sH'%len(ids),*ids))

print(len(mesh.vertices),len(mesh.loop_triangles),os.path.getsize(dest))
