const {chromium}=require('playwright');
const fs=require('node:fs');
const path=require('node:path');
const assert=require('node:assert/strict');
const privateRoot = process.env.SB_AVATAR_RESEARCH_DIR && path.resolve(process.env.SB_AVATAR_RESEARCH_DIR);
if(!privateRoot || !fs.existsSync(path.join(privateRoot,'manifest.json'))) throw Error('Set SB_AVATAR_RESEARCH_DIR to the private sample directory.');
const threeRoot=path.dirname(require.resolve('three')).replace(/[/\\]build$/, '');
(async()=>{
 const browser=await chromium.launch({...(process.env.CHROMIUM_PATH?{executablePath:process.env.CHROMIUM_PATH}:{}),headless:true,args:['--no-sandbox','--disable-dev-shm-usage','--use-gl=angle','--use-angle=swiftshader','--enable-unsafe-swiftshader']});
 try{
  const page=await browser.newPage({viewport:{width:900,height:900}});
  const errors=[];page.on('pageerror',err=>errors.push(err.message));page.on('console',m=>{if(m.type()==='error'||m.type()==='warning')errors.push(m.text());});
  await page.route('**/*',async route=>{
    const url=new URL(route.request().url());
    if(url.origin!=='http://avatar.test')return route.abort();
    const pathname=decodeURIComponent(url.pathname);
    const base=pathname.startsWith('/three/')?threeRoot:pathname.startsWith('/private/')?privateRoot:__dirname;
    const rel=pathname.startsWith('/three/')?pathname.slice(7):pathname.startsWith('/private/')?pathname.slice(9):pathname.slice(1)||'offline-test.html';
    const file=path.resolve(base,rel);if(!file.startsWith(base+path.sep)||!fs.existsSync(file)||!fs.realpathSync(file).startsWith(fs.realpathSync(base)+path.sep))return route.fulfill({status:404,body:'not found'});
    const type={'.html':'text/html','.js':'application/javascript','.mjs':'application/javascript','.glb':'model/gltf-binary','.json':'application/json'}[path.extname(file)]||'application/octet-stream';
    return route.fulfill({status:200,contentType:type,body:fs.readFileSync(file)});
  });
  await page.goto('http://avatar.test/');
  await page.waitForFunction(()=>!!window.avatarResearch,{},{timeout:60000});
  const result=await page.evaluate(()=>window.avatarResearch.auditAll());
  console.log(JSON.stringify(result,null,2));
  assert.equal(result.phrases.length,13);assert.ok(result.phrases.every(x=>x.exactOrder&&x.frames>0&&x.changes>0));assert.ok(result.lastFrameRenderCalls>0);assert.ok(result.unknownRejected&&result.otherLocaleRejected);
  // Real wall-time playback via same input and button the test page uses.
  await page.locator('#text').fill('Onde fica o banheiro?');await page.locator('#play').click();
  await page.waitForFunction(()=>document.querySelector('#status').textContent.startsWith('Reproduzindo ONDE'));
  fs.writeFileSync(path.join(privateRoot,'browser-results.json'),JSON.stringify({result,errors},null,2));
  await page.waitForFunction(()=>document.querySelector('#status').textContent.startsWith('Frase concluída'),{},{timeout:120000});
  console.log('PLAYBACK_COMPLETE',await page.locator('#status').textContent());
  const png=await page.evaluate(()=>window.avatarResearch.capture());fs.writeFileSync(path.join(privateRoot,'question-playback.png'),Buffer.from(png.split(',')[1],'base64'));
  console.log('BROWSER_WARNINGS',JSON.stringify(errors));
  assert.deepEqual(errors,[]);
  fs.writeFileSync(path.join(privateRoot,'browser-results.json'),JSON.stringify({result,wallTimeCompleted:true,errors},null,2));
 }finally{await browser.close();}
})().catch(err=>{console.error(err);process.exitCode=1;});
