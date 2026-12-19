const {spawn}=require('node:child_process')
const {createInterface}=require('node:readline')
const path=require('node:path')
const {workspace,ConfigurationTarget}=require('vscode')
const {readFileSync}=require('node:fs')
const settings=()=>workspace.getConfiguration('codeassistant')
function assetRoot(){
    const explicit=settings().inspect('assetRoot')?.globalValue
    if(explicit)return explicit
    const home=path.join(process.env.LOCALAPPDATA,'CodeAssistant')
    try {return readFileSync(path.join(home,'vscode-assets.txt'),'utf8').trim()}
    catch {return path.join(home,'assets')}
}
const dotnet=path.join(process.env.ProgramFiles,'dotnet','dotnet.exe')
const bridge=path.join(__dirname,'bin','Bridge.dll')
let stamp='-'

// The only commands on this private pipe are start (process creation) and finish.
// No request, transcript or audio is routed through the web service.
function run(mode,controller,notify){
    return new Promise((resolve,reject)=>{
        const root=assetRoot()
        const model=settings().inspect('whisper')?.globalValue || 'Auto'
        const child=spawn(dotnet,[bridge,mode,root,model,stamp],{windowsHide:true,cwd:__dirname})
        const lines=createInterface({input:child.stdout})
        child.stderr.resume()
        const stop=()=>child.kill()
        // Only device discovery has a deadline. The user controls recording and
        // can cancel at any point, including while Whisper finishes queued audio.
        const timeout=mode==='microphone'?setTimeout(stop,15000):undefined
        const fail=()=>reject(new Error('Local dictation failed. Check the microphone, .NET runtime and Whisper assets.'))
        controller.signal.addEventListener('abort',stop,{once:true})
        child.once('error',fail)
        child.stdin.on('error',()=>{stop();fail()})
        let result
        lines.on('line',line=>{
            try {
                const data=JSON.parse(line)
                if(data.phase==='recording'){
                    controller.finish=()=>{
                        controller.finish=null
                        child.stdin.end('finish\n')
                    }
                    notify(data.phase)
                } else if(data.phase==='transcribing'){
                    controller.finish=null
                    notify(data.phase)
                } else result=data
            } catch {stop();fail()}
        })
        child.on('close',code=>{
            clearTimeout(timeout)
            controller.signal.removeEventListener('abort',stop)
            controller.finish=null
            if(code!==0 || !result || controller.signal.aborted) return fail()
            resolve(result)
        })
    })
}

async function probe(){
    const result=await run('microphone',new AbortController())
    stamp=result.stamp || '-'
    return result
}
const select=id=>settings().update('whisper',id,ConfigurationTarget.Global)
module.exports={probe,select,dictate:(controller,notify)=>run('dictate',controller,notify)}
