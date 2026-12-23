import { chromium } from 'playwright-core';
import assert from 'node:assert/strict';
const browser=await chromium.launch({executablePath:process.env.CHROMIUM||'/usr/bin/chromium',args:['--enable-unsafe-swiftshader','--use-angle=swiftshader']});
try {
 const page=await browser.newPage({viewport:{width:1440,height:940}});
 const errors=[];
 page.on('pageerror',e=>errors.push(e.message));
 await page.goto(new URL('site/gallery.html',import.meta.url).href);
 assert.equal(await page.locator('article').count(),31);
 await page.selectOption('#filter','Wheel');
 assert.equal(await page.locator('article').count(),14);
 await page.check('#dash');
 assert.equal(await page.locator('article').count(),14);
 await page.click('a[href="index.html#Moon_Rover"]');
 await page.waitForFunction(()=>window.ready);
 assert.match(await page.innerText('#instrument'),/Panel_Console_01/);
 let [x,y]=await page.evaluate(()=>{let [x,y]=project(grip()),b=cab.box.getBoundingClientRect();return [x+b.left,y+b.top]});
 await page.mouse.move(x,y);await page.mouse.down();await page.mouse.move(x-40,y+80,{steps:4});await page.mouse.up();
 assert.notEqual(await page.inputValue('#turn'),'0');
 await page.click('#reset');
 await page.click('#audit');
 assert.match(await page.innerText('#msg'),/0\/81 blocked/);
 const blocked=await page.evaluate(()=>{
  const obstacle=new T.Mesh(new T.BoxGeometry(.25,.25,.01),new T.MeshBasicMaterial());
  obstacle.position.lerpVectors(eye,active.point,.5);model.add(obstacle);
  obstacle.updateMatrixWorld(true);
  const hits=visibility()[0].hits;
  model.remove(obstacle);obstacle.geometry.dispose();obstacle.material.dispose();
  return hits;
 });
 assert.equal(blocked,81);
 await page.click('#zoom');await page.click('#reset');
 assert.equal(await page.inputValue('#turn'),'0');
 await page.uncheck('#xray');await page.uncheck('#labels');
 for(const id of ['Spycar','Manta_Plane','Manta_Plane_Blue','BubbleJet','Ecto1_Drivable','Bumper_car','PirateshipPod','RoadRoller','Jetski_Red','MotorCycle','Buzzard_plane','Cessna_Plane','Plane_prototype','Snowmobile','Snowmobile_Corpo','Kart','Kart_crystal','Hovercraft_Boat','Hovercraft_Artic','DuckyPedalo','Jeep_car','Mobile_Drill']){
  await page.selectOption('#pick',id);
  await page.waitForFunction(()=>window.ready);
  const result=await page.evaluate(()=>{
   let w=wheel, before=w.verts.array.slice(),m=w.parts[0].matrix.clone();
   $('turn').value=15;steer();
   let moved=w.end?w.verts.array.some((x,i)=>x!==before[i]):!m.equals(w.parts[0].matrix);
   let outside=w.verts.array.some((x,i)=>x!==before[i]&&!w.ranges.some(([start,end])=>i>=3*start&&i<3*end));
   reset();
   return [moved,outside,w.verts.array.every((x,i)=>Math.abs(x-before[i])<.00001),m.equals(w.parts[0].matrix)];
  });
  assert.deepEqual(result,[true,false,true,true],id);
 }
 for(const id of ['MotorCycle','Ecto1_Drivable']){
  await page.selectOption('#pick',id);
  await page.waitForFunction(()=>window.ready);
  assert.deepEqual(await page.evaluate(()=>panels.map(p=>p.kind)),id==="MotorCycle"?["health","heading","speed"]:["panel","cadillac"]);
  const changed=await page.evaluate(()=>{
   const images=()=>dash.children.map(m=>m.material.map.image.toDataURL());
   const full=images();$('hp').value=15;controls();const low=images();
   $('speed').value=135;controls();const fast=images();
   return [full[0]!==low[0],full[1]===low[1],low[0]===fast[0],low.at(-1)!==fast.at(-1)];
  });
  assert.deepEqual(changed,[true,true,true,true]);
 }
 for(const id of ['Reaper_Mech','Crabmech','Exomech','Snowmobile_Corpo','Submarine','BubbleJet','Manta_Plane_Blue','SeaScooter']){
  await page.selectOption('#pick',id);
  await page.waitForFunction(()=>window.ready);
  assert.deepEqual(await page.evaluate(()=>{
   const pane=panels[0],img=()=>dash.children[0].material.map.image.toDataURL();
   const updates=pane.fields.filter(f=>!f.startsWith('weapon')).map(f=>{
    const k={health:'hp',speed:'speed',heading:'bearing'}[f.split(':')[0]];
    const before=img();$(k).value=17;controls();return img()!==before
   });
   return [panels.length,pane.roll,updates.length>=2&&updates.every(Boolean)]
  }),[1,0,true],id);
 }
 for(const id of ['Manta_Plane','Manta_Plane_Blue','BubbleJet']){
  await page.selectOption('#pick',id);
  await page.waitForFunction(()=>window.ready);
  assert.deepEqual(await page.evaluate(()=>{
   const socket=model.children.filter(m=>m.name.endsWith('Socket'));
   const bases=socket.map(m=>m.matrix.clone()),grip=wheel.parts[0].matrix.clone();
   const ray=new T.Raycaster(wheel.position.clone().add(V(0,.01,0)),V(0,-1,0));
   const hits=ray.intersectObjects(model.children.filter(m=>m.name==='Struct_A'));
   const travel=['pitch','turn','twist'].map(k=>{
    $(k).value=12;steer();
    const moved=!grip.equals(wheel.parts[0].matrix);reset();return moved
   });
   return [socket.length===spec.assets[socket[0].name].groups.length,
    socket.every((m,i)=>m.matrix.equals(bases[i])),Math.abs(wheel.position.x-vehicle.kit.pos[0])<.0001,
    hits.length>0&&hits[0].distance<.04,...travel];
  }),Array(7).fill(true),id);
 }
 for(const id of ['SeaScooter','Crabmech','Exomech']){
  await page.selectOption('#pick',id);
  await page.waitForFunction(()=>window.ready);
  assert.deepEqual(await page.evaluate(()=>{
   const results=['turn','pitch','twist'].map(k=>{
    $(k).value=14;steer();
    const moved=twins.every(t=>t.grip.distanceTo(t.handle)>.001);
    reset();return moved&&twins.every(t=>t.grip.distanceTo(t.handle)<1e-6)
   });
   return [twins.length,...results]
  }),[2,true,true,true],id)
 }
 await page.selectOption('#pick','Reaper_Mech');
 await page.waitForFunction(()=>window.ready);
 assert.equal(await page.evaluate(()=>twins.length),0);
 const digitalIds=['Manta_Plane','Manta_Plane_Blue','BubbleJet','Submarine','SeaScooter','Reaper_Mech','Crabmech','Exomech','Snowmobile_Corpo'];
 assert(await page.evaluate(ids=>ids.every(id=>list.find(v=>v.id===id).dials.every(d=>d.digital)),digitalIds));
 assert(await page.evaluate(()=>list.find(v=>v.id==='Hovercraft_Boat').dials.every(d=>d.name==='BoatPanel')));
 for(const id of ['Manta_Plane','Crabmech','Ecto1_Drivable']){
  await page.selectOption('#pick',id);await page.waitForFunction(()=>window.ready);
  assert(await page.evaluate(()=>{
   const parts=model.children.filter(m=>Object.hasOwn(spec.assets,m.name));
   return parts.length>0&&parts.every(m=>{
    const mat=m.material,uv=m.geometry.attributes.uv;
    return mat.map?.image&&mat.normalMap?.image&&mat.metalnessMap?.image&&mat.roughnessMap?.image&&uv.array.some((v,i)=>Math.abs(v-uv.array[i%2])>.001)
   })
  }),id)
 }
 for(const id of ['Kart','RoadRoller','PirateshipPod','Hovercraft_Boat','Bumper_car','Snowmobile_Corpo']){
  await page.selectOption('#pick',id);await page.waitForFunction(()=>window.ready);
  assert(await page.evaluate(()=>{
   const rest=wheel.hub.map(m=>m.matrix.clone());
   $('turn').value=20;steer();
   const turned=wheel.hub.every((m,i)=>!m.matrix.equals(rest[i])&&V().setFromMatrixPosition(m.matrix).distanceTo(wheel.position)<1e-5);
   reset();return rest.length>0&&turned&&wheel.hub.every((m,i)=>m.matrix.equals(rest[i]))
  }),id);
 }
 assert(await page.evaluate(()=>list.every(v=>v.trims.every(t=>spec.assets[t.name]))));
 assert(await page.evaluate(()=>list.every(v=>v.pedals.every(p=>!p.name||spec.assets[p.name]))));
 await page.selectOption('#pick','Tank');
 await page.waitForFunction(()=>window.ready);
 assert(await page.isDisabled('#turn'));
 assert.deepEqual(errors,[]);
 console.log('Gallery, clipping detection, dial updates, control movement, grip mounts, reset and switching passed.');
} finally { await browser.close(); }
