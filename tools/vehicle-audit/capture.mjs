import { chromium } from 'playwright-core';
import {mkdirSync,writeFileSync} from 'node:fs';
const browser=await chromium.launch({executablePath:process.env.CHROMIUM||'/usr/bin/chromium',args:['--enable-unsafe-swiftshader','--use-angle=swiftshader']});
try{
const page=await browser.newPage({viewport:{width:1440,height:940}});
page.on('pageerror',e=>console.error(e));page.on('console',m=>{if(m.type()==='error')console.log(m.text())});
mkdirSync('site/screenshots',{recursive:true});
await page.goto(new URL('site/index.html',import.meta.url).href);
let targets=process.argv.slice(2);
const all=!targets.length,panels=[];if(all)targets=await page.locator('option').evaluateAll(os=>os.map(o=>o.value));
for(let id of targets){
 await page.selectOption('#pick',id);await page.waitForFunction(id=>window.ready&&location.hash==='#'+id,id,{timeout:15000});
 await page.screenshot({path:'site/screenshots/'+id+'.png',fullPage:true});
 console.log(id,await page.locator('#instrument').innerText());
 if(await page.isEnabled('#turn')){
  await page.evaluate(()=>{$('turn').value=vehicle.mode==='FlightStick'?12:25;if(vehicle.mode==='FlightStick'){$('pitch').value=-12;$('twist').value=16}steer()});
  await page.screenshot({path:'site/screenshots/'+id+'-turned.png',fullPage:true});
  await page.click('#reset');
 }
 if(await page.isEnabled('#zoom')){panels.push(id);
 await page.click('#zoom');await page.screenshot({path:'site/screenshots/'+id+'-panel.png',fullPage:true});
 }
}
if(all)writeFileSync("site/panels.js","const panels="+JSON.stringify(panels));
}finally{await browser.close()}
