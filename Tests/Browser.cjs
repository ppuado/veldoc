const fs=require('fs'),profile=fs.mkdtempSync(require('os').tmpdir()+'/chat-')
const fileActions=process.argv[2]==='--files'
const harness=process.argv[2]==='--harness'
const overview=process.argv[2]==='--overview'
const fixture=fileActions||harness||overview||process.argv[2]==='--panel'?null:process.argv[2]
const child=require('child_process').spawn(process.env.ProgramFiles+'\\Google\\Chrome\\Application\\chrome.exe',
['--headless','--disable-background-networking','--disable-sync','--disable-extensions','--no-first-run','--no-default-browser-check','--no-proxy-server','--auth-server-allowlist=localhost','--remote-debugging-port=0','--user-data-dir='+profile,
 ...(fixture?['--use-fake-device-for-media-stream','--use-file-for-fake-audio-capture='+fixture]:[]),'about:blank'],{stdio:'ignore',windowsHide:true})
let id=0,sessionId,socket
let pending={}
const sleep=ms=>new Promise(r=>setTimeout(r,ms))
async function connect(){
 const file=profile+'/DevToolsActivePort'
 for(let i=0;i<50&&!fs.existsSync(file);i++)await sleep(100)
 const [port,path]=fs.readFileSync(file,'utf8').trim().split(/\r?\n/)
 socket=new WebSocket('ws://127.0.0.1:'+port+path)
 socket.onmessage=e=>{const v=JSON.parse(e.data);if(v.id)pending[v.id](v.result||v.error)
 if(fixture&&v.method==='Network.responseReceived' && v.params.type==='Document')console.log('Document status',v.params.response.status)
 if(fixture&&v.method==='Network.loadingFailed')console.log('Failure',v.params.errorText)
 if(v.method==='Runtime.exceptionThrown')console.error('Browser script exception')}
 await new Promise(r=>socket.onopen=r)
}
function call(method,params={}){
 return new Promise(resolve=>{pending[++id]=resolve;socket.send(JSON.stringify({id,method,params,sessionId}))})
}
async function run(){
 const {targetId}=await call('Target.createTarget',{url:'about:blank'})
 sessionId=(await call('Target.attachToTarget',{targetId,flatten:true})).sessionId
 await call('Runtime.enable');await call('Log.enable')
 if(fixture)await call('Network.enable')
 const evaluate=async expression=>(await call('Runtime.evaluate',{expression,userGesture:true,returnByValue:true})).result?.value
 const wait=async (expr,n=100)=>{for(let i=0;i<n;i++){if(await evaluate(expr))return;await sleep(300)}throw Error('Timed out: '+expr+' '+await evaluate("document.title+' '+document.getElementById('status')?.textContent"))}


 if(process.argv[2]==='--panel')return require('../VSCode/test/panel')({call,evaluate,wait})
 const go=async page=>{await call('Page.navigate',{url:'https://localhost:7151/'+page});await wait("document.readyState==='complete' && typeof inventory!=='undefined' && inventory?.models && (typeof request==='undefined'||!request)")}
 const assertion=async (expr)=>{if(!await evaluate(expr))throw Error(expr+" failed "+await evaluate("el('status').textContent"))}
 const choose=async value=>{await evaluate("el('languageChoice').value="+JSON.stringify(value)+";el('languageChoice').dispatchEvent(new Event('change'))");await wait("!el('languageChoice').disabled");await assertion("el('languageChoice').value==="+JSON.stringify(value))}

 if (fixture) {
    const bridge=(path,body)=>JSON.parse(require('child_process').execFileSync('dotnet',
        [require('node:path').join(__dirname,'../VSCode/bin/Bridge.dll'),'7151'],
        {input:JSON.stringify({path,body,method:'POST'}),encoding:'utf8',timeout:15000,windowsHide:true}))
    async function microphonePermission(setting) {
        const result=await call('Browser.setPermission',{permission:{name:'microphone'},setting,origin:'https://localhost:7151'})
        if (result.code) throw Error(result.message)
    }
    await go('')
    await microphonePermission('granted')
    const ticket=bridge('dictation/start')
    await go('Dictation?vscode='+ticket.id)
    await wait("available.speech && el('insert').textContent.includes('VS Code')")
    await evaluate("el('voice').click()")
    await wait("session?.phase==='recording'")
    await sleep(5700)
    await evaluate("el('voice').click()")
    await wait("!session && el('prompt').value.length>4",400)
    await assertion("/inventory|document|report/i.test(el('prompt').value)")
    await evaluate("el('prompt').value='Edited test instructions';el('insert').click()")
    await wait("el('status').textContent.includes('Inserted into')")
    if (bridge('dictation/wait',ticket).text!=='Edited test instructions') throw Error('Dictation handoff failed')
    const denied=bridge('dictation/start')
    await microphonePermission('denied')
    await go('Dictation?vscode='+denied.id)
    await wait("el('voice').hidden && el('insert').hidden")
    if (!bridge('dictation/wait',denied).unavailable) throw Error('Blocked microphone was not hidden')
    console.log('Denied browser microphone hidden and reported unavailable')
    console.log('Synthetic Whisper transcription and explicit VS Code insertion passed')
    return
 }
 await go('')
 await wait("el('tree').textContent.includes('First.sql') && !request")
 if(overview){
    await choose('Phi4Mini/cpu')
    await evaluate("selection.generation.maxTokens=96;el('instructions').value='Write for a warehouse operator.'")
    const ask=async text=>{
        await evaluate("el('prompt').value="+JSON.stringify(text)+";syncComposer();el('send').click()")
        await wait('!request',1000)
        await assertion("chatItems.at(-1).draftPath==='docs/Overview.md' && chatItems.at(-1).answer.length>10 && !el('docs').open")
    }
    await ask('Create new Markdown file in docs, call it Overview, and give me an overview of this project or this repository.')
    await ask('Make it shorter')
    await assertion("savedChat.revision>=4")
    const link=await evaluate("'#root='+repo.value+'&chat='+savedChat.id")
    await call('Page.navigate',{url:'about:blank'})
    await sleep(300)
    await go(link)
    await wait("!request && chatItems.length===2")
    await assertion("el('instructions').value==='Write for a warehouse operator.' && recentHistory().at(-1).draftPath==='docs/Overview.md'")
    await evaluate("[...el('conversation').querySelectorAll('button')].filter(b=>b.textContent.startsWith('Edit or review')).at(-1).click()")
    await assertion("el('docs').open && path.value==='Overview.md' && !path.readOnly && !path.disabled && draft.value===chatItems.at(-1).answer")
    await evaluate("el('review').click()")
    await wait('!request')
    await assertion("!!pending && el('scope').textContent.includes('Overview.md')")
    if(fs.existsSync(process.env.VELDOC_TEST_ROOT+'/docs/Overview.md'))throw Error('Premature write')
    console.log('Repository draft, follow-up, saved chat, editable name and review passed')
    return
 }
 if(harness){
    await evaluate("el('references').querySelector('input').click()")
    await assertion("el('investigate').checked")
    await evaluate("el('prompt').value='/trace Stock Reserved';syncComposer();el('send').click()")
    await wait("!request")
    await assertion("chatItems.at(-1).answer.includes('Dispatch/Second.sql:1') && chatItems.at(-1).answer.includes('Inventory/First.sql:1')")
    console.log('Cross-repository trace passed')
    await choose('QwenCoder1_5B/wasm')
    await evaluate("selection.generation.maxTokens=48;el('prompt').value='What number does Second.sql return for Reserved?';syncComposer();el('send').click()")
    await wait('!request',1400)
    await assertion("chatItems.at(-1).answer.includes('Evidence inspected') && chatItems.at(-1).answer.split('Evidence inspected')[0].includes('27')")
    console.log('Browser WASM investigation passed')
    return
 }
 if(fileActions){
    const ask=async text=>{
        await evaluate("el('prompt').value="+JSON.stringify(text)+";syncComposer();el('send').click()")
        await wait("!request")
    }
    const click=async id=>{await evaluate("el('"+id+"').click()");await wait('!request')}
    const root=process.env.VELDOC_TEST_ROOT
    await ask('Please create a folder under docs called Guides')
    await assertion("el('fileAction').open && !el('docs').open")
    if(fs.existsSync(root+'/docs/Guides'))throw Error('Early write')
    await click('discardAction')
    await ask('Create folder docs/Guides')
    await click('applyAction')
    await assertion("el('tree').textContent.includes('Guides')")
    await ask('Create file docs/Guides/Sample.md')
    await assertion("el('docs').open && el('path').value==='Guides/Sample.md'")
    await click('review')
    await click('apply')
    await ask('Move docs/Guides/Sample.md to docs/Deep/Test/Another.md')
    await assertion("el('actionSummary').textContent.includes('docs/Deep/Test/Another.md')")
    await click('applyAction')
    await ask('Open docs/Deep/Test/Another.md')
    await assertion("el('docs').open && el('draft').value.includes('# Sample')")
    await click('closeDocs')
    await ask('Delete docs/Deep/Test/Another.md')
    await click('applyAction')
    await assertion("el('fileAction').open && el('actionState').textContent.includes('exactly')")
    await evaluate("el('trashPath').value='docs/Deep/Test/Another.md'")
    await click('applyAction')
    if(fs.existsSync(root+'/docs/Deep/Test/Another.md')) throw Error('Removal failed')
    const trash=root+'/.codeassistant/trash/'
    if(!fs.existsSync(trash+fs.readdirSync(trash)[0]+'/docs/Deep/Test/Another.md'))throw Error('Missing recoverable file')
    await ask('Open First.sql')
    await assertion("el('reader').open && el('source').textContent.includes('SELECT 10')")
    console.log('Reviewed folder, Markdown, move, open and confirmed trash passed')
    return
 }
 await evaluate("el('rescan').click()")
 await wait("!request")
 await assertion("el('searchState').textContent.includes('2 indexed')")
 await evaluate("el('rescan').click()")
 await wait("!request")
 await assertion("el('searchState').textContent.includes('0 parsed')")
 await evaluate("el('query').value='Stock';el('searchForm').requestSubmit()")
 await wait("!request && el('tree').querySelector('.fileEntry')!==null")
 await evaluate("el('tree').querySelector('.fileEntry').click()")
 await wait("!request && el('reader').open")
 await assertion("el('source').querySelector('mark').textContent.includes('Stock')")
 await evaluate("el('relationships').click()")
 await wait("!request")
 await assertion("el('relatedText').textContent.includes('No supported calls')")
 await evaluate("el('reader').close();el('refresh').click()")
 await wait("!request")
 console.log('Cold and warm index passed')
 for (const value of ['Phi4Mini/cpu','QwenCoder1_5B/wasm']) {
  await choose(value)
  await evaluate("window.framesSeen=0;window.originalApi=api;api=(route,m,b,s,n)=>originalApi(route,m,b,s,n ? frame=>{if(frame.partial)framesSeen++;n(frame)} : undefined)")
  await evaluate("selection.generation.maxTokens=36;el('prompt').value='What number does First.sql return? Include a brief explanation.';syncComposer();el('send').click()")
  await wait("!request",850)
  await assertion("chatItems.at(-1)?.answer?.includes('10') && chatItems.at(-1)?.citations[0].path==='First.sql'")
  await assertion('framesSeen>0')
  await evaluate("api=originalApi")
  console.log(value,'stream and citation passed')
 }
 const fragment=await evaluate("'#root='+repo.value+'&chat='+savedChat.id")
 await call('Page.navigate',{url:'about:blank'})
 await sleep(300)
 await go(fragment)
 await wait("savedChat && chatItems.length===2 && !request")
 await evaluate("el('conversation').querySelector('small button').click()")
 await wait("el('reader').open && !request")
 await assertion("el('source').textContent.includes('SELECT 10')")
 await evaluate("el('reader').close()")
 console.log('Signed-in browser handoff and citation passed')
 await choose('Phi4Mini/cpu')
 await evaluate("selection.generation.maxTokens=48;el('prompt').value='Edit docs/Notes.md to add a heading.';syncComposer();el('send').click()")
 await wait('!request',660)
 await assertion("!!pending && !el('panel').hidden && el('before').textContent==='# Independent'")
 const file=process.env.VELDOC_TEST_ROOT+'/docs/Notes.md'
 if (fs.readFileSync(file,'utf8')!=='# Independent')throw Error('Unexpected write')
 fs.writeFileSync(file,'# Concurrent')
 await evaluate("el('apply').click()")
 await wait('!request')
 await assertion("!pending && el('docStatus').textContent.includes('Compare latest')")
 if (fs.readFileSync(file,'utf8')!=='# Concurrent')throw Error('Lost competing change')
 await evaluate("el('compareLatest').click()")
 await wait('!request')
 await assertion("el('latestText').textContent==='# Concurrent' && !!draft.value")
 await evaluate("draft.value='# Concurrent\\n\\nUpdated';draft.dispatchEvent(new Event('input'));el('review').click()")
 await wait('!request')
 await assertion("!!pending && el('before').textContent==='# Concurrent'")
 await evaluate("el('apply').click()")
 await wait('!request')
 if (fs.readFileSync(file,'utf8')!=='# Concurrent\n\nUpdated')throw Error('Merge failed')
 console.log('Reviewed chat update, conflict and explicit merged Apply passed')
}
connect().then(run).catch(e=>{console.error(e.message);process.exitCode=1}).finally(async()=>{if(socket?.readyState===1)await call('Browser.close');socket?.close();child.kill()})
