const fs=require('fs'),profile=fs.mkdtempSync(require('os').tmpdir()+'/chat-')
const child=require('child_process').spawn(process.env.ProgramFiles+'\\Google\\Chrome\\Application\\chrome.exe',
['--headless','--disable-background-networking','--disable-sync','--disable-extensions','--no-first-run','--no-default-browser-check','--no-proxy-server','--auth-server-allowlist=localhost','--remote-debugging-port=0','--user-data-dir='+profile,'about:blank'],{stdio:'ignore',windowsHide:true})
let id=0,sessionId,socket
let pending={}
const sleep=ms=>new Promise(r=>setTimeout(r,ms))
async function connect(){
 const file=profile+'/DevToolsActivePort'
 for(let i=0;i<50&&!fs.existsSync(file);i++)await sleep(100)
 const [port,path]=fs.readFileSync(file,'utf8').trim().split(/\r?\n/)
 socket=new WebSocket('ws://127.0.0.1:'+port+path)
 socket.onmessage=e=>{const v=JSON.parse(e.data);if(v.id)pending[v.id](v.result||v.error)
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
 const evaluate=async expression=>(await call('Runtime.evaluate',{expression,userGesture:true,returnByValue:true})).result?.value
 const wait=async (expr,n=100)=>{for(let i=0;i<n;i++){if(await evaluate(expr))return;await sleep(300)}throw Error('Timed out: '+expr+' '+await evaluate("el('status')?.textContent"))}


 const go=async page=>{await call('Page.navigate',{url:'https://localhost:7151/'+page});await wait("document.readyState==='complete' && typeof inventory!=='undefined' && inventory?.models && (typeof request==='undefined'||!request)")}
 const assertion=async (expr)=>{if(!await evaluate(expr))throw Error(expr+" failed "+await evaluate("el('status').textContent"))}
 const choose=async value=>{await evaluate("el('languageChoice').value="+JSON.stringify(value)+";el('languageChoice').dispatchEvent(new Event('change'))");await wait("!el('languageChoice').disabled");await assertion("el('languageChoice').value==="+JSON.stringify(value))}

 await go('')
 await wait("el('tree').textContent.includes('First.sql') && !request")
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
