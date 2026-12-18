"""Blender source for the Ecto cabin, swivel and grip. Coordinates use the driver's seat as origin."""
import bpy,math,struct,os
from pathlib import Path
from math import pi,cos,sin
from mathutils import Vector
dest=Path(__file__).resolve().parents[2]/'src/OnirismVR/Game'
ink='201F25';rubber='39363C';steel='AFB7BD';bright='EBE1CB';wine='81292C';red='BC3D36';tan='DBC7A5';accent='FF00FF';atlas='FFFFFF'
scene=bpy.data.scenes.new('Cockpit parts')
verts=[];uv=[];faces=[];colors=[]
def face(points,col,coords=None):
    i=len(verts);verts.extend(points);faces.append(tuple(range(i,len(verts))));colors.append(col)
    uv.extend(coords or [(0,0)]*len(points))
def panel(points,quadrant):
    x,y=[(.01,.51),(.51,.51),(.002,.002),(.51,.01)][quadrant]
    span=.496 if quadrant==2 else .48
    face(points,atlas,[(x,y),(x,y+span),(x+span,y+span),(x+span,y)])
def mark(x,y,z,w,h,col):
    face([(x-w/2,y-h/2,z),(x-w/2,y+h/2,z),(x+w/2,y+h/2,z),(x+w/2,y-h/2,z)],col)
def box(x,y,z,w,h,d,col,r=0):
    a=w/2;b=h/2
    path=[(-a,-b),(-a,b),(a,b),(a,-b)] if not r else [(-a,-b+r),(-a,b-r),(-a+r,b),(a-r,b),(a,b-r),(a,-b+r),(a-r,-b),(-a+r,-b)]
    front=[(x+u,y+v,z-d/2) for u,v in path];back=[(xx,yy,z+d/2) for xx,yy,_ in front]
    face(front,col);face(back[::-1],col)
    for i in range(len(path)):face([front[i-1],back[i-1],back[i],front[i]],col)
def rod(a,b,r,col,n=8,tip=None):
    p=Vector(a);q=Vector(b);v=(q-p).normalized();u=v.orthogonal().normalized();w=v.cross(u)
    path=[cos(i*2*pi/n)*u+sin(i*2*pi/n)*w for i in range(n)]
    lo=[tuple(p+r*k) for k in path];hi=[tuple(q+(tip or r)*k) for k in path]
    face(lo[::-1],col);face(hi,col)
    for i in range(n):face([lo[i-1],lo[i],hi[i],hi[i-1]],col)
def button(x,y,z,r,c):
    rod((x,y,z),(x,y,z-.014),r,c,10)
def save(name):
    mesh=bpy.data.meshes.new(name);mesh.from_pydata(verts,[],faces);mesh.update()
    obj=bpy.data.objects.new(name,mesh);scene.collection.objects.link(obj)
    layer=mesh.uv_layers.new()
    for loop in mesh.loops:layer.data[loop.index].uv=uv[loop.vertex_index]
    palette=list(dict.fromkeys(colors))
    for col in palette:
        mat=bpy.data.materials.new(name+' '+col);mat.use_nodes=True
        bs=next(n for n in mat.node_tree.nodes if n.type=='BSDF_PRINCIPLED')
        bs.inputs['Base Color'].default_value=tuple((c/255)**2.2 for c in bytes.fromhex(col))+(1,)
        if col==atlas:
            tex=mat.node_tree.nodes.new('ShaderNodeTexImage');tex.image=bpy.data.images.load(str(dest/'EctoTrim.jpg'),check_existing=True)
            mat.node_tree.links.new(tex.outputs['Color'],bs.inputs['Base Color'])
        mesh.materials.append(mat)
    for poly,col in zip(mesh.polygons,colors):poly.material_index=palette.index(col)
    mesh.calc_loop_triangles()
    with (dest/(name+'.bin')).open('wb') as f:
        f.write(struct.pack('<II',len(verts),len(palette)))
        for v in mesh.vertices:f.write(struct.pack('<5f',*v.co,*uv[v.index]))
        for k,col in enumerate(palette):
            ids=[i for t in mesh.loop_triangles if t.material_index==k for i in t.vertices]
            f.write(bytes.fromhex(col)+struct.pack('<I',len(ids))+struct.pack('<%sH'%len(ids),*ids))
    print(name,len(verts),len(mesh.loop_triangles))
    verts.clear();uv.clear();faces.clear();colors.clear()

# Two-tone bench, seat piping and ribbed floor.
box(.306,-.108,-.45,1.43,.046,2.94,ink)
for x in (-.01,.62):
    panel([(x-.294,-.084,.02),(x-.294,-.084,.84),(x+.294,-.084,.84),(x+.294,-.084,.02)],1)
for z in (-.055,-1.035):
    box(.306,-.033,z,1.17,.108,.435,wine,.031)
    box(.306,.022,z+.018,1.17,.002,.397,tan)
    box(.306,.244,z-.192,1.17,.454,.104,wine,.046)
    box(.306,.445,z-.192,1.16,.018,.11,tan,.007)
    for x in (.017,.595):
        panel([(x-.271,.024,z-.139),(x-.271,.024,z+.16),(x+.271,.024,z+.16),(x+.271,.024,z-.139)],0)
        panel([(x-.27,.058,z-.139),(x-.27,.421,z-.139),(x+.27,.421,z-.139),(x+.27,.058,z-.139)],0)
# Door cards, pull handles, window trim and pillars.
for x,s in [(-.316,1),(.928,-1)]:
    box(x,.1555,-.51,.065,.481,2.5,wine)
    for z in (.075,-.866):
        panel([(x+.034*s,.12,z-.401),(x+.034*s,.383,z-.401),(x+.034*s,.383,z+.401),(x+.034*s,.12,z+.401)],0)
        box(x+.042*s,.28,z,.025,.049,.44,bright,.012)
        box(x+.065*s,.299,z,.066,.037,.27,wine,.012)
        rod((x+.043*s,.368,z+.171),(x+.043*s,.368,z+.305),.011,steel)
    for y,h,c in [(.428,.064,bright),(.466,.012,steel),(.4815,.019,ink),(.112,.014,steel)]:
        box(x+.019*s,y,-.51,.07,h,2.50,c)
    for z in (-1.415,-.408,.542):
        rod((x,.464,z),(x+.075*s,.974,z-.078),.032,tan,8)
    rod((x+.077*s,.967,-1.51),(x+.077*s,.967,.483),.024,bright)
box(.306,.994,-.482,1.05,.069,2.02,tan)
for z in (-1.15,-.71,-.27,.17):box(.306,.954,z,1.05,.012,.025,bright)
box(.306,.945,-.28,.15,.022,.09,steel,.009)
box(.306,.931,-.28,.122,.012,.065,bright)
# Wraparound instrument panel and an inset wide driver cluster.
# Extrude one continuous dash profile from the toe board to the windshield.
outline=[(-.005,.705),(.209,.705),(.209,.493),(.291,.493),(.296,.496),
         (.311,.496),(.311,.518),(.445,.518),(.445,.490),(.464,.490),
         (.464,.495),(.509,.495),(.526,.515),(.526,.892),(-.005,.892)]
edges=[rubber,ink,ink,ink,bright,wine,wine,steel,steel,steel,ink,ink,ink,wine,rubber]
left=[(-.28,y,z) for y,z in outline];right=[(.892,y,z) for y,z in outline]
for i,c in enumerate(edges):
    j=(i+1)%len(edges)
    face([left[i],left[j],right[j],right[i]],c)
face(left[::-1],wine);face(right,wine)
# Padded projecting hood with a rolled chrome leading edge. Cross-sections
# share boundaries so the return beneath the brow meets the instrument recess.
profile=[(-.228,.458),(-.218,.508),(-.196,.537),(-.162,.549),(.162,.549),(.196,.537),(.218,.508),(.228,.458)]
def arch(scale,z):
    return [(x*scale,.458+(y-.458)*scale,z) for x,y in profile]
brow=[(1.1,.574,ink),(1.14,.428,ink),(1.11,.414,steel),(1.055,.414,bright),(1.035,.425,rubber),(1,.449,ink)]
for (a,z,col),(b,d,_) in zip(brow,brow[1:]):
    A,B=arch(a,z),arch(b,d)
    for k in range(1,len(A)):face([A[k-1],A[k],B[k],B[k-1]],col)
face(arch(1,.449)+[(.197,.421,.449),(-.197,.421,.449)],ink)
box(0,.438,.483,.429,.037,.068,steel,.015)
box(0,.438,.445,.398,.025,.008,rubber,.01)
for side in (-1,1):
    x=.195*side
    for z,r,c in [(.449,.022,steel),(.435,.017,ink),(.421,.011,bright)]:button(x,.486,z,r,c)
    for y in (.433,.439,.445):mark(.13*side,y,.440,.12,.002,steel)
    # Two ribbed switch banks below the dash lip.
    box(.157*side,.359,.511,.155,.063,.014,steel,.014)
    box(.157*side,.359,.501,.148,.053,.006,rubber,.009)
    for u in (.105,.157,.209):
        button(side*u,.359,.498,.018,steel)
        button(side*u,.359,.484,.013,ink)
        mark(side*u,.366,.469,.003,.008,bright)
# Radio, siren panel, passenger grille and glove box.
box(.349,.391,.496,.231,.15,.04,steel,.018)
box(.349,.391,.468,.217,.131,.016,ink,.012)
box(.349,.216,.466,.22,.22,.084,ink,.012)
panel([(.248,.115,.4235),(.248,.317,.4235),(.45,.317,.4235),(.45,.115,.4235)],2)
box(.658,.382,.504,.342,.138,.028,bright,.018)
box(.658,.382,.48,.329,.128,.02,wine,.014)
panel([(.509,.331,.468),(.509,.433,.468),(.806,.433,.468),(.806,.331,.468)],3)
box(.66,.279,.486,.116,.018,.04,steel,.006)
for i in range(6):
    x=.497+.047*i
    button(x,.234,.491,.013,steel);button(x,.234,.477,.009,[red,red,bright,'E8AA3A',bright,'53ADA0'][i])
# Microphone with coiled lead, shifter, column selector and pedals.
box(.485,.312,.435,.038,.109,.051,ink,.014)
for i in range(5):mark(.485,.33+i*.005,.409,.028,.002,steel)
p=(.485,.263,.434)
for i in range(16):
    t=i/15;q=(.485-.054*t+.003*sin(t*25),.263-.11*sin(t*pi)-.04*t,.434+.003*cos(t*25))
    # One continuous four-sided cable without interior end caps.
    loop=[(q[0]+u,q[1],q[2]+v) for u,v in [(-.003,0),(0,.003),(.003,0),(0,-.003)]]
    if i:
        for j in range(4):face([prev[j-1],prev[j],loop[j],loop[j-1]],ink)
    prev=loop
rod((.031,.345,.415),(.172,.456,.317),.005,steel)
rod((.169,.455,.317),(.205,.472,.298),.011,bright)
for x,w in ((-.062,.071),(.073,.043)):
    rod((x,.216,.643),(x,.025,.486),.009,steel)
    box(x,.025,.486,w,.064,.025,ink,.006)
    for i in range(4):mark(x,.005+i*.012,.473,w*.82,.003,rubber)
# Rear equipment bay and oxygen cylinders.
for x in [-.134,.303,.745]:
    box(x,.223,-1.813,.398,.607,.255,ink,.021)
    for y in [.086,.359]:
        panel([(x+.122,y-.122,-1.684),(x+.122,y+.122,-1.684),(x-.122,y+.122,-1.684),(x-.122,y-.122,-1.684)],2 if y>.1 else 3)
    rod((x-.16,.54,-1.8),(x+.16,.54,-1.8),.015,steel)
save('EctoCabin')
def ring(y,r,y2,r2,col):
    rod((0,y,0),(0,y2,0),r,col,16,r2)
ring(-.079,.044,.002,.048,ink)
ring(-.012,.05,.009,.049,accent)
ring(.009,.049,.025,.032,rubber)
ring(.024,.031,.029,.031,steel)
save('StickSocket')
# Narrow saddle for the Manta's rounded center pedestal.
ring(-.032,.022,-.004,.024,ink)
ring(-.004,.024,.006,.031,accent)
ring(.006,.031,.026,.025,rubber)
ring(.026,.025,.029,.025,steel)
save('MantaSocket')
ring(-.029,.019,.091,.015,steel)
for i in range(4):ring(.028+.011*i,.029-.002*i,.039+.011*i,.024-.002*i,ink)
ring(.076,.024,.088,.027,accent)
ring(.088,.027,.184,.024,rubber)
for i in range(5):ring(.095+i*.014,.027,.099+i*.014,.026,ink)
box(0,.188,0,.069,.064,.056,accent,.016)
button(0,.192,-.028,.019,ink);button(0,.192,-.042,.014,red)
ring(.22,.014,.228,.013,bright)
save('PilotGrip')


# Brass binnacle with a bolted foot, timber post and canted dial housing.
brass='B68137'; gold='F6CE76';wood='553122'
ring(-.032,.031,.009,.031,wood)
ring(.009,.032,.018,.029,brass)
ring(.018,.021,.065,.015,wood)
ring(.035,.021,.041,.021,gold)
def vessel(z):
    return (0,.084-.48*z,z*.877)
for start,end,r,c in [(-.019,.022,.044,brass),(-.023,-.019,.047,gold),(-.025,-.023,.042,wood),(.022,.026,.040,wood)]:
    rod(vessel(start),vessel(end),r,c,32)
save('Binnacle')
# Stepped socket follows the rise of the BubbleJet center spine.
ring(-.036,.031,-.008,.031,ink)
ring(-.008,.034,.004,.034,accent)
ring(.004,.034,.024,.026,rubber)
ring(.024,.026,.028,.026,steel)
save('JetSocket')

# Match the folds in the standard sled's dash. The original painted clocks
# are part of the body atlas, so cover only the eight instrument-panel triangles.
for side in (-1,1):
    def point(x,y,z):
        return (-.0006+side*x,y+.001,z-.0004)
    lower=[point(0,.3958,.2137),point(.1033,.3913,.2137),point(.2671,.3725,.2132)]
    upper=[point(0,.475,.3405),point(.1033,.4705,.3405),point(.1697,.4675,.3405)]
    def front(points,c):
        if side>0:points=points[::-1]
        face(points,c)
    for j in (0,1):
        front([lower[j],lower[j+1],upper[j+1]],'2B2422')
        front([lower[j],upper[j+1],upper[j]],'2B2422')
    for line in (lower,upper):
        for j in (0,1):
            a,b=map(Vector,line[j:j+2])
            rod(a,b,.0021,'AC9179',6)
    rod(lower[2],upper[2],.0021,'AC9179',6)
    for i in range(3):
        start=Vector(upper[1]).lerp(Vector(lower[1]),.19+.085*i)
        end=Vector(upper[2]).lerp(Vector(lower[2]),.19+.085*i)
        start.y+=.003;end.y+=.003
        rod(start.lerp(end,.13),start.lerp(end,.77),.002,'B45535' if i==0 else '827064',6)
save('SledPanel')

# Black anodized inlays follow each dashboard fold and cover the painted clocks.
def inlay(coords):
    pts=[Vector(p) for p in coords]
    if (pts[1]-pts[0]).cross(pts[2]-pts[0]).z>0:pts.reverse()
    face([tuple(p+Vector((0,.0003,-.00055))) for p in pts],'242934')
inlay([(-.1981,.5437,.437),(-.1436,.6108,.453),(-.0861,.6448,.4611),
       (.0019,.6563,.4639),(.0899,.6448,.4611),(.1475,.6108,.453),(.202,.5437,.437)])
save('ReactorPanel')
for sign in (-1,1):
    def vertex(x,y,z):return (-.002+sign*x,y,z)
    bottom=vertex(0,.4191,.4736)
    inside=vertex(.1849,.4062,.4689)
    rim=vertex(.3037,.5765,.6843)
    corner=vertex(.1849,.5851,.6874)
    top=vertex(0,.6023,.6937)
    inlay([bottom,inside,rim])
    inlay([bottom,rim,corner])
    inlay([bottom,corner,top])
save('ReaperPanel')
