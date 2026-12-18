// Test all sampled driver sightlines against opaque vehicle geometry.
import {chromium} from 'playwright-core';

const browser=await chromium.launch({executablePath:process.env.CHROMIUM||'/usr/bin/chromium',args:['--enable-unsafe-swiftshader','--use-angle=swiftshader']});
try{
 const page=await browser.newPage({viewport:{width:1440,height:940}});
 await page.goto(new URL('site/index.html',import.meta.url).href);
 const targets=process.argv.slice(2);
 for(const id of targets.length?targets:await page.evaluate(()=>list.map(v=>v.id))){
  await page.selectOption('#pick',id);await page.waitForFunction(id=>window.ready&&location.hash==='#'+id,id);
  const results=await page.evaluate(()=>{
   if(panels.length!==vehicle.dials.length)throw Error(vehicle.id+" has an unmatched instrument");
   return visibility()
  });
  if(results.some(r=>r.hits)||!results.length)process.exitCode=1;
  console.log(id,...results.map(r=>r.dial+' '+r.hits+' '+JSON.stringify(r.blocked)))
 }
} finally{await browser.close()}
