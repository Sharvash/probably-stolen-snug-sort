// Draws the GIFs in workshop/. Run: node workshop/animation/render.mjs preview   (or: in-game)
// Needs Google Chrome (macOS path below) and ffmpeg.
// preview: layout.json is what the packer made of the real container in tests/RealBox.cs.
// in-game: in-game-before.png and in-game-after.png are frames of a recording from the game.
import {spawn,execFileSync} from 'node:child_process';import fs from 'node:fs';import os from 'node:os';import path from 'node:path';
const here=import.meta.dirname,name=process.argv[2]??'preview',FPS=15;
// The game looks harsh in SDR: softer whites and reds, slightly lifted blacks. The PNG files stay as recorded.
const SOFT="format=gbrp,curves=all='0/0.07 0.25/0.31 0.5/0.52 0.75/0.68 1/0.82',eq=saturation=0.78,format=rgb24";
const png=f=>'data:image/png;base64,'+execFileSync('ffmpeg',['-loglevel','error','-i',path.join(here,f),'-vf',SOFT,'-f','image2pipe','-c:v','png','-'],{maxBuffer:1<<26}).toString('base64');
const jobs={preview:{page:'page.html',data:()=>fs.readFileSync(path.join(here,'layout.json'),'utf8')},
 'in-game':{page:'in-game.html',data:()=>JSON.stringify({before:png('in-game-before.png'),after:png('in-game-after.png')})}};
const job=jobs[name];if(!job)throw new Error('Unknown animation: '+name);
const frames=fs.mkdtempSync(path.join(os.tmpdir(),'frames-')),dir=fs.mkdtempSync(path.join(os.tmpdir(),'chr-'));
const ch=spawn('/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',['--headless=new','--remote-debugging-port=9377','--user-data-dir='+dir,'--no-first-run','file://'+path.join(here,job.page)],{stdio:'ignore'});
try{
let tab;for(let i=0;i<60&&!tab;i++){await new Promise(r=>setTimeout(r,250));try{tab=(await(await fetch('http://127.0.0.1:9377/json')).json()).find(t=>t.type=='page'&&t.url.includes(job.page))}catch{}}
const ws=new WebSocket(tab.webSocketDebuggerUrl);await new Promise(r=>ws.onopen=r);let id=0;const wait=new Map();ws.onmessage=m=>{const d=JSON.parse(m.data);wait.get(d.id)?.(d)};
const ev=e=>new Promise((ok,no)=>{const i=++id;wait.set(i,d=>d.result?.exceptionDetails?no(new Error(JSON.stringify(d.result.exceptionDetails))):ok(d.result.result.value));ws.send(JSON.stringify({id:i,method:'Runtime.evaluate',params:{expression:e,returnByValue:true,awaitPromise:true}}))});
await ev('D='+job.data()+';0');console.log('free cells',await ev('typeof load=="function"?load():freeCells(D.byType).length'));
const n=Math.round(await ev('DUR')*FPS);
for(let i=0;i<n;i++){const u=await ev(`draw(${i/FPS});g.canvas.toDataURL()`);fs.writeFileSync(`${frames}/${String(i).padStart(3,'0')}.png`,Buffer.from(u.split(',')[1],'base64'))}
ws.close();
execFileSync('ffmpeg',['-loglevel','error','-y','-framerate',String(FPS),'-i',frames+'/%03d.png','-vf','split[a][b];[a]palettegen=max_colors=128[p];[b][p]paletteuse=dither=none:diff_mode=rectangle','-loop','0',path.join(here,`../${name}.gif`)]);
console.log(name,n,'frames');
}finally{ch.kill()}
