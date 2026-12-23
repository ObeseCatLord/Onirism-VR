const T=exports,V=(...v)=>new T.Vector3(...v), $=s=>document.getElementById(s), list=spec.vehicles;
const names={Jeep_car:'Jeep',Moon_Rover:'Moon Rover',Mobile_Drill:'Mobile Drill',Hovercraft_Artic:'Arctic Hovercraft',Hovercraft_Boat:'Swamp Hovercraft',Ecto1_Drivable:'Ecto-1',Jetski_Red:'Jet Ski',DuckyPedalo:'Duck Pedalo'};
const nameOf=x=>names[x.id]||x.id.replaceAll('_',' ');
list.sort((a,b)=>a.mode.localeCompare(b.mode)||nameOf(a).localeCompare(nameOf(b)));
for(let v of list)$('pick').add(new Option(v.mode+'   /   '+nameOf(v),v.id));
const scale=.52, d=Math.PI/180, mint=0x66f5d1, gold=0xffc373;
const digits=new Image();
digits.src=spec.assets.digits;
const scene=new T.Scene(),mirror=new T.Matrix4().makeScale(1,1,-1);
scene.add(new T.HemisphereLight(0xfff9f0,0xb3cdfc,1.28));
for(const [x,y,z,i] of [[4,6,2,1.6],[-3,4,-5,.94]]){let l=new T.DirectionalLight(0xfff8ed,i);l.position.set(x,y,z);scene.add(l)}
let twins=[],vehicle,model,eye,panels,wheel,dash,active,focus=false,epoch=0,drag;
function view(id){
 const box=$(id), r=new T.WebGLRenderer({alpha:true,antialias:true,preserveDrawingBuffer:true});
 r.setPixelRatio(Math.min(2,devicePixelRatio));box.prepend(r.domElement);
 const svg=document.createElementNS('http://www.w3.org/2000/svg','svg');box.append(svg);
 const v={box,r,svg,cam:new T.PerspectiveCamera(60,1,.005,200)};
 box.onpointerdown=e=>{box.setPointerCapture(e.pointerId);drag={x:e.clientX,y:e.clientY,v,spin:id==='inside'&&wheel&&nearRim(e)}};
 box.onpointermove=e=>{if(!drag||drag.v!==v||v===cab&&focus)return;
 let x=e.clientX-drag.x,y=e.clientY-drag.y;
 if(drag.spin){
  if(vehicle.mode==='FlightStick'){
   if(e.shiftKey)$('twist').value=+$('twist').value+x*.4;
   else{$('turn').value=+$('turn').value+x*.2;$('pitch').value=+$('pitch').value-y*.2}
   drag.x=e.clientX;drag.y=e.clientY;steer();return
  }
  const [cx,cy]=project(wheel.position),box=cab.box.getBoundingClientRect();
  const angle=(x,y)=>Math.atan2(y-box.top-cy,x-box.left-cx);
  const delta=angle(e.clientX,e.clientY)-angle(drag.x,drag.y);
  $('turn').value=Number($('turn').value)+Math.atan2(Math.sin(delta),Math.cos(delta))/d;steer()
 }
 else{v.yaw-=x*.006;v.pitch=Math.max(-1.5,Math.min(1.5,v.pitch+y*.006));draw()}
 drag.x=e.clientX;drag.y=e.clientY};
 box.onlostpointercapture=()=>drag=null;
 box.onwheel=e=>{e.preventDefault();v.zoom=T.MathUtils.clamp(v.zoom*Math.exp(-e.deltaY*.001),.4,5);draw()};
 return v
}
const ext=view('outside'),cab=view('inside');
function bytes(s){return Uint8Array.from(atob(s),c=>c.charCodeAt(0))}
function matrix(a){return new T.Matrix4().set(...a.flat())}
function load(id){
 const v=list.find(x=>x.id===id)||list.find(x=>x.id==='Moon_Rover')||list[0];
 $('pick').value=v.id;location.hash=v.id;window.ready=false;
 $('msg').textContent='Loading '+nameOf(v)+'…';
 const s=document.createElement('script');s.src=v.id+'.js';s.dataset.idx=++epoch;s.dataset.id=v.id;
 s.onerror=()=>$('msg').textContent='Missing local model';document.body.append(s)
}
function dispose(o){
 if(!o)return;scene.remove(o);
 o.traverse(c=>{c.geometry?.dispose();for(let m of [].concat(c.material||[])){m.map?.dispose();m.normalMap?.dispose();m.metalnessMap?.dispose();m.dispose()}})
}
async function receive(s){
 let {idx,id}=document.currentScript.dataset;document.currentScript.remove();
 let data=await new Response(new Blob([bytes(s)]).stream().pipeThrough(new DecompressionStream('gzip'))).json();
 if(+idx!==epoch)return;
 dispose(model);model=new T.Group();scene.add(model);panels=[];twins=[];wheel=null;vehicle=list.find(v=>v.id===id);
 let pending=[digits.decode()],mats={},loader=new T.TextureLoader();
 for(let [k,m] of Object.entries(data.materials)){
  let col=new T.Color(...m.color),glass=/glass|windshield|vitre|window|pare_brise/i.test(m.name);
  let mat=mats[k]=new T.MeshStandardMaterial({color:col,metalness:.07,roughness:.72,side:T.DoubleSide,transparent:glass,opacity:glass?.045:1,depthWrite:!glass});
  if(m.url){let tex=loader.load(m.url);tex.colorSpace=T.SRGBColorSpace;tex.wrapS=tex.wrapT=T.RepeatWrapping;
   tex.repeat.set(...m.uv.slice(0,2));tex.offset.set(...m.uv.slice(2));mat.map=tex;
   pending.push(new Promise(resolve=>{if(tex.image)resolve();else {let check=()=>tex.image?resolve():setTimeout(check,25);check()}}))}
 }
 let base=matrix(data.seat),pos=V().setFromMatrixPosition(base),fwd=V(0,0,1).transformDirection(base);
 const seatSpace=new T.Matrix4().makeRotationY(-Math.atan2(fwd.x,fwd.z)).multiply(new T.Matrix4().makeTranslation(...pos.negate().toArray()));
 const kit=vehicle.kit;
 let finish;
 function surfaces(){
  if(finish)return finish;
  const loadMap=key=>{
   let texture;
   pending.push(new Promise((resolve,reject)=>{texture=loader.load(spec.assets[key],resolve,undefined,reject)}));
   return texture
  };
  const map=loadMap('Color'),metal=loadMap('Metal');
  map.colorSpace=T.SRGBColorSpace;
  finish=new T.MeshStandardMaterial({map,normalMap:loadMap('Normal'),metalnessMap:metal,roughnessMap:metal,metalness:1,roughness:1,side:T.DoubleSide});
  return finish
 }
 function add(name,[x,y,z],pitch=0,tint=kit?.color,turns=false){
  const p={turns,...spec.assets[name],placement:new T.Matrix4().makeTranslation(x,y,z).multiply(new T.Matrix4().makeRotationX(pitch*d))};
  data.parts.push(p);
  p.coords=new Float32Array(bytes(p.uv).buffer);
  for(const [ind,k] of p.groups){
   if(k==='ffffff'){
    if(!mats[k]){
     const mat=mats[k]=new T.MeshStandardMaterial({roughness:1,metalness:1,side:T.DoubleSide});
     pending.push(new Promise((resolve,reject)=>{mat.normalMap=loader.load(spec.assets.TrimNormal,resolve,undefined,reject)}));
     pending.push(new Promise((resolve,reject)=>{mat.roughnessMap=mat.metalnessMap=loader.load(spec.assets.TrimMetal,resolve,undefined,reject)}));
     pending.push(new Promise((resolve,reject)=>{mat.map=loader.load(spec.assets.trim,resolve,undefined,reject);mat.map.colorSpace=T.SRGBColorSpace}))
    }
    continue
   }
   mats[k]=surfaces();
   const tile=spec.assets.tiles.indexOf(k==='ff00ff'?tint.toLowerCase():k);
   if(tile<0)throw Error('Unknown material '+k);
   for(const i of new Set(new Uint32Array(bytes(ind).buffer))){
    p.coords[2*i]=(p.coords[2*i]+tile%8)/8;
    p.coords[2*i+1]=(p.coords[2*i+1]+3-Math.floor(tile/8))/4
   }
  }
 }
 if(['Binnacle','SledPanel','ReactorPanel','ReaperPanel','SpyPanel'].includes(kit?.style))add(kit.style,kit.pos);
 if(kit?.style==='Cabin'){add('EctoCabin',[0,0,0]);add('EctoWheel',kit.pos,14)}
 if(kit?.style==='Single'||kit?.style==='Twin'){
  for(const sign of kit.style==='Twin'?[-1,1]:[1]){
   const [x,y,z]=kit.pos;
   for(const part of [kit.style==='Single'?(vehicle.id==='BubbleJet'?'JetSocket':'MantaSocket'):'StickSocket','PilotGrip'])add(part,[x*sign,y,z])
  }
 }
 const steer0=vehicle.control,column=steer0&&data.parts.find(p=>p.name===steer0[0]&&(!steer0[1]||bytes(p.v).length===12*steer0[1]));
 for(const t of vehicle.trims){
  if(!t.turns)add(t.name,[0,0,0],0,t.color);
  else if(column)add(t.name,V(...steer0.slice(5,8)).applyMatrix4(column.placement||seatSpace.clone().multiply(matrix(column.m))).toArray(),steer0[4],t.color,true)
 }
 for(const p of vehicle.pedals)if(p.name)add(p.name,p.pos,0,p.color);
 const hub=[];
 for(let p of data.parts){
  let mat=mirror.clone().multiply(p.placement||seatSpace.clone().multiply(matrix(p.m)));
  let verts=new T.BufferAttribute(new Float32Array(bytes(p.v).buffer),3);
  let control=vehicle.control;
  for(let dial of vehicle.dials){
   if(p.name!==dial.name||verts.count!==dial.count||panels.some(x=>x.kind===dial.kind))continue;
   let img=new Image(),normal=V(...dial.normal).transformDirection(seatSpace).transformDirection(mirror);
   let point=V(...dial.center).applyMatrix4(mat).addScaledVector(normal,-dial.bias);
   img.src=dial.url;pending.push(img.decode());
   panels.push({...dial,point,normal,img,finish:dial.digital||dial.bias>=.002?surfaces():null})
  }
  let target=control&&p.name===control[0]&&(!control[1]||verts.count===control[1]);
  if(target){
   let [,count,start,end,pitch,...coords]=control;
   let pos=V(...coords.slice(0,3)).applyMatrix4(mat),handle=V(...coords.slice(3)).applyMatrix4(mat);
   let axis=vehicle.mode==='Bars'?V(0,Math.cos(pitch*d),Math.sin(pitch*d)):V(0,Math.sin(pitch*d),Math.cos(pitch*d));
   let ranges=[[start,end]];
   for(let i=11;i<control.length;i+=2)ranges.push(control.slice(i,i+2));
   wheel={position:pos,handle,axis,mat,parts:[],verts,start,end,ranges,base:end?verts.array.slice():null,rotation:new T.Matrix4()}
  }
  let twin;
  if((kit?.style==='Twin'&&p.name==='PilotGrip')||(kit?.style==='Marine'&&p.name==='Throttle_Joy_Right (1)'&&verts.count===884)){
   const pivot=V().setFromMatrixPosition(mat),marine=kit.style==='Marine';
   const handle=(marine?V(-.098,.178,0):V(0,.142,0)).applyMatrix4(mat);
   twin={mat,pivot,handle,marine,parts:[],sign:Math.sign(pivot.x)};
   twins.push(twin)
  }
  for(let [ind,k] of p.groups){
   let g=new T.BufferGeometry();g.setAttribute('position',verts);
   if(p.uv)g.setAttribute('uv',new T.BufferAttribute(p.coords||new Float32Array(bytes(p.uv).buffer),2));
   g.setIndex(new T.BufferAttribute(new Uint32Array(bytes(ind).buffer),1));g.computeVertexNormals();
   let mesh=new T.Mesh(g,mats[k]||new T.MeshStandardMaterial({side:T.DoubleSide}));mesh.name=p.name;
   if(/^Glass_/i.test(p.name)||p.name==='Flap'&&data.materials[k].name==='Material #53'){
    mesh.material=mesh.material.clone();mesh.material.transparent=true;mesh.material.opacity=.04;mesh.material.depthWrite=false
   }
   if(vehicle.id==='Mobile_Drill'&&p.name==='HUD_01'){
    mesh.material=new T.MeshBasicMaterial({side:T.DoubleSide});
    pending.push(new Promise((resolve,reject)=>{mesh.material.map=loader.load(spec.assets.drill,resolve,undefined,reject);mesh.material.map.colorSpace=T.SRGBColorSpace}))
   }
   if(p.turns){hub.push(mesh);mesh.userData.base=mat.clone()}
   if(twin)twin.parts.push(mesh);
   if(target){wheel.parts.push(mesh);mesh.material=mesh.material.clone()}
   mesh.matrixAutoUpdate=false;mesh.matrix.copy(mat);model.add(mesh)
  }
 }
 if(wheel)wheel.hub=hub;
 model.updateMatrixWorld(true);let b=new T.Box3().setFromObject(model);ext.center=b.getCenter(V());ext.radius=b.getSize(V()).length()*.5;
 $('title').textContent=nameOf(vehicle);
 await Promise.all(pending);if(+idx!==epoch)return;
 $('msg').textContent=vehicle.parts+' mesh parts  ·  '+(vehicle.warnings?vehicle.warnings+' import warnings':'Estimated seated pose');
 reset();window.ready=true
}
function panel(){
 active=panels[0];
 $('audit').disabled=!active;if(!active){focus=false;return}
 dash=new T.Group();scene.add(dash);
 const hp=Number($('hp').value),speed=Number($('speed').value),bearing=Number($('bearing').value);
 $('navControl').hidden=!panels.some(p=>p.fields.some(f=>f.startsWith('heading:'))||p.kind==='heading'||p.style==='brass');
 for(const p of panels){
  let fascia=p.kind==='fascia',round=p.kind!=='panel'&&!fascia,mph=p.kind==='speed',weapon=p.kind==='weapon',compass=p.kind==='heading'||p.style==='brass';
  let ratio=mph?Math.min(1,speed/160):weapon?.92:hp/100;
  let c=document.createElement('canvas');c.width=640;c.height=p.img.height;
  let ctx=c.getContext('2d');ctx.drawImage(p.img,0,0);
  ctx.textAlign='center';ctx.textBaseline='middle';
  if(p.digital){
   for(const spec of p.fields){
    const [key,...args]=spec.split(':'),[x,y,w,h]=args.map(Number);
    const str=String({speed,health:hp,weapon:'OK',rocket:'READY',laser:'7.4',smoke:'READY',emp:'READY',heading:String(bearing).padStart(3,'0')+'°'}[key]);
    const level={speed:Math.min(speed/160,1),health:hp/100,weapon:1,rocket:1,laser:.57,smoke:1,emp:1,heading:bearing/360}[key];
    const color=key==='health'&&hp<=25?'#ff3827':key==='speed'?p.ink:p.fill;
    const width=Math.min(h*.29,.87*w/str.length);
    const layer=document.createElement('canvas');layer.width=w;layer.height=h;
    const glyph=layer.getContext('2d');
    if(!['speed','health','heading'].includes(key)){
     glyph.font='bold '+Math.round(.42*h)+'px sans-serif';glyph.textAlign='center';glyph.textBaseline='middle';glyph.fillText(str,w/2,h*.51,w*.9)
    }else for(let j=0;j<str.length;j++){
     const idx=str[j]==='°'?10:Number(str[j]);
     glyph.drawImage(digits,idx*128,0,128,192,w/2+(j-str.length/2)*width,h*.51-.75*width,width,1.5*width)
    }
    glyph.globalCompositeOperation='source-in';glyph.fillStyle=p.ink;glyph.fillRect(0,0,w,h);ctx.drawImage(layer,x,y);
    ctx.fillStyle='#192830';ctx.fillRect(x+w*.1,y+h*.78,w*.8,h*.086);
    ctx.fillStyle=color;ctx.fillRect(x+w*.1,y+h*.78,w*.8*level,h*.086)
   }
  }else if(p.kind==='cadillac'){
   const t=Math.min(1,speed/200);
   ctx.fillStyle='#ff5026';ctx.fillRect(40+554*t,47,6,64);
   ctx.fillStyle='#ffefce';ctx.font='bold 28px monospace';ctx.fillText(speed,320,132);
  }else if(round){
   ctx.save();ctx.translate(320,320);ctx.rotate((compass?bearing:ratio*220-110)*d);ctx.fillStyle='#ff5420';ctx.fillRect(-5,-230,10,230);ctx.restore()
  }
  if(!fascia&&!p.digital&&p.kind!=='cadillac'){
  let [x,y,w,h]=round?[186,390,268,115]:[86,45,468,87];
  ctx.fillStyle='#171413';ctx.fillRect(x,y,w,h);
  if(!mph&&!weapon&&p.kind!=='heading'){ctx.fillStyle=hp<=25?'#CE170A':p.fill;ctx.fillRect(x,y,w*ratio,h)}
  ctx.fillStyle='white';ctx.font='bold '+(round?89:69)+'px sans-serif';
  ctx.fillText(round?(mph?speed:weapon?'OK':p.kind==='heading'?String(bearing).padStart(3,'0')+'°':hp):'HP  '+hp+' / 100',320,y+h/2+3);
  if(!round){ctx.font='bold 38px sans-serif';ctx.fillText(vehicle.id==='Ecto1_Drivable'?'READY':vehicle.mode==='Mech'?'1 OK  2 OK':vehicle.mode==='Bars'||vehicle.mode==='Wheel'?speed+' KM/H':'READY',439,170)}
  }
  let tx=new T.CanvasTexture(c);tx.colorSpace=T.SRGBColorSpace;
  let mesh=new T.Mesh(new T.PlaneGeometry(p.width,c.height/640*p.width),new T.MeshBasicMaterial({map:tx,transparent:true,depthWrite:false,alphaTest:.1}));
  mesh.renderOrder=fascia?1:2;mesh.position.copy(p.point);if(Math.abs(p.normal.y)>.995)mesh.up.set(0,0,-1);mesh.lookAt(p.point.clone().sub(p.normal));mesh.rotateZ(p.roll*d);dash.add(mesh);
  if(p.digital||(round&&p.bias>=.002)){
   const w=p.width,h=p.width*c.height/640;
   let g;
   if(p.digital){
    const positions=[],coords=[];
    for(let i=0;i<p.outline.length;i++){
     const a=p.outline[i],b=p.outline[(i+1)%p.outline.length];
     for(const [pt,t] of [[a,0],[a,1],[b,0],[b,0],[a,1],[b,1]]){
      positions.push((pt[0]-320)*w/640,(c.height/2-pt[1])*w/640,(.5-t)*p.bias*2.5);
      coords.push(pt===a?0:1,t);
     }
    }
    g=new T.BufferGeometry();g.setAttribute('position',new T.Float32BufferAttribute(positions,3));g.setAttribute('uv',new T.Float32BufferAttribute(coords,2));g.computeVertexNormals()
   }else g=new T.CylinderGeometry(w*.493,w*.46,2*p.bias,32,1,true);
   const uv=g.getAttribute('uv'),tile=spec.assets.tiles.indexOf('201f25');
   for(let j=0;j<uv.count;j++)uv.setXY(j,(.08+.84*uv.getX(j)+tile%8)/8,(.08+.84*uv.getY(j)+3-Math.floor(tile/8))/4);
   const body=new T.Mesh(g,p.finish.clone());
   if(!p.digital)body.rotation.x=Math.PI/2;
   body.position.z=-p.bias*(p.digital?1.25:1);mesh.add(body)
  }
 }
}
function controls(){
 dispose(dash);dash=null;
 eye=V(vehicle.id.startsWith("Manta_Plane") ? .12 : 0,+$('height').value*.01,vehicle.id==="SeaScooter"?-.30:-.042);$('level').textContent=$('height').value+' cm';panel();
 const flight=vehicle.mode==='FlightStick';
 $('pitchLabel').textContent=twins.length?'Lift':'Pitch';$('twistLabel').textContent=twins.length?'Travel':'Twist';
 $('turn').disabled=!wheel&&!twins.length;$('zoom').disabled=!active;$('flight').hidden=!flight;
 $('flight').style.display=flight?'flex':'none';$('axis').textContent=flight?'Roll':'Steering';
 $('kind').textContent={Wheel:'Steering wheel',Bars:'Handlebars',FlightStick:'Flight stick',Flight:'Flight controls',Mech:'Mech controls',Stick:'Stick steering'}[vehicle.mode];
 $('how').textContent={Wheel:'Grip either side of the wheel and turn. Release for stick steering.',Bars:'Grab either handle or both. Pull the right handle back to turn right.',FlightStick:'Pull back to climb. Push forward to dive. Move sideways to bank and twist to turn.',Flight:'Steer with the movement stick.',Mech:'Walk with the stick. Grip and point the movement hand to steer.',Stick:'Use the movement stick to steer.'}[vehicle.mode];
 $('instrument').textContent=active?'Display  /  '+active.name:'No matched cockpit display';
 if(vehicle.id==='BubbleJet')$('how').textContent='Grip the stick with either hand. Push to drive, pull to reverse, move sideways or twist to steer.';
 if(twins.length){
  $('kind').textContent=twins[0].marine?'Dive handles':'Twin sticks';
  $('how').textContent='Push left and pull right to turn right. Move together for travel. '+(twins[0].marine?'Lift to rise, lower to dive.':'Lift to jump, lower to brake.');
  $('flight').hidden=false;$('flight').style.display='flex';$('axis').textContent='Turn'
 }
 $('details').textContent=(active?'Sample instruments · adjust HP and speed below. ':'Standard HUD retained. ')+(wheel?'Grab target · '+vehicle.control[0]:'');
 steer()
}
function steer(){
 for(const t of twins){
  const a=t.pivot, push=T.MathUtils.clamp(-t.sign*$('turn').value/30+$('twist').value/35,-1,1),lift=$('pitch').value/16;
  const rotation=new T.Matrix4().makeRotationFromEuler(new T.Euler(-push*30*d,0,t.marine?t.sign*lift*25*d:0,'YXZ'));
  const transform=new T.Matrix4().makeTranslation(a.x,a.y+(t.marine?0:lift*.014),a.z).multiply(rotation).multiply(new T.Matrix4().makeTranslation(-a.x,-a.y,-a.z));
  t.grip=t.handle.clone().applyMatrix4(transform);
  for(const m of t.parts){m.matrix.multiplyMatrices(transform,t.mat);m.matrixWorldNeedsUpdate=true}
 }
 if(wheel){
  let w=wheel,deg=+$('turn').value;
  let r=vehicle.mode==='FlightStick'?new T.Matrix4().makeRotationFromEuler(new T.Euler(-$('pitch').value*d,-$('twist').value*d,-deg*d,'YXZ')):new T.Matrix4().makeRotationAxis(w.axis,-deg*d);
  let t=new T.Matrix4().makeTranslation(...w.position.toArray());
  w.rotation.copy(t).multiply(r).multiply(t.invert());
  if(dash&&active.name===vehicle.control[0]&&!w.end){
   dash.matrixAutoUpdate=false;dash.matrix.copy(w.rotation);dash.matrixWorldNeedsUpdate=true
  }
  for(const m of w.hub){m.matrix.multiplyMatrices(w.rotation,m.userData.base);m.matrixWorldNeedsUpdate=true}
  if(!w.end)for(let m of w.parts){m.matrix.multiplyMatrices(w.rotation,w.mat);m.matrixWorldNeedsUpdate=true}
  else{
   let local=w.mat.clone().invert().multiply(w.rotation).multiply(w.mat);
   for(let [start,end] of w.ranges)for(let i=start;i<end;i++)V().fromArray(w.base,i*3).applyMatrix4(local).toArray(w.verts.array,i*3);
   w.verts.needsUpdate=true;
  }
 }
 $('angle').textContent=wheel||twins.length?$('turn').value+'°':'—';draw()
}
function reset(){
 Object.assign(ext,{yaw:.76,pitch:.34,zoom:1});Object.assign(cab,{yaw:0,pitch:twins.length?.87:vehicle.mode==='FlightStick' ? 1.02 : wheel ? .73 : ['Submarine','Crabmech','Exomech','Reaper_Mech'].includes(vehicle.id) ? .65 : .12,zoom:twins.length?.67:vehicle.mode==='FlightStick' ? .68 : vehicle.mode==='Bars' ? .79 : 1});
 $('bearing').value=42;$('hp').value=84;$('speed').value=58;
 let limit=twins.length?30:vehicle.mode==='Bars'?35:vehicle.mode==='FlightStick'?16:spec.limit;
 $('turn').max=limit;$('turn').min=-limit;$('turn').value=$('pitch').value=$('twist').value=0;
 $('height').value=vehicle.eye;focus=false;$('inside').querySelector('.tag').textContent='02　Driver seat';$('zoom').textContent='Inspect display';controls()
}
function grip(left=false){
 let h=wheel.handle.clone();if(left)h.x=2*wheel.position.x-h.x;
 return h.applyMatrix4(wheel.rotation)
}
function project(point){
 let p=point.clone().project(cab.cam);return [(1+p.x)*cab.box.clientWidth/2,(1-p.y)*cab.box.clientHeight/2,p.z]
}
function nearRim(e){
 const box=cab.box.getBoundingClientRect(),ray=new T.Raycaster();
 ray.setFromCamera({x:2*(e.clientX-box.left)/box.width-1,y:1-2*(e.clientY-box.top)/box.height},cab.cam);
 const hit=ray.intersectObjects(model.children).find(h=>!h.object.material.transparent);
 if(!hit||!wheel.parts.includes(hit.object))return false;
 return !wheel.end||[hit.face.a,hit.face.b,hit.face.c].every(i=>wheel.ranges.some(([start,end])=>i>=start&&i<end))
}
const occupied=[[],[]];
function label(point,text,color,left){
 let [x,y,z]=project(point),w=cab.box.clientWidth,h=cab.box.clientHeight;
 if(!Number.isFinite(x+y+z)||Math.abs(z)>1||x<0||x>w||y<0||y>h)return;
 let width=text.length*7.8+22,xx=left?16:w-width-16,yy=color==='#ffc373'?Math.max(54,y-100):Math.min(h-52,y+65);
 const used=occupied[Number(left)];
 while(used.some(y=>Math.abs(y-yy)<36)&&yy<h-80)yy+=37;
 used.push(yy);
 cab.svg.innerHTML+='<path d="M'+x+' '+y+' L'+(xx+width/2)+' '+(yy+16)+'" stroke="#071419" stroke-width="4"/><path d="M'+x+' '+y+' L'+(xx+width/2)+' '+(yy+16)+'" stroke="'+color+'" stroke-width="2"/><circle cx="'+x+'" cy="'+y+'" r="5" stroke="#092028" stroke-width="2" fill="'+color+'"/><rect x="'+xx+'" y="'+yy+'" width="'+width+'" height="32" rx="5" fill="#07161e" stroke="'+color+'"/><text x="'+(xx+11)+'" y="'+(yy+21)+'" font-family="monospace" font-size="13" font-weight="bold" fill="'+color+'">'+text+'</text>'
}
function draw(){
 if(!model||!eye||!ext.center)return;
 let hi=$("xray").checked;
 if(wheel&&!wheel.end&&!vehicle.kit)for(let mesh of wheel.parts)mesh.material.emissive.setHex(hi?0x07483f:0);
 for(let v of [ext,cab]){
  let {cam,box,r}=v,w=box.clientWidth,h=box.clientHeight;
  r.setSize(w,h,false);cam.aspect=w/h;cam.zoom=v.zoom;
  if(v===ext){
   cam.fov=38;let dist=ext.radius*.88/Math.sin(Math.min(1,w/h)*19*d);
   cam.position.copy(ext.center).add(V(Math.sin(v.yaw)*Math.cos(v.pitch),Math.sin(v.pitch),-Math.cos(v.yaw)*Math.cos(v.pitch)).multiplyScalar(dist));cam.lookAt(ext.center)
  }else{

   cam.position.copy(eye);cam.fov=73;cam.near=.005;
   if(focus&&active){let center=active.point.clone(),dist=active.width*Math.max(1.54/cam.aspect,1.54*active.img.height/640,.72);
    if(panels.length>1){
     const bounds=new T.Box3();
     for(const p of panels)bounds.expandByPoint(p.point);
     center=bounds.getCenter(V());
     const size=bounds.getSize(V()),width=Math.max(...panels.map(p=>p.width));
     dist=Math.max((size.x+width)/cam.aspect,Math.hypot(size.y,size.z)+width*(active.kind==='fascia'?.43:1))*1.48
    }
    // Include the square radio face below the instrument cluster.
    if(vehicle.id==="Ecto1_Drivable"){center.y-=.108;dist=Math.max(dist,.72)}
    let normal=V();
    for(const p of panels)normal.add(p.normal);
    normal.normalize();
    if(!dash.matrixAutoUpdate){center.applyMatrix4(dash.matrix);normal.transformDirection(dash.matrix)}
    cam.up.set(0,1,0);if(Math.abs(normal.y)>.995)cam.up.set(0,0,-1);
    cam.position.copy(center).addScaledVector(normal,-dist);cam.lookAt(center);cam.fov=42;cam.near=dist*(vehicle.id.startsWith("Manta_Plane")||vehicle.id==="MotorCycle"?.72:.9)}
   else cam.rotation.set(-v.pitch,v.yaw,0,'YXZ')
  }
  cam.updateProjectionMatrix();r.render(scene,cam)
 }
 cab.svg.innerHTML='';occupied[0].length=occupied[1].length=0;
 if($('labels').checked){
  if(active&&!focus)panels.forEach((p,i)=>{
   if(p.kind==='fascia')return;
   let left=p.kind==='panel'?p.point.x<.1:p.point.x<eye.x-.001||(p.kind==='health'&&vehicle.id!=='Manta_Plane');
   const anchor=dash.children[i].localToWorld(V(p.width*(left?-.41:.41),p.width*.11,0));
   label(anchor,({screen:'SYSTEMS',nav:'FLIGHT',cadillac:'KM/H',panel:'INSTRUMENTS',speed:'SPEED',heading:'COMPASS',health:p.style==='brass'?'HULL · COMPASS':'HEALTH',weapon:'WEAPON'})[p.kind],'#ffc373',left)
  });
  if(!focus&&hi)for(const t of twins)label(t.grip,t.sign<0?'LEFT GRIP':'RIGHT GRIP','#66f5d1',t.sign<0);
  if(wheel&&!focus&&hi){
   const flight=vehicle.mode==='FlightStick';
   label(grip(),flight?'GRAB STICK':'RIGHT GRIP','#66f5d1',false);
   if(!flight)label(grip(true),'LEFT GRIP','#66f5d1',true)
  }
 }
}
function step(n){load(list[($('pick').selectedIndex+n+list.length)%list.length].id)}
$('pick').onchange=e=>load(e.target.value);$('prev').onclick=()=>step(-1);$('next').onclick=()=>step(1);
$('zoom').onclick=()=>{focus=!focus;cab.zoom=1;$('inside').querySelector('.tag').textContent=focus?'02　Display detail':'02　Driver seat';$('zoom').textContent=focus?'Back to seat':'Inspect display';draw()};
$('look').onclick=()=>{if(focus)$('zoom').click();cab.pitch=0;cab.yaw=0;cab.zoom=1;draw()};
$('pitch').oninput=$('twist').oninput=$('turn').oninput=steer;$('bearing').oninput=$('hp').oninput=$('speed').oninput=$('height').oninput=controls;$('reset').onclick=reset;$('labels').onchange=$('xray').onchange=draw;
window.onresize=draw;window.onkeydown=e=>{if(['INPUT','SELECT'].includes(e.target.tagName))return;if(e.key==='ArrowLeft')step(-1);if(e.key==='ArrowRight')step(1)};
load(location.hash.slice(1))

// Work from the seat even in detail view. The first hit distinguishes a rim
// cutting through its own panel from occlusion by a steering wheel or lever.
function visibility(mark=false){
 const objects=model.children.filter(m=>m.material.opacity>.1);
 const ray=new T.Raycaster();
 return dash.children.map((mesh,i)=>{
  const p=panels[i],blocked={},total=81*Math.max(1,p.fields.length);
  if(p.kind==='fascia')return null;
  let hits=0;
  for(let j=0;j<total;j++){
   const a=j*Math.PI/10,r=j===80?0:(1+Math.floor(j/20))*.119;
   let x=r*Math.cos(a),y=r*Math.sin(a);
   if(p.kind==='panel'||p.kind==='cadillac'||p.digital){x=(j%9-4)*.11;y=(Math.floor(j/9)-4)*.105*p.img.height/640}
   if(p.digital){
    const [a,b,w,h]=p.fields[Math.floor(j/81)].split(':').slice(1).map(Number);
    x=(a+w*((j%9+1)/10)-320)/640;
    y=(p.img.height/2-b-h*((Math.floor(j/9)%9+1)/10))/640;
   }
   const point=mesh.localToWorld(V(x*p.width,y*p.width,0));
   const dir=point.clone().sub(eye);
   ray.set(eye,dir.normalize());ray.far=point.distanceTo(eye)-.0001;
   const hit=ray.intersectObjects(objects,false)[0];
   if(hit){hits++;const key=hit.object.name;blocked[key]=(blocked[key]||0)+1}
   if(mark){
    const [cx,cy]=project(point);
    cab.svg.innerHTML+='<circle cx="'+cx+'" cy="'+cy+'" r="2.5" fill="'+(hit?'#ff3535':'#68ff9f')+'"/>'
   }
  }
  return {dial:p.kind,hits,total,blocked}
 }).filter(Boolean)
}
$('audit').onclick=()=>{
 draw();const result=visibility(true);
 $('msg').textContent=result.map(r=>r.dial+' '+r.hits+'/'+r.total+' blocked '+Object.keys(r.blocked).join(', ')).join(' · ')
};
