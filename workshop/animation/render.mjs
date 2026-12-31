// Draws workshop/preview.gif. Run: node workshop/animation/render.mjs   (needs Google Chrome, macOS path below, and ffmpeg)
// layout.json is what the packer made of the real container in tests/RealBox.cs.
import {spawn,execFileSync} from 'node:child_process';import fs from 'node:fs';import os from 'node:os';import path from 'node:path';
const here=import.meta.dirname,frames=fs.mkdtempSync(path.join(os.tmpdir(),'frames-'));
const FPS=15,dir=fs.mkdtempSync(path.join(os.tmpdir(),'chr-'));
const ch=spawn('/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',['--headless=new','--remote-debugging-port=9377','--user-data-dir='+dir,'--no-first-run','file://'+path.join(here,'page.html')],{stdio:'ignore'});
let tab;for(let i=0;i<60&&!tab;i++){await new Promise(r=>setTimeout(r,250));try{tab=(await(await fetch('http://127.0.0.1:9377/json')).json()).find(t=>t.type=='page'&&t.url.includes('page.html'))}catch{}}
const ws=new WebSocket(tab.webSocketDebuggerUrl);await new Promise(r=>ws.onopen=r);let id=0;const wait=new Map();ws.onmessage=m=>{const d=JSON.parse(m.data);wait.get(d.id)?.(d)};
const ev=e=>new Promise((ok,no)=>{const i=++id;wait.set(i,d=>d.result?.exceptionDetails?no(new Error(JSON.stringify(d.result.exceptionDetails))):ok(d.result.result.value));ws.send(JSON.stringify({id:i,method:'Runtime.evaluate',params:{expression:e,returnByValue:true}}))});
await ev('D='+fs.readFileSync(path.join(here,'layout.json'),'utf8')+';0');console.log('free after',await ev('JSON.stringify(freeCells(D.byType))'));
const n=Math.round(await ev('DUR')*FPS);
for(let i=0;i<n;i++){const u=await ev(`draw(${i/FPS});g.canvas.toDataURL()`);fs.writeFileSync(`${frames}/${String(i).padStart(3,'0')}.png`,Buffer.from(u.split(',')[1],'base64'))}
ws.close();ch.kill();
execFileSync('ffmpeg',['-loglevel','error','-y','-framerate',String(FPS),'-i',frames+'/%03d.png','-vf','split[a][b];[a]palettegen=max_colors=128[p];[b][p]paletteuse=dither=none:diff_mode=rectangle','-loop','0',path.join(here,'../preview.gif')]);
console.log(n,'frames');
