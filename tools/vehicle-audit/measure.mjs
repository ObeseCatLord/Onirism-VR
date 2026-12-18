// Save clean driver views and camera matrices for checking model-space placements.
import {chromium} from 'playwright-core';
import {mkdirSync,writeFileSync} from 'node:fs';
const browser=await chromium.launch({executablePath:process.env.CHROMIUM||'/usr/bin/chromium',args:['--enable-unsafe-swiftshader','--use-angle=swiftshader']});
try{
 const page=await browser.newPage({viewport:{width:1440,height:940}});
 await page.goto(new URL('site/index.html',import.meta.url).href);
 mkdirSync('site/measure',{recursive:true});
 for(const id of process.argv.slice(2)){
  await page.selectOption('#pick',id);await page.waitForFunction(id=>window.ready&&location.hash==='#'+id,id);
  const result=await page.evaluate(()=>{
   if(dash)dash.visible=false;
   $('xray').checked=false;draw();
   const c=document.createElement('canvas');c.width=480;c.height=300;
   c.getContext('2d').drawImage(cab.r.domElement,0,0,480,300);
   return {origin:eye.toArray(),matrix:cab.cam.matrixWorld.clone().multiply(cab.cam.projectionMatrixInverse).elements,png:c.toDataURL().split(',')[1]}
  });
  writeFileSync('site/measure/'+id+'.png',Buffer.from(result.png,'base64'));
  delete result.png;writeFileSync('site/measure/'+id+'.json',JSON.stringify(result))
 }
} finally{await browser.close()}
